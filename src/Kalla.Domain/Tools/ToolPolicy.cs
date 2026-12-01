using System.Text.Json;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;

namespace Kalla.Domain.Tools;

/// <summary>The built-in tools (tools design §6.3): run in process under the run's access decisions, never on a tool server.</summary>
public enum BuiltInTool { SearchKnowledge, LoadSkill, ReadSkillFile, CurrentDate }

/// <summary>The model names of the built-ins (tools design §6.3), stored as <c>builtin:&lt;name&gt;</c> (§6.11).</summary>
public static class BuiltInToolNames
{
    public const string SearchKnowledge = "search_knowledge";
    public const string LoadSkill = "load_skill";
    public const string ReadSkillFile = "read_skill_file";
    public const string CurrentDate = "current_date";

    public static string Of(BuiltInTool tool) => tool switch
    {
        BuiltInTool.SearchKnowledge => SearchKnowledge,
        BuiltInTool.LoadSkill => LoadSkill,
        BuiltInTool.ReadSkillFile => ReadSkillFile,
        BuiltInTool.CurrentDate => CurrentDate,
        _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null),
    };

    public static bool IsBuiltIn(string modelName) => modelName is SearchKnowledge or LoadSkill or ReadSkillFile or CurrentDate;
}

/// <summary>
/// How an agent assistant's skills reach the model (tools design §3.9): <see cref="Static"/> (every body in the system
/// prompt, all active from step 1) or <see cref="Progressive"/> (a catalogue and <c>load_skill</c>).
/// </summary>
public enum SkillInclusion { Static, Progressive }

/// <summary>
/// One entry of the model's tools list (tools design §2.3). A server tool carries its tool, pinned definition and the skill
/// version that brought it (none for a tool linked directly), with the pinned description and input schema; a built-in
/// carries <see cref="BuiltIn"/>, and its parameters and description are <c>BuiltInTools</c>' (Kalla.Answering, §2.1): here
/// <see cref="Parameters"/> is <c>default</c> and <see cref="Description"/> empty.
/// </summary>
public sealed record ToolBinding(
    string ModelName, Guid? ToolId, Guid? DefinitionId, Guid? SkillId, Guid? SkillVersionId, BuiltInTool? BuiltIn, JsonElement Parameters, string Description);

/// <summary>
/// What a run brings to the tool policy (tools design §5.2): who asks, the assistant, the active skill versions (statically
/// included ∪ loaded in this run), the run's effective level (fixed at its start, §5.3), the department grants are checked
/// for, how skills are included, and the tools this process has disabled in memory after unexpected drift (§4.4).
/// </summary>
public sealed record RunPolicyState(
    RagPrincipal Who, AssistantEntry Assistant, IReadOnlySet<Guid> ActiveSkillVersionIds, string EffectiveLevel, Guid DepartmentId,
    SkillInclusion Inclusion = SkillInclusion.Static, IReadOnlySet<Guid>? DisabledToolIds = null);

/// <summary>
/// The tool policy (tools design §5.1, §5.2; identity design §4.3 step 12): four layers, deny by default, each only
/// narrowing. Pure, so the listing and every call are decided by the same function over the same state.
/// </summary>
public static class ToolPolicy
{
    /// <summary>The longest description sent to a model (tools design §6.4).</summary>
    public const int MaxDescriptionLength = 1024;

    /// <summary>
    /// The model's tools for one step, sorted by <see cref="ToolBinding.ModelName"/> (ordinal), so the prefix stays the
    /// same between calls. Built-ins pass by construction: <c>search_knowledge</c> and <c>current_date</c> always,
    /// <c>load_skill</c> for a progressive assistant with a served skill, <c>read_skill_file</c> when an active skill version
    /// has files. A server tool is listed only when every layer passes: (4) the client's <c>ToolPolicy</c> is <c>read</c>;
    /// (3) and (2) the assistant's published version links it directly, or a skill linked there brings it, that link does not
    /// exclude it and the skill's served version is active in the run and links it; (1) the tool is usable (§4.1, §5.5),
    /// granted to the run's department, and its server's clearance and result level fit the effective level (§5.3). A tool
    /// both linked directly and brought by a skill is listed once, as the direct link (no skill on its binding). A name two
    /// server tools would share, or one equal to a built-in's, is dropped (fail closed).
    /// </summary>
    public static IReadOnlyList<ToolBinding> Visible(RunPolicyState run, PolicySnapshot config)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(config);
        var catalog = config.ToolCatalog;
        var published = run.Assistant.Published;

        // The served version of each linked skill, in link order.
        var linked = new List<(AssistantSkillLink Link, SkillEntry Skill, SkillVersionEntry Version)>();
        foreach (var link in published?.Skills ?? [])
        {
            if (catalog.Skills.TryGetValue(link.SkillId, out var skill) && skill.ServedVersionId is { } served &&
                catalog.SkillVersions.TryGetValue(served, out var version) && version.SkillId == skill.Id)
            {
                linked.Add((link, skill, version));
            }
        }

        var active = linked.Where(l => run.ActiveSkillVersionIds.Contains(l.Version.Id)).ToList();

