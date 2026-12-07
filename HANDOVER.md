# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`).
**Last release `v0.13.0`** (2026-12-03, tag at `21162067`, on Fors `v0.14.0`). Branch `main`, remote `origin` =
https://github.com/thekim1/kalla. Lasting knowledge is not kept here: how we work, lessons, known gaps, how-tos and
the dated watch list are in [`plans/work/main-handbook.md`](plans/work/main-handbook.md).

## How work runs

**Work is divided by item** (Decisions "Work is divided by item"). Read, in this order: [`AGENTS.md`](AGENTS.md)
*Working on an item*, [`plans/work/items/README.md`](plans/work/items/README.md),
[`plans/work/prompts/item.md`](plans/work/prompts/item.md) (the start prompt for an implementer).

- **The queue** is `plans/work/items/`; the next item is the lowest `order` with `status: ready` that no open pull
  request claims (`python3 -I scripts/plan-entries.py queue`).
- **Claim** with a draft pull request before any code (`work/<id>-<slug>`, empty commit `Claim <id>: <slug>`).
- **Branches by kind:** `work/…`, `design/…` (plans and protected paths), `fix/…`, `release/…`.
- **A request for work is an issue**; a design session turns it into a proposal and items. An item that waited only
  on a merged item is set `ready` by a design branch (with `roadmap.html`), as #1428 did for K-14 to K-19.
- **Review:** a fresh-context subagent with its own brief (the diff, the item, the design sections; never the author's
  conclusions); a second review of any commits that fix review findings. **Approval on `main`:** the user's word, asked
  with the question tool by PR number.
