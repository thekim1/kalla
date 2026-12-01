- **The admin assistant's loop, routes, settings and conversation row** (B-109, admin design §18.2, §18.5–§18.8):
  `GET /api/admin-assistant/capabilities` (`{ "enabled": false }` while off) and `POST /api/admin-assistant/chat`, one
  turn as `text/event-stream` with the events `status`, `tool_read`, `delta`, `done` and `error`
  (`contracts/admin/v1/admin-assistant-stream.json`), policy `Read`, 15 turns a minute per user, one turn at a time per
  conversation (409 `turn_in_progress`), text messages only and a new conversation with one message (400
  `conversation_required`). `AdminAgentLoop` runs the caller's visible tools through Fors with the shared tool-calling
  parts (`x-fors-step: admin-assistant-{n}`, the turn as `x-fors-run-id`, the conversation as `x-fors-session`), within
  the agent limits and a final step with `tool_choice: none`, text held back while a step may still call tools (tools
  design §6.7), every result wrapped as untrusted (event 5014 on a neutralised tag). `Settings.AdminAssistant`
  (`GET/PUT /api/settings/admin-assistant`, platform admins): the model (V32: a chat model with tool support, servable
  at the ceiling and listed for the key), the ceiling (`Eu` or `OnPrem`, no default), an optional gateway key and the
  limits (V30); the assistant stays off (409 `admin_assistant_off`) until a model and a ceiling are chosen.
  `config."AdminAssistantConversations"` keeps one row per conversation with its session and ceiling and no content: a
  `sensitive` result or page sets it to `OnPrem` before the next model call, and without an on-prem model the turn ends
  with `residency_not_met`; sign-out and the retention step remove the rows. Metrics `rag.admin.assistant.turns`,
  `.tool_calls`, `.step.duration`, `.tokens`, `.cost_usd`. FakeGateway's demo answer reads Home for a question about a
  sync, a run or a failure. A FakeGateway script step `{"text": …, "calls": […]}` writes text before its calls.
