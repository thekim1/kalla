---
id: K-2
status: done
order: 10
waits-on: []
area: ci
wave: "Work by item: the rest of the adoption (user, 2026-12-04; #1357, #1371)"
---

# K-2 The ownership check becomes the protected-paths list (items-instead-of-streams Adoption step 2) (#1388)

- **Do:** `.github/stream-ownership.txt` becomes the protected-paths list and `scripts/check-ownership.py` checks it on
  **every** branch, by prefix, as [`items-instead-of-streams.md`](../../proposals/items-instead-of-streams.md) points 4,
  5 and 9 say: `plans/**` and `platforms/**` only on `design/…`, except a `work/<id>-…` branch (a part's too) writing
  `plans/work/items/<id>-*.md` and `plans/work/results/<id>-*.md` (matched with the hyphen); the root build files,
  `AGENTS.md`, `CLAUDE.md` and the other root `*.md`, `.claude/**`, `.agents/**`,
  `.github/pull_request_template.md`, the map, `scripts/check-ownership.py`, `LICENSE`,
  `docs/stakeholder-report.html` only on `design/…`; `release/…` may write what a release folds and archives;
  `dependabot/…` may change `Directory.Packages.props`, lock files and `.github/workflows/`; registries stay sorted
  (`check-sorted.py`), shared files append-only; any other prefix fails, except `a/`, `b/` and `main-session/` until
  the branches open at the switch are merged (then that exception goes). `verify.yml`'s guard runs the **base's**
  copies of the script and the map (`git show "$BASE_SHA:…"`), not the pull request's own. The refusal message
  points to `AGENTS.md` *Working on an item* (it still names the old *Owned paths*). Rename the file if a better
  name helps (`.github/protected-paths.txt`), with every reference.
- **Branch:** `design/k-2-protected-paths` (it changes protected paths itself).
- **Paths:** `.github/stream-ownership.txt`, `scripts/check-ownership.py`, `.github/workflows/verify.yml` (the guard
  step), `AGENTS.md` (drop "CI doesn't enforce this yet"), `plans/work/items/README.md`.
- **Done when:** a table test (a script under `scripts/` or cases in the check's own `--self-test`) shows for each
  prefix what passes and what fails: `work/k-1-x` writing `plans/work/items/k-1-health-page.md` passes,
  `plans/work/items/k-12-…` fails, `plans/roadmap.md` fails; `design/x` writing `AGENTS.md` passes; `work/…`
  writing `AGENTS.md` fails; `release/0.14.0` writing `CHANGELOG.md` passes; `dependabot/…` writing
  `Directory.Packages.props` passes; `foo/x` fails; `b/x` passes until the exception goes; a pull request that edits
  the map is checked by the base's map (shown on a scratch branch). `actionlint` clean.
- **Waits on:** nothing.
- **Read:** `items-instead-of-streams.md` points 4, 5, 9; `verify.yml` guard job; `scripts/check-ownership.py`.
