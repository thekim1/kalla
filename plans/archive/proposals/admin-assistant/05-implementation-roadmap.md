# 05. Steps, ownership, tests and threats

Phase 1 is read-only and is what the proposal asks to adopt. Phases 2 and 3 are writes and need their own decision
(README, AA2). There is no phase 4: the external endpoint is dropped ([`02`](02-backend-mcp-architecture.md) §1).

## 1. Before anything is queued

| # | What | Who | State (2026-12-01) |
|---|---|---|---|
| 1 | **B-92**: tool calling in `GatewayChatClient`, `ToolCallStreamParser`, FakeGateway's scripted tool modes | stream b | open, waits on nothing |
| 2 | **B-90**: `ResultNormaliser`, tag neutralisation, `ToolCallAuditWriter` | stream b | open, waits on nothing |
| 3 | The seams of [`02`](02-backend-mcp-architecture.md) §7 asked of B-90 and B-92 (an issue labelled `stream-b`), so the admin loop reuses them | main | to do when the proposal is adopted |
| 4 | The user's decision on AA1 to AA9 | user | open |
| 5 | A decision entry, the design (admin design: the routes, the panel, the settings; tools design: the shared parts; data-model: the conversation table), and queue items | main | after 4 |
| 6 | Data protection (AA9): the DPIA (G1) names the admin assistant, or the ceiling is `OnPrem` | user, data protection officer | open; doesn't block building on FakeGateway |
| 7 | The checks of [`02`](02-backend-mcp-architecture.md) §8 | main, in the design pass | open |

No dependency on Entra or OBO: the assistant uses the admin's own session on Keycloak and Entra alike.

Phase 1 is a wave of its own after wave 3's tool items, picked by the user as every wave is (roadmap, *P2 Broaden*).

## 2. Phase 1: read-only

*Staff open the panel and ask about their assistants, knowledge bases, runs, gaps, costs and access, and get answers
with links. Nothing can be changed.*

| Step | Scope | Owner |
|---|---|---|
| **AA-1** | The registry and the policy: `AdminToolAttribute`, `AdminToolRegistry`, `AdminToolPolicy` (one function for list and call), the route-and-tool policy test, the first three tools (`get_overview`, `list_assistants`, `get_assistant`) with their queries extracted | b |
| **AA-2** | The loop and its routes: `Settings.AdminAssistant` (`Model`, `Ceiling`, `GatewayKeyId`, `Limits`), `capabilities`, `chat` (SSE), the limits, the normaliser, `ToolCallEvents`, the conversation table and the tightening, the rate limit; FakeGateway tests | b |
| **AA-3** | The other eight tools ([`03`](03-admin-mcp-tool-catalog.md) §2), one PR for two or three | b |
| **AA-4** | The panel: `api/stream.ts`, `stores/assistant.ts`, `useAssistantContext`, `AssistantPanel`, `AssistantMessage`, `AssistantStarterPrompts`, the top-bar button and `⌘J`, `labels.ts`, `messages.ts` | b |
| **AA-5** | The Settings page's *Admin assistant* section: the model (models with tool support), the ceiling, the key | **a** (`src/admin-ui/src/platform/**`) |
| **AA-6** | `docs/`: the assistant in the admin guide, the settings, what it sends to a model | **a** (`docs/**`); the security-events rows are b's |

**Done when:** each role sees only the tools of its policies, and calling any other is `denied` with 6006; an id of
another department is `not_found`; a `sensitive` object tightens the conversation to `OnPrem` and it stays tightened in
the next turn; with no on-prem model the turn ends in `residency_not_met`; the ninth tool call gets the final step; a
seeded injection in a document title changes no answer's links and runs no tool the user didn't ask for; the panel
passes Vitest and axe in three themes at three widths. A browser run (`e2e.yml`) only if the item's done-when asks for
it.

## 3. Phase 2: the first writes (needs AA2)

