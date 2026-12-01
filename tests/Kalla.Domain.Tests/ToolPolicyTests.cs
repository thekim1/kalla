using System.Text.Json;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary>
/// The tool policy (tools design §5.1, §5.2; §11.1's matrix): layers × client kinds × levels × grants × approvals × drift ×
/// static/progressive, and the property that <c>Authorize</c> answers exactly the names <c>Visible</c> lists.
/// </summary>
public sealed class ToolPolicyTests
{
    private const string ToolName = "kommun_calculate_fee";
    private static readonly Guid Department = Guid.NewGuid(), OtherDepartment = Guid.NewGuid();

    /// <summary>The knobs of one case; the defaults give a server tool that passes every layer.</summary>
    public sealed record Scenario
    {
        public string ClientKind { get; init; } = ClientKinds.OpenWebUi;
        public string? ClientToolPolicy { get; init; }
        public bool ClientEnabled { get; init; } = true;
        public string EffectiveLevel { get; init; } = Classification.Internal;
        public string Clearance { get; init; } = Classification.Internal;
        public string ResultLevel { get; init; } = Classification.Public;
        public Residency Residency { get; init; } = Residency.OnPrem;
        public string ServerState { get; init; } = ToolServerStates.Active;
        public string Grant { get; init; } = "department";
        public string Approvals { get; init; } = "two";
        public string ToolState { get; init; } = ToolStates.Active;
        public bool DisabledInMemory { get; init; }
        public bool IsAllowed { get; init; } = true;
        public string RiskLevel { get; init; } = ToolRiskLevels.Read;
        public ToolAnnotationsEntry Annotations { get; init; } = new(ReadOnlyHint: true, DestructiveHint: false, OpenWorldHint: false);
        public bool Pinned { get; init; } = true;
        public SkillInclusion Inclusion { get; init; } = SkillInclusion.Static;
        public bool SkillActive { get; init; } = true;
        public bool SkillLinked { get; init; } = true;
        public bool SkillServed { get; init; } = true;
        public bool ToolLinkedInSkill { get; init; } = true;
        public bool Excluded { get; init; }
        public bool HasFiles { get; init; }

        /// <summary>The assistant's published version links the tool directly (<c>AssistantVersions.Tools</c>, B-105).</summary>
        public bool DirectLinked { get; init; }
    }

    private sealed record Built(RunPolicyState Run, PolicySnapshot Config, Guid ToolId, Guid DefinitionId, Guid SkillVersionId);

