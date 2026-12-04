# 02. Backend: the tool registry and the agent loop

The backend of the admin assistant, inside `Kalla.AdminApi`. §1 to §5 are phase 1 (read-only). §6 is the write
protocol of phases 2 and 3, which needs its own decision (README, AA2). §7 lists what is shared with the chat path.

## 1. Hosting (AA1, AA7)

The admin tools live **inside `Kalla.AdminApi`** (the `kalla-admin` container):

- **Database roles stay as they are** ([`../../platform/data-model.md`](../../../platform/data-model.md) §1.2):
  `kalla_admin` is the only role that writes `config.*`; `kalla_api` reads it.
- **One place for sign-in and rules:** `Kalla.AdminApi` has `AdminAuthentication` (BFF cookie, OIDC claims),
  `AdminContext` (config version lock, `Departments()`, `ExpectVersion`, outbox, audit entry), `PermissionMatrix` and
  `ConfigRules`.
- **No token hop:** the agent loop calls a tool in the request's own scope, with `HttpContext.User`. Nothing is minted
  or forwarded.
- **No new container** (Decisions "Pilot containers").

### A plain registry, not MCP

The tools are C# methods in a registry (`AdminToolRegistry`), each with a name, a description, a JSON Schema for its
arguments and an `[AdminTool]` attribute (§2). The loop turns the visible ones into the `tools` array of the chat
request and dispatches calls by name.

The first draft hosted an MCP server in the process and called it through MCP request filters. That adds a protocol
between two classes of one process and buys nothing: MCP's value is a network boundary and foreign clients, and the
assistant has neither. The same policy function serves the list and the call, as tools §5.2 does for the chat path.

**No external endpoint.** The admin's tools are not served over MCP (`/mcp/admin` in the first draft). An MCP client's
ceiling is `public`, raisable to `internal`, never `sensitive` (Decisions "Tools and MCP"), and the control plane
reaches every level. If external agents should ever administer Källa, that is a proposal of its own.

## 2. Acting as the signed-in user

Every request is authenticated by the existing cookie (`__Host-kalla-admin`) and passes `AdminAntiforgeryMiddleware`
(`X-XSRF-TOKEN`, `X-Requested-With`). No service account runs an admin tool.

```csharp
[AttributeUsage(AttributeTargets.Method)]
public sealed class AdminToolAttribute(string policy, AdminToolRisk risk) : Attribute
{
    public string Policy { get; } = policy;      // an AdminPolicies name: Read, Edit, Manage, Admin, …
    public AdminToolRisk Risk { get; } = risk;   // Read in phase 1; Write, Delete with §6
}
```

Three checks:

1. **Listing.** Before each model call, `AdminToolPolicy.Visible(user)` keeps the tools whose policy the user holds
   (`IAuthorizationService` over `PermissionMatrix`, as the REST routes). The model never sees a tool the user cannot
   use. The list is sorted by name, ordinally, for a stable prompt cache (tools §5.2).
2. **Calling.** When the model asks for a tool, the same function runs again before the handler. An unknown or
   disallowed name gets the fixed result `denied` and security event 6006 (through the existing throttle), and nothing
   runs.
3. **The object.** Every handler reads through `AdminContext`: `admin.Departments()` filters department-owned objects,
   and an object outside the user's departments is `not_found`, never "forbidden".

Each tool takes **the policy of the REST route it mirrors**. A test lists every tool with its route and fails when the
two policies differ, and when a registered method has no `[AdminTool]`.

**Not built yet, so not promised:** owner-team edit scoping (`DepartmentSettings.EditOwnerTeamOnly`). When the admin
API gets it, the tools get it with the handlers they share.

## 3. Phase 1 calls the admin API's own queries

A read tool must return what the page returns. Today most `*Endpoints.cs` files hold their query inside the route
lambda. For phase 1's eleven tools ([`03`](03-admin-mcp-tool-catalog.md) §2), the query of each mirrored route moves
into a method that the route and the tool both call. That is eleven small extractions, each in the PR that adds its
tool, with the route's existing tests as the guard.

Nothing else is refactored in phase 1. The write side (34 endpoint files, about 13,000 lines, about 70 write sites in
20 files) is touched only with §6, and then only for the pages a phase covers.

**Tool results are shaped for a model:** compact JSON, at most 20 rows by default (50 at most) with a total, and for
every object `{ id, slug, name, route }`, where `route` is the admin UI's path so the panel can link to it.

## 4. The agent loop and its stream

### Routes

