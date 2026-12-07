---
id: K-15
status: done
order: 70
waits-on: [K-13]
area: worker
wave: "Flaky tests (user, 2026-12-06)"
---

# K-15 The worker's test host: what ran after the wait, and only the services a test needs (#1417, #1399) (#1433)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 1.
  1. **Find out first.** The `SyncScheduler` and the `EvalScheduler` first fire only after `Worker:SchedulerSeconds`
     (a `PeriodicTimer`, 60 s by default; `SyncScheduler.cs:48`, `EvalScheduler.cs:56`), so the worker host's age when
     the extra work came is the first thing to log and check. Log, when `SiteProfileLearningTests` finds the extra page request, the job that made it (its
     class, run id, payload kind and who enqueued it: a scheduler, a follow-up, another job), and, when
     `EvaluationUsageTests` fails, the evaluation runs' ids and variants and the job that started the stray run. Repeat
     both classes until each has failed once with the log (`verify-local.sh --repeat 20 --class …`, with
     `--beside Kalla.AdminApi.Tests` for #1399's load), and put what the log says in the pull request.
  2. **Then fix by what it says.** The default test worker (`WorkerHost.StartAsync`, `EngineKit.StartWorkerAsync`,
     `EvalKit.StartWorkerAsync`) keeps what the tests rely on: the `JobDispatcher`, the `WorkerHeartbeat` and its
     registration, the `JobReaperService` (the lease tests), the `RunFinalizer` (every engine test that waits for a
     run), the config version monitor, the gateway context reader, the platform crawl settings source and
     `ShutdownDrain`. These go off unless a test names them: the `SyncScheduler`, the `EvalScheduler`, the
     `HnswCheckScheduler`, the `DriftSweepService`, the `PreviewBlobSweep`, the `KeywordStatisticsService` and the
     `MalwareScanOffNotice` (`ConnectorExtensions.cs:78`, when ClamAV is off) (the maintenance service is off already, `Worker:Maintenance = false`); check the registrations in
     `WorkerExtensions.cs`, `EngineExtensions.cs`, `ConnectorExtensions.cs`, `EvaluationExtensions.cs` and
     `PreviewExtensions.cs` for any added since. The tests of each (`CronScheduleTests`, `DriftSweepTests`,
     `HnswIndexHealthTests`, …) ask for theirs.
  3. **The wait helper only if the log calls for it:** if the extra work is a job without the run's id, or enqueued after
     the run ended, a helper in `EngineTestKit.cs` waits on it (every job whose payload names the source, its runs and
     its claims, quiet for two polls in a row) and replaces `WaitForNoSyncAsync`; if the cause was a background
     service, step 2 is the fix and no helper is added. Either way the pull request says which.
- **Paths:** `tests/Kalla.Worker.Tests/**`.
- **Done when:** the cause of each issue is named in the pull request with its log line; `SiteProfileLearningTests`
  fails at least once in 20 repeats on `main` (`--class` on a `main` worktree) and passes 20 of 20 with the fix;
  `EvaluationUsageTests` passes 20 of 20 with `--beside Kalla.AdminApi.Tests`; a test checks the default test worker's
  hosted services against the kept list; the whole `Kalla.Worker.Tests` passes; the classes it adds or changes pass
  10 repeats. If a flake doesn't fail within 40 repeats (with `--beside`), the change still goes in and the pull request says the failure was not reproduced. Closes #1417, #1399.
- **Waits on:** K-13 (its `--repeat`, `--class` and `--beside`; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 1; #1417, #1399; engine design (`plans/ingestion-worker/design-engine.md`) on the scheduler, the
  finalizer and the reaper; `src/Kalla.Worker.Engine/Engine/Runs.cs` (`IdleRunsSql`).