    private static Built Build(Scenario s)
    {
        var serverId = Guid.NewGuid();
        var toolId = Guid.NewGuid();
        var definitionId = Guid.NewGuid();
        var skillId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var otherToolId = Guid.NewGuid();

        var client = new ClientEntry(Guid.NewGuid(), "Client", s.ClientKind, Classification.Sensitive, false, s.ClientEnabled)
        {
            ToolPolicy = s.ClientToolPolicy ?? ClientToolPolicies.DefaultFor(s.ClientKind),
        };
        var approvals = s.Approvals switch
        {
            "two" => new[] { new ToolApprovalEntry(ToolApproverKinds.PlatformAdmin, "admin"), new ToolApprovalEntry(ToolApproverKinds.SystemOwner, "owner") },
            "same-person" => [new ToolApprovalEntry(ToolApproverKinds.PlatformAdmin, "admin"), new ToolApprovalEntry(ToolApproverKinds.SystemOwner, "admin")],
            "admin-only" or "pre-registered" => [new ToolApprovalEntry(ToolApproverKinds.PlatformAdmin, "admin")],
            "owner-only" => [new ToolApprovalEntry(ToolApproverKinds.SystemOwner, "owner")],
            _ => [],
        };
        var schema = Json("""{"type":"object","properties":{"fee_type":{"type":"string","enum":["bygglov"]},"quantity":{"type":"number"}}}""");
        var definition = new ToolDefinitionEntry(definitionId, toolId, "Beräknar en avgift.", schema, s.Annotations, s.Approvals == "pre-registered", approvals);
        var tool = new ToolEntry(toolId, serverId, "calculate_fee", "Avgiftskalkylatorn", s.ToolState, s.RiskLevel, s.IsAllowed, s.Grant == "all",
            s.Grant switch
            {
                "department" => new HashSet<Guid> { Department },
                "other" => new HashSet<Guid> { OtherDepartment },
                _ => new HashSet<Guid>(),
            },
            s.Pinned ? definitionId : null);
        var server = new ToolServerEntry(serverId, "kommun", "Kommunen", s.ServerState, s.Clearance, s.ResultLevel, s.Residency, ContainsThirdPartyText: false);
        var version = new SkillVersionEntry(versionId, skillId, s.ToolLinkedInSkill ? [toolId] : [otherToolId], s.HasFiles);
        var skill = new SkillEntry(skillId, "avgifter", Classification.Public, s.SkillServed ? versionId : null);
        var catalog = new ToolCatalog(
            new Dictionary<Guid, ToolServerEntry> { [serverId] = server },
            new Dictionary<Guid, ToolEntry> { [toolId] = tool },
            new Dictionary<Guid, ToolDefinitionEntry> { [definitionId] = definition },
            new Dictionary<Guid, SkillEntry> { [skillId] = skill },
            new Dictionary<Guid, SkillVersionEntry> { [versionId] = version });

        var published = new PublishedVersionEntry(Guid.NewGuid(), 1, "fors/chat", [])
        {
            Skills = s.SkillLinked ? [new AssistantSkillLink(skillId, s.Excluded ? [toolId] : [])] : [],
            ToolIds = s.DirectLinked ? [toolId] : [],
        };
        var assistant = new AssistantEntry(Guid.NewGuid(), "a", "A", Classification.Internal, HistoryModes.None, AssistantStates.Active, Department, null, published,
            [new AudienceEntry(AssistantAudienceKinds.Client, client.Id, null)]);
        var config = PolicySnapshot.Empty with
        {
            Version = 3,
            Clients = new Dictionary<Guid, ClientEntry> { [client.Id] = client },
            Assistants = new Dictionary<Guid, AssistantEntry> { [assistant.Id] = assistant },
        };
        config = config with { ToolCatalog = catalog };
        var who = new RagPrincipal(SubjectKind.OwuiUser, "s", null, null, client, CredentialKind.SecretKey, null, new HashSet<string>(), MembershipFacts.None, 3);
        var run = new RunPolicyState(who, assistant, s.SkillActive ? new HashSet<Guid> { versionId } : new HashSet<Guid>(), s.EffectiveLevel, Department,
            s.Inclusion, s.DisabledInMemory ? new HashSet<Guid> { toolId } : null);
        return new Built(run, config, toolId, definitionId, versionId);
    }

    /// <summary>The oracle: the design's rules written once more, independently of the policy's code.</summary>
    private static bool Expected(Scenario s)
    {
        var client = (s.ClientToolPolicy ?? ClientToolPolicies.DefaultFor(s.ClientKind)) == "read" && s.ClientEnabled;
        // Layers 2 and 3: a direct link passes both; a skill's tool needs the link (3) and the active served version (2).
        var linked = s.DirectLinked || (s.SkillLinked && s.SkillServed && !s.Excluded && s.SkillActive && s.ToolLinkedInSkill);
        var approved = s.Approvals is "two" or "pre-registered";
        var residency = s.Clearance switch
        {
            "sensitive" => s.Residency == Residency.OnPrem,
            "internal" => s.Residency != Residency.External,
            _ => true,
        };
        int Rank(string l) => l switch { "public" => 0, "internal" => 1, _ => 2 };
        var server = s.ServerState == "active" && residency && s.ToolState == "active" && !s.DisabledInMemory && s.IsAllowed && s.RiskLevel == "read" &&
                     s.Annotations.ReadOnlyHint == true && s.Annotations.DestructiveHint != true && s.Pinned && approved &&
                     s.Grant is "department" or "all" && Rank(s.EffectiveLevel) <= Rank(s.Clearance) && Rank(s.ResultLevel) <= Rank(s.EffectiveLevel);
        return client && linked && server;
    }

