using Kalla.Domain.Ports;
using Kalla.Worker.Jobs;
using Kalla.Worker.Engine;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A URL's fetch job serves every source's released claim of it (connectors design §6.2 step 4): its attempts are the first
/// claim's, and a later claim neither uses nor counts them.
/// </summary>
public sealed class SharedFetchAttemptsTests
{
    [Fact]
    public void A_later_claim_is_not_abandoned_when_the_first_has_spent_the_jobs_attempts()
    {
        var job = new LeasedJob(Guid.NewGuid(), "fetch", 0, null, null, "public", "fetch:public:ab", "{}", Attempts: 5, MaxAttempts: 5, Reclaims: 0,
            RunId: Guid.NewGuid(), LastError: null, EnqueuedAt: DateTimeOffset.UtcNow, LeaseUntil: DateTimeOffset.UtcNow.AddMinutes(5),
            LeaseOwner: Guid.NewGuid(), LeaseNumber: 1);

        var later = FetchJobHandler.LaterClaim(job);

        (later.Attempts < later.MaxAttempts).ShouldBeTrue("the abandon check (Attempts ≥ MaxAttempts) never fires for a later claim");
        (later with { Attempts = job.Attempts }).ShouldBe(job, "nothing else changes");
    }

    [Fact]
    public void A_later_claims_transient_answers_requeue_at_the_earliest_without_counting_an_attempt()
    {
        var slow = new JobResult.TransientError("crawl.host_paused", TimeSpan.FromMinutes(5));
        var soon = new JobResult.TransientError("politeness", TimeSpan.FromSeconds(2));

        FetchJobHandler.LaterRetry(null, slow).ShouldBe(slow with { CountsAttempt = false });
        FetchJobHandler.LaterRetry(FetchJobHandler.LaterRetry(null, slow), soon).ShouldBe(soon with { CountsAttempt = false });
        FetchJobHandler.LaterRetry(FetchJobHandler.LaterRetry(null, soon), slow).ShouldBe(soon with { CountsAttempt = false });
    }
}
