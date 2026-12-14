---
id: K-30
status: done
order: 560
waits-on: []
area: worker
wave: "Issue triage (user, 2026-12-12)"
---

# K-30 A reclaimed job's first execution loses its lease: a lease number per job (#1434) (#1516)

- **Do:** the reaper can take a running job back from an instance that is in fact alive (a late heartbeat, a stepping
  wall clock); another instance that takes it is already fenced by `LeaseOwner`, but the same instance can dequeue it
  again while the first execution still works, both under the same job id and `LeaseOwner` (#1434). The user's choice
  (2026-12-13): **a lease number per job**. An `integer` column `LeaseNumber` on the job that every dequeue and every
  reclaim raises; the dequeue returns it, and every statement that checks `LeaseOwner` checks it too: the heartbeat's
  renewal, complete, fail and release (`PostgresJobQueue`), and the two reads of a held lease (`HoldJobSql` in
  `EngineStore`, `LeaseHeldSql` in `ContentJobHandlers`), so a fenced fetch job stops claiming at once. An execution
  whose number is no longer the job's loses its lease at the next heartbeat (its cancellation fires) and its outcome is
  refused. `RunningJobs` and the dispatcher's map of running tasks (`JobDispatcher._jobs`, which a graceful stop waits
  on) are keyed by job id and lease number, so one execution's end never drops or replaces another's entry. The callers
  of `EngineCommit`'s lease members (`CompleteJobAsync`, `HoldJobAsync`) pass the leased job, not its id and owner, so
  the number travels with it.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (a migration of its own: the column),
  `src/Kalla.Infrastructure/Jobs/**` (`PostgresJobQueue`, `JobReaper`), `src/Kalla.Domain/**` (`IJobQueue`, `LeasedJob`,
  `JobLease`, the job entity), `src/Kalla.Worker/Jobs/**` (the dispatcher, the heartbeat), `src/Kalla.Worker.Core/**`
  (`RunningJobs`), `src/Kalla.Worker.Engine/Engine/**` (the two lease reads), `src/Kalla.Worker.Engine/Commands/**`,
  `src/Kalla.Worker.Engine/Engine/UrlListSource.cs` and the other callers of `EngineCommit`'s completion,
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.IntegrationTests/**`.
- **Also (#1505, user 2026-12-13):** a page's failure count (`DocumentStore.FailedAsync` from `DocumentIngest`, for
  crawls and URL lists, and from `UrlListSource.GiveUpAsync`) moves into the fenced terminal commit (`EngineCommit`), so
  a job that loses its lease or runs again does not count twice.
- **Done when:** a test reclaims a running job from a live instance and shows that the first execution is cancelled at
  its next heartbeat, that its complete and fail are refused, that its next claim is refused before that heartbeat, and
  that the second execution finishes the job once, with its usage counted once; a test that a finished first execution
  does not remove the second's `RunningJobs` entry or the dispatcher's task; a test that a page's failure counted by an
  execution whose terminal commit is refused leaves `ConsecutiveFailures` unchanged, and a rerun counts it once; the
  changed classes pass 10 repeats. Closes #1434.
- **Waits on:** nothing (the design's lines are in engine §7.5 and §9.4 and data-model §4.1 and §4.2).
- **Read:** #1434 with its comment; engine design §7.5 (*The lease number*) and §9.4; data-model §4.1 and §4.2;
  K-15's pull request #1433.