Under `/api/admin-assistant`, policy `Read`, with the antiforgery middleware and a rate limit of 15 turns a minute per
user (`AdminAssistant:TurnsPerMinute`):

| Route | Purpose |
|---|---|
| `GET /api/admin-assistant/capabilities` | Whether the assistant is on (a model is set), the user's visible tools by name, the model and the ceiling |
| `POST /api/admin-assistant/chat` | `{ conversationId, messages[], pageContext? }` → one turn as `text/event-stream` |

`messages[]` holds **user and assistant text only**. Tool calls and tool results live within one turn on the server
and are never sent to the browser in full or accepted back from it: a later turn starts from the text of the earlier
ones. This keeps tool output from being replayed at a looser ceiling (§5) and keeps the browser from forging a tool
result.

`pageContext` is ids and a route name. The server loads the object through `AdminContext` under the user's rights.

### Events

| Event | Payload | In the panel |
|---|---|---|
| `status` | `{ step, description, done }` | One activity line, updated in place |
| `tool_read` | `{ callId, tool, summary, links[] }` | A disclosure with links to the objects read |
| `delta` | `{ text }` | Appended to the answer |
| `done` | `{ turnId, outcome, model, residency, inputTokens, outputTokens, costUsd, costEstimated }` | Ends the message; the caption with model, residency and cost |
| `error` | `{ code, message }` | An inline error (budget, gateway down, session ended, `residency_not_met`) |

Phase 2 adds `confirmation_required` and `action_executed` (§6).

### Limits

The limits of Decisions "Tools and MCP", with the admin's own settings so they can move apart later:

| Limit per user message | Default | Hard cap |
|---|---|---|
| Tool calls | 8 | 20 |
| Wall clock until the final answer starts | 60 s | 120 s |
| Estimated model cost | $0.05 | $0.25 |

`Settings.AdminAssistant.Limits`; at most four parallel calls in a step; a third identical call is not run; an unknown
price fails closed; the final step runs with `tool_choice: none` (tools §6.5, §6.10). The loop reuses B-92's parts
(§7), not a copy of them.

### Injected text

Read tools return crawled titles, URLs, run errors and document excerpts, all of which an outsider can write. Every
tool result goes through B-90's `ResultNormaliser`: NFC, control characters removed, 16,000 characters at most,
reserved tags neutralised (event 5014), wrapped as `<tool_result tool="…" trust="untrusted">`.

In phase 1 the worst an injection can do is make the assistant say something wrong or read something the user may read
anyway: there is no write tool, no outbound tool, and links in the answer are internal routes only
([`04`](04-assistant-ui-design.md) §3.3). With §6, every write still stops at a card the user reads.

## 5. Model, residency, cost and audit (AA3, AA4, AA8)

**Model.** `Settings.AdminAssistant.Model`, picked on the Settings page from the synced gateway models with tool
support. Unset: the button is hidden and `/api/admin-assistant/*` answers 404. A setting, so no new deployment
variable (Decisions "Deployment values across releases").

**Residency.**

- The ceiling is `Settings.AdminAssistant.Ceiling`: `Eu` by default, or `OnPrem`. Never `External`: instructions,
  department structure and knowledge-base metadata are internal.
- **Tightening.** When the page context or a tool result of a turn involves an object classified `sensitive`, the
  conversation's ceiling becomes `OnPrem` before the next model call, and **stays there**. The answer that follows may
  carry what the tool returned, and the browser sends that answer back in later turns.
- The conversation's ceiling is kept on the server: `config."AdminAssistantConversations"` (`Id`, `SessionId`,
  `Ceiling`, `ExpiresAt`), no content, removed with the session. A chat request for a conversation of another session
  is 404. A request with a conversation id the server doesn't know must hold exactly one user message, so an old
  transcript cannot be replayed into a fresh conversation at `Eu`; the panel's *New chat* is the only way back.
- When the model cannot be served at `OnPrem`, the turn ends with `residency_not_met` and a sentence that says why.
  Nothing sensitive goes to `Eu`.

**Cost.** Calls go through Fors with `x-fors-step: admin-assistant-{n}` and `x-fors-run-id: <turnId>`, on
`kalla-admin`'s credential key, or on the assigned key of `Settings.AdminAssistant.GatewayKeyId` when the platform
admin wants a budget and a rate limit of the assistant's own.

**Audit.**

- Every tool call writes a `ToolCallEvents` row through B-90's writer: metadata and `ArgumentsHmac`, never arguments
  or results.
