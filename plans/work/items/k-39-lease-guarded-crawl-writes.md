---
id: K-39
status: ready
order: 730
waits-on: []
area: worker
wave: "Triage proposals (user, 2026-12-13)"
---

# K-39 A stale execution's crawl writes outside the commit check its lease (#1519)

- **Do:** engine §7.5 (user, 2026-12-14): three writes a crawl job makes on its own connection, outside the fenced
  terminal commit, carry the job's lease in the same statement (`LeaseOwner` and `LeaseNumber`, as `HoldJobSql` and
  `LeaseHeldSql` read them since K-30), so a reclaimed stale execution writes nothing:
  - the failure count's reset when a fetch sees the page: `EngineStore.UpsertFetchedAsync` (`:153`) and
    `EngineStore.SeenAsync` (`:177`);
  - the abandon path when a fetch's attempts run out (`CrawlSourceRunner.cs:376` → `CrawlTraversal.AbandonAsync` →
    `NotReachedAsync`): the claim's completion and the run's seed failure.

  The job's lease (`JobLeaseId` and its owner) reaches those calls from the leased job. A guarded write that finds
  the lease gone does nothing and says so to its caller, which stops as on a lost lease.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**`, `src/Kalla.Worker.Connectors/Connectors/Crawl/**`,
  `src/Kalla.Worker.Connectors/Connectors/Persistence/**` (the crawl store's statements), `tests/Kalla.Worker.Tests/**`.
- **Done when:** with a job reclaimed from a live instance (K-30's test set-up), tests show that the stale execution's:
  - successful fetch leaves `ConsecutiveFailures` as the current execution set it;
  - abandon leaves the claim released and `SeedsFailed` unchanged, so the current execution records the failure and
    the page keeps its `failedInRun` protection.

  The current execution's writes behave as today. The changed classes pass 10 repeats. Closes #1519.
- **Waits on:** nothing (K-30 and K-37 are merged).
- **Read:** #1519 with its comment; engine §7.5; K-30's pull request #1516 and K-37's #1521.
