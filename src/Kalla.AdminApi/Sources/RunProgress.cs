using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Common;
using Kalla.Pipelines.Crawl;
using Kalla.Pipelines.Sources;

namespace Kalla.AdminApi.Sources;

/// <summary>
/// How far a running run has got (#803; admin design §5.4 step 6 "live counters", connectors design §5.5).
/// <see cref="Processed"/> counts the documents the run has an outcome for so far, plus the fetch, parse and embed jobs
/// that failed. A crawl run also has the pages admitted to its frontier (<see cref="Admitted"/>, at most
/// <see cref="MaxPages"/>), the admitted pages not yet handled (<see cref="Waiting"/>), its start addresses and those
/// that did not answer, and whether the page limit was hit. Those crawl members are null for a run of another source type.
/// <see cref="WindowOpensAt"/> is set while a scheduled crawl waits for its night window: in its fetch phase, its window
/// closed, pages waiting and none being fetched (connectors design §6.5, "waiting for crawl window").
/// </summary>
public sealed record RunProgress(
    int Processed, int? Admitted, int? MaxPages, int? Waiting, int? Seeds, int? SeedsFailed, bool? LimitHit, DateTimeOffset? WindowOpensAt = null);

/// <summary>
/// The counters of a running run. A run's <c>Runs</c> counters are written only when it finishes, from its items (engine
/// design §10.4: derived, never incremented). While it runs they are derived on read, with the finalizer's buckets
/// (<c>RunFinalizer.CountersSql</c> in the worker), so the page shows what the finished run will show.
/// </summary>
public static class RunLive
{
    /// <summary>
    /// <paramref name="summary"/> with live counters and <see cref="RunSummary.Progress"/> when the run is
    /// <c>running</c>. Any other run is returned unchanged.
    /// </summary>
    public static async Task<RunSummary> WithProgressAsync(AdminContext admin, RunSummary summary, string classification, Guid sourceId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(summary);
        if (summary.State != RunStates.Running)
        {
            return summary;
        }

        var id = summary.Id;
        // RunItems is partitioned by day: bound the scan to the run's days, as the items endpoint does.
        var from = summary.StartedAt.UtcDateTime.Date;
        var counts = (await admin.Db.Database.SqlQuery<LiveCounts>($"""
            WITH latest AS (
                SELECT DISTINCT ON (coalesce("DocumentId"::text, "Identity")) "Outcome"
                FROM content."RunItems"
                WHERE "RunId" = {id} AND "CreatedAt" >= {from} AND "Outcome" <> 'superseded'
                ORDER BY coalesce("DocumentId"::text, "Identity"), "CreatedAt" DESC, "Id" DESC),
            failed_jobs AS (
                SELECT count(*)::int AS n FROM content."Jobs"
                WHERE "RunId" = {id} AND "Class" IN ('fetch', 'parse', 'embed') AND "State" IN ('failed', 'dead'))
            SELECT (count(*) FILTER (WHERE "Outcome" = 'added'))::int AS "Added",
                   (count(*) FILTER (WHERE "Outcome" IN ('updated', 'degraded')))::int AS "Updated",
                   (count(*) FILTER (WHERE "Outcome" IN ('unchanged', 'skipped')))::int AS "Unchanged",
                   (count(*) FILTER (WHERE "Outcome" = 'deleted'))::int AS "Deleted",
                   (count(*) FILTER (WHERE "Outcome" IN ('unsupported', 'too-large', 'encrypted', 'malware', 'blocked', 'failed')))::int
                       + (SELECT n FROM failed_jobs) AS "Failed",
                   count(*)::int + (SELECT n FROM failed_jobs) AS "Processed",
                   (SELECT coalesce(sum("CostUsd"), 0) FROM content."RunItems" WHERE "RunId" = {id} AND "CreatedAt" >= {from}) AS "CostUsd"
            FROM latest
            """).ToListAsync(ct)).Single();

        var crawl = await admin.Db.CrawlRuns.AsNoTracking().Where(c => c.RunId == id)
            .Select(c => new { c.Admitted, c.MaxPages, c.Seeds, c.SeedsFailed, c.LimitHit }).SingleOrDefaultAsync(ct);
        int? waiting = null;
        DateTimeOffset? windowOpensAt = null;
        if (crawl is not null)
        {
            // The finalizer's "open frontier" (RunFinalizer.IdleRunsSql): claims of this run not yet back to idle.
            var open = await admin.Db.CrawlClaims.AsNoTracking()
                .Where(f => f.Classification == classification && f.SourceId == sourceId && f.RunId == id && f.State != CrawlFrontierStates.Idle)
                .GroupBy(f => f.State == CrawlFrontierStates.Released).Select(g => new { Released = g.Key, Count = g.Count() }).ToListAsync(ct);
            waiting = open.Sum(g => g.Count);
            if (summary.Phase == RunPhases.Fetch && summary.Trigger != RunTriggers.Manual && waiting > 0 && !open.Any(g => g.Released))
            {
                windowOpensAt = await WindowOpensAtAsync(admin, sourceId, ct);
            }
        }

        return summary with
        {
            Added = counts.Added, Updated = counts.Updated, Unchanged = counts.Unchanged, Deleted = counts.Deleted, Failed = counts.Failed,
            CostUsd = counts.CostUsd,
            Progress = new RunProgress(counts.Processed, crawl?.Admitted, crawl?.MaxPages, waiting, crawl?.Seeds, crawl?.SeedsFailed, crawl?.LimitHit,
                windowOpensAt),
        };
    }

    /// <summary>
    /// The next opening of a crawl source's night window when it is closed now; null while it is open, and for a URL list,
    /// which keeps to no window (connectors §4, §6.5). Read from the run as stored, it approximates the worker's own outlook
    /// (<c>FrontierReleaser.OutlookAsync</c>): a host whose profile says <c>crawlWindow: any</c> and is waiting for a slot,
    /// or one the run paused three times, is not told apart from one that waits for the window.
    /// </summary>
    private static async Task<DateTimeOffset?> WindowOpensAtAsync(AdminContext admin, Guid sourceId, CancellationToken ct)
    {
        var source = await admin.Db.Sources.AsNoTracking().Where(s => s.Id == sourceId).Select(s => new { s.Type, s.Settings }).SingleOrDefaultAsync(ct);
        if (source?.Type != Domain.Entities.SourceTypes.Crawl)
        {
            return null;
        }

        CrawlWindow window;
        try
        {
            using var json = JsonDocument.Parse(source.Settings);
            var text = json.RootElement.TryGetProperty("crawlWindow", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!
                : new CrawlSettings { StartUrls = [] }.CrawlWindow;
            window = CrawlWindow.Parse(text);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        {
            // Settings that cannot be read (validated on save): the page shows the phase, not an opening it cannot know.
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        return window.IsOpen(now) ? null : window.NextOpening(now);
    }

    internal sealed record LiveCounts(int Added, int Updated, int Unchanged, int Deleted, int Failed, int Processed, decimal CostUsd);
}
