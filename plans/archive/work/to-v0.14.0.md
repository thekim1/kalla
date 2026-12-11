# Finished queue items up to v0.14.0


The finished items of `plans/work/items/`, moved here unchanged (but for the heading, as `### [x]`) when `v0.14.0` was
released (2026-12-11). History: it does not bind. An item is found by its ID (`K-13`); `plans/work/items/` holds only
open and waiting items.

### [x] K-2 The ownership check becomes the protected-paths list (items-instead-of-streams Adoption step 2) (#1388)

- **Do:** `.github/stream-ownership.txt` becomes the protected-paths list and `scripts/check-ownership.py` checks it on
  **every** branch, by prefix, as [`items-instead-of-streams.md`](../../proposals/items-instead-of-streams.md) points 4,
  5 and 9 say: `plans/**` and `platforms/**` only on `design/…`, except a `work/<id>-…` branch (a part's too) writing
  `plans/work/items/<id>-*.md` and `plans/work/results/<id>-*.md` (matched with the hyphen); the root build files,
  `AGENTS.md`, `CLAUDE.md` and the other root `*.md`, `.claude/**`, `.agents/**`,
  `.github/pull_request_template.md`, the map, `scripts/check-ownership.py` and `LICENSE` only on `design/…`; `release/…` may write what a release folds and archives;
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

### [x] K-3 CI for big items: heavy jobs only on a non-draft PR to main, the guard on drafts (big-item-prs C1, C2, C4, C5, C8) (#1395)

- **Do:** the workflow changes of [`big-item-prs.md`](../../proposals/big-item-prs.md), *CI changes*: **C1** in
  `verify.yml`'s filter step, a draft or a pull request whose base is not `main` emits `false` for every output;
  **C2** the guard job (`changes, ownership, doc-refs`) runs on drafts too (`verify.yml:45` only; `pages.yml` and
  `parser.yml` keep their draft condition); **C4** `branches: [main]` under `pull_request` in `pages.yml`,
  `entra.yml` and `parser.yml`; **C5** `workflow_dispatch` gets an optional input `base` (empty: everything as now;
  `main`: the path filter on `origin/main...HEAD`); **C8** the header comment of `verify.yml` corrected (the repository
  is public and the ruleset requires six checks). Not C3 (dropped). Then `AGENTS.md`'s *Big items* loses "Not yet in
  force", the exception to "don't dispatch workflows by hand" for C5's one mid-way run goes in, and Decisions "CI on the
  self-hosted runner" reads "run on every non-draft PR to `main`; a PR to another branch, and a draft, runs only the
  guard job" (with `README.md` and `repo-and-deployment.md` §8).
- **Branch:** `work/k-3-ci-big-items` for the workflows; the `AGENTS.md`, Decisions and design lines on a
  `design/…` branch after it (protected paths), or one `design/k-3-…` branch for both.
- **Paths:** `.github/workflows/verify.yml`, `pages.yml`, `entra.yml`, `parser.yml`; `AGENTS.md`;
  `plans/decisions.md`; `README.md`; `plans/platform/repo-and-deployment.md` §8.
- **Done when:** on real pull requests (the pilot of `big-item-prs.md` *Adoption* 4, or scratch branches closed
  afterwards): a draft to `main` runs only the guard job; a part targeting a primary runs only the guard job and its
  skipped jobs report success; the primary marked ready runs every job its diff needs; a dispatch with `base=main` on an
  admin-UI-only branch runs `admin-ui` and not `images`; `pages.yml` and `parser.yml` don't run on a part.
  `actionlint -shellcheck= -pyflakes=` clean. The runs' links in the pull request.
- **Waits on:** nothing. Its pilot is the first big item (K-1 is one).
- **Read:** `big-item-prs.md` *CI changes* and *Pitfalls*; the handbook's *CI and releases*.

### [x] K-4 `scripts/ci/verify-local.sh`: the checks a change needs, run locally, one line for the PR (big-item-prs C6) (#1397)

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

### [x] K-5 `scripts/plan-entries.py queue`: the next items, and who has claimed what (#1400)

- **Do:** a subcommand that reads the item files' front matter and prints the items with `status: ready` by `order`,
  each with whether an open pull request claims it (a `work/<id>-…` or `design/<id>-…` branch, or the ID at the start
  of a pull request's title), using `gh` as `scripts/inflight.py` does when it is there and saying so when it isn't;
  `--all` lists every status. `check` also validates the front matter (the fields, a known `status` and `area`, a
  unique `id` and `order`, `waits-on` IDs that exist here or in `plans/archive/work/`). Then `items/README.md`'s
  one-liner becomes `python3 -I scripts/plan-entries.py queue`.
- **Branch:** `design/k-5-plan-entries-queue` (`plans/work/items/README.md` is a protected path, K-2).
- **Paths:** `scripts/plan-entries.py`, `plans/work/items/README.md` (its own item file and README line only).
- **Done when:** `queue` on `main` lists the ready items in order with their claims (shown with a draft open);
  `check` refuses a file with a missing field, an unknown status and a duplicate `order` (scratch copies).
- **Waits on:** nothing.
- **Read:** `items-instead-of-streams.md` point 2; `plans/work/items/README.md`; `scripts/inflight.py`.

### [x] K-6 Area labels instead of `stream-a` and `stream-b` (items-instead-of-streams Adoption step 3) (#1401)

- **Do:** create `area:worker`, `area:admin`, `area:deploy`, `area:ci` (and `area:docs` if issues need it) on
  GitHub; relabel the open issues that carry `stream-a` or `stream-b` by what they are about (`gh issue edit
  --add-label … --remove-label …`), then delete the two old labels. Every place that names them follows on a
  `design/…` branch: `AGENTS.md` *Labels*, `plans/work/nvda-pass.md`, the handbook's *How we work*, issue templates if
  any, and any workflow or script that filters on them (grep).
- **Paths:** GitHub labels; `AGENTS.md`, `plans/work/nvda-pass.md`, `plans/work/main-handbook.md`, `.github/` (grep).
- **Done when:** `gh label list` has the area labels and neither stream label; `gh issue list --label stream-a` and
  `--label stream-b` fail or are empty; no file outside `plans/archive/`, `CHANGELOG.md` and dated history names them.
  Say on #1371 that it is done.
- **Waits on:** nothing; tell the other machine on #1371 a day before.
- **Read:** `items-instead-of-streams.md` point 7, *Adoption* 3.

### [x] K-7 Developer pages in `docs/develop/`, current and without project vocabulary

- **Do:** `git mv` `docs/local-development.md` and `docs/ci-runner.md` to `docs/develop/` and repoint every link and
  citation (docs, the root `README.md`, `plans/` links only, `src/`, `tests/`, `scripts/`, `.github/`, the
  handbook). In `local-development.md`: add the `mcp-kommun` AppHost resource and the realm's `kalla-tools` and
  `kalla-mcp-kommun` clients, drop the "src/admin-ui does not exist yet" leftover, take in `p1a-local-run.md` §4.4–4.5
  (the dev seed script, the SQL checks, the `/v1/retrieve` call), and take the project vocabulary out (issue numbers,
  item IDs, phase names, "stream"). In `ci-runner.md`: add release's `portainer_upgrade_from` input; issue numbers
  out. `scripts/handbook/generate.py`'s `OPERATIONS_EXCLUDED` drops the two; `site/content.mjs` points its
  *Local development* entry at the new path under a *Develop* group (slug unchanged).
- **Paths:** `docs/develop/**`, `docs/local-development.md`, `docs/ci-runner.md`, `README.md` (links),
  `scripts/handbook/generate.py`, `site/content.mjs`, files that link to the two pages (grep), `plans/**` links only.
- **Done when:** the two pages are in `docs/develop/`, current against `src/Kalla.AppHost/`, `dev/keycloak/` and
  `.github/workflows/`, with no item ID, issue number or phase name; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** nothing.
- **Read:** `plans/archive/proposals/docs-structure.md` §2, §3, §4, §5.

### [x] K-8 The install pages: one path per target, shared steps once

- **Do:** as `plans/archive/proposals/docs-structure.md` §3 *Where each page's text comes from* says for the install pages:
  `production-setup.md` stays the Compose reference and gives its optional components to a new
  `optional-components.md` and its sign-in step to `keycloak.md` (every provider: Keycloak, Entra ID, AD FS, the
  `/mcp` client); its *Portainer* and *Kubernetes* sections become one line each; its tools and admin-assistant
  sections stay until K-10. `portainer.md`: the upgrade from before the rename becomes a link to the page at
  `v0.12.0`. Fix the stale statements the proposal's §2 lists for `compose-quick-start.md`, `production-setup.md`,
  `portainer.md`, `kubernetes.md`, `keycloak.md` and `network-and-ports.md`, each checked again against
  `deploy/` and `src/`; add `deploy/doctor.sh` where an install ends; say where a restore is missing (#1379). Each
  page gets the template (§4); design citations, phase names, item IDs and issue numbers out. New pages go into
  `deploy/build-release-bundle.sh` and `site/content.mjs`; questions of the evaluation whose section moved get the
  new page.
- **Paths:** `docs/compose-quick-start.md`, `docs/production-setup.md`, `docs/optional-components.md`,
  `docs/portainer.md`, `docs/kubernetes.md`, `docs/keycloak.md`, `docs/network-and-ports.md`,
  `deploy/build-release-bundle.sh`, `site/content.mjs`, `scripts/evaluation/handbook/questions.jsonl`, files that
  link to moved sections (grep), `plans/**` links only.
- **Done when:** each install target has one numbered path and every shared step is written once; no statement on
  these pages contradicts `deploy/` or `src/`; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-7.
- **Read:** `plans/archive/proposals/docs-structure.md`; `deploy/init-deployment.sh`, `deploy/portainer/`,
  `deploy/kubernetes/`.

### [x] K-9 Running it: the runbook split by task

- **Do:** as `plans/archive/proposals/docs-structure.md` §3 says for `runbook.md`: new `backup-and-restore.md` (with
  `test-host.md`'s restore-drill details), `secrets-and-certificates.md` (with `upgrade-guide.md`'s *Certificate and
  secret rotation* and the renewal steps of `production-setup.md`'s *Internal TLS*), `costs.md`, `public-records.md`;
  *Portainer and other hosts without shell access* into `portainer.md`, *Host firewall* into
  `network-and-ports.md`. `runbook.md` keeps ownership, everyday commands, daily checks (with `doctor.sh`), updates
  and restarts, crawl politeness, adding a department and incidents, with a contents line. Fix the stale statements
  of §2 (tool servers page, the firewall override's env file, the firewall table, the restart timer only with
  `--hardened`, backup retention, the escrow list), each checked again against `deploy/` and `src/`. Template (§4);
  vocabulary and design citations out. Bundle, website and evaluation questions as in K-8.
- **Paths:** `docs/runbook.md`, `docs/backup-and-restore.md`, `docs/secrets-and-certificates.md`, `docs/costs.md`,
  `docs/public-records.md`, `docs/portainer.md`, `docs/network-and-ports.md`, `docs/upgrade-guide.md` (the rotation
  section only), `docs/production-setup.md` (*Internal TLS* only), `handbook/**` links,
  `deploy/build-release-bundle.sh`,
  `site/content.mjs`, `scripts/evaluation/handbook/questions.jsonl`, files that link to moved sections (grep),
  `plans/**` links only.
- **Done when:** each task an operator does has one page and one place; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-8.
- **Read:** `plans/archive/proposals/docs-structure.md`; `deploy/host/`, `deploy/escrow-keys.sh`, `deploy/restore-pitr.sh`.

### [x] K-10 Admin and compliance: the admin assistant, tools, how it works, security events

- **Do:** new `admin-assistant.md` (what it sends, switching it on, limits, operating it: from `how-it-works.md`,
  `production-setup.md` and `runbook.md`) and `tools.md` (hosted MCP servers and `/mcp`: setup per target and
  operation, from `production-setup.md`, `runbook.md`, `portainer.md`, `kubernetes.md`). `how-it-works.md`: *MCP*
  as built (`/mcp` and `search_knowledge`), the handbook search off by default, skills and tools added, the admin
  assistant cut to what it is with a link. `security-events.md`: 5014's `SourceKind`, the reason `skill_audience`,
  6005's label, "once tools are built", the design citations (the test gap is #1381).
  `accessibility-statement.md`: the tested scope from `tests/e2e/specs/accessibility.spec.ts`, plain words for the
  plans and section references. Each claim checked again against `src/`. Template (§4); bundle, website and
  evaluation questions as in K-8.
- **Paths:** `docs/admin-assistant.md`, `docs/tools.md`, `docs/how-it-works.md`, `docs/security-events.md`,
  `docs/accessibility-statement.md`, `docs/production-setup.md`, `docs/runbook.md`, `docs/portainer.md`,
  `docs/kubernetes.md` (the moved sections only), `handbook/**` links, `deploy/build-release-bundle.sh`,
  `site/content.mjs`, `scripts/evaluation/handbook/questions.jsonl`, files that link to moved sections (grep),
  `plans/**` links only.
- **Done when:** the admin assistant and tools each have one page; no statement on these pages contradicts `src/`;
  `SecurityEventsDocTests` passes; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-9.
- **Read:** `plans/archive/proposals/docs-structure.md`; admin design §18, §19; tools design.

### [x] K-11 The index, the introduction and the upgrade pages

- **Do:** `docs/README.md`, the index by reader (§3's groups and reading paths, with the page template of §4 for
  writers); `OPERATIONS_EXCLUDED` gains `README.md`. `introduction.md`: features and services as of the release,
  *Where the project stands* (the changelog, the roadmap) for stakeholders, links that work in Help.
  `upgrade-guide.md`: a contents line, then *Upgrade procedure (Compose host)*, *Image pins* (with
  `KALLA_MCP_KOMMUN_IMAGE`), *Superuser steps*, *Change types* and a rollback section, then the release notes,
  unchanged; the doctor's `--env-file` sentence as `deploy/doctor.sh` does it; vocabulary out of the current text
  only. `zero-downtime-updates.md`: the releases that cannot roll as the upgrade guide says, *Update* in step with
  the upgrade procedure, the profile services after the script (#1380). The root `README.md`'s docs list follows the
  index and drops the archived pages' links; `site/content.mjs` groups match the index.
- **Branch:** `design/k-11-docs-index-upgrades` (the root `README.md` and `plans/**` links are protected paths, K-2).
- **Paths:** `docs/README.md`, `docs/introduction.md`, `docs/upgrade-guide.md`, `docs/zero-downtime-updates.md`,
  `README.md` (its docs list), `scripts/handbook/generate.py`, `site/content.mjs`,
  `scripts/evaluation/handbook/questions.jsonl`, files that link to moved sections (grep), `plans/**` links only.
- **Done when:** every `docs/` page is in the index under its reader, and the website's groups match it; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-10.
- **Read:** `plans/archive/proposals/docs-structure.md`; `plans/platform/repo-and-deployment.md` §7.5.

### [x] K-12 The handbook search on by default, and the frame says why when it is not listed (#1402)

- **Do:** as admin design §19.1 *Setting* and §19.3 *Not listed, the frame says why* say: the default of
  `Settings.AdminAssistant.Handbook` becomes `on` where the group has no value (`AdminAssistantConfig`,
  `AdminAssistantHandbook`, the request default in `AdminAssistantSettings.cs`; a stored `off` stays off), and the
  settings form shows it so; `HandbookSearch.IsAvailableAsync` gives a reason (off, no embedding profile, no live
  content) and the agent loop's frame (`AdminAgentLoop.cs`, `Frame`) adds the off line or the unavailable line while
  `search_handbook` is not listed (English frame text, as the rest of the frame). Tests: the default (an empty group
  is on, a stored `off` is off), the frame line per reason, and the tool still not listed when off. The handbook's
  settings page file (`handbook/pages/platform-settings.md`, the admin assistant part) and the generated settings
  reference follow (`scripts/handbook/generate.py`). A release note, and an upgrade note: a deployment that never
  saved the setting gets the search on after the upgrade.
- **Paths:** `src/Kalla.AdminApi/AdminAssistantSettings.cs`, `src/Kalla.AdminApi/HandbookSearch.cs`,
  `src/Kalla.AdminApi/AdminAgentLoop.cs`, `src/admin-ui/src/platform/AdminAssistantSettingsForm.vue` (and its spec),
  `tests/Kalla.AdminApi.Tests/**`, `handbook/pages/**`, `handbook/reference/**` (generated), `changes/`.
- **Done when:** on the FakeGateway stack with a fresh database, the assistant lists `search_handbook` without the
  setting saved; with the setting off, a question about how the platform works gets an answer that says the search is
  switched off and where to switch it on; the tests above pass (`Kalla.AdminApi.Tests`, the admin UI's vitest).
- **Waits on:** nothing.
- **Read:** admin design §18.5, §19.1, §19.3; Decisions "Handbook"; #1386.

### [x] K-13 Repeat tests locally: `--repeat`, `--class`, `--projects`, `--beside` and `--jobs` (#1426)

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

### [x] K-14 The flaky-test measurement: 20 repeats of every backend project at `--jobs 2` (to-verify row 195) (#1429)

- **Do:** as [`flaky-tests.md`](../../proposals/flaky-tests.md) *Decided* says: 20 repeats of every backend test project with `verify-local.sh --all --repeat 20
  --jobs 2 --out <dir>` (K-13), in batches if need be. **Time:** #1416's body lists test counts, not times; the only
  timing in the repository is `backend-tests.sh`'s header (the backend job 7 min 40 s with every project at once,
  2026-11-15), and a review estimated 5–7 h for 20 repeats at `--jobs 2`. Time one repeat first, and record it. Then:
  - the result in `plans/work/results/k-14-195-<words>.md`: the header `| Row | Result | Evidence (command, output, PR)
    | Date |`, its separator line and one row: `195`; the result (tests that failed at least once, with
    `<failures>/20`, or none); the evidence (the command, the commit, the machine, `--jobs 2`, wall time per repeat
    and in all, the summary line); the date;
  - a comment on each of the twelve issues (#1200, #1201, #1226, #1273, #1288, #1297, #1323, #1340, #1398, #1399, #1409,
    #1417) with what the repeats showed for its test (#1409 is not measured here: the proposal says why);
  - for #1200, #1201 and #1340, whose cause is not placed: when one fails, its failure and full output go into its
    issue, with a request for a design session to write the item; placing the cause (e.g. logging #1200's robots
    fetch) is that item's work, not this one's;
  - a test that fails with no issue gets one (`area:ci`), named in the pull request.
- **Paths:** `plans/work/results/k-14-*.md`, and the item file.
- **Done when:** the result file is there (`plan-entries.py check` passes) and names every test that failed at least
  once in 20 repeats of every backend project at `--jobs 2`, or says none did; the twelve issues have their comments.
  Closes no issue by itself.
- **Waits on:** K-13.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md); `plans/work/results/README.md`; `plans/to-verify.md` row 195; `HANDOVER.md` (memory on this machine).

### [x] K-15 The worker's test host: what ran after the wait, and only the services a test needs (#1417, #1399) (#1433)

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

### [x] K-16 The admin API's test hosts start no background service unless the test asks (#1398, #1273) (#1435)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 2.
  1. **Find out first** for #1273: when `AssistantTestPanelUsageTests` fails, log whether the turn degraded (its query
     embedding timed out: `GatewayQueryEmbedder`'s 1.5 s attempt, no retry on a timeout) and the run id and step of
     the fake's extra record. For #1398, `HealthEndpointTests` logs the health report's entries when it fails. Repeat
     both until each has failed once with the log (`--repeat 20 --class …` with `--beside Kalla.Worker.Tests`).
  2. **The hosts:** every admin API test factory (`AdminDatabaseFixture.Factory()` in `AdminSessionTests.cs`,
     `SetupHosts.cs`, and the direct `new WebApplicationFactory<Program>()` of `KeycloakSignInTests.cs:87`,
     `RealmAdditionsTests.cs:266`, `OrganisationSyncTests.cs:49`, `GatewayModelSyncTests.cs:46`) goes through one
     helper that removes the hosted services of `AdminServices.cs` (the organisation sync, the gateway model sync, the
     assistant test runner, the skill gate runner, the answer evaluation service, retention, the publish report linker,
     the drift monitor, the handbook sync) and takes a list of the ones a test wants. `SetupStartup` and
     `ShutdownDrain` stay if a request path needs them (setup mode's state; the drain's start-up filter), as do the
     config version monitor and the gateway context reader (the `config` readiness check and the gateway ceiling): the
     pull request says which stay and why. The three hand-written removals (`AdminSessionTests.cs:124`,
     `HandbookTests.cs:66`, `AdminAssistantTests.Handbook.cs:59`) go; every test that relied on a background service
     asks for it.
     `ToolCallAuditWriter` (`ToolsServiceCollectionExtensions.cs:102`, the tool hub's audit queue) stays: tests read the
     audit rows it writes, and it starts no work of its own.
  3. **The two tests:** `HealthEndpointTests.Readiness_answers_ok` asks for the organisation sync and waits for
     readiness with a deadline. `AssistantTestPanelUsageTests` compares the turn's cost with the fake's records of the
     turn's own calls (its run id). If the cause was the timeout: the admin's query embedder is built with
     `new QueryEmbeddingOptions()` (`TestRetrievalEndpoints.cs:66`), which no configuration reaches, and its attempt
     limit runs on real time (`CancelAfter`, `GatewayQueryEmbedder.cs:181`); the admin binds the `Retrieval` section to
     `QueryEmbeddingOptions` as `Kalla.Api` does (`KnowledgeExtensions.cs:63`; a product fix, said so in the pull request
     and in a `changes/` note), the test sets `Retrieval:AttemptTimeout` above what load reaches, and the turn's
     degradation is asserted absent. The doc comment at `GatewayQueryEmbedder.cs:20`, which names a key nothing binds
     (`Retrieval:EmbeddingTimeout`), names `Retrieval:AttemptTimeout`.
- **Paths:** `tests/Kalla.AdminApi.Tests/**`; if the cause was the timeout, `src/Kalla.AdminApi/TestRetrievalEndpoints.cs`,
  `src/Kalla.Answering/GatewayQueryEmbedder.cs` (the doc comment's line) and `changes/`.
- **Done when:** #1273's cause (a background call or the timeout) is named in the pull request with its log line; a test
  checks a default test host's hosted services against the kept list; `HealthEndpointTests` and
  `AssistantTestPanelUsageTests` pass 20 of 20 with `--beside Kalla.Worker.Tests`; the whole `Kalla.AdminApi.Tests`
  passes; the classes it adds or changes pass 10 repeats. If a flake doesn't fail within 40 repeats (with `--beside`), the change still goes in and the pull request says the failure was not reproduced. Closes #1398, #1273.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 2; #1398, #1273; `src/Kalla.AdminApi/AdminServices.cs`; `src/Kalla.Answering/GatewayQueryEmbedder.cs`.

### [x] K-17 Where time decides: one `now` per window, bounds measured where the code measures them (#1297, #1226) (#1437)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 3. `RedisRateLimitStoreTests.While_Redis_is_down_the_per_instance_limits_apply`
  (`tests/Kalla.Tools.Tests/ExecutionUnitTests.cs`) takes `now` once and passes it to both calls, as the class's other
  tests do. `WritePathTests` (`tests/Kalla.AdminApi.Tests/WritePathTests.cs`): the held lock's bound is taken when the
  rollback is sent, not after it returns; for `A_lock_held_longer_than_5_seconds_is_503_config_busy`, first tell apart
  whether the recorded wait is another write's or starts late (record each write's measurement with its request), then
  assert on the busy write's own measurement. A search of the test projects for assertions that compare two separate
  `UtcNow` / `Stopwatch` readings across a wait goes in the pull request, each one found fixed or listed as an issue.
  Fake clocks (`FakeTimeProvider`) where the code under test already takes a `TimeProvider`; no product change unless
  the measurement itself is wrong (then it is a bug fix, said so).
- **Paths:** `tests/Kalla.Tools.Tests/**`, `tests/Kalla.AdminApi.Tests/**`, other `tests/**` the search finds.
- **Done when:** the cause of the second `WritePathTests` failure is named in the pull request; `WritePathTests` and
  `RedisRateLimitStoreTests` pass 20 of 20 with `--beside Kalla.Worker.Tests`; the rate-limit test passes with a
  fixed `now` one tick before a minute boundary, and fails with two readings (a negative proof); the classes it adds or
  changes pass 10 repeats. If a flake doesn't fail within 40 repeats (with `--beside`), the change still goes in and the pull request says the failure was not reproduced. Closes #1297, #1226.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 3; #1297, #1226; admin design's config write lock (`config_busy`).

### [x] K-18 A meter factory per connector test, not one static for the process (#1288) (#1448)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 4. `ConnectorTestKit.Meters` (`tests/Kalla.Worker.Tests/Connectors/ConnectorTestKit.cs:82`) stops
  being one static `IMeterFactory`: `Metrics()`, `Collect<T>()` and `TestSite.Fetch()` take a factory the test owns
  (a small disposable pair of the metrics and their collector, or a factory per test class instance), so no two parallel
  tests record on, or listen to, one meter. First try to show #1288's failure under repeats (`--repeat 20 --class
  Kalla.Worker.Tests.Connectors.FreshnessRulesTests --beside Kalla.Worker.Tests`); if it doesn't fail in 20, the change
  still goes in (the shared state is real) and the pull request says the failure was not reproduced.
- **Paths:** `tests/Kalla.Worker.Tests/Connectors/**`, other `tests/Kalla.Worker.Tests/**` callers of
  `ConnectorTestKit.Meters`.
- **Done when:** no static `IMeterFactory` or `Meter` is left in `tests/Kalla.Worker.Tests` (a search in the pull
  request); `FreshnessRulesTests` and the classes that collect metrics pass 20 of 20 with `--beside
  Kalla.Worker.Tests`; the classes it adds or changes pass 10 repeats. Closes #1288.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 4; #1288; `Microsoft.Extensions.Diagnostics.Testing`'s `MetricCollector` (checked against the
  package source, not memory).

### [x] K-19 The oversized upload on Kestrel reads the server's 413, not a broken pipe (#1323) (#1452)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 5. The test already sends with `Expect: 100-continue`; its client (`KestrelHost.CreateClient()`,
  `tests/Kalla.TestKit/KestrelHost.cs`) keeps `SocketsHttpHandler.Expect100ContinueTimeout` at its default of 1 s, after
  which it sends the body anyway. Either give the test's client a long `Expect100ContinueTimeout` (a parameter of
  `CreateClient`, or a handler of the test's own; a change in `Kalla.TestKit` makes `verify-local.sh` run every
  project, say so in the pull request), or catch the write failure and read the response the server sent. Check first,
  in the runtime's source, that a 413 arriving before the timeout stops the body from being sent. The 50 MB request that
  must pass stays as it is. No product change.
- **Paths:** `tests/Kalla.AdminApi.Tests/UploadEndpointsTests.cs`, `tests/Kalla.TestKit/KestrelHost.cs` if the
  client gets the parameter.
- **Done when:** the test passes 20 of 20 with `--beside Kalla.Worker.Tests`; a negative proof: with the timeout back
  at 1 s and the server's answer delayed past it (a test-only delay), the old failure comes back; the classes it adds or
  changes pass 10 repeats. Closes #1323.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 5; #1323; `SocketsHttpHandler.Expect100ContinueTimeout` in the .NET runtime's source.

### [x] A-46 Site-profile re-learning, the guardrail and proposals (connectors §5.6, *Applied automatically*, *Re-learning*) (#1404)

- **Do:** re-learn when a run report shows a quality drop (empty-root rate, boilerplate share or text yield moved by
  more than a threshold), at most weekly per host (`NextLearnAfter`); the check on the sample: no page loses more than
  10 % of its main-text words, no page ends empty, the boilerplate share does not rise. A passing profile is applied
  with its effects (§5.6 *Effects of a new version*: the `reprocess`, or the `sync` when `excludedTypes`, `identityRule`
  or `ignoreQueryParams` change); a failing one is stored `proposed` with the check result in `Sample`. The commands
  `approve-site-profile` (applies it, same effects) and `reject-site-profile` (`rejected`), with `decidedBy`, in
  `contracts/jobs/`; tune the thresholds on the fixture corpus.
- **Paths:** as A-45.
- **Done when:** a fixture redesign (the umea.se pages with a new root) triggers a re-learn; a lossy one is stored
  `proposed` with the words lost per page, empty pages and the boilerplate share before and after; `approve` applies it
  and enqueues the reprocess per source with live HTML on the host, `reject` leaves the applied version; a passing
  re-learn applies itself; a second trigger inside the week does nothing; to-verify #159 recorded with the thresholds.
- **Waits on:** A-45. B-101 (the admin side) waits on this item's command contracts.
- **Read:** connectors §5.6, §12.3; engine §12.2 (the plan for a new profile version); admin §4.5 (*Site profiles*),
  §4.7; to-verify #159.

### [x] A-47 Crawled legacy Office and RTF (Decisions "Parser"; postponed Z1) (#1405)

- **Do:** crawled and URL-list `.doc`, `.xls`, `.ppt` and `.rtf` no longer end `http.format_deferred`: they are
  downloaded and sent to the parser's LibreOffice route as uploads are (parser §4), with the same limits and error
  codes; the detect stage lets them through. `.eml` and `.msg` stay deferred until A-48.
- **Paths:** `src/Kalla.Worker*/**`, `src/parser/**` and `contracts/parser/**` only if the parser refuses them by
  origin, `tests/Kalla.Worker.Tests/**`, `tests/fixtures/**`.
- **Done when:** a crawl of a fixture host serving one file of each type indexes all four with their converted text and
  the legacy media type; an `.eml` still ends `http.format_deferred`; the parser's legacy tests unchanged.
- **Waits on:** A-44.
- **Read:** Decisions "Parser"; parser §3, §4; connectors §9.2; postponed Z1.

### [x] A-49 Macro-enabled Office files read as text (parser §3.1; Z1 decided 2026-11-29) (#1406)

- **Do:** `.docm`, `.xlsm` and `.pptm`, uploaded and crawled, go the way of `.docx`, `.xlsx` and `.pptx`: the parser
  writes a **macro-free copy** into the job directory (the package without `vbaProject.bin`, `vbaData.xml`, their
  signature parts and the relationships that name them, the main part's content type set to the plain format's), under
  the OOXML zip limits of §11, and converts the copy; nothing reads, decompiles or runs the removed parts. The result
  keeps `input.format` `docm`/`xlsm`/`pptm` with the warning `macros_removed`; the stored original is the file as
  received, ClamAV-scanned. `upload.macro_enabled` and the parser's `macro_enabled` reason go. **Archives stay
  refused** (`upload.archive`, `unsupported_format` `archive`), for uploads and crawls; nothing changes for them. The
  knowledge API never serves the original (no `download_url`, `content` 404 `content_not_served`): B-103.
- **Paths:** `src/parser/**`, `contracts/parser/**`, `src/Kalla.Worker*/**`, `tests/**` (a's), `tests/fixtures/**`.
- **Done when:** an uploaded and a crawled fixture of each of the three formats is indexed with the plain format's
  text and its macro-enabled media type; the malicious corpus's `.docm` is converted with a test that the VBA part's
  bytes are in no output and the part was never opened (parser §15.3); a zip upload still ends `unsupported`
  `upload.archive`; to-verify #188 recorded.
- **Waits on:** A-44.
- **Read:** parser §3, §3.1, §11, §15.3; connectors §9.2, §11; knowledge §3.5; to-verify #188.

### [x] A-50 The shared crawl frontier: claims, one request for every source (connectors §6.1, §6.2) (#1416)

- **Do:** `CrawlFrontier` one row per (level, URL) with the last response's facts, the per-source fields in
  `CrawlClaims` (B-100 added the table). **The re-key migration** (split from B-100): `CrawlFrontier` keyed
  (`Classification`, `UrlHash`), dropping `SourceId`, `RunId`, `Depth`, `Leaf`, `RemovalCheck` and
  `CK_CrawlFrontier_Depth`, with the Domain entity and EF model; development data is re-crawled (no backward
  compatibility). **The worker port** to frontier plus claims: `PostgresCrawlStore.cs` (about 13 statements, plus
  `FrontierColumns` and `ReadRow`), `CrawlSourceRunner.cs` (4), `EngineStore.cs` (3), `Runs.cs` (1),
  `SourceReruns.cs` (2), `UrlListSource.cs` (1), and the admin's EF reads in `RunContinuation.cs` and `RunProgress.cs`.
  `FetchUrl` (#228) is on neither table in the design; where it lives is A-50's call (#1135). Admission by the claims upsert of §6.2 (only claims new to the run come back, so `Admitted` and the
  page limit stay exact); the freshness window (`Settings.Crawl.FreshnessHours`, 12 h; 0 for manual and forced runs)
  serves a claim from the frontier's last response without a request; the `fetch` job writes the raw blob once and
  serves every open run's claim for its URL with that source's scope and depth, with the fact `fetch.shared` on a run
  item served by another run's request; the nav-link claim cache (LRU of 100k per run and instance). **Removal checks
  on the claim** (§6.2, *Removal checks*): `CrawlClaims.Listed` set by `MarkListed` and cleared, with `RemovalCheck`
  set at depth 0, when a complete listing no longer holds the URL; the claims upsert writes `RemovalCheck`; the `fetch`
  job reads the URL's open claims and sends `HEAD` (then `GET` if refused) only when every claim is a removal check,
  else the normal `GET`, answering each removal-check claim from that response (404/410 → that source's document
  `Gone`, 200 → reached); a redirect target from a removal check gets the source's flagged claim; a run's seed counts
  leave out its own flagged claims. The per-source batch top-up of §6.0 stays until A-51.
- **Paths:** `src/Kalla.Worker*/**`, `contracts/jobs/**`, `tests/Kalla.Worker.Tests/**`, `tests/Kalla.ContractTests/**`,
  and for the re-key `src/Kalla.Infrastructure/**`, `src/Kalla.Domain/**`, `src/Kalla.AdminApi/RunContinuation.cs`,
  `src/Kalla.AdminApi/RunProgress.cs`, `tests/Kalla.IntegrationTests/**`, `tests/Kalla.AdminApi.Tests/**`.
- **Done when:** the re-key migration applies on an empty and a seeded database; `CrawlFrontier`'s key is
  (`Classification`, `UrlHash`) and it has no `RemovalCheck`; the adapted tests pass (`ConnectorStoreTests`,
  `EngineCrawlTests`, `FetchUrlEngineTests`, `SourceEndpointsTests`, `IngestionSchemaTests` for the key and the depth
  check, `P1bSchemaPart3Tests` for `CrawlFrontier.RemovalCheck`); two crawl sources on one fixture host traversed in
  one window send one request per page, and the
  second source's run items carry `fetch.shared`; both runs' page counts exact; a URL fetched within 12 hours is served
  without a request, and a manual run fetches it; a URL that left one source's sitemap but is still in the other's is
  fetched once with `GET`, the first source's document `Gone` on a 404 and kept on a 200, and a URL that left both is
  checked with `HEAD`; the seed counts leave out flagged claims; the existing crawl, continue and deletion-guard tests
  pass.
- **Waits on:** A-44; B-100 (`CrawlClaims`, with `Listed` and `RemovalCheck`).
- **Read:** connectors §5.4, §6.0–§6.3 (§6.2 *Removal checks*); data-model §2.2 (`CrawlFrontier`, `CrawlClaims`,
  `CrawlRuns`); performance pass §3.6.

### [x] A-53 Adaptive embedding concurrency (processing §11, engine §18) (#1420)

- **Do:** the worker tracks the p95 latency of its embedding calls per minute against a baseline (the lowest
  per-minute p95 of the last 24 hours, floor 200 ms); above 2× the baseline, or on a `429` or a capacity refusal, it
  halves `embed` concurrency (min 1), else adds one per minute up to `Worker:Concurrency:embed`; the gauge
  `rag.embed.concurrency_limit`. The fleet-wide cap (`Embedding:GlobalMaxInFlight`, Redis) and the bulk-load share stay
  with the first multi-host deployment.
- **Paths:** `src/Kalla.Worker*/**`, `tests/Kalla.Worker.Tests/**`; the FakeGateway's embedding latency, if it needs a
  mode, through an `area:worker` issue.
- **Done when:** unit tests with a fake clock: latency over 2× the baseline halves the limit, recovery adds one per
  minute, a `429` halves it, it never exceeds the configured value or falls below 1; an integration test against the
  FakeGateway with added embedding latency shows the gauge falling and recovering.
- **Waits on:** A-44.
- **Read:** processing §11; engine §18; performance pass §3.9.

### [x] A-54 Renderer: a rendered page is one visit, its own subrequests a burst (connectors §8.3 *Politeness*; A-13) (#1422)

- **Do:** as connectors §8.3 *Politeness* (user, 2026-11-29): the main document is a `fetch` that takes the host's
  slot (§6.3); the page's own subrequests take no slot and go as the browser issues them, bounded per host by its
  connection cap and per page by `Render:MaxRequests` and `Render:MaxBytes`; when the page is done every host it sent
  a subrequest to gets `NextAllowedAt = greatest(NextAllowedAt, now() + interval)` (the interval includes
  `Crawl-delay`, which spaces visits, not subrequests); no burst on a host in back-off or paused (slots one by one, as
  before), a blocked host's refused; the guard, robots.txt, the method policy and the blocked-hosts list on every
  subrequest; cache hits and blocked requests cost nothing; `renderPerHost` unchanged; subrequest latencies feed
  `LatencyEwmaMs`. Every rendered host, municipal and external. Measured in A-13: ≈ 5.7 s a page at 1 req/s against
  ≈ 0.6 s in a browser.
- **Paths:** `src/Kalla.Worker*/**` (Connectors), `tests/Kalla.Worker.Tests/**`.
- **Done when:** on the fixture single-page app at 1 req/s a page renders in well under `Render:PageTimeout` with its
  subrequests not paced (page time measured again and recorded in `results/` beside A-13's); the next page on the
  host starts no earlier than the interval after the previous one finished; a `Crawl-delay` host spaces pages, not
  subrequests; a host in back-off gets no burst; a disallowed or blocked subrequest is still refused.
- **Waits on:** A-44.
- **Read:** connectors §6.3, §6.4, §8.3, §8.8; `results/a-item-a-13-live-…`.

### [x] B-101 Site-profile proposals in the admin (for A-46) (#1457)

- **Do:** admin §4.5's `POST /api/site-profiles/{id}/versions/{v}/approve` and `/reject` (`Admin`, the commands
  `approve-site-profile` and `reject-site-profile` with `decidedBy`, audited); the site-profile list and detail showing a
  proposal with its check result (words lost per sample page, empty pages, boilerplate share) and the before/after
  texts; Home's *Needs attention* row for site-profile proposals (platform admins); the source page's profile line with
  `learned` versions.
- **Paths:** `src/Kalla.AdminApi/**`, `contracts/admin/**`, `src/admin-ui/**` (not `src/platform/**`; the platform
  pages' part through an `area:admin` issue), `labels.ts`, `messages.ts`, `tests/**` (b's).
- **Done when:** API tests for approve and reject (roles, a version not `proposed` refused, the command enqueued); the
  attention item; Vitest for the proposal view; shown in a browser with a seeded proposal.
- **Waits on:** A-46 (the command contracts).
- **Read:** connectors §5.6; admin §4.5 (*Site profiles*), §4.7, §5.5.1, §5.8.
