using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.Documents;

/// <summary>
/// Documents (admin design §4.5 "Documents", P1b item 9): the list by keyset, a document with its chunk sets, PII state
/// and run items of 90 days, the live set's chunks, and the decisions as <c>command</c> jobs: <c>clear-pii-flag</c>
/// (reason ≥ 10, V26, with the verdict; audited <c>pii.clear</c>), <c>reject-pii-document</c> (reason ≥ 10; audited
/// <c>pii.reject</c>) and <c>reprocess-document</c>. Also a source's documents kept by a deletion decision
/// (<c>Documents.HeldAt</c>, connectors §13.3) and <c>release-hold</c>. A document is in scope when its source is.
/// </summary>
public static class DocumentEndpoints
{
    /// <summary>The live set's chunks returned at most (a document's sections; more is <c>truncated</c>).</summary>
    public const int MaxChunks = 1000;

    /// <summary>How far back a document's run items go (admin design §4.5).</summary>
    public static readonly TimeSpan RunItemWindow = TimeSpan.FromDays(90);

    /// <summary>The document's parse observations returned: the latest ones (processing design §3.5).</summary>
    public const int MaxObservations = 5;

    /// <summary>
    /// The searchable documents of <paramref name="documents"/>: not deleted, and the set <c>LiveChunkSetId</c> points to is
    /// <c>live</c>. The pointer alone is not enough: a set held for personal data, or of a rejected document, keeps it
    /// (processing design §9.5), and its chunks are not in the search. The one rule of every count and badge the admin UI
    /// calls searchable.
    /// </summary>
    public static IQueryable<Document> Searchable(IQueryable<Document> documents, IQueryable<ChunkSet> sets)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return documents.Where(d => d.DeletedAt == null && sets.Any(cs => cs.Id == d.LiveChunkSetId && cs.State == ChunkSetStates.Live));
    }

    public static RouteGroupBuilder MapDocuments(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var documents = api.MapGroup("/documents").WithTags("Documents");

        documents.MapGet("", async (Guid? collectionId, Guid? sourceId, string? q, string? pii, string? outcome, Guid? after, int? limit,
                AdminContext admin, CancellationToken ct) =>
            {
                var take = Keyset.Take(limit);
                var sources = SourceEndpoints.Readable(admin);
                if (collectionId is { } collection)
                {
                    sources = sources.Where(s => s.CollectionId == collection);
                }

                if (sourceId is { } source)
                {
                    sources = sources.Where(s => s.Id == source);
                }

                var ids = sources.Select(s => s.Id);
                var query = admin.Db.Documents.AsNoTracking().Where(d => d.DeletedAt == null && ids.Contains(d.SourceId));
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var pattern = Like.Contains(q.Trim());
                    query = query.Where(d => EF.Functions.ILike(d.Title ?? "", pattern, Like.EscapeCharacter)
                        || EF.Functions.ILike(d.Url ?? "", pattern, Like.EscapeCharacter)
                        || EF.Functions.ILike(d.DisplayName ?? "", pattern, Like.EscapeCharacter));
                }

                query = pii switch
                {
                    null or "" => query,
                    PiiFilters.Flagged => query.Where(d => admin.Db.ChunkSets.Any(cs => cs.DocumentId == d.Id && cs.PiiFlagged
                        && (cs.State == ChunkSetStates.Held || (cs.State == ChunkSetStates.Live && cs.Id == d.LiveChunkSetId)))),
                    PiiFilters.Cleared => query.Where(d => d.PiiClearedAt != null),
                    _ => throw AdminFaults.Field("pii", AdminErrorCodes.InvalidValue),
                };
                if (!string.IsNullOrWhiteSpace(outcome))
                {
                    query = query.Where(d => d.ParseOutcome == outcome);
                }

                if (after is { } last)
                {
                    query = query.Where(d => d.Id.CompareTo(last) > 0);
                }

                var rows = await query.OrderBy(d => d.Id).Take(take + 1)
                    .Select(d => new DocumentSummary(d.Id, d.SourceId, d.Title, d.Url, d.DisplayName, d.MediaType, d.ParseOutcome,
                        admin.Db.ChunkSets.Any(cs => cs.DocumentId == d.Id && cs.PiiFlagged
                            && (cs.State == ChunkSetStates.Held || (cs.State == ChunkSetStates.Live && cs.Id == d.LiveChunkSetId))),
                        d.PiiClearedAt != null,
                        admin.Db.ChunkSets.Any(cs => cs.DocumentId == d.Id && cs.PiiFlagged && cs.State == ChunkSetStates.Held),
                        d.HeldAt != null, admin.Db.ChunkSets.Any(cs => cs.Id == d.LiveChunkSetId && cs.State == ChunkSetStates.Live), d.SourceModifiedAt, d.FetchedAt, d.LastSeenAt, d.ParentDocumentId,
                        d.ParentDocumentId == null ? null : admin.Db.Documents.Where(p => p.Id == d.ParentDocumentId && p.SourceId == d.SourceId).Select(p => p.Title ?? p.DisplayName).FirstOrDefault(),
                        d.PiiDecision, d.IdentityKind == IdentityKinds.Url ? d.CanonicalIdentity : null))
                    .ToListAsync(ct);
                return KeysetPage.From(rows, take, d => d.Id);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListDocuments")
            .WithSummary("Documents (keyset; collectionId, sourceId, q, pii flagged|cleared, outcome)");

        documents.MapGet("/{id:guid}", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                var document = await ReadableAsync(admin, id, ct);
                var sets = await admin.Db.ChunkSets.AsNoTracking().Where(cs => cs.DocumentId == id).OrderByDescending(cs => cs.CreatedAt).ToListAsync(ct);
                var since = admin.Now - RunItemWindow;
                var items = await admin.Db.RunItems.AsNoTracking().Where(i => i.DocumentId == id && i.CreatedAt >= since)
                    .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(Keyset.MaxLimit)
                    .Select(i => new DocumentRunItem(i.RunId, i.Id, i.CreatedAt, i.Outcome, i.Reason, i.Strategy, i.DurationMs))
                    .ToListAsync(ct);
                var observations = await admin.Db.ParseObservations.AsNoTracking().Where(o => o.DocumentId == id)
                    .OrderByDescending(o => o.ObservedAt).ThenByDescending(o => o.Id).Take(MaxObservations)
                    .Select(o => new { o.ObservedAt, o.Strategy, o.ParseRule, o.ParserBuild, o.Score, o.Metrics })
                    .ToListAsync(ct);
                var live = sets.FirstOrDefault(cs => cs.Id == document.LiveChunkSetId);
                var parentTitle = document.ParentDocumentId is { } parent
                    ? await admin.Db.Documents.AsNoTracking().Where(p => p.Id == parent && p.SourceId == document.SourceId).Select(p => p.Title ?? p.DisplayName).FirstOrDefaultAsync(ct)
                    : null;
                var attachments = (await DocumentAttachments.OfAsync(admin, document.SourceId, [document.Id], ct)).GetValueOrDefault(document.Id) ?? [];
                return new DocumentDetail(
                    document.Id, document.SourceId, document.Classification, document.IdentityKind, document.CanonicalIdentity, document.Title,
                    document.Url, document.DisplayName, document.MediaType, document.Language, document.PageCount, document.ParseStrategy,
                    document.ParseOutcome, document.PipelineVersionId, document.SiteProfileVersionId, document.LiveChunkSetId,
                    live is null ? null : PiiState.Of(live), document.PiiClearedAt, document.PiiClearedBy, document.HeldAt, document.HeldBy,
                    document.SourceModifiedAt, document.FetchedAt, document.FirstSeenAt, document.LastSeenAt,
                    [.. sets.Select(ChunkSetDto.Of)], items, document.ParentDocumentId, parentTitle, document.AttachmentOrdinal, document.Depth, attachments,
                    document.PiiDecision, document.PiiDecidedAt, document.PiiDecidedBy, document.PiiFalsePositiveTypes,
                    [.. observations.Select(o => new DocumentParseObservation(o.ObservedAt, o.Strategy, o.ParseRule, o.ParserBuild, o.Score,
                        DocumentParseObservation.Numbers(o.Metrics)))]);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetDocument")
            .WithSummary("A document: its chunk sets (pipeline and site-profile version), PII state, run items of 90 days, its e-mail and its attachments, its latest parse observations");

        documents.MapGet("/{id:guid}/chunks", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                var document = await ReadableAsync(admin, id, ct);
                await SourceApprovals.RequireAnsweringAsync(admin, document.SourceId, ct);
                if (document.LiveChunkSetId is not { } set)
                {
                    return new DocumentChunks(id, null, [], false);
                }

                var rows = await admin.Db.Chunks.AsNoTracking().Where(c => c.ChunkSetId == set && c.Kind == ChunkKinds.Child)
                    .OrderBy(c => c.Ordinal).Take(MaxChunks + 1)
                    .Select(c => new ChunkDto(c.Id, c.Ordinal, c.HeadingPath, c.Text, c.TokenCount, c.Page, c.PageEnd, c.ContentKind))
                    .ToListAsync(ct);
                return new DocumentChunks(id, set, [.. rows.Take(MaxChunks)], rows.Count > MaxChunks);
            })
            .RequireAuthorization(AdminPolicies.EditOrEditPipelines).WithName("GetDocumentChunks")
            .WithSummary("The live chunk set's chunks: text, heading path, tokens");

        documents.MapPost("/{id:guid}/pii-clear", async (Guid id, PiiClearRequest request, AdminContext admin, CancellationToken ct) =>
                await admin.WriteAsync(async attempt =>
                {
                    var reason = Reasons.Check(request.Reason, Reasons.PiiClearMin);
                    var verdict = request.Verdict ?? throw AdminFaults.Field("verdict", AdminErrorCodes.InvalidValue);
                    var document = await ScopedAsync(admin, id, attempt);
                    // A clear is also the undo of a reject (processing §9.5): a rejected document is let through whatever its current
                    // set, and a false positive's types are those fired on its held and current sets, flagged or not.
                    var rejected = document.PiiDecision == PiiDecisions.Rejected;
                    var flagged = await admin.Db.ChunkSets.AsNoTracking().Where(cs => cs.DocumentId == id && (cs.PiiFlagged || rejected)
                        && (cs.State == ChunkSetStates.Held || (cs.State == ChunkSetStates.Live && cs.Id == document.LiveChunkSetId)))
                        .Select(cs => cs.PiiCounts).ToListAsync(attempt);
                    if (flagged.Count == 0 && !rejected)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.PiiNotFlagged);
                    }

                    var types = FalsePositiveTypes(verdict, request.FalsePositiveTypes, flagged);
                    var (department, _) = await DepartmentAsync(admin, document.SourceId, attempt);
                    var job = CommandJobs.ClearPiiFlagJob(document.Id, admin.Actor, admin.Now, verdict, types, department, document.Classification);
                    return new AdminChange<CommandStarted>(new CommandStarted(job.Id), PiiClearAction, AuditEntityTypes.Document, document.Id, null,
                        new { jobId = job.Id, verdict, falsePositiveTypes = types })
                    {
                        DepartmentId = department, Classification = document.Classification, Reason = reason, Jobs = [job],
                    };
                }, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("ClearPiiFlag")
            .WithSummary("Clear a PII-flagged or rejected document: approved, or false_positive with the fired types that were wrong (reason ≥ 10; command clear-pii-flag)");

        documents.MapPost("/{id:guid}/pii-reject", async (Guid id, PiiRejectRequest request, AdminContext admin, CancellationToken ct) =>
                await admin.WriteAsync(async attempt =>
                {
                    var reason = Reasons.Check(request.Reason, Reasons.PiiClearMin);
                    var document = await ScopedAsync(admin, id, attempt);
                    var (department, _) = await DepartmentAsync(admin, document.SourceId, attempt);
                    var job = CommandJobs.RejectPiiDocumentJob(document.Id, admin.Actor, admin.Now, department, document.Classification);
                    return new AdminChange<CommandStarted>(new CommandStarted(job.Id), PiiRejectAction, AuditEntityTypes.Document, document.Id, null,
                        new { jobId = job.Id })
                    {
                        DepartmentId = department, Classification = document.Classification, Reason = reason, Jobs = [job],
                    };
                }, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("RejectPiiDocument")
            .WithSummary("Reject a document in the personal-data review: held in every collection until a clear (reason ≥ 10; command reject-pii-document)");

        documents.MapPost("/{id:guid}/reprocess", async (Guid id, ReprocessRequest request, AdminContext admin, CancellationToken ct) =>
                await admin.WriteAsync(async attempt =>
                {
                    var document = await ScopedAsync(admin, id, attempt);
                    var (department, _) = await DepartmentAsync(admin, document.SourceId, attempt);
                    var job = CommandJobs.ReprocessDocumentJob(document.Id, request.FromStage, department, document.Classification);
                    return new AdminChange<CommandStarted>(new CommandStarted(job.Id), "reprocess", AuditEntityTypes.Document, document.Id, null,
                        new { jobId = job.Id, fromStage = request.FromStage })
                    {
                        DepartmentId = department, Classification = document.Classification, Jobs = [job],
                    };
                }, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("ReprocessDocument")
            .WithSummary("Process a document again, optionally from a stage (command reprocess-document)");

        api.MapGet("/sources/{id:guid}/held", async (Guid id, Guid? after, int? limit, AdminContext admin, CancellationToken ct) =>
            {
                _ = await SourceEndpoints.Readable(admin).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                var take = Keyset.Take(limit);
                // A child is never held on its own (connectors design §10: it follows its e-mail), so the list names e-mails, not their attachments.
                var query = admin.Db.Documents.AsNoTracking().Where(d => d.SourceId == id && d.DeletedAt == null && d.HeldAt != null && d.ParentDocumentId == null);
                if (after is { } last)
                {
                    query = query.Where(d => d.Id.CompareTo(last) > 0);
                }

                var rows = await query.OrderBy(d => d.Id).Take(take + 1)
                    .Select(d => new HeldDocument(d.Id, d.Title, d.Url, d.DisplayName, d.HeldAt!.Value, d.HeldBy, d.LastSeenAt))
                    .ToListAsync(ct);
                return KeysetPage.From(rows, take, d => d.Id);
            })
            .RequireAuthorization(AdminPolicies.Read).WithTags("Sources").WithName("ListHeldDocuments")
            .WithSummary("A source's documents kept by a rejected deletion (keyset)");

        api.MapPost("/sources/{id:guid}/held/release", async (Guid id, AdminContext admin, CancellationToken ct) =>
                await admin.WriteAsync(async attempt =>
                {
                    var source = await SourceEndpoints.Scoped(admin).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, attempt)
                        ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                    var department = await SourceEndpoints.DepartmentOfAsync(admin, source, attempt);
                    var job = CommandJobs.ReleaseHoldJob(source.Id, department, source.Classification);
                    return new AdminChange<CommandStarted>(new CommandStarted(job.Id), "release-hold", AuditEntityTypes.Source, source.Id, null,
                        new { jobId = job.Id })
                    {
                        DepartmentId = department, Classification = source.Classification, Jobs = [job],
                    };
                }, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithTags("Sources").WithName("ReleaseHeldDocuments")
            .WithSummary("Release the source's held documents: candidates again at the next reconcile (command release-hold)");

        return api;
    }

    /// <summary>The audit action of a clear (6001 <c>pii.clear</c>, processing design §9.5), with the verdict in its details.</summary>
    public const string PiiClearAction = "pii.clear";

    /// <summary>The audit action of a reject (6001 <c>pii.reject</c>, processing design §9.5).</summary>
    public const string PiiRejectAction = "pii.reject";

    /// <summary>
    /// A false positive's wrong types (processing design §9.5): at least one, each a type that fired on one of the document's
    /// flagged sets (<paramref name="flaggedCounts"/>, their <c>PiiCounts</c>), in <see cref="Kalla.Pipelines.Processing.PiiTypes"/>
    /// order; else <c>pii_false_positive_types</c>. An approve names none (null).
    /// </summary>
    internal static IReadOnlyList<string>? FalsePositiveTypes(string verdict, IReadOnlyList<string>? requested, IReadOnlyList<string?> flaggedCounts)
    {
        if (verdict != PiiDecisions.FalsePositive)
        {
            return requested is { Count: > 0 } ? throw AdminFaults.Field("falsePositiveTypes", AdminErrorCodes.PiiFalsePositiveTypes) : null;
        }

        var fired = flaggedCounts.SelectMany(json => { PiiReportEndpoints.Counts(json, out _, out var types); return types; }).ToHashSet(StringComparer.Ordinal);
        var wanted = (requested ?? []).ToHashSet(StringComparer.Ordinal);
        return wanted.Count == 0 || !wanted.IsSubsetOf(fired)
            ? throw AdminFaults.Field("falsePositiveTypes", AdminErrorCodes.PiiFalsePositiveTypes)
            : [.. Kalla.Pipelines.Processing.PiiTypes.All.Where(wanted.Contains)];
    }

    /// <summary>A live document of a source in the caller's scope of change (never the handbook's), or 404.</summary>
    private static Task<Document> ScopedAsync(AdminContext admin, Guid id, CancellationToken ct) => DocumentOfAsync(SourceEndpoints.Scoped(admin), admin, id, ct);

    /// <summary>A live document the caller may read (for a platform admin also the handbook's), or 404.</summary>
    private static Task<Document> ReadableAsync(AdminContext admin, Guid id, CancellationToken ct) => DocumentOfAsync(SourceEndpoints.Readable(admin), admin, id, ct);

    private static async Task<Document> DocumentOfAsync(IQueryable<Source> scope, AdminContext admin, Guid id, CancellationToken ct)
    {
        var sources = scope.Select(s => s.Id);
        return await admin.Db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.DeletedAt == null && sources.Contains(d.SourceId), ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    internal static async Task<(Guid? Department, Source Source)> DepartmentAsync(AdminContext admin, Guid sourceId, CancellationToken ct)
    {
        var source = await admin.Db.Sources.AsNoTracking().SingleAsync(s => s.Id == sourceId, ct);
        return (await SourceEndpoints.DepartmentOfAsync(admin, source, ct), source);
    }
}

/// <summary>The <c>pii</c> filter of the document list.</summary>
public static class PiiFilters
{
    /// <summary>A held flagged set, or a flagged live set.</summary>
    public const string Flagged = "flagged";

    /// <summary>Released by an admin (<c>PiiClearedAt</c>).</summary>
    public const string Cleared = "cleared";
}

/// <summary>
/// A document in a list. <see cref="PiiHeld"/>: a flagged chunk set is held for personal data now, also after an earlier
/// clearance (a later version flagged again, processing §9.5), so it can be cleared again. An e-mail's attachment (connectors
/// design §10) names its e-mail: <see cref="ParentDocumentId"/> and <see cref="ParentTitle"/> (the e-mail's subject, else its
/// file name), which the list shows as "Attachment of <i>subject</i>". <see cref="PiiDecision"/>: the review's current decision
/// (<c>Documents.PiiDecision</c>, processing §9.5), null before any and after a re-flag reopened it. <see cref="CanonicalUrl"/>:
/// a crawled or listed page's canonical identity (a <c>url</c> identity), the form the crawler's <c>exclude</c> patterns
/// match it by; null for any other document.
/// </summary>
public sealed record DocumentSummary(
    Guid Id, Guid SourceId, string? Title, string? Url, string? DisplayName, string? MediaType, string? ParseOutcome, bool PiiFlagged, bool PiiCleared, bool PiiHeld,
    bool Held, bool Live, DateTimeOffset? SourceModifiedAt, DateTimeOffset? FetchedAt, DateTimeOffset LastSeenAt, Guid? ParentDocumentId, string? ParentTitle,
    string? PiiDecision, string? CanonicalUrl);

/// <summary>A chunk set's PII state: flagged, counts per type, fired rules and the fired types (numbers and type names only, never values).</summary>
public sealed record PiiState(bool Flagged, DateTimeOffset? FlaggedAt, IReadOnlyDictionary<string, int> Counts, int RulesFired, IReadOnlyList<string> TypesFired)
{
    public static PiiState Of(ChunkSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        var counts = PiiReportEndpoints.Counts(set.PiiCounts, out var rules, out var fired);
        return new PiiState(set.PiiFlagged, set.PiiFlaggedAt, counts, rules, fired);
    }
}

public sealed record ChunkSetDto(
    Guid Id, string State, Guid CollectionId, Guid PipelineVersionId, Guid? SiteProfileVersionId, Guid EmbeddingProfileId, int ChunkCount, PiiState Pii,
    DateTimeOffset CreatedAt, DateTimeOffset? LiveAt, DateTimeOffset? SupersededAt)
{
    public static ChunkSetDto Of(ChunkSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return new(set.Id, set.State, set.CollectionId, set.PipelineVersionId, set.SiteProfileVersionId, set.EmbeddingProfileId, set.ChunkCount,
            PiiState.Of(set), set.CreatedAt, set.LiveAt, set.SupersededAt);
    }
}

public sealed record DocumentRunItem(Guid RunId, long ItemId, DateTimeOffset At, string Outcome, string? Reason, string? Strategy, int? DurationMs);

/// <summary>
/// A document's page. For an e-mail's attachment (connectors design §10) also its e-mail (<see cref="ParentDocumentId"/>,
/// <see cref="ParentTitle"/>), its place in it and its depth; for an e-mail its <see cref="Attachments"/>, in their order.
/// The review's decision (processing §9.5): <see cref="PiiDecision"/> with who and when, and a false positive's wrong types.
/// <see cref="ParseObservations"/>: how its latest parses went, newest first (processing §3.5).
/// </summary>
public sealed record DocumentDetail(
    Guid Id, Guid SourceId, string Classification, string IdentityKind, string CanonicalIdentity, string? Title, string? Url, string? DisplayName,
    string? MediaType, string? Language, int? PageCount, string? ParseStrategy, string? ParseOutcome, Guid? PipelineVersionId, Guid? SiteProfileVersionId,
    Guid? LiveChunkSetId, PiiState? LivePii, DateTimeOffset? PiiClearedAt, string? PiiClearedBy, DateTimeOffset? HeldAt, string? HeldBy,
    DateTimeOffset? SourceModifiedAt, DateTimeOffset? FetchedAt, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt,
    IReadOnlyList<ChunkSetDto> ChunkSets, IReadOnlyList<DocumentRunItem> RunItems, Guid? ParentDocumentId, string? ParentTitle, short? AttachmentOrdinal,
    short Depth, IReadOnlyList<DocumentAttachment> Attachments, string? PiiDecision, DateTimeOffset? PiiDecidedAt, string? PiiDecidedBy,
    IReadOnlyList<string>? PiiFalsePositiveTypes, IReadOnlyList<DocumentParseObservation> ParseObservations);

/// <summary>
/// One parse of a document (processing design §3.5): the strategy most pages took, the applied parse rule and the parser's
/// build (null off the parser route), the score in [0, 1], and the metrics (the quality facts, <c>tables</c> and each
/// strategy's share of the pages as <c>strategy.&lt;name&gt;</c>). Numbers only: no text of the document.
/// </summary>
public sealed record DocumentParseObservation(
    DateTimeOffset ObservedAt, string? Strategy, string? ParseRule, string? ParserBuild, decimal Score, IReadOnlyDictionary<string, double> Metrics)
{
    /// <summary>The numbers of a row's <c>Metrics</c>; anything else in it is left out.</summary>
    internal static IReadOnlyDictionary<string, double> Numbers(string? metrics)
    {
        var numbers = new SortedDictionary<string, double>(StringComparer.Ordinal);
        if (metrics is null)
        {
            return numbers;
        }

        using var json = JsonDocument.Parse(metrics);
        if (json.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var metric in json.RootElement.EnumerateObject().Where(m => m.Value.ValueKind == JsonValueKind.Number))
            {
                numbers[metric.Name] = metric.Value.GetDouble();
            }
        }

        return numbers;
    }
}

/// <summary>
/// An e-mail's attachment as its e-mail's page and the Files list show it (connectors design §10): the child document, its
/// name, whether it is searchable, and its outcome: the outcome and reason of its newest run item (null while its first
/// fetch is queued). A child's outcome is on its run item and its document, never on the e-mail's upload slot.
/// </summary>
public sealed record DocumentAttachment(Guid Id, short Ordinal, string? DisplayName, string? MediaType, bool Live, string? Outcome, string? Reason, DateTimeOffset? OutcomeAt);

/// <summary>
/// The attachments of e-mails (connectors design §10, admin design §4.5): the child documents that are not deleted, by their
/// place in the e-mail, each with the outcome of its newest run item. Also the refusal of a delete, replace or restore that
/// names a child: it has no upload slot and follows its e-mail (<c>attachment_follows_parent</c>).
/// </summary>
public static class DocumentAttachments
{
    /// <summary>
    /// The attachments of each of <paramref name="parentIds"/> that has any, in their order; only those of
    /// <paramref name="sourceId"/> (a child shares its e-mail's source; kept here too, so a broken link never shows another
    /// source's file).
    /// </summary>
    public static async Task<Dictionary<Guid, List<DocumentAttachment>>> OfAsync(AdminContext admin, Guid sourceId, IReadOnlyCollection<Guid> parentIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        if (parentIds.Count == 0)
        {
            return [];
        }

        var ids = parentIds.ToArray();
        var rows = await admin.Db.Documents.AsNoTracking()
            .Where(c => c.SourceId == sourceId && c.ParentDocumentId != null && ids.Contains(c.ParentDocumentId.Value) && c.DeletedAt == null)
            .OrderBy(c => c.AttachmentOrdinal)
            .Select(c => new
            {
                Parent = c.ParentDocumentId!.Value,
                c.Id,
                Ordinal = c.AttachmentOrdinal ?? 0,
                c.DisplayName,
                c.MediaType,
                Live = admin.Db.ChunkSets.Any(cs => cs.Id == c.LiveChunkSetId && cs.State == ChunkSetStates.Live),
                Last = admin.Db.RunItems.Where(i => i.DocumentId == c.Id).OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id)
                    .Select(i => new { i.Outcome, i.Reason, i.CreatedAt }).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.Parent).ToDictionary(g => g.Key, g => g.Select(r =>
            new DocumentAttachment(r.Id, r.Ordinal, r.DisplayName, r.MediaType, r.Live, r.Last?.Outcome, r.Last?.Reason, r.Last?.CreatedAt)).ToList());
    }

    /// <summary>
    /// Refuses (409 <c>attachment_follows_parent</c>) when one of <paramref name="ids"/> is an attachment of the source: the id a
    /// child carries in the Files list is its document's, and a child is deleted, replaced or kept only with its e-mail.
    /// </summary>
    public static async Task RefuseAsync(AdminContext admin, Guid sourceId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        if (ids.Count == 0)
        {
            return;
        }

        var wanted = ids.ToArray();
        var child = await admin.Db.Documents.AsNoTracking()
            .Where(d => d.SourceId == sourceId && d.ParentDocumentId != null && wanted.Contains(d.Id))
            .Select(d => new { d.DisplayName, d.Id }).FirstOrDefaultAsync(ct);
        if (child is not null)
        {
            throw AdminFaults.Of(AdminErrorCodes.AttachmentFollowsParent, new Dictionary<string, string> { ["name"] = child.DisplayName ?? child.Id.ToString() });
        }
    }
}

public sealed record ChunkDto(Guid Id, int Ordinal, string? HeadingPath, string Text, int TokenCount, int? Page, int? PageEnd, string ContentKind);

public sealed record DocumentChunks(Guid DocumentId, Guid? ChunkSetId, IReadOnlyList<ChunkDto> Chunks, bool Truncated);

public sealed record HeldDocument(Guid Id, string? Title, string? Url, string? DisplayName, DateTimeOffset HeldAt, string? HeldBy, DateTimeOffset LastSeenAt);

/// <summary>The command job a decision started.</summary>
public sealed record CommandStarted(Guid JobId);

/// <summary>
/// V26: a decision that clears a flagged document (processing design §9.5): why it may be served (≥ 10 characters after
/// trimming, audited; <see cref="Reasons"/>), the <see cref="Verdict"/>, and for a false positive the fired types that were wrong.
/// </summary>
public sealed record PiiClearRequest : AdminRequest
{
    [MaxLength(500)]
    public string? Reason { get; init; }

    /// <summary><c>approved</c> or <c>false_positive</c> (<see cref="PiiDecisions"/>); a reject is its own command.</summary>
    [AllowedValues(null, PiiDecisions.Approved, PiiDecisions.FalsePositive)]
    public string? Verdict { get; init; }

    /// <summary>For <c>false_positive</c>: at least one of the fired types that was wrong; none for <c>approved</c>.</summary>
    [MaxLength(6)]
    public IReadOnlyList<string>? FalsePositiveTypes { get; init; }
}

/// <summary>
/// V26: a decision that rejects a document (processing design §9.5): why it must not be served (≥ 10 characters after
/// trimming, audited; <see cref="Reasons"/>).
/// </summary>
public sealed record PiiRejectRequest : AdminRequest
{
    [MaxLength(500)]
    public string? Reason { get; init; }
}

/// <summary>V26's free-text reasons (admin design §4.6): trimmed, at least a minimum length, else <c>reason_too_short</c>.</summary>
public static class Reasons
{
    public const int PiiClearMin = 10;

    public static string Check(string? reason, int min)
    {
        var trimmed = reason?.Trim() ?? "";
        return trimmed.Length >= min
            ? trimmed
            : throw AdminFaults.Field("reason", AdminErrorCodes.ReasonTooShort, new Dictionary<string, string> { ["min"] = min.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }
}

public sealed record ReprocessRequest : AdminRequest
{
    /// <summary>The first stage to run again; omitted, the whole pipeline (<c>command.reprocess-document</c>).</summary>
    [AllowedValues(null, "fetch", "scan", "detect", "parse", "clean", "chunk", "personal-data", "embed", "index")]
    public string? FromStage { get; init; }
}
