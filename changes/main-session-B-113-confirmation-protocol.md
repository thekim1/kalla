- **The admin assistant's confirmation protocol for writes, shipped off** (B-113, admin design §18.11, §18.14):
  `Settings.AdminAssistant.Writes` (`off` by default, `on`; `GET/PUT /api/settings/admin-assistant`, platform admins)
  and `capabilities.writes`. With writes on, a write tool the user's own role allows is listed; its call never runs in
  the loop: the tool's preview runs as the user, a pending action is stored in the new `config."PendingAdminActions"`
  (five minutes, one unconsumed per conversation, a new proposal replaces the old), the stream sends
  `confirmation_required` (a card of fixed texts and stored values), and one final step with `tool_choice: none` ends
  the turn `proposed`. A second write call in a step, or one beside reads, gets `one_change_at_a_time`; one in a turn
  that neutralised reserved tags gets `confirm_with_user_first`. `POST /api/admin-assistant/actions/{id}` with
  `{ "decision": "apply" | "reject" }` consumes the action of the caller's own session and subject in one statement
  (404 `action_gone` otherwise, 6006 for another session's or subject's), decides the tool's policy again and runs the
  stored arguments through the route's own write with the stored version (409 `concurrent_change`); with writes off it
  answers 409 `admin_assistant_writes_off`. `audit."AuditLog"."Origin"` is `admin-assistant` for such a write, with the
  action's id in `Details`. The one-turn lock moves to the conversation's row (`TurnStartedAt`, stale after 120 s), so
  two `kalla-admin` instances share it. Metric `rag.admin.assistant.actions{tool, outcome}`. No write tool ships yet
  (B-114). FakeGateway's `fake-tools:propose [tool] [id]` makes the fake model call a write tool.
