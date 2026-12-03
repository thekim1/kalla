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

### [x] B-84 The re-checks first: MCP SDK, the argument validator, the Agent Skills spec (postponed M1, V1) (#1152)
- **Do:** the latest stable `ModelContextProtocol`, `.Core` and `.AspNetCore` against the 2.3.0 facts the tools design
  relies on (its *MCP SDK 2.3.0 facts* list and §4.2, §7.1): download into a scratch directory and read the XML docs and
  source without executing them; to-verify #53's source parts, each with a small test where the design says *test*
  (`McpAuthenticationHandler` as the challenge scheme beside our JWT bearer, `CallToolAsync` cancellation sending
  `notifications/cancelled`, `ListToolsAsync` pagination, `notifications/progress` when stateless, a pooled client
  after a session 404). V1: whether `LateApexEarlySpeed.Json.Schema` (pinned 4.2.4) validates the keyword subset of
  tools §4.7 step 2 with a regex timeout, else the in-house subset validator; Agent Skills changes after `69ef37e`
  (to-verify #55). M1's Entra and MCP-client questions (to-verify #54) need a tenant and the real clients: recorded as
  open with what each blocks. The pin of the chosen SDK version goes in `Directory.Packages.props` in a PR of its own
  (shared).
- **Paths:** `plans/work/results/b-*.md`, `tests/spikes/**` (b's), `Directory.Packages.props` (own PR).
- **Done when:** `results/` has rows #53, #55 and the V1 answer with commands and links; the SDK version and the
  validator choice posted on #1135 for the main session to record in `postponed-decisions.md` (M1, V1) and the tools
  design (an API the design names that changed is listed there).
- **Waits on:** nothing.
- **Read:** postponed M1, V1; tools §4.2, §4.7, §7, §15; identity §8; to-verify #53, #54, #55.

### [x] B-85 The tool policy and the pure parts in `Kalla.Domain` (tools §5)
- **Do:** `ToolPolicy.Visible` and `Authorize` over `RunPolicyState` and a policy snapshot, the four layers of §5.1
  (server: usable, department grant, clearance, result level; skill: included or loaded; assistant: linked, not
  excluded; client: `ToolPolicy` `read`), built-ins passing by construction, names sorted; the clearance, result level
  and residency rules of §5.3 (`CK_ToolServers_Clearance`'s rule as code); `LethalTrifecta.Evaluate` (§5.4, the three
  legs, `ContainsThirdPartyText` defaulting true, `OpenWorldHint ≠ false`); the definition hash (`CanonicalJson` of §4.4:
  `icons` and `_meta` excluded; reuse the project's RFC 8785 implementation); model names `{serverSlug}_{toolName}` with
  the 55 + 8-hex cut (§6.4); `CostEstimate` (the gateway's text formula), `AgentLimits` (defaults and hard caps, §6.5);
  `SwedishCalendar` (2020–2040). No I/O.
- **Paths:** `src/Kalla.Domain/**`, `tests/Kalla.Domain.Tests/**`.
- **Done when:** the table-driven policy matrix of §11.1 (layers × client kinds × levels × grants × approvals × drift
  × static/progressive) and the property `Authorize(name) ≠ null ⇔ name ∈ Visible()`; `LethalTrifecta` cases;
  `CanonicalJson` golden hashes, a changed description, schema, annotation or title changing the hash, `icons`/`_meta`
  not; `CostEstimate` on golden values shared with the gateway's `CostCalculator`; the calendar's holidays.
- **Waits on:** nothing.
- **Read:** tools §2.1, §2.3, §4.4, §5, §6.4, §6.5, §11.1.

### [x] B-86 The skills and tools schema (data-model)
- **Do:** one migration: `config."Skills"`, `SkillVersions` (with `License`, `Metadata`, `ContentHash`, `CreatedBy`,
  `PublishedBy`, `GateRunId`), `SkillVersionFiles`, `SkillVersionLinks`, `SkillShares`, `ToolServers` (with
  `CK_ToolServers_Clearance`), `Tools`, `ToolDefinitions`, `ToolApprovals`, `ToolDepartmentGrants`;
  `audit."ToolCallEvents"` and `"ToolDefinitionObservations"`; `AssistantVersions.Skills` (`[{ skillId,
  excludedToolIds[] }]`, ≤ 20) and the view `PublishedAssistantVersions` with it; the grants of data-model §1.2 (api
  reads the skill and tool tables and inserts the two audit tables; admin writes `config` and inserts audit; the worker
  none) in `deploy/postgres/app-roles.sql` and the Kubernetes copy; the config outbox's tables (§5); entities and
  model. `chat."ToolCalls"` and the daily totals' tool columns exist already.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.MigrationService/` (not
  `Templates/**`), `deploy/postgres/app-roles.sql`, `deploy/kubernetes/base/app-roles.sql`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database; `DatabaseRoleTests`: `kalla_api` inserts
  `ToolCallEvents` and `ToolDefinitionObservations` and cannot write `config`, `kalla_admin` reads the skill and tool
  tables, the worker reads none of them; the check constraint refuses a `sensitive` server that is not `OnPrem`.
- **Waits on:** nothing.
- **Read:** data-model §1.2, §2.1, §2.4, §5; tools §3.3, §4.4, §4.5, §9.1.

### [x] B-87 Skills in the admin API: draft, validate, publish, serve, roll back, share (tools §3) (#1188)
- **Do:** admin §4.5's `/api/skills`: the draft (name as the ASCII slug, description, body, files, tool links,
  classification, test questions as `evals/evals.json`, the `kalla.json` manifest checked against
  `contracts/skill/v1/manifest.schema.json`), **validate** (the format of §3.1, the limits of §3.4, reserved tags in the
  body refused, links visible to the department, level ≥ links), **publish** (an immutable version, label greater than
  every existing one), **serve** and **rollback** (V18: every assistant whose published version links the skill
  re-checked, refused with the list), **retire**, the share list (removal refused while linked); `EditSkills` and the
  role `rag-skill-editor` (identity's role groups, the Keycloak dev realm); audit actions of §9.2. The gate run starts
  with B-96; until then serve needs no finished run.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.AdminApi/**`, `contracts/admin/**`,
  `contracts/skill/**` (b's by the map since #1150), `deploy/keycloak/**`, `tests/**` (b's).
- **Done when:** API tests for each route and role; the spec cases of §11.1 (name rules, description length, a body
  over 20,000 characters, a path with `..`, a 21st file, `scripts/`); a manifest with `collections` refused; serve
  refused with the affected assistants when one would break V4 or V12; removing a department from the share list
  refused while its assistant links the skill; `evals.json` round trip.
- **Waits on:** B-86.
- **Read:** tools §3.1–§3.6, §3.10, §9.2; admin §3, §4.5, V4, V12, V18, V19; Decisions "Skills".

### [x] B-105 Direct tool links on assistants (tools §5.1, §5.4; data-model `AssistantVersions`)
- **Do:** one migration: `AssistantVersions.Tools jsonb NOT NULL DEFAULT '[]'` (`[{ toolId }]`, ≤ 20) and the view
  `PublishedAssistantVersions` with it; the entity and the snapshot in kalla-api; `ToolPolicy` layers 2 and 3 with the
  direct link (§5.1: a direct link passes layer 3; layer 1 still applies); `LethalTrifecta`'s composition with the
  direct tools (§5.4); the mode derivation (data-model §2.1: a direct tool → the agent loop); the draft's `tools` field
  in `/api/assistants/{id}/draft` with V12's tool rules (`too_many_tools`, `tool_not_granted`), V13 and V14 on save
  and publish once tools exist (B-91 adds the re-checks on revoke and disable).
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.MigrationService/` (not
  `Templates/**`), `src/Kalla.Api/**`, `src/Kalla.AdminApi/**`, `contracts/admin/**`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database; the §11.1 policy matrix gains the direct-link
  rows (a direct tool without a grant hidden, a direct tool with no skill visible, a direct link and a skill link of
  the same tool listed once) and the property `Authorize(name) ≠ null ⇔ name ∈ Visible()` still holds; `usesTools` for
  a direct link with no skill; a 21st direct tool refused; the trifecta refusal names a directly linked tool.
- **Waits on:** B-85, B-86.
- **Read:** tools §5.1, §5.2, §5.4, §6.1; data-model §2.1 (`AssistantVersions`, *Mode*); admin §4.5 (draft), V12–V14.

### [x] B-106 The trifecta's free-text rule fails closed (tools §5.4) (#1225)
- **Do:** `LethalTrifecta.TakesFreeText` as §5.4's *Free text, fail closed*: walk `patternProperties`, `prefixItems`
  and local `$ref`s (`#/$defs/…`, `#/definitions/…`; any other `$ref` free text; a cycle stops and counts as free
  text); an object schema whose `additionalProperties` is absent or `true` takes free text.
- **Paths:** `src/Kalla.Domain/Tools/**`, `tests/Kalla.Domain.Tests/**`.
- **Done when:** cases: integer-only properties with `additionalProperties` absent → free text, with `false` → not;
  a string in `patternProperties`, in `prefixItems` and behind a local `$ref` → free text; a `$ref` to another document
  → free text; a `$ref` cycle terminates; the existing cases unchanged.
- **Waits on:** nothing.
- **Read:** tools §5.4, §11.1.

### [x] B-88 Skills on assistants and in the RAG path (tools §3.9, §5.1 layer 3) (#1196)
- **Do:** the draft's skill links (`AssistantVersions.Skills`, `excludedToolIds`), validated on save and publish (V4,
  V12; V5, V6, V13, V14, V19 once tools exist, B-91); the mode derivation of §11.1 (no skills, skills without tools,
  every tool excluded → the RAG path; a served version with a tool → the agent loop, B-94); for assistants on the RAG
  path the served skill bodies appended to the system prompt as `<skill_content>` in link order and counted in chat
  §6.3's mandatory part (refused on publish above 6,000 estimated tokens); the snapshot in kalla-api carries served
  versions; the test panel shows the skills included.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Answering/**`, `src/Kalla.Api/**`,
  `src/Kalla.AdminApi/**`, `contracts/admin/**`, `tests/**` (b's).
- **Done when:** a chat turn of an assistant linking a know-how skill carries its body in the prompt (FakeGateway's
  recorded request); serving a new version reaches the next turn after the outbox without a republish; rollback the
  same; V12 refuses a seventh 1,000-token skill body; the tag neutraliser applies to sources, never to skill text.
- **Waits on:** B-87.
- **Read:** tools §3.5, §3.8 (*Trust*), §3.9; chat §6.3, §7.3; admin V4, V12; data-model §2.1 (`AssistantVersions`).

### [x] B-89 The tool hub, part 1: MCP client, credentials, verify on connect (`Kalla.Tools`, tools §4.1–§4.4, §4.6) (#1195)
- **Do:** the library `Kalla.Tools` (referenced by `Kalla.Api` and `Kalla.AdminApi`, never the worker):
  `ToolRegistrySnapshot` per config version; `McpClientPool` (Streamable HTTP only, the options of §4.2, one client per
  server and config version, recreated on transport close or a session 404, idle close, `Tools:MaxPooledClients`);
  `ToolAuthHandler` with `ClientCredentialsTokenClient` (OIDC discovery of the authority, `client_credentials` as
  `Tools:ClientId` with a `private_key_jwt` assertion when the certificate is mounted, otherwise the client secret
  `Tools__ClientSecret`, **on Keycloak in production too** (tools §4.6), token cached to 5 minutes before expiry, one
  request in flight per scope; `AuthSettings.scope` on Keycloak the server's client scope `kalla-mcp-<name>`); fail
  closed: not ready while an active server uses `client-credentials` and there is no credential, or the certificate
  expires within 7 days (the 7-day rule is the certificate's only; a secret counts only by its absence), no
  unauthenticated request; the hosted-subnet check on every connection; `DefinitionVerifier` (re-list and compare
  hashes before the first call on a connection; an unexpected definition disabled in memory, an observation row,
  event 5012). `FakeMcpServer` in `Kalla.TestKit` with the modes of §11.2. The Keycloak dev realm's rows of identity
  §11.1 (`kalla-tools` service account only, *full scope allowed* off, `service_account` default scope, secret
  generated by the AppHost; `kalla-mcp-kommun` with client role `Tools.Invoke` given only to
  `service-account-kalla-tools`; the optional client scope `kalla-mcp-kommun` with its audience and role mappers), the
  AppHost's wiring, and **`deploy/keycloak/rag-additions.tools.json`** (identity §11.2: the same rows, secret
  `$(env:KALLA_TOOLS_CLIENT_SECRET)`), which A-56 documents and wires into the deployment.
- **Paths:** `src/Kalla.Tools/**` (new), `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Api/**`,
  `src/Kalla.AdminApi/**`, `src/Kalla.AppHost/**`, `deploy/keycloak/**`, `tests/**` (b's) incl. `Kalla.Tools.Tests`
  (new), `Kalla.slnx` (own PR), `Directory.Packages.props` (own PR, the SDK pin of B-84).
- **Done when:** against Keycloak in Testcontainers the hub gets a client-credentials token with the client secret and
  `FakeMcpServer` sees it; no credential, or a certificate expiring within 7 days, keeps the process not ready; a token
  failure gives 5013 and no request; a redirect is refused; a URL resolving outside the `mcp` subnet is refused; a
  changed definition after N lists is disabled in memory with 5012 and an observation; to-verify #87's Keycloak part
  and #186 recorded (`aud`, `roles`, `client_id` without `sid` with and without the scope; keycloak-config-cli on
  `rag-additions.tools.json` with and without `KALLA_TOOLS_CLIENT_SECRET`).
- **Waits on:** B-84 (the SDK version), B-85, B-86.
- **Read:** tools §2.1–§2.3, §4.1–§4.4, §4.6, §11.2; identity §11.1, §11.2, §12.2; repo-and-deployment §1, §3;
  to-verify #87, #186.

### [x] B-90 The tool hub, part 2: execution, results, limits, audit (tools §4.7–§4.11, §9) (#1223)
- **Do:** the pool's verify age, which B-89 was built without (§4.3: a client in use re-lists and compares before its
  next call once its last verification is older than `Tools:VerifyInterval`, 5 min); `InProcessToolHub.CallAsync`
  through §4.7's steps: the policy re-check (`denied` + 5002), arguments ≤ 8 KiB
  validated against the pinned input schema by B-84's validator (50 ms regex timeout), the three rate counters over
  `IRateLimitStore` (in memory; Redis when configured), `ServerBulkhead` with its circuit, the call with the deadline and
  `TimeoutMs`, the response cap (`too_large` + 5015), the one retry rule; `ResultNormaliser` (§4.8: content blocks, NFC,
  controls, tag neutralisation with 5014, 16,000 characters, the `<tool_result>` wrapper with `trust`); the outcomes and
  fixed texts of §4.11; `ToolCallAuditWriter` (bounded channel, batches, `ArgumentsHmac` with `Security:ToolAuditKey`,
  never arguments or results); the metrics and traces of §10; `docs/security-events.md` rows 5012–5015 and the 5002
  reasons.
- **Paths:** as B-89, plus `docs/security-events.md`.
- **Done when:** the unit cases of §11.1 (bulkhead, circuit open and half-open, normaliser, neutraliser, validator,
  name mapping); against `FakeMcpServer`: slow → `timeout`, huge → `too_large` + 5015, `isError` → `tool_error`,
  image and resource-link content replaced, 401 → `auth_failed` + 5013, invalid JSON-RPC → `protocol_error`, a write
  tool refused; every outcome writes one `ToolCallEvents` row; a client in steady use whose server changes a definition stops calling
  it within `Tools:VerifyInterval`; the telemetry scan test finds no marker argument or
  result in logs, traces, metrics or `audit`.
- **Waits on:** B-89.
- **Read:** tools §4.7–§4.11, §9, §10, §11.1, §11.2; data-model §2.4; identity §10.

### [x] B-91 Tool servers in the admin API: register, discover, approve, grant, drift (tools §4.4, §4.5)
- **Do:** admin §4.5's `/api/tool-servers` (register with URL, slug, auth settings, clearance, result level, residency,
  `ContainsThirdPartyText`, owner team, system owners; update; connection test; discover through the admin's
  in-process client, every tool `pending-approval` with a `ToolDefinitions` row and the instructions' snapshot),
  `/api/tool-definitions/{id}/approvals` (`platform-admin` by `Admin` with the heuristic warnings of §4.5,
  `system-owner` by a listed `oid`; two different people for a new or drifted definition; withdrawal disables),
  `/api/tool-servers/{id}/pre-registrations` (golden `tools/list` by a system owner, one `Admin` approval),
  `/api/tools/{id}/grants`, `/api/tool-observations`; the risk level (`read` only with `ReadOnlyHint` and not
  `DestructiveHint`, `Settings.Tools.WriteToolsEnabled` and `Tools:AllowWrite` false); V5, V6, V13, V14, V19, V22 on the
  assistant saves that reach a tool (the skill saves' when B-88 is in); V12's re-check when a directly linked tool's
  grant is revoked or the tool disabled; the drift leader `DefinitionDriftMonitor` (advisory lock, every 15
  minutes jittered; after a pre-registration is approved that server every `Tools:PreRegisteredCheckInterval`, 30 s,
  until observed or 24 h; a pre-registered definition repinned, `tool.repin`; anything else `disabled-changed` or
  `removed` within 60 s through the outbox); **Check now** (`POST /api/tool-servers/{id}/check`, `toolserver.check`);
  audit actions of §9.2.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Tools/**`, `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**`
  (b's), `contracts/admin/**`, `tests/**` (b's).
- **Done when:** API tests for each route and role; a new tool needs two different approvers; a pre-registered change is
  repinned by the leader without a disable and within a minute of being served; Check now re-lists at once; an
  unexpected change disables the tool and kalla-api no longer lists it
  after the outbox; re-approval with two people; a write tool cannot be allowed; the lethal-trifecta refusal names the
  contributing collections and tools.
- **Waits on:** B-89, B-105.
- **Read:** tools §4.4, §4.5, §5.3–§5.5, §9.2; admin §3, §4.5, V5, V6, V13, V14, V19, V22.

### [x] B-92 The agent loop, part 1: steps, built-ins, limits (tools §6.1–§6.6, §6.8–§6.10) (#1255)
- **Do:** `AgentAnswerStrategy` beside the RAG strategy in `Kalla.Answering`: the prefetch (step 9), the prompt and
  frame of §6.2, the loop with `tools = ToolPolicy.Visible(...)` and `tool_choice` (`none` on the final step), the
  built-ins `search_knowledge` (run-wide numbers, §6.8) and `current_date`, `ToolCallStreamParser`, the limits and the
  cost estimate of §6.5 (unknown price fails closed), parallel calls (§6.6), the token budget (§6.9), the failure modes
  (§6.10), each step's gateway checks before a byte, `x-fors-step: agent-{n}`; the FakeGateway's scripted tool modes
  (per-step assistant messages with `tool_calls` in deltas). The assistant's limits (`QuerySteps.agent`,
  `PUT /api/assistants/{id}/limits`, `assistant.limits`).
- **Paths:** `src/Kalla.Answering/**`, `src/Kalla.Api/**`, `src/Kalla.AdminApi/**`, `src/Kalla.FakeGateway/**`,
  `src/Kalla.Domain/**`, `contracts/admin/**`, `tests/**` (b's).
- **Done when:** with scripted modes: a turn with two `search_knowledge` steps cites with run-wide numbers; the ninth
  call gets the final step; the cost reserve and the 60 s clock end the loop; a third identical call is not executed; a
  final step asking for tools delivers its text or the fixed sentence; deltas split at every byte parse the same.
- **Waits on:** B-85, B-105.
- **Read:** tools §6.1–§6.6, §6.8–§6.10, §11.1, §11.2; chat §4.1, §6.3, §7.2, §8, §9.

### [x] B-93 `kalla-mcp-kommun` with the mock fee calculator (tools §8.1, §8.5) (#1164)
- **Do:** the project `src/Kalla.Mcp.Kommun` with `tests/Kalla.Mcp.Kommun.Tests` (tools §8.1: an ordinary project of
  this repository, in `Kalla.slnx` and the AppHost, built and tested by `verify.yml`, released with Källa, no workflow
  of its own), following the template's conventions: `MapMcp("/mcp")` stateless; JWT for this server only, app-only,
  role `Tools.Invoke` (Keycloak: `aud` its own client `kalla-mcp-kommun`, app-only by `client_id` and no `sid`,
  identity §7.1 step 4, `Tools.Invoke` a client role, `tid` only where a tenant is configured; Entra as §8.1);
  `list_fee_types` and `calculate_fee` with `ReadOnly = true`, `Idempotent`,
  `OpenWorld = false`, structured results naming source and validity and `sample_data: true`; tariffs as data
  (`Data/tariffs/*.json` against the tariff schema, fail to start on an invalid file; `decimal`, half-open brackets,
  whole kronor); `/health/live`, `/health/ready`, `/version`; the golden `tools/list` in
  `src/Kalla.Mcp.Kommun/Contracts/tools.golden.json` and the tariff schema in `Contracts/tariff.schema.json`; the
  AppHost's `mcp-kommun`. The realm's client, role and client scope for it are B-89's.
- **Paths:** `src/Kalla.Mcp.Kommun/**`, `tests/Kalla.Mcp.Kommun.Tests/**` (b's by `src/**` and `tests/**`),
  `src/Kalla.AppHost/**`, `deploy/keycloak/**`, `Kalla.slnx` (own PR).
- **Done when:** §8.1's contract tests: `tools/list` equals the golden file, each tool called with the golden examples,
  schema-invalid input → `isError`, 401 without a token, 403 for a wrong audience, role or a delegated token, no
  `Mcp-Session-Id`, responses ≤ 64 KiB, the description lint; a unit test fails on a tool without `ReadOnly = true`;
  25 m² with `startbesked` gives 9,800 + 4,400 kr on the sample tariff; an out-of-range quantity gives the fixed text.
- **Waits on:** B-84 (the SDK version); B-89 for the realm rows (the contract tests can start against a local key).
- **Read:** tools §8.1, §8.3–§8.5; identity §7.1, §11.1; repo-and-deployment §1, §3; postponed O2.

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

### [ ] B-96 The skill gate (tools §3.7)
- **Do:** publishing a skill version starts its gate run in kalla-admin (one per version under an advisory lock,
  restarted after a restart): the models of the active assistants linking it (else `Settings.Tools.SkillGateModel`),
  each question through `Kalla.Answering` as the assistant would run it (the agent loop with the skill's read-only
  tools through the admin's hub, or the RAG path), `x-fors-step: skill-gate`, temperature 0; `EvaluationRuns`
  (`Trigger = skill-publish`) and `EvaluationQuestions` (`Layer = skill`); the measures retrieval, tool use and
  restraint, compared with the served version's last run, the questions that got worse; **Run again**; the cost shown
  before publish. Serve needs a finished run (V18). Tool calls audited with `SubjectKind = service`.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Answering/**`, `src/Kalla.Tools/**`, `contracts/admin/**`, `tests/**`
  (b's).
- **Done when:** against the FakeGateway and `FakeMcpServer`: a report per model with the three measures, the comparison
  with the served version, a run interrupted by a restart started again, serve refused before the run finishes.
- **Waits on:** B-87, B-94.
- **Read:** tools §3.7; processing §13.4; admin §7.2, V18.

### [x] B-97 The admin UI: Skills, and skills on the assistant page
- **Do:** the Skills page (list; the editor of tools §3.6's workflow: draft with a token estimate, files, tool links,
  classification, test questions, Validate, Publish, the gate report, Serve, Roll back, Retire, the share list); on the
  assistant page the linked skills with **Uses tools**, excluded tools, static or progressive, and the limits
  (platform admins up to the hard caps); the test panel's tool calls. Admin §5.12's layout rules.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`.
- **Done when:** Vitest for the editor's states and each refusal's text; the accessibility spec; shown in a browser at
  the three widths and themes with the keyboard pass.
- **Waits on:** B-87, B-88 (B-96 for the report, B-92 for the limits; the page ships without them and gains them).
- **Read:** tools §3.5–§3.7; admin §5.3, §5.5.4, §5.12; Decisions "Admin UI in English".

### [ ] B-98 The admin UI: tool servers, approvals, grants, drift, and Home's attention items
- **Do:** the Tool servers page (register, connection test, discovered tools, the approval form with the heuristic
  warnings and the two-person rule, pre-registrations for system owners, grants per department, observations with the
  definition diff and re-approval, **Check now**); on the assistant page a **Tools** section to link and unlink granted
  tools directly (B-105), with **Uses tools** and the limits; Home's *Needs attention*: tool drift and pending approvals (admin §5.5.1).
- **Paths:** as B-97, plus `src/Kalla.AdminApi/**` for the attention items' queries.
- **Done when:** Vitest for the approval flow (a second approval by the same person refused) and the diff; the
  attention items in API tests; shown in a browser as B-97.
- **Waits on:** B-91, B-105.
- **Read:** tools §4.4, §4.5, §8.4; admin §3, §5.3, §5.5.1, §5.12.

### [x] B-107 `Kalla.Mcp.Hosting` and `Kalla.Mcp.Testing` out of `kalla-mcp-kommun` (tools §8.1) (#1213)
- **Do:** the two projects of §8.1 (*Where the three live*), extracted from `src/Kalla.Mcp.Kommun` with no behaviour
  change except: `ToolCallGuard` validates the arguments in one pass (one `Utf8JsonWriter` over the argument map, not
  `JsonNode` and a re-parse) and logs an unexpected tool exception with the tool's name and the exception type, never
  the arguments, before the fixed text; the schemas follow §8.1's *Input schemas* row (`additionalProperties: false`,
  non-nullable array items, optional parameters omitted), with the golden file regenerated and a convention test;
  `Kalla.Mcp.Testing`'s golden check uses `Kalla.Domain`'s `ToolDefinitionHash` and `CanonicalJson` as linked source
  files instead of its own member list (no project reference, so the template's copy carries them).
  `kalla-mcp-kommun` keeps only its tariffs, tools and `Program.cs`. B-99's template replaces its copies of kommun's
  `McpAuthentication.cs`, `ToolCallGuard.cs` and `ToolResults.cs` and of the test helpers with copies of the two
  projects, stamped with the Källa version, and its sample tool follows the *Input schemas* row.
- **Paths:** `src/Kalla.Mcp.Hosting/**`, `src/Kalla.Mcp.Testing/**` (new), `src/Kalla.Mcp.Kommun/**`,
  `tests/Kalla.Mcp.Kommun.Tests/**`, `templates/**`, `Kalla.slnx` (own PR).
- **Done when:** B-93's contract, auth and tariff tests pass unchanged on top of the projects; the guard's log test (an
  exception logged with the tool's name, the marker argument absent); `list_fee_types` and `calculate_fee` advertise
  `additionalProperties: false` and non-nullable array items in the regenerated golden file; B-99's generation test
  still passes, and a test fails when the template's copies differ from the projects.
- **Waits on:** nothing (B-93 and B-99 are in).
- **Read:** tools §8.1, §5.4; postponed O2.

### [x] B-99 The MCP server template `kalla-mcp-server` (tools §8.1) (#1197)
- **Do:** `templates/mcp-server/` (`dotnet new kalla-mcp-server`, packaged as `Kalla.Templates`), minimal: §8.1's
  layout and conventions, the contract tests and golden-file check, and one sample tool; §8.1's tree is what it
  produces for a team's own repository. A test in `tests/Kalla.Mcp.Kommun.Tests` runs `dotnet new kalla-mcp-server`
  into a temporary directory, builds the result and runs its contract tests, so `verify.yml` covers it with no step of
  its own.
- **Paths:** `templates/**` (b's by the map since #1150), `tests/Kalla.Mcp.Kommun.Tests/**`.
- **Done when:** the generation test is green in `verify.yml`; the generated server's contract tests pass against its
  sample tool; B-93's server and the template's output follow the same conventions.
- **Waits on:** B-93.
- **Read:** tools §8.1, §8.2, §8.4; repo-and-deployment §1.

## P2 wave 3: stream a's ingestion breadth, the serving side (user, 2026-11-26; #1135)

### [x] B-100 The shared crawl frontier's claims table (for A-50)
- **Do:** one migration adding `content."CrawlClaims"` (PK (`Classification`, `UrlHash`, `SourceId`), `RunId`, `Depth`,
  `Leaf`, `Listed bool NOT NULL DEFAULT false`, `RemovalCheck bool NOT NULL DEFAULT false`, `ClaimedAt`; IX `RunId`;
  the removal check is the source's, connectors §6.2 *Removal checks*), its entity and EF model, and the worker's
  grants (the admin reads it, as every `content` table). `CrawlFrontier` is untouched: its re-key to (`Classification`,
  `UrlHash`) and dropping its per-source columns need the worker's crawl statements rewritten, so they are A-50's
  (split, #1135). `CrawlHosts` already has every column of connectors §6.1.
- **Paths:** `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Domain/**`, `deploy/postgres/app-roles.sql`,
  `deploy/kubernetes/base/app-roles.sql`, `deploy/portainer/compose.portainer.yaml`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database and rolls back; `CrawlClaims` has `Listed`
  and `RemovalCheck` with their defaults, its key, its depth check and IX `RunId`; `DatabaseRoleTests` for the worker's
  grants on `CrawlClaims`; A-50 builds against it.
- **Waits on:** nothing.
- **Read:** connectors §6.0, §6.1, §6.2 (*Removal checks*); data-model §1.2, §2.2 (`CrawlFrontier`, `CrawlClaims`).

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

### [ ] B-102 The publish plan as a table (for A-52; admin §6.6)
- **Do:** the publish dialog's **Plan** (admin §6.6, step 2) from the grouped `publish-plan` result of engine §12.2
  (`preview` job, admin §4.7): one row per group in the result's order (*Starts from*, *Documents*, *Pages to read*,
  *Embedding tokens*, *Time*) and a total line; *Starts from* the group's `fromStage` under the pipeline form's step
  name in `labels.ts`; a zero shown as a dash; a column whose every value is zero left out (*LLM tokens* only when a
  group has any); under the table the estimated cost and, when `rekeyedOnly` is above zero, "N documents need no new
  work"; a plan without groups shows that sentence alone and **Confirm** stays available. The result carries codes and
  numbers only; every word is in `labels.ts`/`messages.ts`. §5.12's layout rules; nothing in the table is a link. P1's
  one-line plan and its top-level `fromStage` go.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `labels.ts`, `messages.ts`; `src/Kalla.AdminApi/**` and
  `contracts/admin/**` only if the admin passes the result typed; `tests/**` (b's).
- **Done when:** Vitest for the table (groups in order, the total, a dash for zero, an all-zero column hidden, *LLM
  tokens* shown only when used, the re-keyed sentence, a plan without groups with **Confirm** enabled) on results that
  validate against A-52's schema; the accessibility spec; shown in a browser on the FakeGateway stack with the demo seed
  (a changed `chunkTokens` and a changed OCR mode).
- **Waits on:** A-52 (the result contract, `contracts/jobs/v1/preview.publish-plan.result.schema.json`).
- **Read:** admin §4.7, §5.12, §6.6; engine §12.2; Decisions "Admin UI in English".

### [x] B-103 Child documents and macro-enabled files: the schema and the serving side (for A-48, A-49) (#1187)
- **Do:** one migration on `content."Documents"` (data-model §2.2): `IdentityKind` `attachment`; `ParentDocumentId
  uuid NULL` (FK → `Documents` **ON DELETE CASCADE**), `AttachmentOrdinal smallint NULL`, `Depth smallint NOT NULL
  DEFAULT 0`, the check that the three are set together and only for `attachment`, IX (`ParentDocumentId`) `WHERE
  "ParentDocumentId" IS NOT NULL`; entities and model. The knowledge API (knowledge §10.3, §10.1, §3.5): a child's
  title is its `DisplayName`, else `Title`; its citation carries `parent` `{ id, title }`; `url`, `download_url` and
  `source_type` follow the e-mail at the top of the chain (an uploaded e-mail's attachment by grant, a crawled one's
  not served); the citation label "Bilaga *name* i *subject*" / "Attachment *name* in *subject*" (§10.4); an
  attachment's access is its e-mail's. A document with a macro-enabled `MediaType` is never served: no
  `download_url`, `GET /v1/documents/{id}/content` 404 `content_not_served`, whatever its identity kind.
- **Paths:** `src/Kalla.Infrastructure/**` (b's), `src/Kalla.Domain/**`, `src/Kalla.Retrieval/**`,
  `src/Kalla.Answering/**`, `src/Kalla.Api/**`, `tests/**` (b's).
- **Done when:** the migration applies on an empty and a seeded database; purging a seeded e-mail purges its children
  (the cascade) and the check refuses a half-set child; knowledge API tests on seeded rows: a child's citation with
  `parent` and the label in both languages, an uploaded e-mail's child downloadable by grant, a crawled e-mail's child
  with the e-mail's URL and 404 on `content`, a `.docm` upload with no `download_url` and 404 `content_not_served`.
- **Waits on:** nothing.
- **Read:** data-model §2.2 (`Documents`); connectors §10; knowledge §3.5, §10.1, §10.3, §10.4; parser §3.1.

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

### [x] B-108 The admin tool registry, its policy and the first three tools (admin §18.3, §18.4)
- **Do:** `AdminToolAttribute`, `AdminToolRegistry`, `AdminToolResult` and `AdminToolPolicy` in `Kalla.AdminApi`: one
  function for listing and calling over `PermissionMatrix`; a closed JSON Schema per tool, arguments validated with
  B-84's validator (`invalid_arguments`); `denied` with 6006 through `AccessDeniedThrottle` for a refused or unknown
  name; `not_found` for an id outside `admin.Departments()`; the result's level (the highest `Classification` among
  the objects returned) and its links. The tools `get_overview`, `list_assistants` and `get_assistant`, each on the
  query of its route: where the query is inside the route's lambda it moves into a method both call, the route's
  tests unchanged. Results cut as §18.4 says (rows, 8,000 characters for long text, `{ id, name, route }`). No loop
  and no route yet: the registry is driven by its tests.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Domain/**` (b's), `tests/**` (b's).
- **Done when:** the policy table of §18.10 for the three tools (every role and no role; `denied` with 6006; another
  department's id `not_found`); the test that every registered tool has `[AdminTool]`, its route's policy and a row
  in §18.4; for each tool, on the demo seed, the same objects and figures as its route's response.
- **Waits on:** nothing (B-84 is done).
- **Read:** admin §3.1, §3.2, §3.4, §18.1, §18.3, §18.4, §18.10; Decisions "Admin assistant".

### [x] B-109 The admin assistant's loop, routes, settings and conversation row (admin §18.2, §18.5–§18.8)
- **Do:** `Settings.AdminAssistant` (`model`, `ceiling`, `gatewayKeyId`, `limits`) as a `jsonb` group with `GET/PUT
  /api/settings/admin-assistant`, V32 for the model (tool support, servable at the ceiling, listed for the key) and
  V30 for the limits; on only when model and ceiling are both set. `GET /api/admin-assistant/capabilities` and `POST
  /api/admin-assistant/chat` (SSE: `status`, `tool_read`, `delta`, `done`, `error`), the request rules of §18.2 (text
  only, one message without a conversation id, the page context loaded through `AdminContext`), 409
  `admin_assistant_off` and `turn_in_progress`, the rate policy (15 turns a minute per user). `AdminAgentLoop` from
  the shared parts of tools §17: the frame, the visible tools, the limits with the final step, parallel calls, the
  normaliser with `trust="untrusted"` and 5014, `x-fors-step: admin-assistant-{n}`, the acting key in
  `GatewayCallScope`. `config."AdminAssistantConversations"` in a migration of its own with its grants and its
  retention step; the tightening to `OnPrem` before the next model call and `residency_not_met`. The metrics and
  spans of §18.8. Error codes and their English messages in the contract.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Answering/**`, `src/Kalla.Tools/**`, `src/Kalla.Domain/**` (b's),
  `src/Kalla.Infrastructure/**` (b's), `src/Kalla.FakeGateway/**`, `contracts/admin/**`,
  `deploy/postgres/app-roles.sql`, `deploy/kubernetes/base/app-roles.sql`, `tests/**` (b's). **On a `main-session/`
  branch:** the new table's grants make `deploy-checks` ask for a regenerated `deploy/portainer/compose.portainer.yaml`
  (stream a's file) in the same pull request (main handbook, *Pull requests and GitHub*).
- **Done when:** §18.10's cases for the loop, off and on, the conversation, and injection and telemetry, on
  FakeGateway's scripted tool modes; a turn shown end to end with `curl` against the FakeGateway stack in the pull
  request (the events of one question that takes two tool steps).
- **Waits on:** B-108; **B-92** (tool calling in `GatewayChatClient`, `ToolCallStreamParser`,
  the scripted tool modes) and **B-90** (`ResultNormaliser`, the neutraliser), with the seams of #1203. If #1203's
  seams were not built there, cutting them is this item's first commit, in a pull request of its own.
- **Read:** admin §2.3, §4.2, §4.6 (V30, V32), §18.2, §18.5–§18.8, §18.10; tools §4.8, §6.4–§6.6, §6.10, §17;
  data-model §1.2, §2.1, §8; chat §8.1; cost-attribution §4.1; Decisions "Admin assistant", "Tools and MCP",
  "Deployment values across releases"; to-verify #190, #191.

### [x] B-110 The other nine admin tools (admin §18.4)
- **Do:** `list_collections`, `get_collection`, `list_sources`, `list_runs`, `get_run`, `get_content_gaps`,
  `get_object_costs`, `get_cost_report` and `explain_access`, each as B-108's three: the route's query shared, the
  route's policy, the result cut for a model, its level and links. `get_collection` gives a sharing department the
  shared summary only (admin §3.2); `get_object_costs` gives a knowledge base's cost to its owning department only
  (§8.6). Two or three tools per pull request.
- **Paths:** as B-108.
- **Done when:** the policy table and the same-answer test of §18.10 for each tool; a `rag-editor` gets
  `get_object_costs` and not `get_cost_report` or `explain_access`.
- **Waits on:** B-108.
- **Read:** admin §3.2, §8.6, §8.7, §18.3, §18.4, §18.10.

### [x] B-111 The assistant panel in the admin UI (admin §18.9)
- **Do:** `api/stream.ts` (`postStream`), `stores/assistant.ts`, `composables/useAssistantContext.ts`,
  `components/assistant/AssistantPanel.vue`, `AssistantMessage.vue` and `AssistantStarterPrompts.vue`; the top-bar
  button in `AppShell.vue` (present only when `capabilities` says `enabled`) and the entry in search; docked at
  1,280 px and above (resizable, width and open state in `localStorage`), a drawer below; the *Scope* popover, the
  page-context chip, the starter prompts, the Markdown subset with links to admin routes only, the activity line and
  its disclosure, the caption, the tightened line, *New chat*; messages in memory only. Admin §5.12's layout rules.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `tests/**` (b's).
- **Done when:** Vitest for §18.10's UI cases (the stream helper, the store, the context, the panel's states, an
  external URL and an image rendered as text); the accessibility spec with the panel open, docked and as a drawer, in
  the three themes at 1,440, 390 and 320 px; shown in a browser on the FakeGateway stack: a question on an
  assistant's page answered with links, at the three widths, with the keyboard.
- **Waits on:** B-109.
- **Read:** admin §2.3, §5.2, §5.12, §10.1, §18.2, §18.9, §18.10; Decisions "Admin UI in English".

## P2 wave 5: writes through the admin assistant (user, 2026-12-02; Decisions "Admin assistant")

The model proposes a change on a card; the user's click runs it, as that user (admin §18.11 to §18.15; the record of
why is `plans/proposals/admin-assistant/06-writes-as-the-signed-in-user.md`). **Adopted by the user on 2026-12-02**,
to build now and ship off. Order: B-113, then B-114 and B-115 side by side, then stream a's A-59. No write tool ever
runs in the loop, no model output appears on a card, and nothing of a message, an argument or a result goes into a
log, a trace, a metric or browser storage. Show the card in a real browser before the pull request.

### [x] B-113 The confirmation protocol (admin §18.11, §18.14) (main session, #1249)
- **Do:** the tier on `[AdminTool]`; `Settings.AdminAssistant.Writes` (`off` by default) with its V-rule, in
  `capabilities` and on `GET/PUT /api/settings/admin-assistant`; the loop's write branch (the preview, the pending
  action, `confirmation_required`, the fixed result and the final step with `tool_choice: none`, outcome `proposed`;
  `one_change_at_a_time`; `confirm_with_user_first` in a turn that raised 5014); `config."PendingAdminActions"`, its
  grants and its retention; `POST /api/admin-assistant/actions/{id}`; the one-turn lock in the conversation's row
  (`TurnStartedAt`); `audit."AuditLog"."Origin"` through `AdminContext.WriteAsync` and the action's id in `Details`;
  the stream contract and the error codes (`concurrent_change`, `action_gone`, `admin_assistant_writes_off`); the
  frame's rules and its line on the last proposal; `rag.admin.assistant.actions{tool, outcome}`; 6006 on a
  confirmation that fails ownership. One test-only write tool to drive it. FakeGateway: a script step that proposes.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Infrastructure/**` (the table, the migration),
  `deploy/postgres/app-roles.sql` and the regenerated `deploy/portainer/compose.portainer.yaml` (stream a's, so this
  item goes on a `main-session/` branch), `contracts/admin/v1/**`, `src/Kalla.FakeGateway/**`, `tests/**` (b's).
- **Done when:** admin §18.15's protocol tests pass: no write runs without an unconsumed, unexpired action of the
  caller's own session and subject; a second confirmation, an expired one, another session's, another subject's and
  one without the antiforgery header fail; a change since the preview is `concurrent_change`; with writes off no
  write tool is listed and the route refuses; the audit row has the user as `Actor` and `Origin` `admin-assistant`; a
  marker in stored arguments is in no log, trace or metric; two admin instances on one database confirm each other's
  actions and share the one-turn lock. `sh deploy/portainer/build-stack.sh current --check` is current.
- **Waits on:** nothing.
- **Read:** admin §18.1 to §18.8, §18.11, §18.14, §18.15; tools §5.5, §17; data-model §2.1, §2.4, §8; Decisions
  "Admin assistant".

### [x] B-114 The first five write tools (admin §18.12) (main session, #1249)
- **Do:** `pause_source`, `resume_source`, `sync_source`, `cancel_run`, `save_assistant_draft`: for each, the route's
  write moved into a method with `PreviewAsync` and `ExecuteAsync` that the route and the tool both call, with the
  route's tests unchanged; the fixed card texts per tool and field (`AdminAssistantToolTexts`);
  `save_assistant_draft` takes only the fields to change and fills the rest from the draft or the published version.
- **Paths:** `src/Kalla.AdminApi/**`, `tests/**` (b's).
- **Done when:** the policy table (every role and no role × every write tool) equals the routes'; for each tool, a
  confirmed action and the same request through the route leave the same rows and the same audit entry apart from
  `Origin` and the action's id; a preview saves nothing (the database is compared before and after);
  `save_assistant_draft` leaves the published version untouched and cannot blank a field it was not given; another
  department's object is `not_found` and gives no card; a route's refusal (`source_not_pausable`, a finished run) is
  the preview's and gives no card.
- **Waits on:** B-113.
- **Read:** admin §18.3, §18.11, §18.12, §18.15; the write path and the five routes (admin §4.3, §4.4, §4.5).

### [x] B-115 The proposal card in the panel (admin §18.13) (main session, #1249)
- **Do:** `components/assistant/ActionProposalCard.vue` and its states (waiting, applying, *Applied*, *Rejected*,
  *Expired*, *Replaced*, *Changed by someone else*); the store's action state, in memory only; apply and reject; the
  reload of the page behind and the notice on a view with unsaved edits; the Scope line with writes on; the card's
  `target.route` in the link guard; labels and messages.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `tests/**` (b's).
- **Done when:** Vitest for the card's states; the accessibility spec with a card in each state, in the three themes
  at 1,600, 1,440, 390 and 320 px; shown in a real browser with the keyboard on a FakeGateway script that proposes:
  *Apply* is never focused when a card appears, an expired and a replaced card cannot be applied, a page with unsaved
  edits is not reloaded over.
- **Waits on:** B-113 (the contract); B-114 for the real tools' cards.
- **Read:** admin §5.12, §10.1, §18.9, §18.11, §18.13, §18.15; Decisions "Admin UI in English".

## P2 wave 6: the handbook's knowledge base, its tool and Help (user, 2026-12-02; Decisions "Handbook")

Stream a writes the handbook (A-60 to A-62; admin §19.2). These three make it searchable and readable in the admin.
`search_handbook` is the thirteenth read tool and the only one whose policy is not its route's; nothing of a query
or a result goes into a log, a trace, a metric or a table.

### [x] B-116 The built-in knowledge base and the bundle sync (admin §19.1)
- **Do:** the handbook's `Collections` row (fixed id, `Kind = handbook`, `public`, `DepartmentId` null = platform-owned
  (user, 2026-12-02; data-model §2.1): the column becomes nullable, every read the compiler points at is settled, and
  a create or an edit without a department is still refused) and its system-managed `upload`
  source; the sync in `kalla-admin` on start (manifest diff, an upload batch for changed files, removal of files no
  longer listed); front matter to topics and chunk metadata (`kind`, `policy`, `route`); read-only in the API and
  the UI (no edit, pause, delete, share, publish or link); `Settings.AdminAssistant.Handbook`.
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Infrastructure/**`, `src/Kalla.Worker/**` only for the front
  matter mapping (stream a's: ask on an issue first, or a `main-session/` branch), `src/admin-ui/**`, `tests/**`.
- **Done when:** admin §19.5's sync tests pass (a first start ingests the manifest, a second enqueues nothing, a
  changed file is replaced, a removed one goes; every refusal); shown on a FakeGateway stack: the knowledge base is
  listed read-only for a platform admin and for nobody else.
- **Waits on:** A-60 (the bundle and its manifest).
- **Read:** admin §19.1, §19.5, §5.5.7; data-model §2.1; Decisions "Handbook".

### [x] B-117 `search_handbook` (admin §19.3)
- **Do:** the tool in the registry on `AdminRetrieval`, fixed to the handbook, at `Read`, with the policy test's one
  named exception; the result cut (`title`, `page`, `section`, `route`, `text`, `policy`, `version`); the cost
  counted against the turn; listed only with the setting on, an embedding profile and live content; the frame's
  rule and the page context's handbook page; `rag.admin.assistant.handbook_searches{outcome}` and
  `config."HandbookSearchDays"` (grants: a `main-session/` branch, as B-113).
- **Paths:** `src/Kalla.AdminApi/**`, `src/Kalla.Infrastructure/**`, `deploy/postgres/app-roles.sql` and the
  regenerated stack file (a `main-session/` branch), `tests/**`.
- **Done when:** admin §19.5's tool tests pass; on a FakeGateway stack a scripted turn calls the tool and the answer
  links a `/help/…` route that the link guard lets through.
- **Waits on:** B-116, A-61 (text worth finding). **Not released switched on before A-62.**
- **Read:** admin §18.3 to §18.5, §18.9, §19.3, §19.5; tools §17.

### [x] B-118 Help in the admin UI (admin §19.4)
- **Do:** `/help` and `/help/:page` from the bundle (the panel's Markdown subset with headings, code blocks and the
  bundle's images), a table of contents, the search box, the version in the footer; the *Help* link in every page
  header's ⋯ menu by route name; labels and messages.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/Kalla.AdminApi/**` (serving the bundle), `tests/**`.
- **Done when:** Vitest for the renderer and the link per route; the accessibility spec over `/help` and one page in
  the three themes at 1,440, 390 and 320 px; shown in a real browser with the keyboard.
- **Waits on:** A-60; the search box on B-116.
- **Read:** admin §5.12, §10.1, §19.4; Decisions "Admin UI in English".

## Admin UI aligned with Fors (user, 2026-12-01; admin §5.2)

### [x] B-112 The user menu from the side menu's user card: theme, Your access, Sign out (as Fors #129)
- **Do:** follow Fors's user menu (fors `a4e35f0`, #129; admin §5.2: "Källa follows when Fors has it"). The user card
  at the bottom of the side menu becomes a menu button whose menu holds the theme switch (Light, Dark, Lumen; today
  above the card), *Your access* (a dialog with the session's roles, departments with their source and teams, the same
  facts as Home's *Your access*) and *Sign out*; on phones the card in `MobileMenu.vue` opens the same menu as a bottom
  sheet with a Close button. Adapt Fors's `UserMenu.vue`, `AccessDialog.vue` and the `MenuButton.vue` additions (a slot
  for the button's content, `align="start"`, grouped `menuitemradio` items with `aria-checked`; Fors ported
  `MenuButton` from Källa, so take its changes back), and the icons the menu needs in the font subsets. The theme's
  storage key and the three themes stay. Text in `labels.ts`/`messages.ts` only.
- **Paths:** `src/admin-ui/**` (not `src/platform/**`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `tests/e2e/**` (b's), `tests/**` (b's).
- **Done when:** Vitest for `UserMenu` and the extended `MenuButton` (keyboard: open, arrows, Escape returns focus;
  theme radio state; Sign out; the sheet on phones); the accessibility spec opens the menu and the access dialog in the
  three themes at 1,440, 390 and 320 px; the theme switch reachable between 768 and 1,024 px.
- **Waits on:** nothing.
- **Read:** admin §5.2, §5.12; fors #129 (`src/admin-ui/src/components/layout/UserMenu.vue`, `AccessDialog.vue`,
  `components/ui/MenuButton.vue` at `a4e35f0`); Decisions "Admin UI in English".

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

