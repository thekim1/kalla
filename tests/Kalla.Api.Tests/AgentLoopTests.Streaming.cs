using Kalla.Answering.Agent;

namespace Kalla.Api.Tests;

/// <summary>
/// B-94 (tools design §6.7): what a client sees of a run while it runs. The first step's checks open it once; a step's text is
/// held until a call delta (then it stays hidden and is counted), more than 200 characters (then it is shown, and stays shown
/// when a late call follows), or its end; each call that runs gets a status as it starts and as it ends.
/// </summary>
public sealed partial class AgentLoopTests
{
    private sealed class RecordingSink : IAgentStreamSink
    {
        public int Opened { get; private set; }

        public List<(string Description, bool Done)> Statuses { get; } = [];

        public List<string> Texts { get; } = [];

        void IAgentStreamSink.Opened() => Opened++;

        public void Status(string description, bool done) => Statuses.Add((description, done));

        public void Text(string text) => Texts.Add(text);
    }

    [Fact]
    public async Task A_short_preface_before_a_call_stays_hidden_and_the_answer_is_shown()
    {
        var (gateway, fake) = Fake(("preface", """[{"text":"Jag kollar först.","calls":[{"name":"get_overview","arguments":{}}]},"Svaret kommer här."]"""));
        await using var _ = fake;
        var sink = new RecordingSink();

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:preface", [new Counting("get_overview")]) with { Sink = sink }, Ct);

        string.Concat(sink.Texts).ShouldBe("Svaret kommer här.");
        result.HoldBackDiscarded.ShouldBe(1);
        sink.Opened.ShouldBe(1);
        sink.Statuses.ShouldBe([(AgentLoop.DefaultStatus, false), (AgentLoop.DefaultStatus, true)]);
    }

    [Fact]
    public async Task A_long_preface_is_shown_and_stays_shown_when_a_late_call_follows()
    {
        var preface = new string('a', 250);
        var (gateway, fake) = Fake(("preface", $$$"""[{"text":"{{{preface}}}","calls":[{"name":"get_overview","arguments":{}}]},"Svaret."]"""));
        await using var _ = fake;
        var sink = new RecordingSink();

        var result = await new AgentLoop(Client(gateway)).RunAsync(Request("fake-tools:preface", [new Counting("get_overview")]) with { Sink = sink }, Ct);

        string.Concat(sink.Texts).ShouldBe(preface + "Svaret.");
        result.HoldBackDiscarded.ShouldBe(0);
    }

    [Fact]
    public async Task A_status_names_the_tools_title_and_a_built_in_its_fixed_text()
    {
        var (gateway, fake) = Fake(("fee", """[[{"name":"kommun_calculate_fee","arguments":{}}],"Klart."]"""));
        await using var _ = fake;
        var sink = new RecordingSink();

        await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:fee Avgift?", RunTools(World(direct: true, skill: false), new RecordingHub())) with { Sink = sink }, Ct);

        sink.Statuses.ShouldBe([("Använder Avgiftskalkylatorn", false), ("Använder Avgiftskalkylatorn", true)]);
        new CurrentDateTool(TimeProvider.System).Status.ShouldBe("Kontrollerar datumet …");
    }

    [Fact]
    public async Task A_final_step_s_text_after_a_stray_call_is_still_shown_and_kept()
    {
        // The call limit makes step 2 the final one (tool_choice none); the model writes, calls anyway, and writes on (§6.10).
        var (gateway, fake) = Fake(("stray", """
            [[{"name":"get_overview","arguments":{}}],{"text":"Svaret börjar ","calls":[{"name":"get_overview","arguments":{}}],"after":"och slutar här.","final":true}]
            """));
        await using var _ = fake;
        var sink = new RecordingSink();

        var result = await new AgentLoop(Client(gateway)).RunAsync(
            Request("fake-tools:stray", [new Counting("get_overview")], Kalla.Domain.Tools.AgentLimits.Defaults with { MaxToolCalls = 1 }) with { Sink = sink }, Ct);

        result.Text.ShouldBe("Svaret börjar och slutar här.");
        string.Concat(sink.Texts).ShouldBe("Svaret börjar och slutar här.");
    }
}
