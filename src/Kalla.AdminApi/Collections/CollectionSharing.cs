using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.Pipelines.Processing;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Collections;

/// <summary>
/// Sharing a collection with other departments and its topics (admin design §3.2, §4.5; Decisions "Organisation:
/// department-owned, municipality-shared knowledge bases with topics (user, 2026-11-02)"): the sharing route with V35,
/// the topics route, and which collections another department may see and link (V11). Sharing gives read use through
/// assistants only: a department the collection is shared with sees its summary and topics, never its sources,
/// documents, settings or evaluation (those routes stay scoped to the owner, so they answer 404).
/// </summary>
public static class CollectionSharing
{
    public static RouteGroupBuilder MapCollectionSharing(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var collections = api.MapGroup("/collections").WithTags("Collections");

        collections.MapPut("/{id:guid}/sharing", async (Guid id, SharingRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var saved = await admin.WriteAsync(async attempt =>
                {
                    var collection = await CollectionEndpoints.LoadAsync(admin, id, attempt);
                    admin.ExpectVersion(collection, request.Version);
                    var owner = CollectionEndpoints.DepartmentOf(collection);
                    var shares = await admin.Db.CollectionShares.Where(s => s.CollectionId == id).ToListAsync(attempt);
                    var requested = request.DepartmentIds.Distinct().ToList();
                    if (request.SharedWith != CollectionSharingLevels.Selected && requested.Count > 0)
                    {
                        throw AdminFaults.Field("departmentIds", AdminErrorCodes.InvalidValue);
                    }

                    if (request.SharedWith == CollectionSharingLevels.Selected)
                    {
                        // Active departments other than the owner, at least one.
                        var active = await admin.Db.Departments.AsNoTracking().Where(d => requested.Contains(d.Id) && d.IsActive && d.Id != owner)
                            .CountAsync(attempt);
                        if (requested.Count == 0 || active != requested.Count)
                        {
                            throw AdminFaults.Field("departmentIds", AdminErrorCodes.InvalidValue);
                        }
                    }

                    // V35: a department that loses access must have no published assistant that links the collection.
                    var before = await ReachAsync(admin.Db, owner, collection.SharedWith, shares.Select(s => s.DepartmentId), attempt);
                    var after = await ReachAsync(admin.Db, owner, request.SharedWith, requested, attempt);
                    var losing = before.Except(after).ToList();
                    if (losing.Count > 0)
                    {
                        var cutOff = await PublishedLinkersAsync(admin.Db, id, losing, attempt);
                        if (cutOff.Count > 0)
                        {
                            throw AdminFaults.Of(AdminErrorCodes.CollectionSharedInUse, new Dictionary<string, string> { ["collection"] = collection.Name },
                                new Dictionary<string, object?>
                                {
                                    ["affected"] = cutOff.Select(a => $"{a.Name} ({a.DepartmentName})").ToList(),
                                    ["assistants"] = cutOff,
                                });
                        }
                    }

                    var auditBefore = new SharingAudit(collection.SharedWith,
                        collection.SharedWith == CollectionSharingLevels.Selected ? [.. shares.Select(s => s.DepartmentId).Order()] : []);
                    if (request.SharedWith == CollectionSharingLevels.Selected)
                    {
                        // The rows are the list; at the other levels they are kept but unused (data-model §2.1).
                        admin.Db.CollectionShares.RemoveRange(shares.Where(s => !requested.Contains(s.DepartmentId)));
                        foreach (var department in requested.Where(d => !shares.Any(s => s.DepartmentId == d)))
                        {
                            admin.Db.CollectionShares.Add(new CollectionShare { CollectionId = id, DepartmentId = department, SharedBy = admin.Actor, SharedAt = admin.Now });
                        }
                    }

                    collection.SharedWith = request.SharedWith;
                    // The aggregate root's stamp moves its xmin, so a concurrent sharing save conflicts (admin design §4.3).
                    collection.UpdatedAt = admin.Now;
                    collection.UpdatedBy = admin.Actor;
                    return new AdminChange<Collection>(collection, "share", AuditEntityTypes.Collection, collection.Id, auditBefore,
                        new SharingAudit(request.SharedWith, request.SharedWith == CollectionSharingLevels.Selected ? [.. requested.Order()] : []))
                    {
                        DepartmentId = collection.DepartmentId, Classification = collection.Classification,
                    };
                }, ct);
                return await CollectionEndpoints.DetailAsync(admin, saved, ct);
            })
            .RequireAuthorization(AdminPolicies.Manage).WithName("SetCollectionSharing")
            .WithSummary("Share a collection with selected departments or the municipality (V35 refuses a narrowing that cuts off published assistants)");

        collections.MapGet("/{id:guid}/topics", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                var collection = await Visible(admin).AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                var owner = await admin.Departments().AnyAsync(d => d.Id == collection.DepartmentId, ct);
                var counts = await TopicCountsAsync(admin.Db, [id], ct);
                var live = counts.Where(c => c.CollectionId == id).ToList();
                if (!owner)
                {
                    // The path rules are the sources' settings: only the owning department sees them (admin design §3.2).
                    return new TopicsDto(id, [.. live.Select(c => new TopicDto(c.Tag, c.Documents, null)).OrderBy(t => t.Tag, TagOrder)]);
                }

                var rules = await PathRulesAsync(admin.Db, id, ct);
                var reprocessing = await ReprocessingAsync(admin.Db, [.. rules.Select(r => r.SourceId).Distinct()], ct);
                List<TopicRuleDto> RulesOf(string tag) =>
                    [.. rules.Where(r => r.Tags.Contains(tag, StringComparer.Ordinal)).Select(r => new TopicRuleDto(r.SourceId, r.SourceName, r.On, r.Match))];
                // A tag a published rule sets while its source is processed again, and that no live chunk carries yet (§5.5.2).
                var pending = rules.Where(r => reprocessing.Contains(r.SourceId)).SelectMany(r => r.Tags)
                    .Except(live.Select(c => c.Tag), StringComparer.Ordinal).Distinct(StringComparer.Ordinal);
                // A tag live chunks still carry that no published rule sets any more, while a source carrying it is processed
                // again after a publication or rollback: pending removal (§4.5, §5.5.2; Decisions "Topics editor", #1082).
                string[] unset = [.. live.Select(c => c.Tag).Where(t => !rules.Any(r => r.Tags.Contains(t, StringComparer.Ordinal)))];
                var carriers = await TagSourcesAsync(admin.Db, id, unset, ct);
                var removing = await ReprocessingAsync(admin.Db, [.. carriers.Select(c => c.SourceId).Distinct()], ct);
                var pendingRemoval = carriers.Where(c => removing.Contains(c.SourceId)).Select(c => c.Tag).ToHashSet(StringComparer.Ordinal);
                return new TopicsDto(id, [.. live.Select(c => new TopicDto(c.Tag, c.Documents, RulesOf(c.Tag)) { PendingRemoval = pendingRemoval.Contains(c.Tag) })
                    .Concat(pending.Select(t => new TopicDto(t, null, RulesOf(t)) { Pending = true }))
                    .OrderBy(t => t.Tag, TagOrder)]);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetCollectionTopics")
            .WithSummary("The tags on a collection's live chunks with document counts (and, for the owner, the path rules that set them and the tags still pending)");
        collections.MapTopicSuggestions();
        collections.MapTopicRulePreview();

        return api;
    }

    /// <summary>
    /// Collections of other departments shared with one of <paramref name="departments"/>: <c>municipality</c> (when one of
    /// them is active) or <c>selected</c> with a share row for one of them. Not deleted. A platform-owned collection (the handbook) is no
    /// department's and never shared (admin design §19.1).
    /// </summary>
    public static IQueryable<Collection> SharedWith(RagDbContext db, IQueryable<Guid> departments)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Collections.Where(c => c.DeletedAt == null && c.DepartmentId != null && !departments.Contains(c.DepartmentId.Value) &&
            ((c.SharedWith == CollectionSharingLevels.Municipality && db.Departments.Any(d => d.IsActive && departments.Contains(d.Id))) ||
             (c.SharedWith == CollectionSharingLevels.Selected && db.CollectionShares.Any(s => s.CollectionId == c.Id && departments.Contains(s.DepartmentId)))));
    }

