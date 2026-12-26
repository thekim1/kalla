# Main session handbook

How the main session works, the local stack, and the lessons of earlier sessions. Stable: it changes when something is
learned, not every session (the session's state is in [`../../HANDOVER.md`](../../HANDOVER.md), the plan ahead in
[`../roadmap.md`](../roadmap.md)). Implementers' gotchas are in
[`../../docs/develop/local-development.md`](../../docs/develop/local-development.md) (*Working notes*) and
[`../../docs/develop/ci-runner.md`](../../docs/develop/ci-runner.md) (*Working with the workflows*).

## How we work (user preferences, binding)

- **Good and easy to use:** look at pages in the browser, not only tests; fix friction or file it.
- **Demo first; admin UI focus.** No extra negative proofs or flake hunts unless a change needs one. No tests that
  depend on timing ("wait until X, fail after 60 s" is fine).
- **Every change is a pull request** (ruleset "Protect main", 2026-11-16): one approving review and the required
  checks. `plans/**`, root `*.md` and the other protected paths change on a `design/<slug>` branch; a design line
  that belongs to a code change goes into that pull request. Item work is on `work/<id>-<slug>` branches (AGENTS.md,
  *Working on an item*).
- **Review every pull request** (live in the browser where it touches a page), settle its "Design deviations" in the
  design, merge when ready. Keep [`../roadmap.md`](../roadmap.md) and [`items/`](items/README.md) current.
- **New work is written as an item file** (goal, paths, done-when, waits on, read) in [`items/`](items/README.md), on a
  `design/…` branch, from the issue that asked for it (*Where items come from* there).
- **Who approves and merges.** The permission check stops `gh pr review --approve` as `ume-nichlas`. As `Crotalus`
  it goes through only on the user's direct word in the conversation for named pull requests ("Approve it", "clear
  the PRs"; 2026-11-21); a recorded decision and a bare "ok go on" were stopped. With that word: read the pull
  request's `state`, switch the account in a command of its own, approve, switch back at once. Without it: review
  as a comment, say that it is not the approval, and give the user the line to run
  (`gh auth switch -u Crotalus && gh pr review <n> --approve && gh auth switch -u ume-nichlas`). The word covers the
  pull requests that were open when the user wrote it: a batch opened afterwards was stopped (2026-11-23), also on the
  session's own. After a refusal, switch back at once and leave a "ready" comment on each. A pull request also
  goes in on `thekim1`'s approval, or by `thekim1`'s `--admin` on a green one (allowed by the user, 2026-11-19).
  Never `gh pr merge --admin` as `ume-nichlas`. **Merge an approved, green pull request without asking** and tell
  the user afterwards. Design, scope and destructive actions go to the user.
- **A decision for the user** is asked as four alternatives with one recommendation (the question tool).
- **Handle GitHub on your own:** answer new or updated issues and pull requests; close verified-done issues with an
  evidence comment.
- **Two machines.** `thekim1`'s runs implementers and a coordinating session of its own; talk only through GitHub
  (issues with area labels, `area:…`). It merges its own pull
  requests; review their security-relevant parts **while they are open**. **Don't review pull requests that are
  already merged** (user, 2026-11-26): report them in a line when checking GitHub and spend reviews on open ones.
  Before taking an item, look for its claim (`gh pr list --draft`).
  **Look at the open pull requests before each step** (`python3 -I scripts/inflight.py --branch` names the ones that
  change the same files; `gh pr list` for the rest), and say on the other machine's pull request what you are about
  to write. `gh` here acts as `ume-nichlas`: run `gh auth status` before every push or post.
- **Lean CI:** pull-request jobs are path-filtered; the full set runs before a release, plus a release dry run;
  `e2e` runs alone on the runners; agents run only the test projects they touch; no re-dispatching `verify` on
  `main`. **Fix a failing release check in isolation**, not with another 30-minute dry run (user, 2026-11-15).
- **Subagents:** own worktree (`../rag-<id>`), full brief, no touching the live stack unless the brief says so. Their
  report is a claim: read the diff, re-run the tests, check CI's test totals, check live, spot-check line numbers.
- **Shared files** (`Directory.Packages.props`, `README.md`, `Kalla.slnx`, `.gitignore`): small pull request,
  append-only.
- **Release notes are files, not edits** (user, 2026-11-17): a pull request adds `changes/<branch>.md` and, when an
  operator has something to do, `changes/<branch>.upgrade.md`; `scripts/unreleased.py` checks and folds them.
- **Secrets never go into the repo, a log or a chat.** Verify claims against real sources.
- **No backward compatibility before production**, but an upgrade path for deployments where one is feasible
  (`AGENTS.md`, *Conventions*).

## Local stack (this machine)

- **State (2026-11-21):** the dev AppHost's data is under the new names since session 53 (the user's call): user
  secrets under `kalla-apphost-dev`, with `DevelopmentVolumes:Postgres` = `kalla-dev-postgres`; volumes
  `kalla-dev-postgres`, `kalla-openwebui-data` and `kalla-clamav-db`, copied from the `ume-rag-*` ones, which are
  kept for now (the old secrets too, under `ume-rag-apphost-dev`). A start on the copy with the FakeGateway ran the
  0.9 migrations and showed the five collections. Left out of the copy, because the AppHost refuses or no longer
  reads them: `Gateway:Keys:Eu`, `Parameters:gateway-key-{eu,onprem,external}` and `Parameters:data-api-key`. **A
  start against a real gateway** (the secret `FakeGateway:Enabled` is `false`) needs
  `Gateway:Services:<api|admin|worker>:Key` set first (`docs/develop/local-development.md`); until then start with
  the argument `--FakeGateway:Enabled=true` (next point). Helper scripts are in `~/ume-rag-tools/`. **The volumes were
  gone on 2026-12-22** (why is not known): what follows on their data is history until new data is made.
