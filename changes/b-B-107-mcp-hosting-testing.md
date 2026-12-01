- **`Kalla.Mcp.Hosting` and `Kalla.Mcp.Testing`, the shared projects of hosted MCP servers** (B-107, tools design
  §8.1): `kalla-mcp-kommun`'s `/mcp` set-up (`AddKallaMcpServer`, `MapKallaMcp`), its JWT check, `ToolCallGuard`,
  `ToolResults` and the standalone service defaults move to `src/Kalla.Mcp.Hosting`, and its contract, auth,
  golden-file and convention test helpers to `src/Kalla.Mcp.Testing`, whose golden check hashes with `Kalla.Domain`'s
  `ToolDefinitionHash` and `CanonicalJson` as the hub does. The template `kalla-mcp-server` now carries copies of the
  two projects, stamped with the Källa version in `KALLA_VERSION`, and a test fails when the copies differ. Every input
  schema is closed (`"additionalProperties": false`, no `null` in types, items or defaults), so `list_fee_types` and
  `calculate_fee` advertise new definitions (`Contracts/tools.golden.json`). `ToolCallGuard` validates the arguments in
  one pass and logs a tool's unexpected exception with the tool's name and the exception's type, never the arguments.
