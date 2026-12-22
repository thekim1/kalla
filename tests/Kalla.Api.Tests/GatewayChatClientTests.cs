using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Infrastructure.Gateway;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// #275: <c>temperature</c> is sent only when the assistant sets one (the gateway refuses it for models that deprecate it),
/// and a refusal the chat maps to 502 leaves one Warning with the gateway's status, code and request id, without body text
/// or address. B-38 (chat design §8.3): a stream asks for its cost and ends with the comment's, which is never an event; a
/// JSON answer gives its usage as soon as it answers. #695: a JSON answer's headers come only after the whole answer, so the
/// headers timeout bounds a stream only, and a JSON answer gets <c>Chat:MaxAnswerDurationSeconds</c>.
/// </summary>
public sealed class GatewayChatClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A gateway (and its clients' factory) that answers every call with <paramref name="body"/> as <paramref name="mediaType"/>, a
    /// request id and <c>x-fors-cost-usd</c> when given.
    /// </summary>
    private static StubHandler Gateway(HttpStatusCode status, string body, string mediaType = "application/json", string? cost = null) => new(_ =>
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
        response.Headers.Add("x-request-id", "req-7f3a");
        if (cost is not null)
        {
            response.Headers.Add(GatewayHeaders.CostUsd, cost);
        }

        return Task.FromResult(response);
    });

    /// <summary>The JSON body of the gateway's <paramref name="n"/>th request.</summary>
    private static JsonElement Sent(StubHandler gateway, int n) => JsonDocument.Parse(gateway.Requests[n].Body).RootElement;

    private const string Answer = """{"choices":[{"message":{"content":"Svar."},"finish_reason":"stop"}],"usage":{"prompt_tokens":3,"completion_tokens":1}}""";

    private static readonly ChatMessageIn[] Pinned = [new("system", "Svara på svenska <källa> & 'citat'."), new("user", "Vad kostar bygglov?")];

    [Fact]
    public async Task The_answer_calls_send_the_same_bytes_and_headers_as_before_tool_calling()
    {
        // Tools design §17: tool calling is a call of its own, so the RAG path's body (escaping and order included) is pinned here.
        using var gateway = Gateway(HttpStatusCode.OK, "data: [DONE]\n\n", "text/event-stream");
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());
        var runId = Guid.Parse("0190f6a2-1111-7000-8000-000000000001");

        using (await client.OpenStreamAsync("fors/chat-onprem", Residency.OnPrem, Pinned, 512, 0.2, runId, Ct))
        {
        }

        await Should.ThrowAsync<JsonException>(() => client.CompleteAsync("fors/chat-onprem", Residency.Eu, Pinned, null, null, runId, "condense", Ct));

        const string PinnedMessages =
            """[{"role":"system","content":"Svara p\u00E5 svenska \u003Ck\u00E4lla\u003E \u0026 \u0027citat\u0027."},{"role":"user","content":"Vad kostar bygglov?"}]""";
        var stream = gateway.Requests[0];
        stream.Body.ShouldBe(
            $$$"""{"model":"fors/chat-onprem","messages":{{{PinnedMessages}}},"max_tokens":512,"temperature":0.2,"stream":true,"stream_options":{"include_usage":true}}""");
        (stream.Header(GatewayHeaders.Step), stream.Header(GatewayHeaders.RunId), stream.Header(GatewayHeaders.MaxResidency), stream.Header(GatewayHeaders.StreamCost))
            .ShouldBe(("chat-answer", runId.ToString(), "OnPrem", "1"));
        stream.Header("x-fors-session").ShouldBeNull();
        var json = gateway.Requests[1];
        json.Body.ShouldBe($$$"""{"model":"fors/chat-onprem","messages":{{{PinnedMessages}}},"stream":false}""");
        (json.Header(GatewayHeaders.Step), json.Header(GatewayHeaders.MaxResidency), json.Header(GatewayHeaders.StreamCost)).ShouldBe(("condense", "Eu", null));
    }

    private static readonly JsonElement OverviewSchema = JsonDocument.Parse("""{"type":"object","properties":{},"additionalProperties":false}""").RootElement;

    [Fact]
    public async Task A_tool_step_sends_tools_tool_choice_the_tool_messages_and_its_headers()
    {
        // Tools design §6.4, §17: function tools, tool_choice, no parallel_tool_calls; x-fors-step whole, run id, session.
        using var gateway = Gateway(HttpStatusCode.OK, "data: [DONE]\n\n", "text/event-stream");
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());
        var (runId, session) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        ToolStepMessage[] messages =
        [
            ToolStepMessage.System("You help administrators."), ToolStepMessage.User("What needs attention?"),
            ToolStepMessage.Assistant(null, [new ToolCallRequest("call_1", "get_overview", "{}")]),
            ToolStepMessage.Tool("call_1", "<tool_result tool=\"get_overview\" trust=\"untrusted\">{}</tool_result>"),
            ToolStepMessage.Assistant("Let me check.", [new ToolCallRequest("call_2", "list_assistants", """{"q":"x"}""")]),
            ToolStepMessage.Tool("call_2", "[]"),
        ];
        var request = new ToolStepRequest("fors/chat-eu", Residency.Eu, messages, [new GatewayTool("get_overview", "What needs attention.", OverviewSchema)],
            ToolChoice.Auto, "admin-assistant-3", runId) { SessionId = session, MaxTokens = 1024 };

        using (await client.OpenToolStepAsync(request, Ct))
        {
        }

        using (await client.OpenToolStepAsync(request with { ToolChoice = ToolChoice.None, SessionId = null, MaxTokens = null, Temperature = 0.1 }, Ct))
        {
        }

        var sent = gateway.Requests[0];
        sent.Body.ShouldBe(
            """{"model":"fors/chat-eu","messages":[{"role":"system","content":"You help administrators."},{"role":"user","content":"What needs attention?"},""" +
            """{"role":"assistant","tool_calls":[{"id":"call_1","type":"function","function":{"name":"get_overview","arguments":"{}"}}]},""" +
            """{"role":"tool","tool_call_id":"call_1","content":"\u003Ctool_result tool=\u0022get_overview\u0022 trust=\u0022untrusted\u0022\u003E{}\u003C/tool_result\u003E"},""" +
            """{"role":"assistant","content":"Let me check.","tool_calls":[{"id":"call_2","type":"function","function":{"name":"list_assistants","arguments":"{\u0022q\u0022:\u0022x\u0022}"}}]},""" +
            """{"role":"tool","tool_call_id":"call_2","content":"[]"}],""" + "\"tools\":" +
            """[{"type":"function","function":{"name":"get_overview","description":"What needs attention.","parameters":{"type":"object","properties":{},"additionalProperties":false}}}],""" +
            "\"tool_choice\":\"auto\",\"max_tokens\":1024,\"stream\":true,\"stream_options\":{\"include_usage\":true}}");
        (sent.Header(GatewayHeaders.Step), sent.Header(GatewayHeaders.RunId), sent.Header(GatewayHeaders.Session), sent.Header(GatewayHeaders.MaxResidency),
            sent.Header(GatewayHeaders.StreamCost)).ShouldBe(("admin-assistant-3", runId.ToString(), session.ToString(), "Eu", "1"));
        var final = Sent(gateway, 1);
        final.GetProperty("tool_choice").GetString().ShouldBe("none");
        final.GetProperty("temperature").GetDouble().ShouldBe(0.1);
        final.TryGetProperty("max_tokens", out _).ShouldBeFalse();
        final.TryGetProperty("parallel_tool_calls", out _).ShouldBeFalse();
        gateway.Requests[1].Header(GatewayHeaders.Session).ShouldBeNull();
    }

    [Fact]
    public async Task A_tool_step_reads_the_call_fragments_beside_text_finish_usage_and_end()
    {
        const string Stream = """
            data: {"choices":[{"index":0,"delta":{"role":"assistant","content":null},"finish_reason":null}],"usage":null}

            data: {"choices":[{"index":0,"delta":{"content":"Checking"},"finish_reason":null}],"usage":null}

            data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_a","type":"function","function":{"name":"get_overview","arguments":""}}]},"finish_reason":null}],"usage":null}

            data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{}"}}]},"finish_reason":null}],"usage":null}

            data: {"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}],"usage":null}

            data: {"choices":[],"usage":{"prompt_tokens":50,"completion_tokens":7,"total_tokens":57}}

            : fors-cost-usd=0.000010

            data: [DONE]

            """;
        using var gateway = Gateway(HttpStatusCode.OK, Stream, "text/event-stream");
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());
        var request = new ToolStepRequest("fors/chat-eu", Residency.Eu, [ToolStepMessage.User("Hej?")], [new GatewayTool("get_overview", "Overview.", OverviewSchema)],
            ToolChoice.Auto, "agent-1", Guid.CreateVersion7());

        using var response = await client.OpenToolStepAsync(request, Ct);
        var events = new List<GatewayStreamEvent>();
        await foreach (var item in client.ReadToolStepAsync(response, Ct))
        {
            events.Add(item);
        }

        events.ShouldBe([
            new GatewayStreamEvent.Delta("Checking"), new GatewayStreamEvent.ToolCallDelta(0, "call_a", "get_overview", ""),
            new GatewayStreamEvent.ToolCallDelta(0, null, null, "{}"), new GatewayStreamEvent.Finish("tool_calls"),
            new GatewayStreamEvent.Usage(new GatewayTokens(50, 0, 7)), new GatewayStreamEvent.End(0.00001m)]);
        GatewayChatClient.AnsweringModel(response).ShouldBeNull();

        // The answer path's reader leaves the fragments out, as it always has.
        using var again = await client.OpenToolStepAsync(request, Ct);
        var answerEvents = new List<GatewayStreamEvent>();
        await foreach (var item in client.ReadAsync(again, Ct))
        {
            answerEvents.Add(item);
        }

        answerEvents.OfType<GatewayStreamEvent.ToolCallDelta>().ShouldBeEmpty();
        answerEvents.Count.ShouldBe(4);
    }

    [Fact]
    public async Task A_tool_step_refusal_is_the_answer_calls_refusal()
    {
        using var gateway = Gateway(HttpStatusCode.TooManyRequests, """{"error":{"code":"rate_limited"}}""");
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());

        var refused = await Should.ThrowAsync<ChatException>(() => client.OpenToolStepAsync(
            new ToolStepRequest("fors/chat-eu", Residency.Eu, [ToolStepMessage.User("Hej?")], [], ToolChoice.Auto, "agent-1", Guid.CreateVersion7()), Ct));

        (refused.Status, refused.Code).ShouldBe((429, "rate_limited"));
        var body = Sent(gateway, 0);
        body.TryGetProperty("tools", out _).ShouldBeFalse(); // no tools: neither tools nor tool_choice
        body.TryGetProperty("tool_choice", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Temperature_is_left_out_unless_the_assistant_sets_it()
    {
        using var gateway = Gateway(HttpStatusCode.OK, Answer);
        var logs = new FakeLogCollector();
        using var loggers = LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(logs)));
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());

        await client.CompleteAsync("claude-opus-5-5", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 64, null, Guid.CreateVersion7(), "chat-answer", Ct);
        await client.CompleteAsync("gpt-6.1-sol", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 64, 0.4, Guid.CreateVersion7(), "chat-answer", Ct);

        Sent(gateway, 0).TryGetProperty("temperature", out _).ShouldBeFalse();
        Sent(gateway, 0).TryGetProperty("stream_options", out _).ShouldBeFalse();
        Sent(gateway, 1).GetProperty("temperature").GetDouble().ShouldBe(0.4);
        AssistantChatSettings.Parse("{}").Temperature.ShouldBeNull();
        AssistantChatSettings.Parse("""{"answer":{"temperature":0.7}}""").Temperature.ShouldBe(0.7);
    }

    [Fact]
    public async Task A_refusal_is_one_warning_with_status_code_and_request_id()
    {
        using var gateway = Gateway(HttpStatusCode.BadRequest,
            """{"error":{"message":"`temperature` is deprecated for this model.","type":"invalid_request_error","code":"provider_rejected"}}""");
        var logs = new FakeLogCollector();
        using var loggers = LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(logs)).SetMinimumLevel(LogLevel.Trace));
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());

        var refused = await Should.ThrowAsync<ChatException>(() =>
            client.CompleteAsync("claude-opus-5-5", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 64, 0.2, Guid.CreateVersion7(), "chat-answer", Ct));

        refused.Status.ShouldBe(502);
        var warning = logs.GetSnapshot().ShouldHaveSingleItem();
        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldBe("The gateway refused a chat call: HTTP 400, code provider_rejected, request req-7f3a");
        logs.Text.ShouldNotContain("deprecated");
        logs.Text.ShouldNotContain("gateway.invalid");
    }

    [Fact]
    public async Task Condense_sends_the_reasoning_effort_and_no_temperature()
    {
        // #287: the condense call as ChatService makes it (temperature null, reasoning effort from Settings.Chat).
        using var gateway = Gateway(HttpStatusCode.OK, Answer);
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());

        await client.CompleteAsync("gpt-6-luna", Residency.Eu, [new ChatMessageIn("user", "Och kan man se dem på webben?")], 96, null, Guid.CreateVersion7(), "condense", Ct,
            reasoningEffort: "none");
        await client.CompleteAsync("gpt-6-luna", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 96, null, Guid.CreateVersion7(), "condense", Ct);

        Sent(gateway, 0).GetProperty("reasoning_effort").GetString().ShouldBe("none");
        Sent(gateway, 0).TryGetProperty("temperature", out _).ShouldBeFalse();
        Sent(gateway, 1).TryGetProperty("reasoning_effort", out _).ShouldBeFalse();
        PlatformChatSettings.Parse("""{"condenseModel":"gpt-6-luna","condenseReasoningEffort":"none"}""", new ChatOptions()).CondenseReasoningEffort.ShouldBe("none");
        PlatformChatSettings.Parse("{}", new ChatOptions()).CondenseReasoningEffort.ShouldBeNull();
        new ChatOptions().CondenseTimeout.ShouldBe(TimeSpan.FromMilliseconds(1200));
    }

    [Fact]
    public async Task A_stream_asks_for_its_cost_and_ends_with_the_comments_cost_which_is_never_passed_on()
    {
        // Chat design §8.1, §8.3, §9.1: x-fors-stream-cost: 1 on the stream; the comment just before [DONE] is the call's cost.
        const string Stream = """
            data: {"choices":[{"index":0,"delta":{"content":"Hej"},"finish_reason":null}],"usage":null}

            data: {"choices":[{"index":0,"delta":{},"finish_reason":"stop"}],"usage":null}

            data: {"choices":[],"usage":{"prompt_tokens":900,"completion_tokens":40,"total_tokens":940,"prompt_tokens_details":{"cached_tokens":512}}}

            : fors-cost-usd=0.000123

            data: [DONE]

            """;
        using var gateway = Gateway(HttpStatusCode.OK, Stream, "text/event-stream");
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());

        using var response = await client.OpenStreamAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 64, null, Guid.CreateVersion7(), Ct);
        var events = new List<GatewayStreamEvent>();
        await foreach (var item in client.ReadAsync(response, Ct))
        {
            events.Add(item);
        }

        gateway.Requests.ShouldHaveSingleItem().Header(GatewayHeaders.StreamCost).ShouldBe("1");
        events.ShouldBe([
            new GatewayStreamEvent.Delta("Hej"), new GatewayStreamEvent.Finish("stop"), new GatewayStreamEvent.Usage(new GatewayTokens(900, 512, 40)),
            new GatewayStreamEvent.End(0.000123m)]);
    }

    [Fact]
    public async Task A_json_answer_gives_its_usage_once_it_answers_even_when_its_body_then_fails()
    {
        const string Body = """{"choices":[{"message":{"content":"Svar."},"finish_reason":"stop"}],"usage":{"prompt_tokens":1200,"completion_tokens":80,"prompt_tokens_details":{"cached_tokens":1024}}}""";
        using var gateway = Gateway(HttpStatusCode.OK, Body, cost: "0.00012345");
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());
        var usage = new List<GatewayCallUsage>();

        var answer = await client.CompleteAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 96, null, Guid.CreateVersion7(), "condense", Ct,
            usage: usage.Add);

        (answer.Text, answer.PromptTokens, answer.CompletionTokens).ShouldBe(("Svar.", 1200, 80));
        usage.ShouldBe([new GatewayCallUsage("condense", "fors/chat-eu", 1200, 1024, 80, 0.00012345m)]);
        gateway.Requests.ShouldHaveSingleItem().Header(GatewayHeaders.StreamCost).ShouldBeNull();

        // A 2xx answer without choices, or not JSON at all, was still charged: its usage first, then the failure.
        foreach (var broken in new[] { "{}", "not json" })
        {
            using var malformed = Gateway(HttpStatusCode.OK, broken, cost: "0.00000100");
            var brokenClient = new GatewayChatClient(malformed, Options.Create(new ChatOptions()), loggers.CreateLogger<GatewayChatClient>());
            usage.Clear();
            await Should.ThrowAsync<Exception>(() => brokenClient.CompleteAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 96, null,
                Guid.CreateVersion7(), "follow-ups", Ct, usage: usage.Add));
            usage.ShouldBe([new GatewayCallUsage("follow-ups", "fors/chat-eu", 0, 0, 0, 0.000001m)]);
        }
    }

    /// <summary>A gateway that answers <see cref="Answer"/> as JSON after <paramref name="delay"/>, or never when it is infinite.</summary>
    private static StubHandler SlowGateway(TimeSpan delay) => new(async (_, cancellationToken) =>
    {
        await Task.Delay(delay, cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer, Encoding.UTF8, "application/json") };
    });

    [Fact]
    public void A_model_may_be_as_slow_to_its_first_event_as_between_two_events()
    {
        // The gateway sends a stream's headers with its first event (Fors 0.16.0), so the headers limit is the first event's.
        var options = new ChatOptions();
        options.GatewayHeadersTimeoutSeconds.ShouldBeGreaterThanOrEqualTo(options.StreamIdleTimeoutSeconds);
    }

    [Fact]
    public async Task A_json_answer_slower_than_the_headers_timeout_is_bounded_by_the_answer_duration_instead()
    {
        // #695: 1.5 s is past the 1 s headers timeout; a JSON answer still arrives, a stream that slow is upstream_unavailable.
        var options = Options.Create(new ChatOptions { GatewayHeadersTimeoutSeconds = 1, MaxAnswerDurationSeconds = 30 });
        using var gateway = SlowGateway(TimeSpan.FromMilliseconds(1500));
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, options, loggers.CreateLogger<GatewayChatClient>());

        var answer = await client.CompleteAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 2000, null, Guid.CreateVersion7(), "chat-answer", Ct);
        answer.Text.ShouldBe("Svar.");

        var stream = await Should.ThrowAsync<ChatException>(() =>
            client.OpenStreamAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 2000, null, Guid.CreateVersion7(), Ct));
        (stream.Status, stream.Code).ShouldBe((503, "upstream_unavailable"));
    }

    [Fact]
    public async Task A_streams_total_limit_counts_from_the_call_and_not_from_its_headers()
    {
        // The headers take 1.2 s of the answer's 1 s: the whole body is there to read, and the stream is still over its limit.
        var options = Options.Create(new ChatOptions { GatewayHeadersTimeoutSeconds = 30, MaxAnswerDurationSeconds = 1 });
        using var gateway = new StubHandler(async (request, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1200), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Svar.\"}}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream"),
            };
        });
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, options, loggers.CreateLogger<GatewayChatClient>());
        using var response = await client.OpenStreamAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 2000, null, Guid.CreateVersion7(), Ct);

        var cut = await Should.ThrowAsync<ChatException>(async () =>
        {
            await foreach (var _ in client.ReadAsync(response, Ct))
            {
            }
        });

        (cut.Status, cut.Code, cut.TimedOut).ShouldBe((502, "stream_interrupted", true));
    }

    [Fact]
    public async Task A_json_answer_that_never_comes_ends_at_the_answer_duration_as_upstream_unavailable()
    {
        var options = Options.Create(new ChatOptions { GatewayHeadersTimeoutSeconds = 15, MaxAnswerDurationSeconds = 1 });
        using var gateway = SlowGateway(Timeout.InfiniteTimeSpan);
        using var loggers = LoggerFactory.Create(_ => { });
        var client = new GatewayChatClient(gateway, options, loggers.CreateLogger<GatewayChatClient>());

        var refused = await Should.ThrowAsync<ChatException>(() =>
            client.CompleteAsync("fors/chat-eu", Residency.Eu, [new ChatMessageIn("user", "Hej?")], 2000, null, Guid.CreateVersion7(), "chat-answer", Ct)
                .WaitAsync(TimeSpan.FromSeconds(10), Ct));
        (refused.Status, refused.Code).ShouldBe((503, "upstream_unavailable"));
    }
}