        var builtIns = new List<BuiltInTool> { BuiltInTool.SearchKnowledge, BuiltInTool.CurrentDate };
        if (run.Inclusion == SkillInclusion.Progressive && linked.Count > 0)
        {
            builtIns.Add(BuiltInTool.LoadSkill);
        }

        if (active.Any(l => l.Version.HasFiles))
        {
            builtIns.Add(BuiltInTool.ReadSkillFile);
        }

        var servers = new List<ToolBinding>();
        if (ClientAllowsTools(run, config) && Levels.Rank(run.EffectiveLevel) is not null)
        {
            var seen = new HashSet<Guid>();

            // A direct link passes layers 2 and 3 (§5.1, user 2026-11-30), first, so a tool linked directly and by a skill is
            // listed once, as the direct link: it stays listed whether or not the skill is active.
            foreach (var toolId in published?.ToolIds ?? [])
            {
                if (seen.Add(toolId) && ServerTool(run, catalog, toolId, null, null) is { } binding)
                {
                    servers.Add(binding);
                }
            }

            foreach (var (link, skill, version) in active)
            {
                foreach (var toolId in version.ToolIds)
                {
                    if (link.ExcludedToolIds.Contains(toolId) || !seen.Add(toolId) ||
                        ServerTool(run, catalog, toolId, skill.Id, version.Id) is not { } binding)
                    {
                        continue;
                    }

                    servers.Add(binding);
                }
            }
        }

        var result = builtIns.Select(b => new ToolBinding(BuiltInToolNames.Of(b), null, null, null, null, b, default, string.Empty)).ToList();
        result.AddRange(servers
            .GroupBy(b => b.ModelName, StringComparer.Ordinal)
            .Where(g => g.Count() == 1 && !BuiltInToolNames.IsBuiltIn(g.Key))
            .Select(g => g.Single()));
        result.Sort((a, b) => string.CompareOrdinal(a.ModelName, b.ModelName));
        return result;
    }

    /// <summary>The binding of <paramref name="modelName"/> in <see cref="Visible"/> of the same state, or null: the same filter.</summary>
    public static ToolBinding? Authorize(RunPolicyState run, PolicySnapshot config, string modelName) =>
        Visible(run, config).SingleOrDefault(b => string.Equals(b.ModelName, modelName, StringComparison.Ordinal));

    /// <summary>
    /// Whether a tool is usable (tools design §4.1): server <c>active</c> with consistent levels and residency; tool
    /// <c>active</c>, allowed and <c>read</c> (§5.5, and its pinned annotations say read-only); a pinned definition of this
    /// tool that is approved (§4.5); not disabled in memory after drift (§4.4).
    /// </summary>
    public static bool IsUsable(ToolEntry tool, ToolCatalog catalog, IReadOnlySet<Guid>? disabledInMemory = null)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog.Servers.TryGetValue(tool.ServerId, out var server) && server.State == ToolServerStates.Active && ToolLevels.IsValid(server) &&
               tool.State == ToolStates.Active && tool.IsAllowed && tool.RiskLevel == ToolRiskLevels.Read &&
               tool.PinnedDefinitionId is { } pinned && catalog.Definitions.TryGetValue(pinned, out var definition) && definition.ToolId == tool.Id &&
               definition.IsApproved && ToolRiskLevels.FromAnnotations(definition.Annotations) == ToolRiskLevels.Read &&
               disabledInMemory?.Contains(tool.Id) != true;
    }

    private static bool ClientAllowsTools(RunPolicyState run, PolicySnapshot config) =>
        config.Clients.TryGetValue(run.Who.Client.Id, out var client) && client.IsEnabled && client.ToolPolicy == ClientToolPolicies.Read;

    private static ToolBinding? ServerTool(RunPolicyState run, ToolCatalog catalog, Guid toolId, Guid? skillId, Guid? skillVersionId)
    {
        if (!catalog.Tools.TryGetValue(toolId, out var tool) || !IsUsable(tool, catalog, run.DisabledToolIds))
        {
            return null;
        }

        var server = catalog.Servers[tool.ServerId];
        if (!(tool.AllDepartments || tool.GrantedDepartments.Contains(run.DepartmentId)) ||
            !ToolLevels.MayReceive(server, run.EffectiveLevel) || !ToolLevels.ResultWithin(server, run.EffectiveLevel) ||
            ToolModelNames.For(server.Slug, tool.Name) is not { } name)
        {
            return null;
        }

        var definition = catalog.Definitions[tool.PinnedDefinitionId!.Value];
        return new ToolBinding(name, tool.Id, definition.Id, skillId, skillVersionId, null, definition.InputSchema, Cap(definition.Description));
    }

    /// <summary>The first 1,024 characters, never splitting a surrogate pair.</summary>
    private static string Cap(string description)
    {
        if (description.Length <= MaxDescriptionLength)
        {
            return description;
        }

        var length = char.IsHighSurrogate(description[MaxDescriptionLength - 1]) ? MaxDescriptionLength - 1 : MaxDescriptionLength;
        return description[..length];
    }
}
