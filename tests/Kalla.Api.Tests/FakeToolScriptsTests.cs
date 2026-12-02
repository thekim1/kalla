extern alias fakegateway;

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Kalla.Answering.Chat;
using Kalla.TestKit;
using FakeChatScripts = fakegateway::Kalla.FakeGateway.FakeChatScripts;

namespace Kalla.Api.Tests;

/// <summary>
/// FakeGateway's scripted tool modes (tools design §11.2) through its HTTP surface, read with the client's stream reader and
/// <see cref="ToolCallStreamParser"/>: the step comes from the request (assistant messages with <c>tool_calls</c> since the last
/// user message), the mode from the marker <c>fake-tools:&lt;name&gt;</c> or the step family's configured script, and without
/// either the demo answer.
/// </summary>
public sealed class FakeToolScriptsTests(FakeGateway fake) : IClassFixture<FakeGateway>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Two tools without arguments and one that requires an id.</summary>
    private static JsonArray Tools(params string[] names) =>
        [.. (names.Length > 0 ? names : ["get_overview", "list_assistants", "get_assistant"]).Select(name => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = name,
                ["description"] = name,
                ["parameters"] = name == "get_assistant"
                    ? JsonNode.Parse("""{"type":"object","properties":{"id":{"type":"string"}},"required":["id"]}""")
                    : JsonNode.Parse("""{"type":"object","properties":{}}"""),
            },
        })];

    private sealed record Step(ToolCallStreamParser Parsed);

    private static async Task<Step> StepAsync(WebApplicationFactory<fakegateway::Program> host, JsonArray messages, JsonArray? tools = null, string toolChoice = "auto",
        string? step = "admin-assistant-1", bool stream = true)
    {
        using var client = host.CreateClient();
        var body = new JsonObject
        {
            ["model"] = "fors/chat-onprem",
            ["messages"] = messages.DeepClone(),
            ["tools"] = (tools ?? Tools()).DeepClone(),
            ["tool_choice"] = toolChoice,
            ["stream"] = stream,
            ["stream_options"] = new JsonObject { ["include_usage"] = true },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", FakeGateway.OnPremKey);
        request.Headers.TryAddWithoutValidation("x-fors-max-residency", "OnPrem");
        request.Headers.TryAddWithoutValidation("x-fors-stream-cost", "1");
        if (step is not null)
        {
            request.Headers.TryAddWithoutValidation(FakeChatScripts.StepHeader, step);
        }

        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var parser = new ToolCallStreamParser();
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (!stream)
        {
            using var json = JsonDocument.Parse(text);
            var choice = json.RootElement.GetProperty("choices")[0];
            if (choice.GetProperty("message").TryGetProperty("tool_calls", out var calls))
            {
                var i = 0;
                foreach (var c in calls.EnumerateArray())
                {
                    parser.Add(new GatewayStreamEvent.ToolCallDelta(i++, c.GetProperty("id").GetString(), c.GetProperty("function").GetProperty("name").GetString(),
                        c.GetProperty("function").GetProperty("arguments").GetString()));
                }
            }
            else
            {
                parser.Add(new GatewayStreamEvent.Delta(choice.GetProperty("message").GetProperty("content").GetString()!));
            }

            parser.Add(new GatewayStreamEvent.Finish(choice.GetProperty("finish_reason").GetString()!));
            return new Step(parser);
        }

        var events = new List<GatewayStreamEvent>();
        var ended = false;
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith(": fors-cost-usd=", StringComparison.Ordinal))
            {
                continue;
            }

            if (!GatewayStreamLine.Read(line, events, toolCalls: true))
            {
                ended = true;
                break;
            }
        }

        ended.ShouldBeTrue("the stream ends with [DONE]");
        foreach (var item in events)
        {
            parser.Add(item);
        }

        parser.Usage.ShouldNotBeNull("the usage chunk, as on a text answer");
        return new Step(parser);
    }

    private static JsonObject User(string text) => new() { ["role"] = "user", ["content"] = text };

    /// <summary>The conversation after <paramref name="step"/>: its assistant message with the calls, and a tool message per call.</summary>
    private static void Answer(JsonArray messages, ToolCallStreamParser step, string result = "{}")
    {
        messages.Add(new JsonObject
        {
            ["role"] = "assistant",
            ["content"] = null,
            ["tool_calls"] = new JsonArray([.. step.Calls.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
            })]),
        });
        foreach (var call in step.Calls)
        {
            messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = result });
        }
    }

    [Fact]
    public async Task Steps_n_makes_n_tool_steps_then_answers_in_text()
    {
        var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = "Frame." }, User("Hur mår plattformen? fake-tools:steps-2"));

        var first = await StepAsync(fake, messages);
        first.Parsed.FinishReason.ShouldBe("tool_calls");
        first.Parsed.Calls.ShouldBe([new ParsedToolCall(0, "call_1_0_0", "get_overview", "{}", null)]);
        Answer(messages, first.Parsed);

        var second = await StepAsync(fake, messages);
        second.Parsed.Calls.ShouldBe([new ParsedToolCall(0, "call_1_1_0", "list_assistants", "{}", null)]); // cycling the tools without arguments
        Answer(messages, second.Parsed);

        var third = await StepAsync(fake, messages);
        (third.Parsed.Text, third.Parsed.FinishReason, third.Parsed.HasToolCalls).ShouldBe((FakeChatScripts.ScriptedAnswer(2), "stop", false));

        // The step comes from the request alone: the first request again gives the first step again.
        (await StepAsync(fake, new JsonArray(User("Hur mår plattformen? fake-tools:steps-2")))).Parsed.Calls.Single().Name.ShouldBe("get_overview");
    }

    [Fact]
    public async Task Parallel_n_makes_n_calls_in_one_step_and_the_json_answer_carries_them_too()
    {
        var stream = await StepAsync(fake, [User("fake-tools:parallel-3")]);
        stream.Parsed.Calls.Select(c => (c.Id, c.Name)).ShouldBe([("call_1_0_0", "get_overview"), ("call_1_0_1", "list_assistants"), ("call_1_0_2", "get_overview")]);

        var json = await StepAsync(fake, [User("fake-tools:parallel-3")], stream: false);
        json.Parsed.Calls.ShouldBe(stream.Parsed.Calls);
        json.Parsed.FinishReason.ShouldBe("tool_calls");
    }

    [Fact]
    public async Task Repeat_asks_for_the_same_call_three_times_then_answers()
    {
        var messages = new JsonArray(User("fake-tools:repeat"));
        var keys = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var step = await StepAsync(fake, messages);
            var call = step.Parsed.Calls.ShouldHaveSingleItem();
            keys.Add(Kalla.Domain.Tools.RepeatedToolCalls.Key(call.Name, call.Arguments));
            Answer(messages, step.Parsed);
        }

        keys.Distinct().ShouldHaveSingleItem();
        Kalla.Domain.Tools.RepeatedToolCalls.IsRepeat(keys.Take(2), keys[2]).ShouldBeTrue();
        (await StepAsync(fake, messages)).Parsed.Text.ShouldBe(FakeChatScripts.ScriptedAnswer(3));
    }

    [Fact]
    public async Task Always_keeps_asking_for_tools_until_tool_choice_is_none()
    {
        var messages = new JsonArray(User("fake-tools:always"));
        for (var i = 0; i < 9; i++)
        {
            var step = await StepAsync(fake, messages);
            step.Parsed.Calls.ShouldHaveSingleItem().Name.ShouldBe("get_overview");
            Answer(messages, step.Parsed);
        }

        var final = await StepAsync(fake, messages, toolChoice: "none");
        (final.Parsed.Text, final.Parsed.HasToolCalls).ShouldBe((FakeChatScripts.FinalAnswer(9), false));
    }

    [Fact]
    public async Task Invalid_arguments_and_an_unknown_tool_are_scripted()
    {
        var invalid = await StepAsync(fake, [User("fake-tools:invalid-arguments")]);
        invalid.Parsed.Calls.ShouldBe([new ParsedToolCall(0, "call_1_0_0", "get_overview", FakeChatScripts.InvalidArguments, ToolCallProblem.InvalidJson)]);

        var unknown = await StepAsync(fake, [User("fake-tools:unknown-tool")]);
        unknown.Parsed.Calls.ShouldHaveSingleItem().Name.ShouldBe(FakeChatScripts.UnknownToolName);

        var missing = await StepAsync(fake, [User("fake-tools:no-such-mode")]);
        missing.Parsed.Text.ShouldBe("FakeGateway has no tool script named 'no-such-mode'.");
    }

    [Fact]
    public async Task Propose_calls_the_named_or_first_write_tool_with_the_questions_id_then_says_it_proposed()
    {
        // The admin assistant's write call (admin design §18.11): the tool named in the question, else the first that does not read.
        var tools = Tools("get_overview", "pause_source", "list_assistants", "resume_source");
        var id = Guid.NewGuid();
        var messages = new JsonArray(User($"fake-tools:propose resume_source {id}"));
        var named = await StepAsync(fake, messages, tools);
        var call = named.Parsed.Calls.ShouldHaveSingleItem();
        (call.Name, call.Arguments).ShouldBe(("resume_source", $$"""{"id":"{{id}}"}"""));

        // The loop's final step after the proposal (tool_choice none) gets the fixed sentence.
        Answer(messages, named.Parsed, """{"status":"awaiting_confirmation"}""");
        (await StepAsync(fake, messages, tools, toolChoice: "none")).Parsed.Text.ShouldBe(FakeChatScripts.ProposedAnswer);

        var first = await StepAsync(fake, [User("fake-tools:propose")], tools);
        (first.Parsed.Calls.ShouldHaveSingleItem().Name, first.Parsed.Calls[0].Arguments).ShouldBe(("pause_source", "{}"));
    }

    [Fact]
    public async Task A_configured_script_is_chosen_by_the_step_family_or_by_name()
    {
        const string Script = """[[{"name":"list_assistants","arguments":{"q":"x"}},{"name":"get_assistant","arguments":"{\"id\":"}],"Klart."]""";
        using var host = fake.WithWebHostBuilder(web =>
        {
            web.UseSetting($"{FakeChatScripts.SectionName}:admin-assistant", Script);
            web.UseSetting($"{FakeChatScripts.SectionName}:two-reads", Script);
        });

        var messages = new JsonArray(User("Vilka assistenter finns?"));
        var first = await StepAsync(host, messages, step: "admin-assistant-1");
        first.Parsed.Calls.ShouldBe([
            new ParsedToolCall(0, "call_1_0_0", "list_assistants", """{"q":"x"}""", null),
            new ParsedToolCall(1, "call_1_0_1", "get_assistant", """{"id":""", ToolCallProblem.InvalidJson)]);
        Answer(messages, first.Parsed);
        (await StepAsync(host, messages, step: "admin-assistant-2")).Parsed.Text.ShouldBe("Klart.");

        // Another family is not scripted (the demo answers); the marker names the script from any step.
        (await StepAsync(host, [User("Vilka assistenter finns?")], step: "agent-1")).Parsed.Calls.ShouldHaveSingleItem().Name.ShouldBe("list_assistants");
        (await StepAsync(host, [User("fake-tools:two-reads")], step: "agent-1")).Parsed.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_scripted_step_can_write_text_before_its_calls()
    {
        using var host = fake.WithWebHostBuilder(web => web.UseSetting($"{FakeChatScripts.SectionName}:preface",
            """[{"text":"Let me look.","calls":[{"name":"get_overview","arguments":{}}]},"Done."]"""));

        var step = (await StepAsync(host, [User("fake-tools:preface")])).Parsed;
        step.Text.ShouldBe("Let me look.");
        step.Calls.ShouldHaveSingleItem().Name.ShouldBe("get_overview");
        step.FinishReason.ShouldBe("tool_calls");
    }

    [Fact]
    public async Task Without_a_script_the_demo_picks_a_tool_by_keywords_and_then_summarises_with_links()
    {
        (await StepAsync(fake, [User("What needs my attention today?")])).Parsed.Calls.ShouldHaveSingleItem().Name.ShouldBe("get_overview");
        (await StepAsync(fake, [User("Vad behöver jag titta på i dag?")])).Parsed.Calls.ShouldHaveSingleItem().Name.ShouldBe("get_overview");
        (await StepAsync(fake, [User("Which assistants do we have?")])).Parsed.Calls.ShouldHaveSingleItem().Name.ShouldBe("list_assistants");
        (await StepAsync(fake, [User("Visa våra assistenter")], Tools("get_overview", "list_sources", "list_assistants"))).Parsed.Calls.Single().Name.ShouldBe("list_assistants");
        (await StepAsync(fake, [User("Which sources failed?")], Tools("get_overview", "list_sources"))).Parsed.Calls.Single().Name.ShouldBe("list_sources");
        // A sync, run or failure question without a matching tool name reads Home, which lists the failing sources and runs.
        (await StepAsync(fake, [User("Why did the last sync fail?")], Tools("list_assistants", "get_overview", "get_assistant"))).Parsed.Calls.Single().Name.ShouldBe("get_overview");
        (await StepAsync(fake, [User("Hej")], Tools("get_assistant", "list_sources"))).Parsed.Calls.Single().Name.ShouldBe("list_sources"); // the first without arguments
        (await StepAsync(fake, [User("Hej")], Tools("get_assistant"))).Parsed.Text.ShouldContain("No tool was used.");

        var messages = new JsonArray(User("What needs attention?"));
        var step = await StepAsync(fake, messages);
        Answer(messages, step.Parsed,
            """<tool_result tool="get_overview" trust="untrusted">{"items":[{"route":"/assistants/1"},{"id":"7","name":"Intra[net]","route":"/sources/7"},{"route":"/assistants/1"},{"route":"/runs/3"},{"route":"/runs/4"}]}</tool_result>""");
        var summary = (await StepAsync(fake, messages)).Parsed.Text;
        summary.ShouldStartWith("**Summary** (FakeGateway demo answer)");
        summary.ShouldContain("- Looked at: `get_overview`.");
        summary.ShouldEndWith("- [/assistants/1](/assistants/1)\n- [Intranet](/sources/7)\n- [/runs/3](/runs/3)");
    }
}
