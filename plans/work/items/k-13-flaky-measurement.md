---
id: K-13
status: ready
order: 66
waits-on: []
area: ci
wave: "Flaky tests (user, 2026-12-06)"
---

# K-13 Measure the flaky tests: `verify-local.sh --repeat`, `backend-tests.sh --jobs`, 20 repeats per backend project

- **Do:** as [`flaky-tests.md`](../../proposals/flaky-tests.md) *Decided* says. `scripts/ci/backend-tests.sh` learns
  `--jobs N`: at most N test processes at a time (the five `Kalla.AdminApi.Tests` processes count as five), default
  as today (all at once). `scripts/ci/verify-local.sh` learns `--repeat N` (run the selected backend test projects N
  times after one build, the guard checks and the admin UI checks once), `--jobs N` (passed on) and `--class <name>`
  (repeatable; only those classes, passed to the test executables as `-class`, for the 10-repeat rule). Each repeat
  keeps its logs; at the end the script prints one line per failed test, `<Class>.<Method>  <failures>/<N>` (from the
  runner's `[FAIL]` lines), and exits non-zero when any repeat failed. Then the measurement: 20 repeats of every backend
  test project under the load Q2 settles (proposal *Open questions*; until answered, `--jobs 2`), and the parser
  image's `test_offline` five times (`docker build --target test src/parser`) for #1409. Record it in one result
  file, and comment on each issue the repeats reproduce or don't (#1200, #1201, #1340, #1409 above all: their cause is not
  placed; for one that fails, the evidence that places it, e.g. the robots fetch's failure reason for #1200). A test
  that fails with no issue gets one (`area:ci`), named in the pull request. `docs/develop/ci-runner.md` and
  `docs/develop/local-development.md` say how to repeat a class. Hand-off: the 10-repeat rule and the command into
  `AGENTS.md` *Tests* and `plans/work/prompts/item.md`, on a `design/…` branch (an issue, `area:ci`).
- **Paths:** `scripts/ci/verify-local.sh`, `scripts/ci/backend-tests.sh`, `docs/develop/ci-runner.md`,
  `docs/develop/local-development.md`, `plans/work/results/k-13-*.md`, `changes/`. None protected
  (`.github/stream-ownership.txt`), so a `work/k-13-…` branch.
- **Done when:** `verify-local.sh --repeat 3 --class <a class>` runs that class three times and prints its line;
  `backend-tests.sh --jobs 1` never has two test processes alive (shown with the process count during a run); a
  repeat that fails makes the exit code non-zero; the 20-repeat run is recorded in
  `plans/work/results/k-13-flaky-measurement-<words>.md` (the results table's header and one row: projects, repeats,
  `--jobs`, the machine, wall time, and every failed test with `<failures>/20`); each of the twelve issues
  (#1200, #1201, #1226, #1273, #1288, #1297, #1323, #1340, #1398, #1399, #1409, #1417) has a comment with what the
  repeats showed. Closes no issue by itself.
- **Waits on:** nothing.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md); `scripts/ci/backend-tests.sh` and
  `scripts/ci/verify-local.sh` (K-4); `plans/work/results/README.md`; `HANDOVER.md` (memory on this machine).
