---
id: K-30
status: ready
order: 560
waits-on: []
area: worker
wave: "Issue triage (user, 2026-12-12)"
---

# K-30 A reclaimed job's first execution loses its lease: a lease number per job (#1434)

- **Do:** the reaper can take a running job back from an instance that is in fact alive (a late heartbeat, a stepping
  wall clock); that instance, or another, then runs it again while the first execution still works, both under the same
  job id and `LeaseOwner` (#1434). The user's choice (2026-12-13): **a lease number per job**. A counter column on the
  job that every dequeue and every reclaim raises; the dequeue returns it, and the heartbeat's renewal, complete, fail
  and release statements check it beside `LeaseOwner`. An execution whose number is no longer the job's loses its lease
  at the next heartbeat (its cancellation fires) and its outcome is refused. `RunningJobs` is keyed by job id and lease
  number, so one execution's end never drops another's entry.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (a migration of its own: the column), `src/Kalla.Worker.Core/**`
  and `src/Kalla.Worker.Engine/**` (the job statements, `RunningJobs`, the dispatcher), `tests/Kalla.Worker.Tests/**`;
  the engine design's job statements and data-model's job table (written by a design branch first, or listed as design
  deviations: the statements are the design's own text).
- **Done when:** a test reclaims a running job from a live instance and shows that the first execution is cancelled at
  its next heartbeat, that its complete and fail are refused, and that the second execution finishes the job once, with
  its usage counted once; a test that a finished first execution does not remove the second's `RunningJobs` entry; the
  worker test host's instance timeout can go back from 10 s to 3 s without `SiteProfileLearningTests` failing in 20
  repeats under load; the changed classes pass 10 repeats. Closes #1434.
- **Waits on:** nothing.
- **Read:** #1434 with its comment; engine design §9.4 (leases, heartbeats, reaper, shutdown) and §7.5; data-model (the jobs
  table); K-15's pull request #1433.
