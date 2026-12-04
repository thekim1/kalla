# MCP simplification: a proposal for Källa

> **Status:** **decided 2026-11-30** (user, four questions; `archive/decisions-log.md`). **Adopted:** direct tool links
> on assistants with Skills kept in P2 (§3.1; B-105); the drift-timing fixes, but **not** the trust tiers (§3.2, §4.2;
> four-eyes stays); the free-text and server fixes (§4.1, §4.3; B-106, B-107); the doc fixes (§4.4);
> `Kalla.Mcp.Hosting`/`.Testing` in this repository, copied by the template, a feed later (§3.4; B-107). **Not
> adopted:** dual auth on `/mcp` now (a client-key path capped at `public` is designed as M1's fallback only, identity
> §8); outbound `none` and `static-header` in P2 (they stay P3); the five-phase replan and deferring Skills. This file
> is history: the decisions and designs bind.
> **Scope:** Simplifying and generalising Källa's MCP architecture (outbound tool calling, inbound `/mcp` server, and hosted municipal MCP servers) while preserving every municipal security, residency, and audit guarantee.

---

## 1. Where Things Stand Today

Wave 3 (`plans/work/stream-b.md`, B-84 through B-99) has already landed four solid foundations:
- **B-84:** Verified MCP C# SDK **2.4.0** (`ModelContextProtocol.AspNetCore`) and full JSON Schema 2020-12 validation via `LateApexEarlySpeed.Json.Schema` (with per-call 50 ms regex timeout).
- **B-85:** Pure domain rules in `src/Kalla.Domain/Tools/` (`ToolPolicy`, `LethalTrifecta`, `ToolDefinitionHash`, `ToolLevels`, `ToolModelNames`, `AgentLimits`, `CostEstimate`).
- **B-86:** Skills and tools database schema (`config."Skills"`, `"ToolServers"`, `"Tools"`, `"ToolDefinitions"`, `"ToolApprovals"`, `"ToolDepartmentGrants"`, `audit."ToolCallEvents"`, `"ToolDefinitionObservations"`).
- **B-93:** Reference hosted MCP server `src/Kalla.Mcp.Kommun/` (stateless Streamable HTTP, mock fee calculator, contract/auth/convention tests).

However, **12+ PRs remain** in the current Wave 3 plan, and reviewing the design (`plans/tools/design.md`, `plans/identity/design.md` §8–§9, `plans/knowledge-api/design.md` §14) reveals that it is **over-built on governance ceremony for P2** while **too rigid on authentication and server connectivity**.

---

## 2. Diagnosis: What to Keep vs. What to Simplify

### Keep (strong foundations)
- **In-process tool hub (`Kalla.Tools`)** in `Kalla.Api` and `Kalla.AdminApi` (no extra microservice hop until OBO / write tools / external egress require `kalla-tools`).
- **Stateless Streamable HTTP** (`HttpServerSessionMode.Stateless`, no sticky sessions, no legacy SSE).
- **Deny-by-default tool policy** (`ToolPolicy.Visible` === `ToolPolicy.Authorize`), classification/residency checks, read-only default (`ReadOnlyHint = true && DestructiveHint != true`), `<tool_result>` tag neutralisation, and HMAC-keyed tool audit.
- **MCP C# SDK 2.4.0 + `LateApexEarlySpeed.Json.Schema`** for protocol and 2020-12 validation.

