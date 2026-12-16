using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Kalla.Domain.Entities;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Tests.CommandJobs;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The report sections built from what is stored (K-40; connectors design §5.5): a crawl run's reconcile writes
/// <c>failures</c> (per outcome and reason on the latest-item basis of the run's counters, examples capped at 10, broken
/// links apart), <c>traps</c> (<c>CrawlRuns.TrapStats</c> as stored) and <c>summary</c> (<c>lastmod</c> skips, not 304s)
/// beside its <c>deletions</c>; a URL-list and an upload run get <c>deletions</c> alone and no incomplete-runs record; a
/// newer run that supersedes an older run's waiting proposal writes the older run's section again. Each run is put into
/// its fetch phase with its items and facts already stored, so the finalizer hands it to the worker's reconcile.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class RunReportSectionsTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    [Fact]
    public async Task A_crawl_runs_report_counts_failures_traps_and_lastmod_skips_on_the_latest_items_beside_its_held_deletions()
    {
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(EngineKit.Page(name))));
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        using var gauge = IncompleteRuns(worker);
        var runId = Guid.CreateVersion7();
        try
        {
            // Twelve pages whose documents answered 404: explicit candidates, enough for the guard to hold them (12 of 16 live).
            var gone = Enumerable.Range(1, 12).Select(i => $"http://site.test/borttagen/{i:D2}").ToList();
            foreach (var url in gone)
            {
                await ItemAsync(runId, seed, await DocumentAsync(seed, url, runId), url, "failed", "http.404");
            }

            // Twelve links to URLs that never had a document: broken links, counted apart from the other 404s.
            var broken = Enumerable.Range(1, 12).Select(i => $"http://site.test/saknas/{i:D2}").ToList();
            foreach (var url in broken)
            {
                await ItemAsync(runId, seed, null, url, "failed", "http.404");
            }

            // A 403 (a superseded item after it is no outcome), a blocked page, a page failing and then succeeding in the run,
            // a lastmod skip and a 304 on a live document.
            var forbidden = "http://site.test/inloggning";
            var forbiddenId = await DocumentAsync(seed, forbidden, runId);
            await ItemAsync(runId, seed, forbiddenId, forbidden, "failed", "http.403");
            await ItemAsync(runId, seed, forbiddenId, forbidden, "superseded", null);
            await ItemAsync(runId, seed, null, "http://site.test/intern", "blocked", "egress.blocked");
            var flaky = "http://site.test/ibland";
            var flakyId = await DocumentAsync(seed, flaky, runId);
            await ItemAsync(runId, seed, flakyId, flaky, "failed", "http.5xx");
            await ItemAsync(runId, seed, flakyId, flaky, "updated", null);
            var skipped = "http://site.test/oforandrad";
            await ItemAsync(runId, seed, await DocumentAsync(seed, skipped, runId), skipped, "unchanged", CrawlTraversal.LastmodSkip);
            var notModified = "http://site.test/inte-andrad";
            await ItemAsync(runId, seed, await DocumentAsync(seed, notModified, runId), notModified, "unchanged", null);

            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."CrawlRuns" ("RunId", "Classification", "SourceId", "Admitted", "MaxPages", "MaxDepth", "LimitHit", "Seeds", "SeedsFailed", "Complete")
                VALUES ($1, $2, $3, 30, 1000, 5, false, 3, 0, false)
                """, runId, seed.Classification, seed.SourceId);
            await worker.Services.GetRequiredService<ICrawlRunStore>().RecordTrapsAsync(runId, new Dictionary<string, TrapStat>
            {
                [TrapDetector.Calendar] = new(7, "http://site.test/kalender?d=2026-01-01"),
                [TrapDetector.EndlessPath] = new(2, "http://site.test/a/a/a/a"),
            }, Ct);
            await FetchPhaseRunAsync(seed, runId);

            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.State.ShouldBe(RunStates.AwaitingDeletionConfirmation);
            run.ProposedDeletions.ShouldBe(12);
            var report = await ReportAsync(runId);
            var failures = report["failures"]!;
            var reasons = failures["byReason"]!.AsArray().Select(e => (e!["outcome"]!.GetValue<string>(), e["reason"]!.GetValue<string>(), e["count"]!.GetValue<int>()))
                .ToList();
            reasons.ShouldBe([("failed", "http.404", 12), ("blocked", "egress.blocked", 1), ("failed", "http.403", 1)],
                "per outcome and reason, most first; the page that failed and then succeeded is not one, the superseded item hides nothing");
            Examples(failures["byReason"]![0]!).ShouldBe(gone.Take(10), "ten examples, lowest item id first");
            Examples(failures["byReason"]![2]!).ShouldBe([forbidden]);
            failures["brokenLinks"]!["count"]!.GetValue<int>().ShouldBe(12);
            Examples(failures["brokenLinks"]!).ShouldBe(broken.Take(10));
            (reasons.Sum(r => r.Item3) + failures["brokenLinks"]!["count"]!.GetValue<int>()).ShouldBe(run.Failed, "the run's Failed tile counts the same latest items");

            JsonNode.DeepEquals(report["traps"], JsonNode.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
                """SELECT "TrapStats"::text FROM content."CrawlRuns" WHERE "RunId" = $1""", runId))).ShouldBeTrue(report["traps"]?.ToJsonString());
            report["traps"]![TrapDetector.Calendar]!["count"]!.GetValue<int>().ShouldBe(7);
            report["summary"]!["lastmodSkipped"]!.GetValue<int>().ShouldBe(1, "the lastmod skip, not the 304");
            (await CommandSeeds.DeletionsAsync(database, runId)).ShouldBe(await CommandSeeds.DeletionsSectionAsync(database, "http.404", pending: 12));
            report["completeness"]!["complete"]!.GetValue<bool>().ShouldBeTrue();
            gauge.GetMeasurementSnapshot().ShouldNotBeEmpty("a crawl report records the incomplete-runs gauge");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_url_list_run_gets_its_deletions_alone_and_rewrites_the_section_of_the_older_run_whose_proposal_it_supersedes()
    {
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(EngineKit.Page(name))));
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        using var gauge = IncompleteRuns(worker);
        try
        {
            // The older run waits for a decision on a page the list no longer has.
            var finished = DateTimeOffset.UtcNow.AddHours(-2);
            var older = await CommandSeeds.RunAsync(database, seed, RunStates.AwaitingDeletionConfirmation, finished);
            var removed = await CommandSeeds.DocumentAsync(database, seed, "http://site.test/p/borta", lastSeenAt: finished.AddDays(-3));
            await CommandSeeds.ProposeAsync(database, seed, older, removed);
            await CommandSeeds.SetDeletionsAsync(database, older, await CommandSeeds.DeletionsSectionAsync(database, "not-seen", pending: 1));
            var runId = Guid.CreateVersion7();

            await FetchPhaseRunAsync(seed, runId);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.Deleted.ShouldBe(1);
            (await CommandSeeds.DeletionsAsync(database, runId)).ShouldBe(await CommandSeeds.DeletionsSectionAsync(database, "removed-from-list", applied: 1));
            NoCrawlSections(await ReportAsync(runId));
            (await CommandSeeds.DeletionsAsync(database, older)).ShouldBe(await CommandSeeds.DeletionsSectionAsync(database, "not-seen", superseded: 1),
                "the older run's section is written again with the superseded proposal");
            (await EngineKit.RunAsync(database, older))!.State.ShouldBe(RunStates.Degraded);
            gauge.GetMeasurementSnapshot().ShouldBeEmpty("a URL list's report records no incomplete-runs gauge");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_upload_run_with_a_deletion_gets_its_deletions_alone()
    {
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(EngineKit.Page(name))));
        var seed = await EngineKit.SeedUploadAsync(database);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        using var gauge = IncompleteRuns(worker);
        try
        {
            // A document whose upload is gone: no slot lists it any more.
            await CommandSeeds.DocumentAsync(database, seed, $"upload:{Guid.NewGuid():N}", "application/pdf");
            var runId = Guid.CreateVersion7();

            await FetchPhaseRunAsync(seed, runId);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.Deleted.ShouldBe(1);
            (await CommandSeeds.DeletionsAsync(database, runId)).ShouldBe(await CommandSeeds.DeletionsSectionAsync(database, "upload.deleted", applied: 1));
            NoCrawlSections(await ReportAsync(runId));
            gauge.GetMeasurementSnapshot().ShouldBeEmpty("an upload's report records no incomplete-runs gauge");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>
    /// Opens the run in its fetch phase with nothing left to fetch, after its items and facts are stored: the finalizer's next
    /// pass enqueues its reconcile, and the pass after it finishes the run.
    /// </summary>
    private Task FetchPhaseRunAsync(SourceSeed seed, Guid runId) =>
        Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "PipelineVersionId", "Phase", "State", "Added", "Updated",
                                       "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd")
            VALUES ($1, $2, $3, 'sync', 'manual', $4, 'fetch', 'running', 0, 0, 0, 0, 0, 0, 0)
            """, runId, seed.SourceId, seed.Classification, seed.VersionId);

    /// <summary>A live document of the crawl source that the run reached (so it is no <c>not-seen</c> candidate).</summary>
    private async Task<Guid> DocumentAsync(SourceSeed seed, string url, Guid runId)
    {
        var id = await CommandSeeds.DocumentAsync(database, seed, url);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "LastRunId" = $2 WHERE "Id" = $1""", id, runId);
        return id;
    }

    /// <summary>The next run item's <c>CreatedAt</c>: one millisecond after the last, never read from a clock.</summary>
    private DateTimeOffset _itemAt = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A run item, after every earlier one of the test: its id is the next and its time is set one millisecond later, so the
    /// latest item per document does not depend on the clock (which steps on this machine's WSL).
    /// </summary>
    private Task ItemAsync(Guid runId, SourceSeed seed, Guid? documentId, string identity, string outcome, string? reason)
    {
        _itemAt = _itemAt.AddMilliseconds(1);
        return Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."RunItems" ("RunId", "Classification", "DocumentId", "Identity", "Outcome", "Reason", "CreatedAt")
            VALUES ($1, $2, $3::uuid, $4, $5, $6::varchar, $7)
            """, runId, seed.Classification, (object?)documentId ?? DBNull.Value, identity, outcome, (object?)reason ?? DBNull.Value, _itemAt);
    }

    private async Task<JsonObject> ReportAsync(Guid runId) =>
        JsonNode.Parse(await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Report"::text FROM content."Runs" WHERE "Id" = $1""", runId))!.AsObject();

    /// <summary>The report holds none of the crawl's sections (a URL list's or an upload's).</summary>
    private static void NoCrawlSections(JsonObject report)
    {
        foreach (var section in new[] { "completeness", "verdict", "removalChecks", "failures", "traps", "summary" })
        {
            report.ContainsKey(section).ShouldBeFalse(section);
        }
    }

    private static List<string> Examples(JsonNode entry) => [.. entry["examples"]!.AsArray().Select(e => e!.GetValue<string>())];

    /// <summary>The values <paramref name="worker"/>'s own meter records on <c>rag.crawl.incomplete_runs</c>.</summary>
    private static MetricCollector<int> IncompleteRuns(WorkerHost worker) =>
        new(worker.Services.GetRequiredService<IMeterFactory>(), Microsoft.Extensions.Hosting.Extensions.TelemetryName, "rag.crawl.incomplete_runs");
}