- **Repeating tests** (K-13, #1426): `scripts/ci/verify-local.sh --repeat N --class <full name> [--beside <project>]
  --jobs 2 [--out <dir>]`; `--projects`/`--all` run on an unchanged tree; `docs/develop/local-development.md`. The rule
  (proposal `flaky-tests.md`, *Decided*): the classes a PR adds or changes pass 10 repeats before it; a flaky failure on
  an unrelated PR is re-run by hand (`gh run rerun <run> --failed`) and the run added to its issue; no CI retry.

## Rules of the repository

- **`main` is protected:** a pull request, one approving review, the required checks. Never `gh pr merge --admin` as
  `ume-nichlas`; `thekim1` may. **Release tags** are `thekim1`'s or the user's, with the user's go-ahead.
- **Accounts:** the session works as `ume-nichlas`. To approve on the user's word: `gh auth switch -u Crotalus`,
  `gh pr review <n> --approve`, switch straight back, squash-merge as `ume-nichlas` with `--match-head-commit`.
  `gh auth status` before every push or post.
- **Push** with `git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push …`. No force push; catch
  up with `main` by merging it, not rebasing.
- **One of the session's pull requests runs the heavy CI at a time** (a draft runs only the guard job).
- **A decision for the user** is four alternatives with one recommendation (the question tool).

## State (2026-12-07, evening)

- **Release:** `v0.13.0` is still the last one; `main` is at `b1240240`. The Portainer stack is pinned to `v0.13.0`.
- **Merged since the last handover (2026-12-06):**
  - **A-53** (#1420): adaptive embedding concurrency (AIMD on the per-minute p95 against a 24-hour baseline; gauge
    `rag.embed.concurrency_limit`). A minute with calls in flight and none ended holds the limit.
  - **A-54** (#1422): a rendered page is one visit; its subrequests take no slot, every host it reached waits its interval
    from the page's end; fixture page time ≈ 0.6 s (was 7.8 s). Three design deviations in the PR body.
  - **Flaky tests** (proposal `plans/proposals/flaky-tests.md`, #1425): K-13 (#1426, the repeat commands), K-14 (#1429,
    the measurement: 20 repeats of all 4,633 backend tests at `--jobs 2` in 2 h 7 min; three failed: #1297 2/20, #1226
    1/20, #1288 1/20; to-verify row 195), K-15 (#1433: the worker test host's 3-s instance timeout let the reaper reclaim
    a running job from a live worker → 10 s; schedulers off unless a test names them), K-16 (#1435: a test left an
    active tool server that failed readiness for later hosts; admin test hosts start no background service unless asked;
    the admin binds `Retrieval:*` to its query embedder), K-17 (#1437: one `now` per rate-limit window; WSL steps the
    wall clock forward, which Postgres's `lock_timeout` uses). #1428 set K-14 to K-19 ready.
- **Flaky issues:** closed #1297, #1398, #1417. Open: #1288 (K-18), #1323 (K-19), #1226 (larger shortfalls unexplained),
  #1273 and #1399 (likely causes fixed, not reproduced), #1200, #1201, #1340 (not reproduced, cause not placed: add the
  next failure's output), #1409 (parser image, re-run by hand; a design session if it recurs).
- **The queue:** K-18 next (connectors; its test failed 17 of 40 under load in K-16's runs, so it reproduces), then K-19
  (**held until #1440 merges**, it touches `tests/Kalla.AdminApi.Tests`), A-51 (ready since #1425), B-101, K-1.
- **#1439 / #1440 (thekim1):** the admin API into feature folders like Fors's, then the big endpoint files split, one
  feature per pull request; step 1 is #1440 (a draft, claim commit only on 2026-12-07). Reviewed on #1439 and #1440: step 1
  must update `scripts/handbook/generate.py:61-63` and regenerate two handbook pages, fix `docs/network-and-ports.md`,
  leave `contracts/admin` unchanged, keep the test count, run the browser tests, and hand the 13 `plans/` files that name
  admin file paths to a design session. **Review #1440's diff when it lands.** B-101 and K-1 start after it.
- **Dependabot:** #1430 (base images), #1431 (npm minor), #1432 (parser minor) open, not looked at.
- **Issues opened this session:** #1421 (the embed limit ignores batch size; design), #1423 (a host's first robots.txt is
  recorded before its `CrawlHosts` row exists, so the first `Crawl-delay` is lost), #1424 (`area:docs`: a rendered page is
  one visit), #1427 (the 10-repeat rule into `AGENTS.md` and the item prompt; a design branch), #1434 (a job reclaimed
  from a live instance can run twice: no fencing token on the lease), #1436 (design docs name `Retrieval:EmbeddingTimeout`,
  which nothing binds), #1438 (tests that straddle a day boundary).
- **Open for a design session:** the A-46 (#1404), A-47 (#1405), A-49 (#1406), A-50 (#1416) and A-54 (#1422) deviations
  into the design text; #1427; #1436; `roadmap.html` doesn't show A-54 and K-14 to K-17 done yet; #1403; items from #1314,
  #1271 with #1260, #1190, #1189, #1147, #993, #1379, #1380, #1418, #1421, #1424; questions for the user (four
  alternatives, one recommendation): #1373, #1374, #1376.
- **Switches that stay off** until the user says otherwise: the admin assistant's *Writes*.
- **Waiting on others:** #1371 (the other machine's acknowledgement), #48 (on-prem hardware).

## Next

1. **Today, from 19:39 UTC (2026-12-07), before 2026-12-09:** the minimatch `fix/` PR. 11.0.10 (published 2026-11-30
   19:39 UTC) is then 7 days old for `src/admin-ui/.npmrc`'s `min-release-age=7`. `package.json` pins it with an
   **override** (`"minimatch": "11.0.9"`, #1220): set the override to `11.0.10`, `npm install --package-lock-only` in
   `src/admin-ui`, and remove the minimatch line from `scripts/audit/npm-audit-exceptions.txt`; the cross-spawn line there
   is stale too (the lock has 7.1.2) and can go. Otherwise the admin-ui check turns red on every PR on 2026-12-10.
2. **K-18** (#1288), then **K-19** after #1440, then **A-51**.
3. **Review #1440** when its diff lands; hold admin items until it merges.
4. **A design session:** the list above.
5. **Before the next release:** recall@5 with real embeddings; Help's operations pages on the release candidate; the
   upgrade note that each website source re-fetches every page once after A-50's migration; the deploy-code leftovers
   (`bootstrap.sh:100`, `rolling-update.sh:3`, `compose.rag.yaml:683-684`, `src/Kalla.AppHost/Program.cs:486`,
   `deploy/pgbackrest/pgbackrest.conf`'s "proposed" retention).
6. **Carried over, check each before relying on it:** #1084's timing, Fors #143, the NVDA pass on 0.12.0, the chat stage
   metrics of chat §17, a filter for files not scanned for malware, B-83's hand-off, #925's steps 2 to 4, the repository
   variables (#905), Fors's `MenuButton` and #1244, `<system>` not a reserved tag (tools §3.8).

## Waiting on the user

- **The DPIA and the admin assistant** (Decisions "Admin assistant"): whether G1 has to name the assistant before a
  platform admin chooses the `Eu` ceiling, and whether anything it sends must stay on-prem; and the assistant's writes
  (the sentence: *it changes only what the signed-in person confirms, as that person, and each change is in the audit
  log with its origin*). The *Writes* switch stays off in a real deployment until the answer. `OnPrem` waits on M2's
  hardware (to-verify #190, #191).
- **The umea.se inventory (A-L1):** the first input of the live block (`plans/roadmap.md`).
- **The NVDA pass (to-verify row 96):** the user's team, with `plans/work/nvda-pass.md`; result in
  `plans/work/results/main-96-<slug>.md`.
- **The gold set's scope:** the "Kommun och politik" slice or the full umea.se crawl (`plans/gold-set/README.md`).
- **The support-chatbot proposal:** F1, F2, F5, F9 are the user's pick; the support assistant's UI is the other team's.
- **To-verify row 79:** whether `NerMinScore` moves for the int8 NER model.
- **U1 (pictures in uploads)** waits for DoIT's files at T6.

## This machine (`~/research/rag`)

- **Memory:** run one heavy thing at a time: one Testcontainers suite run, or the E2E stack, never both. Every backend
  project at once (`verify-local.sh` on a change that reaches all of them) presses WSL's memory; prefer a Release build
  and the projects one at a time, or `--jobs 2`. After long sessions, `dotnet build-server shutdown` (about 110 MSBuild
  nodes held ~18 GB on 2026-12-06).
- **WSL's wall clock steps forward** about every 30 s (93–638 ms, measured in K-17): tests must not compare the wall
  clock with a monotonic one, and a timeout Postgres measures can end early by a step.
- **No dev stack runs.** Restart it with `aspire start --apphost
  /home/crotalus/research/rag/src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive` (the Aspire CLI is
  `~/.nuget/packages/aspire.cli.linux-x64/13.6.1/tools/net10.0/linux-x64/aspire`; it runs on `kalla-dev-postgres`).
- **Browser tests** without pwsh: remove the `kalla-e2e-postgres` volume; export
  `DevelopmentVolumes__Postgres=kalla-e2e-postgres Seed__Enabled=true FakeGateway__Enabled=true E2E__Enabled=true`;
  `aspire start --apphost <the worktree's AppHost> --non-interactive`, `aspire wait admin-ui --apphost … --timeout 600`;
  in `tests/e2e`: `npx playwright test --project=pilot --project=accessibility`, then `--project=upload`; stop the stack
  and remove the volume afterwards.
- **Subagents and background runs:** a subagent can't deliver its report while a background command of its own runs;
  if one waits on work that has died, stop it (TaskStop) and resume it with a message. Tell subagents to leave nothing
  running in the background when they report.
- **Worktrees** from earlier sessions, each with a merged or closed pull request, can go with their branches:
  `../rag-a56text`, `../rag-adopt`, `../rag-conflicts2`, `../rag-docs-archive`, `../rag-docs-structure`,
  `../rag-handover`, `../rag-hb`, `../rag-health`, `../rag-k7` to `../rag-k11`, `../rag-plans-cleanup`,
  `../rag-process`, `../rag-proposals`; this handover's `../rag-handover-1207`. `../rag-dryrun` (detached) is not ours.
- **Docker volumes kept:** `kalla-dev-postgres`, `kalla-clamav-db`, `kalla-openwebui-data`, `kalla-m25-copy` (a cleaned
  copy with the 0.13.0 handbook embedded with real vectors; reuse it for the next recall@5 or `docker volume rm` it). The
  user secrets `kalla-apphost-dev` hold the api's, the admin's and the worker's gateway keys (one interim key, ceiling
  `Eu`).
- **Parser work:** the local uv is 0.8 (`uv run --frozen`, `git checkout src/parser/uv.lock` after runs, revert the four
  ODF fixtures `make_fixtures.py` rewrites, trust `docker build --target test src/parser`); move `src/parser/.venv`
  aside before `verify-local.sh`.
- **Scratch:** the K-14 measurement's logs are in `/tmp/claude-1000/s/166711827943/scratchpad/k14/`; K-15 and K-16 kept
  theirs in `~/repeats/`. Both can go.
- **The other machines:** `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`, a
  clone of `thekim1/fors` at `v0.13.0`; Källa's contract copy is from Fors `v0.13.0` (`9dc9315`).
