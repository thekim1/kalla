# Roadmap

Where Källa stands and what comes next: **the one place for the plan ahead.** The binding rules are in
[`decisions.md`](decisions.md) and the design documents ([`README.md`](README.md)); the work items are in
[`work/`](work/), and `HANDOVER.md` links here instead of restating it. A design session updates this page, and its
picture `roadmap.html`, when a step lands, an input arrives or items change (`AGENTS.md`, *Roadmap and diagrams stay
current*).

A picture of it is [`roadmap.html`](roadmap.html) (open it in a browser); this Markdown file remains the source of
truth.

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
| `v0.14.0` (2026-12-11) | **Ingestion breadth and the security updates**: one crawl frontier and one request per page for every source (A-50), a rendered page as one visit (A-54), embedding concurrency that adapts to the gateway (A-53), legacy and macro-enabled Office files (A-47, A-49), site profiles learned again after a redesign with proposals to approve or reject (A-46, B-101); the handbook search on by default, recall@5 83.3% (K-12); the docs by reader (K-7 to K-11); the flaky-test fixes (K-13 to K-19); .NET 10.0.16 and the images' Debian, ClamAV and glibc fixes; on Fors `v0.15.0` |
| `v0.14.1` (2026-12-13) | **One crawl releaser, the database image kept, and the image-scan fixes**: one releaser paces every host for all the sources that crawl it, one fetch per page (A-51, with #1423's `Crawl-delay` from the first request); a release reuses the previous `kalla/postgres` image when nothing it is built from changed, so this update leaves the database running (K-20, #1469); the parser on Debian's snapshot of 2026-12-09 with LibreOffice 26.8.3 (#1454), the renderer's Ubuntu fixes and Node 26.15.0 (#1463); rolling from 0.14.0; on Fors `v0.15.0` |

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
| 5 | Checks on the crawled collection: `lastmod` result, freshness and HNSW recall, personal-data dry run (A-L8, A-L9) | steps 2, 4 | implementer | open |
| 6 | Live feedback import, banner and public-records route | G1 | user + data protection officer | open |
| 7 | Before go-live: the 7-day package rule applies again; `release.yml` and `entra.yml` on a runner of their own under a separate user (#704, Decisions "CI on the self-hosted runner"); LibreOffice placement with the parser sandbox question (Decisions "Parser"); to-verify #182–#184 (M-4) | – | implementers, main | postponed on purpose (2026-11-08) |
| 8 | The gate graded by department reviewers; the pilot goes live (M-4) | steps 1–7 | user + main | open |

**Owners and dates** (umea.se pilot). The phase-start rule (`postponed-decisions.md`) asks for a named person and a date on every
input that blocks a phase. Still unnamed: A1, G1, U1, W2, R1 and the test host. Until the user names them, the
table says "user".

## Meanwhile: work that needs no input

The code work is the item queue ([`work/items/`](work/items/README.md); *P2 Broaden* below): waves 1 to 6 are released,
`v0.14.0` shipped K-2 to K-19 and wave 3's A-46, A-47, A-49, A-50, A-53, A-54 and B-101, and `v0.14.1` A-51 and K-20;
the rest of wave 3's ingestion items (A-55) is held. **Flaky tests** (user, 2026-12-06;
[`proposals/flaky-tests.md`](proposals/flaky-tests.md)): K-13 to K-19 are done (the repeat commands, the measurement and
the fixes by cause). **Postgres image reused** (user, 2026-12-12; #1469): K-20 is done (`v0.14.1`), a release keeps the
previous `kalla/postgres` image when nothing it is built from changed, so a stack update no longer restarts the database
for a release that does not change it. **Issue triage** (user, 2026-12-12): K-21 to K-29, of which K-21 is still ready
and K-26 is done, the faults and flaky tests first (the B-97 accessibility case, the failed-start tests, a URL list's
given-up page, the assistant's Help link and frame), then the admin pages' faults as one big item (K-26), the rolling
update of the profile services, the releaser's query cost, the docling evaluation, and the job lease number (K-30, its
design lines in engine §7.5 and §9.4). **Triage proposals** (user, 2026-12-13): monitoring over OTLP (K-31, done), the
Portainer stack's tested backup and restore (K-32, done), the personal-data review's steps 2 to 4 (K-33 to K-35,
done), the adaptive embedding limit's baseline per batch size (K-36), crawled pages counting towards
persistent-failure (K-37, after K-30), `.markdown` uploads (K-38), a stale execution's failure-count reset and abandon
fenced (K-39); the three admin-page points joined K-26. **Crawl run report** (user, 2026-12-14): the report's failures
by reason, traps, `lastmod` skips and deletions, from what the run already stores, on the run page (K-40, done;
connectors §5.5); exclusions, duplicates, short pages and noise stay later. **Issue triage** (user, 2026-12-15): the
admin assistant's page context sends the page's default tab too (K-41, done). **Issue triage** (user, 2026-12-18):
`search_handbook` puts the open tab's file first (K-42, done, #1551). **Issue triage** (user, 2026-12-20): the audit
log's and quarantined files' retention applied, the preview budget off the page (K-43, done, #1601), and the admin follow-ups
of K-26 (K-44, done). **User, 2026-12-21:** pgvector 1.0.0, with the extension updated by the deployment itself (K-52, done,
#1626), and *Reject* offered on a document already approved or marked a false positive (K-53, done, #1639). **Self-learning crawl** (user, 2026-12-20;
[`proposals/self-learning-crawl.md`](proposals/self-learning-crawl.md)): a re-learning that proposes instead of
replacing umea.se's hand-checked profile, with a sample floor and its outcome in the run report (K-45, done), the source
preview learning a new host's profile (K-46, done), the parse observations completed and on the document page (K-47, done), what
learning did on the run page and in the profile's history (K-48), a parse-rule page with a preview of an unsaved rule
(K-49), the re-learn thresholds' margins (K-50) and a local live crawl of at most 300 umea.se pages (K-51). **Events
tool** (user, 2026-12-22, #1655; [`proposals/events-tool.md`](proposals/events-tool.md)): questions about the
municipality's holiday calendar through a second hosted tool server, off by default: the server and its tool on a fixture
(K-54, done), the hourly fetch (K-55), the deployment (K-56), the event's link in the answer (K-57) and a live run that waits
for the user (K-58). **Sources that need a sign-in** (user, 2026-12-22, #1658;
[`proposals/signed-in-sources.md`](proposals/signed-in-sources.md)): today's faults at a sign-in wall (K-59, #1660), closed
sources with rules that follow the content (K-60 to K-62), the first credentials (K-63, K-64) and a spike of single sign-on
(K-65). Beside them, what is open without an input:

- **Checks before go-live:** done 2026-11-16 (results in [`work/results/`](work/results/README.md), `main-…`) but for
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
set of items in `work/items/`; the next wave is picked by the user when one is
nearly done.

**Waves 1 to 6 are built and released** (`v0.10.0` to `v0.14.1`, in *Done* above): assistants and answer quality,
the rest of the assistants, tools and MCP with ingestion breadth, the admin assistant, its writes (shipped off) and the
handbook (its search off by default). Their item tables, status lines and the design answers given on the way are in
[`archive/design-history/roadmap.md`](archive/design-history/roadmap.md). **Open from wave 3**, in
[`work/items/`](work/items/README.md): the ingestion-breadth item A-55, held (A-46, A-47, A-49, A-50, A-53, A-54 and
B-101 shipped in `v0.14.0`, A-51 in `v0.14.1`), and the live checks of B-94 (to-verify #52, the status events in a real Open WebUI) and B-95 (to-verify #187, Claude as
the MCP client).

**Later waves: themes that need no input** (the user picks the order):

- **Tools and MCP:** skills with know-how and tools, the in-process tool hub (`hosted` servers, read-only tools), the
  agent loop, `/mcp` with `search_knowledge`, the mock municipal server `kalla-mcp-kommun` (tools design; the gateway
  passes function tools already). The SDK and validator re-checks
  of M1 and V1 come first (`postponed-decisions.md`).
- **Ingestion breadth** (wave 3 built most of it): parse-rule proposals from the parse observations, once the pilot
  crawl has stored real ones; CMS presets beyond Sitevision, once a source on another CMS exists (the intranet's is the
  first to find out); signals from use, such as blocks repeated across a host's documents
  ([`proposals/self-learning-crawl.md`](proposals/self-learning-crawl.md), options 4b, 6 and 7). **Held until
  measured:** the renderer's replay check and path rules, and its asset cache kept across runs (user, 2026-11-29: with
  the burst a cold first page costs little).
- **Chat:** a public widget.
- **Operations:** flake-hunt, scale and fuzz workflows.

**Themes that wait on people** (each with its input):

| Theme | Waits on |
|---|---|
| A second department or a group audience: gateway release 2 (member groups from claims), cost attribution stage 2's done-when ([`platform/cost-attribution.md`](platform/cost-attribution.md) §6), owner-team edit scoping; `/mcp` audiences by department, once data-plane tokens carry departments (identity §2.3, #1190); one Open WebUI per department until W3 and E1 are solved | the gateway team; W3's grant step |
| Entra ID with Källa's own registrations, OBO and the E1 spike | a tenant and its admin |
| SharePoint | tenant access and an internal-content pilot (architecture plan item 9) |
| Stored chat content (history modes, content encryption, conversation review), chat attachments | A1, G1 |
| Ask-a-file workspaces | the user's calls on ownership (Decisions "Ask-a-file workspaces"); W3's grant step |
| Multi-host topology (leader leases, Redis with the `/mcp` per-user limit on its shared store (#1190), batched dequeue, a/b slots), Postgres standby (D1), object store (S2) | IT, a second host |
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
