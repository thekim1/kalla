using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Parsing;
using Kalla.Worker.Preview;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// P1b item 6 and A-52 (engine design §12, §14, §19): <c>publish-plan</c> groups every live document of the
/// pipeline's sources with a forecast; a publish's <c>reprocess</c> swaps per document, so live answers use the old set of
/// a document until its own swap; superseded sets are kept 14 days and a rollback within them swaps them back with no
/// <c>parse</c> or <c>embed</c> job and no gateway call; a set past 14 days is purged (and that document re-runs from the
/// caches); each finished publish or rollback run enqueues one <c>eval</c> <c>publish-report</c>.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class PublishTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    // The eval class stays off, so the publish reports stay queued where the tests can count them.
    private static readonly Dictionary<string, string?> NoEval = new() { ["Worker:Classes"] = "preview,command,sync,fetch,parse,embed" };

    // Unique per test run: the embedding cache and the database are shared.
    private readonly string _tag = Guid.NewGuid().ToString("N");

    [Fact]
    public async Task A_changed_chunk_size_plans_every_document_from_chunk_with_no_parser_pages_and_the_run_matches_the_plan()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: NoEval);
        var mirrored = true;
        decimal? price = null;
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            var draft = await DraftAsync(seed, """{"chunkTokens":200}""");
            var tokens = await LiveTokensAsync(seed);
            // The source's embedding model is priced in the model mirror: the plan prices its embedding tokens at it.
            mirrored = await Sql.ScalarAsync<bool>(database.Connection(null), """SELECT EXISTS (SELECT 1 FROM config."GatewayModels" WHERE "Name" = 'bge-m3')""");
            price = await Sql.ScalarAsync<decimal?>(database.Connection(null), """SELECT "InputPerMillionUsd" FROM config."GatewayModels" WHERE "Name" = 'bge-m3'""");
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO config."GatewayModels" ("Name", "Kind", "ModelKind", "Residencies", "Source", "SupportsTools", "SupportsToolsSource", "InputPerMillionUsd")
                VALUES ('bge-m3', 'model', 'embedding', ARRAY['OnPrem'], 'manual', false, 'manual', 20)
                ON CONFLICT ("Name") DO UPDATE SET "InputPerMillionUsd" = 20
                """);

            var plan = await PlanAsync(seed, draft);

            plan.PipelineVersionId.ShouldBe(draft);
            plan.Documents.ShouldBe(2);
            plan.RekeyedOnly.ShouldBe(0);
            plan.Sources.ShouldHaveSingleItem().ShouldBe(new PublishPlanSource { SourceId = seed.SourceId, Documents = 2 });
            var minutes = (int)Math.Ceiling((2 * PublishPlan.SecondsPerDocument + tokens / PublishPlan.EmbeddingTokensPerSecond) / 60);
            plan.Groups.ShouldHaveSingleItem().ShouldBe(new PublishPlanGroup
            {
                FromStage = "chunk", Documents = 2, ParserPages = 0, EmbeddingTokens = (int)tokens, LlmTokens = 0, EstimatedMinutes = minutes,
            });
            (plan.ParserPages, plan.EmbeddingTokens, plan.LlmTokens, plan.EstimatedMinutes).ShouldBe((0, (int)tokens, 0, minutes));
            plan.EstimatedCostUsd.ShouldBe(Math.Round(tokens * 20m / 1_000_000m, 6), "the embedding tokens at the embedding model's input price");

            plan.EstimatedCostUnknown.ShouldBeFalse();

            // The model in the mirror without a price: the same work, its cost unknown.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."GatewayModels" SET "InputPerMillionUsd" = NULL WHERE "Name" = 'bge-m3'""");
            var unpriced = await PlanAsync(seed, draft);
            (unpriced.EmbeddingTokens, unpriced.EstimatedCostUsd, unpriced.EstimatedCostUnknown).ShouldBe(((int)tokens, 0m, true));

            var run = await PublishAndReprocessAsync(seed, draft);
            run.ShouldBe(new RunCounters(RunStates.Succeeded, 0, plan.Groups.Sum(g => g.Documents), plan.RekeyedOnly, 0, 0, 0));

            var foreign = await EnqueuePreviewAsync(seed, new PublishPlanPayload { PipelineId = Guid.CreateVersion7(), PipelineVersionId = draft });
            (await TerminalAsync(foreign)).ShouldBe((JobStates.Failed, PublishPlan.VersionUnknown));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            // The mirror's row as it was: its price put back, or the row removed when the test added it.
            if (mirrored)
            {
                await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."GatewayModels" SET "InputPerMillionUsd" = $1 WHERE "Name" = 'bge-m3'""",
                    price is { } p ? p : DBNull.Value);
            }
            else
            {
                await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM config."GatewayModels" WHERE "Name" = 'bge-m3'""");
            }
        }
    }

    [Fact]
    public async Task An_unchanged_draft_has_no_groups_and_its_run_only_re_keys()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: NoEval);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            var draft = await DraftAsync(seed, """{"chunkTokens":400,"ocr":"auto"}""");

            var plan = await PlanAsync(seed, draft);

            plan.Groups.ShouldBeEmpty();
            (plan.Documents, plan.RekeyedOnly).ShouldBe((2, 2));
            (plan.ParserPages, plan.EmbeddingTokens, plan.EstimatedMinutes).ShouldBe((0, 0, 0));

            var runId = await PublishAndReprocessIdAsync(seed, draft);
            (await EngineKit.WaitForRunAsync(database, runId)).ShouldBe(new RunCounters(RunStates.Succeeded, 0, 0, 2, 0, 0, 0));
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'unchanged' AND "Reason" = 'version.unaffected'
                """, runId)).ShouldBe(2, "each live set is re-keyed to the new version");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_changed_ocr_mode_plans_the_parser_documents_from_parse_and_re_keys_the_html_ones()
    {
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(name.EndsWith(".pdf", StringComparison.Ordinal)
            ? Results.Bytes(Encoding.ASCII.GetBytes($"%PDF-1.7\n% {name}-{_tag}\n%%EOF\n"), "application/pdf")
            : EngineKit.Html(EngineKit.Page($"bygglov {name} {_tag}", $"Bygglov {_tag} krävs för nya byggnader."))));
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b"), site.Url($"/p/kallelse-{_tag}.pdf")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: NoEval, services: services =>
        {
            services.AddSingleton<IParserConverter>(new OcrConverter());
            services.AddSingleton<IParserBuild>(new FixedBuild("sha256:publish-plan"));
            services.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
        });
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(3);
            var pages = await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT sum(coalesce("PageCount", 1)) FROM content."Documents" WHERE "SourceId" = $1 AND "MediaType" = 'application/pdf'
                """, seed.SourceId);
            var pdfTokens = await LiveTokensAsync(seed, "application/pdf");
            var draft = await DraftAsync(seed, """{"ocr":"force"}""");

            var plan = await PlanAsync(seed, draft);

            (plan.Documents, plan.RekeyedOnly).ShouldBe((3, 2), "the HTML pages are only re-keyed");
            var group = plan.Groups.ShouldHaveSingleItem();
            (group.FromStage, group.Documents, group.ParserPages, group.EmbeddingTokens).ShouldBe(("parse", 1, (int)pages, (int)pdfTokens));
            group.EstimatedMinutes.ShouldBe((int)Math.Ceiling((PublishPlan.SecondsPerDocument + pages * PublishPlan.SecondsPerParserPage
                + pdfTokens / PublishPlan.EmbeddingTokensPerSecond) / 60));
            plan.Documents.ShouldBe(plan.Groups.Sum(g => g.Documents) + plan.RekeyedOnly);

            var run = await PublishAndReprocessAsync(seed, draft);
            run.ShouldBe(new RunCounters(RunStates.Succeeded, 0, plan.Groups.Sum(g => g.Documents), plan.RekeyedOnly, 0, 0, 0),
                "the run's counts match the plan's groups");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_publish_swaps_per_document_so_live_answers_keep_the_old_set_until_each_swap_and_enqueues_one_publish_report()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        var gate = new EmbeddingGate();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, gate, settings: NoEval);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            var before = await LiveSetsAsync(seed);
            var (a, b) = (site.Url("/p/a").AbsoluteUri, site.Url("/p/b").AbsoluteUri);
            var v2 = await EngineKit.PublishAsync(database, seed, "url-list", """{"chunkTokens":200}""");
            gate.Only = Marker;
            gate.Arm();

            var runId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish);
            await gate.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            var waited = Stopwatch.StartNew();
            while ((await LiveSetsAsync(seed))[a].Version != v2)
            {
                waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), "the first document's swap");
                await Task.Delay(100, Ct);
            }

            // Mid-run: the first document serves its new set, the second (its embed held at the gate) still its old one.
            var mid = await LiveSetsAsync(seed);
            (await EngineKit.RunAsync(database, runId)).ShouldNotBeNull().State.ShouldBe(RunStates.Running);
            mid[a].Set.ShouldNotBe(before[a].Set);
            (await SearchableSetsAsync(seed, a)).ShouldBe([mid[a].Set]);
            mid[b].ShouldBe(before[b]);
            (await SearchableSetsAsync(seed, b)).ShouldBe([before[b].Set], "the old set answers until the document's own swap");
            (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);

            gate.Open();
            (await EngineKit.WaitForRunAsync(database, runId)).ShouldBe(new RunCounters(RunStates.Succeeded, 0, 2, 0, 0, 0, 0));
            var after = await LiveSetsAsync(seed);
            after.Values.Select(s => s.Version).Distinct().ShouldBe([v2]);
            (await SearchableSetsAsync(seed, b)).ShouldBe([after[b].Set]);
            (await StateAsync(before[a].Set)).ShouldBe(ChunkSetStates.Superseded);
            (await StateAsync(before[b].Set)).ShouldBe(ChunkSetStates.Superseded);
            await Task.Delay(TimeSpan.FromSeconds(EngineKit.FinalizerSeconds * 2.5), Ct); // two more finalizer passes
            (await PublishReportsAsync(runId)).ShouldBe([new ReportJob(JobStates.Queued, seed.CollectionId, v2)]);
        }
        finally
        {
            gate.Open();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_rollback_within_14_days_swaps_the_kept_sets_back_without_parse_embed_or_a_gateway_call()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        var gate = new EmbeddingGate();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, gate, settings: NoEval);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            var v1Sets = await LiveSetsAsync(seed);
            var v2 = await EngineKit.PublishAsync(database, seed, "url-list", """{"chunkTokens":200}""");
            var publishId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish);
            (await EngineKit.WaitForRunAsync(database, publishId)).Updated.ShouldBe(2);
            var v2Sets = await LiveSetsAsync(seed);
            // The nightly sweep 13 days after the publish keeps the superseded sets.
            await SweepAsync(new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(13)));
            await RollBackAsync(seed, seed.VersionId, v2);
            var requests = gate.Requests;

            var rollbackId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Rollback);
            var run = await EngineKit.WaitForRunAsync(database, rollbackId);

            (await ContentJobsAsync(rollbackId)).ShouldBe(0, "a rollback within 14 days parses and embeds nothing");
            gate.Requests.ShouldBe(requests, "a rollback within 14 days makes no gateway call");
            run.ShouldBe(new RunCounters(RunStates.Succeeded, 0, 2, 0, 0, 0, 0));
            (await LiveSetsAsync(seed)).ShouldBe(v1Sets, "the kept sets are live again");
            foreach (var (url, set) in v1Sets)
            {
                (await SearchableSetsAsync(seed, url)).ShouldBe([set.Set]);
                (await StateAsync(v2Sets[url].Set)).ShouldBe(ChunkSetStates.Superseded);
            }

            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'updated' AND "Reason" = $2
                """, rollbackId, ChunkSetSwap.SwappedBackReason)).ShouldBe(2);
            (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);
            (await EngineKit.DuplicateSetsAsync(database, seed)).ShouldBe(0);
            (await PublishReportsAsync(publishId)).ShouldBe([new ReportJob(JobStates.Queued, seed.CollectionId, v2)]);
            (await PublishReportsAsync(rollbackId)).ShouldBe([new ReportJob(JobStates.Queued, seed.CollectionId, seed.VersionId)]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_superseded_set_is_purged_after_14_days_and_kept_before_and_the_purged_document_rebuilds_from_the_caches()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: NoEval);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            var v1Sets = await LiveSetsAsync(seed);
            var (a, b) = (site.Url("/p/a").AbsoluteUri, site.Url("/p/b").AbsoluteUri);
            var v2 = await EngineKit.PublishAsync(database, seed, "url-list", """{"chunkTokens":200}""");
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish))).Updated.ShouldBe(2);
            var supersededAt = new DateTimeOffset(await Sql.ScalarAsync<DateTime>(database.Connection(null),
                """SELECT "SupersededAt" FROM content."ChunkSets" WHERE "Id" = $1""", v1Sets[a].Set), TimeSpan.Zero);
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."ChunkSets" SET "SupersededAt" = $2 WHERE "Id" = $1""",
                v1Sets[b].Set, supersededAt.AddDays(2));
            var clock = new FakeTimeProvider(supersededAt);
            clock.Advance(TimeSpan.FromDays(15));

            await SweepAsync(clock);

            (await StateAsync(v1Sets[a].Set)).ShouldBeNull("15 days after it was superseded the set is purged");
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."Chunks" WHERE "ChunkSetId" = $1""", v1Sets[a].Set))
                .ShouldBe(0);
            (await StateAsync(v1Sets[b].Set)).ShouldBe(ChunkSetStates.Superseded, "13 days after it was superseded the set is kept");

            await RollBackAsync(seed, seed.VersionId, v2);
            var rollbackId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Rollback);

            (await EngineKit.WaitForRunAsync(database, rollbackId)).ShouldBe(new RunCounters(RunStates.Succeeded, 0, 2, 0, 0, 0, 0));
            var live = await LiveSetsAsync(seed);
            live[b].ShouldBe(v1Sets[b], "the kept set is swapped back");
            live[a].Version.ShouldBe(seed.VersionId);
            live[a].Set.ShouldNotBe(v1Sets[a].Set, "the purged set is rebuilt from the cached stage outputs");
            (await ContentJobsAsync(rollbackId, seed, b)).ShouldBe(0);
            (await ContentJobsAsync(rollbackId, seed, a)).ShouldBeGreaterThan(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private sealed record LiveSet(Guid Set, Guid Version);

    private sealed record ReportJob(string State, Guid CollectionId, Guid PipelineVersionId);

    /// <summary>The second page's text: an armed gate with <see cref="EmbeddingGate.Only"/> holds only its embeddings.</summary>
    private string Marker => "zz" + _tag + "gate";

    /// <summary>Two pages long enough that a smaller <c>chunkTokens</c> gives new chunks; every sentence carries the run's tag.</summary>
    private Task<TestSite> SiteAsync() => EngineKit.SiteAsync((name, _) =>
    {
        var text = string.Concat(Enumerable.Repeat(
            $"Bygglov {_tag} krävs för nya byggnader, tillbyggnader och vissa ändringar av fasaden. Handläggaren granskar ritningar och situationsplan. ", 40));
        return Task.FromResult(EngineKit.Html(EngineKit.Page($"bygglov {name} {_tag}", text + (name == "b" ? " " + Marker : string.Empty))));
    });

    private Task<long> SweepAsync(TimeProvider clock) => new IndexWriter(database.Database(RagDatabase.Worker)).SweepOrphansAsync(clock.GetUtcNow(), Ct);

    /// <summary>What the admin's rollback does (engine design §12.3): the previous version published again, the current one superseded.</summary>
    private async Task RollBackAsync(SourceSeed seed, Guid to, Guid from)
    {
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."PipelineVersions" SET "State" = 'superseded' WHERE "Id" = $1""", from);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."PipelineVersions" SET "State" = 'published', "PublishedAt" = now() WHERE "Id" = $1""", to);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Pipelines" SET "PublishedVersionId" = $1 WHERE "Id" = $2""", to, seed.PipelineId);
    }

    private async Task<PublishPlanResult> PlanAsync(SourceSeed seed, Guid draft)
    {
        var plan = await ResultAsync<PublishPlanResult>(await EnqueuePreviewAsync(seed,
            new PublishPlanPayload { PipelineId = seed.PipelineId, PipelineVersionId = draft }));
        plan.Documents.ShouldBe(plan.Groups.Sum(g => g.Documents) + plan.RekeyedOnly, "documents = the groups' sum + rekeyedOnly");
        plan.Groups.Select(g => g.FromStage).ShouldBe(plan.Groups.Select(g => g.FromStage).OrderBy(s => Kalla.Pipelines.Definitions.StageNames.Order.ToList().IndexOf(s)),
            "groups in stage order");
        (plan.ParserPages, plan.EmbeddingTokens, plan.LlmTokens, plan.EstimatedMinutes).ShouldBe(
            (plan.Groups.Sum(g => g.ParserPages), plan.Groups.Sum(g => g.EmbeddingTokens), plan.Groups.Sum(g => g.LlmTokens), plan.Groups.Sum(g => g.EstimatedMinutes)),
            "the top-level figures are the groups' sums");
        return plan;
    }

    /// <summary>What the admin's confirm does (engine design §12.1 step 4) and the <c>reprocess</c> run it enqueues; returns the run id.</summary>
    private async Task<Guid> PublishAndReprocessIdAsync(SourceSeed seed, Guid draft)
    {
        var published = await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "PublishedVersionId" FROM config."Pipelines" WHERE "Id" = $1""", seed.PipelineId);
        await RollBackAsync(seed, draft, published);
        return await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish);
    }

    private async Task<RunCounters> PublishAndReprocessAsync(SourceSeed seed, Guid draft) =>
        await EngineKit.WaitForRunAsync(database, await PublishAndReprocessIdAsync(seed, draft));

    /// <summary>The tokens of the seed's live chunks, of one media type when given.</summary>
    private Task<long> LiveTokensAsync(SourceSeed seed, string? mediaType = null) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT coalesce(sum(c."TokenCount"), 0)::bigint FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId"
            WHERE d."SourceId" = $1 AND ($2 = '' OR d."MediaType" = $2)
            """, seed.SourceId, mediaType ?? string.Empty);

    /// <summary>A parser whose text names the file and the OCR mode, so a changed OCR mode changes the chunks.</summary>
    private sealed class OcrConverter : IParserConverter
    {
        public Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options, CancellationToken cancellationToken)
        {
            var name = Encoding.ASCII.GetString(file.Span).Split('\n')[1];
            var result = FakeConverter.Pages(options.Pages!.From, options.Pages.To);
            return Task.FromResult(result with { Blocks = [.. result.Blocks.Select(b => b with { Md = $"{b.Md} {name} ocr {options.Ocr.Mode}" })] });
        }
    }

    private async Task<Guid> DraftAsync(SourceSeed seed, string parameters)
    {
        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO config."PipelineVersions" ("Id", "PipelineId", "Number", "State", "Definition")
            VALUES ($1, $2, (SELECT coalesce(max("Number"), 0) + 1 FROM config."PipelineVersions" WHERE "PipelineId" = $2), 'draft', $3::jsonb)
            """, id, seed.PipelineId, """{"schema":"pipeline/v2","template":"url-list","templateVersion":1,"params":""" + parameters + "}");
        return id;
    }

    private async Task<Dictionary<string, LiveSet>> LiveSetsAsync(SourceSeed seed)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT d."CanonicalIdentity", s."Id", s."PipelineVersionId" FROM content."Documents" d JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId"
            WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL
            ORDER BY d."CanonicalIdentity"
            """, connection) { Parameters = { new NpgsqlParameter { Value = seed.SourceId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var sets = new Dictionary<string, LiveSet>(StringComparer.Ordinal);
        while (await reader.ReadAsync(Ct))
        {
            sets[reader.GetString(0)] = new LiveSet(reader.GetGuid(1), reader.GetGuid(2));
        }

        return sets;
    }

    /// <summary>
    /// The sets whose chunks a search of the seed's document can return (<c>DeletedAt</c> null). Scoped to the source: a
    /// test site of an earlier test may have had the same port, so the identity alone is not unique.
    /// </summary>
    private async Task<List<Guid>> SearchableSetsAsync(SourceSeed seed, string identity)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT DISTINCT c."ChunkSetId" FROM content."Chunks" c JOIN content."Documents" d ON d."Id" = c."DocumentId"
            WHERE d."SourceId" = $1 AND d."CanonicalIdentity" = $2 AND c."DeletedAt" IS NULL
            """, connection) { Parameters = { new NpgsqlParameter { Value = seed.SourceId }, new NpgsqlParameter { Value = identity } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var sets = new List<Guid>();
        while (await reader.ReadAsync(Ct))
        {
            sets.Add(reader.GetGuid(0));
        }

        return sets;
    }

    private async Task<string?> StateAsync(Guid chunkSetId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT "State" FROM content."ChunkSets" WHERE "Id" = $1""", connection)
        {
            Parameters = { new NpgsqlParameter { Value = chunkSetId } },
        };
        return await command.ExecuteScalarAsync(Ct) as string;
    }

    /// <summary>The run's <c>parse</c> and <c>embed</c> jobs.</summary>
    private Task<long> ContentJobsAsync(Guid runId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Jobs" j WHERE j."RunId" = $1 AND j."Class" IN ('parse', 'embed')
            """, runId);

    /// <summary>The run's <c>parse</c> and <c>embed</c> jobs of the seed's document <paramref name="identity"/>.</summary>
    private Task<long> ContentJobsAsync(Guid runId, SourceSeed seed, string identity) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Jobs" j
            WHERE j."RunId" = $1 AND j."Class" IN ('parse', 'embed')
              AND (j."Payload" ->> 'documentId')::uuid = (SELECT "Id" FROM content."Documents" WHERE "SourceId" = $2 AND "CanonicalIdentity" = $3)
            """, runId, seed.SourceId, identity);

    private async Task<List<ReportJob>> PublishReportsAsync(Guid runId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT "State", "Payload"::text, "DedupKey" FROM content."Jobs" WHERE "Class" = 'eval' AND "Payload" ->> 'runId' = $1
            """, connection) { Parameters = { new NpgsqlParameter { Value = runId.ToString("D") } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var jobs = new List<ReportJob>();
        while (await reader.ReadAsync(Ct))
        {
            reader.GetString(2).ShouldBe(JobDedupKeys.EvalReport(runId));
            using var json = JsonDocument.Parse(reader.GetString(1));
            var payload = ContractJson.Deserialize<EvalPublishReportPayload>(json.RootElement);
            payload.RunId.ShouldBe(runId);
            jobs.Add(new ReportJob(reader.GetString(0), payload.CollectionId, payload.PipelineVersionId));
        }

        return jobs;
    }

    /// <summary>A preview job as the admin enqueues it.</summary>
    private async Task<Guid> EnqueuePreviewAsync<T>(SourceSeed seed, T payload)
    {
        var job = new JobRequest(JobClasses.Preview, seed.DepartmentId, seed.Classification, ContractJson.Serialize(payload));
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        return job.Id;
    }

    private async Task<(string State, string? LastError)> TerminalAsync(Guid jobId)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var row = await Sql.JobAsync(database.Connection(null), jobId);
            if (row.State is JobStates.Succeeded or JobStates.Failed or JobStates.Dead)
            {
                return (row.State, row.LastError);
            }

            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), $"preview job {jobId} is still {row.State}");
            await Task.Delay(100, Ct);
        }
    }

    private async Task<T> ResultAsync<T>(Guid jobId)
    {
        (await TerminalAsync(jobId)).ShouldBe((JobStates.Succeeded, (string?)null));
        var row = await Sql.JobAsync(database.Connection(null), jobId);
        using var json = JsonDocument.Parse(row.Result!);
        return ContractJson.Deserialize<T>(json.RootElement);
    }
}
