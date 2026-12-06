# Flaky tests: measure, then fix by cause

> **Status:** **decided, queued** (user, 2026-12-06: the strategy and the three answers under *Decided*). Filed by a
> design session from the twelve open flaky-test issues and `HANDOVER.md`'s note of 2026-12-06. The work is items
> [`K-13`](../work/items/k-13-repeat-tests.md) to [`K-19`](../work/items/k-19-upload-refusal-test.md). The code under
> *Causes* was read on `main` da3e3781; a fresh-context review's findings were checked in the code and folded in.

## The problem

Twelve issues name a test that fails now and then on a pull request that doesn't touch it: #1200, #1201, #1226,
#1273, #1288, #1297, #1323, #1340, #1398, #1399, #1409, #1417. Each failure costs a red pull request, a manual
`gh run rerun --failed` (a backend job takes several minutes, and the main handbook carries several paragraphs on
re-running and reading flakes), and a reviewer's doubt whether the red job is the change's. Locally the same tests fail
when `verify-local.sh` runs every backend project at once (#1398, #1399, seen while testing K-4), which on this machine
also presses WSL's memory: every project starts its own Postgres container.

What the issues have in common: most fail under load and pass alone (#1288, #1323, #1340, #1398, #1399, and #1226's
first test; its second failed alone once), and the ones understood fail because the test asks too early or measures the
wrong thing, not because the product is wrong (#1297, #1226). A re-run hides that; a retry in CI would hide it for good.

## Decided

The user, 2026-12-06 (in the main session; `HANDOVER.md`), the strategy:

- **Measure first.** A `--repeat N` mode for `scripts/ci/verify-local.sh`, and a `--jobs` knob for
  `scripts/ci/backend-tests.sh` so the projects can run one at a time (or a few) rather than all at once. About 20
  repeats per backend project; the failures recorded per test, in a result file under `plans/work/results/`.
- **Then fix by cause, in shared code:** one wait helper that waits on every job and claim of a source; background
  services off in test hosts unless a test asks for them; fake clocks where time decides.
- **One item per cause.**
- **New or changed tests pass 10 repeats before their pull request.**
- **No CI retry.** A flaky test is fixed, not retried.

The user, 2026-12-06, the three questions this proposal put (the recommended option each time):

- **Until its cause item lands, a test that fails on an unrelated pull request is re-run by hand** (the failed job), and
  the run is added to the test's issue. (Not chosen: `Category=Flaky` with the issue beside it; `Skip = "#issue"`;
  keeping it running and naming it as a known flake in the pull request.)
- **The measurement runs two test processes at a time (`--jobs 2`)**, and the result states the load. (Not chosen: one at
  a time; every project at once; one at a time beside a CPU-stress process.)
- **"The tests it touches pass 10 repeats" means the test classes the pull request adds or changes, 10 runs of each**
  (`verify-local.sh --repeat 10 --class <full name>`): a class's tests share its fixture and host. (Not chosen: the
  touched projects 10 times; the changed methods only; host, database and time-bound classes 10 times and unit tests
  once.)

**The wait helper follows the evidence.** The review showed that #1417, the issue the helper was meant for, is not a
wait that misses fetch jobs (below). K-15 builds the helper only if it finds work the existing waits can't see (a job
without the run's id, or work enqueued after the run ends); if the cause is a background service, turning it off is the
fix and no new helper is needed.

## Causes found

Each issue's test was read; how sure each grouping is stands beside it.

### 1. Work in the worker's test host that the test didn't start: K-15

The worker's test host (`tests/Kalla.Worker.Tests/WorkerHost.cs`, with `engine: true` for the engine tests) starts
every hosted service the worker registers but the maintenance service (`Worker:Maintenance = false` there). So beside
the dispatcher, the heartbeat, the reaper and the `RunFinalizer` that the tests rely on (`EngineKit.FinalizerSeconds` =
0.2), these run: the `SyncScheduler` (every `Worker:SchedulerSeconds` it enqueues a `sync` for each active source whose
cron is due and that has no running run), the `EvalScheduler`, the `HnswCheckScheduler`, the `DriftSweepService`, the
`PreviewBlobSweep`, the `KeywordStatisticsService` and, when ClamAV is off, the `MalwareScanOffNotice`
(`ConnectorExtensions.cs:78`). The two schedulers first fire only after `Worker:SchedulerSeconds` (a `PeriodicTimer`,
60 s by default; `SyncScheduler.cs:48`, `EvalScheduler.cs:56`), so the host's age when the extra work came is the first
thing to check.

