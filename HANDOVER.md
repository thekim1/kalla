# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`). **Last
release `v0.12.0`** (2026-11-28, tag at `9c42b1da`, on Fors `v0.14.0`). **On `main` since:** P2 wave 3 in progress
(stream b's tools B-84 to B-89, B-93, B-99, B-100, B-103; stream a's worker split A-44), the MCP simplification's
design text (#1193, #1194), the **admin assistant** as P2 wave 4 (Decisions "Admin assistant", admin §18, tools §17; built
2026-12-01, tuned against real models and documented by 2026-12-02), and the design and queues of waves 5 and 6. **Built on
2026-12-02 and waiting in nine open pull requests:** wave 5, writes through the assistant (admin §18.11 to §18.15), and
the start of wave 6, the handbook (Decisions "Handbook", admin §19). Three machines have worked on it: `~/research/rag`
(the user's), `~/git/ume-rag-platform` (the user's WSL machine) and `thekim1`'s (stream b, stream a, the releases,
and a coordinating session that writes proposals). Several sessions post as `ume-nichlas` at the same hour: look
before you write. *Start here* says what does not travel between machines. Branch `main`, remote `origin` =
https://github.com/thekim1/kalla.

## What this is

**Källa** (`Kalla` in identifiers; Decisions "Product names") is a RAG / crawling / chatbot platform for Umeå kommun:
small .NET 10 services on top of **Fors**, the team's LLM gateway (https://github.com/thekim1/fors, the local clone
still `~/git/llmgateway`), as an add-on to it (Decisions "Shared sign-in with the gateway"). The user owns the gateway
and wants to do better than **Eneo**, a slow "kitchen sink" monolith. Design and code live in this repo.

## Where to read

1. **[`plans/roadmap.md`](plans/roadmap.md): the plan ahead.** Done by release, the critical path to go-live with each
   step's input and owner, work that needs no input, and the open calls. HANDOVER doesn't repeat it.
2. [`plans/decisions.md`](plans/decisions.md): the decisions in force; every entry binds. Record a decision by changing
   or adding an entry, then a dated line under *Later decisions* in `plans/archive/decisions-log.md`.
3. **[`plans/work/main-handbook.md`](plans/work/main-handbook.md): how we work (the user's preferences, binding), the
   local stack, lessons, environment notes.** Read it at the start of a session; add a lesson there when you learn one.
4. `plans/work/`: the queues `stream-a.md`, `stream-b.md`, `main.md` (open items only; finished ones are in
   `plans/archive/work/`), results in `results-a.md`, `results-b.md` and `results-main.md`.
5. The design for the area at hand (map in `plans/README.md`). History is in `plans/archive/` and doesn't bind.

## Start here (the session after the night of 2026-12-02)

**What does not travel between machines:**
- **Claude Code's own memory stays on the machine it was written on.** Everything that binds is in
  [`plans/work/main-handbook.md`](plans/work/main-handbook.md) (*How we work*); read it before anything else.
- **Accounts:** the session works as `ume-nichlas`, and approvals are the user's (`Crotalus`). Both accounts are in
  `gh` on `~/research/rag` and on `~/git/ume-rag-platform`; run `gh auth status` first.
- **Pushing:** on both of the user's machines `gh` is the credential helper (below); it works on
  `~/git/ume-rag-platform` too (GitHub answers with a "repository moved" note, harmless).
- **Fors:** Källa's contract copy is taken from Fors `v0.13.0` (`9dc9315`). `~/git/llmgateway` on
  `~/git/ume-rag-platform`'s machine was at `6c3c412` (one commit before that release; the contract is the same):
  fetch it there. Elsewhere clone https://github.com/thekim1/fors beside this repository.
- **Docker** on `~/git/ume-rag-platform`'s machine is 29.9.3 (the user upgraded it in session 56) and must be started
  by hand before Testcontainers tests. *State*'s machine block describes `~/research/rag` only.

**The rules of the repository:**
- **`main` is protected** ("Protect main": a pull request with one approving review and the required checks; an
  author cannot approve their own, never `gh pr merge --admin` as `ume-nichlas`). Everything, `plans/**` and this
  file included, goes through a `main-session/` branch. `thekim1` merges green pull requests with `--admin` (allowed
  by the user on 2026-11-19), its own included.
- **Release tags are protected** (`refs/tags/v*`): a tag is `thekim1`'s or the user's to push, on the release
  preparation's merge commit, with the user's go-ahead.
- **The session's GitHub account is `ume-nichlas`.** `gh` here also holds `Crotalus` (the user's own). **Run
  `gh auth status` before every push or post.**
