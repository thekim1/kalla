---
id: K-39
status: done
order: 730
waits-on: []
area: worker
wave: "Triage proposals (user, 2026-12-13)"
---

# K-39 A stale execution's failure-count reset and abandon write nothing (#1519) (#1533)

- **Do:** engine §7.5 (user, 2026-12-14):
  - **The failure count's reset is lease-guarded.** It sits in `EngineStore`'s `UpdateSql` (`:153`, used by
    `UpsertFetchedAsync`) and `SeenSql` (`:177`, used by `SeenAsync`); their only caller is
    `DocumentIngest.HandleAsync`, for every kind of fetch job. Each statement gets `EXISTS (SELECT 1 FROM content."Jobs"
    WHERE "Id" = $job AND "State" = 'running' AND "LeaseOwner" = $owner AND "LeaseNumber" = $lease)`, from the
    `LeasedJob` the fetch case carries. An `UpdateSql` that returns no row is a lost lease (`LockSql` holds the row):
    the caller stops as on one (today `Read(reader)` at `:279` would throw). `SeenSql` also skips a deleted document, so
    a zero count there is told apart by reading the job's lease. The insert stays unguarded.
  - **A crawl's abandon commits in the fence.** At `CrawlSourceRunner.cs:376`, when a fetch's attempts run out, the
    claim's end and a seed's failure go into `ingest.FailedAsync`'s fenced commit as a `FrontierCompletion`
    (`KeepFacts`, `SeedFailed` when `row.Depth == 0 && !row.RemovalCheck`, as at `:348`), as `GiveUpAsync` already does
    (`:343-351`), in place of `traversal.AbandonAsync`; `FrontierCompletion.KeepFacts`'s comment
    (`EngineStore.cs:88-91`, "no request was made") is widened for this caller. `NotReachedAsync`'s other callers
    (robots unreachable, a challenge, a blocked or paused host) stay as §7.5 accepts them.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`EngineStore`, `DocumentIngest`, `CrawlSourceRunner`),
  `src/Kalla.Worker.Connectors/Connectors/Crawl/**` (if `AbandonAsync` goes), `tests/Kalla.Worker.Tests/**` (including
  `DocumentPurgeTests`'s direct call, and the crawl fakes in `CrawlTestKit`).
- **Done when:** with a job reclaimed from a live instance (`FailureCountLeaseTests.ReclaimFetchAsync`), tests show:
  - the stale execution's successful fetch leaves `ConsecutiveFailures` as the current execution set it;
  - its abandon writes nothing: for a seed (depth 0), the claim stays released and `SeedsFailed` unchanged; for a
    page below depth 0, the current execution records the failure, so the page keeps its `failedInRun` protection.

  The current execution's writes behave as today. The changed classes pass 10 repeats. Closes #1519.
- **Waits on:** nothing (K-30 and K-37 are merged).
- **Read:** #1519 with its comment; engine §7.5; K-30's pull request #1516 and K-37's #1521.
