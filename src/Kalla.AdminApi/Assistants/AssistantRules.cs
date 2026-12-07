using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Settings;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// The assistant rules of P1a (admin design §4.6): V3 (level ≥ every linked collection), V7 (every audience client's ceiling
/// ≥ the level), V8's ceiling (the ladder of max(level, ceilings of the audience clients that store history)), V9
/// (<c>sensitive</c> only for clients without history when the policy says so), V11 (≤ 20 collections, each of the
/// assistant's department or shared with it, ≤ 20 topics per link in the chunk tag format), V15 (not-found texts and links), V17 (query step ranges), V34 (the definition resolves;
/// description and contact set), V36 (a <c>public</c> assistant with general knowledge needs <c>confirmGeneralKnowledge</c>, #445)
/// and V39's refusals (the gateway key, <see cref="GatewayKeyRules"/>). Returned as problems: refusals on publish, warnings on draft save.
/// </summary>
public static class AssistantRules
{
    /// <summary>The residency ceiling V8 checks the model at.</summary>
    public static Residency Ceiling(Assistant assistant, IReadOnlyList<Client> audience)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(audience);
        var level = audience.Where(c => c.StoresHistory).Select(c => c.ClassificationCeiling).Append(assistant.Classification).MaxBy(Levels.Rank)!;
        return ResidencyCeiling.ForLevel(level);
    }

    public static async Task<IReadOnlyList<RuleProblem>> CheckAsync(AdminContext admin, Assistant assistant, AssistantVersion version, IReadOnlyList<Client> audience,
        CancellationToken ct, bool publishing = false, bool confirmGeneralKnowledge = false, GatewayModelCheck? asKey = null)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        var problems = new List<RuleProblem>();

        // V34: the definition resolves (the model a chat row of the mirror); description and contact are set.
        if (publishing)
        {
            if (string.IsNullOrWhiteSpace(assistant.Description) || string.IsNullOrWhiteSpace(assistant.ContactName) || string.IsNullOrWhiteSpace(assistant.ContactEmail))
            {
                problems.Add(new(AdminErrorCodes.AssistantContactMissing, null, []));
            }

            if (string.IsNullOrWhiteSpace(version.GatewayModel) || !await admin.Db.GatewayModels.AsNoTracking()
                    .AnyAsync(m => m.Name == version.GatewayModel && m.ModelKind == GatewayModelModelKinds.Chat, ct))
            {
                problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "model " + (version.GatewayModel ?? "(none)") }, []));
            }
        }

        // V11 and V34: ≤ 20 collections, every one live and of the assistant's department or shared with it (admin design §3.2).
        var ids = version.LinkedCollectionIds().Distinct().ToList();
        if (ids.Count > AssistantVersion.MaxCollections)
        {
            problems.Add(new(AdminErrorCodes.TooManyCollections, null, []));
        }

        var collections = await admin.Db.Collections.AsNoTracking().Where(c => ids.Contains(c.Id) && c.DeletedAt == null).ToListAsync(ct);
        var missing = ids.Except(collections.Select(c => c.Id)).ToList();
        if (missing.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "collection" }, [.. missing.Select(m => m.ToString())]));
        }

        // The built-in handbook is linked by no assistant (admin design §19.1): it is said as such, not as another department's.
        var builtIn = collections.Where(c => c.Kind == CollectionKinds.Handbook).Select(c => c.Id).ToList();
        if (builtIn.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.CollectionBuiltIn, null, [.. builtIn.Select(b => b.ToString())]));
        }

        var linkable = await CollectionSharing.LinkableAsync(admin.Db, assistant.DepartmentId, ids, ct);
        // The ids, not the names: the names belong to another department that has not shared them.
        var foreign = collections.Where(c => !linkable.Contains(c.Id) && !builtIn.Contains(c.Id)).Select(c => c.Id.ToString()).ToList();
        if (foreign.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.CollectionNotShared, null, foreign));
        }

        // V11: ≤ 20 topics per link, each in the chunk tag format (processing design §7).
        var names = collections.ToDictionary(c => c.Id, c => c.Name);
        var badTopics = version.CollectionLinks.Where(l => l.Tags.Count > CollectionLink.MaxTags || !l.Tags.All(TopicTags.IsValid))
            .Select(l => names.GetValueOrDefault(l.CollectionId) ?? l.CollectionId.ToString()).Distinct().ToList();
        if (badTopics.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.TopicInvalid, null, badTopics));
        }

        if (publishing && ids.Count == 0)
        {
            problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "collection" }, []));
        }

        // V3: the assistant's level is at least every linked collection's.
        var above = collections.Where(c => Levels.Rank(c.Classification) > Levels.Rank(assistant.Classification)).ToList();
        if (above.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.AssistantBelowCollection,
                new Dictionary<string, string> { ["collection"] = above[0].Name, ["level"] = above[0].Classification }, [.. above.Select(c => c.Name)]));
        }

        // V4, V12 and V34's skill part, with the tool rules each served version brings (tools design §3.5, §3.9; B-87's SkillRules).
        problems.AddRange(await AssistantLinkRules.LinkProblemsAsync(admin, assistant, version, publishing, ct));

        problems.AddRange(await AudienceRulesAsync(admin, assistant, audience, ct));
        var model = await admin.Db.GatewayModels.AsNoTracking().SingleOrDefaultAsync(m => m.Name == version.GatewayModel, ct);
        problems.AddRange(QuerySteps(version.QuerySteps, model, await AssistantQueries.AnswerCeilingAsync(admin, ct)));
        if (!confirmGeneralKnowledge && NeedsGeneralKnowledgeConfirmation(assistant, version.QuerySteps))
        {
            problems.Add(new RuleProblem(AdminErrorCodes.GeneralKnowledgePublicUnconfirmed,
                new Dictionary<string, string> { ["level"] = assistant.Classification, ["generalKnowledge"] = GeneralKnowledgeValue(version.QuerySteps)! }, []));
        }

        problems.AddRange(await NotFoundAsync(admin, version.NotFound, ct));
        // V39: the assistant's gateway key against this version's models at the V8 ceiling; as the key once the gateway acts as
        // keys (B-43), when then publish and restore also need a key.
        if (publishing && asKey is { ActsAsKeys: true } && assistant.GatewayKeyId is null)
        {
            problems.Add(new(AdminErrorCodes.GatewayKeyRequired, null, []));
        }

        problems.AddRange(await GatewayKeyRules.CheckAsync(admin, assistant.GatewayKeyId, assistant.DepartmentId, Ceiling(assistant, audience),
            await GatewayKeyRules.AssistantModelsAsync(admin, version, ct), ct, asKey));
        return problems;
    }

    /// <summary>V7 and V9 for an audience.</summary>
    public static async Task<IReadOnlyList<RuleProblem>> AudienceRulesAsync(AdminContext admin, Assistant assistant, IReadOnlyList<Client> audience, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(audience);
        var problems = new List<RuleProblem>();
        var below = audience.Where(c => Levels.Rank(c.ClassificationCeiling) < Levels.Rank(assistant.Classification)).Select(c => c.Name).ToList();
        if (below.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.AudienceAboveCeiling, new Dictionary<string, string> { ["level"] = assistant.Classification }, below));
        }

        if (assistant.Classification == Classification.Sensitive && audience.Any(c => c.StoresHistory))
        {
            var policy = await admin.Db.DataProtectionPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Classification == Classification.Sensitive, ct)
                ?? DataProtectionEndpoints.Defaults(Classification.Sensitive);
            if (policy.ClientsWithoutHistoryOnly)
            {
                problems.Add(new(AdminErrorCodes.ClientStoresHistory, null, [.. audience.Where(c => c.StoresHistory).Select(c => c.Name)]));
            }
        }

        return problems;
    }

    /// <summary>The upper bound of <c>answer.maxOutputTokens</c> when the model's output limit is unknown (V17).</summary>
    public const int UnknownOutputLimit = 1_000_000;

    /// <summary>The upper bound of <c>answer.contextTokens</c> when the model's window is unknown (V17).</summary>
    public const int UnknownContextWindow = 1_048_576;

    /// <summary>
    /// V17 (chat design §5–§6, §10.3): the types and ranges of the query steps that exist in P1a. The integer fields are
    /// checked with <see cref="Kalla.Answering.Chat.AssistantChatSettings.TryInt"/>, the runtime's own reader, so a value
    /// the runtime would replace by its default (a fraction, a string, <c>10.0</c>) is refused here. The answer's two
    /// overrides are bounded by the version's model row (Decisions "Answer length from the model"): absent means the model's
    /// limit; set, at most the model's limit, or a wide bound when the mirror does not know it. A draft whose override is
    /// above a limit lowered later gets the warning; the runtime lowers it to the limit.
    /// </summary>
    public static IEnumerable<RuleProblem> QuerySteps(string json, GatewayModel? model, int? answerCeiling = null)
    {
        var steps = JsonNode.Parse(json) as JsonObject ?? [];
        var problems = new List<string>();
        CheckInt(steps["retrieval"]?["topK"], 1, 50, "retrieval.topK");
        CheckInt(steps["history"]?["maxMessages"], 0, 20, "history.maxMessages");
        CheckInt(steps["history"]?["maxTokens"], 0, 8000, "history.maxTokens");
        // The platform ceiling bounds it too: lowering the ceiling below an override is a warning on the draft (§6.3).
        CheckInt(steps["answer"]?["maxOutputTokens"], 64, Math.Min(model?.MaxOutputTokens ?? UnknownOutputLimit, answerCeiling ?? int.MaxValue), "answer.maxOutputTokens");
        CheckInt(steps["answer"]?["contextTokens"], 4096, model?.ContextWindow ?? UnknownContextWindow, "answer.contextTokens");
        Check(steps["answer"]?["temperature"], 0, 1, "answer.temperature");
        if (steps["condense"]?["enabled"] is { } condense && !(condense is JsonValue c && c.GetValueKind() is JsonValueKind.True or JsonValueKind.False))
        {
            problems.Add("condense.enabled");
        }

        if (steps["answer"]?["language"] is JsonValue language && language.GetValueKind() == JsonValueKind.String && language.GetValue<string>() is not ("auto" or "sv"))
        {
            problems.Add("answer.language");
        }

        // retrieval.rerank (Decisions "Rerank pulled forward", B-16): off, chat or gateway; absent is off. A reranker the
        // platform has no model for is not a problem: rerank is optional and such an assistant gets the fused order.
        if (steps["retrieval"]?["rerank"] is { } rerank &&
            !(rerank is JsonValue r && r.GetValueKind() == JsonValueKind.String && Kalla.Domain.Retrieval.RerankerKinds.All.Contains(r.GetValue<string>())))
        {
            problems.Add("retrieval.rerank");
        }

        if (steps["answer"]?["generalKnowledge"] is { } generalKnowledge &&
            !(generalKnowledge is JsonValue g && g.GetValueKind() == JsonValueKind.String && Kalla.Answering.Chat.GeneralKnowledgeLevels.All.Contains(g.GetValue<string>())))
        {
            problems.Add("answer.generalKnowledge");
        }

        return problems.Select(p => new RuleProblem(AdminErrorCodes.QueryStepsInvalid, new Dictionary<string, string> { ["field"] = p }, []));

        void Check(JsonNode? node, double min, double max, string name)
        {
            if (node is null)
            {
                return;
            }

            if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || v.GetValue<double>() < min || v.GetValue<double>() > max)
            {
                problems.Add(name);
            }
        }

        void CheckInt(JsonNode? node, int min, int max, string name)
        {
            if (node is null)
            {
                return;
            }

            if (Kalla.Answering.Chat.AssistantChatSettings.TryInt(node) is not { } value || value < min || value > max)
            {
                problems.Add(name);
            }
        }
    }

    /// <summary>
    /// V36 (Decisions "General knowledge on a public assistant", #445): a <c>public</c> assistant whose version uses general
    /// knowledge (<c>supplement</c>, <c>fallback</c> or <c>open</c>) needs an explicit confirmation.
    /// </summary>
    public static bool NeedsGeneralKnowledgeConfirmation(Assistant assistant, string querySteps)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        return assistant.Classification == Classification.Public && GeneralKnowledgeValue(querySteps) is { } value
            && value != Kalla.Answering.Chat.GeneralKnowledgeLevels.Off;
    }

    private static string? GeneralKnowledgeValue(string json) =>
        (JsonNode.Parse(json) as JsonObject)?["answer"]?["generalKnowledge"] is JsonValue g && g.GetValueKind() == JsonValueKind.String ? g.GetValue<string>() : null;

    /// <summary>V15 (chat design §9.4, §10.1): texts ≤ 1,000 characters, ≤ 5 links, https, hosts in <c>Settings.Chat.allowedLinkHosts</c>.</summary>
    private static async Task<IEnumerable<RuleProblem>> NotFoundAsync(AdminContext admin, string json, CancellationToken ct)
    {
        var notFound = JsonNode.Parse(json) as JsonObject ?? [];
        var problems = new List<RuleProblem>();
        foreach (var language in new[] { "sv", "en" })
        {
            if (notFound[language] is JsonValue text && text.GetValueKind() == JsonValueKind.String && text.GetValue<string>().Length > 1000)
            {
                problems.Add(new(AdminErrorCodes.QueryStepsInvalid, new Dictionary<string, string> { ["field"] = "notFound." + language }, []));
            }
        }

        if (notFound["links"] is not JsonArray links || links.Count == 0)
        {
            return problems;
        }

        var chat = JsonNode.Parse(await admin.Db.Settings.AsNoTracking().Select(s => s.Chat).SingleOrDefaultAsync(ct) ?? "{}") as JsonObject ?? [];
        var allowed = (chat["allowedLinkHosts"] as JsonArray)?.Select(h => h?.GetValue<string>()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var bad = new List<string>();
        foreach (var link in links.Take(6))
        {
            var url = link?["url"]?.GetValue<string>();
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !allowed.Contains(uri.Host))
            {
                bad.Add(url ?? "(none)");
            }
        }

        if (links.Count > 5 || bad.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.LinkHostNotAllowed, null, bad));
        }

        return problems;
    }
}