    public static TheoryData<string, Scenario, bool> Layers() => new()
    {
        { "every layer passes", new Scenario(), true },
        // Layer 4: client.
        { "4: a client with tool policy none", new Scenario { ClientToolPolicy = ClientToolPolicies.None }, false },
        { "4: an integration by default", new Scenario { ClientKind = ClientKinds.Integration }, false },
        { "4: an integration raised to read", new Scenario { ClientKind = ClientKinds.Integration, ClientToolPolicy = ClientToolPolicies.Read }, true },
        { "4: a disabled client", new Scenario { ClientEnabled = false }, false },
        { "4: an unknown tool policy value", new Scenario { ClientToolPolicy = "confirm" }, false },
        // Layer 3: assistant.
        { "3: the skill is not linked", new Scenario { SkillLinked = false }, false },
        { "3: the link excludes the tool", new Scenario { Excluded = true }, false },
        { "3: the skill has no served version", new Scenario { SkillServed = false }, false },
        // Layer 2: skill.
        { "2: the skill is neither included nor loaded", new Scenario { SkillActive = false }, false },
        { "2: progressive and loaded", new Scenario { Inclusion = SkillInclusion.Progressive }, true },
        { "2: progressive, not loaded yet", new Scenario { Inclusion = SkillInclusion.Progressive, SkillActive = false }, false },
        { "2: the served version does not link the tool", new Scenario { ToolLinkedInSkill = false }, false },
        // Layers 2 and 3: a direct link (B-105, tools §5.1, user 2026-11-30).
        { "2: a direct link with no skill", new Scenario { DirectLinked = true, SkillLinked = false }, true },
        { "2: a direct link, the skill neither included nor loaded", new Scenario { DirectLinked = true, SkillActive = false }, true },
        { "2: a direct link, progressive, nothing loaded", new Scenario { DirectLinked = true, Inclusion = SkillInclusion.Progressive, SkillActive = false }, true },
        { "3: a direct link the skill's link excludes", new Scenario { DirectLinked = true, Excluded = true }, true },
        { "4: a direct link, a client with tool policy none", new Scenario { DirectLinked = true, SkillLinked = false, ClientToolPolicy = ClientToolPolicies.None }, false },
        { "1: a direct tool without a grant", new Scenario { DirectLinked = true, SkillLinked = false, Grant = "none" }, false },
        { "1: a direct tool granted to another department", new Scenario { DirectLinked = true, SkillLinked = false, Grant = "other" }, false },
        { "1: a direct tool granted to all departments", new Scenario { DirectLinked = true, SkillLinked = false, Grant = "all" }, true },
        { "1: a direct tool pending approval", new Scenario { DirectLinked = true, SkillLinked = false, ToolState = ToolStates.PendingApproval }, false },
        { "1: a direct tool disabled in memory", new Scenario { DirectLinked = true, SkillLinked = false, DisabledInMemory = true }, false },
        { "1: a direct tool above the run's level", new Scenario { DirectLinked = true, SkillLinked = false, EffectiveLevel = Classification.Sensitive }, false },
        // Layer 1: server.
        { "1: the server is disabled", new Scenario { ServerState = ToolServerStates.Disabled }, false },
        { "1: the server is pending approval", new Scenario { ServerState = ToolServerStates.PendingApproval }, false },
        { "1: the tool is pending approval", new Scenario { ToolState = ToolStates.PendingApproval }, false },
        { "1: drift: disabled-changed", new Scenario { ToolState = ToolStates.DisabledChanged }, false },
        { "1: drift: removed", new Scenario { ToolState = ToolStates.Removed }, false },
        { "1: drift: disabled in memory", new Scenario { DisabledInMemory = true }, false },
        { "1: not allowed", new Scenario { IsAllowed = false }, false },
        { "1: a write tool", new Scenario { RiskLevel = ToolRiskLevels.Write }, false },
        { "1: read without ReadOnlyHint", new Scenario { Annotations = new ToolAnnotationsEntry(DestructiveHint: false) }, false },
        { "1: read and destructive", new Scenario { Annotations = new ToolAnnotationsEntry(ReadOnlyHint: true, DestructiveHint: true) }, false },
        { "1: read with DestructiveHint absent", new Scenario { Annotations = new ToolAnnotationsEntry(ReadOnlyHint: true) }, true },
        { "1: no pinned definition", new Scenario { Pinned = false }, false },
        { "1: one approval only (admin)", new Scenario { Approvals = "admin-only" }, false },
        { "1: one approval only (owner)", new Scenario { Approvals = "owner-only" }, false },
        { "1: both approvals by the same person", new Scenario { Approvals = "same-person" }, false },
        { "1: no approval", new Scenario { Approvals = "none" }, false },
        { "1: pre-registered with the admin's approval", new Scenario { Approvals = "pre-registered" }, true },
        { "1: no department grant", new Scenario { Grant = "none" }, false },
        { "1: another department's grant", new Scenario { Grant = "other" }, false },
        { "1: all departments", new Scenario { Grant = "all" }, true },
        { "1: clearance below the effective level", new Scenario { EffectiveLevel = Classification.Sensitive }, false },
        { "1: a public run and a public server", new Scenario { EffectiveLevel = Classification.Public, Clearance = Classification.Public }, true },
        { "1: result internal in a public run", new Scenario { EffectiveLevel = Classification.Public, ResultLevel = Classification.Internal }, false },
        { "1: an internal server outside the EU", new Scenario { Residency = Residency.External }, false },
        { "1: a sensitive server in the EU", new Scenario { Clearance = Classification.Sensitive, Residency = Residency.Eu }, false },
        { "1: a sensitive server on-prem in a sensitive run", new Scenario { Clearance = Classification.Sensitive, EffectiveLevel = Classification.Sensitive }, true },
        { "1: an effective level that is not a level", new Scenario { EffectiveLevel = "secret" }, false },
    };

