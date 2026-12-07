using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Skills;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// An assistant version's skill and tool links checked (tools design §3.5, §3.9, §5.1–§5.4; admin design V4, V5, V6, V12, V13,
/// V14, V34): warnings on draft save, refusals on publish and restore, and the re-checks when a skill is served or a tool
/// server changes. Called from the assistant routes, <see cref="SkillRules.ServeProblemsAsync"/>, <see cref="ToolDependants"/>
/// and <see cref="ToolLinkRules"/>.
/// </summary>
public static class AssistantLinkRules
{
    /// <summary>V12: the skill bodies of an assistant without tools, in estimated tokens (tools design §3.9).</summary>
    public const int MaxRagSkillTokens = AssistantSkills.MaxRagTokens;

    /// <summary>
    /// An assistant version's skill and direct tool links on draft save (warnings) and on publish and restore (refusals): V34's
    /// skill part (each linked skill exists and, when <paramref name="publishing"/>, a skill the assistant may use has a served
    /// version: always the served version is included, tools design §3.5), V12's direct tool part
    /// (<see cref="ToolLinkRules.ProblemsAsync"/>), then <see cref="AssistantProblemsAsync"/> with each served version and the
    /// direct tools (V4, V5, V6, V12, V13, V14). None without links.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> LinkProblemsAsync(AdminContext admin, Assistant assistant, AssistantVersion version, bool publishing,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        if (version.Skills.Count == 0 && version.Tools.Count == 0)
        {
            return [];
        }

