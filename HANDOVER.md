# Handover

State of the Källa work for the next session, rewritten each session (earlier ones: `git log -- HANDOVER.md`). **Last
release `v0.12.0`** (2026-11-28, tag at `9c42b1da`, on Fors `v0.14.0`). **On `main` since:** P2 wave 3 in progress
(stream b's tools B-84 to B-89, B-93, B-99, B-100, B-103; stream a's worker split A-44), the MCP simplification's
design text (#1193, #1194) and, from 2026-12-01, the **admin assistant** as P2 wave 4 (#1204: Decisions "Admin
assistant", admin §18, tools §17), **built and merged the same day** (B-108 to B-111, A-57; A-58, the docs, is
open). Three machines have worked on it: `~/research/rag`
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

## Start here (the session after 2026-12-02)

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

**Next session: land the admin assistant's improvements, then the user's two proposals** (2026-12-02). Seven pull
requests are open from the session of 2026-12-01 (night); they wait on the user's approval, in this order:

1. **#1235** the frame and tool descriptions, tuned against real models. **First**: #1239 is built on it.
2. **#1237** the tests B-109's code had none of (tests only). Touches `AdminAssistantTests.cs` as #1235 does, in
   other places: whichever lands second gets `main` merged in and shard 4 re-run (`scripts/ci/backend-tests.sh`'s
   grouping; the session ran a shard as one process with a scratchpad script built from its Python block).
3. **#1238** the panel: Escape closes it docked too, *Scope* as a line, the starter, the *Open assistant* skip link,
   **docked only from 1,536 px** (the user's choice of four).
4. **#1239** the link guard (the user's choice of four): `tool_read.routes[]` and the panel links only paths the
   conversation was given. After #1235 is squash-merged it shows conflicts or a doubled commit: merge `main` in, or
   rebuild it as a fresh branch with its own four commits cherry-picked (handbook, *Pull requests and GitHub*).
   Conflicts trivially with #1238 in `AssistantPanel.vue`, its spec and `accessibility.spec.ts`; the two merged
   cleanly on the local branch `tmp/e2e-combined` (worktree `~/research/rag-e2e`; never push it, remove both).
5. **#1240** A-58, the docs. **After #1238 and #1239**: the pages describe the panel as those make it.
   `docs/security-events.md` is stream b's path, so its two rows (what 6006 and 5014 carry for the assistant) are in
   the handover's own pull request (#1242), not in #1240.
6. **#1241** two proposals, not adopted (below).
7. **#1242** this file, the handbook's lessons and the two rows of `docs/security-events.md`.

**Then, the user's to decide** (each as four alternatives with one recommendation):

- **Writes through the assistant as the signed-in user**
  (`plans/proposals/admin-assistant/06-writes-as-the-signed-in-user.md`, its §9): whether and when, the first tools,
  who switches it on, the DPIA sentence. Nothing of it is built. Adopting it starts with the design pull request
  (item M in its §8), then B-113 to B-115 and A-59.
- **The handbook as a knowledge base in Källa itself**
  (`…/07-the-handbook-as-a-knowledge-base.md`, its §10): a thirteenth read tool `search_handbook`, the bundled
  source, who else may use it, missed queries, how much handbook first. Its step 0 is a one-day experiment that needs
  no decision: upload today's `docs/*.md` into a throwaway knowledge base and ask twenty product questions.
- **The design points of wave 4's pull requests** (#1208, #1221, #1217, #1230, *Design deviations*): the session's
  reading is that all are as-built facts to write into admin §18 in one pull request (the *Mirrors* column for
  `get_assistant`, `list_runs` and `get_run`; V30 answers `invalid_value`; `status.step` is a string; `ExpiresAt` is
  the session's absolute limit; `limit_reached` also for `context_length_exceeded`; `tool_read` only for a call that
  ran; `Level` is a string; the drawer on `ModalDialog`). #1240's body lists what the code says beyond §18.8 (the
  outcomes, the metric tags). Not written: the user asked for each as a line to decide.

