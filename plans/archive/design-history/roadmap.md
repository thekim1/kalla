# roadmap: finished P2 waves moved out of the roadmap

The P2 waves 1 to 6 of [`../../roadmap.md`](../../roadmap.md) (*P2 Broaden*), with their item tables, status lines and
the design answers given on the way, moved here unchanged on 2026-12-04 once every wave was released (`v0.10.0` to
`v0.13.0`). History: it does not bind; `plans/decisions.md` and the designs do. The items still open from wave 3 are in
`plans/work/items/`. Links are fixed for the depth.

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

**The MCP answers of 2026-11-30** (user, four questions on `archive/proposals/mcp-simplification.md`): assistants link tools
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
has run (to-verify #192, in `work/results/main-192-…`). Released in `v0.13.0` (2026-12-03), the switch off.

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