- **Approvals on this machine.** Approving as `Crotalus` goes through on the user's direct word in the conversation
  for named pull requests ("approve #936, #937, #938"): read each pull request's state and checks, switch the account
  in a command of its own, approve, switch back at once, then merge the green ones. Without that word: review as a
  comment, say that it is not the approval, and give the user the line to run (handbook, *How we work*). **Stacked or
  overlapping pull requests:** after the first is squash-merged the next conflicts; a rebase and push dismisses its
  approval, so it needs the word again (session 53: the same word for the same named pull requests was accepted).
  **The word covers the pull requests open when the user wrote it** (session 55): "review / approve etc" and "approve
  the green PRs" went through for those; a batch that `thekim1` opened afterwards was stopped by the permission check.
  After a refusal: switch back to `ume-nichlas` at once, leave a "ready" comment on each, give the user the line.
- **Push with `gh` as the credential helper:** a plain `git push` on `~/research/rag` asks the Windows credential
  manager and hangs.
  Use `git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push …` (session 54).
- **Look at the open pull requests before each step** (`gh pr list`): the other machine works at the same hour. Say on
  its pull request what you are about to write; review its pull requests as comments (claims checked against the code).
- **A decision for the user is asked as four alternatives with one recommendation** (the question tool).

**Next session: land waves 5 and 6's open pull requests, then B-116** (the night of 2026-12-02). Everything below is
built and checked; nothing of it is merged, because the user slept and approvals are the user's. In this order:

1. **Ask for the approvals** (the question tool, naming them), then merge bottom-up, one at a time, without
   `--delete-branch` while a stacked pull request still has the branch as its base:
   - **#1254** (A-60, the handbook's layout, generator and checks), then its two stacked ones: **#1264** (the admin
     image carries the handbook; the template's *Handbook* section; ticks A-60) and **#1263** (A-61, skeletons and the
     assistants pages). Retarget each to `main` after #1254 is in (`gh api -X PATCH …/pulls/<n> -f base=main`), merge
     `main` in, and run `python3 -I scripts/handbook/generate.py`: both change `handbook/manifest.json`, so the second
     one regenerates it.
   - **#1257** (B-113, the confirmation protocol), then its two stacked ones **#1261** (B-114, the five tools) and
     **#1262** (B-115, the card), retargeted the same way. Then **A-59** (the *Writes* switch, the Audit log's origin,
     the docs): the branch `main-session/A-59-writes-switch` is pushed and holds merges of the three; open it as a
     fresh branch from `main` with `git cherry-pick f70f86a0` once they are in.
   - **#1258** (opencv 5.1.0.95 and the FFmpeg exceptions) and **#1259** (every gateway key in one call): no order.
   - **From the moment #1254 is on `main`**, every pull request that changes `labels.ts`, `messages.ts`, the error
     codes, a setting, a security event, a metric or a `docs/` page runs `python3 -I scripts/handbook/generate.py`
     before it merges (the guard job names the stale file). #1257, #1261, #1262, A-59 and #1259 all need it.
   - **Stream b's #1255 and #1256** add to `AdminErrorCodes.cs`, `error-codes.json` and `messages.ts` at the same
     place as #1257: whichever lands second merges `main` in and regenerates the contract (`AdminContractTests` with
     `KALLA_UPDATE_CONTRACTS=1`).
2. **Then the plans pull request** from `main-session/design-waves-5-6-as-built` (pushed, not opened): the as-built
   points of B-113, B-114, B-115, A-59 and A-60 in admin §18.11 to §18.14 and §19.2, the topics line in tools §6.3,
   **M-23's row 192** in `results-main.md` and M-23 ticked. It describes code that is not on `main` yet, so it goes
   last.