- **#1417** `SiteProfileLearningTests` (two tests; 1 in 10 on `main`, 20 of 20 alone). **Not placed.** The issue's guess
  doesn't hold: every `fetch` job carries its run's id (`FetchTopUp.cs:99-103`), and the finalizer finishes a running run
  only when no queued or running job has that id and no claim of the run is out of `idle` (`IdleRunsSql`,
  `Runs.cs:277-290`), so `WaitForNoSyncAsync`'s count of running runs already covers fetches and claims. The extra page
  request comes from work that starts after the wait: a scheduled `sync` (`SyncScheduler`), a learning's follow-up, or a
  job without a run id. K-15 first logs what the extra request was (the job's class, run and who enqueued it), then fixes
  that.
- **#1399** `EvaluationUsageTests.A_retrieval_run_adds_its_query_embeddings_…` (seven query embeddings under one run id
  that is not the hybrid run's). **Possible:** the recorder is the test's own and on this worker's clients only, so the
  calls came from another evaluation run in the same worker: the `EvalScheduler`'s, or a job left from an earlier test of
  the collection. K-15 first checks which run it was.

The first draft had two items here (a source-idle wait for #1417; the worker host's services for #1399). They are one
now: both issues point at work running in the same host that the test didn't start, both fixes change `WorkerHost.cs`
and `EngineTestKit.cs`, and the second already had to wait for the first.

### 2. Background services in the admin API's test hosts: K-16

The admin API's test factories (`AdminDatabaseFixture.Factory()` in `AdminSessionTests.cs:34`, `SetupHosts.cs`, and the
direct `new WebApplicationFactory<Program>()` of `KeycloakSignInTests.cs:87`, `RealmAdditionsTests.cs:266`,
`OrganisationSyncTests.cs:49` and `GatewayModelSyncTests.cs:46`) start every hosted service of `AdminServices.cs`:
`SetupStartup`, the organisation sync, the gateway model sync, the assistant test runner, the skill gate runner, the
answer evaluation service, retention, the publish report linker, the drift monitor and the handbook sync; and from the
shared registrations the config version monitor, the gateway context reader and `ShutdownDrain`. Three tests take one out
by hand (`AdminSessionTests.cs:124`, `HandbookTests.cs:66`, `AdminAssistantTests.Handbook.cs:59`).

- **#1398** `HealthEndpointTests.Readiness_answers_ok` (503 under load). **Fairly sure:** the admin API's `/health/ready`
  holds `config`, `shutdown` and `organisation-sync` (`AdminServices.cs:33`), the last a background service's check;
  under load the organisation sync's first pass (or the config check) isn't done when the test asks. The test logs the
  health report's entries when it fails, so the check is named before the fix.
- **#1273** `AssistantTestPanelUsageTests.A_test_turn_writes_its_steps_under_admin_console_and_no_totals` (the fake served
  one short call more than the turn counted). **Two candidates, not told apart:** (a) a background service of the admin
  host (the assistant test runner, the answer evaluation service) made a call under a panel step name; (b) the turn's
  own query embedding timed out: `GatewayQueryEmbedder` gives an attempt 1.5 s (`QueryEmbeddingOptions.AttemptTimeout`,
  `GatewayQueryEmbedder.cs:21`) and doesn't retry a timeout (`:232-234`), so under load the fake served and recorded the
  call while the turn went on without counting it. The admin's embedder takes `new QueryEmbeddingOptions()`
  (`TestRetrievalEndpoints.cs:66`), so no configuration reaches its limit; if this is the cause, K-16 binds the
  `Retrieval` section there as `Kalla.Api` does (`Retrieval:AttemptTimeout`; a product fix). K-16 first checks whether the turn degraded and the extra record's
  run id, then fixes the cause it finds.

### 3. Time decides: K-17

- **#1297** `RedisRateLimitStoreTests.While_Redis_is_down_the_per_instance_limits_apply`. **Sure:** each call takes
  `DateTimeOffset.UtcNow` (`tests/Kalla.Tools.Tests/ExecutionUnitTests.cs:400-401`) and waits about 200 ms for Redis's
  timeout, so a minute boundary between them opens a new window; the class's other tests take `now` once.
- **#1226** `WritePathTests.Every_config_write_records_its_lock_wait_…` and `A_lock_held_longer_than_5_seconds_…`.
  **Sure for the first:** the test's `Stopwatch` stops after `RollbackAsync` returns
  (`tests/Kalla.AdminApi.Tests/WritePathTests.cs:259-262`), while the write stops waiting when the lock is released.
  **Not sure for the second** (2.85 s recorded against ≥ 5, once alone): either the wait recorded is another write's, or
  the busy write's wait starts late; K-17 tells them apart first.

