- **`Security__ToolAuditKey`** (B-90): kalla-api and kalla-admin read a new secret, the key of the tool-call audit's
  argument hash. Until the bootstrap generates it (A-56), a process without it uses a random key of its own and logs a
  warning: tool calls still work, but the audit's `ArgumentsHmac` can't be matched across processes or restarts. Nothing
  to do before tools are configured.
