# Roadmap

Where Källa stands and what comes next: **the one place for the plan ahead.** The binding rules are in
[`decisions.md`](decisions.md) and the design documents ([`README.md`](README.md)); the work items are in
[`work/`](work/), and `HANDOVER.md` links here instead of restating it. The main session updates this page when a step
lands or an input arrives.

A visual version exists in [`roadmap.html`](roadmap.html) (open it in a browser); this Markdown file remains the source of truth.

## Done

| Release | Result |
|---|---|
| `v0.1.0` (2026-10-31) | **P0 foundation:** repo, AppHost, schema, Postgres image with pgBackRest, Keycloak, FakeGateway, parser contract, CI; deploys from a digest-pinned bundle, restore drilled locally ([`archive/p0/`](archive/p0/README.md)) |
| `v0.2.0` (2026-11-08) | **P1a + P1b code:** crawl, upload, parse, embed, hybrid retrieval with citations, chat API behind Open WebUI, admin UI for the pilot journey, evaluation, publish and rollback, JavaScript rendering, optional rerank. Demo 2026-11-01 on a 200-page umea.se slice ([`archive/p1/`](archive/p1/README.md), [`archive/p1b/`](archive/p1b/README.md)) |
| `v0.3.0` (2026-11-10) | Deployment options matching the gateway's, upload knowledge bases, legacy Office formats, the #499–#513 review fixes |
| `v0.4.0` (2026-11-11) | Answer length from the model, editable embedding profiles, prompt texts as settings, keyword statistics in the worker, lower idle cost |
| `v0.5.0` (2026-11-13) | **Gateway integration phases 1–3** (#580): one credential key per service, a gateway key per assistant and knowledge base that every call runs as, organisation and models from the gateway's context (no Data API), **cost attribution** stages 1 and 2 (built; stage 2's live done-when waits on step 0 below) with the gateway's cost and budgets beside Källa's, refusals in chat and admin, content retention, malware scan optional |
| `v0.5.1` (2026-11-13) | Easier deploys with Portainer: the gateway and Källa as one stack with every image pinned, Open WebUI in it, a variables file, a checklist of what is still missing, gateway keys that apply without restarts |
| `v0.6.0` (2026-11-15) | A deploy that needs only what a process can't start without (M-17): the gateway creates Källa's credential keys, the rest comes from the gateway, the admin UI or the stack; apps and keys connected in one go (M-16); the admin UI review (M-19); the fixes of the 2026-11-14 review (#694) |
| `v0.7.0` (2026-11-16) | **The setup wizard** (M-20): sign-in set in the browser with a setup code and a test sign-in; a new Portainer stack needs one typed value, `FORS_DOMAIN`, and no secret, with the gateway's wizard first (gateway `v0.11.0`); retired deployment variables named (M-21); three hot paths of #764 |
| `v0.8.0` (2026-11-19) | **The deploy simplification** (M-22): one service file and one bootstrap for Compose, Portainer and Kubernetes, upgrades in one step from 0.5.x, one escrow set, Open WebUI off unless asked for; continue a crawl run and its live progress; the images' security updates and a daily image scan (A-27, #818) |
| `v0.9.0` (2026-11-21) | **Källa and Fors** (#899): the rename from Ume.Rag, licence Apache-2.0, on Fors `v0.12.1`, with an upgrade path for Compose, Portainer and Kubernetes; delete knowledge bases, sources and assistants, with what they held purged (#878); source dates, escalation and topics in the chat API (F4, F3, F8); the images' security updates from the first scan of 0.8.0 |
| `v0.9.1` (2026-11-21) | **The upgrade without SQL by hand**: the one-shots `kalla-roles` and Fors `v0.12.2`'s `roles` rename the database roles, so a Portainer stack is upgraded by renaming its variables and updating once; the admin shows evaluation questions whose documents were deleted (B-60, #893); the admin's name is Källa |
| `v0.9.2` (2026-11-21) | **Rendering works again**: the worker image carries `libatomic.so.1` for Playwright 1.65's driver (#927), with the driver started inside the built image in CI and the release; topic rules take a pasted address and the Topics tab says how to set them (#929) |
| `v0.10.0` (2026-11-23) | **P2 wave 1, assistants and answer quality** (B-54 to B-59): templates, copy, version diff, test questions after every publish, the nightly answer run, Home's *Needs attention*; personal-data highlights and Clear (B-63), a source's pause and schedule (B-70); on Fors `v0.13.0` with its logo; the Feedback API limited to its roles (#1014), drafts kept to their department's knowledge bases (#983), Debian fixes in three images (#1010) |
| `v0.11.0` (2026-11-24) | **The admin UI reworked** (UX pass B-74 to B-82): one primary action and ⋯ menus, the save bar, the assistant's five tabs with the test beside the draft, the knowledge base's six tabs and tiles, filters as chips in the address, the side menu and Home, the Publish dialog; topics picked from the sections found (B-64); cost per outcome (B-61), the content-gap report (B-62), downvotes per document (B-66), progress and nearest subject in the chat extension (B-72, B-73), replace an upload by name (B-83); on Fors `v0.13.0` |
| `v0.12.0` (2026-11-28) | **P2 wave 2 and the Compose host layout**: the drawn Map (B-67), unused assistants with *Archive* and *Keep* (B-68), accuracy over time (B-69), the topic form and preview (B-65), the next run from the shared schedule rule (B-71); the state directory `/etc/kalla`, `deploy/doctor.sh`, data on a host disk and the host units by project (#1101 D1 to D8); an answer with no text retried, else unavailable (#1106); releases that reuse the dry run (#1084); on Fors `v0.14.0` |
| `v0.13.0` (2026-12-03) | **P2 waves 3 to 6**: skills, hosted MCP tool servers with approvals, grants and drift, and the agent loop (B-84 to B-107, A-56); `/mcp` with *Access over MCP* on the Sharing tab (B-95, #1190); the admin assistant with thirteen read tools and its *Writes* switch shipped off (B-108 to B-115, A-57 to A-59); the handbook and Help, its search off by default, recall@5 86.5% (A-60 to A-62, B-116 to B-118); e-mail with attachments as child documents (A-48, B-104), site-profile learning (A-45), publish plans as a table (A-52, B-102), the worker split (#511); on Fors `v0.14.0` |
| `v0.13.1` (2026-12-11) | **Security patch on 0.13.0, on Fors `v0.15.0`**: .NET 10.0.16 (GHSA-jhxf-6qff-p2jg) in every service and the gateway, ClamAV 1.4.7, Postgres's glibc and openssl, filelock 4.3.2 and uv 0.13.13 (#1453, #1458; the parser image's glibc and openssl wait for #1454); built from the `v0.13.0` tag |

What is left before go-live is live work, and every step of it waits on an input from people. **P2 code is built
beside it since `v0.9.0`** (user, 2026-11-20; Decisions "P2 starts before go-live"): *P2 Broaden* below.

## Now: the test chatbot (before the umea.se pilot)

Decided by the user, 2026-11-13 (Decisions "Test chatbot before the umea.se pilot"): a test chatbot on **DoIT's support
documents**, uploaded, for a **small test group** in Open WebUI, on the user's own deployment of Källa and the
gateway (the VM, first deployed at `v0.5.0`; T1's row has its upgrade). It shows how well uploaded documents answer real questions before the umea.se pilot. Case plan:
[`cases/support-assistant/`](cases/support-assistant/README.md) (`07-rollout.md` §0b and §1).
**The user's team sets up and runs the test chatbot themselves** (user, 2026-11-14): the agents don't plan or prepare
T2–T6; they fix what the team reports and answer questions.

| # | Step | Input it waits on | Owner | Status |
|---|---|---|---|---|
| T0 | The gateway with Källa's integration and its three credential keys (`rag-api`; `rag-admin` with `organisation.read`, `usage.read`; `rag-worker` capped at `OnPrem`+`Eu`), the EU chat and embedding models, DoIT's department and team, and an assigned key for the assistant and the knowledge base (`docs/production-setup.md` *Gateway credential keys*) | the gateway deploy | user | **done** with the 0.5.0 deployment (user, 2026-11-21) |
| T1 | Källa `v0.5.0` deployed as one Portainer stack with the gateway (`docs/portainer.md`; Keycloak realm, Open WebUI, ClamAV on), checked with its read-backs. It moves to `v0.9.1` on Fors `v0.12.2` in one update, with no SQL by hand (`docs/portainer.md`, *Upgrade*); `thekim1` does the upgrade (user, 2026-11-21; #920) | T0 | user | **deployed** (user, 2026-11-13: "0.5.0 deployed fine", with the Portainer stack and the `openwebui` and `clamav` profiles); read-backs to confirm |
| T2 | The test group's accounts (Keycloak or the gateway's sign-in) and their Open WebUI access; DoIT's admin in the admin UI | T1 | user | open |
| T3 | DoIT's documents: the source inventory, then an upload knowledge base `support` (`internal`) with preview, first sync, run reports and the personal-data report (`02-knowledge-base.md` §5) | DoIT's files | user | open |
| T4 | Assistant `support`: the instructions of `04-assistant.md` §3, the knowledge base's key (V39), general knowledge `fallback`, a not-found text with the real escalation links; checked in the test panel with about twenty anonymised or invented tickets | T3 | user | open |
| T5 | The test group uses it in Open WebUI; feedback import on | T2, T4 | user | open |
| T6 | Findings back: answer quality per ticket, misses and their documents, upload gaps (U1–U7) seen on real files, the condense model, the live checks of the gateway integration (B-42–B-46, A-34, A-35) | T5 | user | open |

**Open question (user, with the data protection officer):** whether the test group's use needs the DPIA (G1), or part of
it, before T5: the documents are internal, Open WebUI keeps its own copy of each chat (W2), and real tickets wait for G1
in the case plan.

## Then: the umea.se pilot

**Go-live** (P1b done): the gate is met on hand-graded gold-set answers (correct ≥ 80 %, citation precision ≥ 90 %,
false not-found ≤ 10 %, off-topic answered "not found" ≥ 80 %), the DPIA (G1) is finished with W2 inside it, and one
pilot department uses its assistant in Open WebUI. The steps, in order; a step starts when its input exists.

| # | Step | Input it waits on | Owner | Status |
|---|---|---|---|---|
| 0 | The gateway and Källa as deployed for the test chatbot (T0, T1), or the test host's own | T0–T1 | user | after the test chatbot |
| 1 | Gateway and Keycloak for the pilot: pilot accounts, the key that allows the model `turkos` is published on | step 0 | user | open |
| 2 | U1 with the web editors, then the umea.se crawl in full and the `lastmod` sample's first pass (A-L1, A-L4) | U1 page URL, owner, contact | user + web editors | open |
| 3 | Gold set written with DoIT, entered (B-L2), run three ways by the worker's evaluation run; not-found thresholds set from it; answers hand-graded with `scripts/grading/` for the gate | the gold set and its reviewers | user + DoIT | open |
| 4 | Test host: deploy from the release bundle, restore drill, R1 performance test, a week of nightly evaluation (A-L5–A-L7) | test host, backup target, key-escrow location, runner (R1) | user, IT security | open |
| 5 | Checks on the crawled collection: `lastmod` result, freshness and HNSW recall, personal-data dry run (A-L8, A-L9) | steps 2, 4 | stream a | open |
| 6 | Live feedback import, banner and public-records route | G1 | user + data protection officer | open |
| 7 | Before go-live: the 7-day package rule applies again; `release.yml` and `entra.yml` on a runner of their own under a separate user (#704, Decisions "CI on the self-hosted runner"); LibreOffice placement with the parser sandbox question (Decisions "Parser"); to-verify #182–#184 (M-4) | – | streams, main | postponed on purpose (2026-11-08) |
| 8 | The gate graded by department reviewers; the pilot goes live (M-4) | steps 1–7 | user + main | open |

**Owners and dates** (umea.se pilot). The phase-start rule (`postponed-decisions.md`) asks for a named person and a date on every
input that blocks a phase. Still unnamed: A1, G1, U1, W2, R1 and the test host. Until the user names them, the
table says "user".

## Meanwhile: work that needs no input

The code work is P2's waves (*P2 Broaden* below): wave 3 is in progress, waves 4 to 6 are built and on `main`,
unreleased. Beside them, what is open without an input:

- **Checks before go-live:** done 2026-11-16 (results in [`work/results-main.md`](work/results-main.md)) but for
  row 96, the NVDA pass, which the user's team runs on Windows with [`work/nvda-pass.md`](work/nvda-pass.md) (user, 2026-11-22); row 110 needs no question to KB (user, 2026-11-21). The
  live block's rows are listed in [`to-verify.md`](to-verify.md) under each step.
- **Step 3 starts on working tools:** the grading tools ran end to end on a FakeGateway stack (2026-11-15: `answer` →
  graded CSV → `totals`, which exits 1 on a failing gate and 2 on an inconsistent file). The pilot assistant needs a
  description, a contact and a gateway key of its department that reaches both the chat model and the collection's
  embedding model at the assistant's ceiling.
- **Upload gaps** ([`proposals/upload-quality-review.md`](proposals/upload-quality-review.md), U1–U7): measured on 14
  public IT guides (2026-11-15). U1 is the largest loss: 18 % of the text is inside screenshots (19–76 % in
  step-by-step guides), none of it kept. U5 and U7 cost little. The same script (`scripts/upload-gaps/measure.py`)
  runs on DoIT's files at T6.
- **Not tried anywhere yet:** Portainer's own *Update the stack* on an upgraded stack (the VM's move to `v0.9.1` is
  the first), and both setup wizards completed against a real provider in one stack. CI boots and upgrades the stack
  with Compose.
- **Support chatbot F10, F7 and F6** (cost per outcome, the content-gap report, downvotes per document;
  [`proposals/support-chatbot-features.md`](proposals/support-chatbot-features.md)): F10 and F7 picked by the user on
  2026-11-21, F6 on 2026-11-22; designed (Decisions "Cost per outcome", "Content-gap report", "Downvotes per document")
  and **built** as B-61, B-62 and B-66 (#1018, #1022, #1023; on `main` since 2026-11-23, in `v0.11.0`).
- **The topics editor** (#929 steps 2 to 4; [`proposals/topics-editor.md`](proposals/topics-editor.md)): adopted by
  the user on 2026-11-22 (Decisions "Topics editor"); designed in admin §4.5, §5.5.2 and processing §7 and queued as
  A-42 (one matcher in `Kalla.Pipelines`), then B-64 (pick from the sections found) and B-65 (the form and the match
  preview).
- **The chat extension for streaming clients** (#959, from the support assistant): a progress chunk and step times,
  topics on related documents and the nearest subject of a turn without an answer; adopted by the user on 2026-11-23
  (Decisions "Progress, timings and the nearest subject in the chat extension"), designed in chat §9.10 and §9.11 and
  **built** as B-72 and B-73 (#1021, #1026; on `main` since 2026-11-23).
- **Replace an upload by name** (support case SA-11; admin §5.5.7 point 6): a file added with a known name replaces
  the existing one by default; **built** as B-83 (#1017), before DoIT's editors upload for the test chatbot (T3).
- **The admin UI's UX pass** ([`proposals/admin-ui-ux-pass.md`](proposals/admin-ui-ux-pass.md)): decided by the user
  on 2026-11-23 (UX1 A, UX2 to UX6 C; Decisions "Admin API and UI"), the eleven layout rules in admin §5.12 and the
  pages in §5; queued as B-74 to B-81, one pull request per step, smallest first. UX3 and UX2 waited on B-58, B-61, B-62,
  B-66 and the code-quality fixes #3 and #5, the last step (the menu and Home) on B-59: all are merged. The NVDA checklist is
  rewritten once UX2 and UX3 have landed.
- **Code quality** ([`proposals/code-quality-top7.md`](proposals/code-quality-top7.md), asked for by the user on
  2026-11-23): seven DRY fixes, one pull request each; five are merged, #5 and #3 follow B-63.
- **CI:** what the test collections of one `Kalla.AdminApi.Tests` process wait for (not CPU, thread pool, disk or
  GC; a profiler would say); the project runs as five processes meanwhile.

## Waiting on people

The inputs of the critical path are in its table. The other open calls:

| What | Who | Blocks |
|---|---|---|
| W1 relation to `chat.umea.se` | user, product owner | go-live |
| Upload gaps U1–U7: suggested picture descriptions (U1, needs a decision entry) and rerank on (U4) first | user | nothing in P1b |
| Ask-a-file workspaces (P2): owned by teams and individuals, against "Organisation" (Decisions "Ask-a-file workspaces") | user | P2 |
| Product calls: #333 finding 1 (`exactScanMaxChunks`, after the recall check on the test host); [`proposals/architecture-plans.md`](proposals/architecture-plans.md) items 1, 2, 4–7; the W3 grant step; a Git/Markdown connector | user | nothing in P1b |
| Paths under one host name (`example.se/rag`), Decisions "Host names": not built | user | nothing; only if an organisation gets exactly one name |
| Fewer hand steps after an install: one wizard hand-off and a first assigned key from the manifest, proposed to the gateway (thekim1/fors#108, #109) | user (Fors) | nothing |

Every postponed decision with its stopgap and deadline: [`postponed-decisions.md`](postponed-decisions.md).

## P2 Broaden

Several departments, internal sources, tools, and the first multi-host deployment. **P2 code is built beside the
live block since `v0.9.0`** (Decisions "P2 starts before go-live"); go-live keeps its gate. P2 runs in waves, each a
set of queue items in `work/stream-a.md` and `work/stream-b.md`; the next wave is picked by the user when one is
nearly done.

**Wave 1: assistants and answer quality** (user, 2026-11-20). Designed; no input needed, built on FakeGateway:

| Item | What | Design |
|---|---|---|
| B-54 | Assistant templates: three seeded starting points, picked when an assistant is created | admin §4.5 (`/api/assistant-templates`), §5 step 9; data-model `AssistantTemplates`; architecture plan item 3 |
| B-55 | Copy an assistant | admin §4.5 (`POST /api/assistants/{id}/copy`) |
| B-56 | Version diff: **Compare** in Versions, the diff in `draft_base_changed` | admin §4.5 (`…/diff?against=`) |
| B-57 | Test questions per assistant: the set, the runner, the report, the run after publish | admin §7.4, V33; data-model `AssistantTestQuestions` |
| B-58 | The nightly answer run (`answers`): faithfulness and citation precision per assistant; a platform setting turns it down or off (Decisions "Nightly answer run") | processing §14.8; admin §5.10, §7.2 |
| B-59 | Home's *Needs attention*: the attention items of every design that names one | admin §5.5.1 |

**Status (2026-11-23):** done: B-54 to B-59 are released in `v0.10.0`.

Each later item needs the earlier ones only where its row says so in the queue. The live check of wave 1 is the test
chatbot's assistant (T4) once it exists; until then FakeGateway and the demo seed.

**Wave 2: assistants, the rest** (user, 2026-11-22). Designed; no input needed:

| Item | What | Design |
|---|---|---|
| B-67 | The drawn Map beside the table | admin §5.5.6 |
| B-68 | Unused assistants: the attention item with *Archive* and *Keep* | admin §4.5 (`…/keep`), §5.5.1; data-model `Assistants.UnusedKeptUntil` |
| B-69 | The evaluation trend chart (`TimeSeriesChart`, copied from the gateway) | admin §7.1 |

**Status:** done and released in `v0.12.0` (2026-11-28): B-67, B-68 and B-69, with B-64, B-65 and B-71.

**Wave 3: tools, and ingestion breadth** (user, 2026-11-26). Stream b builds **Tools and MCP** (P2: read-only tools under
Källa's own identity, `client-credentials`; per-user tools stay P3, identity §9); stream a builds **Ingestion breadth**,
the worker split (#511) first, then site-profile learning and re-learning (connectors §5.6), e-mail with its
attachments as child documents, macro-enabled Office files read as text, the shared crawl frontier, publish plans
from effect tags and the renderer's per-page burst. Each stream writes its queue items from the designs (queued in
#1143: A-44 to A-56, B-84 to B-101).

**Status (2026-12-03):** Tools and MCP: B-84 to B-93, B-96 to B-99 and B-105 to B-107 are merged (B-90 #1223, B-91
#1256, B-92 #1255, B-96 #1333, B-97 #1228 with its browser run in #1300, B-98 #1312 with its handbook pages in #1326).
B-92's follow-up, the cost reserve as a floor (#1291, #1299), is merged (#1301), and tool definitions are read by granted
departments only (#1295, #1304). B-94's code is merged in four parts (#1303, #1305, #1309, #1310); its item stays open
for to-verify #52 (the status events in a real Open WebUI). #1309 also made `PolicySnapshotStore` read
`Clients.ToolPolicy`: before it, every client was `none` and no chat turn could see a server tool. B-95's code is merged
(#1192); its item waits on to-verify #187 with Claude as the MCP client. A-56, tools in the deployment, is merged
(#1308). Ingestion breadth: A-44 (the worker split, #511), A-45 (#1306, #1316), A-48 (#1318, #1321), A-52 (#1307),
B-100 and B-103 are merged; A-46, A-47, A-49 to A-51, A-53 to A-55 and B-101 are open; B-102 (#1342) and B-104 (#1347) are merged. What is merged is released in
`v0.13.0` (2026-12-03).

**The MCP answers of 2026-11-30** (user, four questions on `proposals/mcp-simplification.md`): assistants link tools
directly, so the tool path no longer waits on skills (B-105); four-eyes approval stays, with the drift timing fixed
(tools §4.3, §4.4); `/mcp` keeps OAuth with a client-key fallback designed for M1 (identity §8); the shared
`Kalla.Mcp.Hosting` and `Kalla.Mcp.Testing` come before the template (B-107). Queued: B-105 to B-107.

**Wave 4: the admin assistant, phase 1** (user, 2026-12-01; Decisions "Admin assistant"). A read-only chat
assistant in the admin UI that answers as the signed-in user, with twelve read tools over the admin's own queries
(admin §18, tools §17). **Picked by the user on 2026-12-01**, after wave 3's tool items: B-108 to B-111 and A-57,
A-58. The registry and the tools (B-108, B-110) wait on nothing; the loop (B-109) waits on B-90 and B-92 for the
parts both loops share (#1203). It needs no input to build on FakeGateway. To switch it on in
a deployment a platform admin sets its model and its ceiling; before `Eu` is chosen the DPIA (G1) has to cover it
(the user, with the data protection officer), and `OnPrem` waits on M2's hardware (to-verify #190, #191).

**Status:** built and on `main` since 2026-12-01 (B-108 to B-112, A-57, A-58 and the follow-ups #1235 to #1240; the
key picker's one request, #1259), released in `v0.13.0` (2026-12-03).

**Wave 5: writes through the admin assistant** (user, 2026-12-02; Decisions "Admin assistant"). The model proposes a
change on a card and the user's click runs it, as that user (admin §18.11 to §18.15). Five tools first: pause, resume
and sync a source, cancel a run, save an assistant's draft. B-113 (the protocol), then B-114 (the tools) and B-115
(the card) side by side, then A-59 (the switch, the audit page, the docs). Shipped off; before the switch is offered
to anyone the main session runs the tools against a real model (M-23, to-verify #192), and in a real deployment it
stays off until the user has asked the data protection officer.

**Status:** built and on `main` since 2026-12-02: B-113 (#1257), B-114 (#1261), B-115 (#1262) and A-59 (#1274); M-23
has run (to-verify #192, in `work/results-main.md`). Released in `v0.13.0` (2026-12-03), the switch off.

**Wave 6: the handbook** (user, 2026-12-02; Decisions "Handbook"). The documentation for the people who use the
admin UI, written once and read three ways: Help pages in the admin, the website, and the admin assistant's
thirteenth read tool `search_handbook` over a built-in knowledge base that each deployment ingests from its own
release (admin §19). Handbook first: A-60 (layout, generator, checks), A-61 (page skeletons and the first area),
A-62 (the other pages); then B-116 (the knowledge base and the sync), B-117 (the tool), B-118 (Help). The search is
switched on in no release before every page file and the generated reference exist. M-24 (the evaluation set,
to-verify #193) and M-25 (real models, #194) are the main session's.

**Status:** A-60 to A-62 (#1254, #1264, #1263, #1278 to #1282) and B-116 to B-118 (#1287, #1293, #1296) are merged and
released in `v0.13.0` (2026-12-03), the search off by default. M-24 (#1298) and M-25 are done; recall@5 on the release's
bundle is 86.5% (Swedish 82.5%, English 90.5%).

**The design answers of 2026-11-29** (user, twelve questions on #1135, each in the design it names): `kalla-tools`
signs in to Keycloak with a client secret and `/mcp` is built on Keycloak now (tools §4.6, §8.1; identity §8, §11);
M1 is split by provider (`postponed-decisions.md`); `kalla-mcp-kommun` and the template live in this repository
(tools §8.1); archives stay refused and Z1 is closed (parser §3, §5; connectors §10); a removal check is on the claim
(connectors §6.2); SmartReader isn't built (to-verify #31, closed); the asset cache kept across runs is held
(connectors §8.3); the grouped publish plan is a table on the Publication page (engine §12.2, admin §6.6).

**Later waves: themes that need no input** (the user picks the order):

- **Tools and MCP:** skills with know-how and tools, the in-process tool hub (`hosted` servers, read-only tools), the
  agent loop, `/mcp` with `search_knowledge`, the mock municipal server `kalla-mcp-kommun` (tools design; the gateway
  passes function tools already). The SDK and validator re-checks
  of M1 and V1 come first (`postponed-decisions.md`).
- **Ingestion breadth** (wave 3 takes most of it): e-mail (`.eml`/`.msg`), site-profile learning and re-learning,
  parse-profile proposals, a crawl frontier shared between sources, publish plans from effect tags, adaptive
  embedding concurrency and the renderer's per-page burst (A-13). **Held until measured:** the renderer's replay
  check and path rules, and its asset cache kept across runs (user, 2026-11-29: with the burst a cold first page
  costs little).
- **Chat:** a public widget.
- **Operations:** flake-hunt, scale and fuzz workflows.

**Themes that wait on people** (each with its input):

| Theme | Waits on |
|---|---|
| A second department or a group audience: gateway release 2 (member groups from claims), cost attribution stage 2's done-when ([`platform/cost-attribution.md`](platform/cost-attribution.md) §6), owner-team edit scoping; one Open WebUI per department until W3 and E1 are solved | the gateway team; W3's grant step |
| Entra ID with Källa's own registrations, OBO and the E1 spike | a tenant and its admin |
| SharePoint | tenant access and an internal-content pilot (architecture plan item 9) |
| Stored chat content (history modes, content encryption, conversation review), chat attachments | A1, G1 |
| Ask-a-file workspaces | the user's calls on ownership (Decisions "Ask-a-file workspaces"); W3's grant step |
| Multi-host topology (leader leases, Redis, batched dequeue, a/b slots), Postgres standby (D1), object store (S2) | IT, a second host |
| `halfvec` embeddings (#502; to-verify #117 found no recall cost), an on-prem reranker behind the gateway's `/v1/rerank`, on-prem models | the full crawl's evaluation set; M2 hardware |

## Later: P3 Scale and refine

Driven by measurements: a Swedish retrieval benchmark (B1), OpenSearch if a trigger fires (O1), a separate
`kalla-tools` service, municipal and external tool hosting, per-skill MCP endpoints, Teams client, Entra OBO for
user-delegated tools, write tools with confirmation, a visual pipeline builder if its trigger fires (C2).

## Reference that still binds

- The capacity model, scaling triggers and scale tests of the
  [performance pass](archive/passes/performance-pass.md): §2 (capacity model), the sizing tables of §3.1–§3.3 and
  §3.9, §6 (scaling triggers) and §7 (load and scale tests), as its header lists.
- The ledgers of the archived passes say where each of their rules went; the rules themselves now live in the design
  documents.
