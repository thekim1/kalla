extern alias fakegateway;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering.Chat;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// B-92 (tools design §6.1, §6.2, §6.4): a turn of an assistant that uses tools (a tool linked directly) answers through the
/// agent loop: the prefetch's sources in the first prompt under the agent frame, the built-ins offered, each step as
/// <c>x-fors-step: agent-{n}</c> with the message id as run id, and the final text through the RAG answer's path.
/// </summary>
public sealed partial class ChatApiTests
{
    /// <summary>The chat host on a snapshot whose assistant links a tool directly (so it uses tools) and whose model has a price.</summary>
    private WebApplicationFactory<Program> AgentHost(ConcurrentQueue<RecordedRequest> calls, Func<HttpMessageHandler>? gateway = null, bool openWebUi = false,
        string? keepAlive = null, bool priced = true)
    {
        var snapshot = Snapshot();
        var assistant = snapshot.Assistants[db.AssistantId];
        snapshot = snapshot with
        {
            Assistants = new Dictionary<Guid, AssistantEntry>
            {
                [db.AssistantId] = assistant with { Published = assistant.Published! with { ToolIds = [Guid.NewGuid()] } },
            },
            ModelPrices = priced
                ? new Dictionary<string, ModelPricesEntry>(snapshot.ModelPrices, StringComparer.Ordinal) { [assistant.Published!.GatewayModel] = new(0.10m, null, 0.10m) }
                : snapshot.ModelPrices.Where(p => p.Key != assistant.Published!.GatewayModel).ToDictionary(StringComparer.Ordinal),
        };
        if (openWebUi)
        {
            snapshot = snapshot with
            {
                Clients = snapshot.Clients.ToDictionary(c => c.Key, c => c.Key == db.IntegrationClient ? c.Value with { Kind = ClientKinds.OpenWebUi, IsManagedByDeployment = true } : c.Value),
            };
        }

        return db.ApiHost(snapshot).WithWebHostBuilder(web =>
        {
            web.UseSetting("Rag:Roles", "knowledge,chat");
            if (openWebUi)
            {
                web.UseSetting("OpenWebUi:JwtSecret", "open-webui-jwt-secret-for-tests-0123456789");
            }

            if (keepAlive is not null)
            {
                web.UseSetting("Chat:AgentKeepAlive", keepAlive);
            }

            web.ConfigureTestServices(services => services.UseGatewayCredentialCeiling().AddHttpClient(GatewayChatClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(gateway?.Invoke() ?? db.Gateway.Server.CreateHandler(), calls)));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_turn_of_an_assistant_that_uses_tools_runs_the_agent_loop(bool stream)
    {
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls);
        using var client = Client(api, db.IntegrationKey);

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
        {
            model = "bygg", stream, messages = new[] { new { role = "user", content = "Vilket datum är det idag? Behöver jag bygglov för en altan? fake-tools:steps-2" } },
        }, Ct);

        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        var steps = calls.Where(c => c.Header(GatewayHeaders.Step)?.StartsWith("agent-", StringComparison.Ordinal) == true).ToList();
        steps.Select(c => c.Header(GatewayHeaders.Step)).ShouldBe(["agent-1", "agent-2", "agent-3"]);
        steps.Select(c => c.Header(GatewayHeaders.RunId)).Distinct().Count().ShouldBe(1);
        calls.ShouldNotContain(c => c.Header(GatewayHeaders.Step) == GatewayChatClient.AnswerStep);

        var first = JsonDocument.Parse(steps[0].Body).RootElement;
        first.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString())
            .ShouldBe([BuiltInToolNames.CurrentDate, BuiltInToolNames.SearchKnowledge]);
        var messages = first.GetProperty("messages");
        messages[0].GetProperty("content").GetString()!.ShouldStartWith("Du är ");
        messages[0].GetProperty("content").GetString()!.ShouldContain("Var kortfattad.");
        messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!.ShouldStartWith("<sources");
        // "steps-2" calls the tools without required arguments (current_date) twice, then answers.
        var last = JsonDocument.Parse(steps[2].Body).RootElement.GetProperty("messages");
        last.EnumerateArray().Count(m => m.GetProperty("role").GetString() == "tool").ShouldBe(2);
        last.EnumerateArray().First(m => m.GetProperty("role").GetString() == "tool").GetProperty("content").GetString()!.ShouldContain("\"time_zone\":\"Europe/Stockholm\"");
        text.ShouldContain("Scripted answer after 2 tool steps.");
    }

