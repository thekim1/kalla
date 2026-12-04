# 01. Analysis of Current MCP & Tool Support

> Revised 2026-12-01 after the review (README, *What the review changed*): the residency and external-client rows of
> §2, and §3, follow the revised proposal. §1 is the first draft's audit; its claims about `Kalla.AdminApi` were
> checked against the code where the review corrected them.

This document audits Källa's MCP and tool-calling architecture as it stands on `main` (`9df59349`, 2026-12-01, mid-Wave 3) and identifies the exact gaps between today's design and what is required for a user-impersonating Admin Chat Assistant.

## 1. What exists today (code & design)

Källa's MCP surface is currently split across **four components**, all designed around **end-user RAG chat** ([`../../tools/design.md`](../../../tools/design.md)) and **external knowledge retrieval** ([`../../identity/design.md`](../../../identity/design.md) §8):

### 1.1 In-process Tool Hub (`src/Kalla.Tools/`)
- **Status:** Part 1 built (B-89, `#1195`); Part 2 (execution, rate limits, normalisation, audit — B-90) and Admin API management (B-91) are queued.
- **SDK:** `ModelContextProtocol` / `.Core` / `.AspNetCore` **2.4.0** (pinned in `Directory.Packages.props`), using Streamable HTTP (`HttpClientTransport`, `HttpTransportMode.StreamableHttp`).
- **What it does well:**
  - `McpClientPool` with connection reuse, hosted-subnet egress guard (`HostedEndpointGuard`), redirect refusal, and idle cleanup.
  - `DefinitionVerifier` with RFC 8785 canonical JSON hashing (`CanonicalJson`) and unexpected-drift disablement (`ToolDisableList`, security event `5012`).
  - `ToolAuthHandler` + `ClientCredentialsTokenClient` (Keycloak secret or Entra `private_key_jwt`), fail-closed readiness (`ToolCredentialHealthCheck`), and aggregated `5013` refusal events.
  - Pure domain policy (`Kalla.Domain/Tools/ToolCatalog.cs`, `ToolPolicy.Visible` / `Authorize`, `LethalTrifecta`, `AgentLimits`, `CostEstimate`) — built in B-85.
- **Where it falls short for an Admin Assistant:**
  - **Service identity only:** `IToolCredentialResolver` only supports `client-credentials` (`kalla-tools`). It does not accept a user `ClaimsPrincipal` or `ToolCallContext` (that signature was deferred to P3 OBO).
  - **Read-only hard lock:** `tools/design.md` §5.5 mandates `Settings.Tools.WriteToolsEnabled = false` and `Tools:AllowWrite = false`. Write tools cannot be allowed or executed; human-in-the-loop confirmation is only a P3 outline.
  - **Assistant/skill policy model:** `ToolPolicy` authorizes tools via `(Assistant, Skill, ToolDepartmentGrants, Client.ToolPolicy)` — a data-plane model with no awareness of `AdminPolicies` (`Read`, `Edit`, `Manage`, `Admin`, etc.) or `AdminContext.Departments()`.

### 1.2 Hosted Municipal MCP Server (`src/Kalla.Mcp.Kommun/` & `templates/mcp-server/`)
- **Status:** Built (B-93 `#1164`, B-99 `#1197`).
- **Pattern:** Stateless Streamable HTTP (`HttpServerSessionMode.Stateless`), app-only JWT with `Tools.Invoke` role, `[McpServerToolType]` / `[McpServerTool]`, `CallToolFilter` (`ToolCallGuard`), structured results + golden `tools/list` contract tests.
- **Reuse value:** Proves the `ModelContextProtocol.AspNetCore` 2.4.0 server hosting, stateless mode, request filters, and golden-contract testing patterns in .NET 10.

### 1.3 Platform Knowledge MCP Server (`kalla-api`, role `mcp`, `/mcp`)
- **Status:** Designed (`tools/design.md` §7, `identity/design.md` §8), queued as B-95.
- **Scope:** Exposes only `search_knowledge` and `list_collections` for external MCP clients (VS Code, Copilot Studio, Claude) using delegated OAuth tokens (`Mcp.Use` scope) and pre-registered `mcp-client` rows capped at `public`/`internal`.
- **Gap:** Purely data-plane knowledge retrieval. It has no access to `kalla_admin` database write grants, no `AdminContext`, and no administrative tools.

### 1.4 Admin API, Answering & Admin UI (`Kalla.AdminApi`, `Kalla.Answering`, `admin-ui`)
- **What already exists and can be leveraged:**
  - `Kalla.AdminApi` already hosts **all** configuration read/write logic, `AdminContext` (transactional `WriteAsync`, `ConfigVersion` lock, outbox, `AuditLogEntry`, `AdminActor`, `IJobQueue`, `Departments()`, `ExpectVersion`), and `PermissionMatrix` (`contracts/admin/v1/permissions.json`).
  - `Kalla.AdminApi` already registers `GatewayChatClient` (`Kalla.Answering.Chat`), `GatewayModelSync`, `GatewayModelAvailability`, and `AdminTestPanel` (`AssistantTestEndpoints.cs`).
  - `Kalla.AdminApi` already has BFF Cookie + OIDC authentication (`AdminAuthentication.cs`), server-side sessions (`PostgresAdminSessionStore`), CSRF protection (`AdminAntiforgeryMiddleware` with `X-XSRF-TOKEN` + `X-Requested-With`), and per-user rate limiting.
  - `admin-ui` (Vue 3 + TypeScript + Tailwind tokens) already has `AppShell.vue`, `CommandPalette.vue` (`⌘K`), `UiDrawer.vue`, `VersionDiffView.vue`, `useAuthStore` + `permissions.ts`, and `labels.ts` / `messages.ts`.
