- **Repeat tests locally** (#1426): `scripts/ci/verify-local.sh --repeat N --class <name>` builds once, runs the guard
  checks once and then the class N times, and prints each test that failed at least once with its failures out of the
  runs, then a summary line. `--class` takes a full class name or `'*.<Class>'` and finds its project; `--projects` and
  `--all` pick whole projects; `--beside` runs projects as load beside every run, out of the exit code; `--jobs N` (also
  in `scripts/ci/backend-tests.sh`) keeps at most N test processes alive; `--out <dir>` keeps the runs and lets a long
  run go in batches. With none of them, both scripts behave as before.
