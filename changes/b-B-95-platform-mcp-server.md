- **The platform MCP server `/mcp`** (B-95; tools design §7): the `mcp` role of kalla-api serves `search_knowledge` and
  `list_collections` to MCP clients over stateless Streamable HTTP, for users signed in at the deployment's identity
  provider with the delegated scope `Mcp.Use` (`RagApi:Authority`, default the admin's `Oidc:Authority`;
  `RagApi:McpScope`, default `Mcp.Use`). Only clients registered as `mcp-client` (by their token's `azp`) are served,
  capped by their ceiling and by the new collection audiences (`config."CollectionAudiences"`); download links last an
  hour. The protected-resource metadata is at `/.well-known/oauth-protected-resource/mcp`. Unknown clients raise
  security event 5009; `Mcp:CallsPerMinutePerUser` (60) limits tool calls per user.