    [Theory]
    [MemberData(nameof(Layers))]
    public void Each_layer_narrows(string name, Scenario scenario, bool visible)
    {
        _ = name;
        Expected(scenario).ShouldBe(visible, "the oracle and the table disagree");
        var built = Build(scenario);
        var names = ToolPolicy.Visible(built.Run, built.Config).Select(b => b.ModelName).ToList();
        names.Contains(ToolName).ShouldBe(visible);
        names.ShouldContain(BuiltInToolNames.SearchKnowledge);
        names.ShouldContain(BuiltInToolNames.CurrentDate);
        AssertProperty(built);
    }

    /// <summary>Every combination of the matrix's axes against the oracle, and the property on each.</summary>
    [Fact]
    public void The_matrix_agrees_with_the_oracle()
    {
        var count = 0;
        foreach (var kind in ClientKinds.All)
        foreach (var level in Classification.All)
        foreach (var clearance in Classification.All)
        foreach (var result in Classification.All)
        foreach (var grant in new[] { "department", "all", "other", "none" })
        foreach (var approvals in new[] { "two", "same-person", "admin-only", "pre-registered" })
        foreach (var drift in new[] { ToolStates.Active, ToolStates.DisabledChanged, "memory" })
        foreach (var inclusion in new[] { SkillInclusion.Static, SkillInclusion.Progressive })
        foreach (var active in new[] { true, false })
        foreach (var link in new[] { "skill", "direct", "both" })
        {
            var scenario = new Scenario
            {
                ClientKind = kind, EffectiveLevel = level, Clearance = clearance, ResultLevel = result, Grant = grant, Approvals = approvals,
                ToolState = drift == "memory" ? ToolStates.Active : drift, DisabledInMemory = drift == "memory", Inclusion = inclusion, SkillActive = active,
                Residency = Residency.OnPrem, SkillLinked = link != "direct", DirectLinked = link != "skill",
            };
            var built = Build(scenario);
            var visible = ToolPolicy.Visible(built.Run, built.Config);
            visible.Any(b => b.ModelName == ToolName).ShouldBe(Expected(scenario), scenario.ToString());
            visible.Any(b => b.BuiltIn == BuiltInTool.LoadSkill).ShouldBe(inclusion == SkillInclusion.Progressive && link != "direct", scenario.ToString());
            visible.Count(b => b.ToolId == built.ToolId).ShouldBeLessThanOrEqualTo(1, scenario.ToString());
            AssertProperty(built);
            count++;
        }

        count.ShouldBe(8 * 3 * 3 * 3 * 4 * 4 * 3 * 2 * 2 * 3);
    }

