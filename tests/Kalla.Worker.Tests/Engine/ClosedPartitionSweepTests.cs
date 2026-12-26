using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.CommandJobs;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// What removes raw content, claims and frontier rows, when some are in a closed source's own part (data-model §8, §9; engine design §15): each
/// step looks at one part and takes nothing that the other part, or another closed source's, still uses; and a fetch that began before its
/// source was marked closed stores nothing.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class ClosedPartitionSweepTests(RagDatabaseFixture database) : EngineTest(database.ResetAsync)
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task The_listing_and_the_purge_ask_for_a_file_in_the_part_it_is_in()
    {
        var open = await SeedAsync(closed: false);
        var (one, two) = (await SeedAsync(closed: true), await SeedAsync(closed: true));
        // One content in three parts, used in two; and what only one part has.
        await DocumentAsync(open, "same", partitioned: false);
        await DocumentAsync(one, "same", partitioned: true);
        await DocumentAsync(open, "open", partitioned: false);
        await SetAsync(await DocumentAsync(one, "now", partitioned: true), "earlier");
        await DocumentAsync(two, "before-the-mark", partitioned: false);
        await PageAsync(one, "noindex");
        var gone = Guid.NewGuid(); // a source whose row is gone
        string?[] parts = [null, $"{one.SourceId:D}", $"{two.SourceId:D}", $"{gone:D}"];
        foreach (var part in parts)
        {
            foreach (var name in new[] { "same", "open", "now", "earlier", "before-the-mark", "noindex" })
            {
                await StoreAsync(Key(part, name));
                await StoreAsync(Key(part, name) + ".links.json.gz");
            }
        }

        await new UnusedRaw(Worker, Blobs(), TimeProvider.System, NullLogger<UnusedRaw>.Instance).OfLevelAsync(Classification.Internal, Ct);
        string[] used = [Key(null, "same"), Key(null, "open"), Key(null, "before-the-mark"), Key(parts[1], "same"), Key(parts[1], "now"), Key(parts[1], "earlier"), Key(parts[1], "noindex")];
        (await WaitingAsync()).ShouldBe([.. parts.SelectMany(p => new[] { "same", "open", "now", "earlier", "before-the-mark", "noindex" }.Select(n => Key(p, n))).Except(used)
            .SelectMany(k => new[] { k, k + ".links.json.gz" })], ignoreOrder: true);

        // Everything is tombstoned, as by a writer that can't know who else uses a file: the purge asks, and keeps what is used in its part.
        await SourceLevels.TombstoneAsync(Worker, [.. parts.SelectMany(p => new[] { "same", "open", "now", "earlier", "before-the-mark" }.Select(n => Key(p, n)))], "test",
            DateTimeOffset.UtcNow, Ct);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '50 days'""");
        await new BlobPurgeSweep(Worker, Blobs(), new EngineSettings(Worker, TimeProvider.System, NullLogger<EngineSettings>.Instance), NullLogger<BlobPurgeSweep>.Instance).RunAsync(Ct);
        ClosedPartitionKit.Files(BlobRoot).ShouldBe([.. used.SelectMany(k => new[] { k, k + ".links.json.gz" })], ignoreOrder: true);
        (await WaitingAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_purged_document_leaves_the_files_of_its_own_part_and_no_others()
    {
        var closed = await SeedAsync(closed: true);
        var other = await SeedAsync(closed: true);
        var purged = await DocumentAsync(closed, "same", partitioned: true);
        await DocumentAsync(other, "same", partitioned: true);
        var twin = await DocumentAsync(closed, "twin", partitioned: true, "a");
        await DocumentAsync(closed, "twin", partitioned: true, "b");
        var early = await DocumentAsync(closed, "early", partitioned: false);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Documents" SET "DeletedAt" = now() - interval '15 days', "PurgeAfter" = now() - interval '1 day' WHERE "Id" = ANY($1)
            """, (object)new[] { purged, twin, early });

        await new DocumentPurge(Worker, database.Queue(RagDatabase.Worker), TimeProvider.System).RunAsync(Ct);

        // At every level where no other document has the content, since what a source stored before its level was raised is found by that alone.
        (await WaitingAsync()).ShouldBe([.. Classification.All.SelectMany(l => new RawPlace(l, closed.SourceId).Keys(HashOf("same")).Concat(new RawPlace(l, null).Keys(HashOf("early")))),
            .. new[] { Classification.Public, Classification.Sensitive }.SelectMany(l => new RawPlace(l, closed.SourceId).Keys(HashOf("twin")))], ignoreOrder: true);
    }

    [Fact]
    public async Task Claims_go_from_the_shared_part_with_the_pages_and_from_a_deleted_closed_sources_own_part_at_once()
    {
        var open = await SeedAsync(closed: false);
        var closed = await SeedAsync(closed: true);
        var deleted = await SeedAsync(closed: true);
        var deletedOpen = await SeedAsync(closed: false);
        var moved = await DocumentAsync(closed, "moved", partitioned: false, "moved");
        await DocumentAsync(closed, "stays", partitioned: false, "stays");
        foreach (var name in new[] { "moved", "stays" })
        {
            await ClaimAsync(open, name, partitioned: false);
            await ClaimAsync(closed, name, partitioned: false);
        }

        await ClaimAsync(closed, "moved", partitioned: true);
        await ClaimAsync(deleted, "moved", partitioned: true);
        await ClaimAsync(deletedOpen, "moved", partitioned: false);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = ANY($1)""", (object)new[] { deleted.SourceId, deletedOpen.SourceId });
        // One whose source's row is gone already, and one that a run of its source is still at.
        var gone = deleted with { SourceId = Guid.NewGuid() };
        await ClaimAsync(gone, "moved", partitioned: true);
        await ClaimAsync(deleted, "running", partitioned: true, await CommandSeeds.RunAsync(database, deleted, RunStates.Running, DateTimeOffset.UtcNow));
        var sweep = new LeftLevelSweep(Worker, Blobs(), TimeProvider.System);

        // A page that is still in the shared part keeps its claim there: how deep it lies is known from nowhere else.
        (await sweep.ClaimsAsync(closed.SourceId, Ct)).ShouldBe(0);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "Partitioned" = true WHERE "Id" = $1""", moved);
        (await sweep.ClaimsAsync(closed.SourceId, Ct)).ShouldBe(1);
        await sweep.ClaimsAsync(null, Ct);

        (await ClaimsAsync(open, closed, deleted, deletedOpen, gone)).ShouldBe([
            (open.SourceId, "moved", false), (open.SourceId, "stays", false), (closed.SourceId, "stays", false), (closed.SourceId, "moved", true), (deleted.SourceId, "running", true),
            (deletedOpen.SourceId, "moved", false),
        ], ignoreOrder: true);
        (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."CrawlFrontier" WHERE "Url" LIKE $1""", Url("") + "%"))
            .ShouldBe(4, "the shared rows of both pages, the closed source's own, and the one a run is at");
    }

    [Fact]
    public async Task What_was_fetched_as_an_open_sources_is_refused_when_the_source_is_closed_and_an_attachment_stays_with_its_email()
    {
        var seed = await SeedAsync(closed: false);
        var run = await CommandSeeds.RunAsync(database, seed, RunStates.Running, DateTimeOffset.UtcNow);
        var store = new DocumentStore(Worker);
        FetchedDocument Page(bool partitioned) => new(seed.SourceId, Classification.Internal, IdentityKinds.Url, Url("page"), HashOf("page"), 1, null, null, null) { Partitioned = partitioned };
        var now = DateTimeOffset.UtcNow;
        var first = (await store.UpsertFetchedAsync(Page(false), run, await LeasedFetchAsync(seed), now, Ct)).ShouldNotBeNull().Document;
        (first.Partitioned, first.Raw).ShouldBe((false, new RawPlace(Classification.Internal, null)));

        await ClosedKit.MarkAsync(database, seed);
        await Should.ThrowAsync<SourceReclassifiedException>(async () => await store.UpsertFetchedAsync(Page(false), run, await LeasedFetchAsync(seed), now, Ct));
        (await store.GetAsync(first.Id, Ct))!.CurrentExecutionId.ShouldBe(first.CurrentExecutionId, "nothing is written");

        // Fetched again as the closed source's: new content, though the bytes are the same, and the shared copy waits for the purge.
        var moved = (await store.UpsertFetchedAsync(Page(true), run, await LeasedFetchAsync(seed), now, Ct)).ShouldNotBeNull();
        (moved.ContentChanged, moved.Document.Raw).ShouldBe((true, new RawPlace(Classification.Internal, seed.SourceId)));
        (await WaitingAsync()).ShouldBe(new RawPlace(Classification.Internal, null).Keys(HashOf("page")), ignoreOrder: true);
        (await store.UpsertFetchedAsync(Page(true), run, await LeasedFetchAsync(seed), now, Ct))!.ContentChanged.ShouldBeFalse();

        // An attachment read where its e-mail was, and the e-mail has moved meanwhile: nothing is written, and its e-mail has it fetched again.
        var identity = Url("page") + "#att/1";
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion", "ParentDocumentId", "AttachmentOrdinal",
                                            "Depth", "FirstSeenAt", "LastSeenAt")
            VALUES (gen_random_uuid(), $1, 'internal', 'attachment', $2, sha256(convert_to($2, 'UTF8')), 1, $3, 1, 1, now(), now())
            """, seed.SourceId, identity, first.Id);
        FetchedDocument Part(bool partitioned) => new(seed.SourceId, Classification.Internal, IdentityKinds.Attachment, identity, HashOf("part"), 1, null, "a.pdf", null) { Partitioned = partitioned };
        (await store.UpsertFetchedAsync(Part(false), run, await LeasedFetchAsync(seed), now, Ct)).ShouldBeNull();
        (await store.UpsertFetchedAsync(Part(true), run, await LeasedFetchAsync(seed), now, Ct)).ShouldNotBeNull().Document.Raw.Partition.ShouldBe(seed.SourceId);
    }

    [Fact]
    public async Task A_closed_source_at_a_higher_level_leaves_its_own_part_at_the_one_it_had()
    {
        var seed = await SeedAsync(closed: true);
        await DocumentAsync(seed, "page", partitioned: true);
        await ClaimAsync(seed, "page", partitioned: true);
        await ClaimAsync(seed, "gone", partitioned: true);
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """UPDATE config."Sources" SET "Classification" = 'sensitive' WHERE "Id" = $1""", seed.SourceId);
        var sweep = new LeftLevelSweep(Worker, Blobs(), TimeProvider.System);
        (await sweep.ClaimsAsync(seed.SourceId, Ct)).ShouldBe(1, "the page that is still there keeps its claim");

        var run = await CommandSeeds.RunAsync(database, seed, RunStates.Running, DateTimeOffset.UtcNow);
        var fetched = new FetchedDocument(seed.SourceId, Classification.Sensitive, IdentityKinds.Url, Url("page"), HashOf("page"), 1, null, null, null) { Partitioned = true };
        var moved = (await new DocumentStore(Worker).UpsertFetchedAsync(fetched, run, await LeasedFetchAsync(seed), DateTimeOffset.UtcNow, Ct)).ShouldNotBeNull();

        (moved.ContentChanged, moved.Document.Raw).ShouldBe((true, new RawPlace(Classification.Sensitive, seed.SourceId)));
        (await WaitingAsync()).ShouldBe(new RawPlace(Classification.Internal, seed.SourceId).Keys(HashOf("page")), ignoreOrder: true);
        (await sweep.ClaimsAsync(seed.SourceId, Ct)).ShouldBe(1);
        (await ClaimsAsync(seed)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_page_parsed_for_a_closed_source_goes_when_that_source_has_the_content_no_more_whoever_else_has_it()
    {
        var open = await SeedAsync(closed: false);
        var (one, two) = (await SeedAsync(closed: true), await SeedAsync(closed: true));
        await DocumentAsync(open, "same", partitioned: false);
        await DocumentAsync(two, "same", partitioned: true);
        // What the first closed source has itself: a document that can still be brought back, a set that is kept for a rollback, and one from before the mark.
        var deleted = await DocumentAsync(one, "deleted", partitioned: true);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "DeletedAt" = now(), "PurgeAfter" = now() + interval '14 days' WHERE "Id" = $1""", deleted);
        await SetAsync(await DocumentAsync(one, "now", partitioned: true), "earlier");
        await DocumentAsync(one, "before-the-mark", partitioned: false);

        await OutputAsync("detect", "same", "detected", null);
        await OutputAsync("parse", "same", "open text", null);
        await OutputAsync("parse", "same", "text of two", two);
        await OutputAsync("parse", "same", "text of one", one);
        await OutputAsync("parse", "deleted", "deleted text", one);
        await OutputAsync("parse", "earlier", "earlier text", one);
        await OutputAsync("detect", "before-the-mark", "detected", null);
        await OutputAsync("parse", "before-the-mark", "old text", one); // the document's own parse is the shared one
        await OutputAsync("parse", "deleted", "deleted text", one, Classification.Sensitive); // the document is at another level
        // The later stages go by the text: the first source's go with it, but for a text that another parse gave too.
        await OutputAsync("clean", "text of one", "clean one", null);
        await OutputAsync("chunk", "clean one", "chunks of one", null);
        await OutputAsync("personal-data", "chunks of one", "checked one", null);
        await OutputAsync("clean", "text of two", "clean two", null);
        await OutputAsync("parse", "gone", "open text", one);
        await OutputAsync("clean", "open text", "clean open", null);

        await new LeftLevelSweep(Worker, Blobs(), TimeProvider.System).RunAsync(Ct);

        string[] gone = ["parse internal text of one", "parse internal old text", "parse sensitive deleted text", "parse internal open text by one", "clean internal clean one", "chunk internal chunks of one",
            "personal-data internal checked one"];
        (await OutputsAsync(rows: false)).ShouldBe(gone, ignoreOrder: true);
        (await OutputsAsync(rows: true)).ShouldBe(["detect internal detected", "detect internal detected", "parse internal open text", "parse internal text of two", "parse internal deleted text", "parse internal earlier text",
            "clean internal clean two", "clean internal clean open"], ignoreOrder: true);
        (await new LeftLevelSweep(Worker, Blobs(), TimeProvider.System).RunAsync(Ct)).Outputs.ShouldBe(0);

        // The blob path names the output in words, so that a failure can be read.
        Task OutputAsync(string stage, string input, string output, SourceSeed? partition, string level = Classification.Internal) => Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."NodeOutputs" ("CacheKey", "Classification", "NodeType", "NodeVersion", "ParamsHash", "InputHash", "OutputHash", "BlobPath", "IsParseOutput", "CreatedAt", "LastUsedAt", "Partition")
            VALUES ($1, $2, $3, 1, $1, $4, $5, $6, $3 = 'parse', now(), now(), $7)
            """, HashOf($"key {stage} {input} {output} {partition?.SourceId} {level}"), level, stage, HashOf(input), HashOf(output),
            $"{_tag}/{stage} {level} {output}{(input == "gone" ? " by one" : "")}", (object?)partition?.SourceId ?? DBNull.Value);

        async Task<IEnumerable<string>> OutputsAsync(bool rows) => (await Sql.ScalarAsync<string[]>(database.Connection(null), rows
            ? """SELECT coalesce(array_agg("BlobPath"), '{}') FROM content."NodeOutputs" WHERE starts_with("BlobPath", $1)"""
            : """SELECT coalesce(array_agg("Key"), '{}') FROM content."BlobTombstones" WHERE starts_with("Key", $1)""", _tag)).Select(p => p[(_tag.Length + 1)..]);
    }

    private Infrastructure.Jobs.JobDatabase Worker => database.Database(RagDatabase.Worker);

    private async Task<SourceSeed> SeedAsync(bool closed)
    {
        var seed = await EngineKit.SeedUrlListAsync(database, [new Uri(Url("start"))]);
        await EngineKit.PauseAsync(database, seed);
        if (closed)
        {
            await ClosedKit.MarkAsync(database, seed);
        }

        return seed;
    }

    private async Task<LeasedJob> LeasedFetchAsync(SourceSeed seed)
    {
        var queue = database.Queue(RagDatabase.Worker);
        await queue.EnqueueAsync([new JobRequest(JobClasses.Fetch, seed.DepartmentId, seed.Classification, "{}")], null, Ct);
        return (await queue.DequeueAsync(new DequeueRequest(JobClasses.Fetch, seed.DepartmentId, Guid.NewGuid(), TimeSpan.FromMinutes(5)), Ct)).ShouldNotBeNull();
    }

    private async Task<Guid> DocumentAsync(SourceSeed seed, string content, bool partitioned, string? page = null)
    {
        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "Partitioned",
                                            "FirstSeenAt", "LastSeenAt")
            VALUES ($1, $2, 'internal', 'url', $3, sha256(convert_to($3, 'UTF8')), $4, 1, $5, now(), now())
            """, id, seed.SourceId, Url(page ?? content), HashOf(content), partitioned);
        return id;
    }

    private Task SetAsync(Guid document, string content) => Sql.ExecuteAsync(database.Connection(null), """
        INSERT INTO content."ChunkSets" ("Id", "DocumentId", "Classification", "CollectionId", "PipelineVersionId", "EmbeddingProfileId", "ContentHash", "InputHash", "State", "PiiFlagged", "ChunkCount",
                                        "SupersededAt")
        VALUES (gen_random_uuid(), $1, 'internal', gen_random_uuid(), gen_random_uuid(), $2, $3, $3, 'superseded', false, 1, now())
        """, document, EngineKit.ProfileId, HashOf(content));

    /// <summary>A page the closed source has claimed in its own part, with its last response, and no document.</summary>
    private async Task PageAsync(SourceSeed seed, string content)
    {
        await ClaimAsync(seed, content, partitioned: true);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."CrawlFrontier" SET "ContentHash" = $2 WHERE "UrlHash" = decode($1, 'hex')""",
            FrontierKey.Of(seed.SourceId, Url(content)), HashOf(content));
    }

    private async Task ClaimAsync(SourceSeed seed, string page, bool partitioned, Guid? run = null)
    {
        var key = FrontierKey.Of(partitioned ? seed.SourceId : null, Url(page));
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State") VALUES ('internal', decode($1, 'hex'), $2, 'site.test', 'idle') ON CONFLICT DO NOTHING
            """, key, Url(page));
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlClaims" ("Classification", "SourceId", "UrlHash", "State", "Depth", "Leaf", "RunId") VALUES ('internal', $1, decode($2, 'hex'), 'idle', 0, false, $3)
            """, seed.SourceId, key, run ?? Guid.NewGuid());
    }

    private async Task<IReadOnlyList<(Guid, string, bool)>> ClaimsAsync(params SourceSeed[] seeds)
    {
        var claims = new List<(Guid, string, bool)>();
        foreach (var seed in seeds)
        {
            foreach (var claim in await Sql.ScalarAsync<string[]>(database.Connection(null), """
                SELECT coalesce(array_agg(f."Url" || ' ' || (c."UrlHash" <> sha256(convert_to(f."Url", 'UTF8')))::text), '{}')
                  FROM content."CrawlClaims" c JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash" WHERE c."SourceId" = $1
                """, seed.SourceId))
            {
                claims.Add((seed.SourceId, claim.Split(' ')[0][Url("").Length..], claim.EndsWith("true", StringComparison.Ordinal)));
            }
        }

        return claims;
    }

    /// <summary>The raw files of this test's contents that wait for the purge.</summary>
    private async Task<IReadOnlyList<string>> WaitingAsync()
    {
        var names = new[] { "same", "open", "now", "earlier", "before-the-mark", "noindex", "twin", "early", "page", "part" }.Select(n => Convert.ToHexStringLower(HashOf(n))).ToHashSet();
        return [.. (await Sql.ScalarAsync<string[]>(database.Connection(null), """SELECT coalesce(array_agg("Key"), '{}') FROM content."BlobTombstones" WHERE starts_with("Key", 'raw/')"""))
            .Where(k => names.Contains(k.Split('/')[^1][..64]))];
    }

    private string Url(string page) => $"https://site.test/{_tag}/{page}";

    private string Key(string? part, string name) => $"raw/internal/{(part is null ? "" : part + "/")}{Convert.ToHexStringLower(HashOf(name))}";

    private byte[] HashOf(string name) => SHA256.HashData(Encoding.UTF8.GetBytes(name + _tag));

    private Task<BlobWriteResult> StoreAsync(string key) => Blobs().PutAsync(new BlobKey(key), new MemoryStream([1]), 1, Ct);

    private FileSystemBlobStore Blobs() => new(Options.Create(new BlobStoreOptions { Root = BlobRoot.FullName }), TimeProvider.System);
}