3. **Ask the user** (four alternatives each):
   - **B-116: how the handbook's `Collections` row says "no department".** Read against the scope queries:
     `Collections.DepartmentId` is a required `Guid` read in about 137 places in 92 files; `Scoped` is
     `departments.Contains(c.DepartmentId)`; `Departments` mirrors the gateway and the sync deactivates a row the
     gateway does not list; `Skills.DepartmentId` is already nullable with null meaning a platform skill. The
     alternatives: (1) a nullable `DepartmentId`, null meaning platform-owned as for skills, with the compiler pointing
     at every read (**the main session's recommendation**: it is the truth in the data, and no scope query can show it
     to a department by accident); (2) a reserved platform department row, exempt from the sync and hidden from every
     department list; (3) a real department's row with `Kind = handbook` filtered out of every scope query;
     (4) the handbook outside `Collections`, which the decision rules out.
   - **A-61's release check:** `check.py --release` fails on a `TODO` in a page file, but wiring it into
     `release.yml` now fails every release until A-62 has written the other 21 page files. Now, or with A-62.
   - **Two questions #1255's review raised about the agent loop** (tools §6.5, §6.9): the cost reserve for the final
     step is taken at the model's full answer length, so at ordinary prices the first step is already the last; and
     an answer that comes without a forced final step is cut at 1,024 tokens.
4. **Wave 6 on:** A-62 (the other areas' page files, one pull request per area, each read against the running pages;
   `assistant-build.md` is the pattern), then B-116 after the answer above, B-117, B-118, M-24, M-25.

**What the user decided on the night of 2026-12-02** (the question tool, the recommended option each time):

- **#1236:** the catalogue row replaces a manual model row of the same name (#1250, merged; seen working against the
  real gateway: `claude-haiku-5-5` is a catalogue row with tool support on a copy of the development data).
