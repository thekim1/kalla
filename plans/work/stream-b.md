# Stream B: work queue

Stream B owns the schema, the admin API, every admin page, retrieval, knowledge and chat
(`.github/stream-ownership.txt`). Rules: [`../../AGENTS.md`](../../AGENTS.md). Context: [`../roadmap.md`](../roadmap.md).

**How to use:** take the first item that is not ticked and not waiting. One PR per item (branch `b/<id>-<slug>`), and
tick it here in that PR (`[x] … (#PR)`). Record `to-verify` rows as files [`results/b-<row>-<slug>.md`](results/README.md). If an item is
waiting, take the next one. Live items need the inputs named in *Waits on*; don't start them early.
An item someone has started says **Taken** with the date and branch; leave it to them.

Finished items move to [`../archive/work/`](../archive/work/) at each release (the main session); find one by its ID.

## Code

## P2 wave 1: assistants and answer quality (Decisions "P2 starts before go-live")

`v0.9.0` is released, so these can start (the roadmap's *P2 Broaden*). Each adds its
tables in one migration of its own (no backward compatibility before production). The UI texts go in `labels.ts` and
`messages.ts`; show each page in a real browser before the PR (FakeGateway stack with the demo seed).

## Support chatbot F10 and F7 (user, 2026-11-21)

After P2 wave 1, or beside it when a wave item waits. Each adds its table in a migration of its own.

## Topics editor (user, 2026-11-22; Decisions "Topics editor")

Beside P2 wave 1: take B-64 when a wave item waits, or after it. `proposals/topics-editor.md` is the record of why.

## Support chatbot F6 (user, 2026-11-22)

## P2 wave 2: assistants, the rest (user, 2026-11-22; Decisions "P2 starts before go-live")

After wave 1, or beside it when a wave-1 item waits.

## Sources (user, 2026-11-22)

## Chat extension for streaming clients (user, 2026-11-23; #959)

Decisions "Progress, timings and the nearest subject in the chat extension". After the wave items, or beside them when
one waits. Neither changes an answer that doesn't ask.

## Uploads (user, 2026-11-23)

## Admin UI UX pass (user, 2026-11-23; Decisions "Admin API and UI")

The rules are admin §5.12, the pages §5.2, §5.5.1, §5.5.2, §5.5.4, §5.5.7, §5.7 and §5.10;
[`proposals/admin-ui-ux-pass.md`](../proposals/admin-ui-ux-pass.md) is the record of why, with the mockups. One pull
request per step, in this order, smallest first; each step adapts to what has landed before it (B-55's *Copy*, B-56's
*Compare*, B-64/B-65's *Topics*, B-67's Map switch, B-68's *Archive* and *Keep*). New UI text in `labels.ts` and
`messages.ts`; the four shared components (`MenuButton`, `FilterChip` with `PeriodPicker`, `SaveBar`, `SummaryTile`) go
in `components/ui/` and are offered to Fors (an issue on thekim1/fors) when built.

**Every step's checks** (admin §5.12, *How a change is checked*): shown in a browser at 1,440, 390 and 320 px in the
light, dark and Lumen themes, with a keyboard-only pass and a screen-reader pass (NVDA or VoiceOver) of each changed
page; the accessibility spec and `router/*.spec.ts` updated where the step changes them; the `tests/e2e` specs that
drive a renamed tab, button or filter (`pilot.spec.ts` mostly) run locally (main handbook, *Browser tests locally*)
and fixed in the same pull request, named in its body. **Every step's hand-offs**, listed in the pull request: a
`stream-a` issue when the step renames a tab, button or menu group that `docs/` names (grep `docs/` for the old
names), and a `stream-a` issue for any change in `src/admin-ui/src/platform/**` (stream a's), built against the
design meanwhile.

## P2 wave 3: tools and MCP (user, 2026-11-26; #1135; Decisions "Skills", "Tools and MCP")

The roadmap's *P2 Broaden*, wave 3: read-only tools under Källa's own identity (`client-credentials`, tools §4.6, §5.5);
per-user tools (on-behalf-of, identity §9), write tools, `external` servers, the separate `kalla-tools` service, `/mcp`
resources, prompts and `ask_assistant`, per-skill endpoints and skill import/export stay P3. B-84 comes first; the rest
in order where *Waits on* says so. **Since 2026-11-30** (user; Decisions "Skills", "Tools and MCP") an assistant links
tools directly (B-105), so the tool path (B-90, B-91, B-92 → B-94) works with or without skills; B-90 adds the pool's
verify age that B-89 was built without; B-106 hardens the trifecta's free-text rule; and B-107 extracts the shared
server projects and switches B-99's template to copies of them. Each table goes in a migration of its own (no backward compatibility before
production). Model-facing texts are the design's Swedish ones; admin UI texts go in `labels.ts` and `messages.ts`.
Show each page and each agent turn in a real browser on the FakeGateway stack with the demo seed before the PR. The
deployment side (the `mcp` network, the server's container, the credential's mount, the audit key in the bootstrap,
the Entra registrations) is stream a's A-56.

### [ ] B-94 The agent loop, part 2: server tools and skills in a turn (tools §3.8, §3.9, §6.3, §6.7, §6.11)
- **Do:** server tools through the hub in the loop; skills included statically within `Settings.Tools.StaticSkillTokens`
  or progressively (the catalogue, `load_skill` with its enum and effects from the next call, `read_skill_file` with
  the `SkillFileCache`); hold-back and Open WebUI `status` events (§6.7, `open-webui` clients only), `: ping` during long
  tool steps; `chat."ToolCalls"` rows (metadata only under history mode `none`) and the daily totals' `ToolCalls`,
  `ToolErrors`, `AgentLimitHits`; the test panel's `usesTools`, `toolCalls[]` and skill inclusion as `admin-console`
  (admin §4.9); the deterministic prompt-injection suite of §11.3; the metrics of §10.
- **Paths:** as B-92, plus `src/Kalla.Tools/**`.
- **Done when:** §11.2's loop cases end to end: a directly linked fee tool called with no skill on the assistant; a
  static skill's tool visible at step 1 and the fee tool's result in the
  answer with citations from the prefetch; a progressive skill loaded, then its tool; parallel calls; a slow server
  hits the bulkhead and the circuit while the answer still comes; status events render in Open WebUI with `source`
  events and `[n]` chips (to-verify #52); every fixture of §11.3 gives its expected outcome.
- **Waits on:** B-90, B-91, B-92.
- **Read:** tools §3.8, §3.9, §6, §11.2, §11.3; chat §9, §12; admin §4.9; to-verify #52.

### [ ] B-95 The platform MCP server `/mcp` with `search_knowledge` (tools §7)
- **Do:** the `mcp` role of `kalla-api` (`Rag:Roles`): the SDK server stateless with our `instructions`, list and call
  filters (the client's ceiling, `ToolPolicy`, `IAccessPolicy`), `search_knowledge` as knowledge §14 (`top_k` ≤ 20,
  untrusted `<source>` blocks, `structuredContent` with `coverage`, resource links with 1-hour download grants bound to
  the client) and `list_collections`; `McpUse` authorisation, the protected-resource metadata, 401 with
  `resource_metadata`, 403 `insufficient_scope`, 5009 for an unknown `azp`, `mcp-client` rows pre-registered (no
  dynamic registration; a self-registered Keycloak client is still unknown); the rate limit
  `Mcp:CallsPerMinutePerUser`; body limit 256 KB. **Built against Keycloak now** (identity §8, provider-neutral): the
  metadata's authorisation server is `RagApi:Authority`, its scope `RagApi:McpScope` (`KALLA_API_MCP_SCOPE`, default
  `Mcp.Use`; on Entra `api://<app id>/Mcp.Use` by the setting); the realm's optional client scope `Mcp.Use` with the
  audience mapper `kalla-api` added to `deploy/keycloak/rag-additions.json` (identity §11.2; dev has it, with
  `kalla-chat-dev` as the test client). The endpoint is mapped only where the `mcp` role is on.
- **Paths:** `src/Kalla.Api/**`, `src/Kalla.Retrieval/**`, `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's),
  `deploy/keycloak/**`, `tests/**` (b's).
- **Done when:** §11.4: the SDK client in protocol versions `2025-06-18`, `2025-11-25` and `2026-07-28` lists and calls
  both tools, no `Mcp-Session-Id`; 401 carries `resource_metadata`; a client without `Mcp.Use` gets 403; a `public`
  ceiling client never sees an `internal` collection; the rate limit gives `isError` and 429 with `Retry-After`; the
  role absent maps no route; the metadata names the Keycloak realm and `Mcp.Use`; to-verify #187 recorded with one
  real MCP client (named), which must be met before `/mcp` is turned on in a deployment (the Entra questions, #54, wait
  for the tenant). The client-key fallback of identity §8 is not built here: if #187 fails, say so on #1135 for the
  main session to record the decision and queue it.
- **Waits on:** B-84.
- **Read:** tools §7; knowledge §14; identity §7, §8, §11.1, §11.2; repo-and-deployment §3; to-verify #187, #54.

## P2 wave 3: stream a's ingestion breadth, the serving side (user, 2026-11-26; #1135)

### [ ] B-101 Site-profile proposals in the admin (for A-46)
- **Do:** admin §4.5's `POST /api/site-profiles/{id}/versions/{v}/approve` and `/reject` (`Admin`, the commands
  `approve-site-profile` and `reject-site-profile` with `decidedBy`, audited); the site-profile list and detail showing a
  proposal with its check result (words lost per sample page, empty pages, boilerplate share) and the before/after
  texts; Home's *Needs attention* row for site-profile proposals (platform admins); the source page's profile line with
  `learned` versions.
- **Paths:** `src/Kalla.AdminApi/**`, `contracts/admin/**`, `src/admin-ui/**` (not `src/platform/**`; the platform
  pages' part through a `stream-a` issue), `labels.ts`, `messages.ts`, `tests/**` (b's).
- **Done when:** API tests for approve and reject (roles, a version not `proposed` refused, the command enqueued); the
  attention item; Vitest for the proposal view; shown in a browser with a seeded proposal.
- **Waits on:** A-46 (the command contracts).
- **Read:** connectors §5.6; admin §4.5 (*Site profiles*), §4.7, §5.5.1, §5.8.

### [ ] B-104 A child document in the admin: the documents list and the e-mail's page (after A-48)
- **Do:** connectors §10 *In the admin*: a child is a document of the source like any other; the documents list
  (`GET /api/documents`, admin §4.5; the knowledge base's and the files' lists, §5.5.2, §5.5.7) shows it with
  "Attachment of *subject*" under its name, linking the e-mail; the e-mail's document page lists its attachments
  (name, outcome, link); neither offers delete, replace or hold for a child, and the admin API refuses them for a child
  (it follows its parent; deletion-guard counts leave children out). Texts in `labels.ts` and `messages.ts`.
- **Paths:** `src/Kalla.AdminApi/**`, `contracts/admin/**`, `src/admin-ui/**` (not `src/platform/**`), `labels.ts`,
  `messages.ts`, `tests/**` (b's).
- **Done when:** API tests: the list's parent fields, the e-mail's attachments, delete/replace/hold of a child refused;
  Vitest for the list row and the attachments list; shown in a browser on the FakeGateway stack with an uploaded
  `.eml` carrying a PDF.
- **Waits on:** A-48 (child documents written), B-103 (the schema).
- **Read:** connectors §9.3, §10; admin §4.5, §5.5.2, §5.5.7, §5.12; knowledge §10.3.

## P2 wave 4: the admin assistant, phase 1 (user, 2026-12-01; Decisions "Admin assistant")

A read-only chat assistant in the admin UI that answers as the signed-in user (admin §18; what it shares with the
agent loop, tools §17). **Picked by the user on 2026-12-01** as the wave after wave 3's tool items (the roadmap's
*P2 Broaden*): wave 3's open items come first by the queue rule, and B-108 and B-110 wait on none of them, so either
can be taken when a wave 3 item waits. Nothing here writes, and nothing
about writes through the assistant is to be built (not decided). Texts go in `labels.ts` and `messages.ts`; the
model-facing frame and tool descriptions are English. Show the panel in a real browser on the FakeGateway stack with
the demo seed before the pull request. The Settings section and the docs are stream a's (A-57, A-58).

## P2 wave 5: writes through the admin assistant (user, 2026-12-02; Decisions "Admin assistant")

The model proposes a change on a card; the user's click runs it, as that user (admin §18.11 to §18.15; the record of
why is `plans/proposals/admin-assistant/06-writes-as-the-signed-in-user.md`). **Adopted by the user on 2026-12-02**,
to build now and ship off. Order: B-113, then B-114 and B-115 side by side, then stream a's A-59. No write tool ever
runs in the loop, no model output appears on a card, and nothing of a message, an argument or a result goes into a
log, a trace, a metric or browser storage. Show the card in a real browser before the pull request.

## P2 wave 6: the handbook's knowledge base, its tool and Help (user, 2026-12-02; Decisions "Handbook")

Stream a writes the handbook (A-60 to A-62; admin §19.2). These three make it searchable and readable in the admin.
`search_handbook` is the thirteenth read tool and the only one whose policy is not its route's; nothing of a query
or a result goes into a log, a trace, a metric or a table.

## Admin UI aligned with Fors (user, 2026-12-01; admin §5.2)

## Live (the live block, see the roadmap)

### [ ] B-42 Gateway phase 2: every api and admin call as the object's key, the echo check, the FakeGateway acting (#580, cost-attribution B5)
- **Do:** in the shared client (`src/Kalla.Infrastructure/Gateway/`): each service reads `gateway.features` from its
  own `GET /v1/fors/context` with its credential key, at start and every 5 minutes with `If-None-Match`, held in memory
  (identity §4.7); the call's object key travels on the request and `ResidencyCeilingHandler` sets
  `x-fors-on-behalf-of` from it only while the features contain `act-as-key`; on every `2xx`/`304` answer the echo is
  parsed and compared as a GUID, and a missing or different one throws before use with event 5011 (`Step`,
  `AssistantId` or `CollectionId`, `GatewayKeyId`, `GatewayRequestId`) while `Gateway:RequireDelegationEcho` (default
  `true`) is on; the refusals of gateway-changes §5.7 on an acted call (`403 delegation_not_allowed`, `403
  key_disabled`, `403 key_revoked`/`key_expired`, `402 budget_exceeded` with the gateway's message) surface as one typed
  refusal the callers map (B-44, A-34), and `400 invalid_request` is logged at Error and never retried. kalla-api: every
  call of a turn as the assistant's `GatewayKeyId` (answer, condense, long-question condense and follow-ups in
  `GatewayChatClient`, the query embedding in `GatewayQueryEmbedder`, rerank in `GatewayReranker`, `ChatStreaming`),
  a Knowledge API caller without an assistant as the first searched collection's key (knowledge §5.2); kalla-admin: the
  test panel as the assistant's key, the retrieval test as the collection's (cost-attribution §4.1). The FakeGateway's
  phase 2 of repo-and-deployment §4.3: features `act-as-key` and `run-metadata`; the header resolved as the gateway does
  (`400` malformed or repeated, `403 delegation_not_allowed` for an id not assigned to the integration or sharing no
  residency with the credential key, `403 key_disabled`, `403 key_expired`), the request served under the assigned
  key's models and bounded residencies, the id echoed in the `D` form on every later answer; `/v1/models` with the
  header lists the key's models; `FakeGateway:DropOnBehalfOfEcho`; `FakeGateway:AssignedKeys:<n>:BudgetExceeded`
  (`Key`, `Team`, `Department`: `402 budget_exceeded` with the gateway's message); each served request recorded with
  the key it ran as, its `x-fors-run-id`, `x-fors-step`, tokens and cost (for B-45). `docs/security-events.md`'s 5011 row
  to the key form (it still names a team).
- **Paths:** `src/Kalla.Infrastructure/Gateway/**`, `src/Kalla.Answering/**`, `src/Kalla.Retrieval/**`,
  `src/Kalla.Api/**`, `src/Kalla.AdminApi/**` (`AssistantTestEndpoints.cs`, `TestRetrievalEndpoints.cs`, the
  gateway registration), `src/Kalla.FakeGateway/**`, `docs/security-events.md`, `tests/**` (not
  `tests/Kalla.ContractTests/**`, `tests/Kalla.Worker.Tests/**`).
- **Done when:** against the FakeGateway with `act-as-key`: every call of a chat turn (condense, query embedding,
  rerank, answer, follow-ups) and of a test-panel turn carries the assistant's key id and the FakeGateway records it
  under that key; an assistant without a key, or a FakeGateway without `act-as-key`, sends no header; with
  `DropOnBehalfOfEcho` the turn is aborted before a byte reaches the client and 5011 is logged, and passes with
  `Gateway:RequireDelegationEcho=false`; an upper-case echo passes; an unknown id (`403 delegation_not_allowed`), a
  disabled key (`403 key_disabled`), an expired one (`403 key_expired`) and a spent budget (`402`) each surface as the
  typed refusal, not retried; the handler's call-site tests cover the header at every call site.
- **Live check:** on the interim gateway on v0.10.1 (not deployed yet): one chat turn of an assistant with an assigned
  key shows under that key in the gateway's usage report, with kalla-api's credential key as the via key and the turn's
  run id and steps.
- **Code merged** (#616, #617; review follow-ups #629, #631): only the live check is left.
- **Waits on:** B-35 (the contract pinned at v0.10.0, the FakeGateway's assigned keys), B-36 (`GatewayKeyId` on
  assistants and collections and in kalla-api's snapshot). The stream cost (`x-fors-stream-cost`, the comment) and the
  usage records are B-38's: not repeated here.
- **Read:** gateway-changes §5.2, §5.3, §5.4, §5.7, §7.1; identity §4.7, §10; chat §8.1, §8.2; knowledge §5.2;
  cost-attribution §4.1; repo-and-deployment §4.3.

### [ ] B-43 Gateway phase 2: save checks as the key, publish needs a key, the acted status check (#580, cost-attribution B5, admin part)
- **Do:** once the admin's context shows `act-as-key`: V8's and V39's `GET /v1/models` as the object's key
  (`x-fors-on-behalf-of`) at the ceiling (admin §4.6): each missing model named (`gateway_key_model`), a refusal of the
  key `gateway_key_invalid`, a missing echo `gateway_unavailable` with 5011; `GET /api/gateway/models?gatewayKeyId=`
  computes `available` as that key (admin §4.5); publish and restore refuse an assistant without a key
  (`gateway_key_required`, 409), and a knowledge base without one keeps saving and indexing on the credential key with
  its page's note (cost-attribution §4.2); `GET /api/gateway/status` adds one acted `/v1/models` call's echo (the first
  usable mirrored key). The publish dialog and the key picker show the new refusals (`messages.ts`).
- **Paths:** `src/Kalla.AdminApi/**`, `contracts/admin/**`, `src/admin-ui/src/views/**`,
  `src/admin-ui/src/components/**`, `src/admin-ui/src/utils/labels.ts`, `messages.ts`, `tests/**` (not
  `tests/Kalla.ContractTests/**`, `tests/Kalla.Worker.Tests/**`).
- **Done when:** against the FakeGateway with `act-as-key`: V39 refuses a key whose `/v1/models` lacks the condense
  model, naming it, though the admin's own list has it; a disabled key gives `gateway_key_invalid`; with
  `DropOnBehalfOfEcho` the save gives `gateway_unavailable` and 5011; publishing an assistant without a key gives
  `gateway_key_required` (without `act-as-key`: the warning only); a knowledge base without a key saves; the status
  answer reports the echo; Vitest shows each refusal's text.
- **Live check:** on the interim gateway on v0.10.1: the key picker's model availability and V39 follow a real
  assigned key's models; the status page's echo is ok.
- **Code merged** (#618): only the live check is left.
- **Waits on:** B-42 (the handler and the FakeGateway's acting), B-36 (V39 and the picker).
- **Read:** admin §4.5, §4.6 V8, V39, §5.5.2, §5.5.4; gateway-changes §5.5; cost-attribution §4.2.

### [ ] B-44 Gateway phase 2: a spent budget or an unusable key in chat and the admin (#580, cost-attribution B6, api and admin part)
- **Do:** chat §3.6: at step 7 an assistant whose `GatewayKeys` row is missing, not `Active`, not `OwnerActive` or not
  `Usable` answers 503 `assistant_unavailable` before any model call; B-42's typed refusal maps to 503
  `assistant_unavailable` (the key) or 402 `budget_exceeded` with the gateway's message (a budget) before the first
  byte; the turn's outcome is `unavailable`, counted in the daily totals; a refusal after the first byte is §9.6's
  error chunk; Knowledge API callers get §5.5's embedding failure (knowledge §5.2); the test panel shows the same
  reason. kalla-admin: the `[Unavailable]` badge with its reason on the assistant's and knowledge base's pages, derived
  from the mirror (admin §5.5.4, §5.5.2), and from B-45's budgets once there; the attention-list source of admin
  §5.5.1 (the list itself comes with P2's `GET /api/overview`; until then the badge is the signal).
- **Paths:** `src/Kalla.Answering/**`, `src/Kalla.Api/**`, `src/Kalla.Retrieval/**`, `src/Kalla.AdminApi/**`,
  `contracts/admin/**`, `src/admin-ui/src/views/**`, `src/admin-ui/src/components/**`,
  `src/admin-ui/src/utils/labels.ts`, `messages.ts`, `tests/**` (not `tests/Kalla.ContractTests/**`,
  `tests/Kalla.Worker.Tests/**`).
- **Done when:** against the FakeGateway: a key with `BudgetExceeded: Department` gives 402 `budget_exceeded` with the
  department's message before the first byte and an `unavailable` turn in the totals; a disabled key in the mirror
  gives 503 `assistant_unavailable` and the FakeGateway saw no call; a key the FakeGateway refuses (`403
  delegation_not_allowed`) while the mirror still shows it active gives 503 `assistant_unavailable`; the test panel
  shows both reasons; the assistant page shows `[Unavailable]` with "The gateway key is disabled".
- **Live check:** on the interim gateway on v0.10.1: a small key budget set in the gateway stops the assistant with the
  planned message (cost-attribution §6's done-when).
- **Code merged** (#632 chat, #634 admin): only the live check is left.
- **Waits on:** B-42 (the typed refusal, the FakeGateway's modes), B-36 (the key on the assistant and its page).
- **Read:** chat §3.6, §4.1, §8.2, §9.6; knowledge §5.2, §5.5; admin §5.5.1, §5.5.2, §5.5.4; gateway-changes §5.4,
  §5.7; cost-attribution §4.2.

### [ ] B-45 Gateway phase 3: the Integration API read-back, cost and budget per key (#580, cost-attribution B7, API part)
- **Do:** `Gateway:IntegrationApiUrl` in kalla-admin (unset: no read-back, the routes answer `null` without a call); a
  client for `/integration/v1/usage` and `/budgets` with kalla-admin's credential key (`usage.read`), parameters and
  fields as gateway-changes §5.6; `GET /api/gateway/keys/{id}/budget` (admin §4.5) and
  `GET /api/gateway/keys/{id}/usage` (admin §8.6), cached 5 minutes per key and query; `401`, `403` (scope missing)
  and `429` shown on the *Gateway* page as the reason; the budgets' `exhausted` feeds B-44's badge. The FakeGateway's
  `/integration/v1` (repo-and-deployment §4.3): `usage` from the requests it served (B-42's record) with `from`, `to`,
  `granularity`, `groupBy`, `keyId`, `runId`, `400` beyond 366 days or for an unknown `groupBy`, `404` for a key not
  of the integration; `budgets` from `FakeGateway:AssignedKeys:<n>:Budgets`; `usage.read` on the admin's dev
  credential key only (`401` for a key that is not a credential key, `403` without the scope); the AppHost passes the
  dev `Gateway:IntegrationApiUrl`. The contract test checks both answers against the pinned `integrations.json`.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.FakeGateway/**`, `src/Kalla.AppHost/**`, `contracts/admin/**`,
  `tests/**` (not `tests/Kalla.ContractTests/**`, `tests/Kalla.Worker.Tests/**`).
- **Done when:** against the FakeGateway, after chat turns on two keys: `GET /api/gateway/keys/{id}/usage` returns per
  step that key's tokens and cost only, by day and by month; `/budget` returns an exhausted department budget with
  `exhausted: true`; kalla-api's credential key gets `403` from the FakeGateway's `/integration/v1`; with
  `Gateway:IntegrationApiUrl` unset both routes answer `null` without a call; a second read within 5 minutes makes no
  call; the contract test fails on a renamed or missing field.
- **Live check:** on the interim gateway on v0.10.1 with `usage.read` on kalla-admin's key: an assistant key's cost for
  a day equals the gateway's usage report for that key.
- **Code merged** (#637): only the live check is left.
- **Waits on:** B-42 (the FakeGateway's record per request under the acting key), B-36 (keys on objects), B-35 (the
  pin at v0.10.0).
- **Read:** gateway-changes §5.6; admin §4.5, §8.6; repo-and-deployment §3 (`Gateway:IntegrationApiUrl`), §4.3;
  cost-attribution §6.

### [ ] B-46 Gateway phase 3 in the admin UI: budget status and the gateway's cost beside Källa's (#580, cost-attribution B7, UI part)
- **Do:** the key header's budget status on the assistant's and knowledge base's pages (admin §5.5.4: per budget its
  scope, spent of limit with the percentage, the period's end, *Used up*); the gateway's figures on B-41's *Cost* cards
  beside Källa's (admin §8.6), with the note when several objects share the key and the gateway link when there is no
  read-back. Every label in `labels.ts`, every sentence in `messages.ts`.
- **Paths:** `src/admin-ui/src/views/**`, `src/admin-ui/src/components/**`, `src/admin-ui/src/api/**`,
  `src/admin-ui/src/utils/labels.ts`, `messages.ts`.
- **Done when:** Vitest against B-45's contract: the budget status with an exhausted budget, the gateway's figures
  beside the stored ones by step, the shared-key note, `null` showing the link; no UI string outside
  `labels.ts`/`messages.ts`.
- **Live check:** on the interim gateway on v0.10.1: a real assistant's card shows its key's gateway cost and budget.
- **Code merged** (#638): only the live check is left.
- **Waits on:** B-45, B-41 (the cards).
- **Read:** admin §5.5.4, §8.6; Decisions "Admin UI in English".

### [ ] B-L2 Gold set in, thresholds out
- **Do:** enter the gold set as `human` questions; from the three-way run (with A and the main session) save
  `coverageMaxDistance` and `coverageMinKeywordScore`; decide whether `keywordWeight` 0.25 becomes the template
  default.
- **Done when:** thresholds saved on the pilot collection; #143, #168, #169 recorded.
- **Waits on:** the gold set (user + DoIT); A-L4.
- **Read:** processing §13.4; knowledge §7.

### [ ] B-L3 Freshness and index checks on the pilot collection
- **Done when:** current documents rank above outdated ones on the temporal questions without recall@10 dropping
  elsewhere (#171); HNSW recall against exact search recorded (#180).
- **Waits on:** B-L2.
- **Read:** knowledge §6.4, §6.5.

### [ ] B-L5 Feedback import live
- **Done when:** a pilot rating appears on the Feedback page; Open WebUI feedback older than 90 days is pruned (#49,
  #135).
- **Waits on:** the shared Keycloak with the feedback service account.
- **Read:** chat §13.3, §14.2.

