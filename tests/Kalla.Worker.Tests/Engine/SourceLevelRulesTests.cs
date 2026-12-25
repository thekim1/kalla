using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Engine;
using Kalla.Worker.Parsing;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Embedding;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Processing.Persistence;
using Kalla.Worker.Tests.Blobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;
using static Kalla.Worker.Tests.Engine.LevelChangeKit;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A source's level changes (engine design §15) while something of the source is going on, or for a document that is not simply there to be
/// fetched: a job of each class in progress writes nothing at the old level; two changes in a row; a paused source; a page that is gone, held or
/// comes back; an e-mail's attachments; a page that two sources share; an embedding that fails; a source changed before this was built.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class SourceLevelRulesTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];
    private readonly ConcurrentDictionary<string, int> _status = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _notModified = new();
    private readonly EmbeddingGate _gate = new();
    private string _more = string.Empty;
    private Hold? _hold;

    /// <summary>Asked of every uploaded file and attachment a sync reads, also when no level ever changes: by index, whatever the table holds.</summary>
    [Fact]
    public async Task Whether_a_file_is_behind_its_level_is_asked_by_index()
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        // Rolled back at the end: e-mails without a source, enough of them that the planner chooses as for a real table.
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var fill = new NpgsqlCommand($"""
            SET LOCAL session_replication_role = replica;
            SET LOCAL plan_cache_mode = force_generic_plan;
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            SELECT gen_random_uuid(), gen_random_uuid(), 'internal', 'upload', 'upload:' || g, sha256(g::text::bytea), 1, now(), now() FROM generate_series(1, 20000) g;
            ANALYZE content."Documents";
            PREPARE behind(uuid, text, boolean) AS SELECT EXISTS ({SourceLevels.BehindTree});
            """, connection, transaction))
        {
            await fill.ExecuteNonQueryAsync(Ct);
        }

        var plan = new List<string>();
        await using var explain = new NpgsqlCommand($"EXPLAIN EXECUTE behind('{Guid.NewGuid()}', '{Classification.Internal}', false)", connection, transaction);
        await using var reader = await explain.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            plan.Add(reader.GetString(0));
        }

        plan.ShouldNotContain(l => l.Contains("Seq Scan on \"Documents\"", StringComparison.Ordinal), string.Join('\n', plan));
    }

    [Fact]
    public async Task A_fetch_in_progress_writes_nothing_at_the_old_level()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        var hold = _hold = new Hold("b");
        try
        {
            var stale = await EngineKit.SyncNowAsync(database, seed);
            await hold.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            _hold = null;
            hold.Release.TrySetResult();
            await IdleAsync(stale);

            (await EngineKit.RunAsync(database, stale))!.State.ShouldBe(RunStates.Cancelled);
            (await JobResultsAsync(stale)).ShouldContain("source.reclassified");
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldNotContain(l => l.StartsWith("document ", StringComparison.Ordinal) && l.EndsWith("/p/b", StringComparison.Ordinal));
            await SyncedAsync(worker, seed, documents: 2);
        }
        finally
        {
            hold.Release.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_embed_in_progress_swaps_nothing_in_and_the_old_copy_answers_on()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            _texts["b"] = "changed";
            _gate.Only = "changed";
            _gate.Arm();
            var stale = await EngineKit.SyncNowAsync(database, seed);
            await _gate.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            await using (var answers = Watch(database, seed))
            {
                seed = await SetLevelAsync(database, seed, Classification.Internal);
                _gate.Open();
                await IdleAsync(stale);
                (await EngineKit.RunAsync(database, stale))!.State.ShouldBe(RunStates.Cancelled);
                (await Sql.ScalarAsync<long>(database.Connection(null), """
                    SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."Id" = c."DocumentId" WHERE d."SourceId" = $1 AND c."Text" LIKE '%changed%'
                    """, seed.SourceId)).ShouldBe(0, "the new text of the old level is stored in no set");
                await SyncedAsync(worker, seed, documents: 2);
                answers.Fewest.ShouldBe(2);
            }

            (await LiveTextAsync(seed, "changed")).ShouldBeGreaterThan(0);
        }
        finally
        {
            _gate.Open();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_parse_in_progress_commits_nothing_and_the_ranges_it_stored_go()
    {
        var parser = new RangeParser { BlockAt = 2 };
        await using var site = await SiteAsync(pdf: true);
        await using var worker = await StartAsync(site, parser);
        var seed = await UrlListAsync(site, Classification.Public, "doc");
        try
        {
            var stale = await EngineKit.SyncNowAsync(database, seed);
            await parser.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldContain(l => l.Contains("/ranges/1-1", StringComparison.Ordinal));

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            parser.Release.TrySetResult();
            await IdleAsync(stale);

            (await EngineKit.RunAsync(database, stale))!.State.ShouldBe(RunStates.Cancelled);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."NodeOutputs" n JOIN content."Documents" d ON d."ContentHash" = n."InputHash" WHERE d."SourceId" = $1 AND n."NodeType" = 'parse'
                """, seed.SourceId)).ShouldBe(0);
            await SyncedAsync(worker, seed, documents: 1);
        }
        finally
        {
            parser.Release.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_listing_and_an_upload_in_progress_end_and_every_page_and_file_is_brought_over()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var upload = await SetLevelAsync(database, await EngineKit.SeedUploadAsync(database, Classification.Public), Classification.Public);
        await EngineKit.PauseOtherSourcesAsync(database, upload);
        try
        {
            // The files are stored, and their sync is waiting, when the level changes: the admin wrote them at the level it was.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'paused' WHERE "Id" = $1""", upload.SourceId);
            var bytes = File("väntande");
            var slot = Guid.NewGuid();
            await using (var stream = new MemoryStream(bytes))
            {
                await TestBlobKeys.Envelope(BlobRoot).PutAsync(UploadConnector.BlobKeyOf(upload.SourceId, slot, Hash(bytes)), Classification.Public, stream, bytes.Length, Ct);
            }

            upload = await SetLevelAsync(database, upload, Classification.Internal);
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active' WHERE "Id" = $1""", upload.SourceId);
            var run = await UploadKit.CommitAsync(database, BlobRoot, upload, (UploadOperation.Add, slot, "väntande.md", bytes));

            (await EngineKit.WaitForRunAsync(database, run)).Added.ShouldBe(1, "found at the level it was stored at, and stored again at the source's");
            await SweepAsync(database, worker.Services);
            (await AtAsync(database, upload, BlobRoot, Classification.Public)).ShouldBeEmpty();
            (await LiveTextAsync(upload, "väntande")).ShouldBeGreaterThan(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, upload);
        }
    }

    [Fact]
    public async Task Two_changes_in_a_row_end_at_the_last_level_with_nothing_at_the_one_between()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b", "c");
        Hold? hold = null;
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(3);
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            seed = await SetLevelAsync(database, seed, Classification.Public);
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "back before the scheduler saw it: nothing has moved");

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            hold = _hold = new Hold("c");
            var between = await LevelRunAsync(database, seed);
            await hold.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            await using (var answers = Watch(database, seed))
            {
                seed = await SetLevelAsync(database, seed, Classification.Public);
                _hold = null;
                hold.Release.TrySetResult();
                await SyncedAsync(worker, seed, documents: 3, old: Classification.Internal, wait: between);
                answers.Fewest.ShouldBe(3);
            }

            (await EngineKit.RunAsync(database, between))!.State.ShouldBe(RunStates.Cancelled);
        }
        finally
        {
            hold?.Release.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_paused_source_is_brought_over_when_it_is_resumed()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            await EngineKit.PauseAsync(database, seed);
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0);

            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active' WHERE "Id" = $1""", seed.SourceId);
            await SyncedAsync(worker, seed, documents: 2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_page_that_is_gone_keeps_its_level_until_it_is_purged_and_a_held_one_until_it_is_back()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "gone", "held", "back");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            // One page is deleted within its grace when the level changes, one is kept by an administrator's decision, and both don't answer.
            _status["back"] = _status["held"] = 404;
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "HeldAt" = now(), "HeldBy" = 'admin' WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%/held'
                """, seed.SourceId);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Deleted.ShouldBe(1);
            _status["gone"] = 404;

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            var run = await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed));

            (run.Updated, run.Deleted).ShouldBe((1, 1));
            (await StateAsync(seed)).ShouldBe(["a internal live", "back public deleted", "gone public deleted", "held public live"]);
            (await LiveTextAsync(seed, "held")).ShouldBeGreaterThan(0, "the held page answers on");

            // Seen again: the held one is brought over, and the deleted one comes back at the new level without the set it had.
            _status.Clear();
            _status["gone"] = 404;
            _gate.Only = "back";
            _gate.Arm();
            var second = await EngineKit.SyncNowAsync(database, seed);
            await _gate.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            (await LiveTextAsync(seed, "back")).ShouldBe(0, "its old set is of another level: it is not revived with it");
            _gate.Open();
            (await EngineKit.WaitForRunAsync(database, second)).Failed.ShouldBe(1, "the page that is gone");
            (await StateAsync(seed)).ShouldBe(["a internal live", "back internal live", "gone public deleted", "held internal live"]);
            (await LiveTextAsync(seed, "back")).ShouldBeGreaterThan(0);

            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "PurgeAfter" = now() - interval '1 minute' WHERE "SourceId" = $1 AND "DeletedAt" IS NOT NULL
                """, seed.SourceId);
            await SweepAsync(database, worker.Services);
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldBeEmpty();
        }
        finally
        {
            _gate.Open();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_emails_attachments_follow_it_and_one_whose_fetch_failed_is_met_by_the_next_sync()
    {
        var parser = new MailConverter();
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site, parser);
        var seed = await SetLevelAsync(database, await EngineKit.SeedUploadAsync(database, Classification.Public), Classification.Public);
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        try
        {
            var slot = Guid.NewGuid();
            var mail = parser.Mail("Kallelse " + _tag, "Härmed kallas ledamöterna.",
                [("protokoll.pdf", "file", Pdf("protokoll")), ("karta.pdf", "file", Pdf("karta")), ("okänd.xyz", "file", [0, 1, 2, 3, 4, 5, 6, 7]),
                    ("brev.eml", "message", parser.Mail("Vidarebefordrat " + _tag, "Ett brev i brevet.", [("inre.pdf", "file", Pdf("inre"))]))]);
            await EngineKit.WaitForRunAsync(database, await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Add, slot, "kallelse.eml", mail)));
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).Count(l => l.StartsWith("document ", StringComparison.Ordinal)).ShouldBe(6, "the e-mail, two files, an e-mail with one more, and one that can't be read");

            await using (var answers = Watch(database, seed))
            {
                seed = await SetLevelAsync(database, seed, Classification.Internal);
                (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed))).Updated.ShouldBe(5);
                answers.Fewest.ShouldBe(5);
            }

            // As if one attachment's fetch had failed for good: it is still at the old level when the e-mail is not.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "Classification" = 'public' WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%#att/1'
                """, seed.SourceId);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));

            // And one of the e-mail within the e-mail.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "Classification" = 'public' WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%#att/%#att/1'
                """, seed.SourceId);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));

            await SweepAsync(database, worker.Services);
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldBeEmpty();
            (await LiveTextAsync(seed, "protokoll")).ShouldBeGreaterThan(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_page_two_sources_of_one_level_share_stays_there_for_the_one_that_keeps_it()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var stays = await UrlListAsync(site, Classification.Public, "a", "b");
        var raised = await UrlListAsync(site, Classification.Public, "a", "b");
        await EngineKit.PauseOtherSourcesAsync(database, stays, raised);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active' WHERE "Id" = ANY($1)""", (object)new[] { stays.SourceId, raised.SourceId });
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, stays))).Added.ShouldBe(2);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, raised))).Added.ShouldBe(2);
            var before = await AtAsync(database, stays, BlobRoot, Classification.Public);

            raised = await SetLevelAsync(database, raised, Classification.Internal);
            (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, raised))).Updated.ShouldBe(2);
            await SweepAsync(database, worker.Services);

            (await AtAsync(database, raised, BlobRoot, Classification.Public)).Where(l => !l.StartsWith("file ", StringComparison.Ordinal)).ShouldBeEmpty();
            (await AtAsync(database, stays, BlobRoot, Classification.Public)).ShouldBe(before, "what the other source uses at the level is all there");
            _notModified.Clear();
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, stays))).Unchanged.ShouldBe(2);
            _notModified.Count.ShouldBe(2, "its addresses' last answers are kept too");
            (await LiveTextAsync(stays, "sida")).ShouldBeGreaterThan(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, stays);
            await EngineKit.PauseAsync(database, raised);
        }
    }

    [Fact]
    public async Task A_page_another_source_has_at_the_new_level_is_fetched_in_full_all_the_same()
    {
        // The address has an answer at the new level, with an ETag and the very content the source's document has: a 304, or no request at
        // all for a listed page that hasn't changed, would leave the document where it is.
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var there = await UrlListAsync(site, Classification.Internal, "a", "b");
        var raised = await UrlListAsync(site, Classification.Public, "a", "b");
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active' WHERE "Id" = $1""", there.SourceId);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, there))).Added.ShouldBe(2);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, raised))).Added.ShouldBe(2);
            _notModified.Clear();

            raised = await SetLevelAsync(database, raised, Classification.Internal);
            (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, raised))).Updated.ShouldBe(2);

            _notModified.ShouldBeEmpty();
            await SweepAsync(database, worker.Services);
            (await AtAsync(database, raised, BlobRoot, Classification.Public)).ShouldBeEmpty();
        }
        finally
        {
            await EngineKit.PauseAsync(database, there);
            await EngineKit.PauseAsync(database, raised);
        }
    }

    [Fact]
    public async Task A_document_whose_embedding_fails_answers_with_its_old_copy_until_the_next_sync()
    {
        var refuse = new Refusals();
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site, services: s => s.AddHttpClient(EmbeddingClient.HttpClientName).AddHttpMessageHandler(() => refuse.Handler()));
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            refuse.Text = $"b{_tag}";
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            await using (var answers = Watch(database, seed))
            {
                var run = await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed));
                (run.Updated, run.Failed).ShouldBe((1, 1));
                (await Sql.ScalarAsync<string>(database.Connection(null), """
                    SELECT s."Classification" FROM content."Documents" d JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" WHERE d."SourceId" = $1 AND d."CanonicalIdentity" LIKE '%/b'
                    """, seed.SourceId)).ShouldBe(Classification.Public);

                (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "it is not tried again every minute");
                refuse.Text = null;
                (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Updated.ShouldBe(1);
                answers.Fewest.ShouldBe(2);
            }

            await SweepAsync(database, worker.Services);
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldBeEmpty();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_source_changed_before_its_runs_kept_the_level_gets_one_sync_and_a_reprocess_writes_nothing_at_the_old_level()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            // As an earlier release left it: raised, synced since, the documents where they were.
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Runs" SET "SettingsHashes" = "SettingsHashes" - 'level', "Classification" = 'internal' WHERE "SourceId" = $1
                """, seed.SourceId);
            var files = await AtAsync(database, seed, BlobRoot, Classification.Public);
            await EngineKit.PublishAsync(database, seed, "url-list", """{"chunkTokens":300}""");
            var reprocess = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish));
            (reprocess.State, reprocess.Unchanged).ShouldBe((RunStates.Succeeded, 2));
            (await worker.Services.GetRequiredService<DriftSweep>().RunAsync(Ct)).Enqueued.ShouldBe(0);
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldBe(files, "nothing is written at the old level");

            _status["b"] = 403;
            var run = await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed));
            (run.Updated, run.Failed).ShouldBe((1, 1));
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "one sync for the change, though a page could not be fetched");
            (await StateAsync(seed)).ShouldBe(["a internal live", "b public live"]);

            _status.Clear();
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Updated.ShouldBe(1);
            await SweepAsync(database, worker.Services);
            (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldBeEmpty();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_personal_data_decision_and_the_hosts_site_profile_follow_the_source()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            await Sql.ExecuteAsync(database.Connection(null), $"""
                UPDATE content."Documents" SET "PiiDecision" = 'rejected' WHERE "SourceId" = '{seed.SourceId}' AND "CanonicalIdentity" LIKE '%/b';
                UPDATE content."ChunkSets" SET "State" = 'held' WHERE "Id" = (SELECT "LiveChunkSetId" FROM content."Documents" WHERE "SourceId" = '{seed.SourceId}' AND "CanonicalIdentity" LIKE '%/b');
                UPDATE content."Chunks" SET "DeletedAt" = now() WHERE "DocumentId" = (SELECT "Id" FROM content."Documents" WHERE "SourceId" = '{seed.SourceId}' AND "CanonicalIdentity" LIKE '%/b');
                DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test';
                """);
            await Sql.ExecuteAsync(database.Connection(null), """
                WITH v AS (INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "AppliedVersionId", "UpdatedAt") VALUES ($1, 'public', 'site.test', $2, now()) RETURNING "Id")
                INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt")
                SELECT $2, "Id", 1, '{"mainRoot":"main"}'::jsonb, 'manual', 'applied', 'admin', now() FROM v
                """, Guid.CreateVersion7(), Guid.CreateVersion7());

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            await SyncedAsync(worker, seed, documents: 2);

            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(s."State" || ' ' || s."Classification", ',' ORDER BY d."CanonicalIdentity") FROM content."Documents" d JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId"
                 WHERE d."SourceId" = $1
                """, seed.SourceId)).ShouldBe("live internal,held internal");
            (await LiveTextAsync(seed, $"b{_tag}")).ShouldBe(0, "rejected at any level");
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(p."Classification" || ' ' || v."Origin" || ' ' || v."CreatedBy" || ' ' || (d.n)::text, ',' ORDER BY p."Classification") FROM content."SiteProfiles" p
                  JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
                  CROSS JOIN LATERAL (SELECT count(*) AS n FROM content."Documents" d WHERE d."SiteProfileVersionId" = v."Id" AND d."SourceId" = $1) d
                 WHERE p."Host" = 'site.test'
                """, seed.SourceId)).ShouldBe("internal manual admin 2,public manual admin 0", "the pages are read with the profile they were read with");
        }
        finally
        {
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task The_nightly_sweep_keeps_what_a_document_a_deleted_one_within_its_grace_and_a_kept_set_were_made_from()
    {
        // Long enough that another chunk size gives other chunks.
        _more = string.Concat(Enumerable.Repeat("Bygglov krävs för nya byggnader, tillbyggnader och vissa ändringar av fasaden. Handläggaren granskar ritningar och situationsplan. ", 40));
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Internal, "a", "b", "c", "d");
        try
        {
            // What the tests before this one left goes first: the outputs of every source are compared.
            await SweepAsync(database, worker.Services);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            var earlier = await ContentAsync(seed, "b");
            // b has a new text and its first one in a kept set, c is deleted, and the others were chunked in another way since. c and d have
            // no copy that answers, as when the embedding failed: only the document says that what it was made from is of use.
            _texts["b"] = "changed";
            _status["c"] = 404;
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Updated.ShouldBe(1);
            (await StateAsync(seed)).ShouldBe(["a internal live", "b internal live", "c internal deleted", "d internal live"]);
            var published = await EngineKit.PublishAsync(database, seed, "url-list", """{"chunkTokens":200}""");
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess))).Updated.ShouldBe(3);
            await Sql.ExecuteAsync(database.Connection(null), $"""
                UPDATE content."Documents" SET "LiveChunkSetId" = NULL WHERE "SourceId" = '{seed.SourceId}' AND "CanonicalIdentity" ~ '/[cd]$';
                DELETE FROM content."ChunkSets" WHERE "DocumentId" IN (SELECT "Id" FROM content."Documents" WHERE "SourceId" = '{seed.SourceId}' AND "CanonicalIdentity" ~ '/[cd]$');
                """);
            var (rows, files) = (await OutputsAsync(), await FilesAsync());
            foreach (var content in new[] { await ContentAsync(seed, "a"), await ContentAsync(seed, "b"), await ContentAsync(seed, "c"), await ContentAsync(seed, "d"), earlier })
            {
                rows.ShouldContain(r => r.StartsWith("detect " + content, StringComparison.Ordinal));
            }

            await SweepAsync(database, worker.Services);

            (await OutputsAsync()).ShouldBe(rows);
            (await FilesAsync()).ShouldBe(files);

            // The pipeline goes back, b's first text comes back, and c is there again: nothing is read, parsed or embedded anew.
            var requests = _gate.Requests;
            await Sql.ExecuteAsync(database.Connection(null), $"""
                UPDATE config."PipelineVersions" SET "State" = 'superseded' WHERE "Id" = '{published}';
                UPDATE config."PipelineVersions" SET "State" = 'published' WHERE "Id" = '{seed.VersionId}';
                UPDATE config."Pipelines" SET "PublishedVersionId" = '{seed.VersionId}' WHERE "Id" = '{seed.PipelineId}';
                """);
            var back = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess));
            (back.Updated, back.Added).ShouldBe((2, 1));
            var second = await ContentAsync(seed, "b");
            _texts.Clear();
            _status.Clear();
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));
            (await StateAsync(seed)).ShouldBe(["a internal live", "b internal live", "c internal live", "d internal live"]);
            (await ContentAsync(seed, "b")).ShouldBe(earlier);
            _gate.Requests.ShouldBe(requests);
            (await OutputsAsync()).ShouldBe(rows, "no stage ran either");

            // Once the kept sets are gone, so is what only they had.
            await Sql.ExecuteAsync(database.Connection(null), """
                DELETE FROM content."ChunkSets" s USING content."Documents" d WHERE d."Id" = s."DocumentId" AND d."SourceId" = $1 AND s."State" = 'superseded'
                """, seed.SourceId);
            await SweepAsync(database, worker.Services);
            var left = await OutputsAsync();
            left.ShouldNotContain(r => r.StartsWith("detect " + second, StringComparison.Ordinal));
            left.ShouldContain(r => r.StartsWith("detect " + earlier, StringComparison.Ordinal));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }

        Task<string[]> OutputsAsync() => Sql.ScalarAsync<string[]>(database.Connection(null), """
            SELECT array_agg("NodeType" || ' ' || encode("InputHash", 'hex') || ' ' || "BlobPath" ORDER BY "NodeType", "BlobPath") FROM content."NodeOutputs"
            """);

        async Task<string[]> FilesAsync() => [.. (await AtAsync(database, seed, BlobRoot, Classification.Internal)).Where(l => l.StartsWith("file ", StringComparison.Ordinal))];
    }

    private Task<string> ContentAsync(SourceSeed seed, string page) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT encode("ContentHash", 'hex') FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%/' || $2
        """, seed.SourceId, page);

    [Fact]
    public async Task The_claims_left_at_the_old_level_go_with_the_sync_though_its_job_is_completed_before_them()
    {
        await using var site = await SiteAsync();
        await using var worker = await StartAsync(site);
        var seed = await UrlListAsync(site, Classification.Public, "a", "b");
        await using var other = new NpgsqlConnection(database.Connection(null));
        await other.OpenAsync(Ct);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            await using (var transaction = await other.BeginTransactionAsync(Ct))
            {
                // Another source's fetch has the addresses' shared rows, so the removal waits past the heartbeat that finds no job to renew.
                await using (var hold = new NpgsqlCommand("""SELECT 1 FROM content."CrawlFrontier" WHERE "Classification" = 'public' FOR UPDATE""", other, transaction))
                {
                    await hold.ExecuteNonQueryAsync(Ct);
                }

                seed = await SetLevelAsync(database, seed, Classification.Internal);
                (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed))).Updated.ShouldBe(2);
                await Task.Delay(TimeSpan.FromSeconds(2.5 * WorkerHost.HeartbeatSeconds), Ct);
            }

            await ClaimsLeftAsync(database, seed);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_change_waits_for_a_write_that_holds_the_level_and_refuses_the_ones_after_it()
    {
        var seed = await SetLevelAsync(database, await EngineKit.SeedUrlListAsync(database, [new Uri("http://site.test/p/a")], Classification.Public), Classification.Public);
        await EngineKit.PauseAsync(database, seed);
        await using var writer = new NpgsqlConnection(database.Connection(RagDatabase.Worker));
        await writer.OpenAsync(Ct);
        await using (var transaction = await writer.BeginTransactionAsync(Ct))
        {
            await SourceLevels.HoldAsync(writer, transaction, seed.SourceId, Classification.Public, Ct);
            var change = SetLevelAsync(database, seed, Classification.Internal);
            await Task.Delay(300, Ct);
            change.IsCompleted.ShouldBeFalse("the write at public has the level until it commits");
            await transaction.CommitAsync(Ct);
            seed = await change;
        }

        await using (var transaction = await writer.BeginTransactionAsync(Ct))
        {
            await Should.ThrowAsync<SourceReclassifiedException>(() => SourceLevels.HoldAsync(writer, transaction, seed.SourceId, Classification.Public, Ct));
            await SourceLevels.HoldAsync(writer, transaction, seed.SourceId, Classification.Internal, Ct);
        }

        // A large set is written in batches before its swap: each holds the level too, and a refused one leaves no set behind.
        var (set, chunks, profile) = await LargeSetAsync(seed);
        await Should.ThrowAsync<SourceReclassifiedException>(() =>
            new IndexWriter(database.Database(RagDatabase.Worker)).WriteInvisibleAsync(seed.SourceId, set, chunks, profile, Ct));
        (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."ChunkSets" WHERE "Id" = $1""", set.Id)).ShouldBe(0);
    }

    private async Task<(ChunkSetRecord Set, IReadOnlyList<ChunkRecord> Chunks, EmbeddingProfileRecord Profile)> LargeSetAsync(SourceSeed seed)
    {
        var (document, hash) = (Guid.CreateVersion7(), new byte[32]);
        Random.Shared.NextBytes(hash);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            VALUES ($1, $2, 'public', 'url', $3, $4, $4, 1, now(), now())
            """, document, seed.SourceId, "http://site.test/p/" + document, hash);
        var profile = (await new PostgresEmbeddingProfileStore(database.Database(RagDatabase.Worker)).GetAsync(EngineKit.ProfileId, Ct)).ShouldNotBeNull();
        var set = new ChunkSetRecord(Guid.CreateVersion7(), new ChunkSetKey(document, seed.VersionId, null, EngineKit.ProfileId, hash), Classification.Public, seed.CollectionId, hash);
        return (set, [], profile);
    }

    /// <summary>
    /// The scheduler's pass starts the sync at the source's level, it brings over what there is, and nothing is left at
    /// <paramref name="old"/> after the sweeps. With <paramref name="wait"/>, that run is let to end first.
    /// </summary>
    private async Task SyncedAsync(WorkerHost worker, SourceSeed seed, int documents, string old = Classification.Public, Guid? wait = null)
    {
        if (wait is { } earlier)
        {
            await IdleAsync(earlier);
        }

        var run = await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed));
        run.State.ShouldBe(RunStates.Succeeded);
        (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(documents);
        await SweepAsync(database, worker.Services);
        (await AtAsync(database, seed, BlobRoot, old)).ShouldBeEmpty();
        (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);
    }

    /// <summary>Waits until no job of the run is queued or running.</summary>
    private async Task IdleAsync(Guid runId)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (await Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Jobs" WHERE ("RunId" = $1 OR "Id" = $1) AND "State" IN ('queued', 'running')
            """, runId) > 0 || (await EngineKit.RunAsync(database, runId))?.State == RunStates.Running)
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60));
            await Task.Delay(50, Ct);
        }
    }

    private Task<string> JobResultsAsync(Guid runId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(string_agg("Result"::text, ' '), '') FROM content."Jobs" WHERE "RunId" = $1
        """, runId);

    /// <summary>The source's documents as <c>name level live|deleted</c>.</summary>
    private async Task<string[]> StateAsync(SourceSeed seed) => (await Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg(regexp_replace("CanonicalIdentity", '^.*/', '') || ' ' || "Classification" || CASE WHEN "DeletedAt" IS NULL THEN ' live' ELSE ' deleted' END, ',' ORDER BY "CanonicalIdentity")
          FROM content."Documents" WHERE "SourceId" = $1
        """, seed.SourceId)).Split(',');

    private Task<long> LiveTextAsync(SourceSeed seed, string text) => Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" AND d."DeletedAt" IS NULL
         WHERE d."SourceId" = $1 AND c."DeletedAt" IS NULL AND c."Text" LIKE '%' || $2 || '%'
        """, seed.SourceId, text);

    private async Task<SourceSeed> UrlListAsync(TestSite site, string level, params string[] pages)
    {
        var seed = await EngineKit.SeedUrlListAsync(database, pages.Select(p => site.Url("/p/" + p)), level);
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        return await SetLevelAsync(database, seed, level);
    }

    private Task<WorkerHost> StartAsync(TestSite site, IParserConverter? parser = null, Action<IServiceCollection>? services = null) =>
        EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, _gate, settings: new Dictionary<string, string?>(QuietScheduler) { ["Worker:Parse:RangePages:text-layer"] = "1" },
            services: s =>
            {
                s.AddSingleton<IParserConverter>(parser ?? new MailConverter());
                s.AddSingleton<IParserBuild>(new FixedBuild("sha256:" + _tag));
                s.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", parser is RangeParser ? 3 : 1, true,
                    [.. Enumerable.Range(1, parser is RangeParser ? 3 : 1).Select(p => new InspectPageSignals(p) { TextChars = 1000, ImageCoverage = 0 })])));
                services?.Invoke(s);
            });

    private Task<TestSite> SiteAsync(bool pdf = false) => TestSite.StartAsync(app => app.MapGet("/p/{name}", async (string name, HttpContext context) =>
    {
        if (_hold is { } hold && hold.Page == name)
        {
            hold.Reached.TrySetResult();
            await hold.Release.Task.WaitAsync(context.RequestAborted);
        }

        if (_status.TryGetValue(name, out var status))
        {
            return Results.StatusCode(status);
        }

        var text = _texts.GetValueOrDefault(name, "sida");
        var tag = $"\"{name}-{text.Length}\"";
        if (context.Request.Headers.IfNoneMatch == tag)
        {
            _notModified.Enqueue(name);
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        context.Response.Headers.ETag = tag;
        return pdf ? Results.Bytes(Pdf(name), "application/pdf") : EngineKit.Html(EngineKit.Page($"{text} {name}{_tag}", _more));
    }));

    private byte[] Pdf(string marker) => Encoding.ASCII.GetBytes($"%PDF-1.7\n% {marker}{_tag}\n%%EOF\n");

    private byte[] File(string title) => Encoding.UTF8.GetBytes(
        $"# {title}{_tag}\n\nUmeå kommun ansvarar för {title}. Här finns information om hur du ansöker, vad det kostar och vem du kontaktar.\n");

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>A page whose answer waits.</summary>
    private sealed class Hold(string page)
    {
        public string Page => page;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>A parser that answers a page at a time and waits at one.</summary>
    private sealed class RangeParser : IParserConverter
    {
        public int BlockAt { get; init; }

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options, CancellationToken cancellationToken)
        {
            var pages = options.Pages!;
            if (pages.From == BlockAt && !Release.Task.IsCompleted)
            {
                Reached.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return FakeConverter.Pages(pages.From, pages.To);
        }
    }
}
