using System.Security.Cryptography;
using System.Text;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.CommandJobs;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A failed seed counts in <c>CrawlRuns.SeedsFailed</c> only in the commit that ends its claim (connectors design §5.4,
/// §6.2; #1535). The callers decide <see cref="FrontierCompletion.SeedFailed"/> from a claim they read outside the commit, so
/// another job (the releaser's give-up) may end the claim in between: <see cref="EngineCommit.CompleteFrontierAsync"/> locks
/// and reads the run's claim first and counts the seed only while it is still open. Both completions, with a response's facts
/// and with the facts kept, are driven directly against the database.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class SeedFailedCountTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    // The frontier is shared and outlives a test: a URL of the test's own.
    private readonly string _url = $"https://www.example.org/{Guid.NewGuid():N}";

    private SourceSeed _seed = null!;
    private Guid _run;

    private byte[] UrlHash => SHA256.HashData(Encoding.UTF8.GetBytes(_url));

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
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State", "NextFetchAt", "LeaseRunId")
            VALUES ($1, $2, $3, 'www.example.org', 'released', now() + interval '5 minutes', $4)
            """, _seed.Classification, UrlHash, _url, _run);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "State", "ClaimedAt")
            VALUES ($1, $2, $3, $4, 0, false, false, false, 'released', now())
            """, _seed.Classification, UrlHash, _seed.SourceId, _run);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_seed_whose_claim_another_job_already_ended_is_not_counted(bool keepFacts)
    {
        // The releaser's give-up job ended the claim after this job read it as released.
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."CrawlClaims" SET "State" = 'idle' WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3
            """, _seed.Classification, _seed.SourceId, UrlHash);

        await CompleteAsync(keepFacts);

        (await SeedsFailedAsync()).ShouldBe(0, "the job that ended the claim counted the seed, not this one");
        (await ClaimStateAsync()).ShouldBe("idle");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_seed_counts_once_in_the_commit_that_ends_its_claim_and_not_in_a_later_one(bool keepFacts)
    {
        await CompleteAsync(keepFacts);

        (await SeedsFailedAsync()).ShouldBe(1);
        (await ClaimStateAsync()).ShouldBe("idle");

        // A second commit for the same claim (another job that read it as open before the first committed) finds it ended.
        await CompleteAsync(keepFacts);

        (await SeedsFailedAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_commit_that_waits_for_another_jobs_open_commit_of_the_claim_counts_nothing()
    {
        await using var first = await EngineCommit.BeginAsync(database.Database(RagDatabase.Worker), Ct);
        await first.CompleteFrontierAsync(Completion(keepFacts: true), Ct);

        // The second job read the claim as released too; its commit waits on the first's locks, which every commit takes before
        // the claim (the crawl run's row for a failed seed, then the URL's frontier row; #1545).
        var second = CompleteAsync(keepFacts: true);
        await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM pg_stat_activity
            WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%FOR UPDATE%'
            """) == 1);
        second.IsCompleted.ShouldBeFalse();

        await first.CommitAsync(Ct);
        await second;

        (await SeedsFailedAsync()).ShouldBe(1, "only the first commit ended the claim");
        (await ClaimStateAsync()).ShouldBe("idle");
    }

    private FrontierCompletion Completion(bool keepFacts) =>
        new(_seed.SourceId, _seed.Classification, UrlHash, _run, DateTimeOffset.UtcNow, keepFacts ? null : (short)500, null, null, null)
        {
            KeepFacts = keepFacts,
            SeedFailed = true,
        };

    private async Task CompleteAsync(bool keepFacts)
    {
        await using var commit = await EngineCommit.BeginAsync(database.Database(RagDatabase.Worker), Ct);
        await commit.CompleteFrontierAsync(Completion(keepFacts), Ct);
        await commit.CommitAsync(Ct);
    }

    private Task<int> SeedsFailedAsync() =>
        Sql.ScalarAsync<int>(database.Connection(null), """SELECT "SeedsFailed" FROM content."CrawlRuns" WHERE "RunId" = $1""", _run);

    private Task<string> ClaimStateAsync() =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT "State" FROM content."CrawlClaims" WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3
            """, _seed.Classification, _seed.SourceId, UrlHash);
}
