# 04. Admin Assistant UI & UX Design

> Revised 2026-12-01 after the review (README, *What the review changed*). Phase 1 is §1 to §3, §5 and §6 without the
> proposal card; §4 and the page refresh of §2 come with writes, which need their own decision (AA2).

This document designs the Admin Chat Assistant interface in `src/admin-ui/` so it feels native to Källa's calm, Nordic design system and strictly follows the eleven layout rules of [`../../admin/design.md`](../../../admin/design.md) §5.12 (`Decisions "Admin API and UI"`, `"Admin UI in English"`).

## 1. Placement & Layout (Decision AA6)

### Docked Right Side Panel (not a separate page)
An admin assistant is most useful **beside the work you are doing** — inspecting a failing crawl run, tightening an assistant's instructions, or reviewing content gaps. Navigating away to a dedicated `/chat` page breaks context and forces copy-pasting IDs.

- **Trigger in `AppShell.vue` top bar:** One calm button beside the existing Command Palette (`⌘K`) trigger, labelled *Assistant* with a sparkle/chat icon and shortcut hint `⌘J` (`Ctrl+J` on Windows/Linux). Hidden automatically when `GET /api/admin-assistant/capabilities` reports `enabled: false` (no model configured yet).
- **Desktop (`≥ 1,280 px`):** Docks as a resizable right-hand panel (`440 px` default, drag-resizable `360–600 px`, remembered in `localStorage`) sharing the viewport with `<main>`. Navigating between pages in the left sidebar or clicking links inside chat keeps the panel open and the conversation intact.
- **Tablet & Phone (`< 1,280 px`, down to `320 px`):** Opens as a full-height slide-over drawer (`UiDrawer` pattern, `100%` width on phones `< 640 px`) with 44 px minimum touch targets and zero horizontal scrolling (Rule 10).
- **No floating bubble:** Avoids overlapping Save bars (`SaveBar.vue`), pagination controls, or mobile bottom tabs (`AppShell.vue`).

```text
┌────────────┬───────────────────────────────────────┬───────────────────────────────┐
│  Sidebar   │  Top bar: [ Search ⌘K ]  [ Assistant ⌘J ]   Prod · 52 min left       │
│            ├───────────────────────────────────────┼───────────────────────────────┤
│  Home      │                                       │ Assistant   [Scope ▾] [+] [×] │
│            │  Support Assistant                    ├───────────────────────────────┤
│  Build     │  [Build] [Quality] [Versions] ...     │                               │
│  · KBs     │                                       │  You:                         │
│  · Assists │  Draft form + Test panel              │  Add the HR knowledge base    │
│            │  ...                                  │  and limit it to onboarding.  │
│  Follow-up │                                       │                               │
│  · Feedb.  │                                       │  ✓ Checked HR knowledge base  │
│  · Costs   │                                       │  ┌─────────────────────────┐  │
│  · Map     │                                       │  │ Proposed change · Write │  │
│            │                                       │  │ Update draft: Support   │  │
│            │                                       │  │ + Link: HR (onboarding) │  │
│            │                                       │  │ [Approve & apply] [Reject]│ │
│            │                                       │  └─────────────────────────┘  │
│            │                                       ├───────────────────────────────┤
│            │                                       │ [Context: Support (Build) ×]  │
│            │                                       │ Ask or describe a change…  [→]│
└────────────┴───────────────────────────────────────┴───────────────────────────────┘
```

## 2. Page-Context Awareness & Live Refresh

1. **Automatic, transparent page context:**
   - A lightweight composable (`useAssistantContext()`) watches Vue Router's `route` and derives `{ routeName, entityType, entityId, entityName, tab }` (e.g., `{ entityType: "assistant", entityId: "…", entityName: "Support", tab: "build" }`).
   - Shown above the composer as a removable grey chip: `Context: Support (Build) [×]`. The user always sees *what* page context is sent and can dismiss it for unrelated questions.
   - Only IDs and route metadata are sent — the backend fetches the actual entity through `AdminContext` under the user's permissions, so the browser can never spoof out-of-scope data.
