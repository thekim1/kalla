- **Tool calls are recorded and counted, and the test panel runs tools** (B-94, part 3): every call of an agent turn
  gets a `chat."ToolCalls"` row with its metadata only (tool, outcome, duration, sizes and the arguments' HMAC, the
  same value as the tool audit's), never the arguments or the result; the day's totals count tool calls, failed calls
  and runs that hit a limit. The admin test panel answers a version that uses tools through the agent loop and shows
  each call, its outcome, the arguments and the start of the result, and how the skills were included (tools design
  §6.11, admin design §4.9).
