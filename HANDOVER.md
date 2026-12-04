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
- **Not in force yet, queued as items with the lowest `order`:** K-2 (the ownership check as the protected-paths list
  on every branch; until then the author and reviewer keep the rule), K-3 (CI for big items; until then a big item is
  one draft with one commit per part), K-4 (`verify-local.sh`), K-5 (`plan-entries.py queue`), K-6 (area labels;
  `stream-a`/`stream-b` are area tags until then). The other machine was told in #1371.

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

## State (2026-12-04, after the plans cleanup)

- **Release:** `v0.13.0` (P2 waves 3 to 6: tools and MCP, the admin assistant with *Writes* off, the handbook and Help
  with its search off, e-mail attachments, site-profile learning, the worker split). The Portainer stack is pinned to
  it (#1359).
- **On `main` since the tag:** #1359, #1360 (B-104's 24 px target, the e-mail spec as project `email`), #1361 (the
  nine 0.12.0 scan exceptions gone), #1353 and #1354 (proposals), #1363 (#1355: the `mcp` subnet's default
  `10.217.17.0/24`), #1364 (assistant templates in English), #1367 (versions in *Your access*), **#1328** (#1324:
  sorted registries with `check-sorted.py --fix`, the handbook manifest written only into a bundle, kalla-admin's
  registrations in `AdminServices.cs` / `AdminEndpoints.cs`, results as files in `plans/work/results/`,
  `scripts/inflight.py`), **#1357** (the two proposals), **#1368** (A-56's design text; data-model's CHECKs as
  built), **#1369** (work by item), **#1370** (the health page, K-1), **#1372** (K-2 to K-6), and
  the plans cleanup (`design/plans-cleanup`: built proposals in `plans/archive/proposals/`, the finished P2 waves in
  `plans/archive/design-history/roadmap.md`, `plans/architecture.md` redrawn as built, a new `plans/roadmap.html` from
  the item queue, `decisions.md`'s *Product and process*; the user's four answers in
  `plans/decisions-log/2026-12-04-plans-cleanup.md`).
- **The queue:** K-2 to K-6 first (process), then A-46, A-47, A-49, A-50, A-53, A-54 ready; K-1 ready; A-51 and B-101
  waiting; A-55 held; the live block (A-L1 to A-L10, B-L2, B-L3, B-L5, M-4) waits on its inputs; A-34, A-35, B-42 to
  B-46, B-94, B-95 built, their live checks open.
- **Issues:** 22 open after the triage of 2026-12-04 (every open issue read against `main`; 8 closed with evidence:
  #1324, #1313, #1135, #333, #100, #1084, #995, and #1366 by #1370; the pull request #1346 closed, its finding in
  #1373). **To become items** (status comments posted): #1314, #1271, #1260, #1190, #1189, #1147, #993. **Questions for
  a design session:** #1373 (docling 2.153's table headers and OCR), #1374 (how metrics reach the municipal monitoring),
  #1376 (the personal-data review's steps 2–4: decided 2026-11-21, never written into the decisions, designs or items).
  **Small fixes for `fix/…` branches:** #1365, #1272 and the flaky tests #1200, #1201, #1226, #1273, #1288, #1297,
  #1323, #1340. **Waiting on others:** #1371 (the other machine's switch), #1209 (`thekim1` deletes the branch), #48
  (on-prem hardware).
- **Switches that stay off** until the user says otherwise: the admin assistant's *Writes* (described to nobody as
  ready), the handbook search. No write tool runs in a loop.

## Next

1. **Read the daily audit's first run on the 0.13.0 images** (`audit.yml`, 04:17 UTC; the run of 2026-12-03 03:54 was
   before the tag, and today's had not started at 05:00 on 2026-12-04). The thirteen FFmpeg exceptions until 2027-01-31
   stay; a new finding gets a pull request, not an exception, unless the file's rules allow one.
2. **Watch #1371** for the other machine's answer, and review its pull requests' security-relevant parts as comments.
3. **K-2 to K-6** (any machine may claim them). K-3's pilot is the first big item (K-1 is one).
4. **A design session** writes items from #1314, #1271 (with #1260, a big item), #1190, #1189 (with the two stale
   `/mcp` docs lines), #1147 and #993, and settles #1373, #1374 and #1376 with the user; it points B-95's "report a #187
   failure on #1135" line at a new issue (#1135 is closed). Each issue is closed with its item's number.
5. **Open from before:** #1314 (the frame's fixes, after 0.13.0 by the user's word), #1313 (the Swedish gap in the
   handbook search); carried over since 2026-11-30, check each before relying on it: #1084's timing, #1147, Fors #143,
   the NVDA pass on 0.12.0 (the user's team), the chat stage metrics of chat §17 and a filter for files not scanned
   for malware (neither queued), B-83's hand-off, #925's steps 2 to 4, the repository variables (#905), whether
   Fors's `MenuButton` has the list fault #1244 fixed here, `<system>` not a reserved tag (tools §3.8).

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

- The main clone on `main`. No stack running. Worktrees of this session (remove each with its branch once merged):
  `../rag-conflicts2`, `../rag-a56text`, `../rag-proposals`, `../rag-adopt`, `../rag-health`, `../rag-process`,
  `../rag-handover`, `../rag-plans-cleanup`. `../rag-dryrun` (detached at `6547fcd3`) is not this session's.
- Docker volumes kept: `kalla-m25-copy` (a cleaned copy with the 0.13.0 handbook embedded with real vectors; reuse it
  for the next recall@5 or `docker volume rm` it), `kalla-e2e-postgres` (the last browser run). The user secrets
  `kalla-apphost-dev` hold the admin's and the worker's gateway keys (the interim gateway, ceiling `Eu`).
- About forty local branches of earlier sessions remain; their pull requests are merged and they can go.
- The other machines: `~/git/ume-rag-platform` (the user's WSL machine; Docker 29.9.3, started by hand) and
  `thekim1`'s (a fresh clone after the rename). Fors: `~/git/llmgateway`, a clone of `thekim1/fors` at `v0.13.0`;
  Källa's contract copy is from Fors `v0.13.0` (`9dc9315`).
