---
id: K-30
status: waiting
order: 560
waits-on: [the engine design's lease-number lines]
area: worker
wave: "Issue triage (user, 2026-12-12)"
---

# K-30 A reclaimed job's first execution loses its lease: a lease number per job (#1434)

- **Do:** the reaper can take a running job back from an instance that is in fact alive (a late heartbeat, a stepping
  wall clock); that instance, or another, then runs it again while the first execution still works, both under the
  same job id and `LeaseOwner` (#1434). The user's choice (2026-12-13): **a lease number per job**. A counter column on
  the job that every dequeue and every reclaim raises; the dequeue returns it, and every statement that checks
  `LeaseOwner` checks it too: the heartbeat's renewal, complete, fail and release (`PostgresJobQueue`), and the two
  reads of a held lease (`HoldJobSql` in `EngineStore`, `LeaseHeldSql` in `ContentJobHandlers`), so a fenced fetch job
  stops claiming at once. An execution whose number is no longer the job's loses its lease at the next heartbeat (its
  cancellation fires) and its outcome is refused. `RunningJobs` is keyed by job id and lease number, so one
  execution's end never drops another's entry.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (a migration of its own: the column),
  `src/Kalla.Infrastructure/Jobs/**` (`PostgresJobQueue`, `JobReaper`), `src/Kalla.Domain/**` (`IJobQueue`,
  `LeasedJob`, `JobLease`, the job entity), `src/Kalla.Worker/Jobs/**` (the dispatcher, the heartbeat),
  `src/Kalla.Worker.Core/**` (`RunningJobs`), `src/Kalla.Worker.Engine/Engine/**` (the two lease reads),
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.IntegrationTests/**`.
- **Done when:** a test reclaims a running job from a live instance and shows that the first execution is cancelled at
  its next heartbeat, that its complete and fail are refused, that its next claim is refused before that heartbeat,
  and that the second execution finishes the job once, with its usage counted once; a test that a finished first
  execution does not remove the second's `RunningJobs` entry; the changed classes pass 10 repeats. Closes #1434.
- **Waits on:** the design's lines, written by a design branch: engine §7.5 (the fence statements) and §9.4 (the
  heartbeat and the reaper), data-model §4 (the jobs table and the dequeue). The item is set `ready` with them.
- **Read:** #1434 with its comment; engine design §9.4 and §7.5; data-model §4; K-15's pull request #1433.