- A read tool raises the same event as its route: `list_audit_log` (later) raises 6007 as `GET /api/audit` does.
- With writes (§6): the change is an ordinary `AuditLog` row with the signed-in user as `Actor`, and
  `Origin = "admin-assistant"` in a new nullable column. The audit page shows *via Assistant* and filters on it.
  `Reason` stays the reason the admin gave.

## 6. Writes with confirmation (phases 2 and 3; needs a decision)

Decisions "Tools and MCP" says tools are read-only first and write tools later always need the user's confirmation;
the roadmap places them in P3. Bringing them forward **for the admin assistant only** is the user's call (AA2). The
case for it: the admin already has the user's session, rights, validation and audit, so none of P3's other
prerequisites (OBO, `kalla-tools`, risk acceptance) apply.

### One protocol

Tools §5.5 outlines P3's confirmation for the chat path: the loop pauses with `ConfirmationRequired(callId, tool,
arguments as shown)`, the client confirms within 5 minutes, the idempotency key is `SHA-256(messageId ‖ callId)`. The
admin assistant uses **that protocol**, designed once in tools §5.5 and built first here.

### Tiers

| Tier | Behaviour |
|---|---|
| `Read` | Runs in the loop. |
| `Write` | Never runs in the loop. The handler's preview runs, a pending action is stored, the turn ends with `confirmation_required`. It runs on the user's click. |
| `Delete` | As `Write`, and the user types the object's name, as the admin's delete dialogs do (Decisions "Deleting knowledge bases, sources and assistants"). |

### The pending action

`config."PendingAdminActions"`: `Id`, `SessionId`, `Actor`, `Tool`, `Arguments` (as previewed), `ExpectedVersion`,
`IdempotencyKey`, `ExpiresAt` (5 minutes), `ConsumedAt`. In Postgres from the start: Kubernetes runs two admin
replicas (`deploy/kubernetes/base/admin.yaml`), so a memory cache would lose half the confirmations.

`POST /api/admin-assistant/confirm` takes `{ conversationId, actionId, decision, typedName?, note? }`:

- The action must belong to the caller's session and actor, be unexpired and unconsumed; otherwise 404. It is consumed
  in the same statement that reads it.
- **The server runs the arguments it stored.** The browser sends an id and a decision, never arguments, so there is
  nothing to tamper with and no token to sign.
- The policy is checked again, then the handler runs in `AdminContext.WriteAsync` with `ExpectVersion`. A change by
  someone else since the preview gives `concurrent_change` and the card offers a new preview.
- Approve and reject both end the action. The result is streamed with a short continuation from the model.

### Several steps

A request that needs three changes gets three cards in turn: step 2 is previewed after step 1 is applied, since its
preview depends on step 1's result. Each card has its own five minutes. There is no "approve all".

### The handlers

A write tool and its REST route must share one code path. For each page a phase covers, the route's lambda becomes a
handler with `PreviewAsync` (scope, `ConfigRules`, impact; no save) and `ExecuteAsync` (inside `WriteAsync`), and the
route calls it. Where an impact route already exists (`…/sources/{id}/impact`, `…/move/impact`), `PreviewAsync` is that
code. This is the large part of phase 2: it is sized per page in [`05`](05-implementation-roadmap.md) §3, and no page
is refactored before its tools are picked.

## 7. Shared with the chat path

1. **`Kalla.Answering` (B-92):** tool calling in `GatewayChatClient` and `ToolCallStreamParser` are written so that a
   second loop can use them: no dependency on `AssistantSnapshot` in the client or the parser. The limit and cost
   functions are B-85's `AgentLimits` and `CostEstimate`.
2. **`Kalla.Tools` (B-90):** `ResultNormaliser`, the tag neutraliser and `ToolCallAuditWriter` take plain inputs (a
   tool name, text, a subject), not a hub call.
3. **`FakeGateway`:** B-92's scripted tool modes drive the admin loop's tests.

Asking B-90 and B-92 for these seams now costs little; cutting them out afterwards is a refactor in stream b's paths.

## 8. To verify in the design pass

- `audit."ToolCallEvents"` takes a row for a tool that has no `Tools` row (the admin's built-ins).
- Fors passes `tools` for `kalla-admin`'s credential key, and an on-prem model with tool support exists for tightened
  conversations; otherwise every sensitive conversation ends in `residency_not_met`.
- How Fors attributes a credential key's cost, and whether the assistant's spend then shows on the Costs page.
- Which read routes raise 6007 today, so each mirrored tool raises the same.
