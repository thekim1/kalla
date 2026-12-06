# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`).
**Last release `v0.13.0`** (2026-12-03, tag at `21162067`, on Fors `v0.14.0`). Branch `main`, remote `origin` =
https://github.com/thekim1/kalla. Lasting knowledge is not kept here: how we work, lessons, known gaps, how-tos and
the dated watch list are in [`plans/work/main-handbook.md`](plans/work/main-handbook.md).

## How work runs (from 2026-12-04)

**Work is divided by item, not by stream** (Decisions "Work is divided by item"; #1357, adopted in #1369). Read, in
this order: [`AGENTS.md`](AGENTS.md) *Working on an item*, [`plans/work/items/README.md`](plans/work/items/README.md),
[`plans/work/prompts/item.md`](plans/work/prompts/item.md) (the start prompt for an implementer).

- **The queue** is `plans/work/items/`, one file per item with a header (`status`, `order`, `waits-on`, `area`). The
  next item: lowest `order` with `status: ready` that no open pull request claims.
- **Claim** with a draft pull request before any code (`work/<id>-<slug>`, empty commit `Claim <id>: <slug>`).
- **Branches by kind:** `work/…` (an item), `design/…` (plans and protected paths), `fix/…`, `release/…`. Open
  `a/…`, `b/…` and `main-session/…` branches finish under their names.
- **A request for work is an issue.** A design session (a `design/…` branch) turns it into a proposal when there is
  something to choose, asks the user (four alternatives, one recommendation), and writes item files (new IDs from
  `K-1`). #1366 → K-1 was the first.
- **Review:** a fresh-context session that did not write the change, or a subagent started with a fresh context and
  its own brief; for a big item once, on the primary → `main`, per part commit. **Approval on `main`** stays with the
  other account (`thekim1`) or the user.
- **In force since:** K-2 (#1388, the protected-paths check on every branch), K-3 (#1395, CI for big items: the
  heavy jobs only on a non-draft PR to `main`, a draft or a part runs the guard job), K-4 (#1397,
  `scripts/ci/verify-local.sh`), K-5 (#1400, `plan-entries.py queue`), K-6 (#1401, the area labels `area:worker`,
  `area:admin`, `area:deploy`, `area:ci`, `area:docs`; the stream labels are gone). The other machine was told in #1371.

## Rules of the repository

- **`main` is protected:** a pull request, one approving review, the required checks. An author cannot approve their
  own; never `gh pr merge --admin` as `ume-nichlas`. `thekim1` may merge green pull requests with `--admin` (user,
  2026-11-19). **Release tags** (`refs/tags/v*`) are `thekim1`'s or the user's, on the release preparation's merge
  commit, with the user's go-ahead.
- **Accounts:** the session works as `ume-nichlas`; approvals are the user's (`Crotalus`), on the user's direct word in
  the conversation for pull requests named by number, asked with the question tool after they exist (a standing word
  covers named ones that change only by a merge of `main`). Switch the account in a command of its own, approve,
  switch back at once. Run `gh auth status` before every push or post.
- **Push** with `git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push …` (a plain push hangs
  on the Windows credential manager). No force push.
- **Several sessions post as `ume-nichlas` at the same hour:** `gh pr list` before each step; don't touch branches you
  didn't open without the user's word.
- **The runners:** one of the session's pull requests' checks at a time; queued `Verify` runs of other branches may be
  cancelled while it runs (never one in progress, E2E or a release) and re-run afterwards (handbook, *CI and
  releases*).
- **A decision for the user** is four alternatives with one recommendation (the question tool).
- **Claude Code's memory stays on the machine it was written on**; what binds is in the handbook and `AGENTS.md`.

## State (2026-12-06, after A-50)

- **Release:** `v0.13.0` is still the last one; `main` is 41 commits past it (6318f92c). The Portainer stack is pinned
  to `v0.13.0` (#1359).
- **Merged since the last handover:** K-3 (#1395), K-4 (#1397), K-5 (#1400), K-6 (#1401), so the work-by-item adoption
  is complete; K-12 (#1402, the handbook search on by default, the frame says why when it is off); A-46 (#1404, site-profile
  re-learning, the guardrail and proposals); A-47 (#1405, crawled legacy Office and RTF); A-49 (#1406, `.docm`/`.xlsm`/
  `.pptm` read as text from a macro-free copy); #1408 (a dated audit exception, below); the fixes #1410 (#1272), #1411
  (#1365), #1412 (#1394), #1413 (#1407), #1414 (#1392), #1415 (#1381); **A-50** (#1416, below). #1209 is closed.
- **A-50, the shared crawl frontier** (#1416): `CrawlFrontier` is one row per (level, URL) with the URL's request
  state and last response; each source's part is its `CrawlClaims` row. A page is fetched once per window for every
  source that claims it (a request lease on the frontier row; the other claims wait and are served from the response,
  their run items carry `fetch.shared`); a page fetched less than `Settings.Crawl.freshnessHours` (12) ago is served
  without a request in scheduled runs; a removal check is the source's claim, and `HEAD` goes out only when every open
  claim is one. The migration empties both tables: each website source's next crawl fetches every page in full once.
  Ten design deviations are listed in the PR body (new columns `CrawlClaims.State`/`SharedRunId`,
  `CrawlFrontier.LastRunId`/`LeaseRunId`; each claim's own job serves it until A-51's releaser; serving only when the
  response was fetched the way the claiming source fetches; the frontier's validators speak for a source only when
  its own document holds that content; `fetch.shared` as the run item's reason). Two fresh-context reviews; all
  findings fixed or listed.
- **The queue:** A-53 (worker) next, then A-54, B-101 (the admin side of A-46's proposals), K-1 (the health page, a big
  item). **A-51 waits only on A-50, which is merged:** a design session sets it `ready` (with `roadmap.html`). A-55
  held; the live block waits on its inputs; A-34, A-35, B-42 to B-46, B-94, B-95 built, their live checks open.
- **Deadline:** GHSA-3924-r96c-gp9w (minimatch 11.0.9, dev-only) has a dated exception in
  `scripts/audit/npm-audit-exceptions.txt` until **2026-12-09**. Between 2026-12-07 and 2026-12-09: a `fix/…` PR with
  `npm update minimatch --package-lock-only` in `src/admin-ui` (11.0.10 is then 7 days old) that removes the line, or
  the admin-ui check turns red on every PR.
- **Flaky tests: the user agreed a strategy** (2026-12-06): measure first (a `--repeat N` mode for `verify-local.sh`,
  about 20 repeats per backend project, failures per test recorded), then fix by cause in shared code (one wait helper
  that waits on every job and claim of a source, background services off unless a test asks for them, fake clocks where
  time decides), one item per cause; new or changed tests pass 10 repeats before their PR; no CI retry. To write as a
  proposal and items on a `design/` branch. Open flaky issues: #1200, #1201, #1226, #1273, #1288, #1297, #1323, #1340,
  #1398, #1399, #1409, #1417 (`SiteProfileLearningTests`, 1 in 10 on `main` too: its wait doesn't cover fetch jobs).
- **Memory on this machine:** `verify-local.sh` runs every backend test project at once, each with a Postgres
  container, which pressed WSL's memory (user, 2026-12-06). When the change reaches every project, a lighter way is a
  Release build and then each project with `dotnet test --project tests/<P> -c Release --no-build` one at a time, plus
  the guard checks on their own; say so in the PR. A `--jobs` knob for `backend-tests.sh` would belong in the flaky-test
  proposal's `verify-local.sh` work.
- **Open for a design session, not for an implementer:**
  - A-49's deviations (PR #1406 body): Excel 4.0 macro sheets removed too; code parts found by relationship and content
    type; `.dotm`/`.xlam`/`.potm`/`.ppsm` read as docm/xlsm/pptm; index-part caps 32 MB / 64 MB; paths beyond the item;
    inspect reports a refused package as its plain format; design text still says refused (parser §3 table and
    paragraph, §15.3, connectors §9.2 and the content-types row and reasons table, processing design line 91).
  - A-46's eight deviations (PR #1404; mainly "boilerplate share must not rise" compared across roots); A-47's (PR
    #1405: connectors still says crawled legacy Office is `http.format_deferred`); A-50's ten (PR #1416).
  - #1403 (whether `/help` and the settings route join the assistant's `LIST_PAGES`).
  - Issues to turn into items: #1314, #1271 with #1260, #1190, #1189 (point 3, the `/mcp` docs), #1147 (likely: retire
    the renderer spike), #993, #1379, #1380. Questions for the user (four alternatives, one recommendation): #1373, #1374,
    #1376.
  - A side note from a review: `Metadata.DefaultDocumentType` (`Metadata.cs:114`) lists `Xls` but not
    `Docm`/`Xlsm`/`Pptm`, which fall to "text"; an issue if it matters.
- **Issues opened 2026-12-06:** #1417 (the flaky learning test), #1418 (`area:docs`: document `freshnessHours`; the
  admin's crawl settings form keeps it in its other-settings JSON already).
- **Switches that stay off** until the user says otherwise: the admin assistant's *Writes*. No write tool runs in a
  loop. The handbook search is on by default from the next release (K-12).
- **Waiting on others:** #1371 (the other machine's acknowledgement of the item process), #48 (on-prem hardware).

## Next

1. **Before 2026-12-09:** the minimatch `fix/…` PR (above).
2. **A-53**, the next item by the queue rule (`python3 -I scripts/plan-entries.py queue`), unless the user picks another.
3. **A design session:** the flaky-test proposal and its items; A-51 to `ready`; the A-46, A-47, A-49 and A-50
   deviations into the design text; items from the issues listed above; #1373, #1374, #1376 with the user.
4. **Before the next release:** recall@5 with real embeddings (the docs pages' sections moved in the docs structure);
   look at Help's operations pages on the release candidate; the upgrade note that each website source re-fetches every
   page once after A-50's migration (in `changes/work-a-50-shared-crawl-frontier.md`). The small deploy-code leftovers
   from the docs work are still open (`bootstrap.sh:100`, `rolling-update.sh:3`, `compose.rag.yaml:683-684`,
   `src/Kalla.AppHost/Program.cs:486`, `deploy/pgbackrest/pgbackrest.conf`'s "proposed" retention).
5. **Carried over, check each before relying on it:** #1084's timing, Fors #143, the NVDA pass on 0.12.0 (the user's
   team), the chat stage metrics of chat §17, a filter for files not scanned for malware, B-83's hand-off, #925's steps
   2 to 4, the repository variables (#905), whether Fors's `MenuButton` has the list fault #1244 fixed here, `<system>`
   not a reserved tag (tools §3.8).

## Waiting on the user

- **The DPIA and the admin assistant** (Decisions "Admin assistant"): whether G1 has to name the assistant before a
  platform admin chooses the `Eu` ceiling, and whether anything it sends must stay on-prem. The user takes it to the
  data protection officer. What to tell them: it only reads what the signed-in user can already see and changes
  nothing; it sends staff names and roles, names and settings of assistants and knowledge bases, titles, URLs and
  error texts from crawled pages, and usage and cost figures to a model through the gateway; no conversation is
  stored; nothing is sent until a platform admin switches it on. It doesn't block building on FakeGateway. `OnPrem`
  needs an on-prem model with tool support, which waits on M2's hardware (to-verify #190, #191).
- **The data protection officer and the assistant's writes** (Decisions "Admin assistant", admin §18.11): asked
  together with the `Eu` question above. The sentence: *it changes only what the signed-in person confirms, as that
  person, and each change is in the audit log with its origin*; no new category of data goes to the model. The
  *Writes* switch stays off in a real deployment until the answer.
- **The umea.se inventory (A-L1):** the first input of the live block (`plans/roadmap.md`); every live item waits on an
  input, A-L1 first.
- **The NVDA pass (to-verify row 96):** the user's team runs it on Windows with `plans/work/nvda-pass.md`, rewritten
  for 0.11.0 (#1061); the result goes in `plans/work/results/main-96-<slug>.md`.
- **The gold set's scope:** the draft covers the 1,166-page "Kommun och politik" slice; whether DoIT extends it to the
  full umea.se crawl or accepts the slice is open (`plans/gold-set/README.md`).
- **The support-chatbot proposal:** F3, F4, F6, F7, F8 and F10 built; F1, F2, F5, F9 are the user's pick (F2 and F1
  best after DoIT's real tickets). The support-assistant case is backend work here; its UI is the other team's, in its
  own repository (user, 2026-12-04).
- **To-verify row 79:** whether `NerMinScore` moves for the int8 NER model (left at 0.80: the sample is small).
- **U1 (pictures in uploads)** waits for DoIT's files at T6 (decided 2026-11-15).

## This machine (`~/research/rag`)

- The main clone on `main` at 6318f92c. **No dev stack runs** (it was not running on 2026-12-06; the E2E stack used for
  A-50's browser tests is stopped and its volume `kalla-e2e-postgres` removed). Restart the dev stack with
  `aspire start --apphost /home/crotalus/research/rag/src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive`
  (the Aspire CLI is `~/.nuget/packages/aspire.cli.linux-x64/13.6.1/tools/net10.0/linux-x64/aspire`; it runs on
  `kalla-dev-postgres`). pwsh isn't installed: run `scripts/Start-E2E.ps1`'s steps in bash.
- Worktrees left from earlier sessions (remove each with its branch once its pull request is merged or closed):
  `../rag-docs-structure`, `../rag-k7` to `../rag-k11`, `../rag-hb`, `../rag-docs-archive`, `../rag-conflicts2`,
  `../rag-a56text`, `../rag-proposals`, `../rag-adopt`, `../rag-health`, `../rag-process`, `../rag-handover`,
  `../rag-plans-cleanup`; this handover's `../rag-handover-1206`. `../rag-dryrun` (detached at `6547fcd3`) is not ours.
- Docker volumes kept: `kalla-m25-copy` (a cleaned copy with the 0.13.0 handbook embedded with real vectors; reuse it
  for the next recall@5 or `docker volume rm` it). The user secrets `kalla-apphost-dev` hold the api's, the admin's and
  the worker's gateway keys (one interim key, ceiling `Eu`). `~/ume-rag-tools/admin.py` still reads the old secrets
  folder `ume-rag-apphost-dev`.
- Parser work here: the local uv is 0.8 (`uv run --frozen`, `git checkout src/parser/uv.lock` after runs, revert the
  four ODF fixtures `make_fixtures.py` rewrites, trust `docker build --target test src/parser`); move `src/parser/.venv`
  aside before `verify-local.sh`.
- About forty local branches of earlier sessions remain; their pull requests are merged and they can go.
- The other machines: `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s. Fors: `~/git/llmgateway`, a
  clone of `thekim1/fors` at `v0.13.0`; Källa's contract copy is from Fors `v0.13.0` (`9dc9315`).