    /// <summary>
    /// The caller's own collections (for a platform admin with the built-in handbook, <see cref="CollectionEndpoints.Readable"/>) and those
    /// shared with one of the caller's departments: what the caller may read.
    /// </summary>
    public static IQueryable<Collection> Visible(AdminContext admin)
    {
        ArgumentNullException.ThrowIfNull(admin);
        var departments = admin.Departments().Select(d => d.Id);
        return CollectionEndpoints.Readable(admin).Union(SharedWith(admin.Db, departments));
    }

    /// <summary>The departments other than the owner that may link a collection at <paramref name="level"/>.</summary>
    public static async Task<HashSet<Guid>> ReachAsync(RagDbContext db, Guid owner, string level, IEnumerable<Guid> shares, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return level switch
        {
            CollectionSharingLevels.Municipality => [.. await db.Departments.AsNoTracking().Where(d => d.IsActive && d.Id != owner).Select(d => d.Id).ToListAsync(ct)],
            CollectionSharingLevels.Selected => [.. shares.Where(d => d != owner)],
            _ => [],
        };
    }

    /// <summary>Whether a collection may be linked by an assistant of <paramref name="department"/> (V11): its own, or shared with it.</summary>
    public static async Task<HashSet<Guid>> LinkableAsync(RagDbContext db, Guid department, IReadOnlyCollection<Guid> collectionIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var departments = db.Departments.Where(d => d.Id == department).Select(d => d.Id);
        var own = db.Collections.Where(c => c.DeletedAt == null && c.DepartmentId == department);
        return [.. await own.Union(SharedWith(db, departments)).Where(c => collectionIds.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct)];
    }

