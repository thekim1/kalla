- **`/mcp` and the realm's `Mcp.Use` scope** (B-95): `rag-additions.json` adds the client scope `Mcp.Use`; pull the
  new file into the gateway's additions directory. kalla-api maps `/mcp` wherever `Rag__Roles` has `mcp` and an
  authority is set, but serves no one until a platform admin registers an `mcp-client` and gives it collection
  audiences (no admin page for those yet, #1190). Don't register one before a real MCP client has been tried
  against your realm (to-verify #187). On Entra set `RagApi__McpScope` (env `KALLA_API_MCP_SCOPE`) to
  `api://<kalla-api app id>/Mcp.Use`.
