- 2026-12-18, user (main session, one question with four alternatives, #1558's review): admission clears a
  removal-check claim's `Listed` in its own upsert and the separate `ClearListedSql` goes, so no claims-only writer
  meets the releaser's `ReleaseHostSql` (connectors §6.2 *Lock order*); done by the main session on a `fix/` branch.