        var problems = new List<RuleProblem>();
        problems.AddRange(await ToolLinkRules.ProblemsAsync(admin, assistant, version, ct));
        var ids = version.Skills.Select(l => l.SkillId).Distinct().ToList();
        var skills = await admin.Db.Skills.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name, s.ServedVersionId }).ToListAsync(ct);
        var missing = ids.Where(id => skills.All(s => s.Id != id)).ToList();
        if (missing.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "skill" }, [.. missing.Select(m => m.ToString())]));
        }

        if (publishing)
        {
            // Named only when the assistant's department may use the skill; another department's unshared skill is skill_not_shared.
            var usable = await SkillRules.UsableAsync(admin.Db, assistant.DepartmentId, ids, ct);
            var unserved = skills.Where(s => s.ServedVersionId is null && usable.Contains(s.Id)).Select(s => s.Name).ToList();
            if (unserved.Count > 0)
            {
                problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "skill" }, unserved));
            }
        }

        problems.AddRange(await AssistantProblemsAsync(admin, assistant, version, new Dictionary<Guid, SkillVersion>(), ct));
        return problems;
    }

    /// <summary>
    /// Whether an assistant version uses tools (admin design §4.5 <c>usesTools</c>, derived, never written;
    /// <see cref="AssistantSkills.UsesTools"/>): it links a tool directly, or a linked skill's served version links a tool the
    /// link does not exclude.
    /// </summary>
    public static async Task<bool> UsesToolsAsync(AdminContext admin, IReadOnlyList<SkillLink> links, IReadOnlyList<ToolLink> direct, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(direct);
        if (direct.Count > 0)
        {
            return true;
        }

        if (links.Count == 0)
        {
            return false;
        }

        var ids = links.Select(l => l.SkillId).Distinct().ToList();
        var served = await admin.Db.Skills.AsNoTracking().Where(s => ids.Contains(s.Id) && s.ServedVersionId != null)
            .ToDictionaryAsync(s => s.Id, s => s.ServedVersionId!.Value, ct);
        var versionIds = served.Values.ToList();
        var tools = (await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => versionIds.Contains(l.SkillVersionId)).ToListAsync(ct))
            .ToLookup(l => l.SkillVersionId, l => l.ToolId);
        return links.Any(l => served.TryGetValue(l.SkillId, out var v) && tools[v].Any(t => !l.ExcludedToolIds.Contains(t)));
    }

    /// <summary>
    /// The skill and tool rules of one assistant version (V4, V5, V6, V12, V13, V14) with each linked skill's served version, or
    /// the version in <paramref name="served"/> for a skill it names (a serve or rollback being checked), and the tools linked
    /// directly (tools design §5.1, §5.4: the composition is the direct tools and every served skill's tools). A skill not served
    /// yet contributes nothing.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> AssistantProblemsAsync(AdminContext admin, Assistant assistant, AssistantVersion version,
        IReadOnlyDictionary<Guid, SkillVersion> served, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(served);
        var problems = new List<RuleProblem>();
        var links = version.Skills.DistinctBy(l => l.SkillId).ToList();
        if (links.Count > AssistantVersion.MaxSkills)
        {
            problems.Add(new(AdminErrorCodes.TooManySkills, null, []));
        }

        var skillIds = links.Select(l => l.SkillId).ToList();
        var skills = await admin.Db.Skills.AsNoTracking().Where(s => skillIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var shared = (await admin.Db.SkillShares.AsNoTracking().Where(s => skillIds.Contains(s.SkillId) && s.DepartmentId == assistant.DepartmentId)
            .Select(s => s.SkillId).ToListAsync(ct)).ToHashSet();
        var foreign = skills.Values.Where(s => s.DepartmentId is { } d && d != assistant.DepartmentId && !shared.Contains(s.Id)).Select(s => s.Name).ToList();
        if (foreign.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.SkillNotShared, null, foreign));
        }

        // Each linked skill's version as it would be served.
        var servedIds = skills.Values.Where(s => !served.ContainsKey(s.Id) && s.ServedVersionId is not null).Select(s => s.ServedVersionId!.Value).ToList();
        var versions = (await admin.Db.SkillVersions.AsNoTracking().Where(v => servedIds.Contains(v.Id)).ToListAsync(ct))
            .Concat(served.Values.Where(v => skills.ContainsKey(v.SkillId))).ToDictionary(v => v.SkillId);

        // V4: the assistant's level is at least each linked skill's.
        var levels = versions.Values.Select(v => (Skill: skills[v.SkillId], Level: SkillManifest.ClassificationOf(v.Manifest) ?? skills[v.SkillId].Classification)).ToList();
        var above = levels.Where(s => !Kalla.Domain.Access.Levels.AtMost(s.Level, assistant.Classification)).ToList();
        if (above.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.AssistantBelowSkill,
                new Dictionary<string, string> { ["skill"] = above[0].Skill.Name, ["level"] = above[0].Level }, [.. above.Select(s => s.Skill.Name)]));
        }

        // The tools the assistant reaches: those linked directly (layer 2, user 2026-11-30), then each served version's links less
        // the link's excluded tools (tools design §5.1 layer 3).
        var versionIds = versions.Values.Select(v => v.Id).ToList();
        var linkRows = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => versionIds.Contains(l.SkillVersionId)).ToListAsync(ct);
        var toolIds = ToolLink.Ids(version.Tools).Concat(links.Where(l => versions.ContainsKey(l.SkillId))
            .SelectMany(l => linkRows.Where(r => r.SkillVersionId == versions[l.SkillId].Id && !l.ExcludedToolIds.Contains(r.ToolId)).Select(r => r.ToolId)))
            .Distinct().ToList();
        var tools = await admin.Db.Tools.AsNoTracking().Where(t => toolIds.Contains(t.Id)).ToListAsync(ct);
        var serverIds = tools.Select(t => t.ToolServerId).Distinct().ToList();
        var servers = await admin.Db.ToolServers.AsNoTracking().Where(s => serverIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        // The mode is decided on the links alone (data-model §2.1): a direct link to a tool that no longer exists still makes one.
        var usesTools = tools.Count > 0 || version.Tools.Count > 0;

        // V5 and V6 (tools design §5.3): each reachable server may receive the run's level and returns no more than it.
        var history = await AssistantEndpoints.AudienceClientsAsync(admin, assistant.Id, ct);
        var ceilings = history.Where(c => c.StoresHistory).Select(c => c.ClassificationCeiling).ToList();
        var uncleared = servers.Values.Where(s => !ToolLevels.ClearanceCovers(s.Clearance, assistant.Classification, ceilings)).Select(s => s.Name).ToList();
        if (uncleared.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolClearance, null, uncleared));
        }

        var returnsAbove = servers.Values.Where(s => !Kalla.Domain.Access.Levels.AtMost(s.ResultClassification, assistant.Classification)).Select(s => s.Name).ToList();
        if (returnsAbove.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolResultLevel, null, returnsAbove));
        }

        // V12 (tools design §3.9): without tools, every body goes into the prompt, at most 6,000 estimated tokens together.
        if (!usesTools)
        {
            var tokens = versions.Values.Sum(v => SkillPackage.EstimateTokens(v.Instructions));
            if (tokens > MaxRagSkillTokens)
            {
                problems.Add(new(AdminErrorCodes.SkillBodiesTooLong, new Dictionary<string, string> { ["tokens"] = tokens.ToString(CultureInfo.InvariantCulture) }, []));
            }
        }

        if (usesTools)
        {
            problems.AddRange(await TrifectaAsync(admin, assistant, version, tools, servers, ct));
            // V14: an assistant that uses tools needs a model with tool support and a synced price (tools design §6.4–§6.5).
            var model = await admin.Db.GatewayModels.AsNoTracking().SingleOrDefaultAsync(m => m.Name == version.GatewayModel, ct);
            var name = version.GatewayModel ?? "(none)";
            if (model is not { SupportsTools: true })
            {
                problems.Add(new(AdminErrorCodes.ModelNoTools, new Dictionary<string, string> { ["model"] = name }, [name]));
            }

            if (model is not { InputPerMillionUsd: not null, OutputPerMillionUsd: not null })
            {
                problems.Add(new(AdminErrorCodes.PriceUnknown, new Dictionary<string, string> { ["model"] = name }, [name]));
            }

            // V14: the stored limits within the hard caps (a cap lowered after they were saved; the run lowers them anyway).
            if (AgentLimits.FromQuerySteps(version.QuerySteps)?.FirstAbove(AgentLimits.HardCaps) is { } aboveCap)
            {
                problems.Add(new(AdminErrorCodes.LimitAboveCap, new Dictionary<string, string> { ["field"] = aboveCap }, [aboveCap]));
            }
        }

        return problems;
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>V13 (tools design §5.4): the composition of the version's collections and the reachable tools.</summary>
    private static async Task<IEnumerable<RuleProblem>> TrifectaAsync(AdminContext admin, Assistant assistant, AssistantVersion version, IReadOnlyList<Tool> tools,
        Dictionary<Guid, ToolServer> servers, CancellationToken ct)
    {
        var collectionIds = version.LinkedCollectionIds().Distinct().ToList();
        var collections = await admin.Db.Collections.AsNoTracking().Where(c => collectionIds.Contains(c.Id) && c.DeletedAt == null)
            .Select(c => new { c.Id, c.Name, c.Classification, ThirdParty = admin.Db.Sources.Any(s => s.CollectionId == c.Id && s.DeletedAt == null && s.ContainsThirdPartyText) })
            .ToListAsync(ct);
        var pinned = tools.Select(t => t.PinnedDefinitionId).OfType<Guid>().ToList();
        var definitions = await admin.Db.ToolDefinitions.AsNoTracking().Where(d => pinned.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        using var failClosed = JsonDocument.Parse("true");
        var entries = new List<TrifectaToolEntry>();
        foreach (var tool in tools)
        {
            var definition = tool.PinnedDefinitionId is { } p ? definitions.GetValueOrDefault(p) : null;
            // A tool without a pinned definition takes free text and is open-world as far as this check knows (fail closed).
            var schema = definition is null ? failClosed.RootElement.Clone() : Element(definition.InputSchema);
            bool? openWorld = definition?.Annotations is { } annotations && JsonNode.Parse(annotations)?["openWorldHint"] is JsonValue hint &&
                hint.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? hint.GetValue<bool>() : null;
            var server = servers[tool.ToolServerId];
            entries.Add(new(tool.Id, $"{server.Slug}/{tool.Name}", server.ResultClassification, server.ContainsThirdPartyText, tool.RiskLevel, openWorld, schema));
        }

        var result = LethalTrifecta.Evaluate(new(assistant.Classification,
            [.. collections.Select(c => new TrifectaCollectionEntry(c.Id, c.Name, c.Classification, c.ThirdParty))], entries));
        if (!result.Refused)
        {
            return [];
        }

        return [new RuleProblem(AdminErrorCodes.LethalTrifecta, null,
            [.. collections.Where(c => result.Collections.Contains(c.Id)).Select(c => c.Name), .. entries.Where(t => result.Tools.Contains(t.Id)).Select(t => t.Name)])];
    }
}