### Simplify or Fix
| Pain point in current plan | Impact | Optimal direction |
|---|---|---|
| **Tools are forced through Skills** (`Assistant` → `Skill` → `SkillVersion` → `Tool`) | Cannot give an assistant one tool without building the entire Skill editor, versioning, sharing, progressive `load_skill`, and `SkillGateRunner` first. | **Decouple tools from skills.** Allow assistants to attach approved tools directly; keep Skills as an optional prompt/instruction layer. |
| **One-size-fits-all governance** (four-eyes approval + golden-file pre-registration + 15-min drift polling for every server) | Heavy operational friction for internal, digest-pinned containers you already review via Git PR; up to a 15-min outage window on planned rollouts. | **Use Trust Tiers (`internal`, `managed`, `external`)** so ceremony matches actual risk. |
| **Outbound auth is OIDC `client-credentials` only in P2** | Every internal server needs a Keycloak client/scope/mapper + Entra app registration + Bicep; cannot connect to standard API-key/Bearer MCP servers until P3. | **Support `none`, `static-header`, and `client-credentials` from day 1** via a single `IToolCredentialResolver` interface (`obo` added later). |
| **Inbound `/mcp` is OAuth-only with pre-registered `azp`** | Real MCP clients (Cursor, Claude Desktop, VS Code, n8n, Copilot Studio) struggle with enterprise OAuth + no DCR (open M1 / #187 / #54). | **Dual auth on `/mcp`:** accept Källa's existing `ClientKey` (`Bearer` / `x-api-key`) *alongside* OAuth 2.1 + RFC 9728 metadata. |
| **Copy-pasted server boilerplate (`Kalla.Mcp.Kommun` → B-99 template)** | Security/auth fixes, logging, and SDK upgrades must be patched manually across every municipal team's MCP repo. | **Extract `Kalla.Mcp.Hosting` & `Kalla.Mcp.Testing`** packages before shipping the `dotnet new` template. |

---

## 3. Target Architecture

### 3.1 Decouple MCP Tools from Skills
- An assistant version can link **tools directly** (e.g., `AssistantVersions.Tools`: `[{ toolId }]`), independently of `AssistantVersions.Skills`.
- If an assistant has any linked tool (directly *or* via a served skill), it runs `AgentAnswerStrategy`; otherwise it runs the standard RAG path.
- **Skills** become an optional, additive layer for reusable municipal instructions and reference files — delivered when assistants actually outgrow their system prompts, rather than blocking basic tool calling.

### 3.2 Trust Tiers Instead of Uniform Ceremony
Add a `TrustTier` (`internal` | `managed` | `external`) to `config."ToolServers"` (replacing the rigid `hosted`-only rule in P2):

| Trust Tier | Examples | Approval | Drift & Pinning | Network / Egress |
|---|---|---|---|---|
| **`internal`** | Digest-pinned municipal containers in Källa's own Compose/K8s stack (`kalla-mcp-kommun`) | Single `rag-platform-admin` toggle (Git PR + image digest *is* the change review) | Optional hash recording; verify-on-connect logs changes without breaking planned rollouts | Internal `mcp` network |
| **`managed`** | Department LAN MCP servers, vetted EU SaaS MCP servers | Platform admin approval of discovered definitions | Definition hash pinning + verify-on-connect (bounded max age) + drift disable on unexpected change + instant repin hook for planned rollouts | Host allowlist + residency check (`OnPrem` / `Eu`) |
| **`external`** *(later)* | Untrusted / open-world third-party servers | Four-eyes (`platform-admin` + `system-owner`) | Strict pinning + drift disable + `LethalTrifecta` hard refusal | Dedicated `kalla-tools` egress proxy |

All tiers still enforce:
- `ReadOnlyHint = true && DestructiveHint != true` (until write tools with user confirmation are enabled).
- Clearance & result-classification checks against the run's effective level.
- Argument schema validation (2020-12, 50 ms regex timeout), size caps, timeouts, bulkhead, `<tool_result>` framing, and `audit."ToolCallEvents"`.

### 3.3 Generic, Flexible Auth Model

#### Outbound (`Kalla.Tools` → MCP Servers)
`IToolCredentialResolver` supports four modes behind one interface; secrets are **never** stored in Postgres (referenced only by `secretRef`, resolved from mounted secret files / environment / Key Vault):

1. **`none`** — For `internal` read-only containers isolated on the internal `mcp` Docker network where network policy is the boundary.
2. **`static-header`** — API key or static Bearer token (`{ "header": "Authorization", "prefix": "Bearer ", "secretRef": "mcp-kommun-key" }` or `x-api-key`). Immediately unlocks department APIs, internal wrappers, and EU SaaS MCP servers.
3. **`client-credentials`** — OIDC `client_credentials` (Keycloak client secret or Entra `private_key_jwt` certificate) with per-scope token caching (refresh 5 min before expiry, single-flight per scope).
4. **`obo`** *(P3)* — Entra On-Behalf-Of user delegation when per-user tools and `kalla-tools` arrive.

#### Inbound (External MCP Clients → `Kalla.Api /mcp`)
Feed both authentication paths into the **exact same** `RagPrincipal`, `IAccessPolicy`, collection audiences, rate limits, and classification ceiling (`public` default, raisable to `internal`, never `sensitive`):

1. **Källa `ClientKey` (`Authorization: Bearer <key>` or `x-api-key`):**
   - Uses Källa's existing `config."Clients"` + `ClientKeys` machinery (`Kind = mcp-client`).
   - Works out of the box with **every** MCP client (Claude Desktop, Cursor, VS Code, Copilot Studio, custom agents, automation tools) with zero OAuth/DCR friction.
   - Supports instant key rotation, revocation, per-client collection scoping, and audit attribution.
2. **OAuth 2.1 + RFC 9728 (`/.well-known/oauth-protected-resource/mcp`):**
   - Uses `McpAuthenticationHandler` as the challenge scheme alongside Källa's JWT Bearer handler (verified on SDK 2.4.0 in B-84).
   - Supports interactive user-delegated clients on Keycloak and Entra, with `Mcp.Use` scope and pre-registered `azp` allowlist (and later Client ID Metadata Documents once clients/Entra support them).

#### Rate Limiting Clarity on `/mcp`
Separate two layers instead of conflating them:
- **Transport layer (HTTP 429 + `Retry-After`):** Coarse per-client/IP flood protection on `POST /mcp` (so `initialize`, `ping`, and `tools/list` are never starved by tool-call quotas).
- **Tool layer (`CallToolFilter` → MCP `isError`):** Per-user/client tool-call quota (`Mcp:CallsPerMinutePerUser`, default 60/min) applied only to `tools/call`.

### 3.4 Shared Hosting & Testing Packages (`Kalla.Mcp.Hosting` & `Kalla.Mcp.Testing`)
Before creating `templates/mcp-server/` (B-99), extract reusable server plumbing out of `src/Kalla.Mcp.Kommun/` into two small internal packages:

- **`Kalla.Mcp.Hosting`:**
  - `AddKallaMcpServer(...)` (stateless Streamable HTTP, body size cap, security headers, health/version endpoints).
  - Pluggable inbound auth: supports both `client-credentials` JWT (`ToolsInvokeHandler`) and `static-header` / `none` for internal servers.
  - `ToolCallGuard`: 2020-12 input validation (single-pass `Utf8JsonWriter` instead of triple JSON round-trip), structured logging of unexpected exceptions before returning Swedish error text, and 64 KiB response size cap.
  - `ToolResults`: clean helper using `McpJsonUtilities.DefaultOptions` with optional human-readable Swedish summary text (avoiding raw JSON duplication when not needed).
- **`Kalla.Mcp.Testing`:**
  - Reusable contract, auth, golden-file, and convention test helpers calling `Kalla.Domain.Tools.ToolDefinitionHash` directly (eliminating the duplicate canonicaliser in `ContractTests.cs`).

`Kalla.Mcp.Kommun` and `templates/mcp-server/` then become tiny, domain-focused projects that stay up to date via a single package reference.

---

## 4. Specific Fixes to Apply to Existing Code & Design

Before building the remaining Wave 3 items, fix these concrete issues found in the current code and docs:

1. **Harden `LethalTrifecta.TakesFreeText` (`src/Kalla.Domain/Tools/LethalTrifecta.cs`):**
   - Currently `Children()` only checks `additionalProperties` when it is a JSON `Object`, ignoring `"additionalProperties": true` and omitted `additionalProperties` (which defaults to `true` in JSON Schema 2020-12). Fail closed on any object schema without `"additionalProperties": false`, and traverse `patternProperties`, `prefixItems`, and local `#/$defs/...` references.
   - Update `Kalla.Mcp.Kommun` (and `Kalla.Mcp.Hosting`) schema generation to emit `"additionalProperties": false` and non-null array items (`string[]` without `"null"` in `items.type`).
2. **Fix Drift & Pool Verification Timing (`plans/tools/design.md` §4.3–§4.4):**
   - Add a max verification age (`Tools:VerifyInterval`, e.g. 5 min) to `McpClientPool` so active clients still re-verify definitions.
   - Wake the leader immediately (or expose `POST /api/tool-servers/{id}/reconcile`) when a pre-registered definition is observed so planned rollouts repin in seconds rather than waiting up to 15 minutes.
3. **Fix `ToolCallGuard` in `Kalla.Mcp.Kommun` (`src/Kalla.Mcp.Kommun/Tools/ToolCallGuard.cs`):**
   - Log unexpected tool exceptions (without arguments) before returning `"Verktyget kunde inte svara."`.
   - Replace the triple JSON parse/serialise in `IsValid` with a single `Utf8JsonWriter` pass.
4. **Clean up minor doc contradictions:**
   - `plans/tools/design.md` §6.6: authorise non-`load_skill` calls *before* applying `load_skill` (matching §3.8: new tools appear on the next step).
   - `plans/knowledge-api/design.md` §14: align with SDK 2.4.0, `public`/`internal` ceiling, and `ResourceLinkBlock` output.

---

## 5. Lean 5-Phase Implementation Plan

This replaces the 12 remaining Wave 3 PRs with **5 focused, independently valuable phases** (building directly on the completed B-84, B-85, B-86, and B-93):

### Phase 1 — Lean Tool Hub (`Kalla.Tools`)
- `ToolRegistrySnapshot`, `McpClientPool` (Streamable HTTP, max verify age + idle close, reconnect on 404/transport close).
- `IToolCredentialResolver` with `none`, `static-header`, and `client-credentials` (Keycloak secret / Entra cert).
- `InProcessToolHub.CallAsync`: policy re-check, 2020-12 argument validation (50 ms regex timeout), `ServerBulkhead` + circuit breaker, rate limits (`IRateLimitStore`), `<tool_result>` normaliser + tag neutraliser, `ToolCallAuditWriter`, metrics/traces.
- `FakeMcpServer` in `Kalla.TestKit`.
- **Outcome:** `kalla-api` and `kalla-admin` can securely call `kalla-mcp-kommun` or any Streamable HTTP MCP server.

### Phase 2 — Direct Tools on Assistants + Agent Loop
- Allow assistants to link approved MCP tools directly (`AssistantVersions.Tools`), no Skill required.
- `AgentAnswerStrategy` in `Kalla.Answering`: prefetch `search_knowledge`, locked Swedish agent frame, built-ins (`search_knowledge`, `current_date`), `ToolCallStreamParser`, limits (calls / wall-clock / cost estimate), parallel calls, hold-back + Open WebUI `status` events, `chat."ToolCalls"` storage.
- FakeGateway scripted tool-call modes + deterministic prompt-injection suite.
- **Outcome:** End-to-end tool-calling assistants working in Open WebUI and the admin test panel.

### Phase 3 — Inbound `/mcp` Server with Dual Auth
- `Kalla.Api` role `mcp`: stateless `MapMcp("/mcp")` exposing `search_knowledge` (with `coverage`, `<source>` blocks, `structuredContent`, 1-hour client-bound download grants) and `list_collections`.
- Dual auth: existing `ClientKey` (`Bearer` / `x-api-key`) **and** OAuth 2.1 + RFC 9728 (`McpAuthenticationHandler` + JWT Bearer + `Mcp.Use` scope + pre-registered `azp`).
- Two-layer rate limiting (coarse HTTP 429 + per-tool `CallToolFilter` quota).
- Verify with real MCP clients (Cursor / VS Code / Claude Desktop) using both `ClientKey` and Keycloak OAuth.
- **Outcome:** External and internal MCP clients can query Källa's knowledge bases on day 1.

### Phase 4 — Admin UI + `Kalla.Mcp.Hosting` Package
- Admin API + UI for Tool Servers: register server (URL, trust tier, auth mode + secret ref, clearance, result level, residency), test connection, discover & enable/disable read-only tools, grant to departments, inspect tool call metrics/audit.
- Assistant editor: simple "Tools" section to attach/detach granted tools and configure agent limits; test panel displays tool calls.
- Extract `Kalla.Mcp.Hosting` and `Kalla.Mcp.Testing` from `Kalla.Mcp.Kommun`, and build the thin `templates/mcp-server/` template on top of them.
- **Outcome:** Self-service onboarding of new MCP servers and clean, maintainable municipal server development.

### Phase 5 — Enterprise Extensions (only when real use cases trigger them)
- **Skills (`SKILL.md`, static → progressive `load_skill`, `read_skill_file`, `SkillGateRunner`):** add when assistants actually accumulate reusable multi-page domain instructions across teams.
- **External / Untrusted Server Governance:** enable `external` trust tier with four-eyes approval, golden-file pre-registration, and drift monitor when onboarding third-party MCP servers.
- **Per-User & Write Tools (P3):** introduce separate `kalla-tools` service, Entra OBO (`AuthMode = obo`), and interactive user confirmation for write tools.

---

## 6. Preserved Security & Compliance Invariants

Even with the simplified rollout, **zero core security guarantees are relaxed**:
- **Residency & Classification:** Every tool server declares `Clearance`, `ResultClassification`, and `Residency`; `CK_ToolServers_Clearance` and runtime `ToolPolicy` enforce them on every call.
- **Read-Only Default:** Write tools remain disabled at startup (`Tools:AllowWrite = false`) and blocked by annotation checks (`ReadOnlyHint = true && DestructiveHint != true`).
- **Prompt-Injection Defence:** Reserved tags neutralised in all tool results and descriptions; `<tool_result trust="...">` framing; `AnswerFilter` strips foreign links/images.
- **No Secrets in Postgres or Telemetry:** All credentials live in secret files/Key Vault (`secretRef`); arguments and results never appear in logs, traces, metrics, or `audit."ToolCallEvents"` (HMAC only).
- **Inbound Ceiling:** `/mcp` clients default to `public`, raisable to `internal`, never `sensitive`.
