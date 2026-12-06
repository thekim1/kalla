# Flaky tests: measure, then fix by cause

> **Status:** **strategy decided** (user, 2026-12-06, under *Decided*); three questions open under *Open questions*.
> Filed by a design session from the twelve open flaky-test issues and `HANDOVER.md`'s note of 2026-12-06. The work
> is items [`K-13`](../work/items/k-13-flaky-measurement.md) to [`K-19`](../work/items/k-19-upload-refusal-test.md).
> The test code under *Causes* was read on `main` da3e3781.

## The problem

Twelve issues name a test that fails now and then on a pull request that doesn't touch it: #1200, #1201, #1226,
#1273, #1288, #1297, #1323, #1340, #1398, #1399, #1409, #1417. Each failure costs a red pull request, a manual
`gh run rerun --failed` (a backend job takes several minutes, and the main handbook carries several paragraphs on
re-running and reading flakes), and a reviewer's doubt whether the red job is the change's. Locally the same tests fail
when `verify-local.sh` runs every backend project at once (#1398, #1399, seen while testing K-4), which on this machine
also presses WSL's memory: every project starts its own Postgres container.

What the issues have in common: most fail under load and pass alone (#1226, #1288, #1323, #1340, #1398, #1399), and the
ones looked into closely fail because the test asks too early or measures the wrong thing, not because the product is
wrong (#1297, #1226, #1417). A re-run hides that; a retry in CI would hide it for good.

## Decided

The user, 2026-12-06 (in the main session; `HANDOVER.md`):

- **Measure first.** A `--repeat N` mode for `scripts/ci/verify-local.sh`, and a `--jobs` knob for
  `scripts/ci/backend-tests.sh` so the projects can run one at a time (or a few) rather than all at once. About 20
  repeats per backend project; the failures recorded per test, in a result file under `plans/work/results/`.
- **Then fix by cause, in shared code:** one wait helper that waits on every job and claim of a source; background
  services off in test hosts unless a test asks for them; fake clocks where time decides.
- **One item per cause.**
- **New or changed tests pass 10 repeats before their pull request.**
- **No CI retry.** A flaky test is fixed, not retried.

## Causes found

Each issue's test was read; how sure each grouping is stands beside it. An issue whose cause could not be placed goes
to the measurement item (K-13), which records whether it fails at all under repeats and, if it does, the evidence for a
cause; a design session then writes the item.

### 1. A wait that doesn't cover all the work: K-14

- **#1417** `SiteProfileLearningTests` (two tests). **Sure:** reproduced 1 in 10 on `main`; `WaitForNoSyncAsync`
  (`tests/Kalla.Worker.Tests/Preview/SiteProfileLearningTests.cs:348`) counts only queued or running `sync` jobs and
  running runs of the source, not its `fetch` jobs (whose payload carries `sourceId`, `FetchPayload`), nor its open
  claims since A-50 (`CrawlClaims`), so a fetch lands after the request count is taken. Other ad hoc waits poll one job
  or one run (`EngineTestKit.WaitForRunAsync`, `EngineCrawlTests.WaitForJobAsync`, `StageRunnerParityTests.WaitForAsync`)
  and are right for what they ask; the shared helper replaces the ones that mean "the source is idle".

### 2. Background services running in test hosts: K-15 (admin API), K-16 (worker)

The admin API's test hosts start every hosted service of `AdminServices.cs` and the knowledge stack: the organisation
sync, the gateway model sync, the assistant test runner, the skill gate runner, the answer evaluation service,
retention, the publish report linker, the drift monitor, the handbook sync, the retrieval warm-up, the config version
monitor and the gateway context reader. A few tests already take one out by hand (`AdminSessionTests.cs:126`,
`HandbookTests.cs:66`, `AdminAssistantTests.Handbook.cs:59`). The worker's test host starts the worker's schedulers and
sweepers beside the dispatcher the tests drive.

- **#1398** `HealthEndpointTests.Readiness_answers_ok` (503 under load). **Fairly sure:** `/health/ready` includes the
  readiness checks of background services (`organisation-sync`, and `retrieval-warmup`, which answers unhealthy until
  its one attempt ends, up to 60 s, `RetrievalWarmup.cs`); under load one of them hasn't finished when the test asks.
  With the services off, the test asks for the ones it means to check, and waits for them with a deadline.
- **#1273** `AssistantTestPanelUsageTests.A_test_turn_writes_its_steps_under_admin_console_and_no_totals` (the fake
  served one short call more than the turn counted). **Likely:** the FakeGateway is the test's own
  (`AdminGateway.Create()`), so the extra call under a panel step name came from the admin host itself; the assistant
  test runner and the answer evaluation service run panel steps in the background. The assertion is also narrowed to
  the turn's own calls (its run id), as the issue suggests.
- **#1399** `EvaluationUsageTests.A_retrieval_run_adds_its_query_embeddings_…` (seven query embeddings under one run id
  that is not the hybrid run's). **Possible:** the recorder is the test's own and on this worker's clients only, so the
  calls came from another evaluation run in the same worker: a scheduled one or a job left from an earlier test of the
  collection. K-16 checks which run id it was (the evaluation run's variant) before it changes anything.

### 3. Time decides: K-17

- **#1297** `RedisRateLimitStoreTests.While_Redis_is_down_the_per_instance_limits_apply`. **Sure:** each call takes
  `DateTimeOffset.UtcNow` (`tests/Kalla.Tools.Tests/ExecutionUnitTests.cs:400-401`) and waits about 200 ms for Redis's
  timeout, so a minute boundary between them opens a new window; the other tests of the class already take `now` once.
- **#1226** `WritePathTests.Every_config_write_records_its_lock_wait_…` and `A_lock_held_longer_than_5_seconds_…`.
  **Sure for the first:** the test's `Stopwatch` stops after `RollbackAsync` returns
  (`tests/Kalla.AdminApi.Tests/WritePathTests.cs:259-262`), while the write stops waiting when the lock is released,
  before the rollback's round trip ends. **Not sure for the second** (2.85 s recorded against ≥ 5): either the wait
  recorded is another write's, or the busy write's wait starts late; K-17 tells them apart first.

### 4. Shared state between parallel tests: K-18

- **#1288** `FreshnessRulesTests.The_incomplete_runs_gauge_records_the_worst_source` (empty gauge snapshot). **Likely,
  not proven:** `ConnectorTestKit.Meters` is one static `IMeterFactory` for every connector test in the process, and
  every `ConnectorTestKit.Metrics()` call creates its instruments on it while parallel tests create and dispose
  `MetricCollector`s on the same meter. A factory per test (or per collector) takes the shared state away; K-18 shows the
  failure under repeats before and its absence after.

### 5. A test that asserts on the losing side of a race: K-19

- **#1323** `UploadEndpointsTests.On_Kestrel_the_file_request_takes_60_mb_…` (broken pipe). **Sure of the mechanism:**
  the server answers 413 and closes while the client still writes the oversized body, so the client fails on the write
  before it can read the status. The test asserts on what the server did (the refusal at the limit), or sends with
  `Expect: 100-continue`, not on the client's write.

### Not placed: K-13

- **#1200** `FetchPathTests` (`An_https_page_redirecting_to_http_is_a_downgrade`, and on 2026-12-06
  `Maps_responses_to_outcomes("/bomb")` → `Skipped { robots.disallow }`). The fixture's `robots.txt` disallows only
  `/private`, each test has its own site on its own ports and its own `RobotsCache` (not static), and the header timeout
  is 15 s. A `robots.disallow` on `/bomb` means the robots fetch came back unreachable (5xx, 429 or a network failure),
  which nothing in the test explains. The repeats should say whether it recurs; the fetch's failure reason needs logging
  when it does.
- **#1201** `TariffTests` (an `ObjectDisposedException` on `IServiceProvider` instead of the start-up error). The host
  fails to start on purpose; under load the error that surfaces is the disposed provider's. Background work touching the
  provider after a failed start is a guess; the repeats should show it.
- **#1340** `GatewayClientTests.The_ceiling_is_the_credential_keys_residencies_…` (`OnPrem` when the first context read
  fails). The host is built, not started, so no background read runs; the first read (`EnsureFirstReadAsync`, bounded by
  `FirstReadWait`, 10 s) failed with an `HttpRequestException` against the TestServer handler. Why it fails is not
  known.
- **#1409** the parser image's `test_offline` (`worker_crashed` on `scanned.pdf`). Likely the runner's memory (the
  slot's RSS watchdog or the kernel), not code; it is outside the backend projects. K-13 runs the test a few times in
  the image build with the memory limits the runner has, and records it.

## The items

| Item | Cause | Order | Area | Waits on | Closes |
|---|---|---|---|---|---|
| [K-13](../work/items/k-13-flaky-measurement.md) | Measure: `--repeat`, `--jobs`, 20 repeats, the result | 66 | ci | nothing | none by itself; reports on #1200, #1201, #1340, #1409 |
| [K-14](../work/items/k-14-source-idle-wait.md) | One wait for every job and claim of a source | 70 | worker | nothing | #1417 |
| [K-15](../work/items/k-15-admin-test-host-services.md) | Admin API test hosts without background services | 71 | admin | nothing | #1398, #1273 |
| [K-16](../work/items/k-16-worker-test-host-services.md) | Worker test hosts without background services | 72 | worker | K-14 (the same files) | #1399 |
| [K-17](../work/items/k-17-time-in-tests.md) | Time decides: one `now`, measured bounds | 73 | admin | nothing | #1297, #1226 |
| [K-18](../work/items/k-18-connector-test-meters.md) | A meter factory per connector test | 74 | connectors | nothing | #1288 |
| [K-19](../work/items/k-19-upload-refusal-test.md) | The oversized upload asserts the refusal | 75 | admin | nothing | #1323 |

K-13 comes first by `order` (lowest ready but the done items), because every later pull request uses its `--repeat`.
The cause items don't need its data: each has its issue's evidence, and each shows its own failure under repeats
before and after. K-16 waits on K-14 only because both change `EngineTestKit.cs` and `WorkerHost.cs`.

Every item's done-when has the same two lines: the tests it touches pass 10 repeats (`verify-local.sh --repeat 10`,
named in the pull request), and the issues it closes. None of them changes a protected path
(`.github/stream-ownership.txt`: `scripts/ci/**` is free), so each goes on its `work/<id>-<slug>` branch. The rule
"new or changed tests pass 10 repeats" goes into `AGENTS.md` *Tests* and `plans/work/prompts/item.md` on a `design/…`
branch once K-13 has merged, as K-4's command did.