2. **Reactive page refresh after approved writes (with writes, phase 2):**
   - A small Pinia event/version counter (`ui.entityUpdated(entityType, entityId)`) fires whenever an `action_executed` SSE event succeeds.
   - Views currently displaying that entity (or its parent list) automatically reload their data and show a subtle toast (*"Updated via Assistant"*), so the user immediately sees the change reflected in the page beside the panel without manually refreshing.
   - If the current page has unsaved form edits (`SaveBar` dirty), the view does **not** silently overwrite the user's unsaved inputs; instead it shows a non-destructive banner (*"Saved via Assistant — reload to see the latest version"*).

## 3. Conversation UX & Streaming States

Following Rule 8 (*Colour only for what needs attention; zeros and neutral states are grey*):

### 3.1 Panel header
- Title: *Assistant*
- **Capabilities popover (`Scope` chip):** Clicking shows a compact disclosure:
  - *"Acting as **Anna Andersson** (`rag-editor`, DoIT)"*
  - Phase 1: *Can read what you can read. Cannot change anything.* With writes: which kinds of change it may propose for this user, and that each needs confirmation.
  - Reinforces trust and immediately answers *"why can't the assistant delete this?"* without trial and error.
- **New chat (`+`)** button (clears ephemeral thread) and **Close (`×`)** button.

### 3.2 Empty state: role- & page-tailored starter prompts
Displayed when the thread is empty, filtered dynamically by `auth.can(...)` and current route (at most 4 concise chips):
- **On Home (any role):** *"What needs attention today?"*, *"Summarize recent activity in my department"*
- **On an Assistant (`Edit`):** *"Review these instructions for clarity"*, *"What does this assistant fail to answer?"*; with writes, *"Add a knowledge base to this draft"*; with the later read `diff_assistant_versions`, *"Compare the draft with the published version"*
- **On a Knowledge Base (`Edit` / `EditPipelines`):** *"Why did the last sync have failed documents?"*, *"Which sources are paused or failing?"*; with the later reads, *"Suggest topics from the crawled paths"*, *"Check our top downvoted documents"*
- **For `Manage` / `Admin`:** *"Show our department's costs this month"*, *"Why can't this person use the assistant?"*; with the later reads, *"Check tool servers for drift or pending approvals"*

### 3.3 Streaming messages & read-tool disclosures
- **Assistant text:** Streams token-by-token (`delta` events) rendered with a strict, safe Markdown subset (bold, italic, inline code, lists, tables, and **internal route links only**: an external URL is shown as plain text, never as a link or an image, and never raw HTML. This matches the CSP `default-src 'self'` and leaves injected text no way to send data out through the answer).
- **Activity indicator:** While `status` events arrive, a single calm line with a subtle spinner (`Checking assistants…`) updates in place; once done, it collapses into a compact grey disclosure (`Checked 2 items ▸`) that expands to show which read tools ran and clickable links to each inspected entity.
- **Turn footer:** Subtle `text-caption text-fg-3` line showing model, residency (`EU` / `On-prem`), and estimated cost — identical in tone to `AssistantTestPanel.vue`.
- **Tightened conversation:** once the conversation's ceiling is `OnPrem` ([`02`](02-backend-mcp-architecture.md) §5), a grey line under the header says *On-prem only for the rest of this chat (sensitive content)*; *New chat* starts over.

## 4. Action Proposal Cards (with writes, phases 2 and 3)

When the backend emits `confirmation_required`, the panel renders an inline **Action Proposal Card** using Källa's `bg-surface border border-border rounded-[12px] shadow-1` card tokens:

### 4.1 Single `Write` proposal card
- **Header:** Action title (e.g., *Update assistant draft: Support*) + neutral/accent `Write` badge + department label.
- **Diff / Preview body:**
  - Compact before → after rows (green `+` / muted `−` lines, reusing the visual language of `VersionDiffView.vue`).
  - For prompt edits, a collapsible inline diff so long system prompts don't flood the panel.
  - **Warnings box** (`bg-warn-soft text-warn`) for any `ConfigRules` (V1–V39) warnings (e.g., V36 general knowledge on a `public` assistant, or 0-match topic rules).
  - **Impact summary** when applicable (e.g., *"Will re-chunk 42 documents · est. $0.03"*).
