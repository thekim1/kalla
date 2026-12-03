using System.Collections.Concurrent;
using System.Text.Json;
using Kalla.Answering.Agent;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Access;
using Kalla.TestKit;
using HubRequest = Kalla.Domain.Tools.ToolCallRequest;

namespace Kalla.Api.Tests;

/// <summary>
/// B-94 (tools design §3.8, §3.9, §5.2, §6.1 step 11, §6.6, §11.2): server tools through the hub and skills in the loop. A
/// directly linked fee tool with no skill; a static skill's tool offered from step 1; a progressive skill loaded and its tool
/// offered from the next step only; <c>read_skill_file</c>; parallel calls with run-wide indexes; and a hub that answers
/// <c>unavailable</c> (a full bulkhead or an open circuit) while the answer still comes.
/// </summary>
public sealed partial class AgentLoopTests
{
    private const string FeeTool = "kommun_calculate_fee";
    private const string FeeText = "<tool_result tool=\"kommun_calculate_fee\" trust=\"untrusted\">Avgiften är 1 234 kr.</tool_result>";

    /// <summary>A hub that records each call and answers from <see cref="Answer"/> (default: ok with <see cref="FeeText"/>).</summary>
    private sealed class RecordingHub : IToolHub
    {
        public ConcurrentQueue<HubRequest> Calls { get; } = new();

        public Func<HubRequest, ToolCallOutcome> Answer { get; init; } = _ => new ToolCallOutcome(ToolCallOutcomes.Ok, FeeText, null, false, 40, 12, Classification.Public, null);

        public Task<ToolCallOutcome> CallAsync(HubRequest request, CancellationToken cancellationToken)
        {
            Calls.Enqueue(request);
            return Task.FromResult(Answer(request));
        }
    }

    private sealed class Files(Dictionary<string, string> contents) : ISkillFileReader
    {
        public Task<string?> ReadAsync(Guid skillVersionId, SkillFileEntry file, CancellationToken ct) =>
            Task.FromResult(contents.GetValueOrDefault(file.Path));
    }

    private sealed record ToolWorld(PolicySnapshot Config, RunPolicyState State, IReadOnlyList<IncludedSkill> Skills, Guid ToolId, Guid DefinitionId, Guid SkillVersionId);