## Open questions

Three choices the strategy leaves open, each as four alternatives with one recommendation.

**Q1. Until its cause item lands, what happens to a test that fails on an unrelated pull request?**

- **A. As today (recommended):** re-run the failed job by hand and add the run to the test's issue. The cause items
  are first in the queue, so this lasts days, and nothing is hidden meanwhile.
- B. Mark it `Category=Flaky` (left out of CI and `verify-local.sh` already), with the issue beside the trait; its
  cause item removes the mark. Fewer red runs, but the area the test guards goes unchecked.
- C. `Skip = "#<issue>"` until fixed. As B, and the skip shows in the totals.
- D. Leave it running, and let the pull request name it as a known flake (`#<issue>`) so the reviewer accepts that one
  red test. No re-run, but a red check on `main`'s protected merge.

**Q2. Under how much load does the measurement run?** (Most of the issues fail only under load; this machine's WSL
memory is the limit.)

- A. One project at a time (`--jobs 1`): the least memory; shows what fails without load and may miss the rest.
- **B. Two at a time (`--jobs 2`) (recommended):** some of the load CI has, within the machine's memory; the result
  file states the load.
- C. Every project at once, as CI and `backend-tests.sh` do today: closest to the runner, but presses WSL's memory
  as on 2026-12-06.
- D. One at a time, with a CPU-stress process beside it: load without the memory, but a load CI never has.

**Q3. What do "the tests it touches pass 10 repeats" cover?**

- **A. The test classes the pull request adds or changes, 10 runs each (recommended):** `verify-local.sh --repeat 10
  --class <Class>`; a class's tests share its fixture and host, which is where flakes come from (#1417 passed 20 of 20
  alone and failed 1 in 10 with its class).
- B. The whole test projects the pull request touches, 10 times: catches neighbours, but a `Kalla.Worker.Tests` run
  ten times takes most of an hour.
- C. Only the test methods added or changed: fastest, but misses the class-level interference A catches.
- D. Classes that start a host, a database or a time-bound wait, 10 times; plain unit tests once.
