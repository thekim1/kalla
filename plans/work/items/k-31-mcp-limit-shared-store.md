---
id: K-31
status: ready
order: 660
waits-on: []
area: api
wave: "Issue triage (user, 2026-12-12)"
---

# K-31 The per-user /mcp limit holds across kalla-api instances (#1190)

- **Do:** `Mcp:CallsPerMinutePerUser` is counted in process (`McpRateLimiter` in `McpCallers.cs`), so two `kalla-api`
  slots give a user twice the limit. Count on the shared store instead, as tools §7.6 says
  (`kalla:rl:mcp:{subjectHash}:{minute}` through `IRateLimitStore`; `RedisRateLimitStore` exists in `Kalla.Tools`). When
  the store cannot be reached the limiter falls back to the in-process count, as the tool hub's limits do, and says so
  in a log line. The user's decision (2026-12-13): the limit now; a `department` audience for token callers waits for
  departments on data-plane tokens (identity §2.3) and is not in this item.
- **Paths:** `src/Kalla.Api/**` (`McpCallers.cs`, the registration), `src/Kalla.Tools/**` only if the store needs a
  member, `tests/Kalla.Api.Tests/**`, `docs/tools.md` (the sentence on the limit).
- **Done when:** a test with two hosts on one store shows the limit reached across both; a test with the store down
  shows the fallback and the log line; nothing of the subject but its hash is in the key; the changed classes pass 10
  repeats. Closes #1190 (its department part is named in the roadmap's later work).
- **Waits on:** nothing.
- **Read:** #1190; tools §7.6 and §4.9; identity §2.3; `docs/tools.md`, *MCP for MCP clients*.