    /// <summary>Published assistants of <paramref name="departments"/> whose published version links the collection.</summary>
    private static async Task<List<SharedLinker>> PublishedLinkersAsync(RagDbContext db, Guid collectionId, IReadOnlyCollection<Guid> departments, CancellationToken ct) =>
        await (from v in db.AssistantVersionsLinking([collectionId]).AsNoTracking()
               join a in db.Assistants.AsNoTracking() on v.Id equals a.PublishedVersionId
               join d in db.Departments.AsNoTracking() on a.DepartmentId equals d.Id
               where departments.Contains(a.DepartmentId)
               orderby d.Name, a.Name
               select new SharedLinker(a.Id, a.Name, d.Id, d.Name)).ToListAsync(ct);

    /// <summary>Tags on the live chunks of <paramref name="collectionIds"/>, each with the number of documents that carry it.</summary>
    public static async Task<List<TopicCount>> TopicCountsAsync(RagDbContext db, Guid[] collectionIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (collectionIds.Length == 0)
        {
            return [];
        }

        return await db.Database.SqlQuery<TopicCount>($"""
            SELECT c."CollectionId", t."Tag", count(DISTINCT c."DocumentId")::int AS "Documents"
            FROM content."Chunks" c
            JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" AND d."DeletedAt" IS NULL
            CROSS JOIN LATERAL unnest(c."Tags") AS t("Tag")
            WHERE c."CollectionId" = ANY ({collectionIds}) AND c."DeletedAt" IS NULL
            GROUP BY c."CollectionId", t."Tag"
            ORDER BY t."Tag"
            """).ToListAsync(ct);
    }

    /// <summary>The live documents' sources that carry each of <paramref name="tags"/> in the collection (pending removal).</summary>
    private static async Task<List<TagSource>> TagSourcesAsync(RagDbContext db, Guid collectionId, string[] tags, CancellationToken ct)
    {
        if (tags.Length == 0)
        {
            return [];
        }

        return await db.Database.SqlQuery<TagSource>($"""
            SELECT DISTINCT d."SourceId", t."Tag"
            FROM content."Chunks" c
            JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" AND d."DeletedAt" IS NULL
            CROSS JOIN LATERAL unnest(c."Tags") AS t("Tag")
            WHERE c."CollectionId" = {collectionId} AND c."DeletedAt" IS NULL AND t."Tag" = ANY ({tags})
            """).ToListAsync(ct);
    }

    private sealed record TagSource(Guid SourceId, string Tag);

    /// <summary>
    /// The sources of <paramref name="sourceIds"/> being processed again after a publication or a rollback: a <c>reprocess</c>
    /// sync job queued or running, or such a run still running between its jobs. The nightly drift sweep's re-process
    /// (trigger <c>schedule</c>) is not a rule change, so it marks nothing pending (#1059).
    /// </summary>
    private static async Task<HashSet<Guid>> ReprocessingAsync(RagDbContext db, Guid[] sourceIds, CancellationToken ct)
    {
        if (sourceIds.Length == 0)
        {
            return [];
        }

        var keys = sourceIds.Select(s => s.ToString()).ToArray();
        var jobs = await db.Database.SqlQuery<Guid>($"""
            SELECT ("Payload"::jsonb ->> 'sourceId')::uuid AS "Value" FROM content."Jobs"
            WHERE "Class" = {JobClasses.Sync} AND "State" IN ({JobStates.Queued}, {JobStates.Running})
              AND "Payload"::jsonb ->> 'kind' = 'reprocess' AND "Payload"::jsonb ->> 'trigger' IN ('publish', 'rollback')
              AND "Payload"::jsonb ->> 'sourceId' = ANY ({keys})
            """).ToListAsync(ct);
        var runs = await db.Runs.AsNoTracking().Where(r => sourceIds.Contains(r.SourceId) && r.Kind == RunKinds.Reprocess && r.State == RunStates.Running
            && (r.Trigger == RunTriggers.Publish || r.Trigger == RunTriggers.Rollback))
            .Select(r => r.SourceId).ToListAsync(ct);
        return [.. jobs, .. runs];
    }