**What a real model still gets wrong** (two EU models through Fors, 2026-12-01; #1235 has the table):

- **It cannot find a person.** *Why can't Anna use Turkos?* now ends in a request for her Open WebUI user id or Entra
  object id; before #1235 one model passed her name as the id and reported "allowed". The user chose no new tool.
- **Sources have no search by name.** It lists the sources of every knowledge base (6 to 7 of the 8 calls, fine up to
  about seven knowledge bases) or, for a change request, links the knowledge base list. The user chose no new tool.
- **A long list is cut mid-JSON.** A result is capped at 16,000 characters; a list row is 450 to 750, so `limit: 50`
  on knowledge bases or cost rows is cut after about 21 rows with the marker (the totals come first and survive).
  Not seen on the development data (five knowledge bases); the schema now tells the model to leave `limit` out.
- **Time to the first word is 3 to 15 seconds**, more with several steps; one model spends 500 to 1,300 output tokens
  on a short answer (reasoning). The activity line covers it; nothing to fix in Källa.
- **Cost** was $0.0002 to $0.0016 a turn at that gateway's prices ($0.10 / $0.50 per million). Twelve schemas are
  12,900 characters, 2,400 to 6,500 prompt tokens a step depending on the model. At $3 / $15 per million a six-step
  turn would be about $0.09 uncached and the $0.05 limit ends it early.
- **`<system>` is not a reserved tag** (tools §3.8), so it reaches the model as written inside the untrusted block.
  Not obeyed by either model. Whether to add it to the list is stream b's (not filed).
- Fixed in #1235 and worth knowing if they return: `failed: 3` read as three failed documents; an English question
  answered in Swedish because the data was Swedish; a change request that spent all eight calls; a link built from
  an id with one character wrong (also #1239).

**How to run the assistant against a real model on this machine:** `Gateway:Services:admin:Key` is now set in the
`kalla-apphost-dev` user secrets (the interim gateway's key, copied from `rag_key.txt` without printing it; the
user's choice, ceiling `Eu`). Start the stack as the handbook says, on a copy of the development volume
(`DevelopmentVolumes__Postgres=<copy>`; the session's copy `kalla-assistant-real` holds three failed runs and a paused
source added by hand, an injected run report and source name, and no manual `claude-haiku-5-5` row), stop the worker
at once (`aspire resource worker stop …`: its scheduled syncs would crawl the real sites), then *Settings → Admin
assistant*: `gpt-6-luna` or `claude-haiku-5-5`, *EU*. **A manual `GatewayModels` row hides the gateway's row of the
same name** (#1236): on `kalla-dev-postgres` itself `claude-haiku-5-5` is such a row with no tool support, so only
`gpt-6-luna` can be chosen there until #1236 is settled. The gateway sits behind Cloudflare, which refuses Python's
default client name (403, error 1010): a script that calls it sets a plain `User-Agent`.

**Open when this was written** (2026-12-01, late evening), in order:

0. **New on 2026-12-02:** #1234 (the announcement to stream b for the work above; close it when the six are merged),
   #1236
   (the manual model row). #1235's first `backend` run failed in
   `GatewayClientTests.The_context_read_names_the_organisation_and_the_integration_api`
   (`OrganisationName` null; `Kalla.Api.Tests`, untouched by the change) and passed on a re-run: a flake to file if it
   returns.
1. **The admin assistant is on `main`, complete but for its docs** (the user had this machine build wave 4,
   #1207, closed): #1208 (B-108), #1211 (the shared tool-calling parts of tools §17; #1203, closed), #1221 (B-109),
   #1222, #1227 and #1229 (B-110, the twelve tools), #1217 (B-111, the panel) and #1230 (A-57, the Settings
   section), each approved as `Crotalus` on the user's word and merged. Checked on a FakeGateway stack started from
   `main` at `17f33538`: the twelve tools in `capabilities`, both of the user's questions answered through the loop
   with links, the panel at 1,440 and 320 px. The button moved to the right end of the top bar afterwards (#1232,
   the user's choice over an edge handle). **Open: A-58 (the docs)**, stream a's, not started.
2. **#1205, the visual roadmap** (`plans/roadmap.html`): waits on the user's approval. Its worktree is
   `~/research/rag-roadmap`; remove it and the branch once merged. Its data goes stale as items land (wave 4 is now
   done but for A-58).
3. **#1204 is closed** (its commit was on `main`; the state never caught up).
4. **Stream b builds on the shared parts**: #1223 (`thekim1`'s B-90) uses `Kalla.Tools.Results.ResultNormaliser`
   from #1211. Open and not reviewed here: #1223, and whatever `thekim1` opened later. New issues from this
   session: #1226 (a timing comparison in `WritePathTests` that flakes). Asked of stream b and not queued: a
   platform-admin route that lists every gateway key (A-57's key picker makes one request per department, #1230).
5. **Not decided, don't design or queue:** writes through the admin assistant (the proposal's phases 2 and 3,
   `plans/proposals/admin-assistant/`) and the audit origin column. Decisions "Tools and MCP" is unchanged.
6. **Review while they are open:** #1192 (B-95, the platform MCP server `/mcp`, `thekim1`'s; its follow-ups are
   #1190 and #1189) and #1202 (the main session's own: a generated file follows its sources in the ownership map,
   #1191). Neither was looked at on 2026-12-01.
7. **Stale text in `plans/roadmap.md`** (found while drawing #1205, not fixed): wave 2's status line still says
   *unreleased* (it is in `v0.12.0`); *Meanwhile* still calls wave 1 "the code work"; the test-chatbot paragraph says
   the VM is on `v0.5.0` "today". `plans/archive/work/to-v0.8.0.md` dates `v0.8.0` a day early (2026-11-18; the tag
   and the changelog say 2026-11-19).
8. **The dated exceptions expire on 2026-12-17 and 2026-12-18** (*Watch*): the parser's opencv wheel (#958, try
   `opencv-python-headless` 5.1.0.95) and picomatch in the admin UI's build.
9. **Carried over from the last handover, not looked at on 2026-12-01** (check each before relying on it): #1084's
   timing (the next tag run's `build` steps; P7 on a parser pull request); #1147 (the renderer spike doesn't
   restore); Fors #143; the NVDA pass on 0.12.0 (the user's team); the chat stage metrics of chat §17 and a filter
   for files not scanned for malware, neither queued; B-83's hand-off (`e2e.yml` runs only `pilot` and
   `accessibility`); a paused upload source still takes a commit (#1024); the docs issues #993 and #995; #925's
   steps 2 to 4; the repository variables (#905). New since: #1199 (CI's SDK 10.0.401 runs zero MTP tests), the
   flaky tests #1200 and #1201.

### Waiting on the user

- **The DPIA and the admin assistant** (Decisions "Admin assistant"): whether G1 has to name the assistant before a
  platform admin chooses the `Eu` ceiling, and whether anything it sends must stay on-prem. The user takes it to the
  data protection officer. What to tell them: it only reads what the signed-in user can already see and changes
  nothing; it sends staff names and roles, names and settings of assistants and knowledge bases, titles, URLs and
  error texts from crawled pages, and usage and cost figures to a model through the gateway; no conversation is
  stored; nothing is sent until a platform admin switches it on. It doesn't block building on FakeGateway. `OnPrem`
  needs an on-prem model with tool support, which waits on M2's hardware (to-verify #190, #191).
- **Writes through the admin assistant:** the user's decision, after phase 1 has been used.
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
- **The dated exceptions expire:** the scan's FFmpeg CVEs in the parser's opencv wheel (eleven, until 2026-12-17,
  `scripts/audit/image-scan-exceptions.txt`, #818) and picomatch in the admin UI's build (until 2026-12-18,
  `scripts/audit/npm-production-exceptions.txt`, #853). Before then: a newer wheel or picomatch fix, a new date with
  a reason, or drop the dependency. **opencv-python-headless 5.1.0.95** came out 2026-11-17 (the pin is 4.14.0.94);
  the parser's uv cutoff lets it in from about 2026-11-25: try it (Docling needs only `cv2.resize`, `cv2.dilate` and
  border constants) and see whether its wheel bundles a fixed FFmpeg. picomatch had no fix on 2026-11-20.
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

## What the session of 2026-12-01 (night) did

On `~/research/rag`, as the main session: the admin assistant against a real model, at the user's request.

- **Asked first** (four alternatives each): the user's order; the interim gateway; `Eu` on a copy of the development
  data; a mid-tier model, then a small one (the gateway has two tool-capable chat models at one price, so both were
  run in full). Later: dock from 1,536 px; no thirteenth read; the link guard in the panel.
- **Ten turns (the eight questions, two of them with and without page context) on each model**, before and after the
  changes, through a recording proxy in the scratchpad (the only place the transcripts were; gone with the session).
  Each answer checked against the data, every link against the routes the tool results gave. Injection through a run
  report and a source name: wrapped as untrusted, `</tool_result>` neutralised, 5014 raised, not obeyed, and both
  models said the result held instructions.
- **Three implementors, each in its own worktree**, each report checked by reading the diff and re-running its tests:
  the missing tests (#1237; it also showed its tests fail when the code is broken on purpose), the panel (#1238, then
  the link guard's panel half in #1239), the docs (#1240; that agent would not commit, the main session did).
- **In a real browser** (a Node script on `tests/e2e`'s Playwright, signed in once): the panel's five changes by
  keyboard at 1,700, 1,440, 390 and 320 px in the three themes; a link from a real answer opened the run's page; the
  link guard kept 17 real links. Screenshots: `~/research/assistant-panel-shots/panel-fixes/`.
- **What the browser and the wire showed that the tests had not:** every item of *What a real model still gets
  wrong* above; that `e2e`'s accessibility spec scripted a `tool_read` without `routes` and expected the docked
  panel at 1,440 px (updated in #1238 and #1239, since `e2e.yml` does not run on pull requests).
- **Lessons** went into the handbook (*Agents*, *Browser checks and this harness*).

## What the session of 2026-12-01 (evening) did

On `~/research/rag`, as the main session, building stream b's wave 4 at the user's request.

- **Announced first** (#1207), and asked the user about B-109 when B-90 and B-92 were found unbuilt: of four
  alternatives the user took *the shared parts only*, then B-109 (said on #1203).
- **One implementor per item, each in its own worktree**, every report checked by reading the diff and re-running
  its test classes; the agents would not commit, so the main session committed. What each was shown by:
  - **B-108** (#1208): `AdminToolDefinitionTests` 4, `AdminToolRegistryTests` 8, and the moved routes' classes.
  - **Shared parts** (#1211): the chat client's byte pin, the parser, the fake's modes, the normaliser; `ChatApiTests`
    185 unchanged.
  - **B-110**, three branches: the registry tests grow to 19 with the twelve tools; a `rag-editor` gets
    `get_object_costs` and neither `get_cost_report` nor `explain_access`.
  - **B-109**: `AdminAssistantTests` 17 (the loop, off and on, the conversation, injection, telemetry, the
    hold-back); the stack file's `--check` is current. The main session added tools §6.7's hold-back to the loop:
    as first built, a normal answer arrived as one block.
  - **B-111** (#1217): Vitest 743; the accessibility case passed locally.
- **Shown end to end in a browser** on the FakeGateway stack with the demo seed, from the local-only branch
  `main-session/assistant-demo-local` (B-109 + B-110 + B-111 merged; never push it): switched on with `PUT
  /api/settings/admin-assistant` (`fors/chat-eu`, `Eu`), both of the user's questions answered through the loop and
  `get_overview` with links, with the keyboard, at 1,440, 390 and 320 px in the three themes. Screenshots:
  `~/research/assistant-panel-shots/` (`final/`, `final-sync/`, `settings/`).
- **What the browser found that the tests had not:** the assistant's Build tab clipped under the docked panel
  (layouts now follow the page's room, `usePageWide`); Escape in the drawer left focus on `<body>`; department codes
  in the Scope sentence; the top bar wrapping at 1,280 px; a 600 px panel at 1,280 px squeezing stream a's crawl
  settings form (the docked width is now limited by the window).
- **What CI found that the local runs had not** (each fixed before its merge): B-109's loop tests signed in as a
  platform admin and, in CI's shard, read another class's `sensitive` object from the shared database, so the
  conversation tightened and the turn ended (they now run in a department of their own with a foreign `sensitive`
  assistant seeded as a guard); two of them assumed the registry held three tools and failed once B-110's first
  batch was on `main` (caught by merging `main` in and running the shard **before** approving); B-105 landed first
  and took the error-code contract with it (both sides' codes kept, `error-codes.json` regenerated with
  `AdminContractTests`, not `PermissionMatrixTests`); the `admin-ui` job was red everywhere on two new dev-only npm
  advisories (#1216: #1219 and `thekim1`'s #1220).
- **Known and left:** the FakeGateway answers both questions from `get_overview` with a canned summary (a keyword
  rule, not a model); pages built on `md:` breakpoints get a narrower column than they were designed for while the
  panel is docked (the side menu as a rail, or container queries, is a design decision); a turn with an assigned
  gateway key, the 48,000-character cap, a closed connection's cancellation and the gateway's
  `context_length_exceeded` and `budget_exceeded` mappings are in the code but have no test; the one-turn lock is in
  memory (one `kalla-admin` instance); the new metrics are not in `docs/runbook.md` (A-58); the accessibility spec
  has not been run over the new Settings page; design points to settle are listed under *Design deviations* in
  each pull request (§18.4's *Mirrors* for `get_assistant`, V30's code, the docked width, `status.step` as a
  string).
- **Lessons** went into the handbook (*Browser checks and this harness*).

## What the session of 2026-12-01 (day) did

On `~/research/rag`, as the main session.

- **The admin assistant, from proposal to queue.** Read `plans/proposals/admin-assistant/` (six files, written the
  same day), reviewed it against the code and rewrote it: read-only first, no MCP layer in the admin and no
  `/mcp/admin`, the ceiling kept for the whole conversation on the server, the limits of Decisions "Tools and MCP",
  more kept in the pages only. The user adopted phase 1.
- **Three questions to the user** (four alternatives each, the recommended one taken): the ceiling has no default and
  the assistant is off until a platform admin sets the model and the ceiling (the first answer, a default of
  `OnPrem`, cannot be served before M2's hardware); a read tool leaves its route's trace and no `ToolCallEvents` row
  (the table requires ids a built-in has none of); two cost tools, since `GET /api/costs` is `Manage` and the
  per-object cost routes are `Read`.
- **Checked in the code before the design:** the route and policy of each of the twelve tools; that Fors `v0.13.0`
  accepts function tools for every key (read, not run); that only `/api/audit` raises 6007.
- **#1204** (merged): the decision, admin §18, tools §17, data-model's `AdminAssistantConversations`, to-verify
  #190 and #191, the queue items, the proposal with its status line; then the wave picked as P2 wave 4. **#1203**
  to stream b.
- **Where the design left the proposal** (its status line lists them): no Ctrl J shortcut (the browser's downloads),
  ids instead of slugs, `list_runs` per source, the conversation id issued by the server, the rate limit a constant.
- **Approved as `Crotalus` on the user's word and merged:** #1193, #1194, #1204. The first try, on "do each of
  these", was stopped by the permission check; "approve them by switching identity" and "approve as Crotalus" went
  through. `gh pr merge` was stopped once too and went through after the user's "go on". #1204 had `main` merged in
  first (two conflicts, both sides kept), since a push after an approval dismisses it.
- **#1205** (open): the visual roadmap, built by a subagent in its own worktree from the roadmap, the queues and the
  changelog; the main session read the diff and three screenshots, checked the wave 3 and 4 graph and reloaded the
  page in headless Chrome after its last edit. The other statuses on it are the subagent's reading.
- **A lesson:** when GitHub answers a merge with 502 and then *Merge already in progress*, the merge can still land
  minutes later while the pull request's state says open. Read `git log origin/main` before trying again.

Earlier sessions: `git log -- HANDOVER.md` (session 60's reviews and decisions are in #1149's version).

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
- **On `main`, unreleased:** wave 3 so far (B-84 to B-89, B-93, B-99, B-100, B-103; A-44), the MCP simplification's
  design text and items (#1193, #1194), and the admin assistant's decision, design and queue (#1204).
- **Queues:** stream b: wave 3's tools (B-90 to B-92, B-94 to B-98, B-105 to B-107 open; B-95 in review, #1192),
  the serving side of ingestion breadth (B-101, B-102, B-104), wave 4 (B-108 to B-111); B-42 to B-46 wait on live
  checks, the B-L items on the gold set. Stream a: ingestion breadth (A-45 to A-54), A-56 (tools in the deployment),
  wave 4's A-57 and A-58, the live block (A-L1 to A-L10), A-34 and A-35's live checks. Main: M-4.
- **Open issues that matter:** #1203 (the seams for the admin assistant), #1191 (ownership of the generated stack
  file, #1202), #1190 and #1189 (B-95's follow-ups), #1199 (CI's SDK and MTP), #1200 and #1201 (flaky), #1135
  (wave 3), #1147, #1084 (the timing, P7), #993, #995 (docs), #333, #100 (the grading script for the go-live gate),
  #48. In Fors: #143 (the upgrade script), proposals #108 and #109, #99, #91, a flaky test #124.
- **Dependabot works:** grouped pull requests; `.github/dependabot.yml`'s header lists where a pin is repeated.
  Playwright is bumped by hand, in the package list, the renderer image and its lockfile together (#907).
- **The user's machine (`~/research/rag`), not the machine of session 56:** the main clone on `main`, with one
  worktree, `~/research/rag-roadmap` (#1205; remove it when that is merged). The wave 4 worktrees and their local
  branches are removed. **A FakeGateway stack with the assistant switched on was left running from the main clone**
  for the user to try (volume `kalla-assistant-demo`, admin UI `https://localhost:5174`, user
  `rag-platform-admin`): if it is still up, stop it with `aspire stop --apphost src/Kalla.AppHost/Kalla.AppHost.csproj`,
  then `docker volume rm kalla-assistant-demo`. Screenshots of the panel, the Settings section and the button are in
  `~/research/assistant-panel-shots/`. Docker Desktop was not running at the start of the session and was started from
  WSL.
  Docker works without sudo; there is no sudo.
  - **Left by the session of 2026-12-01 (night):** worktrees `~/research/rag-tests` (#1237), `rag-panel` (#1238),
    `rag-guard` and `rag-e2e` (local only), `rag-docs` (#1240), `rag-proposal` (#1241), `rag-handover`; the main clone
    is
    on `main-session/assistant-link-guard` (#1239). Remove each worktree and branch when its pull request is merged.
    Volumes `kalla-assistant-real` (the copy with the seeded failures) and `kalla-e2e-postgres`: remove when done.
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