    [Fact]
    public void A_visible_server_tool_carries_its_pinned_definition_and_skill()
    {
        var built = Build(new Scenario());
        var binding = ToolPolicy.Authorize(built.Run, built.Config, ToolName).ShouldNotBeNull();
        binding.ToolId.ShouldBe(built.ToolId);
        binding.DefinitionId.ShouldBe(built.DefinitionId);
        binding.SkillVersionId.ShouldBe(built.SkillVersionId);
        binding.BuiltIn.ShouldBeNull();
        binding.Description.ShouldBe("Beräknar en avgift.");
        binding.Parameters.GetProperty("type").GetString().ShouldBe("object");
    }

    [Fact]
    public void A_direct_link_carries_no_skill_and_a_tool_linked_both_ways_is_listed_once_as_the_direct_link()
    {
        var direct = Build(new Scenario { DirectLinked = true, SkillLinked = false });
        var binding = ToolPolicy.Authorize(direct.Run, direct.Config, ToolName).ShouldNotBeNull();
        (binding.ToolId, binding.DefinitionId, binding.SkillId, binding.SkillVersionId).ShouldBe((direct.ToolId, direct.DefinitionId, null, null));
        ToolPolicy.Visible(direct.Run, direct.Config).ShouldNotContain(b => b.BuiltIn == BuiltInTool.LoadSkill || b.BuiltIn == BuiltInTool.ReadSkillFile);

        // Linked directly and by an active skill: one entry, the direct link's; the skill's activity does not change it.
        foreach (var active in new[] { true, false })
        {
            var both = Build(new Scenario { DirectLinked = true, SkillActive = active });
            var listed = ToolPolicy.Visible(both.Run, both.Config).Where(b => b.ToolId == both.ToolId).ShouldHaveSingleItem();
            listed.ModelName.ShouldBe(ToolName);
            listed.SkillVersionId.ShouldBeNull();
            AssertProperty(both);
        }
    }

    [Fact]
    public void Names_are_sorted_ordinally()
    {
        var built = Build(new Scenario { Inclusion = SkillInclusion.Progressive, HasFiles = true });
        ToolPolicy.Visible(built.Run, built.Config).Select(b => b.ModelName)
            .ShouldBe([BuiltInToolNames.CurrentDate, ToolName, BuiltInToolNames.LoadSkill, BuiltInToolNames.ReadSkillFile, BuiltInToolNames.SearchKnowledge]);
    }

    [Theory]
    [InlineData(SkillInclusion.Static, true, false, false)]
    [InlineData(SkillInclusion.Progressive, true, true, false)]
    [InlineData(SkillInclusion.Progressive, false, true, false)]
    [InlineData(SkillInclusion.Static, true, false, true)]
    public void Built_ins_pass_by_construction(SkillInclusion inclusion, bool active, bool loadSkill, bool hasFiles)
    {
        // A client without tools still gets the built-ins.
        var built = Build(new Scenario { ClientToolPolicy = ClientToolPolicies.None, Inclusion = inclusion, SkillActive = active, HasFiles = hasFiles });
        var visible = ToolPolicy.Visible(built.Run, built.Config);
        visible.ShouldNotContain(b => b.ModelName == ToolName);
        visible.Any(b => b.BuiltIn == BuiltInTool.LoadSkill).ShouldBe(loadSkill);
        visible.Any(b => b.BuiltIn == BuiltInTool.ReadSkillFile).ShouldBe(hasFiles && active);
        visible.Where(b => b.BuiltIn is not null).ShouldAllBe(b => b.ToolId == null && b.DefinitionId == null);
    }

