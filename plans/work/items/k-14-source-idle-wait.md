---
id: K-14
status: ready
order: 70
waits-on: []
area: worker
wave: "Flaky tests (user, 2026-12-06)"
---

# K-14 One wait for a source's work: every job, claim and run of the source (#1417)

- **Do:** one helper in `tests/Kalla.Worker.Tests/Engine/EngineTestKit.cs`, `WaitForSourceIdleAsync(database, seed,
  timeout)`, that returns when the source has no queued or running job of any class whose payload names it
  (`sourceId`: `sync`, `fetch`, preview and the rest), no running run, and no claim of an open run still
  `pending` or `released` (`content."CrawlClaims"`, A-50), read in one statement; and stays so for two polls in a
  row, so a job enqueued by the last one finishing is seen. On timeout it throws with what is still open (the jobs by
  class and state, the runs, the claims), as `WaitForNoSyncAsync` does today. `SiteProfileLearningTests` uses it
  instead of `WaitForNoSyncAsync` (removed); every other test that waits for "the source is done" by its own query
  moves to it (a test that waits for one job or one run keeps `WaitForRunAsync` and the like).
- **Paths:** `tests/Kalla.Worker.Tests/Engine/EngineTestKit.cs`, `tests/Kalla.Worker.Tests/Preview/**`, the
  `tests/Kalla.Worker.Tests/**` classes that move to the helper.
- **Done when:** `SiteProfileLearningTests` fails at least once in 20 repeats of the class on `main` and passes 20
  of 20 with the helper (both runs named in the pull request, `verify-local.sh --repeat 20 --class …`); a negative
  proof: the helper without the `fetch` jobs fails the same way again; the tests it touches pass 10 repeats. Closes
  #1417.
- **Waits on:** nothing (`--repeat` comes with K-13; before it lands, a loop over the test executable with `-class`
  does the same).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 1; #1417; connectors design §6.2 (claims);
  `FetchPayload` (`src/Kalla.Pipelines/Jobs/JobPayloads.cs`).
