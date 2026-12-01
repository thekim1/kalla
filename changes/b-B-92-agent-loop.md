- **The agent loop, part 1** (B-92, #1255; tools design §6.1–§6.6, §6.8–§6.10): an assistant that uses tools now answers through
  `AgentAnswerStrategy` instead of the RAG path. The prefetch's sources go into the first prompt under
  the agent frame, the loop offers the built-ins `search_knowledge` (run-wide source numbers) and `current_date`, runs
  calls in parallel up to `maxParallelCalls`, stops at the call, clock and cost limits with a final `tool_choice: none`
  step (an unknown price fails closed), answers the third identical call without running it, and keeps the prompt within
  the context budget. Each step is `x-fors-step: agent-{n}`. The limits are set per assistant with
  `PUT /api/assistants/{id}/limits` (`QuerySteps.agent`, audited `assistant.limits`; above the defaults only a platform
  admin, never above the hard caps: `limit_above_default`, `limit_above_cap`). Server tools, skills in a turn, status
  events and stored tool calls follow in B-94.
