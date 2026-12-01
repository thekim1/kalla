- **The MCP server template `kalla-mcp-server`** (B-99): `templates/mcp-server/`, packaged as `Kalla.Templates`
  (`templates/Kalla.Templates.csproj`), makes a hosted MCP server for a team's own repository with
  `dotnet new kalla-mcp-server -n Kalla.Mcp.<Name>`: tools design §8.1's tree and conventions (stateless `/mcp`, an
  app-only JWT with `Tools.Invoke` for `kalla-mcp-<name>`, health and version endpoints, OpenTelemetry, JSON logs, a
  chiseled non-root image), one sample tool, the golden `tools/list` in `contracts/tools.golden.json`, the contract,
  auth and `ReadOnly` tests, and a verify workflow. `tests/Kalla.Mcp.Kommun.Tests` packs it, generates a server into a
  temporary directory and runs that server's contract tests.
