- 2026-12-13, user (main session, #1190): the `/mcp` per-user limit stays in process until Källa has a Redis of its
  own, so two `kalla-api` instances allow up to twice `Mcp:CallsPerMinutePerUser`. Not chosen: counting in Postgres, a
  Redis for Källa now, halving the limit per slot. The shared store and department audiences are later work in the
  roadmap; tools §7.6 says so.