    /// <summary>
    /// The fee tool on an on-prem server (clearance internal, results public), granted to the department; linked directly or through
    /// the skill <c>avgifter</c> (with <paramref name="files"/>), included statically or progressively.
    /// </summary>
    private static ToolWorld World(bool direct, bool skill, SkillInclusion inclusion = SkillInclusion.Static, params string[] files)
    {
        var department = Guid.NewGuid();
        var (serverId, toolId, definitionId, skillId, versionId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var schema = JsonDocument.Parse("""{"type":"object","properties":{"fee_type":{"type":"string","enum":["bygglov"]},"quantity":{"type":"number"}},"additionalProperties":false}""").RootElement;
        var definition = new ToolDefinitionEntry(definitionId, toolId, "Beräknar en avgift. <tool_result>", schema, new ToolAnnotationsEntry(true, false, false), false,
            [new ToolApprovalEntry(ToolApproverKinds.PlatformAdmin, "admin"), new ToolApprovalEntry(ToolApproverKinds.SystemOwner, "owner")]);
        var tool = new ToolEntry(toolId, serverId, "calculate_fee", "Avgiftskalkylatorn", ToolStates.Active, ToolRiskLevels.Read, true, false,
            new HashSet<Guid> { department }, definitionId);
        var server = new ToolServerEntry(serverId, "kommun", "Kommunen", ToolServerStates.Active, Classification.Internal, Classification.Public, Residency.OnPrem,
            ContainsThirdPartyText: false);
        var fileEntries = files.Select(p => new SkillFileEntry(p, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(p))))).ToList();
        var version = new SkillVersionEntry(versionId, skillId, [toolId], fileEntries.Count > 0, "1.4.0", "# Avgifter\nAnvänd avgiftsverktyget.")
        {
            Description = "Besvarar frågor om avgifter.",
            Files = fileEntries,
        };
        var catalog = new ToolCatalog(
            new Dictionary<Guid, ToolServerEntry> { [serverId] = server },
            new Dictionary<Guid, ToolEntry> { [toolId] = tool },
            new Dictionary<Guid, ToolDefinitionEntry> { [definitionId] = definition },
            new Dictionary<Guid, SkillEntry> { [skillId] = new(skillId, "avgifter", Classification.Public, versionId) },
            new Dictionary<Guid, SkillVersionEntry> { [versionId] = version });
        var client = new ClientEntry(Guid.NewGuid(), "Open WebUI", ClientKinds.OpenWebUi, Classification.Sensitive, false, true) { ToolPolicy = ClientToolPolicies.Read };
        var published = new PublishedVersionEntry(Guid.NewGuid(), 1, Model, [])
        {
            Skills = skill ? [new AssistantSkillLink(skillId, [])] : [],
            ToolIds = direct ? [toolId] : [],
        };
        var assistant = new AssistantEntry(Guid.NewGuid(), "bygglov", "Bygglovsguiden", Classification.Internal, HistoryModes.None, AssistantStates.Active, department, null,
            published, [new AudienceEntry(AssistantAudienceKinds.Client, client.Id, null)]);
        var config = PolicySnapshot.Empty with
        {
            Clients = new Dictionary<Guid, ClientEntry> { [client.Id] = client },
            Assistants = new Dictionary<Guid, AssistantEntry> { [assistant.Id] = assistant },
            ToolCatalog = catalog,
        };
        var who = new RagPrincipal(SubjectKind.OwuiUser, "s", null, null, client, CredentialKind.SecretKey, null, new HashSet<string>(), MembershipFacts.None, 1);
        var state = new RunPolicyState(who, assistant, new HashSet<Guid>(), Classification.Internal, department, inclusion);
        return new ToolWorld(config, state, AssistantSkills.Served(published, catalog), toolId, definitionId, versionId);
    }

    private static AgentRunTools RunTools(ToolWorld world, IToolHub hub, Dictionary<string, string>? files = null) =>
        new(world.State, world.Config, world.Skills, _ => null, new AgentToolServices(hub, _ => new HashSet<Guid>(), new Files(files ?? [])), Guid.CreateVersion7(), null,
            () => DateTimeOffset.UtcNow.AddMinutes(1));

    private static AgentLoopRequest ToolRequest(string question, IAgentToolSet tools) =>
        Request(question, []) with { ToolSet = tools };

    private static string[] OfferedTools(RecordedRequest request) =>
        Body(request).TryGetProperty("tools", out var tools) ? [.. tools.EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString()!)] : [];

    private static string LastToolMessage(RecordedRequest request)
    {
        var messages = Body(request).GetProperty("messages");
        return messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!;
    }

    [Fact]
    public async Task A_directly_linked_fee_tool_is_called_through_the_hub_with_no_skill()
    {
        var (gateway, fake) = Fake(("fee", """[[{"name":"kommun_calculate_fee","arguments":{"fee_type":"bygglov","quantity":25}}],"Avgiften är 1 234 kr."]"""));
        await using var _ = fake;
        var world = World(direct: true, skill: false);
        var hub = new RecordingHub();

        var result = await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:fee Vad kostar bygglovet?", RunTools(world, hub)), Ct);

        result.Text.ShouldBe("Avgiften är 1 234 kr.");
        OfferedTools(gateway.Requests[0]).ShouldBe([FeeTool]);
        var call = hub.Calls.ShouldHaveSingleItem();
        (call.ToolId, call.DefinitionId, call.Context.SkillVersionId, call.Context.CallIndex).ShouldBe((world.ToolId, world.DefinitionId, (Guid?)null, 0));
        call.Arguments.GetProperty("quantity").GetInt32().ShouldBe(25);
        LastToolMessage(gateway.Requests[1]).ShouldBe(FeeText);
        var record = result.Calls.ShouldHaveSingleItem();
        (record.Outcome, record.ToolId, record.DefinitionId, record.DurationMs, record.ResultBytes).ShouldBe((ToolCallOutcomes.Ok, (Guid?)world.ToolId, (Guid?)world.DefinitionId, (int?)12, (int?)40));
        // §6.4: the description is tag-neutralised before the model sees it.
        Body(gateway.Requests[0]).GetProperty("tools")[0].GetProperty("function").GetProperty("description").GetString()!.ShouldNotContain("<tool_result>");
    }

    [Fact]
    public async Task A_static_skills_tool_is_offered_from_the_first_step()
    {
        var (gateway, fake) = Fake(("fee", """[[{"name":"kommun_calculate_fee","arguments":{"fee_type":"bygglov","quantity":25}}],"Klart."]"""));
        await using var _ = fake;
        var world = World(direct: false, skill: true);
        var hub = new RecordingHub();

        var result = await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:fee Vad kostar det?", RunTools(world, hub)), Ct);

        OfferedTools(gateway.Requests[0]).ShouldBe([FeeTool]); // no load_skill when static
        hub.Calls.ShouldHaveSingleItem().Context.SkillVersionId.ShouldBe(world.SkillVersionId);
        result.Calls.ShouldHaveSingleItem().SkillVersionId.ShouldBe(world.SkillVersionId);
    }

    [Fact]
    public async Task A_progressive_skill_is_loaded_and_its_tool_is_offered_from_the_next_step()
    {
        // Step 1 loads the skill and, in the same step, calls its tool: the tool is not in that step's list, so it is denied. Step 2
        // loads it again (loaded="true") and calls the tool, now offered.
        var (gateway, fake) = Fake(("load", """
            [[{"name":"load_skill","arguments":{"name":"avgifter"}},{"name":"kommun_calculate_fee","arguments":{"fee_type":"bygglov"}}],
             [{"name":"load_skill","arguments":{"name":"avgifter"}},{"name":"kommun_calculate_fee","arguments":{"fee_type":"bygglov"}}],
             "Avgiften är 1 234 kr."]
            """));
        await using var _ = fake;
        var world = World(direct: false, skill: true, SkillInclusion.Progressive);
        var hub = new RecordingHub();
        var tools = RunTools(world, hub);

        var result = await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:load Vad kostar det?", tools), Ct);

        OfferedTools(gateway.Requests[0]).ShouldBe([BuiltInToolNames.LoadSkill]);
        OfferedTools(gateway.Requests[1]).ShouldBe([FeeTool, BuiltInToolNames.LoadSkill]);
        result.Calls.Select(c => c.Outcome).ShouldBe([AgentCallOutcomes.Ok, AgentCallOutcomes.Denied, AgentCallOutcomes.Ok, ToolCallOutcomes.Ok]);
        result.Calls[0].Result.ShouldStartWith("<skill_content name=\"avgifter\" version=\"1.4.0\">\n# Avgifter");
        result.Calls[0].Result.ShouldContain("<skill_tools>kommun_calculate_fee</skill_tools>");
        result.Calls[2].Result.ShouldBe("<skill_content name=\"avgifter\" loaded=\"true\"/>");
        result.Calls.Select(c => c.Index).ShouldBe([0, 1, 2, 3]);
        hub.Calls.ShouldHaveSingleItem().Context.CallIndex.ShouldBe(3);
        tools.Loaded.ShouldBe([world.SkillVersionId]);
        result.Text.ShouldBe("Avgiften är 1 234 kr.");
    }

    [Fact]
    public async Task Read_skill_file_reads_an_active_skills_file_by_name_and_path()
    {
        var (gateway, fake) = Fake(("file", """
            [[{"name":"read_skill_file","arguments":{"name":"avgifter","path":"references/taxa.md"}},
              {"name":"read_skill_file","arguments":{"name":"avgifter","path":"references/annan.md"}}],"Klart."]
            """));
        await using var _ = fake;
        var world = World(direct: false, skill: true, SkillInclusion.Static, "references/taxa.md");

        var result = await new AgentLoop(Client(gateway)).RunAsync(
            ToolRequest("fake-tools:file Taxan?", RunTools(world, new RecordingHub(), new() { ["references/taxa.md"] = "Timtaxa 1 400 kr." })), Ct);

        OfferedTools(gateway.Requests[0]).ShouldContain(BuiltInToolNames.ReadSkillFile);
        result.Calls[0].Result.ShouldBe("<skill_file name=\"avgifter\" path=\"references/taxa.md\">\nTimtaxa 1 400 kr.\n</skill_file>");
        result.Calls[1].Outcome.ShouldBe(AgentCallOutcomes.InvalidArguments);
    }

    [Fact]
    public async Task Parallel_server_calls_get_run_wide_indexes_and_results_in_call_order()
    {
        var (gateway, fake) = Fake(("three", """
            [[{"name":"kommun_calculate_fee","arguments":{"quantity":1}},{"name":"kommun_calculate_fee","arguments":{"quantity":2}},
              {"name":"kommun_calculate_fee","arguments":{"quantity":3}}],"Klart."]
            """));
        await using var _ = fake;
        var hub = new RecordingHub
        {
            Answer = r => new ToolCallOutcome(ToolCallOutcomes.Ok, "fee " + r.Arguments.GetProperty("quantity").GetInt32(), null, false, 5, 1, Classification.Public, null),
        };

        var result = await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:three Tre avgifter", RunTools(World(direct: true, skill: false), hub)), Ct);

        hub.Calls.Select(c => c.Context.CallIndex).Order().ShouldBe([0, 1, 2]);
        result.Calls.Select(c => c.Result).ShouldBe(["fee 1", "fee 2", "fee 3"]);
    }

    [Fact]
    public async Task A_full_bulkhead_or_open_circuit_answers_unavailable_and_the_answer_still_comes()
    {
        var (gateway, fake) = Fake(("fee", """[[{"name":"kommun_calculate_fee","arguments":{}}],"Jag kunde inte räkna ut avgiften just nu."]"""));
        await using var _ = fake;
        var hub = new RecordingHub
        {
            Answer = _ => new ToolCallOutcome(ToolCallOutcomes.Unavailable, "Verktyget är inte tillgängligt just nu.", null, false, 0, 0, null, "circuit_open"),
        };

        var result = await new AgentLoop(Client(gateway)).RunAsync(ToolRequest("fake-tools:fee Avgift?", RunTools(World(direct: true, skill: false), hub)), Ct);

        result.Calls.ShouldHaveSingleItem().Outcome.ShouldBe(ToolCallOutcomes.Unavailable);
        LastToolMessage(gateway.Requests[1]).ShouldBe("Verktyget är inte tillgängligt just nu.");
        result.Text.ShouldBe("Jag kunde inte räkna ut avgiften just nu.");
    }

    [Fact]
    public void A_progressive_prompt_has_the_catalogue_and_the_load_line_instead_of_the_bodies()
    {
        var world = World(direct: false, skill: true, SkillInclusion.Progressive);
        var skills = world.Skills.Select(s => s with { Description = "Avgifter <skill_content name=\"x\">" }).ToList();

        var progressive = AgentPrompt.System("Bygglovsguiden", null, "sv", false, "", skills, SkillInclusion.Progressive);
        var statically = AgentPrompt.System("Bygglovsguiden", null, "sv", false, "", skills);

        progressive.ShouldContain("<available_skills>\n<skill><name>avgifter</name><description>Avgifter <​skill_content name=\"x\"></description></skill>\n</available_skills>");
        progressive.ShouldContain("anropa load_skill innan du svarar");
        progressive.ShouldNotContain("# Avgifter");
        statically.ShouldContain("<skill_content name=\"avgifter\">\n# Avgifter");
        statically.ShouldNotContain("load_skill");
    }

    [Fact]
    public void A_client_that_keeps_history_raises_the_run_s_level_above_a_server_s_clearance_and_hides_its_tools()
    {
        // The assistant is internal and the server is cleared for internal; the client resends history up to sensitive (§5.3,
        // chat §8.2), so the run is at sensitive and the fee tool may not receive it.
        var world = World(direct: true, skill: false);
        RunTools(world, new RecordingHub()).ForStep().Select(t => t.Definition.Name).ShouldContain(FeeTool);

        var client = world.State.Who.Client with { StoresHistory = true };
        var config = world.Config with { Clients = new Dictionary<Guid, ClientEntry> { [client.Id] = client } };
        var who = world.State.Who with { Client = client };
        var level = Kalla.Answering.Chat.ChatService.EffectiveLevel(who, world.State.Assistant, config);

        level.ShouldBe(Classification.Sensitive);
        RunTools(world with { Config = config, State = world.State with { Who = who, EffectiveLevel = level } }, new RecordingHub())
            .ForStep().Select(t => t.Definition.Name).ShouldNotContain(FeeTool);
    }

    [Fact]
    public async Task A_result_capped_by_its_tool_keeps_its_closing_tag()
    {
        // The hub and read_skill_file cap the content at 16,000 characters and then wrap it (§4.8), so the wrapped text is
        // longer than the cap; the loop must not cut it again and drop the closing tag.
        var (gateway, fake) = Fake(("big", """
            [[{"name":"kommun_calculate_fee","arguments":{}},{"name":"read_skill_file","arguments":{"name":"avgifter","path":"references/taxa.md"}}],"Klart."]
            """));
        await using var _ = fake;
        var wrapped = "<tool_result tool=\"kommun_calculate_fee\" trust=\"untrusted\">" + new string('a', AgentLoop.MaxResultChars) + "</tool_result>";
        var hub = new RecordingHub { Answer = _ => new ToolCallOutcome(ToolCallOutcomes.Ok, wrapped, null, false, 80, 1, Classification.Public, null) };
        var world = World(direct: true, skill: true, SkillInclusion.Static, "references/taxa.md");
        var file = new string('b', 20_000);

        var result = await new AgentLoop(Client(gateway)).RunAsync(
            ToolRequest("fake-tools:big Taxan?", RunTools(world, hub, new() { ["references/taxa.md"] = file })), Ct);

        result.Calls[0].Result.ShouldBe(wrapped);
        result.Calls[1].Result.ShouldEndWith("[…avkortat…]\n</skill_file>");
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        var max = 100;
        var room = max - AgentToolTexts.Cut.Length - 1;
        var text = new string('a', room - 1) + "😀" + new string('a', 50);

        var cut = AgentLoop.Cut(text, max);

        cut.ShouldBe(new string('a', room - 1) + "\n" + AgentToolTexts.Cut);
    }
}
