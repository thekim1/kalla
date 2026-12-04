---
id: K-4
status: done
order: 30
waits-on: []
area: ci
wave: "Work by item: the rest of the adoption (user, 2026-12-04; #1357, #1371)"
---

# K-4 `scripts/ci/verify-local.sh`: the checks a change needs, run locally, one line for the PR (big-item-prs C6) (#1397)

- **Do:** one command that computes `verify.yml`'s path filters from the diff against the base, runs the matching local
  steps (the build, `backend-tests.sh` for the touched test projects, the admin UI's typecheck `npx vue-tsc -b
  --noEmit`, Vitest and lint, the script checks of the guard job) and prints the line for the pull request body. The
  test projects come from the project graph: the `<ProjectReference>` edges from each changed `src/<Project>/` to the
  `tests/*.Tests` projects that reach it; every project when the diff touches what the graph doesn't show
  (`Directory.Packages.props`, `Directory.Build.*`, `global.json`, `contracts/`, `tests/fixtures/`,
  `deploy/postgres/`, `Kalla.TestKit`). `backend-tests.sh` learns to take a project list. It doesn't run the browser
  tests; it says when they are needed. Then `AGENTS.md` *Tests* and `prompts/item.md` name it (a `design/…` change).
- **Paths:** `scripts/ci/verify-local.sh` (new), `scripts/ci/backend-tests.sh`, `docs/develop/ci-runner.md`.
- **Done when:** on three diffs (admin UI only; one `src/` library; `Directory.Packages.props`) it picks, in turn,
  the UI checks only; that library's test projects and the ones that reach it; every project. Exit code non-zero when
  any step fails, without being piped away.
- **Waits on:** nothing.
- **Read:** `big-item-prs.md` C6; `verify.yml`'s filter step; `scripts/ci/backend-tests.sh`.
