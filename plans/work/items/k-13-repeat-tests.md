---
id: K-13
status: done
order: 66
waits-on: []
area: ci
wave: "Flaky tests (user, 2026-12-06)"
---

# K-13 Repeat tests locally: `--repeat`, `--class`, `--projects`, `--beside` and `--jobs` (#1426)

- **Do:** the commands [`flaky-tests.md`](../../proposals/flaky-tests.md) *Decided* asks for, built on K-4's scripts.
  - `scripts/ci/backend-tests.sh` learns `--jobs N` (at most N test processes alive at a time; the five
    `Kalla.AdminApi.Tests` processes count as five; default: all at once, as today) and `--class <name>`
    (repeatable). With `--class`, only the projects named run (the caller names the ones that hold the classes), each
    with the `-class` filters, and `Kalla.AdminApi.Tests` runs as **one** process, not its shards: xUnit v3 ORs
    filters of one kind, so a `-class` beside a shard's `-class` list would run the whole shard. A process that runs 0
    tests stays a failure (a filter that matches nothing is a mistake). `--class` without project names is a usage error
    (exit 2). It also learns `--beside <project>` (repeatable): that project runs unfiltered beside the others, as one
    process (the admin project unsharded), under log and time names of its own (`<project>.beside`, so a class of
    `Kalla.Worker.Tests` beside the whole `Kalla.Worker.Tests` doesn't clash), counted within `--jobs`, reported apart,
    and left out of the exit code.
  - `scripts/ci/verify-local.sh` learns:
    - `--projects <name,…>` or `--all`: the test projects to run, instead of the ones the diff reaches; with either,
      or with `--class`, an unchanged tree runs too (today it exits at "Nothing changed").
    - `--class <name>` (repeatable): a class's **full name** (`Kalla.Worker.Tests.Preview.SiteProfileLearningTests`)
      or an xUnit v3 wildcard (`*.SiteProfileLearningTests`); the script finds the project that holds it (the
      `tests/*/` source that declares the class), refuses a name no project or two projects hold, and runs only those
      projects with the filter.
    - `--repeat N`: one build, the guard and admin UI checks once, then the selected tests N times.
    - `--beside <name,…>` or `--beside-all`: whole projects run as load beside each repeat (unfiltered, counted
      within `--jobs`, passed to `backend-tests.sh --beside`); their failures are printed apart and don't fail the run, so "a class passes 10 repeats while
      `Kalla.Worker.Tests` runs beside it" is one command.
    - `--jobs N`, passed on.
    - `--out <dir>`: every repeat's logs go to `<dir>/repeat-<k>/`; a later call with the same `--out` adds repeats
      after the last one there, so a long run can be done in batches, and the summary always covers every repeat in the
      directory.
  - **What it prints:** for each repeated test that failed at least once, `<full test name>  <failures>/<repeats>`
    (from the runner's `[FAIL]` lines; check the line's form in an xUnit v3 run first), then one summary line:
    repeats, `--jobs`, tests per repeat, tests that failed at least once, wall time. A test with no failure gets no
    line. The exit code is 1 when any repeat of a selected test failed.
  - `docs/develop/local-development.md` and `docs/develop/ci-runner.md` say how to repeat a class, with load beside it,
    in batches. Hand-off: the 10-repeat rule and its command into `AGENTS.md` *Tests* and `plans/work/prompts/item.md`
    on a `design/…` branch (an issue, `area:ci`).
- **Paths:** `scripts/ci/verify-local.sh`, `scripts/ci/backend-tests.sh`, `docs/develop/local-development.md`,
  `docs/develop/ci-runner.md`, `changes/`. None protected (`.github/stream-ownership.txt`): a `work/k-13-…` branch.
- **Done when:**
  - `verify-local.sh --repeat 3 --class Kalla.Tools.Tests.RedisRateLimitStoreTests` on an unchanged tree runs that class
    three times in `Kalla.Tools.Tests` alone and prints the summary line (and a line per failed test, if any);
    `--class '*.RedisRateLimitStoreTests'` does the same; a name no project holds is refused with exit 2.
  - A class of `Kalla.AdminApi.Tests` filtered with `--class` runs only that class (the test count in the output).
  - `--beside Kalla.Worker.Tests` runs that project beside each repeat; a failure in it is printed apart and the exit
    code follows the repeated class only.
  - `backend-tests.sh --jobs 1` never has two test processes alive (the process count sampled during a run, in the
    pull request).
  - A run stopped after two of four repeats and started again with the same `--out` ends with four repeats in its
    summary.
  - A repeat that fails makes the exit code 1 (a test made to fail on purpose, then restored).
- **Waits on:** nothing.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md); `scripts/ci/backend-tests.sh` and `scripts/ci/verify-local.sh` (K-4); xUnit v3's runner options
  (`-class`, the filter rules), checked in the runner's own help (`tests/<P>/bin/Release/net10.0/<P> -?`).
