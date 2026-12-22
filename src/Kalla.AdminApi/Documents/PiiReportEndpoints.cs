using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Processing;
using Kalla.Pipelines.Sources;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.Documents;

/// <summary>
/// The web editors' report (issue #175; Decisions "Personal data"; processing design §9.5): for every source in a
/// <c>public</c> collection, <c>piiMode</c> <c>hold</c> and <c>report</c> alike, first the documents whose newest set is held
/// (flagged, NER-pending or rejected), then those whose live set is flagged, with the counts per type from <c>PiiCounts</c>
/// (numbers only, never values), the review's decision and the last <c>pii.flagged</c> run item. <c>notReviewed</c> keeps
/// the rows with a flagged set and no current decision, the rule of Home's count (<see cref="NeedsReview"/>). Read-only;
/// any other source answers <c>applies: false</c> with no documents.
/// </summary>
public static class PiiReportEndpoints
{
    public const int MaxDocuments = 500;

    /// <summary>The run-item reason of a flagged swap (the worker's <c>PiiLifecycle.FlaggedReason</c>).</summary>
    public const string FlaggedReason = "pii.flagged";

    /// <summary>
    /// Not reviewed (processing design §9.5, admin §5.5.1): a flagged set, held or the document's live one, and no current
    /// decision. A held set waiting for NER is not flagged, so it is not counted: it waits for the worker.
    /// </summary>
    public static IQueryable<Document> NeedsReview(IQueryable<Document> documents, IQueryable<ChunkSet> sets)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return documents.Where(d => d.PiiDecision == null && sets.Any(cs => cs.DocumentId == d.Id && cs.PiiFlagged
            && (cs.State == ChunkSetStates.Held || (cs.State == ChunkSetStates.Live && cs.Id == d.LiveChunkSetId))));
    }

    public static RouteGroupBuilder MapPiiReport(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/sources/{id:guid}/pii-report", async (Guid id, bool? notReviewed, AdminContext admin, CancellationToken ct) =>
            {
                var source = await SourceEndpoints.Scoped(admin).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct)
                    ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                var level = await admin.Db.Collections.AsNoTracking().Where(c => c.Id == source.CollectionId).Select(c => c.Classification).SingleAsync(ct);
                PiiMode mode;
                using (var settings = JsonDocument.Parse(source.Settings))
                {
                    mode = SourceSettings.PiiModeOf(source.Type, settings.RootElement);
                }

                var modeName = mode == PiiMode.Report ? "report" : "hold";
                if (level != Classification.Public)
                {
                    return new PiiReport(false, modeName, level, [], false);
                }

                var documents = admin.Db.Documents.AsNoTracking().Where(d => d.SourceId == id && d.DeletedAt == null);
                if (notReviewed == true)
                {
                    documents = NeedsReview(documents, admin.Db.ChunkSets);
                }

                // Held first (#217 review): a held set waits for a person (flagged, or rejected) or for the worker (NER
                // pending). Then the live flagged pages: under piiMode report they are served and reported; under hold a live
                // flagged set is a cleared one, shown with its decision.
                var held = await (
                        from cs in admin.Db.ChunkSets.AsNoTracking()
                        join d in documents on cs.DocumentId equals d.Id
                        where cs.State == ChunkSetStates.Held && (notReviewed != true || cs.PiiFlagged)
                        orderby d.Title, d.Id, cs.CreatedAt descending
                        select new Row(d.Id, d.Title, d.Url, d.DisplayName, cs.PiiCounts, cs.PiiFlagged, cs.LiveAt, ChunkSetStates.Held,
                            admin.Db.ChunkSets.Any(live => live.Id == d.LiveChunkSetId && live.State == ChunkSetStates.Live),
                            d.PiiClearedAt, d.PiiDecision, d.PiiDecidedAt, d.PiiDecidedBy, d.PiiFalsePositiveTypes,
                            d.IdentityKind == IdentityKinds.Url ? d.CanonicalIdentity : null))
                    .Take(MaxDocuments + 1).ToListAsync(ct);
                var live = await (
                        from d in documents
                        join cs in admin.Db.ChunkSets.AsNoTracking() on d.LiveChunkSetId equals cs.Id
                        where cs.State == ChunkSetStates.Live && cs.PiiFlagged
                        orderby d.Title, d.Id
                        select new Row(d.Id, d.Title, d.Url, d.DisplayName, cs.PiiCounts, cs.PiiFlagged, cs.LiveAt, ChunkSetStates.Live, false,
                            d.PiiClearedAt, d.PiiDecision, d.PiiDecidedAt, d.PiiDecidedBy, d.PiiFalsePositiveTypes,
                            d.IdentityKind == IdentityKinds.Url ? d.CanonicalIdentity : null))
                    .Take(MaxDocuments + 1).ToListAsync(ct);
                var rows = held.DistinctBy(r => r.Id).Concat(live).ToList(); // the newest held set per document
                var shown = rows.Take(MaxDocuments).ToList();
                var ids = shown.Select(r => (Guid?)r.Id).ToList();
                var flagged = await admin.Db.RunItems.AsNoTracking()
                    .Where(i => ids.Contains(i.DocumentId) && i.Reason == FlaggedReason)
                    .GroupBy(i => i.DocumentId)
                    .Select(g => new { DocumentId = g.Key, At = g.Max(i => i.CreatedAt) })
                    .ToDictionaryAsync(x => x.DocumentId!.Value, x => x.At, ct);
                var lastRuns = new Dictionary<Guid, Guid>();
                foreach (var (document, at) in flagged)
                {
                    lastRuns[document] = await admin.Db.RunItems.AsNoTracking()
                        .Where(i => i.DocumentId == document && i.Reason == FlaggedReason && i.CreatedAt == at).Select(i => i.RunId).FirstAsync(ct);
                }

                // Who decided, by name from the documents' audit entries (the columns hold the subject).
                var names = await ActorNames.OfAsync(admin, shown.Where(r => r.PiiDecidedBy is not null).Select(r => (AuditEntityTypes.Document, r.Id)), ct);
                return new PiiReport(true, modeName, level, [.. shown.Select(r => new PiiReportDocument(
                    r.Id, r.Title, r.Url, r.DisplayName, r.State, r.PreviousVersionLive, Counts(r.PiiCounts, out var rules, out var fired), rules, fired, r.LiveAt,
                    flagged.TryGetValue(r.Id, out var at) ? at : null, lastRuns.TryGetValue(r.Id, out var run) ? run : null, r.PiiClearedAt)
                {
                    Flagged = r.Flagged,
                    NerPending = NerPending(r.PiiCounts),
                    PiiDecision = r.PiiDecision,
                    PiiDecidedAt = r.PiiDecidedAt,
                    PiiDecidedBy = r.PiiDecidedBy,
                    PiiDecidedByName = names.Name(r.PiiDecidedBy),
                    PiiFalsePositiveTypes = r.PiiFalsePositiveTypes,
                    CanonicalUrl = r.CanonicalUrl,
                })], rows.Count > MaxDocuments);
            })
            .RequireAuthorization(AdminPolicies.Read).WithTags("Sources").WithName("GetPiiReport")
            .WithSummary("Held and flagged-but-live documents of a source in a public collection, with the decision (counts only; notReviewed)");

        return api;
    }

    private sealed record Row(Guid Id, string? Title, string? Url, string? DisplayName, string? PiiCounts, bool Flagged, DateTimeOffset? LiveAt, string State,
        bool PreviousVersionLive, DateTimeOffset? PiiClearedAt, string? PiiDecision, DateTimeOffset? PiiDecidedAt, string? PiiDecidedBy,
        string[]? PiiFalsePositiveTypes, string? CanonicalUrl);

    /// <summary>Whether the set's names are still unchecked (<c>PiiCounts.ner = pending</c>, processing §9.6).</summary>
    private static bool NerPending(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        using var document = JsonDocument.Parse(json);
        return ContractJson.Deserialize<PiiCounts>(document.RootElement).Ner == NerStatus.Pending;
    }

    /// <summary>
    /// The non-zero counts per type (<see cref="PiiTypes"/>), how many flag rules fired and which types fired, as the worker
    /// stored them (<see cref="PiiCounts.TypesFired"/>, #217); numbers and type names only, never values. A stored name that
    /// is not a <see cref="PiiTypes"/> type is dropped.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Counts(string? json, out int rules, out IReadOnlyList<string> typesFired)
    {
        rules = 0;
        typesFired = [];
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, int>();
        }

        using var document = JsonDocument.Parse(json);
        var counts = ContractJson.Deserialize<PiiCounts>(document.RootElement);
        rules = counts.Rules;
        typesFired = [.. PiiTypes.All.Where(t => counts.TypesFired.Contains(t, StringComparer.Ordinal))];
        return PiiTypes.All.Where(t => counts.Count(t) > 0).ToDictionary(t => t, counts.Count, StringComparer.Ordinal);
    }
}