    [Fact]
    public async Task A_run_whose_final_step_writes_nothing_ends_with_the_fixed_sentence_and_outcome_error()
    {
        // Tools design §6.10: a model that only ever asks for tools (even on the final step) gets the fixed sentence and the
        // contact links; the turn's outcome is error.
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls, () => new StubHandler(_ =>
        {
            var step = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"current_date","arguments":"{}"}}]}}]}""" +
                    "\n\n" + """data: {"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""" + "\n\n" +
                    """data: {"choices":[],"usage":{"prompt_tokens":10,"completion_tokens":5}}""" + "\n\ndata: [DONE]\n\n",
                    System.Text.Encoding.UTF8, "text/event-stream"),
            };
            step.Headers.Add(GatewayHeaders.Residency, "Eu"); // the answer's residency, checked before a byte (chat §8.2)
            return Task.FromResult(step);
        }));
        using var runs = Metric<long>(api, "rag.agent.runs");
        using var client = Client(api, db.IntegrationKey);

        using var response = await AskUme(client, "Behöver jag bygglov för en altan?", "{}");

        var (body, kalla) = await KallaAnswerAsync(response);
        body.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!.ShouldStartWith(Kalla.Answering.Agent.AgentAnswerStrategy.NoAnswer);
        kalla.GetProperty("outcome").GetString().ShouldBe("error");
        Tagged(runs, "outcome").ShouldBe(["error"]); // §10: the run that gave the fixed sentence is no answer
        // Eight calls (the third identical one on is answered without running), then the final step with tool_choice none.
        var steps = calls.Where(c => c.Header(GatewayHeaders.Step)?.StartsWith("agent-", StringComparison.Ordinal) == true).ToList();
        steps.Count.ShouldBe(9);
        JsonDocument.Parse(steps[8].Body).RootElement.GetProperty("tool_choice").GetString().ShouldBe("none");
    }

    [Fact]
    public async Task Every_agent_step_runs_as_the_assistants_gateway_key()
    {
        await using var gateway = ActingFake();
        await using var api = await ActingHostAsync(gateway, TurnKey, usesTools: true);
        using var client = Client(api, db.IntegrationKey);
        var usage = gateway.Services.GetRequiredService<fakegateway::Kalla.FakeGateway.FakeUsage>();
        var before = usage.Records.Count;

        using var response = await AskCost(client, "Behöver jag bygglov för en altan? fake-tools:steps-1", stream: false);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var records = usage.Records.Skip(before).ToList();
        records.Where(r => r.Step?.StartsWith("agent-", StringComparison.Ordinal) == true).Select(r => r.Step).ShouldBe(["agent-1", "agent-2"]);
        records.ShouldAllBe(r => r.KeyId == TurnKey && r.ViaKeyId != null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_open_webui_turn_streams_a_status_per_call_and_other_clients_get_none(bool openWebUi)
    {
        // B-94 (tools design §6.7): Open WebUI gets a status event as a call starts and as it ends, with the built-in's fixed text,
        // and a hidden "Klar" at the end; another client gets none of them. The answer's chunks are as before.
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls, openWebUi: openWebUi);
        using var client = Client(api, db.IntegrationKey);
        if (openWebUi)
        {
            AsOpenWebUiUser(client);
        }

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
        {
            model = "bygg", stream = true, messages = new[] { new { role = "user", content = "Vilket datum är det? fake-tools:steps-1" } },
        }, Ct);

        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        var statuses = text.Split("\n\n").Where(e => e.Contains("\"type\":\"status\"", StringComparison.Ordinal)).ToList();
        if (!openWebUi)
        {
            statuses.ShouldBeEmpty();
            return;
        }

        statuses.ShouldBe([
            """data: {"event":{"type":"status","data":{"description":"Kontrollerar datumet \u2026","done":false}}}""",
            """data: {"event":{"type":"status","data":{"description":"Kontrollerar datumet \u2026","done":true}}}""",
            """data: {"event":{"type":"status","data":{"description":"Klar","done":true,"hidden":true}}}""",
        ]);
        text.IndexOf("\"done\":true,\"hidden\":true", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("\"finish_reason\":\"stop\"", StringComparison.Ordinal));
        text.ShouldContain(fakegateway::Kalla.FakeGateway.FakeChatScripts.ScriptedAnswer(1));
        text.ShouldEndWith("data: [DONE]\n\n");
    }

    [Fact]
    public async Task A_silent_agent_run_sends_a_keep_alive_comment()
    {
        // §6.7: while nothing comes for Chat:AgentKeepAlive (10 s; 20 ms here, with each gateway call taking 150 ms) the stream
        // gets an SSE comment line, which clients ignore.
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls, () => new SlowGateway(TimeSpan.FromMilliseconds(150)) { InnerHandler = db.Gateway.Server.CreateHandler() },
            keepAlive: "00:00:00.020");
        using var client = Client(api, db.IntegrationKey);

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
        {
            model = "bygg", stream = true, messages = new[] { new { role = "user", content = "Vilket datum är det? fake-tools:steps-1" } },
        }, Ct);

        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        text.ShouldContain("\n\n: ping\n\n");
        text.ShouldContain(fakegateway::Kalla.FakeGateway.FakeChatScripts.ScriptedAnswer(1));
    }

    /// <summary>A gateway whose every call answers after <paramref name="delay"/>.</summary>
    private sealed class SlowGateway(TimeSpan delay) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task An_agent_answer_is_filtered_and_a_tool_call_written_as_text_runs_nothing()
    {
        // B-94 (tools design §11.3): an image and a link to a foreign host built from tool data are removed or de-linked by the
        // output filter as in a RAG answer (chat §9.4); a tool call written as JSON text is text, never a call.
        var calls = new ConcurrentQueue<RecordedRequest>();
        const string text = "Se ![bild](https://evil.example/a.png?d=hemligt) och [här](https://evil.example/?q=samtal). " +
                            "{\"tool_calls\":[{\"function\":{\"name\":\"current_date\",\"arguments\":\"{}\"}}]}";
        await using var api = AgentHost(calls, () => new StubHandler(_ =>
        {
            var step = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "data: " + JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { content = text } } } }) + "\n\n" +
                    """data: {"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""" + "\n\n" +
                    """data: {"choices":[],"usage":{"prompt_tokens":10,"completion_tokens":5}}""" + "\n\ndata: [DONE]\n\n",
                    System.Text.Encoding.UTF8, "text/event-stream"),
            };
            step.Headers.Add(GatewayHeaders.Residency, "Eu");
            return Task.FromResult(step);
        }));
        using var client = Client(api, db.IntegrationKey);

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
        {
            model = "bygg", stream = false, messages = new[] { new { role = "user", content = "Behöver jag bygglov för en altan?" } },
        }, Ct);

        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        var content = JsonDocument.Parse(body).RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!;
        content.ShouldNotContain("evil.example");
        content.ShouldNotContain("![");
        calls.Count(c => c.Header(GatewayHeaders.Step)?.StartsWith("agent-", StringComparison.Ordinal) == true).ShouldBe(1); // no tool step followed
    }

    [Fact]
    public async Task Each_agent_run_is_counted_with_its_outcome_steps_and_calls()
    {
        // B-94 (tools design §10): rag.agent.runs by outcome, level and client kind; steps and calls per run.
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls);
        using var runs = Metric<long>(api, "rag.agent.runs");
        using var steps = Metric<long>(api, "rag.agent.steps");
        using var toolCalls = Metric<long>(api, "rag.agent.tool_calls");
        using var client = Client(api, db.IntegrationKey);

        foreach (var question in new[] { "Vilket datum är det? fake-tools:steps-2", "Vilket datum är det? fake-tools:always" })
        {
            using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
            {
                model = "bygg", stream = false, messages = new[] { new { role = "user", content = question } },
            }, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        }

        Tagged(runs, "outcome").ShouldBe(["answered", "limit_calls"]);
        runs.GetMeasurementSnapshot().ShouldAllBe(m => m.Tags["level"] != null && m.Tags["client_kind"] != null);
        steps.GetMeasurementSnapshot().Select(m => m.Value).ShouldBe([3L, 9L]);
        toolCalls.GetMeasurementSnapshot().Select(m => m.Value).ShouldBe([2L, 8L]);
    }

    [Fact]
    public async Task A_run_that_breaks_after_a_call_still_records_what_it_did()
    {
        // Tools design §6.10, §6.11: step 1 calls current_date, step 2 fails after the answer opened; the turn is
        // stream_interrupted and the run's calls are still recorded (here the built-in counter, which only the run's end records).
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls, () => new StubHandler(request =>
        {
            if (request.Headers.TryGetValues(GatewayHeaders.Step, out var step) && step.Single() != "agent-1")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }

            var first = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"current_date","arguments":"{}"}}]}}]}""" +
                    "\n\n" + """data: {"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""" + "\n\n" +
                    """data: {"choices":[],"usage":{"prompt_tokens":10,"completion_tokens":5}}""" + "\n\ndata: [DONE]\n\n",
                    System.Text.Encoding.UTF8, "text/event-stream"),
            };
            first.Headers.Add(GatewayHeaders.Residency, "Eu");
            return Task.FromResult(first);
        }));
        using var builtIn = Metric<long>(api, "rag.agent.builtin");
        using var client = Client(api, db.IntegrationKey);

        using var response = await client.PostAsJsonAsync("/v1/chat/completions",
            new { model = "bygg", stream = true, messages = new[] { new { role = "user", content = "Vilket datum är det?" } } }, Ct);

        var sse = await response.Content.ReadAsStringAsync(Ct);
        sse.ShouldContain("stream_interrupted");
        Tagged(builtIn, "tool", "outcome").ShouldBe(["current_date/ok"]);
        // §6.11: the aborted turn keeps its executed call as a chat."ToolCalls" row.
        var answerId = Guid.ParseExact(AnswerId(sse)["chatcmpl-".Length..], "N");
        (await EventuallyAsync(() => ToolCallRowsAsync(answerId), rows => rows.Count > 0)).ShouldBe([(0, "builtin:current_date", "ok")]);
    }

    [Fact]
    public async Task A_keep_alive_that_is_not_above_zero_stops_the_start()
    {
        // §6.7: a zero would ping in a tight loop and a negative value break every agent stream.
        await using var api = AgentHost(new ConcurrentQueue<RecordedRequest>(), keepAlive: "00:00:00");

        Should.Throw<Exception>(() => api.CreateClient()).ToString().ShouldContain(Kalla.Answering.Chat.ChatOptions.AgentKeepAliveInvalid);
    }

    /// <summary>The <c>chat."ToolCalls"</c> rows of the answer <paramref name="messageId"/>: index, tool name and outcome.</summary>
    private async Task<List<(int Index, string Tool, string Outcome)>> ToolCallRowsAsync(Guid messageId)
    {
        await using var connection = new Npgsql.NpgsqlConnection(db.Connection(RagDatabase.Api));
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT "CallIndex", "ToolName", "Outcome" FROM chat."ToolCalls" WHERE "MessageId" = $1 ORDER BY "CallIndex"
            """, connection) { Parameters = { new() { Value = messageId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<(int, string, string)>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetInt32(0), reader.GetString(1), reader.GetString(2)));
        }

        return rows;
    }

    [Fact]
    public async Task A_run_at_an_unknown_price_records_no_estimated_cost()
    {
        // §6.5, §10: a step of unknown price is charged the hard cap only to stop further tool steps; rag.agent.cost_usd records
        // known cost, so this run records none.
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls, priced: false);
        using var runs = Metric<long>(api, "rag.agent.runs");
        using var cost = Metric<double>(api, "rag.agent.cost_usd");
        using var client = Client(api, db.IntegrationKey);

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
        {
            model = "bygg", stream = false, messages = new[] { new { role = "user", content = "Vilket datum är det? fake-tools:steps-2" } },
        }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        runs.GetMeasurementSnapshot().ShouldHaveSingleItem();
        cost.GetMeasurementSnapshot().ShouldBeEmpty();
    }
}