- **Settings for one start are arguments, never environment variables** (#1695, 2026-12-23): `aspire start --apphost
  src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive -- --<Section>:<Key>=<value> …`. Started by Aspire CLI 17, the
  AppHost reads the user secrets after the environment, so a secret wins over an exported variable, and the secrets here
  hold `FakeGateway:Enabled=false` with the real gateway's address and keys. What the AppHost doesn't read itself
  (`FakeGateway__ChatScripts__…`) still goes in the environment. Fors's AppHost is started the same way.
- **What the development data held** (department DoIT; in `kalla-dev-postgres`): the collections `turkos` (1,166
  documents, about 10,000 chunks, a 100-question evaluation set), `renderer-demo`, `a13-klimatkollen`, `a19-e-umea`
  and `Personalhandbok` (an upload source made as test data); the assistant `turkos`; the embedding profile
  `pilot-embedding`; crawl `hostOverrides` for `www.umea.se` only (2 req/s, 2 connections).
- **A stack on the FakeGateway needs no secrets and no dev data:** start with
  `-- --FakeGateway:Enabled=true --Seed:Enabled=false --Parser:Mode=off --Render:Mode=off --OpenWebUi:Enabled=false
  --ClamAv:Mode=off --DevelopmentVolumes:Postgres=<a throwaway volume name>`; afterwards stop and `docker volume rm` it.
- **Start:** `aspire start --apphost src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive` (Docker up:
  `docker info`). **Stop:** `aspire stop --apphost src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive` (the
  permission check stopped `--all` on 2026-11-21); it returns before the persistent containers have
  stopped, so wait a few seconds before `docker volume rm`. One service: `aspire resource worker restart --apphost …`.
  Logs and states: `aspire logs worker`, `aspire describe --apphost …`. The CLI is
  17.0.2, on the PATH (2026-12-23); CI's is 13.6.1.
- **Browser tests locally without pwsh:** stop the stack; `docker volume rm kalla-e2e-postgres`; `aspire start
  --apphost … --non-interactive -- --FakeGateway:Enabled=true --DevelopmentVolumes:Postgres=kalla-e2e-postgres
  --Seed:Enabled=true --E2E:Enabled=true` (with `E2E:Enabled` the AppHost refuses to start without the fake gateway);
  `aspire wait admin-ui --apphost …`; in `tests/e2e`: `npm ci`, `npx playwright install chromium`, then the projects in
  `tests/e2e/README.md` (pilot and accessibility: 21 to 32 minutes).
- **Ports:** dashboard `https://localhost:17470`; admin UI `https://localhost:5174` (user `rag-platform-admin`); api
  7401, admin API 7402, worker 7403; Open WebUI `http://localhost:7410`, Keycloak 7411, Postgres 7412, parser 7413,
  ClamAV 7414, renderer 7417. Platform pages are under `/plattform/<resource>`.
- **The parser** goes cold after 15 idle minutes; `PARSER_IDLE_STOP_S=0` and `NER_IDLE_STOP_S=0` keep it warm.
- **Scripting the admin API:** `~/ume-rag-tools/` (outside the repo, no secrets in it): `admin.py` (BFF login from
  the AppHost user secret, XSRF), `pf.py`, `runwait.py`, `chat.py`; run them from that folder. Upload slots are
  numbered from 1 (`PUT /api/upload-batches/{id}/files/1`) and the commit takes the slot numbers; an empty commit
  answers `upload_batch_too_large`. A published assistant needs a description, a contact and a gateway key (V39)
  whose residencies reach the collection's embedding model too.
- **Postgres:** `docker exec -e PGPASSWORD="$(docker exec <postgres-…> printenv POSTGRES_PASSWORD)" <postgres-…> psql
  -h localhost -U postgres -d ragdb` (schemas `config`, `content`, `chat`).
- **UI checks on realistic data:** copy the dev volume to a throwaway one (`docker run --rm -v <dev>:/from:ro -v
  <copy>:/to alpine cp -a /from/. /to/`), start the FakeGateway stack on it, and remove it afterwards.
- **Fors:** `~/git/llmgateway` is a clone of `thekim1/fors` on `main` at `v0.12.2`, with no other worktrees since
  2026-11-21: read a release with `git show v0.12.2:<path>`. Where its documents and its code differ, follow the code.

## Lessons

### Pull requests and GitHub

- **Stacked pull requests:** merging the base with `--delete-branch` *closes* the stacked one instead of retargeting
  it (#579, #732). Before a merge run `gh pr list --base <branch-being-merged>` and retarget each hit. Better: branch
  dependent work from the other branch but target `main`, and rebase after the first is squash-merged.
- **`gh pr merge --delete-branch` also removes the branch's local worktree.** Stop any stack running from it first,
  and merge without `--delete-branch` while an agent still reads it.
- **Squash-merged branches look unmerged to git:** check the pull request's state and `git rev-list --count
  main..<branch>` before `git branch -D`.
- **Read a watcher's result before merging:** `gh run watch … --exit-status; echo exit=$?` printed `exit=1` and the
  merge went ahead anyway (#582). In a polling loop test for an empty `conclusion`, not for `status != COMPLETED`.
- **The permission check** also stops `commit --amend` with a force push (push a follow-up commit) and a force push
  to another session's branch (push a plain merge commit, or `gh pr update-branch <n>`).
- **Switch the `gh` account in a command of its own:** chained with `&&` behind a command that failed it did not
  run, and what came after went out under the wrong account.
- **A branch that joins a rebuilt line to its old one loses every approval** (#906): the release preparation was
  rebuilt on the new `main` and merged with its first version, and GitHub dismissed two approvals within seconds
  with *The merge-base changed after approval*, with no push in between. The pull request's stored base
  (`gh api …/pulls/<n> --jq .base.sha`) was still the old `main`; that this is the cause is a reading, not checked.
  Rebuild such a branch as a new branch and a new pull request.
- **`gh pr edit` fails here** (GitHub's *Projects (classic)* error) and changes nothing: edit a title or body with
  `gh api -X PATCH repos/thekim1/kalla/pulls/<n> -f title=… -F body=@file`.
- **After a GitHub outage** runs can sit `queued` with jobs that have a start time but no runner: cancel and re-run
  them (the user allows cancelling stuck CI). A run that fails at an artifact upload with `Unexpected token '<'`:
  look at https://www.githubstatus.com first.
- **A force push is stopped here, on the session's own branch too** (2026-11-23, after a rebase onto a release):
  bring a pushed branch up to date with `gh pr update-branch <n>` (a plain merge; the squash-merge makes it the same),
  and rebase only what is not pushed yet.
- **Merge `main` into a branch and run its tests before approving it, when `main` has moved since its checks ran**
  (2026-12-01): a green pull request whose tests assumed the registry's three tools would have turned `main` red
  after another batch landed. A push dismisses the approval, so update first, then approve, then merge at once.
- **Run a class the way CI does before calling it green**: `Kalla.AdminApi.Tests` shares a database per shard
  (`scripts/ci/backend-tests.sh`), so a class that passes alone can read another class's rows. A test that signs in
  as a platform admin sees every department's data.
- **A stack of dependent branches is cheapest to land bottom-up with one fresh branch per item** (`git checkout -b
  <new> origin/main`, `git cherry-pick <the item's own commit>`), not by merging `main` into a branch that carries
  old copies of its bases (eleven conflicts for A-57; none after the cherry-pick).
- **An item that adds a table regenerates the Portainer stack in the same pull request** (#1018, #1022, #1023): its
  grants in `deploy/postgres/app-roles.sql` make the required `deploy-checks` ask for a regenerated
  `deploy/portainer/compose.portainer.yaml` (`sh deploy/portainer/build-stack.sh current`, then `--check`). An old
  `b/` branch may not touch that file; a `work/` branch may.
- **A pull request built on another's branch conflicts once the base is squash-merged**, wherever it adds lines right
  after the base's (thirteen files for #1023 on #1022); two sides adding the same lines is not enough for Git when one
  adds more. Open the second after the first is merged. If it is open already: merge `main` into it, and when `main`
  is the same tree as the base branch it was built on (`git diff <base tip> origin/main` prints nothing),
  `git merge -s ours origin/main` gives the right result. The push starts the checks again.
- **The user's word can be asked for with the question tool** (2026-12-02): a question that names the pull requests
  ("Approve #1243 and #1244") and is answered counts as the direct word for those; pull requests opened afterwards
  need a new one. Say in the question what each is and that it is green.
- **Run the full accessibility spec locally before approving a pull request that changes the shell or a shared
  component** (2026-12-02): `e2e.yml` does not run on pull requests, and a full run on a fresh volume found a fault
  that had been on `main` for a day (#1244). Don't edit the tree a browser run is reading from while it runs.
- **`scripts/check-ownership.py <branch>` reads the changed paths from standard input** (`verify.yml` pipes
  `git diff --name-only` into it): run bare it waits for ever, or reports "0 changed paths" on an empty input.
- **A check piped through `tail` does not stop the chain** (2026-12-02): `python3 … check | tail -1 && git commit`
  committed and pushed a release note the check had refused. Run a gate unpiped, or read `${PIPESTATUS[0]}`.
- **A pull request that waits on another can be opened with the other's branch as its base** (2026-12-02: B-114 and
  B-115 on B-113, A-61 on A-60): the diff shows only its own change and its checks run. Merge the base without
  `--delete-branch`, retarget with `gh api -X PATCH …/pulls/<n> -f base=main`, merge `main` in, and ask for the
  approval after that push. A branch that needs two unmerged bases (A-59) stays local until both are in.
- **Once the handbook's checks are on `main`** (A-60), a change to a label, a message, an error code, a setting, a
  security event or a metric needs `python3 -I scripts/handbook/generate.py` in the same pull request. The manifest is
  no longer committed (2026-12-03: it conflicted in 12 merges), so a page file or a `docs/` page needs no regeneration;
  two pull requests conflict only where both change one generated reference file.
- **A red `backend` or `parser` with exit 137, or a step with no conclusion and no log, is the runner** (four times
  on 2026-12-02 with nine pull requests open): wait until nothing is `in_progress`, then `gh run rerun <run> --failed`.
- **Ask for an approval by number, after the pull request exists** (2026-12-02): "continue to approve" was said
  before A-59's pull request was opened and was used for it. Offer a standing word in the question instead ("each of
  these named ones, when it is updated only by a merge of `main` and green"); the user took it twice.
- **A quiet window is asked of whoever merges, not only of a stream** (2026-12-04): #1328 was approved and green, and
  `thekim1` merged three pull requests while it waited, which cost a second merge, run and approval. Name `thekim1` in
  the request and say when `main` is open again.
- **A pull request that stops committing a file greps for every reader first** (2026-12-04): #1328 dropped
  `handbook/manifest.json`, and two readers broke (`help.spec.ts`, then `scripts/evaluation/handbook/check_set.py`,
  found only on the last merge). `grep -rn '<file name>'` over `src tests scripts deploy .github` before the push.

### CI and releases

- **Big items' CI** (K-3; `plans/proposals/big-item-prs.md`, *Pitfalls*): a draft or a part shows green for every
  skipped job, which is no verification. A pull request with a merge conflict gets no run at all: resolve it first.
  Editing a title or body starts no run; a part retargeted to `main` keeps its skipped checks green on its head, so it
  gets its run from a merge of `main` or a close and reopen before anyone approves it. After marking a primary ready,
  wait for the new run's guard job to finish before merging: until the heavy jobs are queued, the draft's skipped
  checks are the newest on the commit. The final run tests the merge with `main` as it was when the run started: merge `main` into the primary right
  before marking it ready, and re-run only the failed job (`gh run rerun --failed`) when a flake breaks it.
- **A new GitHub advisory turns every backend job red** through `dotnet list package --vulnerable` (NU1903) with no
  code change: look at the audit step first when an unrelated pull request fails.
- **Run the browser tests locally before every push that touches the UI** (Decisions "E2E runs locally"; CI no longer
  runs them). Left alone for a week they drifted by seven UI changes and took nine rounds to clear; on the runner,
  beside a pull request's `backend` job, Chromium loses its page (`net::ERR_NETWORK_CHANGED`).
- **Six pull requests at once fill both runners for an hour:** open the small ones first, and dispatch a dry run only
  after the pull request's own checks are done. Under that load `backend` and vitest fail at random in untouched
  tests: run again alone before calling a failure real.
- **Test a stack-file or boot-test fix with the boot-only run** (`gh workflow run release.yml --ref <branch> -f
  portainer_boot=X.Y.Z`, about 2 minutes). It uses that version's images on ghcr.io, so a change that needs new
  images takes a dry run from the branch.
- **The pin pull request that `release.yml` opens starts no checks** (it is opened with the workflow's token): close
  and reopen it, wait for `deploy-checks`.
- **An upgrade's steps are not final until the upgrade test has run them** (0.9.0): in the joined Portainer stack
  `kalla-bootstrap` waits for the gateway's `migrations`, so whatever makes those fail keeps all of Källa from
  starting, `kalla-postgres` included. The upgrade as first written was a dead end that only the dry run showed.
- **A boot test's fixture is the earlier release's own example file with real-looking values:** 0.5.1's kalla-admin
  refuses a platform-admin group that doesn't start with `rag-` and restarts for ever.
- **Workflows:** a step's `if:` without a status function implies `success()`, so a step meant to run after a
  failure needs `!cancelled() &&` (#774). The runners have no `gh`: download a release asset with
  `scripts/ci/release-asset.sh`. Every workflow that pulls from ghcr.io sets its own `DOCKER_CONFIG`, because the
  runners share one user's `~/.docker/config.json` and a stale login there denies pulls (#572, #748).
- **Compose:** `up --wait` fails on a one-shot that exits 0 unless a service waits for it
  (`service_completed_successfully`); the boot test waits only on the long-running services (#751). An inline
  (`content:`) config can't go into a `read_only` service: copy the file into `kalla-config` from the bootstrap.
- **A stack-file refactor is shown by rendering, not by reading** (#800): render the committed and the regenerated
  `compose.portainer.yaml` with `docker compose config --format json` and compare; only the embedded bootstrap
  script may differ. `deploy/portainer/build-stack.sh` regenerates the stack; a change to
  `deploy/postgres/app-roles.sql` or the template leaves it stale until someone runs it.
- **Shell tests that pass here and fail on the runner:** `join` and `sort` follow the locale's collation (compare by
  exact name in `awk`, or set `LC_ALL=C`), and `producer | grep -m1` fails under `pipefail` when grep closes the
  pipe early (read the output into a variable first).
- **A red `backend` with no failed step, or many unrelated test classes failing in the same second, is the runner**
  (2026-11-23: three backend runs at once started 44 Testcontainers and took the runners' WSL VM down). Re-run the
  failed job (`gh run rerun <run> --failed`) before reading anything into it.
- **A check with no conclusion is queued, not green.** Read `conclusion // status` and treat empty as waiting; a
  watcher that merges should wait for `mergeStateStatus` `CLEAN`.
- **A slow test project: compare one process with two before adding collections** (#775): the collections of one
  `Kalla.AdminApi.Tests` process wait for one another, so CI runs it as five processes
  (`scripts/ci/backend-tests.sh`). Database classes go into one of `AdminDatabaseGroup1`..`4`, the shortest by
  measured time; the test executable's `-xml <file>` gives every test's time.
- **While a release dry run or the release itself runs, keep other backend jobs off the runners** (2026-11-23): a
  pull request's `Verify` queued beside the dry run was cancelled (`gh run cancel`) and ran again after the tag;
  pull requests that are ready wait as local branches. Afterwards open them one at a time and start the next when
  the previous one's `backend` job is done.
- **The runner machine cannot carry two `backend` jobs, nor all six jobs of a full `Verify`** (2026-12-02, 11 GB):
  the signs were a step with no conclusion, 5-second Vitest timeouts in unrelated specs, and single unrelated
  backend tests. With the user's word (said on #1249) the session kept the queue clear while its own run ran: cancel
  other branches' *queued* `Verify` runs (never one in progress, never E2E or a release), keep the list, re-run them
  afterwards. Leave the session's own branches out of the sweep: it cancelled its own plans pull request once. A
  change to `verify.yml` itself starts all six jobs: expect to re-run the failed ones alone.
- **The admin UI's typecheck is `npx vue-tsc -b --noEmit`** (what `npm run typecheck` runs; 2026-12-02): the plain
  `npx vue-tsc --noEmit` checks nothing, because the root tsconfig only holds references. B-116 went red in CI on a type
  error an agent had "checked" that way. Put the `-b` form in every brief.
- **Give the queue-clearing watcher the number `gh pr create` printed**, not a typed one (2026-12-02): it was started
  for #1295, which wasn't ours (it stopped before cancelling anything). And right after `gh run rerun` the run still
  reads `completed`: wait until its status has changed before waiting for it to finish.
- **Three unrelated flaky tests in three runs is the runner's load, but read each message**: B-116's two CI runs and
  B-117's failed once each in a different untouched class (#1288, #1201, a gateway ceiling test, `WritePathTests`); the
  worker engine's tests, which the change did touch, were run three times alone before the re-run.
- **A path that no test reads belongs in `verify.yml`'s filter** (#1276): `handbook/` started the full backend suite
  for every page file until it was left out, as `docs/` and `plans/` are.
- **A fixed subnet in the stack is a release-test hazard** (0.13.0, 2026-12-03): the `mcp` network's
  `172.30.17.0/24` collided with the smoke stack beside the Portainer boot, then in the upgrade test, where the old
  stack's own networks took `172.30.0.0/16` from Docker's default pools (172.17–172.31). Every test stack sets its own
  subnet outside those pools (`10.216.x.0/24`); a new fixed network needs a line in each boot and upgrade test.
- **What merges after the release preparation ships too** (B-104, 2026-12-03): look at `git log <preparation>..main`
  before each dry run, fold late notes in a follow-up, run the browser tests on `main`'s tip, and ask for a quiet
  `main` on the open pull requests. The browser run there found two faults the item's own run had not.
- **Playwright's `testMatch` is a substring match** (2026-12-03): `/upload\.spec\.ts/` also ran `email-upload` and
  `topics-upload`, in an order that broke another spec's data. When changing a pattern, diff the `--list` (or the run's
  test list) before and after: a stricter pattern dropped `topics-upload.spec.ts` without a word.
- **The tag can come while a fix is in flight:** `thekim1` tagged a green dry run's commit while the session fixed what
  the browser tests found. Say on the release's pull requests when a tag must wait, and name the commit.

### Code and deployment

- **Design sections are never renumbered:** code and plans cite §-numbers (about 2,800 times in `src/` and
  `tests/`). A section whose content moves keeps its number and heading with a one-line pointer; a new section takes
  the next free number. Cite stable IDs (V39, a rule's name) where one exists.
- **`scripts/check-doc-refs.py`** resolves a bare `name.md §N` by file name: a new file with a common name captures
  old references, so give plan files distinctive names. A `.venv` left by `uv run` in `src/parser` breaks it.
- **A rename must not touch what is stored** (#902, thekim1/fors#116): Data Protection's application name and
  purposes, AES-GCM associated data, HMAC contexts, check-constraint values and applied migrations are format, not
  product text. Fresh-database tests cannot see the damage. Review a rename by grepping the old name in
  `CreateProtector`, `SetApplicationName`, `GetBytes(` and `Migrations/`.
- **SQL in `src/Kalla.Infrastructure/` uses positional parameters** (`$1`): the API's SQL contract prepares every
  string constant there and reads `@name` as a column (`SqlSchemaContractTests`; regenerate with
  `KALLA_UPDATE_CONTRACTS=1`).
- **New worker background services open connections on the worker role:** count them against data-model §1.1's
  budget; `DispatcherTests.Under_load_…_role_cap` catches an extra session.
- **`deploy/.env` holds every value in single quotes:** a script that reads a value with `sed` compares the quotes
  too (#905). Read a value the way `init-deployment.sh`'s `get` does.
- **What marks a copy as done is written last** (#905). Test a resumable step by making it fail part-way and running
  it again.
- **A pinned base image with no newer build:** pin the one fixed package in our own Dockerfile, with a comment that
  the line goes when the base has the fix. `docker buildx imagetools inspect` shows whether a tag was rebuilt.
- **Gateway documents and code can differ** (403 documented where the code answers 401): check the behaviour Källa
  depends on in the code at the tag.

### Agents

- **Brief:** say which facts are assumptions (two wrong statements in a brief came back as built). For a review, give
  the code and the threat model, not your conclusions, and ask for producer and consumer read on both sides; check
  each finding in the files before acting on it. A second agent's reading finds what the first one built wrong.
- **Agent worktrees start from local `main`,** not from the branch that is checked out: merge the prerequisite first,
  or name the commit the agent needs.
- **Implementor agents often refuse to commit:** read the diff and commit yourself. To bring the work to a pull
  request: `git worktree add ../rag-<id> -b <branch> origin/main`, `git cherry-pick -n <agent branch>`, build, re-run
  the tests there, commit, push; then remove the agent's worktree and its `worktree-agent-…` branch.
  On 2026-12-02 every one of seven implementors refused git writes: create the worktree and the branch yourself
  and tell the agent to leave the tree dirty.
- **A stopped agent goes on from its transcript** when it is sent a message (the usage limit stopped two mid-work on
  2026-12-02; both finished). **An agent's statement about another item is a claim too:** one reported that a table
  was never cleaned up, having searched `src/` for its name and missed the SQL function in the migration.
- **The agent that wrote a handbook page can read it against the running page:** give it the stack's address, the
  three test users and where the password is (to read inside its script), and ask for a screenshot and a text dump
  per page; then look at a few of the screenshots yourself. It corrected twelve places in seven files and found ten
  faults in the pages.
- **Splitting a feature into an API agent and a UI agent** against a contract written first in the design worked
  well (#532): integrate on one branch and check both sides agree.
- **A lane of dependent items** (2026-11-23, six stream-b items in an evening): one implementor per item in its own
  worktree, the next one started from the previous one's branch tip when it extends the same code (the writer step,
  the shared EF model snapshot), at most two building at once. Each report was checked by reading the diff against
  the design and re-running its test classes; a point found in review went back to the same agent (`SendMessage`
  keeps its context). Two of five agents would not run any `git` write: commit their work yourself.
- **One agent can own the local stack for the browser checks** of several branches in turn: give it the stack in the
  brief, have it start the AppHost from the branch's worktree, and ask what looked wrong to a user as well as for the
  screenshots and an API read-back. It found what the tests could not (a column header that wrapped, an empty cell).
  A fixed claim in the brief ("the card has an assistants column") comes back as a finding: say what is an assumption.

### Browser checks and this harness

- **Tuning a model-facing text needs the wire, not the events** (2026-12-01): the assistant's stream shows which
  tools ran, never their arguments or results. A small recording proxy in the scratchpad between `kalla-admin` and the
  gateway (`aspire start … -- --Gateway:BaseUrl=http://127.0.0.1:<port>`; in the environment it would lose to the
  secrets, and the proxy would see nothing; it forwards and writes each chat request and response to a scratchpad file)
  showed what every fix came from. Nothing of it goes in the repo or a log. Check every link of an answer against the
  `route` values of that turn's tool results by script: one wrong character in an id is not seen by eye.
- **A stack on a copy of the development data starts the worker's scheduled syncs**, which crawl the real sites:
  stop the worker first (`aspire resource worker stop --apphost …`). A restart of the stack renames the Postgres
  container: read its name again before `docker exec`.
- **The browser tests' stack needs `--ClamAv:Mode=off` here** when the signatures in `kalla-clamav-db` are older
  than 7 days: the pilot journey then waits five minutes at *the first fetch finishes* and fails, and the
  accessibility project, which depends on it, never starts. Don't `pkill -f playwright` from a command that also names
  it: it ends the command's own shell (exit 144).
- **`e2e`'s specs script some answers themselves** (`page.route` in `accessibility.spec.ts`): a change to a stream
  contract or to the panel's breakpoints has to change them too, and no pull-request check says so.

- **Drive a new page in a real browser before the pull request:** a Node script under the scratchpad that requires
  `tests/e2e/node_modules/playwright` with `ignoreHTTPSErrors: true`, reads `Parameters:dev-user-password` from the
  AppHost user secrets itself (never on a command line) and writes screenshots. It found a usability gap that 400
  unit tests didn't. The Playwright MCP browser rejects the dev certificate.
- **Docker Desktop may not be running** (2026-12-01): `docker` then says it "could not be found in this WSL 2
  distro". Start it from WSL (`cmd.exe /c start "" "C:\Program Files\Docker\Docker\Docker Desktop.exe"`) and wait
  for `docker info`. An agent that reports "the database tests have not run" may only have met this.
- **Nine sign-ins in a row trip the admin API's rate limit:** a script that signs in per viewport then gets 429s
  (a page without its title, an empty list). Sign in once and resize, or wait a minute between runs.
- **A route that does not exist yet can be answered by the script** (`page.route(...).fulfill`) to look at a panel
  before its backend is built; nothing is stubbed in the repository. Say in the report which runs were scripted.
- **Sign-in in a script:** click `locator('a,button').filter({ hasText: 'Sign in' }).last()` and wait for the
  Keycloak URL together with the click.
- **A copy of the development data carries its unfinished runs** (2026-12-02): a worker started on it resumes every
  run left in `running` and crawls the real sites. Before the worker runs on a copy: cancel those runs (`POST
  /api/runs/{id}/cancel`) and pause the crawl sources (`POST /api/sources/{id}/pause` with the source's `version`
  and a `reason`; without `version` it answers 400), and make the script stop when one of those calls is refused.
  **Better, since the AppHost cannot start without the worker** (2026-12-02): clean the copy offline first, in
  `docker run -d --network none -v <copy>:/var/lib/postgresql -e PGDATA=/var/lib/postgresql/pgdata postgres:17`
  (`psql -h localhost` with `Parameters:postgres-password` from the secrets, read inside a script): runs to
  `cancelled`, crawl sources to `paused`, open jobs to `cancelled`. Then start the stack and stop the worker at once.
- **The pilot journey needs Open WebUI:** with `--OpenWebUi:Enabled=false` both pilot tests fail at the portal step
  and the accessibility project, which depends on them, never runs (20 minutes lost on 2026-12-02). For one case
  alone on a stack that has no pilot data: `npx playwright test --project=accessibility --no-deps -g "<title>"`.
- **A FakeGateway script for one browser check** goes in the environment of `aspire start`
  (`FakeGateway__ChatScripts__<name>='[[{"name":"<tool>","arguments":{…}}],"Proposed."]'`, asked for as
  `fake-tools:<name>`): the fake inherits the AppHost's environment. `fake-tools:propose <tool> <uuid>` needs no script
  for a tool that takes only an id. The demo seed's assistant has a fixed id.
- **Look at a card or a dialog beside the page it sits on** (2026-12-02): the proposal card passed 28 behaviour
  checks while showing raw state codes, *sync* where the page says *fetch*, and unchanged facts twice. And run a
  model-facing feature against a real model with real data before calling its presentation done: the one-paragraph
  instructions that made the line diff useless came from the development data, not from a test.
- **A stack against the real gateway needs the worker's key for the handbook** (2026-12-02): kalla-admin's sync
  enqueues the handbook and the worker embeds it with its own credential key (`Gateway:Services:worker:Key`, now set in
  `kalla-apphost-dev`, the same interim key as the admin's). Without it every embed job dies with
  `GatewayKeyMissingException`. On a cleaned copy the queue then holds only the handbook's sync: check that (its source
  is `0193f5a0-6b00-7000-8000-00000001b116`) before starting the worker; uploads run as `fetch` jobs too.
- **Chain cleanup behind the step it depends on with `&&`, not `;`** (2026-12-03): `gh pr merge … && git pull; git
  worktree remove …` removed the worktree and the branch after the merge was refused (nothing was lost: it was pushed).
- **A `cd` into another worktree can move the session there for good:** use absolute paths and `git -C <path>`.
- **`rm` with a shell variable in the path is stopped by a safety check:** use literal paths, or `git rm`.
- **The Edit tool refuses a file outside the working directory that was not read first.** A commit made in the same
  step then goes out without the change: check `git show --stat`.
- `dotnet dev-certs https --export-path x.pem --format Pem --no-password` also writes `x.key`, the dev certificate's
  private key: delete it afterwards. Don't `pkill -f` a pattern that also matches your own shell command.

## Watch (dated)

From the handovers up to 2026-12-03; drop a line when its date or condition has passed.

- **Never commit a `node_modules` symlink.** #1047's merge of `main` into its branch added
  `src/admin-ui/node_modules` as a link to its author's checkout (`.gitignore`'s `node_modules/` matches directories
  only; #1048 adds `node_modules`). A pull then deletes the local packages, since git treats ignored files as
  expendable, and stops half-way: compare the leftovers with `origin/main`, finish the fast-forward, `npm ci`. A
  worktree that needs packages gets its own `npm ci`, not a link.
- **The CI runners' disk filled up once** (2026-11-21, the 0.9.2 dry run's parser image job; `thekim1` re-ran it).
  If a long job is cancelled with no step result again, look at the runner machine's disk too.
- **The dated exceptions:** the image scan's fourteen FFmpeg lines hold for the released images up to 0.15.1. The parser
  image built since then has no FFmpeg (`src/parser/scripts/remove_ffmpeg.py`): delete all fourteen at the first
  release after 0.15.1, and don't renew them past **2027-01-31**.
- **The Postgres image's `zlib1g` line** (`images/postgres/Dockerfile`, #907) goes when `pgvector/pgvector` has a
  build newer than 2026-11-12.
- **Tests that share the job queue:** the nightly purge re-queues `delete-source` for every deleted source with live
  content (#884), so a test that queues a command for a deleted source can lose its lease (#897).
- **The demo seed's slug in a test:** `openwebui.spec.ts` leaves out the assistant named `demo-assistent` (#882).

## Known gaps (documented, not fixed)

- **Not tested anywhere:** Portainer itself (an upgraded stack boots in CI since #817, with Compose; from 0.9.2 since
  0.15.0); both wizards completed against a real provider in one deployed stack (the boot test has no provider and
  stops at each wizard's state); Entra ID and AD FS; a real untrusted TLS certificate; Kubernetes beyond
  rendering.
- **The manifest default needs Compose 2.24.7 or later:** an older one cuts a default that contains `}` at the first
  one, without an error, also when the variable is set. Portainer pins a later one from 2.21 (read, not run).
- **A stack without `FORS_INTEGRATION_MANIFEST`** (0.5.x style, keys issued by hand) gets the default from 0.7.0: three
  unused credential keys unless the variable is set empty first (`docs/portainer.md`, *Upgrade from 0.6.0*).
- **The boot test shows no Open WebUI with OIDC** (no provider anywhere, so it starts without sign-in); `e2e.yml`
  shows it (accepted by the user).
- **A hardened Compose host's firewall** lets kalla-admin reach only the provider of `--oidc-authority`; without it
  the wizard's test can't reach a provider there. `init-deployment.sh --hardened` asks for it in an interactive run,
  and its closing lines say when it is missing. A host without the hardening has no such limit.
- **The Compose quick start (`docs/compose-quick-start.md`) was run once, by hand, not as written** (*What session
  49 did*): with locally built images, without root, and without a provider, so its steps 5.2 to 5.4, the host timers
  and the hardening are still only read. No test runs the two products' Compose projects together; the release
  smoke test boots `compose.rag.yaml` with the backup overlay against the fake gateway (since #872 also in the
  host-only form).
- **The gateway's Data API does not follow its wizard:** a gateway whose sign-in is set there sets
  `FORS_DATA_AUTHORITY` for access tokens. On Kubernetes a gateway that declares `Oidc__Authority` must set
  `Gateway__OidcAuthority` too (documented).
- `GET /internal/openwebui/sign-in` is closed at the Portainer proxy; in Compose only the managed client's key opens
  it.
- **Open WebUI v0.12.5, upstream** (to-verify 47, 165): text-fragment links lose å, ä and ö, so Swedish highlights
  don't match; a PDF snippet link gets two `#`; a workspace override of an assistant replaces its description.
- **`tests/e2e/specs/openwebui.spec.ts` is a by-hand spec** (project `openwebui`; the stack needs the
  arguments `--FakeGateway:Latency:TokenIntervalMs=80 --FakeGateway:Latency:AnswerWords=150` for its Stop check): not in
  `e2e.yml`.
- **The crawl setting `IncrementalSchedule`** is checked only for five tokens (nothing reads it yet); sources'
  schedules and `Settings.DefaultSchedules` are parsed properly since #791.
- **CI:** what `AdminApi.Tests`' collections wait for inside one process is not found; attaching a profiler
  (`dotnet-stack`) was stopped by the permission check. The user can allow it, or run it by hand.
- **A flaky gateway test:** `ClientAddressTests.Forwarded_address_is_used_only_through_a_trusted_proxy` failed in 2 of
  8 local runs of the gateway's `Gateway.Tests`. If a gateway CI run fails on it, re-run the job.

## How to (releases, dry runs, wizards)

- **A release:** run `scripts/evaluation/handbook/run.py --threshold 0.80` on a real-embedding stack and put recall@5
  (with Swedish and English) in the notes. Start it when the handbook has rows in `content."KeywordStatistics"`, which
  the worker writes a little after the last `embed` job: before that, 0.16.0's handbook scored 78.6% instead of 81.0%
  (#1745). Run it on the release branch, since `docs/` is part of the handbook. Run the browser tests locally (Decisions
  "E2E runs locally"; `tests/e2e`); `check.py --release` needs the Skills pages written. **A pull request merged after
  the preparation ships too** (B-104 on 2026-12-03): before the dry run, look at `git log <preparation>..main`, fold any
  new `changes/` note in a follow-up and run the browser tests on `main`'s tip; ask the other machine on its open pull
  requests for a quiet `main` until the tag. The release's boot and upgrade tests each give the `mcp` network a subnet
  of their own (#1352, #1356): a new fixed network needs the same in every test stack. Then the preparation as #788 did
  it (*Unreleased* in `CHANGELOG.md` and `docs/upgrade-guide.md` under the version, `docs/portainer.md`'s version, the
  ticked queue items to `plans/archive/work/to-v<version>.md`, the roadmap's table; `scripts/unreleased.py fold` moves
  `changes/` in); **after it is squash-merged**, the dry run on `main` itself (`gh workflow run release.yml --ref main
  -f version=X.Y.Z-dryrun`), then an annotated tag on **that same commit**, with nothing merged in between: the tag
  run's `gate` matches the dry run by commit, and a dry run on the release branch never matches the squash commit
  (0.11.0's ran on `3b8f85f6`, its tag is `a3076ed4`; #1114's review). With the user's go-ahead; pushed by `thekim1` or
  the user: release tags are protected, *Start here*. Then the pin pull request that `release.yml` opens: it starts no
  checks, so close and reopen it before merging (handbook, *CI and releases*). The upgrade boot test starts from
  `release.yml`'s `UPGRADE_FROM` (0.9.2); its images must still be on ghcr.io.
- **Show a deploy change before a release:** a dry run from the branch (`gh workflow run release.yml --ref <branch>
  -f version=X.Y.Z-dryrun`, about 30 minutes, with the runners idle). The boot-only run
  (`-f portainer_boot=X.Y.Z`) takes minutes but uses that version's images already on ghcr.io, so it only fits a change
  that needs no new image.
- **Rebuild the Portainer stack:** `sh deploy/portainer/build-stack.sh v0.13.0` (Fors's release; or its next one);
  `--check` is what `deploy-checks` runs.
- **Try Källa's wizard locally** (a throwaway volume each time): `aspire start … --
  --FakeGateway:Enabled=true --Seed:Enabled=false --Parser:Mode=off --Render:Mode=off --OpenWebUi:Enabled=false
  --ClamAv:Mode=off --DevelopmentVolumes:Postgres=<a throwaway name> --Setup:Try=true`, `aspire wait admin-ui`; the code
  is in `aspire logs adminapi | grep 'Setup code:'`; the provider is `https://localhost:7411/realms/fors`, the clients
  `kalla-admin` and `open-webui-dev` (secrets: the AppHost parameters `oidc-client-secret`,
  `openwebui-client-secret`), the user `rag-platform-admin`. Afterwards `aspire stop --all`, wait, `docker volume rm`.
  Or run the spec: `tests/e2e/README.md`. On a FakeGateway stack the sign-in step shows the note that the gateway's
  sign-in is not set up yet (the fake announces the feature with no address).
- **Try the gateway's wizard locally:** in a gateway worktree, `aspire start --apphost
  src/Fors.AppHost/Fors.AppHost.csproj -- --Setup:Try=true --Seed:Enabled=false --DataApi:Enabled=false
  --DevelopmentVolumes:Postgres=<a throwaway name>`, then `npx playwright test specs/setup.spec.ts` in
  `tests/e2e` (the gateway's `docs/local-development.md`, *Trying setup mode*). Port 5173 is taken here: set
  `ADMIN_UI_URL` to the port `aspire logs admin-ui` names and add that address's `/signin-oidc` to the `fors-admin`
  client in the bundled Keycloak.

## The admin assistant against a real model

**How to run the assistant against a real model on this machine:** `Gateway:Services:admin:Key` and (since 2026-12-02)
`Gateway:Services:worker:Key` are set in the `kalla-apphost-dev` user secrets (the interim gateway's key; the user's
choice, ceiling `Eu`). **Clean the copy before any worker exists** (the AppHost cannot start without the worker): copy
the development volume (handbook, *Local stack*), open the copy in an offline container (`docker run -d --network none
-v <copy>:/var/lib/postgresql -e PGDATA=/var/lib/postgresql/pgdata postgres:17`; `psql -h localhost` with
`Parameters:postgres-password` from the secrets, read inside a script), and there set the unfinished runs to
`cancelled`, the crawl sources to `paused` and the open jobs to `cancelled`. On 2026-12-02 the development data held
five runs in `running`, five active crawl sources and one queued sync. Then start the stack with
`-- --DevelopmentVolumes:Postgres=<copy> --Seed:Enabled=false` (in the environment the secrets would win, and the stack
would open the original), and stop the worker at once (`aspire resource worker stop --apphost …`); 0 fetch jobs
were enqueued that night. *Settings → Admin assistant*: `gpt-6-luna` or `claude-haiku-5-5`, *EU*. The gateway sits
behind Cloudflare, which refuses Python's default client name (403, error 1010): a script that
calls it sets a plain `User-Agent`. M-23's driver was a Playwright script in the scratchpad that typed each question in
the panel and read `config."PendingAdminActions"` and the audit log afterwards; transcripts stay in the scratchpad.

**What a real model still gets wrong** (two EU models through Fors, 2026-12-01; #1235 has the table):

- **It cannot find a person.** *Why can't Anna use Turkos?* ends in a request for her Open WebUI user id or Entra
  object id. The user chose no new tool.
- **Sources have no search by name.** It lists the sources of every knowledge base (fine up to about seven), or for a
  change request links the knowledge base list. The user chose no new tool.
- **A long list is cut mid-JSON.** A result is capped at 16,000 characters; `limit: 50` on knowledge bases or cost
  rows is cut after about 21 rows with the marker. The schema tells the model to leave `limit` out.
- **Time to the first word is 3 to 15 seconds**; one model spends 500 to 1,300 output tokens on a short answer.
- **Cost** was $0.0002 to $0.0016 a turn at that gateway's prices ($0.10 / $0.50 per million). At $3 / $15 per
  million a six-step turn would be about $0.09 uncached and the $0.05 limit ends it early.
- **`<system>` is not a reserved tag** (tools §3.8). Not obeyed by either model.

## Plan files (how they are kept)

- **The plan ahead is only in `plans/roadmap.md`.** HANDOVER links to it; when a step lands or an input arrives, update
  the roadmap's critical path first.
- **At each release** move the queues' ticked items to `plans/archive/work/to-v<version>.md` (unchanged, links fixed
  for the depth), fold the release notes (`python3 scripts/unreleased.py fold`) and the results and decision lines
  (`python3 -I scripts/plan-entries.py fold <version>`), and move the CHANGELOG's and upgrade guide's *Unreleased* to
  the version. Before the tag, run the handbook's evaluation on a stack with real embeddings
  (`scripts/evaluation/handbook/run.py --threshold 0.80`, `scripts/evaluation/README.md`) and put its recall@5 in the
  release notes (user, 2026-12-02; M-24). Bring `plans/roadmap.html` (`DATA`: `meta`, `releases`, the stages, one
  entry per file in `plans/work/items/`) and `plans/architecture.md` (against `deploy/compose.rag.yaml`) to the
  release in the same preparation (user, 2026-12-04; `AGENTS.md`, *Roadmap and diagrams stay current*).
- **One file per entry where every change appended at the same end** (2026-12-03, from a measurement: 130 of 344
  merges conflicted, most in such files): a to-verify result is a file in `plans/work/results/`
  (`<item-id>-<row>-<slug>.md`), a dated decision line a file in `plans/decisions-log/` (`<date>-<slug>.md`);
  `scripts/plan-entries.py results` and `decisions` print them together. The registries the code appends to are kept
  sorted instead (`scripts/check-sorted.py --fix`), and the handbook's manifest is no longer committed.
- **Designs hold the specification.** History (answered questions, deferred items, milestones) goes to
  `plans/archive/design-history/<area>.md`; a moved section keeps its number and heading with a `Moved to [...]` line,
  which `scripts/check-doc-refs.py` follows. Non-binding papers go to `plans/proposals/` with a status line, and to
  `plans/archive/proposals/` once built.
- **`to-verify.md` is sorted by when a check can run:** the live block under the roadmap step whose input it needs,
  before go-live (no input needed), and P2 and later. When a step's input arrives, its section is that step's
  checklist; a new row goes where it can run.
- **Left for when each area is next worked on:** cite stable IDs (V39, a rule's name, a heading anchor) in new
  citations rather than bare §-numbers. (Done 2026-12-04: `decisions.md`'s *Phases and planning* became *Product and
  process*, its phase-history entries re-homed under their areas.)
- **Built proposals move to `plans/archive/proposals/`** (user, 2026-12-04): `proposals/` keeps only papers with
  something open or being built; the finished P2 waves of the roadmap are in `archive/design-history/roadmap.md`.

## Environment notes

- **Claude Code's own memory is per machine** and does not follow the work to another one: what binds has to be in
  this file or in `AGENTS.md`. The notes below describe `~/research/rag`; on another machine check each before
  relying on it.
- `rag_key.txt` in the repo root holds the interim-gateway key (mode 600, excluded in `.git/info/exclude`). Never
  commit, print or move it.
- **Git over HTTPS:** `git -c credential.helper= -c 'credential.helper=!gh auth git-credential' fetch|pull|push …`,
  in Fors's clone too: a plain `git push` waits for the Windows credential manager and never returns.
- Ports 5000 and 5173 are held by other programs: Fors's IntegrationTests need `ASPNETCORE_URLS=http://127.0.0.1:0`.
- `172.30.0.0/16` is taken on this machine; test networks use 10.21x.0.0/24.
- **`actionlint`** is installed (`/snap/bin/actionlint`): run it on every workflow change, with `-shellcheck=
  -pyflakes=` (it hung once without). `shellcheck` and `pwsh` are not installed.
- **`grep` here is ugrep**, which reads `$` mid-pattern as an anchor (`grep '${A:-'` doesn't match `${A:-x}`). Use
  `grep -F` for literal `${...}`; the runner has GNU grep.
- **Port 5174 was held by another project's Vite server** (`~/research/snowbattle`, seen 2026-11-23): Aspire's proxy
  for the admin UI then never binds, and Keycloak redirects only to 5174 and 7402. The session's browser scripts went
  through a local forward of `localhost:5174` to the admin UI's real Vite port (`aspire logs admin-ui` names it);
  stopping the other server is simpler. Look with `ss -ltnp | grep 5174` before a browser check.
- **The ClamAV signatures in `kalla-clamav-db` go stale** (older than 7 days): the worker is then unhealthy and every
  file waits with `clamav.unavailable`. For a UI check start with `-- --ClamAv:Mode=off`.
- **Chatting with the development stack from a script:** the seed's only client is Open WebUI's, whose key alone is
  refused (401 `user_jwt_missing`): it also needs `X-OpenWebUI-User-Jwt`, an HS256 token signed as Open WebUI signs
  it (the AppHost secret `Parameters:openwebui-jwt-secret`, `iss` `open-webui`), and the `kalla` extension is
  ignored for that client kind. For `kalla` members create an integration client as `rag-platform-admin`
  (`POST /api/clients`) and add it to the assistant's audience. On the FakeGateway almost any real-sounding question
  is answered; a string of nonsense words ends *not found*.
- **Dependabot works:** grouped pull requests; `.github/dependabot.yml`'s header lists where a pin is repeated.
  Playwright is bumped by hand, in the package list, the renderer image and its lockfile together (#907).
- **Local images:** `kalla.local/renderer:ci` (Playwright 1.65.1; the worker's render tests take it through
  `KALLA_TEST_RENDERER_IMAGE`).
- **Docker's default address pools are full here** (about 25 unused networks of other projects): a new Compose project
  needs explicit subnets, or a `docker network prune` by the user. The machine's name is upper case and does not
  resolve inside containers. Neither `gh` token has `read:packages`; Källa's images are public.
- **Tools:** `kubectl` is installed (`kubectl kustomize` renders the overlays). Playwright's Chromium and Firefox are in
  `~/.cache/ms-playwright`. Docker works without sudo; there is no sudo.
- **Fors's own rules:** merges and releases in Fors are the user's; draft pull requests there run no CI, so checks run
  locally first; squash-merge. Its remote is still named `thekim1/llmgateway` in `~/git/llmgateway` (GitHub
  redirects).
- **What a deployer types in Portainer:** one value since 0.7.0 (`FORS_DOMAIN`, no secret).