### 4. Shared state between parallel tests: K-18

- **#1288** `FreshnessRulesTests.The_incomplete_runs_gauge_records_the_worst_source` (empty gauge snapshot). **Likely,
  not proven:** `ConnectorTestKit.Meters` (`ConnectorTestKit.cs:82`) is one static `IMeterFactory` for every connector
  test in the process; parallel tests create instruments and create and dispose `MetricCollector`s on the same meter.

### 5. A client that writes past the server's answer: K-19

- **#1323** `UploadEndpointsTests.On_Kestrel_the_file_request_takes_60_mb_…` (broken pipe). **Likely:** the test already
  sends the oversized body with `Expect: 100-continue` (`UploadEndpointsTests.cs:283, 306`), but its client
  (`KestrelHost.CreateClient()`, a `SocketsHttpHandler` with the default `Expect100ContinueTimeout` of 1 s) sends the body
  anyway when no answer comes within that second. Under load Kestrel's 413 comes later, the client is writing the body
  when the server closes, and the write fails.

### Not placed: K-14 reports on them

- **#1200** `FetchPathTests` (`An_https_page_redirecting_to_http_is_a_downgrade`; on 2026-12-06
  `Maps_responses_to_outcomes("/bomb")` → `Skipped { robots.disallow }`). The fixture's `robots.txt` disallows only
  `/private`, each test has its own site, ports and `RobotsCache` (not static), and the header timeout is 15 s; a
  `robots.disallow` on `/bomb` means the robots fetch came back unreachable, which nothing in the test explains.
- **#1201** `TariffTests` (an `ObjectDisposedException` on `IServiceProvider` instead of the start-up error, on a host
  that fails to start on purpose).
- **#1340** `GatewayClientTests.The_ceiling_is_the_credential_keys_residencies_…` (`OnPrem` when the first context read,
  `EnsureFirstReadAsync`, fails with an `HttpRequestException` on a host that is built, not started).
- **#1409** the parser image's `test_offline` (`worker_crashed` on `scanned.pdf`): likely the runner's memory. **Not
  measured:** the test runs inside `docker build --target test src/parser`, where no per-step memory limit matching the
  runner can be set. It stays open; a recurrence is re-run by hand and added to the issue, and a design session takes it
  if it recurs.

A design session writes the item for any of the first three once K-14's repeats give their cause.

## The items

| Item | What | Order | Area | Waits on | Closes |
|---|---|---|---|---|---|
| [K-13](../work/items/k-13-repeat-tests.md) | Repeat tests locally: `--repeat`, `--class`, `--projects`, `--beside`, `--jobs` | 66 | ci | nothing | none |
| [K-14](../work/items/k-14-flaky-measurement.md) | The measurement: 20 repeats of every backend project at `--jobs 2`; to-verify row 195 | 67 | ci | K-13 | none; reports on #1200, #1201, #1340 |
| [K-15](../work/items/k-15-worker-test-host.md) | The worker's test host: what ran after the wait; only the services a test needs | 70 | worker | K-13 | #1417, #1399 |
| [K-16](../work/items/k-16-admin-test-hosts.md) | The admin API's test hosts without background services | 71 | admin | K-13 | #1398, #1273 |
| [K-17](../work/items/k-17-time-in-tests.md) | Time decides: one `now`, bounds measured where the code measures | 72 | admin | K-13 | #1297, #1226 |
| [K-18](../work/items/k-18-connector-test-meters.md) | A meter factory per connector test | 73 | connectors | K-13 | #1288 |
| [K-19](../work/items/k-19-upload-refusal-test.md) | The oversized upload reads the server's 413 | 74 | admin | K-13 | #1323 |

K-13 comes first: every later pull request uses it. The cause items wait on K-13's commands (their done-whens use
`--repeat`, `--class` and `--beside`), **not** on K-14's data: each has its issue's evidence and shows its own failure
under repeats before and after. K-14 takes most of a working day of machine time and can run while they are built.

Every cause item's done-when has the same two lines: the classes it adds or changes pass 10 repeats
(`verify-local.sh --repeat 10 --class …`, named in the pull request), and the issues it closes. Where a done-when needs the
flake reproduced first and it doesn't fail within 40 repeats with `--beside`, the change still goes in and the pull
request says the failure was not reproduced. None of them changes a
protected path (`.github/stream-ownership.txt`: `scripts/ci/**` is free), so each goes on its `work/<id>-<slug>` branch.
The 10-repeat rule goes into `AGENTS.md` *Tests* and `plans/work/prompts/item.md` on a `design/…` branch once K-13 has
merged, as K-4's command did.