    [Fact]
    public void A_progressive_assistant_without_skills_has_no_load_skill()
    {
        var built = Build(new Scenario { Inclusion = SkillInclusion.Progressive, SkillLinked = false });
        ToolPolicy.Visible(built.Run, built.Config).ShouldNotContain(b => b.BuiltIn == BuiltInTool.LoadSkill);
    }

    [Fact]
    public void An_unknown_name_is_not_authorized()
    {
        var built = Build(new Scenario());
        ToolPolicy.Authorize(built.Run, built.Config, "kommun_list_fee_types").ShouldBeNull();
        ToolPolicy.Authorize(built.Run, built.Config, "KOMMUN_CALCULATE_FEE").ShouldBeNull();
        ToolPolicy.Authorize(built.Run, built.Config, string.Empty).ShouldBeNull();
    }

    [Fact]
    public void A_name_two_tools_share_and_a_name_equal_to_a_built_in_are_dropped()
    {
        var built = Build(new Scenario());
        var catalog = built.Config.ToolCatalog;
        var tool = catalog.Tools[built.ToolId];
        var definition = catalog.Definitions[built.DefinitionId];
        var server = catalog.Servers[tool.ServerId];

        // Two tools that map to "kommun_a_b", and a server "load" with a tool "skill", which maps to the built-in "load_skill".
        var loadServer = server with { Id = Guid.NewGuid(), Slug = "load" };
        var clashes = new[] { (Slug: server.Slug, Name: "a_b"), (Slug: server.Slug, Name: "a_b"), (Slug: "load", Name: "skill") };
        var tools = new Dictionary<Guid, ToolEntry>(catalog.Tools);
        var definitions = new Dictionary<Guid, ToolDefinitionEntry>(catalog.Definitions);
        var links = new List<Guid>(catalog.SkillVersions[built.SkillVersionId].ToolIds);
        foreach (var (slug, name) in clashes)
        {
            var id = Guid.NewGuid();
            var definitionId = Guid.NewGuid();
            tools[id] = tool with { Id = id, Name = name, ServerId = slug == "load" ? loadServer.Id : server.Id, PinnedDefinitionId = definitionId };
            definitions[definitionId] = definition with { Id = definitionId, ToolId = id };
            links.Add(id);
        }

        var config = built.Config with
        {
            ToolCatalog = catalog with
            {
                Servers = new Dictionary<Guid, ToolServerEntry>(catalog.Servers) { [loadServer.Id] = loadServer },
                Tools = tools,
                Definitions = definitions,
                SkillVersions = new Dictionary<Guid, SkillVersionEntry> { [built.SkillVersionId] = catalog.SkillVersions[built.SkillVersionId] with { ToolIds = links } },
            },
        };
        var visible = ToolPolicy.Visible(built.Run, config);
        visible.Select(b => b.ModelName).ShouldBe([BuiltInToolNames.CurrentDate, ToolName, BuiltInToolNames.SearchKnowledge]);
        ToolPolicy.Authorize(built.Run, config, BuiltInToolNames.LoadSkill).ShouldBeNull();
        AssertProperty(new Built(built.Run, config, built.ToolId, built.DefinitionId, built.SkillVersionId));
    }

    [Fact]
    public void A_definition_of_another_tool_is_not_a_pin()
    {
        var built = Build(new Scenario());
        var catalog = built.Config.ToolCatalog;
        var config = built.Config with
        {
            ToolCatalog = catalog with
            {
                Definitions = new Dictionary<Guid, ToolDefinitionEntry> { [built.DefinitionId] = catalog.Definitions[built.DefinitionId] with { ToolId = Guid.NewGuid() } },
            },
        };
        ToolPolicy.Authorize(built.Run, config, ToolName).ShouldBeNull();
    }

