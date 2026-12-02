- **The tool hub executes calls** (B-90, tools design §4.7–§4.11, §9, §10): `IToolHub.CallAsync` in kalla-api's chat
  role and kalla-admin re-checks the tool policy over the run's own state and the process's registry (a refusal is
  `denied` with event 5002 and its tool reason), validates the arguments (a JSON object of at most
  `Tools:MaxArgumentBytes`, 8 KiB) against the pinned input schema with a 50 ms pattern timeout, applies three rate
  limits a minute (the tool's `CallsPerMinute`, its `CallsPerMinutePerUser`, 60 per subject over all tools; in memory,
  in Redis when `ConnectionStrings:redis` is set), a bulkhead per server (`MaxConcurrentCalls`, 1 s wait) with a
  circuit that opens after 5 failures for 30 s, calls with the earlier of the run's deadline and the server's
  `TimeoutMs`, aborts a response over `MaxResponseBytes` (`too_large`, event 5015), and retries once only when the
  connection could not be made to a read-only, idempotent tool. Results are normalised (images, audio, binary resources
  and links replaced, NFC, controls removed, reserved tags neutralised with event 5014, cut to `Tools:MaxResultChars`,
  16,000) and wrapped in `<tool_result … trust="untrusted|municipal">`. Every call writes one row to
  `audit."ToolCallEvents"` in batches, with an HMAC of the arguments under the new secret `Security:ToolAuditKey` and
  never the arguments or the result. Metrics `rag.tools.*` and `rag.mcp.requests`, span `rag.tools.call`.
  `Tools:AllowWrite` must stay false. A pooled client in steady use re-verifies before a call once
  `Tools:VerifyInterval` (5 min) has passed, so a changed definition is not called after that.