- **The FFmpeg scan exceptions:** take opencv-python-headless 5.1.0.95 and except the thirteen findings fixed only in
  FFmpeg 9.1 until 2027-01-31 (#1258). The nine old lines stay until 2026-12-17, because `audit.yml` scans the
  released 0.12.0 image.
- **"Fix the things needed by me":** `handbook/**` in `pages.yml` (in #1254) and the admin image carrying the handbook
  (#1264).
- **Approved and merged:** #1247, #1250, #1251, #1252.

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

**How to run the assistant against a real model on this machine:** `Gateway:Services:admin:Key` is set in the
`kalla-apphost-dev` user secrets (the interim gateway's key; the user's choice, ceiling `Eu`). **Clean the copy before
any worker exists** (the AppHost cannot start without the worker): copy the development volume (handbook, *Local
stack*), open the copy in an offline container (`docker run -d --network none -v <copy>:/var/lib/postgresql -e
PGDATA=/var/lib/postgresql/pgdata postgres:17`; `psql -h localhost` with `Parameters:postgres-password` from the
secrets, read inside a script), and there set the unfinished runs to `cancelled`, the crawl sources to `paused` and the
open jobs to `cancelled`. On 2026-12-02 the development data held five runs in `running`, five active crawl sources
and one queued sync. Then start the stack with `DevelopmentVolumes__Postgres=<copy> Seed__Enabled=false` and stop the
worker at once (`aspire resource worker stop --apphost …`); 0 fetch jobs were enqueued that night. *Settings → Admin
assistant*: `gpt-6-luna` or `claude-haiku-5-5`, *EU*. The gateway sits behind Cloudflare, which refuses Python's
default client name (403, error 1010): a script that calls it sets a plain `User-Agent`. M-23's driver was a
Playwright script in the scratchpad that typed each question in the panel and read `config."PendingAdminActions"` and
the audit log afterwards; transcripts stay in the scratchpad.

**Open when this was written** (2026-12-02, about 03:30), in order:

1. **Nine pull requests of this machine, all waiting on the user's approval:** #1254, #1257, #1258 and #1259 were
   green; #1261, #1262, #1263 and #1264 are stacked (their bases are #1257's and #1254's branches) and their checks had
   not been read when this was written. The line for each: `gh auth switch -u Crotalus && gh pr review <n> --approve &&
   gh auth switch -u ume-nichlas`.
2. **Stream b's open pull requests, each reviewed as a comment, none approved:**
   - **#1256** (B-91, tool servers): **one person can move a pin alone**, two ways (approve a definition, then
     pre-register the same hash; approvals that stay live on a superseded definition), both checked in the files; eight
     lower points and thin tests.
   - **#1255** (B-92, the agent loop): a model-chosen search drops the request's topics; a malformed tool call goes
     back to the gateway as the model wrote it.
   - **#1228** (B-97, the Skills page): write actions are offered to roles that get a 403; the item is ticked
     without its browser run.
   - **#1253** (`thekim1`'s screenshots, now with UI fixes and `publishedByName`): reviewed twice.
   - **#1223** (B-90): unchanged since the review of 2026-12-02; no answer.
3. **#1260** (stream b): ten faults in the assistants pages, found when the handbook was read against the running
   pages. **#1249**: the announcement that the main session took B-113 to B-115; no answer; close it when wave 5 is in.
4. **The runners** (`thekim1`'s machine) killed `backend` and `parser` jobs four times that night (a cancelled step
   or exit 137, no failed test); each passed on a re-run once the queue had drained. Nine open pull requests' checks at
   once is more than they take: open or update one at a time.
5. **Carried over, not looked at since 2026-11-30** (check each before relying on it): #1084's timing; #1147; Fors
   #143; the NVDA pass on 0.12.0 (the user's team); the chat stage metrics of chat §17 and a filter for files not
   scanned for malware, neither queued; B-83's hand-off (`e2e.yml` runs only `pilot` and `accessibility`); #1024;
   the docs issues #993 and #995; #925's steps 2 to 4; the repository variables (#905); #1199 (CI's SDK 10.0.401
   runs zero MTP tests); the flaky tests #1200, #1201 and #1226; whether Fors's `MenuButton` has the list fault #1244
   fixed here; `<system>` is not a reserved tag (tools §3.8; both real models ignored it again in M-23).

### Waiting on the user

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
- **Nine approvals, and three questions:** *Next session*, 1 and 3, above.
- **The umea.se inventory (A-L1):** the first input of the live block (`plans/roadmap.md`); every live item waits on an
  input, A-L1 first.
- **The NVDA pass (to-verify row 96):** the user's team runs it on Windows with `plans/work/nvda-pass.md`, rewritten
  for 0.11.0 (#1061); the result goes in `results-main.md`.
- **The gold set's scope:** the draft covers the 1,166-page "Kommun och politik" slice; whether DoIT extends it to the
  full umea.se crawl or accepts the slice is open (`plans/gold-set/README.md`).
- **The support-chatbot proposal:** F3, F4, F8 built; F10, F7, F6 queued (B-61, B-62, B-66); F1, F2, F5, F9 are the
  user's pick (F2 and F1 best after DoIT's real tickets).
- **To-verify row 79:** whether `NerMinScore` moves for the int8 NER model (left at 0.80: the sample is small).
- **U1 (pictures in uploads)** waits for DoIT's files at T6 (decided 2026-11-15).

### Watch

- **Never commit a `node_modules` symlink.** #1047's merge of `main` into its branch added
  `src/admin-ui/node_modules` as a link to its author's checkout (`.gitignore`'s `node_modules/` matches directories
  only; #1048 adds `node_modules`). A pull then deletes the local packages, since git treats ignored files as
  expendable, and stops half-way: compare the leftovers with `origin/main`, finish the fast-forward, `npm ci`. A
  worktree that needs packages gets its own `npm ci`, not a link.
- **The runners give way under load.** Three backend test runs at once started 44 Testcontainers and took
  `thekim1`'s WSL VM down (2026-11-23); that session now runs its items one at a time. The signs: a `backend` job red
  with no failed step and no log (#970), or many unrelated test classes failing in the same second (#969). Re-run the
  failed job (`gh run rerun <run> --failed`) before calling a failure real. With many pull requests' checks on the two
  runners, tests the change didn't touch fail; run alone they pass.
- **A check with no conclusion is queued, not green.** Session 55 called #976 green before its checks had started:
  read `conclusion // status`, and treat empty as waiting.
- **The CI runners' disk filled up once** (2026-11-21, the 0.9.2 dry run's parser image job; `thekim1` re-ran it).
  If a long job is cancelled with no step result again, look at the runner machine's disk too.
- **The dated exceptions:** the picomatch one is gone (#1252: the advisory was withdrawn). The image scan's are in
  #1258: nine FFmpeg lines for the released 0.12.0 image until **2026-12-17** (they go with the next release, which
  carries opencv-python-headless 5.1.0.95; without a release by then the daily audit turns red on the released image
  again), and thirteen until **2027-01-31** for findings fixed only in FFmpeg 9.1, which no opencv wheel bundles yet
  (look for a newer wheel before renewing). The daily audit has been red since 2026-11-28 and stays red until #1258
  is merged.
- **The Postgres image's `zlib1g` line** (`images/postgres/Dockerfile`, #907) goes when `pgvector/pgvector` has a
  build newer than 2026-11-12.
- **Flaky tests:** #781 (the "search unavailable" answer in `ChatApiTests`) stays open until 2026-11-30; if it recurs,
  the job's log has *The query embedding of profile … is unavailable (…)*, which names the cause. #921's render test
  got a limit far above its own work (#970), and the conversation writer's and the reranker's elapsed-time assertions
  wider margins (#969); #921 is `thekim1`'s to close.
- **`gh pr edit` fails** on this repository (*Projects (classic) is being deprecated*) and changes nothing; edit a pull
  request with `gh api -X PATCH repos/thekim1/kalla/pulls/<n> -f title=… -F body=@file`.
- **Tests that share the job queue:** the nightly purge re-queues `delete-source` for every deleted source with live
  content (#884), so a test that queues a command for a deleted source can lose its lease (#897).
- **The demo seed's slug in a test:** `openwebui.spec.ts` leaves out the assistant named `demo-assistent` (#882).

## What the session of 2026-12-02 (night) did

On `~/research/rag`, as the main session; the user went to sleep half-way and said to work on until the points were
done or waited on GitHub.

- **Merged on the user's approval:** #1247, #1250 (#1236's fix), #1251 (the roadmap's stale lines), #1252 (the
  picomatch exception: its advisory was withdrawn).
- **Wave 5, built and checked, not merged:** B-113 (#1257), B-114 (#1261), B-115 (#1262), A-59 (branch pushed). One
  implementor per item in its own worktree; every diff read; every `Kalla.AdminApi.Tests` shard run as CI starts it
  (`scratchpad/shard.sh`, which is `backend-tests.sh`'s class lists for one shard); Vitest 849 on the joined tree.
  **The only call site of a write is the confirmation route.** In a real browser with the keyboard on the FakeGateway
  stack: 28 checks for the card (focus stays in the input, Enter does not apply, replaced and expired cannot be
  applied, the audit row's origin), 9 for the draft card with unsaved edits behind it, 8 for the switch and the Audit
  log. **The full accessibility spec on a fresh volume: 17 of 17.** Screenshots: `~/research/assistant-panel-shots/wave5/`.
- **M-23** (to-verify #192): the five tools against `gpt-6-luna` and `claude-haiku-5-5` on a cleaned copy, the worker
  stopped; the right tool and id for every request in Swedish and English, one card for a request for two changes, no
  card for a change without a tool or for either injected instruction. One finding, fixed in B-115: one-paragraph
  instructions showed as the whole paragraph removed and added.
- **Wave 6:** A-60 (#1254) with the generator and the checks; the image and the template (#1264); A-61 (#1263), its
  seven assistants pages read against the running pages as three users, twelve places corrected.
- **Also:** #1258 (opencv), #1259 (the gateway keys in one call), four reviews of stream b's and `thekim1`'s pull
  requests, #1260.
- **What looking at the page found that the tests had not:** the card showed raw codes and other words than the page
  beside it (*sync* for *fetch*), and unchanged facts twice under *Before* and *After*; both fixed before the pull
  requests.
- **Went wrong:**
  - **The session hit its usage limit an hour in** and stopped both implementors mid-work; both were resumed from
    their transcripts with a message, with nothing lost.
  - **The first accessibility run was wasted** (20 minutes): Open WebUI was switched off and the pilot journey needs
    it.
  - **A release note was pushed with a line the check refuses**, because the check's output was piped through `tail`
    and the chain went on; fixed in the next commit.
  - **An implementor's report was wrong about another item** (it said used proposals are never removed; B-113's
    migration removes them after a day), and its docs sentence followed the mistake; corrected before the commit.
  - **The user asked for the old FFmpeg exception lines to be replaced; they were kept until their date instead**,
    because the daily audit scans the released image. Said in #1258 and to the user.
- **Lessons** went into the handbook (*Pull requests and GitHub*, *Browser checks and this harness*, *Agents*).

## What the session of 2026-12-02 (evening) did

On `~/research/rag`, as the main session: the admin assistant's improvements landed, two proposals decided.

- **Merged, each approved as `Crotalus` on the user's word** (first for #1235 and #1237, then "review/merge as many
  as possible, using Crotalus if necessary", then by name for the ones opened later): #1235 (the frame and tool
  descriptions), #1237 (the loop's missing tests; `main` merged in and shard 4 re-run first: 117 passed), #1241 (the
  two proposals), #1242 (the handover), #1238 (the panel), #1239 (the link guard; `main` merged in, one conflict in
  `AdminToolRegistryTests.cs` with both sides kept, shards 3 and 4 and Vitest's 782 re-run), #1240 (A-58, the docs),
  #1244, #1243, #1245, #1246. #1234 closed.
- **The accessibility spec on the combined tree** (#1238 + #1239, a fresh volume, `ClamAv__Mode=off`): 15 of 16
  passed. The one failure was not theirs: on phones the user menu's sheet (B-112, on `main` since #1224) had list
  items under a `<ul role="group">`, which axe's `listitem` refuses in every theme at 390 and 320 px. Fixed in
  **#1244** (the group role on the wrapper); the test and the assistant panel's test passed on the patched tree.
  `e2e.yml` does not run on pull requests, so nothing else would have shown it before a release.
- **Asked, as four alternatives each** (fifteen questions): the four of proposal 06, the five of proposal 07, wave
  4's design points, #1205, and the approvals. The recommended option was taken each time.
- **Design and queues, the main session's own pull requests:** #1243 (writes: Decisions "Admin assistant" and "Tools
  and MCP", admin §18.11 to §18.15, tools §5.5 and §17, data-model, to-verify #192, B-113 to B-115, A-59, M-23),
  #1245 (admin §18 as wave 4 built it), #1246 (Decisions "Handbook", admin §19, data-model, to-verify #193 and #194,
  A-60 to A-62, B-116 to B-118, M-24, M-25, `handbook/**` in the ownership map).
- **Step 0 of proposal 07** on a copy of the development data (above).
- **#1223 reviewed** by a second agent reading the branch, its two main findings checked in the files before the
  comment was posted; its `backend` re-run once (red with no failed step), then red for real on a timing test.
- **Went wrong:** the copy of the development data held three crawl runs in `running`; starting the worker for the
  upload resumed them for about a minute (six rendered pages from two sites, perhaps a few plain fetches from
  umea.se) before they were cancelled and the sources paused. The first pause calls had been refused (400: the route
  wants the source's `version`) and the script went on to start the worker anyway. Nothing was written outside the
  throwaway volume.
- **Lessons** went into the handbook (*Pull requests and GitHub*, *Browser checks and this harness*).

## Known gaps, documented, not fixed

- **The Kubernetes upgrade to 0.9.0** (the upgrade guide's six steps) is read through, not run: no cluster, and
  Kubernetes is rendered only. The Compose upgrade script `upgrade-to-0.9.sh` has no test of its own either: its
  variable step was run by hand (#905), its volume copy only read.
- **Not tested anywhere:** Portainer itself (an upgraded stack boots in CI since #817, with Compose; from 0.6.0 since
  0.8.0); both wizards completed against a real provider in one deployed stack (the boot test has no provider and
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
- **`tests/e2e/specs/openwebui.spec.ts` is a by-hand spec** (project `openwebui`; the stack needs
  `FakeGateway__Latency__TokenIntervalMs=80` and `FakeGateway__Latency__AnswerWords=150` for its Stop check): not in
  `e2e.yml`.
- **The crawl setting `IncrementalSchedule`** is checked only for five tokens (nothing reads it yet); sources'
  schedules and `Settings.DefaultSchedules` are parsed properly since #791.
- **CI:** what `AdminApi.Tests`' collections wait for inside one process is not found; attaching a profiler
  (`dotnet-stack`) was stopped by the permission check. The user can allow it, or run it by hand.
- **A flaky gateway test:** `ClientAddressTests.Forwarded_address_is_used_only_through_a_trusted_proxy` failed in 2 of
  8 local runs of the gateway's `Gateway.Tests`. If a gateway CI run fails on it, re-run the job.

## How to

- **A release:** the preparation as #788 did it (*Unreleased* in `CHANGELOG.md` and `docs/upgrade-guide.md` under the
  version, `docs/portainer.md`'s version, the ticked queue items to `plans/archive/work/to-v<version>.md`, the
  roadmap's table; `scripts/unreleased.py fold` moves `changes/` in); **after it is squash-merged**, the dry run on
  `main` itself (`gh workflow run release.yml --ref main -f version=X.Y.Z-dryrun -f e2e=true`), then an annotated tag
  on **that same commit**, with nothing merged in between: the tag run's `gate` matches the dry run by commit, and a
  dry run on the release branch never matches the squash commit (0.11.0's ran on `3b8f85f6`, its tag is `a3076ed4`;
  #1114's review). With the user's go-ahead; pushed by `thekim1` or the user: release tags are protected, *Start
  here*. Then the pin pull
  request that `release.yml` opens: it starts no checks, so close and reopen it before merging (handbook, *CI and
  releases*). The upgrade boot test starts from `release.yml`'s `UPGRADE_FROM` (0.6.0); its images must still be on
  ghcr.io.
- **Show a deploy change before a release:** a dry run from the branch (`gh workflow run release.yml --ref <branch>
  -f version=X.Y.Z-dryrun -f e2e=true`, about 30 minutes, with the runners idle). The boot-only run
  (`-f portainer_boot=X.Y.Z`) takes minutes but uses that version's images already on ghcr.io, so it only fits a change
  that needs no new image.
- **Rebuild the Portainer stack:** `sh deploy/portainer/build-stack.sh v0.13.0` (Fors's release; or its next one);
  `--check` is what `deploy-checks` runs.
- **Try Källa's wizard locally** (a throwaway volume each time): `export FakeGateway__Enabled=true
  Seed__Enabled=false Parser__Mode=off Render__Mode=off OpenWebUi__Enabled=false ClamAv__Mode=off
  DevelopmentVolumes__Postgres=<a throwaway name> Setup__Try=true`, `aspire start …`, `aspire wait admin-ui`; the code
  is in `aspire logs adminapi | grep 'Setup code:'`; the provider is `https://localhost:7411/realms/fors`, the clients
  `kalla-admin` and `open-webui-dev` (secrets: the AppHost parameters `oidc-client-secret`,
  `openwebui-client-secret`), the user `rag-platform-admin`. Afterwards `aspire stop --all`, wait, `docker volume rm`.
  Or run the spec: `tests/e2e/README.md`. On a FakeGateway stack the sign-in step shows the note that the gateway's
  sign-in is not set up yet (the fake announces the feature with no address).
- **Try the gateway's wizard locally:** in a gateway worktree, `Setup__Try=true Seed__Enabled=false
  DataApi__Enabled=false DevelopmentVolumes__Postgres=<a throwaway name>`, `aspire start --apphost
  src/Fors.AppHost/Fors.AppHost.csproj`, then `npx playwright test specs/setup.spec.ts` in
  `tests/e2e` (the gateway's `docs/local-development.md`, *Trying setup mode*). Port 5173 is taken here: set
  `ADMIN_UI_URL` to the port `aspire logs admin-ui` names and add that address's `/signin-oidc` to the `fors-admin`
  client in the bundled Keycloak.

## State

- **Release:** `v0.12.0` published 2026-11-28 (tag at `9c42b1da`, on Fors `v0.14.0`; the Portainer stack pinned to
  its images since #1141). `v0.9.x` and later are `ghcr.io/thekim1/kalla/*`, public, Apache-2.0. `v0.8.0` and earlier
  are Ume.Rag (`ghcr.io/thekim1/ume-rag/*`, EUPL-1.2).
- **Audit:** green on 2026-11-24 (run 45419469305); #1009 closed. The dated exceptions are in *Watch*.
- **What a deployer types in Portainer:** 1 value since 0.7.0 (`FORS_DOMAIN`, no secret).
- **On `main`, unreleased:** wave 3 so far (B-84 to B-89, B-93, B-99, B-100, B-103, B-105, B-107; A-44), the MCP
  simplification's design text and items (#1193, #1194), wave 4 complete (the admin assistant: B-108 to B-112, A-57,
  A-58, and the follow-ups #1235 to #1240, #1244, #1247), the designs of waves 5 and 6 (#1243, #1245, #1246), and
  #1250 to #1252. **Not on `main`:** everything of waves 5 and 6 that was built on 2026-12-02 (*Next session*).
- **Queues:** stream b: wave 3's tools (B-90 in review, #1223; B-91, #1256; B-92, #1255; B-97, #1228; B-94, B-96,
  B-98 open; B-95 merged, #1192), the serving side of ingestion breadth (B-101, B-102, B-104), wave 5 (B-113 to B-115
  built by the main session, in review) and **wave 6 (B-116 to B-118, open; B-116 waits on a question)**; B-42 to B-46
  wait on live checks, the B-L items on the gold set. Stream a: ingestion breadth (A-45 to A-54), A-56, A-59 (built,
  waits on wave 5's merges), A-60 and A-61 (in review), **A-62**, the live block (A-L1 to A-L10), A-34 and A-35's live
  checks. Main: M-4, M-23 (done, its row waits in the plans branch), **M-24, M-25**. The ticks are in the open pull
  requests: check a queue file on `main` before relying on this line.
- **Open issues that matter:** #1260 (ten faults in the assistants pages), #1249 (the main session takes B-113 to
  B-115; close when wave 5 is in), #1191 (ownership of the generated stack
  file, #1202), #1190 and #1189 (B-95's follow-ups), #1199 (CI's SDK and MTP), #1200 and #1201 (flaky), #1135
  (wave 3), #1147, #1084 (the timing, P7), #993, #995 (docs), #333, #100 (the grading script for the go-live gate),
  #48. In Fors: #143 (the upgrade script), proposals #108 and #109, #99, #91, a flaky test #124.
- **Dependabot works:** grouped pull requests; `.github/dependabot.yml`'s header lists where a pin is repeated.
  Playwright is bumped by hand, in the package list, the renderer image and its lockfile together (#907).
- **The user's machine (`~/research/rag`), not the machine of session 56:** the main clone on `main`. **Eleven
  worktrees beside it, one per open branch** (`git worktree list`): `rag-b113`, `rag-b114`, `rag-b115`, `rag-a59`,
  `rag-a60`, `rag-a60rest`, `rag-a61`, `rag-design`, `rag-keys`, `rag-opencv` and this handover's; remove each with its
  branch when its pull request is merged. `rag-a59` holds the whole of wave 5 joined and has its packages installed
  (`src/admin-ui`, `tests/e2e`): start a stack from there to look at the card. No stack is running, no test volume is
  left (`kalla-e2e-postgres`, `kalla-m23` and `kalla-a61-read` are removed), and the scan's local parser image is
  removed. About forty local branches of earlier sessions are still in the clone; their pull requests are long merged
  and they can go. Screenshots: `~/research/assistant-panel-shots/` (`wave5/` is this night's). Docker works without
  sudo; there is no sudo; Docker Desktop may have to be started from WSL (handbook).
  - **The development stack is under the new names** (session 53; the old `ume-rag` data removed in session 54):
    secrets in `kalla-apphost-dev`, data in
    `kalla-dev-postgres`, `kalla-openwebui-data` and `kalla-clamav-db`. A start against a real gateway needs
    `Gateway:Services:<service>:Key` first; until then start with `FakeGateway__Enabled=true` (handbook, *Local stack*).
    Stop it with `aspire stop --apphost src/Kalla.AppHost/Kalla.AppHost.csproj` (the permission check stops `--all`).
  - **Local images:** `kalla.local/renderer:ci` (Playwright 1.65.1; the worker's render tests take it through
    `KALLA_TEST_RENDERER_IMAGE`).
  - **Docker's default address pools are full** (about 25 unused networks of other projects): a new Compose project
    needs explicit subnets, or a `docker network prune` by the user. The machine's name is upper case and does not
    resolve inside containers. Neither `gh` token has `read:packages`; Källa's images are public.
  - **Tools:** `kubectl` is installed (`kubectl kustomize` renders the overlays); `actionlint` is at
    `/snap/bin/actionlint`; `shellcheck` and `pwsh` are not installed; `grep` is ugrep. Playwright's Chromium and
    Firefox are in `~/.cache/ms-playwright`. The Aspire CLI is at
    `~/.nuget/packages/aspire.cli.linux-x64/13.6.1/tools/net10.0/linux-x64/aspire` (not on PATH).
- **`thekim1`'s machine:** a fresh clone after the rename; its development data starts empty under `~/.kalla`.
- **Fors on the user's machine:** `~/git/llmgateway` is a clone of `thekim1/fors` on `main` at `v0.13.0`
  (`9dc9315`); read a release with `git show v0.13.0:<path>`. The remote is still named `thekim1/llmgateway` there
  (GitHub redirects); push with the `gh` credential helper. Merges and releases in Fors are the user's; its rules:
  draft pull requests (drafts run no CI), checks run locally first, squash-merge. Ports 5000 and 5173 are taken here
  (`ASPNETCORE_URLS=http://127.0.0.1:0` for its IntegrationTests).
