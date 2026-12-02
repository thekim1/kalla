- **Tool servers in the admin API** (B-91): `/api/tool-servers` registers a hosted MCP server (V22: the clearance its
  residency can hold, a host in the `mcp` network), tests the connection and discovers its tools, each new one pending
  approval with its definition and the server's instructions kept for the approvers only.
  `/api/tool-definitions/{id}/approvals` takes the platform admin's approval (with the heuristic warnings and the
  read-only confirmation; write tools are refused) and a listed system owner's, by two different people; withdrawing
  one disables the tool. System owners pre-register a coming release's `tools/list`, which one platform admin
  approves. `/api/tools` allows tools and grants them to departments; a revoke or a change that would break a
  published assistant is refused with the assistants named. `/api/tool-observations` lists what the hub saw differ
  from the pins.
- **The drift leader** (B-91): kalla-admin re-lists every active tool server every `Tools:DriftCheckInterval` (15 min),
  and a server with an approved pre-registration every `Tools:PreRegisteredCheckInterval` (30 s) for 24 hours: a
  pre-registered definition is repinned (`tool.repin`), anything else disables the tool for every process through the
  outbox within a minute. **Check now** (`POST /api/tool-servers/{id}/check`) re-lists at once.
