extern alias fakegateway;

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Kalla.Answering.Agent;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Retrieval;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using ToolCallRequest = Kalla.Answering.Chat.ToolCallRequest;
using Kalla.TestKit;
using FakeChatScripts = fakegateway::Kalla.FakeGateway.FakeChatScripts;

namespace Kalla.Api.Tests;

/// <summary>
/// B-92 (tools design §6.1 step 11, §6.3, §6.5, §6.6, §6.8–§6.10): the agent loop over FakeGateway's scripted tool modes
/// (§11.2), with the built-ins <c>search_knowledge</c> (a stubbed search) and <c>current_date</c>: run-wide source numbers,
/// the call limit's final step, the cost reserve and the clock, the third identical call, a final step that still asks for
/// tools, and parallel calls beyond the budget.
/// </summary>
public sealed partial class AgentLoopTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Model = "fors/chat-onprem";

    /// <summary>A price that makes a step cost little (input and output $0.10 per million).</summary>
    private static readonly ModelPricesEntry Cheap = new(0.10m, null, 0.10m);

    /// <summary>
    /// A gateway that passes every chat call to a FakeGateway (with <paramref name="scripts"/> as <c>FakeGateway:ChatScripts:*</c>)
    /// as the on-prem key, and records it.
    /// </summary>
    private static (StubHandler Gateway, WebApplicationFactory<fakegateway::Program> Fake) Fake(params (string Step, string Script)[] scripts)
    {
        var fake = FakeGateway.Create(web =>
        {
            web.UseSetting("FakeGateway:Keys:OnPrem", FakeGateway.OnPremKey);
            foreach (var (step, script) in scripts)
            {
                web.UseSetting($"{FakeChatScripts.SectionName}:{step}", script);
            }
        });
        var client = fake.CreateClient();
        var gateway = new StubHandler(async (request, ct) =>
        {
            using var copy = new HttpRequestMessage(request.Method, "/v1/chat/completions")
            {
                Content = new StringContent(await request.Content!.ReadAsStringAsync(ct), Encoding.UTF8, "application/json"),
            };
            foreach (var header in request.Headers.Where(h => h.Key.StartsWith("x-fors-", StringComparison.OrdinalIgnoreCase)))
            {
                copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            copy.Headers.Authorization = new AuthenticationHeaderValue("Bearer", FakeGateway.OnPremKey);
            return await client.SendAsync(copy, HttpCompletionOption.ResponseHeadersRead, ct);
        });
        return (gateway, fake);
    }

    private static GatewayChatClient Client(IHttpClientFactory gateway) =>
        new(gateway, Options.Create(new ChatOptions()), LoggerFactory.Create(_ => { }).CreateLogger<GatewayChatClient>());

    private static AgentLoopRequest Request(string question, IReadOnlyList<IAgentTool> tools, AgentLimits? limits = null, Func<string, ModelPricesEntry?>? price = null,
        Func<TimeSpan>? elapsed = null) =>
        new(Model, Residency.OnPrem, Guid.CreateVersion7(), [ToolStepMessage.System(AgentPrompt.Frame("Bygglovsguiden", false, false)), ToolStepMessage.User(question)], tools,
            limits ?? AgentLimits.Defaults, AgentTurn.DefaultContextTokens, 512, price ?? (_ => Cheap), elapsed ?? (() => TimeSpan.Zero));

    private static JsonElement Body(RecordedRequest request) => JsonDocument.Parse(request.Body).RootElement;

    private static string? ToolChoiceOf(RecordedRequest request) => Body(request).TryGetProperty("tool_choice", out var c) ? c.GetString() : null;

    private static RetrievedChunk Chunk(int rank, Guid document, string title) =>
        new(rank, Guid.NewGuid(), document, [], "Text om " + title + ".", "Bygglov › " + title, null, null, 1.0 / rank, new ChunkScores(null, null, null, null, null, null), null,
            Guid.Empty, "bygglov", "public", new Citation(document, title, null, "https://www.umea.se/" + title.ToLowerInvariant(), null, "web", "page", "text/html", "sv", null));

    private static RetrievalResult Result(params RetrievedChunk[] chunks) =>
        new(chunks, [], new Coverage(CoverageStatus.Ok, 0.2, 0.5, null, null), null, 1, new RetrievalTimings(0, 0, 0, 0, 0, 0));

    /// <summary>A tool without arguments that counts its runs.</summary>
    private sealed class Counting(string name) : IAgentTool
    {
        private int _runs;

        public int Runs => _runs;

        public GatewayTool Definition { get; } = new(name, name, CurrentDateSchema);

        public Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _runs);
            return Task.FromResult<Func<string>>(() => "run " + n);
        }
    }

    private static readonly JsonElement CurrentDateSchema = JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement;

    [Fact]
    public async Task A_turn_with_two_search_knowledge_steps_cites_with_run_wide_numbers()
    {
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var prefetchA = Chunk(1, a, "Altan");
        var prefetch = Result(prefetchA);
        var sources = new RunSources([new PromptSource(1, prefetchA.Citation, [prefetchA])], prefetch, "Utdrag ur kommunens dokument.", "Förenklad sökning.");
        var searches = new Dictionary<string, RetrievalResult>
        {
            ["altan"] = Result(Chunk(1, b, "Plank"), Chunk(2, a, "Altan")),
            ["plank"] = Result(Chunk(1, c, "Mur"), Chunk(2, b, "Plank")),
        };
        var asked = new List<RetrievalRequest>();
        var search = new SearchKnowledgeTool((request, _) =>
        {
            lock (asked)
            {
                asked.Add(request);
            }

            return Task.FromResult(searches[request.Query]);
        }, sources, new Dictionary<string, Guid> { ["bygglov"] = Guid.NewGuid() }, Guid.NewGuid(), Guid.NewGuid());
        var (gateway, fake) = Fake(("agent", """
            [[{"name":"search_knowledge","arguments":{"query":"altan"}}],[{"name":"search_knowledge","arguments":{"query":"plank","top_k":3}}],"En altan [1] och en mur [3]."]
            """));
        await using var _ = fake;
        var usage = new List<GatewayCallUsage>();

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("Behöver jag bygglov för en altan?", [search, new CurrentDateTool(TimeProvider.System)]) with
        {
            Usage = usage.Add,
        }, Ct);

        result.Text.ShouldBe("En altan [1] och en mur [3].");
        (result.Steps, result.ToolCalls, result.LimitHit).ShouldBe((3, 2, false));
        gateway.Requests.Select(r => r.Header(GatewayHeaders.Step)).ShouldBe(["agent-1", "agent-2", "agent-3"]);
        usage.Select(u => u.Step).ShouldBe(["agent-1", "agent-2", "agent-3"]);
        asked.Select(r => (r.Query, r.TopK, r.Expand, r.AllowDegraded)).ShouldBe([("altan", 6, ExpandMode.Section, true), ("plank", 3, ExpandMode.Section, true)]);
        // The first search: the prefetched document keeps 1, the new one gets 2; the second: Plank keeps 2, Mur gets 3.
        result.Calls[0].Result.ShouldContain("<source n=\"2\" title=\"Plank\"");
        result.Calls[0].Result.ShouldContain("<source n=\"1\" title=\"Altan\"");
        result.Calls[1].Result.ShouldContain("<source n=\"3\" title=\"Mur\"");
        result.Calls[1].Result.ShouldContain("<source n=\"2\" title=\"Plank\"");
        // The last request carries both steps' calls and tool messages in order.
        var messages = Body(gateway.Requests[2]).GetProperty("messages");
        messages.EnumerateArray().Select(m => m.GetProperty("role").GetString()).ShouldBe(["system", "user", "assistant", "tool", "assistant", "tool"]);

        // The final answer through the RAG answer's transducer over the run-wide sources: [1] is Altan, [3] is Mur, renumbered 1 and 2.
        var transducer = new AnswerTransducer(sources.Sources, ["umea.se"]);
        transducer.Feed(result.Text);
        transducer.Flush();
        transducer.Cited.Select(s => s.Citation.Title).ShouldBe(["Altan", "Mur"]);
        sources.Merged()!.Results.Select(r => r.DocumentId).Distinct().Count().ShouldBe(3);
    }

    [Fact]
    public async Task The_ninth_call_gets_the_final_step_with_tool_choice_none_and_the_note()
    {
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("Vad händer? fake-tools:always", [tool]), Ct);

        (result.ToolCalls, result.LimitHit, result.Steps).ShouldBe((8, true, 9));
        result.Text.ShouldBe(FakeChatScripts.FinalAnswer(8));
        gateway.Requests.Count.ShouldBe(9);
        gateway.Requests.Take(8).Select(ToolChoiceOf).ShouldAllBe(c => c == "auto");
        ToolChoiceOf(gateway.Requests[8]).ShouldBe("none");
        var last = Body(gateway.Requests[8]).GetProperty("messages");
        last[last.GetArrayLength() - 1].GetProperty("content").GetString().ShouldBe(AgentLimits.FinalStepNote);
        // "always" makes the same call every step: from the third on it is answered without running (§6.10).
        tool.Runs.ShouldBe(2);
        result.Calls.Skip(2).ShouldAllBe(c => c.Outcome == AgentCallOutcomes.Repeated && c.Result == AgentToolTexts.Repeated);
    }

    [Fact]
    public async Task The_third_identical_call_is_not_executed()
    {
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:repeat", [tool]), Ct);

        tool.Runs.ShouldBe(2);
        result.Calls.Select(c => c.Outcome).ShouldBe([AgentCallOutcomes.Ok, AgentCallOutcomes.Ok, AgentCallOutcomes.Repeated]);
        result.Text.ShouldBe(FakeChatScripts.ScriptedAnswer(3));
        var fourth = Body(gateway.Requests[3]).GetProperty("messages");
        fourth[fourth.GetArrayLength() - 1].GetProperty("content").GetString().ShouldBe(AgentToolTexts.Repeated);
    }

    [Fact]
    public async Task The_cost_reserve_ends_the_loop_after_one_step()
    {
        // §6.5: output $20 per million, input free. The floor costs 2,000 × 20 / 1e6 = $0.04 and a step must still buy 256
        // tokens ($0.00512), so $0.04512 allows the first step with max_tokens 256 and none after it, once that step's output
        // tokens are spent. The final step gets what the limit leaves, never less than the floor.
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");
        var price = new ModelPricesEntry(0m, 0m, 20m);

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:always", [tool], AgentLimits.Defaults with { MaxCostUsd = 0.04512m }, _ => price) with
        {
            OutputLimit = null,
        }, Ct);

        (result.ToolCalls, result.LimitHit, result.CostUnknown).ShouldBe((1, true, false));
        gateway.Requests.Select(ToolChoiceOf).ShouldBe(["auto", "none"]);
        Body(gateway.Requests[0]).GetProperty("max_tokens").GetInt32().ShouldBe(256);
        Body(gateway.Requests[1]).GetProperty("max_tokens").GetInt32().ShouldBeInRange(2_000, 2_256);
    }

    [Fact]
    public async Task An_ordinary_price_makes_tool_steps_at_the_default_limit()
    {
        // #1291/#1299: $3 / $15 per million with the $0.05 default and R = 16,384. The old reserve (R × output price = $0.25) sent
        // the first step to the final one; now the loop calls the tool and every step's max_tokens is what the limit leaves.
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");
        var price = new ModelPricesEntry(3m, null, 15m);

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:always", [tool], price: _ => price) with { OutputLimit = 16_384 }, Ct);

        result.ToolCalls.ShouldBeGreaterThan(0);
        tool.Runs.ShouldBeGreaterThan(0);
        ToolChoiceOf(gateway.Requests[0]).ShouldBe("auto");
        Body(gateway.Requests[0]).GetProperty("max_tokens").GetInt32().ShouldBeInRange(256, 16_383);
        ToolChoiceOf(gateway.Requests[^1]).ShouldBe("none");
        Body(gateway.Requests[^1]).GetProperty("max_tokens").GetInt32().ShouldBeGreaterThanOrEqualTo(2_000);
    }

    [Fact]
    public async Task An_unknown_price_fails_closed_to_the_final_step()
    {
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:always", [tool], price: _ => null), Ct);

        (result.ToolCalls, result.LimitHit, result.CostUnknown, tool.Runs).ShouldBe((0, true, true, 0));
        gateway.Requests.Select(ToolChoiceOf).ShouldBe(["none"]);
        result.Text.ShouldBe(FakeChatScripts.FinalAnswer(0));
    }

    [Fact]
    public async Task The_60_second_clock_ends_the_loop()
    {
        // 51 s after receipt the next step's 8 s estimate still fits 60 s; at 53 s it does not.
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");
        var clock = new Queue<TimeSpan>([TimeSpan.FromSeconds(51), TimeSpan.FromSeconds(53)]);

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:always", [tool], elapsed: () => clock.Count > 1 ? clock.Dequeue() : clock.Peek()), Ct);

        (result.ToolCalls, result.LimitHit).ShouldBe((1, true));
        gateway.Requests.Select(ToolChoiceOf).ShouldBe(["auto", "none"]);
    }

    [Fact]
    public async Task Calls_beyond_the_budget_are_answered_with_the_limit_text_and_results_keep_the_call_order()
    {
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tools = new[] { new Counting("get_a"), new Counting("get_b") };

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:parallel-5", tools, AgentLimits.Defaults with { MaxToolCalls = 3, MaxParallelCalls = 2 }), Ct);

        result.Calls.Select(c => c.Name).ShouldBe(["get_a", "get_b", "get_a", "get_b", "get_a"]);
        result.Calls.Select(c => c.Outcome).ShouldBe([AgentCallOutcomes.Ok, AgentCallOutcomes.Ok, AgentCallOutcomes.Ok, AgentCallOutcomes.LimitReached, AgentCallOutcomes.LimitReached]);
        result.ToolCalls.ShouldBe(3);
        var messages = Body(gateway.Requests[1]).GetProperty("messages").EnumerateArray().Where(m => m.GetProperty("role").GetString() == "tool").ToList();
        messages.Select(m => m.GetProperty("tool_call_id").GetString()).ShouldBe(result.Calls.Select(c => c.Id));
        // Three calls spent: the next step is the final one.
        ToolChoiceOf(gateway.Requests[1]).ShouldBe("none");
    }

    [Fact]
    public async Task Malformed_and_unknown_calls_are_answered_and_counted()
    {
        var (gateway, fake) = Fake();
        await using var _ = fake;

        var invalid = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:invalid-arguments", [new Counting("get_overview")]), Ct);
        var unknown = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:unknown-tool", [new Counting("get_overview")]), Ct);

        (invalid.Calls.Single().Outcome, invalid.Calls.Single().Result, invalid.ToolCalls).ShouldBe((AgentCallOutcomes.InvalidArguments, AgentToolTexts.InvalidJson, 1));
        (unknown.Calls.Single().Outcome, unknown.Calls.Single().Result, unknown.ToolCalls).ShouldBe((AgentCallOutcomes.Denied, AgentToolTexts.Denied, 1));
        // The next step's history carries the call cleaned: arguments that cannot run go back as {} (#1255 review, point 2).
        var echoed = Body(gateway.Requests[1]).GetProperty("messages").EnumerateArray().Single(m => m.TryGetProperty("tool_calls", out var _))
            .GetProperty("tool_calls")[0].GetProperty("function");
        (echoed.GetProperty("name").GetString(), echoed.GetProperty("arguments").GetString()).ShouldBe(("get_overview", "{}"));
    }

    /// <summary>SSE of one step: optional text, then the given call fragments, finishing with <c>tool_calls</c>, or text alone.</summary>
    private static string Sse(string? text, params object[] calls)
    {
        var sse = new StringBuilder("data: {\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\"}}]}\n\n");
        if (text is not null)
        {
            sse.Append("data: ").Append(JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { content = text } } } })).Append("\n\n");
        }

        foreach (var call in calls)
        {
            sse.Append("data: ").Append(JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { tool_calls = new[] { call } } } } })).Append("\n\n");
        }

        sse.Append("data: ").Append(JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { }, finish_reason = calls.Length > 0 ? "tool_calls" : "stop" } } }))
            .Append("\n\n");
        sse.Append("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}\n\ndata: [DONE]\n\n");
        return sse.ToString();
    }

    /// <summary>A gateway that answers its <c>n</c>th call with <paramref name="steps"/>[n] (the last one repeats).</summary>
    private static StubHandler Scripted(params string[] steps)
    {
        var n = 0;
        return new StubHandler(_ =>
        {
            var body = steps[Math.Min(Interlocked.Increment(ref n) - 1, steps.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") });
        });
    }

    [Fact]
    public async Task A_call_without_a_name_is_echoed_with_the_unknown_name_and_empty_arguments()
    {
        using var gateway = Scripted(Sse(null, new { index = 0, id = "call_a", type = "function", function = new { arguments = "{\"q\":" } }), Sse("Svar."));

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("Fråga", [new Counting("get_overview")]), Ct);

        (result.Calls.Single().Outcome, result.Calls.Single().Result).ShouldBe((AgentCallOutcomes.InvalidArguments, AgentToolTexts.InvalidJson));
        var echoed = Body(gateway.Requests[1]).GetProperty("messages")[2].GetProperty("tool_calls")[0];
        (echoed.GetProperty("id").GetString(), echoed.GetProperty("function").GetProperty("name").GetString(), echoed.GetProperty("function").GetProperty("arguments").GetString())
            .ShouldBe(("call_a", AgentLoop.UnknownToolName, "{}"));
    }

    [Fact]
    public async Task A_search_keeps_the_requests_topics_so_a_topic_limited_turn_stays_limited()
    {
        // Decisions "Topics per request": the prefetch searched with the asked topics; every search the model makes does too.
        var asked = new List<RetrievalRequest>();
        var search = new SearchKnowledgeTool((request, _) =>
        {
            lock (asked)
            {
                asked.Add(request);
            }

            return Task.FromResult(Result());
        }, new RunSources([], null, "n", "d"), new Dictionary<string, Guid> { ["bygglov"] = Guid.NewGuid() }, Guid.NewGuid(), Guid.NewGuid())
        {
            Topics = ["altan"],
        };
        using var gateway = Scripted(
            Sse(null, new { index = 0, id = "c1", type = "function", function = new { name = "search_knowledge", arguments = "{\"query\":\"plank\",\"collections\":[\"bygglov\"]}" } }),
            Sse("Svar."));

        await new AgentLoop(Client(gateway)).RunAsync(Request("Fråga", [search]), Ct);

        asked.Single().Topics.ShouldBe(["altan"]);
    }

    [Fact]
    public async Task A_refused_or_failing_tool_is_unavailable_logged_by_type_and_the_turn_goes_on()
    {
        var logs = new FakeLogCollector();
        using var loggers = LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(logs)));
        var search = new SearchKnowledgeTool((_, _) => throw new RetrievalDeniedException(503, "search_unavailable"), new RunSources([], null, "n", "d"),
            new Dictionary<string, Guid>(), Guid.NewGuid(), Guid.NewGuid());
        using var gateway = Scripted(
            Sse(null, new { index = 0, id = "c1", type = "function", function = new { name = "search_knowledge", arguments = "{\"query\":\"hemligt\"}" } },
                new { index = 1, id = "c2", type = "function", function = new { name = "get_broken", arguments = "{}" } }),
            Sse("Svar utan underlag."));

        var result = await new AgentLoop(Client(gateway), loggers.CreateLogger<AgentLoop>()).RunAsync(Request("Fråga", [search, new Throwing("get_broken")]), Ct);

        result.Text.ShouldBe("Svar utan underlag.");
        result.Calls.Select(c => (c.Outcome, c.Result)).ShouldBe([(AgentCallOutcomes.Unavailable, AgentToolTexts.Unavailable), (AgentCallOutcomes.Unavailable, AgentToolTexts.Unavailable)]);
        var lines = logs.GetSnapshot().Select(l => l.Message).ToList();
        lines.ShouldContain("An agent tool failed: search_knowledge, RetrievalDeniedException, step 1");
        lines.ShouldContain("An agent tool failed: get_broken, InvalidOperationException, step 1");
        lines.ShouldAllBe(l => !l.Contains("hemligt") && !l.Contains("secret detail"));
    }

    /// <summary>A tool that throws with a message that must never reach a log.</summary>
    private sealed class Throwing(string name) : IAgentTool
    {
        public GatewayTool Definition { get; } = new(name, name, CurrentDateSchema);

        public Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct) => throw new InvalidOperationException("secret detail");
    }

    /// <summary>A tool that returns <paramref name="length"/> characters in lines of 99 and a line break.</summary>
    private sealed class Long(string name, int length) : IAgentTool
    {
        public GatewayTool Definition { get; } = new(name, name, CurrentDateSchema);

        public Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct) =>
            Task.FromResult<Func<string>>(() => string.Concat(Enumerable.Repeat(new string('x', 99) + "\n", length / 100)));
    }

    [Fact]
    public async Task A_result_is_cut_at_16000_characters_and_the_run_keeps_48000()
    {
        // Four results of 20,000 characters: each cut to 16,000 (at a line, with the marker); 64,000 together, so the oldest goes.
        var (gateway, fake) = Fake();
        await using var _ = fake;

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:parallel-4", [new Long("get_a", 20_000), new Long("get_b", 20_000)]), Ct);

        result.Calls.ShouldAllBe(c => c.Result.Length <= AgentLoop.MaxResultChars && c.Result.EndsWith("\n" + AgentToolTexts.Cut, StringComparison.Ordinal));
        var tools = Body(gateway.Requests[1]).GetProperty("messages").EnumerateArray().Where(m => m.GetProperty("role").GetString() == "tool")
            .Select(m => m.GetProperty("content").GetString()!).ToList();
        tools.Count.ShouldBe(4);
        tools[0].ShouldBe(AgentToolTexts.Omitted);
        tools.Skip(1).ShouldAllBe(t => t != AgentToolTexts.Omitted);
        tools.Sum(t => t.Length).ShouldBeLessThanOrEqualTo(AgentLoop.MaxRunResultChars);
    }

    [Fact]
    public void Fit_replaces_the_oldest_tool_results_then_drops_history_never_the_system_or_the_question()
    {
        var big = new string('x', 3_000); // ≈ 1,004 tokens each
        List<ToolStepMessage> messages =
        [
            ToolStepMessage.System("system"), ToolStepMessage.User("history " + big), ToolStepMessage.Assistant("answer " + big), ToolStepMessage.User("question"),
            ToolStepMessage.Assistant(null, [new ToolCallRequest("c1", "t", "{}")]), ToolStepMessage.Tool("c1", big),
            ToolStepMessage.Assistant(null, [new ToolCallRequest("c2", "t", "{}")]), ToolStepMessage.Tool("c2", big),
        ];

        // Room for one big text: both results go first (the oldest first), then both history messages.
        var question = AgentLoop.Fit(messages, 3, 1_000);
        question.ShouldBe(1);
        messages.Select(m => m.Role).ShouldBe(["system", "user", "assistant", "tool", "assistant", "tool"]);
        messages[1].Text.ShouldBe("question");
        messages.Where(m => m.Role == "tool").ShouldAllBe(m => m.Text == AgentToolTexts.Omitted);

        // Enough room: nothing changes.
        List<ToolStepMessage> small = [ToolStepMessage.System("s"), ToolStepMessage.User("q"), ToolStepMessage.Tool("c", "r")];
        AgentLoop.Fit(small, 1, 1_000).ShouldBe(1);
        small[2].Text.ShouldBe("r");
    }

    [Fact]
    public async Task Cancelling_the_turn_cancels_a_running_tool_and_the_run()
    {
        var (gateway, fake) = Fake();
        await using var _ = fake;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var tool = new Hanging("get_overview", cancel);

        await Should.ThrowAsync<OperationCanceledException>(() => new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:always", [tool]), cancel.Token));
        tool.Cancelled.ShouldBeTrue();
    }

    /// <summary>A tool that cancels the turn once it runs and waits until it is cancelled.</summary>
    private sealed class Hanging(string name, CancellationTokenSource turn) : IAgentTool
    {
        public bool Cancelled { get; private set; }

        public GatewayTool Definition { get; } = new(name, name, CurrentDateSchema);

        public async Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct)
        {
            await turn.CancelAsync();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }

            return () => "never";
        }
    }

    [Fact]
    public void A_search_result_stays_within_4000_estimated_tokens()
    {
        // Ten documents of 3,000 characters: whole documents while they fit in 12,000 characters (4,000 tokens × 3).
        var sources = new RunSources([], null, "n", "d");
        var chunks = Enumerable.Range(1, 10).Select(i => Chunk(i, Guid.NewGuid(), "Dokument" + i) with { Text = new string('y', 3_000) }).ToArray();

        var block = sources.Add(Result(chunks), SearchKnowledgeTool.MaxResultTokens * PromptBuilder.CharsPerToken);

        PromptBuilder.Tokens(block).ShouldBeLessThanOrEqualTo(SearchKnowledgeTool.MaxResultTokens + 100);
        sources.Sources.Count.ShouldBe(3);
        sources.Sources.Select(s => s.Number).ShouldBe([1, 2, 3]);
    }

    /// <summary>A gateway whose every step writes <paramref name="text"/> and then asks for a call, even with <c>tool_choice: "none"</c>.</summary>
    private static StubHandler Defiant(string text) => new(_ =>
    {
        var sse = new StringBuilder("data: {\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\"}}]}\n\n");
        if (text.Length > 0)
        {
            sse.Append("data: ").Append(JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { content = text } } } })).Append("\n\n");
        }

        sse.Append("""data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_x","type":"function","function":{"name":"get_overview","arguments":"{}"}}]}}]}""").Append("\n\n");
        sse.Append("""data: {"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""").Append("\n\n");
        sse.Append("""data: {"choices":[],"usage":{"prompt_tokens":10,"completion_tokens":5}}""").Append("\n\ndata: [DONE]\n\n");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sse.ToString(), Encoding.UTF8, "text/event-stream") });
    });

    [Theory]
    [InlineData("Det jag har hittills: bygglov krävs.")]
    [InlineData("")]
    public async Task A_final_step_that_asks_for_tools_delivers_its_text_or_the_fixed_sentence(string text)
    {
        using var gateway = Defiant(text);
        var tool = new Counting("get_overview");

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("Fråga", [tool], AgentLimits.Defaults with { MaxToolCalls = 1 }), Ct);

        // One tool step (its call ran), then the final step: its call is ignored.
        (tool.Runs, result.Steps, result.FinishReason).ShouldBe((1, 2, "stop"));
        ToolChoiceOf(gateway.Requests[1]).ShouldBe("none");
        result.Text.ShouldBe(text);
        var links = """{"links":[{"title":"Kontaktcenter","url":"https://www.umea.se/kontakt"}]}""";
        AgentAnswerStrategy.NoAnswerText(result.Text, links, null).ShouldBe(text.Length > 0
            ? null
            : AgentAnswerStrategy.NoAnswer + "\n\n- [Kontaktcenter](https://www.umea.se/kontakt)");
    }

    [Fact]
    public void Current_date_gives_the_day_week_and_working_days_in_Stockholm()
    {
        // Thursday 12 November 2026, 09:14 in Stockholm (UTC+1); ten working days on is 26 November.
        var now = new DateTimeOffset(2026, 11, 12, 8, 14, 0, TimeSpan.Zero);

        CurrentDateTool.Result(now, 10).ShouldBe(
            """{"date":"2026-11-12","weekday":"torsdag","iso_week":46,"time":"09:14","time_zone":"Europe/Stockholm","is_working_day":true,"result_date":"2026-11-26"}""");
        CurrentDateTool.Result(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero), null).ShouldContain("\"is_working_day\":false");
    }

    [Fact]
    public async Task Built_in_arguments_outside_their_schema_are_invalid_arguments()
    {
        var date = new CurrentDateTool(TimeProvider.System);
        var search = new SearchKnowledgeTool((_, _) => Task.FromResult(Result()), new RunSources([], null, "n", "d"), new Dictionary<string, Guid> { ["bygglov"] = Guid.NewGuid() },
            Guid.NewGuid(), Guid.NewGuid());

        foreach (var (tool, arguments) in new (IAgentTool, string)[]
                 {
                     (date, """{"add_working_days":251}"""), (date, """{"days":1}"""), (search, "{}"), (search, """{"query":"a","top_k":11}"""),
                     (search, """{"query":"a","collections":["annan"]}"""), (search, """{"query":"a","modified_after":"12/11/2026"}"""),
                 })
        {
            using var json = JsonDocument.Parse(arguments);
            await Should.ThrowAsync<AgentToolArgumentException>(() => tool.RunAsync(json.RootElement.Clone(), Ct), arguments);
        }

        using var empty = JsonDocument.Parse("""{"query":"altan"}""");
        (await search.RunAsync(empty.RootElement.Clone(), Ct))().ShouldBe("Inga träffar i kunskapsbanken för den sökningen.");
        search.Definition.Parameters.GetProperty("properties").GetProperty("collections").GetProperty("items").GetProperty("enum")[0].GetString().ShouldBe("bygglov");
    }
}
