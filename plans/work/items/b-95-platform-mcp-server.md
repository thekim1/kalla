---
id: B-95
status: built-live-check-open
order: 310
waits-on: [B-84]
area: tools
wave: "P2 wave 3: tools and MCP"
---

# B-95 The platform MCP server `/mcp` with `search_knowledge` (tools §7)

- **Code merged** (#1192): only to-verify #187 is left (Claude as the MCP client).
- **Do:** the `mcp` role of `kalla-api` (`Rag:Roles`): the SDK server stateless with our `instructions`, list and call
  filters (the client's ceiling, `ToolPolicy`, `IAccessPolicy`), `search_knowledge` as knowledge §14 (`top_k` ≤ 20,
  untrusted `<source>` blocks, `structuredContent` with `coverage`, resource links with 1-hour download grants bound to
  the client) and `list_collections`; `McpUse` authorisation, the protected-resource metadata, 401 with
  `resource_metadata`, 403 `insufficient_scope`, 5009 for an unknown `azp`, `mcp-client` rows pre-registered (no
  dynamic registration; a self-registered Keycloak client is still unknown); the rate limit
  `Mcp:CallsPerMinutePerUser`; body limit 256 KB. **Built against Keycloak now** (identity §8, provider-neutral): the
  metadata's authorisation server is `RagApi:Authority`, its scope `RagApi:McpScope` (`KALLA_API_MCP_SCOPE`, default
  `Mcp.Use`; on Entra `api://<app id>/Mcp.Use` by the setting); the realm's optional client scope `Mcp.Use` with the
  audience mapper `kalla-api` added to `deploy/keycloak/rag-additions.json` (identity §11.2; dev has it, with
  `kalla-chat-dev` as the test client). The endpoint is mapped only where the `mcp` role is on.
- **Paths:** `src/Kalla.Api/**`, `src/Kalla.Retrieval/**`, `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/**` (b's),
  `deploy/keycloak/**`, `tests/**` (b's).
- **Done when:** §11.4: the SDK client in protocol versions `2025-06-18`, `2025-11-25` and `2026-07-28` lists and calls
  both tools, no `Mcp-Session-Id`; 401 carries `resource_metadata`; a client without `Mcp.Use` gets 403; a `public`
  ceiling client never sees an `internal` collection; the rate limit gives `isError` and 429 with `Retry-After`; the
  role absent maps no route; the metadata names the Keycloak realm and `Mcp.Use`; to-verify #187 recorded with one
  real MCP client (named), which must be met before `/mcp` is turned on in a deployment (the Entra questions, #54, wait
  for the tenant). The client-key fallback of identity §8 is not built here: if #187 fails, say so on #1135 for the
  main session to record the decision and queue it.
- **Waits on:** B-84.
- **Read:** tools §7; knowledge §14; identity §7, §8, §11.1, §11.2; repo-and-deployment §3; to-verify #187, #54.