/// <summary>The report: whether it applies to the source (any source in a <c>public</c> collection), its <c>piiMode</c> and its documents.</summary>
public sealed record PiiReport(bool Applies, string PiiMode, string CollectionClassification, IReadOnlyList<PiiReportDocument> Documents, bool Truncated);

/// <summary>
/// One flagged document: <see cref="State"/> <c>held</c> (the new version is not served until fixed or cleared; with
/// <see cref="PreviousVersionLive"/> the older version still is) or <c>live</c> (served with its contact details); counts
/// per type, the number of fired rules and the fired types (never values), the last <c>pii.flagged</c> run item, and when an
/// admin cleared the document (<c>PiiClearedAt</c>; later sets stay covered while no count rises, processing §9.5).
/// <see cref="Flagged"/>: the row's set is flagged (a held set may be NER-pending, <see cref="NerPending"/>, or rejected
/// instead); the review's decision (<see cref="PiiDecision"/>, who and when, a false positive's wrong types), null when
/// not reviewed.
/// </summary>
public sealed record PiiReportDocument(
    Guid DocumentId,
    string? Title,
    string? Url,
    string? DisplayName,
    string State,
    bool PreviousVersionLive,
    IReadOnlyDictionary<string, int> Counts,
    int RulesFired,
    IReadOnlyList<string> TypesFired,
    DateTimeOffset? LiveAt,
    DateTimeOffset? LastFlaggedAt,
    Guid? LastFlaggedRunId,
    DateTimeOffset? PiiClearedAt)
{
    public bool Flagged { get; init; }

    public bool NerPending { get; init; }

    public string? PiiDecision { get; init; }

    public DateTimeOffset? PiiDecidedAt { get; init; }

    public string? PiiDecidedBy { get; init; }

    /// <summary>The decider's name as the audit log recorded it, else null (the page then shows <see cref="PiiDecidedBy"/>).</summary>
    public string? PiiDecidedByName { get; init; }

    public IReadOnlyList<string>? PiiFalsePositiveTypes { get; init; }

    /// <summary>
    /// A crawled or listed page's canonical identity (<c>Documents.CanonicalIdentity</c> of a <c>url</c> identity), the form the
    /// crawler's <c>exclude</c> patterns match it by; null for any other document.
    /// </summary>
    public string? CanonicalUrl { get; init; }
}