    /// <summary>The path rules (processing design §7) of the collection's live sources' published pipelines that set tags.</summary>
    private static async Task<List<PathRuleTags>> PathRulesAsync(RagDbContext db, Guid collectionId, CancellationToken ct)
    {
        var rows = await (from s in db.Sources.AsNoTracking()
                          join p in db.Pipelines.AsNoTracking() on s.PipelineId equals p.Id
                          join v in db.PipelineVersions.AsNoTracking() on p.PublishedVersionId equals v.Id
                          where s.CollectionId == collectionId && s.DeletedAt == null
                          orderby s.Name
                          select new { s.Id, s.Name, v.Definition }).ToListAsync(ct);
        var rules = new List<PathRuleTags>();
        foreach (var row in rows)
        {
            if (JsonNode.Parse(row.Definition)?["params"]?["pathRules"] is not JsonArray pathRules)
            {
                continue;
            }

            foreach (var rule in pathRules.OfType<JsonObject>())
            {
                if (rule["tags"] is JsonArray tags && tags.Count > 0)
                {
                    rules.Add(new PathRuleTags(row.Id, row.Name, rule["on"]?.GetValue<string>() ?? "", rule["match"]?.GetValue<string>() ?? "",
                        [.. tags.Select(t => t?.GetValue<string>()).OfType<string>().Select(PathRules.NormaliseTag).OfType<string>().Distinct(StringComparer.Ordinal)]));
                }
            }
        }

        return rules;
    }

    /// <summary>Owner and shared viewers see the topics in one order, Swedish (å before ä before ö; #1059).</summary>
    private static readonly StringComparer TagOrder = StringComparer.Create(CultureInfo.GetCultureInfo("sv-SE"), CompareOptions.None);

    private sealed record PathRuleTags(Guid SourceId, string SourceName, string On, string Match, IReadOnlyList<string> Tags);
}

/// <summary>One tag of a collection with its live document count.</summary>
public sealed class TopicCount
{
    public Guid CollectionId { get; init; }
    public string Tag { get; init; } = "";
    public int Documents { get; init; }
}

/// <summary>A published assistant that would lose a collection (V35).</summary>
public sealed record SharedLinker(Guid Id, string Name, Guid DepartmentId, string DepartmentName);

public sealed record TopicsDto(Guid CollectionId, IReadOnlyList<TopicDto> Topics);

/// <summary>
/// <see cref="Rules"/>: the path rules that set the tag; null for a department the collection is only shared with.
/// <see cref="Pending"/>: a published rule sets the tag while its source is processed again, and no live chunk carries it yet;
/// <see cref="Documents"/> is then null (admin design §4.5). Only the owning department sees pending tags.
/// </summary>
public sealed record TopicDto(string Tag, int? Documents, IReadOnlyList<TopicRuleDto>? Rules)
{
    public bool Pending { get; init; }

    /// <summary>No published rule sets it any more; a source carrying it is processed again (#1082). Listed with its count.</summary>
    public bool PendingRemoval { get; init; }
}

public sealed record TopicRuleDto(Guid SourceId, string SourceName, string On, string Match);

public sealed record SharingAudit(string SharedWith, IReadOnlyList<Guid> DepartmentIds);

public sealed record SharingRequest : AdminRequest, IValidatableObject
{
    [Required]
    public string SharedWith { get; init; } = "";

    /// <summary>Only with <c>selected</c>: active departments other than the owner.</summary>
    [MaxLength(500)]
    public IReadOnlyList<Guid> DepartmentIds { get; init; } = [];

    [Required]
    public string? Version { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!CollectionSharingLevels.All.Contains(SharedWith))
        {
            yield return new ValidationResult(
                string.Create(CultureInfo.InvariantCulture, $"The sharing must be one of {string.Join(", ", CollectionSharingLevels.All)}."), [nameof(SharedWith)]);
        }
    }
}
