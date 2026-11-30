- **`kalla-mcp-kommun`, the first hosted MCP server** (B-93, tools design §8.1, §8.5): the project
  `src/Kalla.Mcp.Kommun` with the mock fee calculator's tools `list_fee_types` and `calculate_fee` (read-only,
  idempotent, closed-world; structured results that name their source and validity date and say `sample_data: true`).
  Stateless Streamable HTTP on `/mcp`; an app-only token for its own audience with the role `Tools.Invoke` (401 without
  a valid token, 403 for another audience, a missing role or a user's token); tariffs as data in
  `Data/tariffs/*.json`, checked against `Contracts/tariff.schema.json` at start (an invalid file stops the server);
  `/health/live`, `/health/ready`, `/version`. Its golden `tools/list` is `Contracts/tools.golden.json`, and
  `tests/Kalla.Mcp.Kommun.Tests` holds the contract tests. The AppHost runs it as `mcp-kommun` against the local
  Keycloak. Not yet in a deployment: the Compose overlay and the image come with A-56, the realm's client, role and
  client scope with B-89.
