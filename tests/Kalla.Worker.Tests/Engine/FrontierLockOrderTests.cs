using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.CommandJobs;
using Kalla.Worker.Tests.Connectors;
using Npgsql;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// Every transaction that writes a URL's claim and its shared frontier row takes the frontier row first (connectors design
/// §6.2; #1545). Admission and a redirect target's record upsert the frontier row, then the claim. The engine's terminal
/// commit and the store's completions used to take the claim first, so a commit of URL B and a redirect to B recorded at the
/// same time (two pages of one run, or a new run admitting B while the old one commits it) could each hold the row the
/// other waited for. Each test holds B's frontier row in a transaction of its own, as admission does, lets the completion
/// start and wait, and then writes the claim: with the frontier row first the completion holds nothing yet, so the claim
/// write goes through and the completion follows; with the claim first Postgres finds a deadlock and aborts one side.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class FrontierLockOrderTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    // The frontier is shared and outlives a test: a URL of the test's own.
    private readonly string _url = $"https://www.example.org/{Guid.NewGuid():N}";

    private SourceSeed _seed = null!;
    private Guid _run;

    private byte[] UrlHash => Convert.FromHexString(Admission().UrlHash);

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { _url } });
        _run = await CommandSeeds.RunAsync(database, _seed, RunStates.Running, DateTimeOffset.UtcNow);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlRuns" ("RunId", "Classification", "SourceId", "Admitted", "MaxPages", "MaxDepth", "LimitHit", "Seeds", "SeedsFailed", "Complete")
            VALUES ($1, $2, $3, 1, 100, 3, false, 1, 0, false)
            """, _run, _seed.Classification, _seed.SourceId);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State")
            VALUES ($1, $2, $3, 'www.example.org', 'pending')
            """, _seed.Classification, UrlHash, _url);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "State", "ClaimedAt")
            VALUES ($1, $2, $3, $4, 0, false, false, false, 'released', now())
            """, _seed.Classification, UrlHash, _seed.SourceId, _run);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task The_engines_commit_takes_the_frontier_row_before_the_claim(bool keepFacts, bool seedFailed)
    {
        var completion = new FrontierCompletion(_seed.SourceId, _seed.Classification, UrlHash, _run, DateTimeOffset.UtcNow,
            keepFacts ? null : (short)200, null, null, null)
        {
            KeepFacts = keepFacts,
            SeedFailed = seedFailed,
        };

        await AgainstAdmissionAsync(async () =>
        {
            await using var commit = await EngineCommit.BeginAsync(database.Database(RagDatabase.Worker), Ct);
            await commit.CompleteFrontierAsync(completion, Ct);
            await commit.CommitAsync(Ct);
        });

        (await ClaimStateAsync()).ShouldBe("idle");
        (await Sql.ScalarAsync<int>(database.Connection(null), """SELECT "SeedsFailed" FROM content."CrawlRuns" WHERE "RunId" = $1""", _run))
            .ShouldBe(seedFailed ? 1 : 0, "the commit that waited still ends the claim and counts its seed");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_stores_completion_takes_the_frontier_row_before_the_claim(bool withFacts)
    {
        var store = new PostgresCrawlStore(database.Database(RagDatabase.Worker), TimeProvider.System);
        var facts = withFacts ? new FrontierFacts(DateTimeOffset.UtcNow, 200, null, null, null, null) : null;

        await AgainstAdmissionAsync(() =>
            store.CompleteAsync(new CrawlRunKey(_seed.SourceId, _seed.Classification, _run, null), Convert.ToHexStringLower(UrlHash), facts, Ct));

        (await ClaimStateAsync()).ShouldBe("idle");
    }

    [Fact]
    public async Task A_listing_that_marks_a_url_listed_takes_its_frontier_row_before_the_claim()
    {
        // The claim is the source's earlier run's, served; the frontier's last response produced the source's live document. A new
        // run lists the URL with a sitemap lastmod, so the listing writes the claim and the frontier row's SitemapLastMod.
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."CrawlClaims" SET "State" = 'idle' WHERE "Classification" = $1 AND "UrlHash" = $2 AND "SourceId" = $3
            """, _seed.Classification, UrlHash, _seed.SourceId);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."CrawlFrontier" SET "State" = 'idle', "LastFetchedAt" = now(), "LastStatus" = 200, "ContentHash" = '\x01'
            WHERE "Classification" = $1 AND "UrlHash" = $2
            """, _seed.Classification, UrlHash);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash",
                                             "ContentHashVersion", "ConsecutiveFailures", "FirstSeenAt", "LastSeenAt")
            VALUES ($1, $2, $3, 'url', $4, $5, '\x01', 1, 0, now(), now())
            """, Guid.CreateVersion7(), _seed.SourceId, _seed.Classification, _url, UrlHash);
        var store = new PostgresCrawlStore(database.Database(RagDatabase.Worker), TimeProvider.System);
        var next = new CrawlRunKey(_seed.SourceId, _seed.Classification, Guid.CreateVersion7(), null);
        IReadOnlySet<string>? listed = null;

        // A commit of the URL holds its frontier row first and then writes the claim, as the engine's commit does.
        await AgainstAdmissionAsync(async () =>
            listed = await store.MarkListedAsync(next, [Admission() with { SitemapLastMod = DateTimeOffset.UtcNow.AddDays(-1) }], Ct));

        listed.ShouldNotBeNull().ShouldContain(Convert.ToHexStringLower(UrlHash));
    }

    private FrontierAdmission Admission() => new(_url, "www.example.org", 0, false);

    /// <summary>
    /// Runs <paramref name="complete"/> while a transaction of the test's own holds the URL's frontier row, as admission and a
    /// redirect target's record do; once the completion waits for a lock, that transaction writes the claim and commits.
    /// </summary>
    private async Task AgainstAdmissionAsync(Func<Task> complete)
    {
        await using var admission = new NpgsqlConnection(database.Connection(null));
        await admission.OpenAsync(Ct);
        await using var transaction = await admission.BeginTransactionAsync(Ct);
        await using (var frontier = new NpgsqlCommand("""
            SELECT 1 FROM content."CrawlFrontier" WHERE "Classification" = $1 AND "UrlHash" = $2 FOR UPDATE
            """, admission, transaction))
        {
            frontier.Parameters.Add(new NpgsqlParameter { Value = _seed.Classification });
            frontier.Parameters.Add(new NpgsqlParameter { Value = UrlHash });
            await frontier.ExecuteNonQueryAsync(Ct);
        }

        var completion = complete();
        await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'
            """) == 1);
        completion.IsCompleted.ShouldBeFalse();

        // The claim written after the frontier row, as admission's claims upsert and a redirect target's claim are.
        await using (var claim = new NpgsqlCommand("""
            UPDATE content."CrawlClaims" SET "ClaimedAt" = now() WHERE "Classification" = $1 AND "UrlHash" = $2 AND "SourceId" = $3
            """, admission, transaction))
        {
            claim.Parameters.Add(new NpgsqlParameter { Value = _seed.Classification });
            claim.Parameters.Add(new NpgsqlParameter { Value = UrlHash });
            claim.Parameters.Add(new NpgsqlParameter { Value = _seed.SourceId });
            (await claim.ExecuteNonQueryAsync(Ct)).ShouldBe(1);
        }

        await transaction.CommitAsync(Ct);
        await completion;
    }

    private Task<string> ClaimStateAsync() =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT "State" FROM content."CrawlClaims" WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3
            """, _seed.Classification, _seed.SourceId, UrlHash);
}