    [Fact]
    public void A_long_description_is_cut_to_1024_characters()
    {
        var built = Build(new Scenario());
        var catalog = built.Config.ToolCatalog;
        var config = built.Config with
        {
            ToolCatalog = catalog with
            {
                Definitions = new Dictionary<Guid, ToolDefinitionEntry>
                {
                    [built.DefinitionId] = catalog.Definitions[built.DefinitionId] with { Description = new string('a', 1023) + "😀" + "tail" },
                },
            },
        };
        ToolPolicy.Authorize(built.Run, config, ToolName)!.Description.ShouldBe(new string('a', 1023));
    }

    [Fact]
    public void A_tool_is_listed_once_when_two_active_skills_link_it()
    {
        var built = Build(new Scenario());
        var catalog = built.Config.ToolCatalog;
        var skillId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var config = built.Config with
        {
            ToolCatalog = catalog with
            {
                Skills = new Dictionary<Guid, SkillEntry>(catalog.Skills) { [skillId] = new(skillId, "andra", Classification.Public, versionId) },
                SkillVersions = new Dictionary<Guid, SkillVersionEntry>(catalog.SkillVersions) { [versionId] = new(versionId, skillId, [built.ToolId]) },
            },
        };
        var assistant = built.Run.Assistant with
        {
            Published = built.Run.Assistant.Published! with { Skills = [.. built.Run.Assistant.Published!.Skills, new AssistantSkillLink(skillId, [])] },
        };
        var run = built.Run with { Assistant = assistant, ActiveSkillVersionIds = new HashSet<Guid> { built.SkillVersionId, versionId } };
        var binding = ToolPolicy.Visible(run, config).Single(b => b.ModelName == ToolName);
        binding.SkillVersionId.ShouldBe(built.SkillVersionId, "the first link in the assistant's order brings it");

        // Excluded on one link only: the other link still brings it.
        var excluded = assistant with
        {
            Published = assistant.Published! with { Skills = [new AssistantSkillLink(catalog.Skills.Keys.Single(), [built.ToolId]), new AssistantSkillLink(skillId, [])] },
        };
        ToolPolicy.Authorize(run with { Assistant = excluded }, config, ToolName)!.SkillVersionId.ShouldBe(versionId);
    }

    [Theory]
    [InlineData(ClientKinds.OpenWebUi, "read")]
    [InlineData(ClientKinds.OwnClient, "read")]
    [InlineData(ClientKinds.Teams, "read")]
    [InlineData(ClientKinds.Widget, "read")]
    [InlineData(ClientKinds.Integration, "none")]
    [InlineData(ClientKinds.EntraApp, "none")]
    [InlineData(ClientKinds.McpClient, "none")]
    [InlineData(ClientKinds.Internal, "none")]
    public void Client_kinds_start_with_the_design_default(string kind, string policy) => ClientToolPolicies.DefaultFor(kind).ShouldBe(policy);

    [Fact]
    public void A_client_entry_calls_no_tool_unless_set() =>
        new ClientEntry(Guid.NewGuid(), "c", ClientKinds.OpenWebUi, Classification.Public, false, true).ToolPolicy.ShouldBe(ClientToolPolicies.None);

    /// <summary>The property of §11.1: <c>Authorize(name) ≠ null ⇔ name ∈ Visible()</c>, over the visible names and others.</summary>
    private static void AssertProperty(Built built)
    {
        var visible = ToolPolicy.Visible(built.Run, built.Config);
        var names = visible.Select(b => b.ModelName).ToHashSet(StringComparer.Ordinal);
        names.Count.ShouldBe(visible.Count, "model names are unique");
        foreach (var name in names.Concat([ToolName, "kommun_other", BuiltInToolNames.LoadSkill, BuiltInToolNames.ReadSkillFile, "load_skill ", "x"]))
        {
            var binding = ToolPolicy.Authorize(built.Run, built.Config, name);
            (binding is not null).ShouldBe(names.Contains(name), name);
            if (binding is not null)
            {
                binding.ShouldBe(visible.Single(b => b.ModelName == name));
            }
        }
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
