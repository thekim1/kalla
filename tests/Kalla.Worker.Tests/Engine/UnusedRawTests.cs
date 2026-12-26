using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Jobs;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Embedding;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The raw files nothing uses (data-model §8, §9; <see cref="UnusedRaw"/>): an e-mail's attachments that never became documents, and what was
/// left before, beside documents with the same bytes. The tests read the files of the store itself, night by night, with everything a day older
/// each night and each level listed every seventh.
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class UnusedRawTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");

    /// <summary>The nights until the listing has found a file, and the delay after it.</summary>
    private const int Gone = 7 + 36;

    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];
    private readonly Dictionary<string, string> _names = [];
    private readonly MailConverter _parser = new();
    private readonly Refusals _refuse = new();
    private int _night;

    [Fact]
    public async Task After_many_nights_the_store_holds_what_is_used_and_no_attachment_that_never_became_a_document()
    {
        // The website has a file with the bytes of an attachment that lies too deep to be a document.
        var shared = Pdf("shared");
        await using var site = await TestSite.StartAsync(app => app.MapGet("/fil.pdf", () => Results.Bytes(shared, "application/pdf")));
        await using var worker = await StartAsync(site);
        var seed = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        var web = await EngineKit.SeedUrlListAsync(database, [site.Url("/fil.pdf")]);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, web))).Added.ShouldBe(1);
            var (kept, deleted) = (Guid.NewGuid(), Guid.NewGuid());
            var mail = Mail("kept", shared);
            await CommitAsync(seed, (UploadOperation.Add, kept, "a.eml", mail), (UploadOperation.Add, deleted, "b.eml", Mail("deleted", shared)));
            string[] documents = ["kept-file", "kept-forwarded", "kept-inner", "kept-innermost", "deleted-file", "deleted-forwarded", "deleted-inner", "deleted-innermost", "shared"];
            // The infected attachment is the same in both e-mails.
            string[] refused = ["virus", "kept-refused", "kept-deep", "deleted-refused", "deleted-deep"];
            Raw().ShouldBe([.. documents, .. refused], ignoreOrder: true);
            var answering = await AnsweringAsync(seed);
            answering.ShouldBe(10);

            // Upload batches beside them: one that nobody finished, and one that somebody fills for days.
            Batch("abandoned", "batch.json", "files/1.json", "data/a");
            Batch("filled", "batch.json", "files/1.json", "data/a");

            await CommitAsync(seed, (UploadOperation.Delete, deleted, null, null));
            for (var night = 1; night <= 35; night++)
            {
                Batch("filled", $"data/{night}");
                await NightAsync(worker, seed);
                Raw().ShouldBe([.. documents, .. refused], ignoreOrder: true, $"night {night}: the backups need them");
                Batches().ShouldBe(night < 3 ? ["abandoned", "filled"] : ["filled"], $"night {night}");
                Quarantined().ShouldBe(1);
            }

            await NightsAsync(worker, seed, Gone - 35);
            Raw().ShouldBe(documents, ignoreOrder: true, "the refused ones are gone, though the first e-mail is there");
            (await AnsweringAsync(seed)).ShouldBe(answering / 2);

            // The e-mail is processed again from its cached parse: the attachments are judged again, from the e-mail and not from what is gone.
            await EngineKit.PublishAsync(database, seed, "files", """{"chunkTokens":200}""");
            var reprocess = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess);
            await EngineKit.WaitForRunAsync(database, reprocess);
            (await OutcomesAsync(reprocess)).ShouldBe(["malware clamav.eicar_test_signature", "skipped attachment.depth", "skipped attachment.depth", "unsupported upload.type_unknown"]);
            Raw().ShouldBe([.. documents, "virus", "kept-refused"], ignoreOrder: true);
            await NightsAsync(worker, seed, Gone);
            Raw().ShouldBe(["kept-file", "kept-forwarded", "kept-inner", "kept-innermost", "shared"], ignoreOrder: true);

            // One whose embedding fails, tried again when its attachments are gone.
            var late = Guid.NewGuid();
            _refuse.Text = $"late {_tag}";
            await CommitAsync(seed, (UploadOperation.Add, late, "c.eml", Mail("late", shared)));
            (await AnsweringAsync(seed)).ShouldBe((answering / 2) + 4, "its attachments answer, and it doesn't");
            _refuse.Text = null;
            await NightsAsync(worker, seed, Gone);
            Raw().ShouldNotContain("virus");
            var retry = await EngineKit.SyncNowAsync(database, seed, SyncKind.RetryFailed, RunTrigger.Retry);
            await EngineKit.WaitForRunAsync(database, retry);
            (await OutcomesAsync(retry)).ShouldBe(["malware clamav.eicar_test_signature", "unsupported upload.type_unknown"]);
            Raw().ShouldContain("virus");
            (await AnsweringAsync(seed)).ShouldBe(answering);

            // The parser can't read the first e-mail any more: it answers on as it was, and only the attachments that are gone fail.
            await NightsAsync(worker, seed, Gone);
            _parser.Refuse(mail, "document_corrupt");
            await EngineKit.PublishAsync(database, seed, "files", """{"chunkTokens":250}""");
            var corrupt = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess);
            await EngineKit.WaitForRunAsync(database, corrupt);
            (await OutcomesAsync(corrupt)).ShouldBe(["failed attachment.missing", "failed attachment.missing", "malware clamav.eicar_test_signature", .. Enumerable.Repeat("skipped attachment.depth", 4),
                "unsupported upload.type_unknown"]);
            (await AnsweringAsync(seed)).ShouldBe(answering);

            await CommitAsync(seed, (UploadOperation.Delete, kept, null, null), (UploadOperation.Delete, late, null, null));
            await NightsAsync(worker, seed, 14 + Gone + 10);

            Raw().ShouldBe(["shared"], "the website's");
            Quarantined().ShouldBe(0);
            Batches().ShouldBeEmpty("nobody filled it for a day");
            Directory.EnumerateFiles(Path.Combine(BlobRoot.FullName, "uploads"), "*", SearchOption.AllDirectories).ShouldAllBe(f => f.Contains("batches", StringComparison.Ordinal));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await EngineKit.PauseAsync(database, web);
        }
    }

    [Fact]
    public async Task Each_level_is_listed_one_night_a_week_and_what_a_document_a_kept_set_or_the_frontier_has_stays()
    {
        var seed = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        var document = await DocumentAsync(seed, "document", "document");
        await SetAsync(document, "earlier");
        await DocumentAsync(seed, "public-document", "elsewhere", Classification.Public);
        // A page of a live source that is no document, and one of a deleted source.
        var deleted = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = $1""", deleted.SourceId);
        await PageAsync(seed, "noindex");
        await PageAsync(deleted, "of-deleted");
        foreach (var level in new[] { Classification.Public, Classification.Internal })
        {
            foreach (var name in new[] { "document", "earlier", "elsewhere", "noindex", "of-deleted", "left" })
            {
                await StoreAsync($"raw/{level}/{Hex(name)}");
                await StoreAsync($"raw/{level}/{Hex(name)}.links.json.gz");
            }
        }

        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var listed = new List<string>();
        var step = new UnusedRaw(database.Database(RagDatabase.Worker), new HookedBlobs(Blobs()) { Listing = listed.Add }, clock, NullLogger<UnusedRaw>.Instance);
        for (var night = 0; night < 7; night++)
        {
            await step.RunAsync(Ct);
            clock.Advance(TimeSpan.FromDays(1));
        }

        listed.Order(StringComparer.Ordinal).ShouldBe(["raw/internal", "raw/public", "raw/sensitive"]);
        (await WaitingAsync()).ShouldBe(["internal/elsewhere", "internal/left", "internal/of-deleted", "public/document", "public/earlier", "public/left", "public/noindex", "public/of-deleted"],
            ignoreOrder: true);

        // One of them is used while it waits: its tombstone goes with the next listing.
        await DocumentAsync(seed, "late", "left");
        await step.OfLevelAsync(Classification.Internal, Ct);
        (await WaitingAsync()).ShouldNotContain("internal/left");
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '50 days'""");
        await Purge(Blobs()).RunAsync(Ct);

        Raw(names: false).ShouldBe([.. new[] { "internal/document", "internal/earlier", "internal/noindex", "internal/left", "public/elsewhere" }.SelectMany(n => new[] { n, n + ".links.json.gz" })],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("source")]
    public async Task What_a_page_that_is_gone_or_a_deleted_website_leaves_goes_though_the_frontier_has_it(string how)
    {
        var there = true;
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(there || name == "b" ? EngineKit.Html(EngineKit.Page(name + _tag)) : Results.NotFound()));
        await using var worker = await StartAsync(site);
        var web = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        try
        {
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, web));
            RawFiles().ShouldBeGreaterThanOrEqualTo(2);
            if (how == "gone")
            {
                there = false;
                (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, web))).State.ShouldNotBe(RunStates.Failed);
                await Sql.ExecuteAsync(database.Connection(null), """
                    UPDATE content."Documents" SET "DeletedAt" = now(), "PurgeAfter" = now() + interval '14 days' WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%/p/a'
                    """, web.SourceId);
            }
            else
            {
                // The first night queues its delete.
                await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = $1""", web.SourceId);
            }

            await NightsAsync(worker, web, 14 + Gone);

            RawFiles().ShouldBe(how == "gone" ? 1 : 0);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."CrawlFrontier" WHERE "Url" LIKE $1 AND "ContentHash" IS NOT NULL
                """, site.Url("/p/") + "%")).ShouldBe(2, "the frontier keeps the hashes");
        }
        finally
        {
            await EngineKit.PauseAsync(database, web);
        }

        int RawFiles() => new DirectoryInfo(Path.Combine(BlobRoot.FullName, "raw")).EnumerateFiles("*", SearchOption.AllDirectories).Count(f => f.Name.Length == 64);
    }

    [Fact]
    public async Task The_purge_leaves_a_content_that_a_chunk_set_answers_with_and_asks_by_index()
    {
        var seed = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        await SetAsync(await DocumentAsync(seed, "refused", "new"), "answers");
        foreach (var name in new[] { "answers", "left" })
        {
            await StoreAsync($"raw/internal/{Hex(name)}");
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason") VALUES ($1, now() - interval '40 days', 'test')
                """, $"raw/internal/{Hex(name)}");
        }

        await Purge(Blobs()).RunAsync(Ct);

        Raw().ShouldBe(["answers"]);
        var plan = new List<string>();
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var fill = new NpgsqlCommand($"""
            SET LOCAL session_replication_role = replica;
            SET LOCAL plan_cache_mode = force_generic_plan;
            INSERT INTO content."ChunkSets" ("Id", "DocumentId", "Classification", "CollectionId", "PipelineVersionId", "EmbeddingProfileId", "ContentHash", "InputHash", "State", "PiiFlagged", "ChunkCount")
            SELECT gen_random_uuid(), gen_random_uuid(), 'internal', gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), sha256(g::text::bytea), sha256(g::text::bytea), 'live', false, 1
              FROM generate_series(1, 20000) g;
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            SELECT gen_random_uuid(), gen_random_uuid(), 'internal', 'url', 'x' || g, sha256(g::text::bytea), sha256(g::text::bytea), 1, now(), now() FROM generate_series(1, 20000) g;
            ANALYZE content."Documents", content."ChunkSets";
            PREPARE used(text, bytea, uuid) AS {BlobPurgeSweep.RawSql};
            """, connection, transaction))
        {
            await fill.ExecuteNonQueryAsync(Ct);
        }

        await using var explain = new NpgsqlCommand(@"EXPLAIN EXECUTE used('internal', '\x00', NULL)", connection, transaction);
        await using var reader = await explain.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            plan.Add(reader.GetString(0));
        }

        plan.ShouldNotContain(l => l.Contains("Seq Scan", StringComparison.Ordinal), string.Join('\n', plan));
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("damaged")]
    [InlineData("busy")]
    public async Task An_email_whose_refused_attachments_are_gone_is_processed_again_from_its_cached_parse(string mail)
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        try
        {
            var bytes = Named("mail", _parser.Mail($"mail {_tag}", string.Concat(Enumerable.Repeat("Nämnden behandlar ärendet vid sitt nästa sammanträde i Umeå. ", 60)),
                [("virus.txt", "file", Named("virus", Eicar))]));
            await CommitAsync(seed, (UploadOperation.Add, Guid.NewGuid(), "a.eml", bytes));
            var set = await AnswerAsync();
            new DirectoryInfo(Path.Combine(BlobRoot.FullName, "raw")).EnumerateFiles("*", SearchOption.AllDirectories).ShouldHaveSingleItem().Delete();
            var own = new DirectoryInfo(Path.Combine(BlobRoot.FullName, "uploads")).EnumerateFiles(Convert.ToHexStringLower(SHA256.HashData(bytes)), SearchOption.AllDirectories).ShouldHaveSingleItem();
            switch (mail)
            {
                case "lost":
                    own.Delete();
                    break;
                case "damaged":
                    var stored = await File.ReadAllBytesAsync(own.FullName, Ct);
                    stored[^17] ^= 0x01;
                    await File.WriteAllBytesAsync(own.FullName, stored, Ct);
                    break;
                default:
                    _parser.Refuse(bytes, "not_ready");
                    break;
            }

            await EngineKit.PublishAsync(database, seed, "files", """{"chunkTokens":200}""");
            var run = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess);
            if (mail == "busy")
            {
                var waited = System.Diagnostics.Stopwatch.StartNew();
                while (await Sql.ScalarAsync<long>(database.Connection(null), """
                    SELECT count(*) FROM content."Jobs" WHERE "Class" = 'parse' AND "State" = 'queued' AND "LastError" LIKE 'parser.not_ready%'
                    """) == 0)
                {
                    waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30), "a parser that is not ready is asked again");
                    await Task.Delay(50, Ct);
                }

                _parser.Accept(bytes);
                await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Jobs" SET "AvailableAt" = now() WHERE "State" = 'queued'""");
            }

            await EngineKit.WaitForRunAsync(database, run);

            (await OutcomesAsync(run)).ShouldBe([mail == "busy" ? "malware clamav.eicar_test_signature" : "failed attachment.missing"]);
            (await AnswerAsync()).ShouldNotBe(set, "the e-mail has the new version");
            (await AnsweringAsync(seed)).ShouldBe(1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }

        Task<Guid> AnswerAsync() => Sql.ScalarAsync<Guid>(database.Connection(null), """
            SELECT "LiveChunkSetId" FROM content."Documents" WHERE "SourceId" = $1 AND "IdentityKind" = 'upload'
            """, seed.SourceId);
    }

    [Fact]
    public async Task A_batch_of_files_that_fails_holds_up_no_other()
    {
        foreach (var name in new[] { "a", "b", "c", "d", "e" })
        {
            await StoreAsync($"raw/public/{Hex(name)}");
        }

        var logs = new FakeLogCollector();
        var step = new UnusedRaw(database.Database(RagDatabase.Worker), Blobs(), TimeProvider.System, new FakeLogger<UnusedRaw>(logs)) { Batch = 1 };
        await Sql.ExecuteAsync(database.Connection(null), $"""
            CREATE FUNCTION content.refuse_one() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN
                IF NEW."Key" = 'raw/public/{Hex("c")}' THEN RAISE EXCEPTION 'canceling statement due to statement timeout'; END IF; RETURN NEW; END $f$;
            CREATE TRIGGER refuse_one BEFORE INSERT ON content."BlobTombstones" FOR EACH ROW EXECUTE FUNCTION content.refuse_one();
            """);
        try
        {
            (await step.OfLevelAsync(Classification.Public, Ct)).ShouldBe(4);
        }
        finally
        {
            await Sql.ExecuteAsync(database.Connection(null), """DROP TRIGGER refuse_one ON content."BlobTombstones"; DROP FUNCTION content.refuse_one();""");
        }

        (await WaitingAsync()).ShouldBe(["public/a", "public/b", "public/d", "public/e"], ignoreOrder: true);
        logs.GetSnapshot().Where(l => l.Level == LogLevel.Error).ShouldHaveSingleItem().Message.ShouldStartWith("1 raw files at public");
        (await step.OfLevelAsync(Classification.Public, Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task A_page_whose_earlier_text_comes_back_while_the_purge_removes_it_is_fetched_again()
    {
        var text = "first";
        await using var site = await EngineKit.SiteAsync((_, _) => Task.FromResult(EngineKit.Html(EngineKit.Page(text + _tag))));
        await using var worker = await StartAsync(site);
        var web = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a")]);
        try
        {
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, web));
            var first = await HashAsync();
            text = "second";
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, web))).Updated.ShouldBe(1);

            // The first text is no longer kept for a rollback, and its file is due.
            await Sql.ExecuteAsync(database.Connection(null), """
                DELETE FROM content."ChunkSets" s USING content."Documents" d WHERE d."Id" = s."DocumentId" AND d."SourceId" = $1 AND s."State" = 'superseded'
                """, web.SourceId);
            var key = $"raw/internal/{first}";
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason") VALUES ($1, now() - interval '40 days', 'test')
                """, key);
            var (reached, release) = (new TaskCompletionSource(), new TaskCompletionSource());
            var purge = Purge(new HookedBlobs(Blobs())
            {
                Deleting = async k =>
                {
                    if (k == key)
                    {
                        reached.TrySetResult();
                        await release.Task;
                    }
                },
            }).RunAsync(Ct);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            text = "first";
            var run = await EngineKit.SyncNowAsync(database, web);
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (await EngineKit.RunAsync(database, run) is null or { State: RunStates.Running } && await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE 'DELETE FROM content."BlobTombstones"%'
                """) == 0)
            {
                waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
                await Task.Delay(20, Ct);
            }

            release.TrySetResult();
            await purge;

            (await EngineKit.WaitForRunAsync(database, run)).State.ShouldBe(RunStates.Succeeded);
            (await HashAsync()).ShouldBe(first);
            File.Exists(Path.Combine(BlobRoot.FullName, key)).ShouldBeTrue();
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Documents" d JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" AND s."ContentHash" = d."ContentHash" WHERE d."SourceId" = $1
                """, web.SourceId)).ShouldBe(1, "it answers with the first text");
        }
        finally
        {
            await EngineKit.PauseAsync(database, web);
        }

        Task<string> HashAsync() => Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT encode("ContentHash", 'hex') FROM content."Documents" WHERE "SourceId" = $1
            """, web.SourceId);
    }

    [Fact]
    public async Task An_attachment_the_purge_is_removing_is_stored_again()
    {
        var bytes = Named("again", Encoding.ASCII.GetBytes(_tag));
        var key = $"raw/internal/{Hex("again")}";
        await StoreAsync(key);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason") VALUES ($1, now() - interval '40 days', 'test')
            """, key);
        var (reached, release) = (new TaskCompletionSource(), new TaskCompletionSource());
        var purge = Purge(new HookedBlobs(Blobs())
        {
            Deleting = async _ =>
            {
                reached.TrySetResult();
                await release.Task;
            },
        }).RunAsync(Ct);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var parts = new RawAttachmentBlobs(Blobs(), new RawPlace(Classification.Internal, null), (k, ct) => SourceLevels.ReclaimAsync(database.Database(RagDatabase.Worker), [k.Value], ct));
        var put = parts.PutAsync(new MemoryStream(bytes), Ct);
        await Task.Delay(300, Ct);
        put.IsCompleted.ShouldBeFalse("it waits for the purge");
        release.TrySetResult();
        await purge;
        await put;

        Raw().ShouldBe(["again"]);
        (await WaitingAsync()).ShouldBeEmpty();
    }

    /// <summary>
    /// An e-mail with an attachment of every kind: a file, an e-mail with a file and an innermost e-mail, whose own files lie too deep (one of
    /// them is <paramref name="shared"/>), an infected one, and one of no known type.
    /// </summary>
    private byte[] Mail(string name, byte[] shared)
    {
        var innermost = Named(name + "-innermost", _parser.Mail($"{name} innerst {_tag}", "Ett brev.",
            [("shared.pdf", "file", shared), ("deep.pdf", "file", Pdf(name + "-deep"))]));
        var forwarded = Named(name + "-forwarded", _parser.Mail($"{name} vidare {_tag}", "Ett brev i ett brev.",
            [("inner.pdf", "file", Pdf(name + "-inner")), ("innermost.eml", "message", innermost)]));
        return Named(name, _parser.Mail($"{name} {_tag}", "Med bilagor.",
            [("file.pdf", "file", Pdf(name + "-file")), ("e.eml", "message", forwarded), ("virus.txt", "file", Named("virus", Eicar)),
                ("d.xyz", "file", Named(name + "-refused", [0, 1, 2, .. Encoding.ASCII.GetBytes(name)]))]));
    }

    private async Task NightsAsync(WorkerHost worker, SourceSeed seed, int nights)
    {
        for (var night = 0; night < nights; night++)
        {
            await NightAsync(worker, seed);
        }
    }

    /// <summary>One night: everything a day older, each level listed every seventh, then the maintenance.</summary>
    private async Task NightAsync(WorkerHost worker, SourceSeed seed)
    {
        await Sql.ExecuteAsync(database.Connection(null), """
            WITH documents AS (UPDATE content."Documents" SET "DeletedAt" = "DeletedAt" - interval '1 day', "PurgeAfter" = "PurgeAfter" - interval '1 day' WHERE "SourceId" = $1),
            sets AS (UPDATE content."ChunkSets" s SET "SupersededAt" = s."SupersededAt" - interval '1 day' FROM content."Documents" o WHERE o."Id" = s."DocumentId" AND o."SourceId" = $1),
            quarantined AS (UPDATE content."QuarantinedFiles" SET "PurgeAfter" = "PurgeAfter" - interval '1 day' WHERE "SourceId" = $1),
            tombstones AS (UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '1 day')
            UPDATE content."Uploads" SET "ReplacedAt" = "ReplacedAt" - interval '1 day', "DeletedAt" = "DeletedAt" - interval '1 day' WHERE "SourceId" = $1
            """, seed.SourceId);
        var scratch = new DirectoryInfo(Path.Combine(BlobRoot.FullName, "tmp"));
        foreach (var file in scratch.Exists ? scratch.EnumerateFiles("*", SearchOption.AllDirectories) : [])
        {
            file.LastWriteTimeUtc = file.LastWriteTimeUtc.AddDays(-1);
        }

        if (_night++ % 7 == 0)
        {
            foreach (var level in Classification.All)
            {
                await worker.Services.GetRequiredService<UnusedRaw>().OfLevelAsync(level, Ct);
            }
        }

        await worker.Services.GetRequiredService<MaintenanceService>().RunAsync(Ct);
        await LevelChangeKit.IdleAsync(database, seed);
    }

    /// <summary>The files under <c>raw/</c>, by their contents' names, or as <c>level/name</c> with what is behind it.</summary>
    private string[] Raw(bool names = true)
    {
        var root = new DirectoryInfo(Path.Combine(BlobRoot.FullName, "raw"));
        return [.. root.EnumerateFiles("*", SearchOption.AllDirectories).Select(f => names ? _names[f.Name] : $"{f.Directory!.Name}/{_names[f.Name[..64]]}{f.Name[64..]}")];
    }

    private int Quarantined()
    {
        var root = new DirectoryInfo(Path.Combine(BlobRoot.FullName, "quarantine"));
        return root.Exists ? root.EnumerateFiles("*", SearchOption.AllDirectories).Count() : 0;
    }

    private string[] Batches()
    {
        var root = new DirectoryInfo(Path.Combine(BlobRoot.FullName, "tmp", "upload-batches"));
        return [.. root.EnumerateFiles("*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root.FullName, f.FullName).Split('/', '\\')[0]).Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>Files of an upload batch, written an hour before the coming night.</summary>
    private void Batch(string id, params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(BlobRoot.FullName, "tmp", "upload-batches", id, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(23));
        }
    }

    /// <summary>The raw contents that wait for the purge, as <c>level/name</c>.</summary>
    private async Task<string[]> WaitingAsync() =>
        [.. (await Sql.ScalarAsync<string[]>(database.Connection(null), """SELECT coalesce(array_agg("Key"), '{}') FROM content."BlobTombstones" WHERE starts_with("Key", 'raw/')"""))
            .Select(k => k.Split('/')).Where(p => _names.ContainsKey(p[2][..64])).Select(p => $"{p[1]}/{_names[p[2][..64]]}").Distinct()];

    /// <summary>What did not become a document in the run: outcome and reason.</summary>
    private Task<string[]> OutcomesAsync(Guid run) => Sql.ScalarAsync<string[]>(database.Connection(null), """
        SELECT coalesce(array_agg("Outcome" || ' ' || "Reason" ORDER BY "Outcome"), '{}') FROM content."RunItems"
         WHERE "RunId" = $1 AND "Outcome" NOT IN ('added', 'updated', 'unchanged', 'superseded')
        """, run);

    private Task<long> AnsweringAsync(SourceSeed seed) => EngineKit.DocumentsAsync(database, seed);

    private async Task<Guid> DocumentAsync(SourceSeed seed, string identity, string content, string level = Classification.Internal)
    {
        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            VALUES ($1, $2, $3, 'url', $4, $5, $6, 1, now(), now())
            """, id, seed.SourceId, level, identity, SHA256.HashData(Encoding.UTF8.GetBytes(identity)), HashOf(content));
        return id;
    }

    /// <summary>A page the source has claimed, with its last response, and no document.</summary>
    private async Task PageAsync(SourceSeed seed, string content)
    {
        var url = $"https://site.test/{content}/{_tag}";
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "ContentHash", "State") VALUES ('internal', sha256(convert_to($1, 'UTF8')), $1, 'site.test', $2, 'idle')
            """, url, HashOf(content));
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlClaims" ("Classification", "SourceId", "UrlHash", "State", "Depth", "Leaf", "Listed", "RemovalCheck", "RunId")
            VALUES ('internal', $1, sha256(convert_to($2, 'UTF8')), 'idle', 0, false, true, false, gen_random_uuid())
            """, seed.SourceId, url);
    }

    private Task SetAsync(Guid document, string content) => Sql.ExecuteAsync(database.Connection(null), """
        INSERT INTO content."ChunkSets" ("Id", "DocumentId", "Classification", "CollectionId", "PipelineVersionId", "EmbeddingProfileId", "ContentHash", "InputHash", "State", "PiiFlagged", "ChunkCount",
                                        "SupersededAt")
        VALUES (gen_random_uuid(), $1, 'internal', gen_random_uuid(), gen_random_uuid(), $2, $3, $3, 'superseded', false, 1, now())
        """, document, EngineKit.ProfileId, HashOf(content));

    private Task<BlobWriteResult> StoreAsync(string key) => Blobs().PutAsync(new BlobKey(key), new MemoryStream([1]), 1, Ct);

    private async Task<RunCounters> CommitAsync(SourceSeed seed, params (UploadOperation Operation, Guid Slot, string? Name, byte[]? Bytes)[] files) =>
        await EngineKit.WaitForRunAsync(database, await UploadKit.CommitAsync(database, BlobRoot, seed, files));

    private FileSystemBlobStore Blobs() => new(Options.Create(new BlobStoreOptions { Root = BlobRoot.FullName }), TimeProvider.System);

    private BlobPurgeSweep Purge(IBlobStore blobs)
    {
        var db = database.Database(RagDatabase.Worker);
        return new BlobPurgeSweep(db, blobs, new EngineSettings(db, TimeProvider.System, NullLogger<EngineSettings>.Instance), NullLogger<BlobPurgeSweep>.Instance);
    }

    private async Task<WorkerHost> StartAsync(TestSite site)
    {
        await EngineKit.ForgetPortAsync(database, site);
        return await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: LevelChangeKit.QuietScheduler, services: s =>
        {
            s.AddSingleton<IParserConverter>(_parser);
            s.AddSingleton<IParserBuild>(new FixedBuild("sha256:" + _tag));
            s.AddHttpClient(EmbeddingClient.HttpClientName).SetHandlerLifetime(Timeout.InfiniteTimeSpan).AddHttpMessageHandler(() => _refuse.Handler());
            s.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
        });
    }

    private byte[] Pdf(string name) => Named(name, Encoding.ASCII.GetBytes($"%PDF-1.7\n% {name} {_tag}\n%%EOF\n"));

    private byte[] Named(string name, byte[] bytes)
    {
        _names[Convert.ToHexStringLower(SHA256.HashData(bytes))] = name;
        return bytes;
    }

    private byte[] HashOf(string name) => SHA256.HashData(Named(name, Encoding.UTF8.GetBytes(name + _tag)));

    private string Hex(string name) => name == "again" ? _names.Single(n => n.Value == name).Key : Convert.ToHexStringLower(HashOf(name));
}