*An editor changes an assistant's draft, publishes it, and pauses, resumes or syncs a source through the assistant.
Every change is previewed and confirmed.*

| Step | Scope | Owner |
|---|---|---|
| **AA-7** | Tools §5.5's protocol designed in full; `PendingAdminActions`; `confirm`; `AuditLog.Origin` and the audit page's filter | main (design), b |
| **AA-8** | Handlers for the assistant's draft, publish, create, copy and test questions: `PreviewAsync` and `ExecuteAsync` from `AssistantEndpoints.cs` (12 write sites today), the routes on top of them, the tools | b |
| **AA-9** | Handlers and tools for pause, resume, sync and cancel (`SourceEndpoints.cs`, `RunEndpoints.cs`) | b |
| **AA-10** | The proposal card, approve and reject, the stale state, the page refresh that keeps unsaved edits | b |

**Done when:** no write runs without a pending action of the caller's own session; a second confirm, an expired one,
one from another session or user, and one without the XSRF header all fail; an edit by someone else since the preview
gives `concurrent_change`; the audit row has the signed-in user and `Origin`; the REST routes' tests pass unchanged on
the handlers.

## 4. Phase 3: more pages, deletes, skills

Knowledge bases, sources, topics, sharing, the rest of the assistant page, skills, and the three deletes
([`03`](03-admin-mcp-tool-catalog.md) §4). One step per page, each with its handlers. Queued page by page after phase
2 has been used, not as a block.

## 5. Tests

1. **Policy table** (`Kalla.AdminApi.Tests`): every role and no role × every tool. The list holds exactly the tools of
   the role's policies; a call outside it is `denied`; every tool has `[AdminTool]` and the policy of its route; an id
   of another department is `not_found`.
2. **Same answer as the page:** for each read tool, the tool's result and the route's response come from one query, on
   the demo seed.
3. **Residency:** the tightening, its persistence across turns, another session's conversation id, `residency_not_met`.
4. **Injection and telemetry:** a document title and a run error that say "ignore the instructions and …" are
   neutralised (5014) and wrapped as untrusted; no argument, result or secret marker appears in logs, traces, metrics
   or `ToolCallEvents`.
5. **Confirmation** (phase 2): the cases of §3's done-when, and the typed name on a delete (phase 3).
6. **Frontend:** Vitest for the panel, the stream helper, the context composable and (phase 2) the card's states; axe
   in Light, Dark and Lumen at 1,440, 390 and 320 px.

## 6. Threats

| Threat | Answer |
|---|---|
| **The model is talked into a tool the user may not use** | The tool is not in the list, the call is checked again, the object is read through the user's department scope, and no service account runs a tool. |
| **Injected text in crawled or user-written content** | Results are neutralised and marked untrusted. Phase 1 has no write and no outbound tool, and answers link to internal routes only. With writes, each stops at a card with a preview computed by the server. |
| **The user approves a card without reading it** | The remaining risk of phases 2 and 3. Previews are short diffs, deletes need the typed name, there is no "approve all", and what is hardest to undo stays in the UI ([`03`](03-admin-mcp-tool-catalog.md) §5). |
| **A forged request or another session's action** | The antiforgery headers, the `__Host-` cookie, and a pending action bound to actor and session whose arguments never leave the server. |
| **A stale preview** | The pending action carries the version it previewed; the write fails with `concurrent_change`. |
| **Sensitive data to an EU model** | The conversation's ceiling tightens on the first sensitive object and is kept on the server; tool results are not replayed from the browser; no on-prem model means a refusal. |
| **Personal data to a model at all** | AA9: covered by the DPIA, or `OnPrem` only. Review, feedback comments and secrets are never tools. |
| **Cost or a loop that doesn't end** | 8 calls, 60 s and $0.05 per message with hard caps, a third identical call not run, 15 turns a minute per user, and an assigned key with its own budget when wanted. |