- **Footer actions:**
  - Primary button: **Approve & apply** (one primary action per card, Rule 1).
  - Secondary button: **Reject** (optional one-line note input *Tell the assistant what to change instead*, sent back so the LLM revises the proposal).
- **Post-approval state:** Card transitions smoothly to **Applied ✓** (`bg-ok-soft text-ok` badge) with a clickable link to the updated object and a link to the Audit Log entry.
- **Stale / expired state:** If the five minutes passed or the write returned `concurrent_change`, the card marks itself *Out of date* and offers a single **Refresh preview** button.

### 4.2 Several steps
A request that needs several changes (*"Create an onboarding knowledge base, add a URL list, and link a draft assistant
to it"*) is shown as a numbered plan in the assistant's text, and **one card at a time**: the next step is previewed
after the one before it is applied, because its preview depends on that result. Each card has its own five minutes.
There is no "approve all". When a step fails or is rejected, the plan stops and the assistant says which steps were
applied.

### 4.3 The delete card (phase 3)
- Top border and badge in `danger` (`bg-danger-soft text-danger`).
- Displays the exact impact summary required by existing dialogs (e.g., apps using the assistant, 30-day usage count, or documents leaving the index).
- For deletes (`delete_assistant`, `delete_collection`, `delete_source`), renders a text input (*Type the name `<slug/name>` to confirm*) before enabling the danger **Delete** button — identical to `DeleteDialog` (`Decisions "Deleting knowledge bases, sources and assistants"`).

## 5. Frontend Architecture (`src/admin-ui/`)

| Path | Responsibility |
|---|---|
| `src/api/stream.ts` | Reusable `postStream(path, body, onEvent, signal)` helper using `fetch` + `ReadableStream` + `X-XSRF-TOKEN` + `X-Requested-With`, sharing `client.ts`'s `401`/`403` hooks and `AbortSignal` cancellation. |
| `src/stores/assistant.ts` | Pinia store holding panel open/width state, ephemeral conversation messages, active pending actions, capabilities cache, and `cancel()` / `reset()` actions. Cleared automatically on `auth.logout()` and `401`. |
| `src/composables/useAssistantContext.ts` | Derives current page/entity context from Vue Router and handles reactive refresh signals. |
| `src/components/assistant/AssistantPanel.vue` | Main docked/drawer container (header, capabilities popover, message log, composer, resize handle). |
| `src/components/assistant/AssistantMessage.vue` | Renders user/assistant bubbles, safe Markdown, collapsible read-tool activity, and cost caption. |
| `src/components/assistant/ActionProposalCard.vue` | With writes: the write and delete cards with the diff, warnings, the typed name, and the applied, rejected and stale states. |
| `src/components/assistant/AssistantStarterPrompts.vue` | Role- and route-aware starter chips for the empty state. |
| `src/utils/labels.ts` & `messages.ts` | All UI strings in English (`Decisions "Admin UI in English"`), zero hardcoded strings in `.vue` files. |

## 6. Session Lifecycle, Persistence & Accessibility (Decision AA5)

- **No stored transcript:** messages live in the Pinia store's memory and are gone on a reload, on sign-out and when the session ends. Nothing is written to `sessionStorage` or `localStorage` (only the panel's width and open state). The store holds user and assistant text; tool results stay on the server ([`02`](02-backend-mcp-architecture.md) §4). The server keeps one row per conversation with its ceiling and no content, so there is no chat-history table and no retention job.
- **Accessibility (WCAG 2.2 AA, Rule 11):**
  - `role="complementary"` (docked) / `role="dialog" aria-modal="true"` (mobile drawer) with `aria-label="Admin assistant"`.
  - Transcript uses `role="log" aria-live="polite"` announcing completed answers, tool activity, and new Action Proposal Cards (matching `AssistantTestPanel.vue`).
  - `Escape` closes the drawer on mobile (or returns focus to `<main>` when docked); `⌘J` / `Ctrl+J` toggles and moves focus cleanly to the composer input.
  - Verified with `axe-core` in **Light**, **Dark**, and **Lumen** themes at `1,440 px`, `390 px`, and `320 px`.
