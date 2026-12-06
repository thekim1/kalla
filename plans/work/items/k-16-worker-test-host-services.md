---
id: K-16
status: waiting
order: 72
waits-on: [K-14]
area: worker
wave: "Flaky tests (user, 2026-12-06)"
---

# K-16 The worker's test hosts start only the dispatcher unless the test asks (#1399)

- **Do:** first find out which run #1399's seven embeddings belonged to (log the evaluation runs' ids and variants when
  `EvaluationUsageTests` fails, run the class under repeats with `Kalla.AdminApi.Tests` beside it). Then
  `WorkerHost.StartAsync` (`tests/Kalla.Worker.Tests/WorkerHost.cs`) and `EngineTestKit.StartWorkerAsync` /
  `EvalKit.StartWorkerAsync` start the job dispatcher, the worker's registration and heartbeat (the lease tests need
  them), and no scheduler, sweeper or periodic service of `WorkerExtensions.cs`, `EngineExtensions.cs`,
  `ConnectorExtensions.cs`, `EvaluationExtensions.cs` and `PreviewExtensions.cs` unless the test names it; the tests
  that check one (the reaper, the finalizer, the schedulers) ask for it. If the extra run was a job left by an earlier
  test, the database reset clears it instead, and the pull request says so.
- **Paths:** `tests/Kalla.Worker.Tests/**`.
- **Done when:** the cause of #1399 is named in the pull request with its evidence; `EvaluationUsageTests` passes 20 of
  20 under the load of #1399 (every backend project at once, or `--jobs` as K-13's measurement found it failing); a
  test checks that a default test worker runs no scheduler; the whole `Kalla.Worker.Tests` passes; the tests it touches
  pass 10 repeats. Closes #1399.
- **Waits on:** K-14 (both change `EngineTestKit.cs` and the waits in `tests/Kalla.Worker.Tests`; not its data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 2; #1399; engine design (`plans/ingestion-worker/design-engine.md`)
  on the dispatcher, the reaper and the maintenance service; `src/Kalla.Worker/Jobs/WorkerExtensions.cs`.
