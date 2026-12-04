# Admin assistant: a proposal

> **Status:** **phase 1 decided 2026-12-01** (user; `archive/decisions-log.md`). **Adopted:** the read-only assistant
> acting as the signed-in user, with an in-process tool registry in `Kalla.AdminApi` (AA1), its own model setting and
> optional assigned key (AA3), the ceiling that tightens to `OnPrem` for the rest of a conversation (AA4), no stored
> transcripts (AA5), the docked panel (AA6) and no MCP endpoint for the admin (AA7): Decisions "Admin assistant",
> `admin/design.md` §18, `tools/design.md` §17, queued as B-108 to B-111 and A-57, A-58. **Changed on the way in:**
> the ceiling has no default and the assistant is off until a platform admin sets the model and the ceiling (AA9; not
> a default of `Eu`); a read tool leaves its route's trace and no `ToolCallEvents` row; the cost tool is two tools, so
> phase 1 has twelve; tools take ids, not slugs; `list_runs` is per source, as its route; no keyboard shortcut of its
> own (Ctrl J is the browser's downloads); the rate limit is a constant, not a deployment value. **Writes decided
> 2026-12-02** (user): the assistant proposes and the user confirms, as file 06 describes it, with the audit origin
> column (AA2, AA8); admin §18.11 to §18.15. The write parts of files 02 to 05 are replaced by 06. This folder is
> history: the decisions and the designs bind, file 07 included (Decisions "Handbook", admin §19).

Written 2026-12-01 against `main` (`9df59349`, wave 3 in progress) and revised the same day after a review (the
changes are listed under *What the review changed*).

**Goal:** a chat assistant inside the admin UI (`kalla-admin`, `admin-ui`) that lets signed-in staff inspect the
platform and diagnose problems in plain language. It acts **as the signed-in user**: the same policies, the same
department scope, the same audit trail as the pages beside it. Changing configuration through the assistant is a later
step that needs its own decision.

## Scope

| Step | What | Fits today's decisions? |
|---|---|---|
| **Phase 1** | Read-only: eleven read tools, the agent loop, the docked panel | Yes |
| **Phase 2** | Writes with a preview and the user's confirmation, on a first set of pages | **No**: Decisions "Tools and MCP" and the roadmap place write tools with confirmation in P3. Needs the user's decision to bring them forward for the admin. |
| **Phase 3** | Deletes, and skills | As phase 2 |

The proposal asks for a decision on phase 1 only. Phases 2 and 3 are described so that phase 1 doesn't block them, and
are decided after phase 1 has been used.

**Not proposed:** an MCP endpoint for the admin (`/mcp/admin`), and an MCP layer inside `Kalla.AdminApi`. The
assistant's tools are a plain in-process registry ([`02`](02-backend-mcp-architecture.md) §1).

## What has to exist first

1. **B-92** (the agent loop, part 1): tool calling in `GatewayChatClient` and `ToolCallStreamParser`. Neither exists
   in `src/` today.
2. **B-90** (the tool hub, part 2): `ResultNormaliser`, tag neutralisation and `ToolCallAuditWriter`. The assistant's
   defence against injected text rests on them.
3. **The user's decision** on AA1 to AA9 below, then a decision entry, a design section (admin design, tools design)
   and queue items, written by the main session. Streams build from those, not from this folder.
4. **Data protection** (AA9): read tools send staff names, crawled text and usage figures to a model. The DPIA (G1)
   covers it, or the assistant runs at `OnPrem` only until it does.

## Documents

| File | What it covers |
|---|---|
| [`01-current-mcp-analysis.md`](01-current-mcp-analysis.md) | What is built and designed today, and the gaps for an admin assistant |
| [`02-backend-mcp-architecture.md`](02-backend-mcp-architecture.md) | Backend: the tool registry, acting as the user, the agent loop and its stream, residency, cost, audit; writes with confirmation (later) |
| [`03-admin-mcp-tool-catalog.md`](03-admin-mcp-tool-catalog.md) | The tools: phase 1's eleven, later reads, later writes, and what stays in the UI only |
| [`04-assistant-ui-design.md`](04-assistant-ui-design.md) | The panel in `admin-ui`: placement, page context, streaming, proposal cards (later), accessibility |
| [`05-implementation-roadmap.md`](05-implementation-roadmap.md) | Prerequisites, the steps per phase, ownership, tests, threat model |
| [`06-writes-as-the-signed-in-user.md`](06-writes-as-the-signed-in-user.md) | **Adopted 2026-12-02** (admin §18.11 to §18.15; its status line says where the design left it): writes through the assistant as the signed-in user, written against what is built: the confirmation protocol, the first five write tools, the proposal card, the audit origin, queue items, and what the user decides |
| [`07-the-handbook-as-a-knowledge-base.md`](07-the-handbook-as-a-knowledge-base.md) | **Adopted 2026-12-02** (admin §19; its status line says where the design left it): the assistant as a knowledge base about the platform: a handbook shipped with the release and ingested by Källa itself, a thirteenth read tool, Help in the admin UI, and how the handbook is written, generated and checked |

The file names keep "mcp" from the first draft; the content no longer proposes MCP for the admin.

## Architecture at a glance (phase 1)

```mermaid
flowchart LR
    User["Signed-in admin user<br/>(browser, BFF cookie + XSRF)"]
    UI["Admin UI<br/>(docked assistant panel)"]
    ChatEP["kalla-admin<br/>POST /api/admin-assistant/chat (SSE)"]
    Loop["AdminAgentLoop"]
    Fors["Fors<br/>(tool calling, ceiling Eu or OnPrem)"]
    Reg["Admin tool registry<br/>(one policy check for list and call)"]
    Q["The admin API's own queries<br/>(AdminContext, department scope)"]
    DB[("ragdb")]

    User --> UI
    UI <-->|"SSE + XSRF"| ChatEP
    ChatEP --> Loop
    Loop <-->|"chat completions with<br/>the user's visible tools"| Fors
    Loop <-->|"in process, HttpContext.User"| Reg
    Reg --> Q
    Q --> DB
```

## Decisions to settle

| # | Question | Recommended | Detail |
|---|---|---|---|
| **AA1** | Where do the admin tools live? | In `Kalla.AdminApi`, as an in-process registry. No new container, no database role, no MCP layer, no external endpoint. | [`02`](02-backend-mcp-architecture.md) §1 |
| **AA2** | Writes through the assistant? | Not in phase 1. When adopted: always a preview and the user's confirmation, with the one confirmation protocol of tools §5.5; deletes one at a time with the typed name. Needs Decisions "Tools and MCP" changed. | [`02`](02-backend-mcp-architecture.md) §6 |
| **AA3** | Which model and gateway key? | `Settings.AdminAssistant.Model` (a model with tool support); the assistant is hidden until it is set. `kalla-admin`'s credential key, or an assigned key in `Settings.AdminAssistant.GatewayKeyId` for a budget of its own. | [`02`](02-backend-mcp-architecture.md) §5 |
| **AA4** | Which residency ceiling? | `Eu`. It tightens to `OnPrem` when the conversation touches a `sensitive` object, and stays tightened for the rest of the conversation. | [`02`](02-backend-mcp-architecture.md) §5 |
| **AA5** | Are transcripts stored? | No. They live in the browser's memory until sign-out or a reload. The server keeps one row per conversation with its ceiling, no content. | [`04`](04-assistant-ui-design.md) §6 |
| **AA6** | How does it appear in the admin UI? | A docked panel on the right (`⌘J`, a top-bar button) that stays open across pages and gets the current page as context; a drawer below 1,280 px. | [`04`](04-assistant-ui-design.md) §1 |
| **AA7** | Reachable by external MCP clients? | **No.** The control plane is not offered over MCP; Decisions "Tools and MCP" caps an MCP client at `internal`. | [`02`](02-backend-mcp-architecture.md) §1 |
| **AA8** | How are the assistant's changes marked in the audit log? | (With writes.) The signed-in user is the `Actor`, never a bot user; a new column `AuditLog.Origin` holds `admin-assistant`. | [`02`](02-backend-mcp-architecture.md) §5 |
| **AA9** | Data protection | The DPIA (G1) names the admin assistant, or `Settings.AdminAssistant.Ceiling` is `OnPrem` until it does. | [`05`](05-implementation-roadmap.md) §1 |

## What the review changed (2026-12-01)

Corrections against the code:

- **AA4** named the ceiling `Internal`. That is a classification; residency is `OnPrem`, `Eu` or `External`
  (`Kalla.Domain/Residency.cs`). The ceiling is `Eu`.
- **`AdminContext.CanWrite` doesn't exist**, and owner-team edit scoping (`DepartmentSettings.EditOwnerTeamOnly`) is
  not built (the roadmap has it waiting on gateway release 2). The tools get whatever scoping the admin API has.
- **`AuditLogEntry` has no origin field.** AA8 adds a column; `Reason` stays the admin's own reason.
- **Limits:** the draft had 10 tool calls and no cost limit. They now follow Decisions "Tools and MCP": 8 calls, 60 s,
  $0.05 per user message.
- **The handler refactor was understated:** 34 endpoint files, about 13,000 lines, about 70 write sites in 20 files.
  Phase 1 no longer needs it.

Changes to the design:

- **No MCP layer in the admin** for the in-UI assistant, and **no `/mcp/admin`** (was phase 4).
- **Phase 1 is eleven read tools**, down from about thirty.
- **The tightened ceiling stays with the conversation**, kept on the server, and tool results are never sent back by
  the browser. The draft tightened per turn while the browser resent the whole history.
- **No `sessionStorage`** for the transcript.
- **One confirmation protocol**, shared with tools §5.5; no HMAC token (the server executes the arguments it stored).
- **Pending actions in Postgres** from the start (Kubernetes runs two admin replicas).
- **No "Approve all".** A plan's steps are previewed and approved one at a time, each with its own five minutes.
- **More stays in the UI only:** platform settings, tool approvals, personal-data flags, department moves, deletion
  holds.
- **Tools that spend model budget** (`test_assistant`, `test_retrieval`) are later reads and count against the turn's
  cost limit.
