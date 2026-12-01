extern alias fakegateway;

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Kalla.Answering.Agent;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Retrieval;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using Kalla.TestKit;
using FakeChatScripts = fakegateway::Kalla.FakeGateway.FakeChatScripts;

namespace Kalla.Api.Tests;

/// <summary>
/// B-92 (tools design §6.1 step 11, §6.3, §6.5, §6.6, §6.8–§6.10): the agent loop over FakeGateway's scripted tool modes
/// (§11.2), with the built-ins <c>search_knowledge</c> (a stubbed search) and <c>current_date</c>: run-wide source numbers,
/// the call limit's final step, the cost reserve and the clock, the third identical call, a final step that still asks for
/// tools, and parallel calls beyond the budget.
/// </summary>
public sealed class AgentLoopTests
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
        // Output $20 per million, input free: the next step and the reserve each cost 1,024 × 20 / 1e6 = $0.02048, so $0.04097
        // allows the first step (0.04096) and none after it, once the first step's output tokens are spent.
        var (gateway, fake) = Fake();
        await using var _ = fake;
        var tool = new Counting("get_overview");
        var price = new ModelPricesEntry(0m, 0m, 20m);

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:always", [tool], AgentLimits.Defaults with { MaxCostUsd = 0.04097m }, _ => price) with
        {
            FinalMaxTokens = 1_024,
        }, Ct);

        (result.ToolCalls, result.LimitHit, result.CostUnknown).ShouldBe((1, true, false));
        gateway.Requests.Select(ToolChoiceOf).ShouldBe(["auto", "none"]);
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
