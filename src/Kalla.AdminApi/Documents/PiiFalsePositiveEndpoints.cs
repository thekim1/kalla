using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Processing;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Documents;

/// <summary>
/// The false-positive summary (processing design §9.5, admin §4.5 and §5.10; Decisions "Personal data"): per fired type, the
/// documents whose current decision is <c>false_positive</c> with that type among the wrong ones and <c>PiiDecidedAt</c>
/// in the last <see cref="Days"/> days, read from <c>Documents</c>, so a document decided again counts its latest decision
/// only. For whoever tunes <c>Settings.PiiFlagRules</c>: a report only, platform admins only. A deleted document, or one of a
/// deleted source or knowledge base, is left out.
/// </summary>
public static class PiiFalsePositiveEndpoints
{
    /// <summary>The window, in days back from now.</summary>
    public const int Days = 90;

    /// <summary>The newest documents listed per type; the count is always the whole window's.</summary>
    public const int MaxDocumentsPerType = 50;

    public static RouteGroupBuilder MapPiiFalsePositives(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/pii/false-positives", async (AdminContext admin, CancellationToken ct) =>
            {
                var since = admin.Now.AddDays(-Days);
                // One read of the window's false positives; a document of a deleted source or knowledge base is left out
                // whether or not the worker has marked the document itself deleted yet.
                var rows = await (
                        from d in admin.Db.Documents.AsNoTracking()
                        join s in admin.Db.Sources.AsNoTracking() on d.SourceId equals s.Id
                        join c in admin.Db.Collections.AsNoTracking() on s.CollectionId equals c.Id
                        where d.DeletedAt == null && s.DeletedAt == null && c.DeletedAt == null
                            && d.PiiDecision == PiiDecisions.FalsePositive && d.PiiDecidedAt != null && d.PiiDecidedAt >= since
                            && d.PiiFalsePositiveTypes != null
                        orderby d.PiiDecidedAt descending, d.Id
                        select new
                        {
                            Types = d.PiiFalsePositiveTypes!,
                            Document = new PiiFalsePositiveDocument(d.Id, d.Title, d.DisplayName, d.Url, s.Id, s.Name, c.Id, c.Name, d.PiiDecidedAt!.Value),
                        })
                    .ToListAsync(ct);
                var types = new List<PiiFalsePositiveType>();
                foreach (var type in PiiTypes.All)
                {
                    var ofType = rows.Where(r => r.Types.Contains(type, StringComparer.Ordinal)).Select(r => r.Document).ToList();
                    if (ofType.Count > 0)
                    {
                        types.Add(new PiiFalsePositiveType(type, ofType.Count, [.. ofType.Take(MaxDocumentsPerType)]));
                    }
                }

                return new PiiFalsePositiveSummary(Days, since, types);
            })
            .RequireAuthorization(AdminPolicies.Admin).WithTags("Documents").WithName("GetPiiFalsePositives")
            .WithSummary("Per fired type, the documents marked false positive in the last 90 days (platform admins; a report only)");

        return api;
    }
}

/// <summary>The summary: the window (<see cref="Days"/> back from <see cref="Since"/>) and the types with at least one document, in <see cref="PiiTypes.All"/>'s order.</summary>
public sealed record PiiFalsePositiveSummary(int Days, DateTimeOffset Since, IReadOnlyList<PiiFalsePositiveType> Types);

/// <summary>
/// One type: how many documents name it as a false positive in the window (<see cref="Count"/>), and the newest of them
/// (at most <see cref="PiiFalsePositiveEndpoints.MaxDocumentsPerType"/>).
/// </summary>
public sealed record PiiFalsePositiveType(string Type, int Count, IReadOnlyList<PiiFalsePositiveDocument> Documents);

/// <summary>A document marked false positive: its id, names, source and knowledge base (for the link), and when it was decided.</summary>
public sealed record PiiFalsePositiveDocument(
    Guid DocumentId,
    string? Title,
    string? DisplayName,
    string? Url,
    Guid SourceId,
    string SourceName,
    Guid CollectionId,
    string CollectionName,
    DateTimeOffset DecidedAt);