- **Current gaps:**
  - `GatewayChatClient` does not yet support OpenAI `tools` / `tool_choice` parameters or streaming `tool_calls` deltas (queued in B-92 for `AgentAnswerStrategy`).
  - `AdminTestPanel` is non-streaming (`POST /api/assistants/{id}/test`) and scoped to a single assistant's RAG test.
  - `src/admin-ui/src/api/client.ts` only supports JSON/text `fetch` responses; it has no SSE streaming helper yet.
  - Admin endpoints (`AssistantEndpoints.cs`, `CollectionEndpoints.cs`, `SourceEndpoints.cs`, etc.) hold their queries and writes inside the route lambdas: 34 endpoint files, about 13,000 lines, about 70 write sites in 20 files. Impact routes exist for sources and for department moves only.
  - `GatewayChatClient` tool calling, `ToolCallStreamParser`, `ResultNormaliser` and `ToolCallAuditWriter` are not in `src/` yet (B-90, B-92).
  - `AdminContext` has no `CanWrite`; owner-team edit scoping (`EditOwnerTeamOnly`) is not built. `AuditLogEntry` has no origin field.

## 2. Gap Matrix: Current MCP vs. Admin Chat Assistant

| Capability | Current MCP (Wave 3) | Needed for Admin Chat Assistant |
|---|---|---|
| **Identity & Authorization** | Service account (`client-credentials`) on hub; `Mcp.Use` delegated token on `/mcp` | Act strictly as the **signed-in admin user** (`HttpContext.User`, `AdminPolicies`, `Departments()`). No service account. |
| **Tool Visibility (`tools/list`)** | Filtered by assistant/skill/department grant | Dynamically filtered per user by `PermissionMatrix` (e.g., `rag-viewer` sees read tools only; `rag-platform-admin` without `rag-reviewer` cannot see conversation review tools). |
| **Write Operations** | Disabled in P2 (`WriteToolsEnabled = false`); with confirmation in P3 | None in phase 1. Later, by the user's decision: a preview and the user's confirmation for every write, with the one protocol of tools §5.5. |
| **Concurrency & Validation** | None (read-only tools) | With writes: `ConfigRules`, `ExpectVersion`, `AdminContext.WriteAsync`, the job queue, through the same handlers as the REST routes. |
| **Audit Attribution** | `ToolCallEvents` (metadata only, `SubjectId`) | Every tool call in `ToolCallEvents`. With writes: an `AuditLog` row with the signed-in user as `Actor` and a new `Origin` column. |
| **Prompt Injection Defense** | Tag neutralisation (`<tool_result>`) planned in B-90 | Mandatory on all read-tool outputs (crawled page titles, URLs, feedback comments, prompt texts) so untrusted content cannot trigger unauthorized writes or social-engineer confirmations. |
| **Residency & Cost** | Per-assistant ceiling & assigned gateway key | Ceiling `Eu`, tightened to `OnPrem` for the rest of a conversation that touches `sensitive` data; `Settings.AdminAssistant.Model` and an optional assigned key; the limits of Decisions "Tools and MCP" (8 calls, 60 s, $0.05). |
| **Streaming & Confirmation UX** | Open WebUI `status` events planned in B-94 | SSE in `admin-ui` (`status`, `tool_read`, `delta`, `done`, `error`); with writes, `confirmation_required`, `action_executed`, proposal cards and the page refresh. |
| **External MCP Clients** | `/mcp` (knowledge only) | None. The control plane is not offered over MCP (AA7). |

## 3. What to reuse and what to add

1. **Reuse:**
   - `PermissionMatrix`, `AdminContext`, `AdminActor`, `AdminAuthentication`, `AdminAntiforgeryMiddleware`, and with
     writes `ConfigRules` and `AuditSnapshots`.
   - B-92's tool calling in `GatewayChatClient` and `ToolCallStreamParser`; B-90's `ResultNormaliser`, tag neutraliser
     and `ToolCallAuditWriter`; B-85's `AgentLimits` and `CostEstimate`.
   - The admin UI's design system (`tokens.css`, `UiDrawer`, `UiBadge`, `UiButton`, `InlineError`, the diff view's
     look, `labels.ts`, `messages.ts`).
   - The MCP SDK is **not** used: the tools are an in-process registry ([`02`](02-backend-mcp-architecture.md) §1).
2. **Add in phase 1:**
   - The admin tool registry and its policy function in `Kalla.AdminApi`, and eleven read tools on queries shared
     with their routes.
   - The agent loop with `GET /api/admin-assistant/capabilities` and `POST /api/admin-assistant/chat` (SSE), and the
     conversation table that holds the ceiling.
   - The docked panel in `admin-ui`, and an SSE helper beside `client.ts`.
3. **Add with writes (a later decision):**
   - Handlers with a preview and an execute step, shared by the REST routes and the tools, page by page.
   - `PendingAdminActions` in Postgres, `POST /api/admin-assistant/confirm`, `AuditLog.Origin`, the proposal card.
