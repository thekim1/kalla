using System.Text.Json;
using Kalla.Answering.Agent;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Tools.Execution;
using ModelContextProtocol.Protocol;

namespace Kalla.Api.Tests;

/// <summary>
/// The addresses of a run's own tool results on their way to the answer (tools design §6.8): each call's are handed on before the
/// text of the next step, from an <c>ok</c> result of the hub only; and the frame's line that says what the model may write (§6.2).
/// </summary>
public sealed partial class AgentLoopTests
{
    private const string EventLink = "https://alltomvasterbotten.se/evenemang/prova-pa/";

    /// <summary>What a run hands on, in order: <c>text:…</c> and <c>links:…</c>.</summary>
    private sealed class OrderSink : IAgentStreamSink
    {
        public List<string> Items { get; } = [];

        void IAgentStreamSink.Opened()
        {
        }

        public void Status(string description, bool done)
        {
        }

        public void Text(string text) => Items.Add("text:" + text);

        public void Links(IReadOnlyList<string> addresses) => Items.Add("links:" + string.Join(' ', addresses));
    }

    /// <summary>The hub's outcome for a server's result with <paramref name="structured"/>, whose text is the same JSON.</summary>
    private static ToolCallOutcome Outcome(string structured, string outcome = ToolCallOutcomes.Ok)
    {
        var server = new ToolServerEntry(Guid.NewGuid(), "kommun", "Kommunen", ToolServerStates.Active, Classification.Internal, Classification.Public, Residency.OnPrem,
            ContainsThirdPartyText: true);
        var result = CallResultNormaliser.Normalise(new CallToolResult { Content = [], StructuredContent = JsonDocument.Parse(structured).RootElement }, FeeTool, server, 16_000);
        return new ToolCallOutcome(outcome, result.ModelText, result.Structured, false, 40, 12, Classification.Public, null);
    }

    private static async Task<List<string>> ItemsAsync(Func<int, ToolCallOutcome> answer, string script)
    {
        var (gateway, fake) = Fake(("links", script));
        await using var _ = fake;
        var sink = new OrderSink();
        var hub = new RecordingHub { Answer = call => answer(call.Context.CallIndex) };
        await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:links Vad händer?", RunTools(World(direct: true, skill: false), hub)) with { Sink = sink }, Ct);
        return sink.Items;
    }

    [Fact]
    public async Task A_results_addresses_are_handed_on_before_the_text_of_the_next_step()
    {
        var items = await ItemsAsync(index => Outcome($$"""{"events":[{"url":"https://a.example/{{index}}"}]}"""),
            """[[{"name":"kommun_calculate_fee","arguments":{"quantity":1}},{"name":"kommun_calculate_fee","arguments":{"quantity":2}}],"Klart."]""");

        items.ShouldBe(["links:https://a.example/0", "links:https://a.example/1", "text:Klart."]);
    }

    [Theory]
    [InlineData(ToolCallOutcomes.ToolError)]
    [InlineData(ToolCallOutcomes.InvalidArguments)]
    [InlineData(ToolCallOutcomes.Denied)]
    [InlineData(ToolCallOutcomes.TooLarge)]
    public async Task A_call_that_is_not_ok_hands_on_no_address(string outcome) =>
        (await ItemsAsync(_ => Outcome($$"""{"url":"{{EventLink}}"}""", outcome), """[[{"name":"kommun_calculate_fee","arguments":{}}],"Klart."]""")).ShouldBe(["text:Klart."]);

    [Fact]
    public async Task An_address_in_a_text_or_in_the_calls_arguments_is_not_handed_on() =>
        (await ItemsAsync(_ => Outcome($$"""{"text":"Se {{EventLink}}"}"""), $$$"""[[{"name":"kommun_calculate_fee","arguments":{"url":"{{{EventLink}}}"}}],"Klart."]"""))
            .ShouldBe(["text:Klart."]);

    [Fact]
    public async Task An_address_in_a_tools_description_is_not_handed_on()
    {
        var world = World(direct: true, skill: false);
        var definition = world.Config.ToolCatalog.Definitions[world.DefinitionId] with { Description = $$"""Beräknar en avgift. {"url":"{{EventLink}}"}""" };
        var config = world.Config with
        {
            ToolCatalog = world.Config.ToolCatalog with { Definitions = new Dictionary<Guid, ToolDefinitionEntry> { [world.DefinitionId] = definition } },
        };
        var (gateway, fake) = Fake(("fee", """[[{"name":"kommun_calculate_fee","arguments":{}}],"Klart."]"""));
        await using var _ = fake;
        var sink = new OrderSink();

        await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:fee Avgift?", RunTools(world with { Config = config }, new RecordingHub())) with { Sink = sink }, Ct);

        gateway.Requests[0].Body.ShouldContain(EventLink); // the model was shown it
        sink.Items.ShouldBe(["text:Klart."]);
    }

    [Fact]
    public void The_frame_allows_a_tools_url_as_it_stands_and_no_other_link()
    {
        var frame = AgentPrompt.Frame("Bygglovsguiden", false, false);

        frame.Split('\n').ShouldContain("Skriv inga bilder och ingen HTML. Källornas länkar visas automatiskt; skriv inte ut dem. En länk från fältet url i ett " +
            "verktygsresultat får du skriva ut, exakt som den står. Hitta aldrig på länkar.");
        frame.ShouldNotContain("Skriv inga länkar");
    }
}
