- **A new internal network `mcp` with a fixed subnet** (A-56): kalla-api and kalla-admin join it on every deployment,
  with or without tools, at 172.30.17.0/24. If the update stops with "Pool overlaps with other one on this address
  space", another network on the host holds that range: set `KALLA_MCP_SUBNET` to a free /24
  (`init-deployment.sh --set KALLA_MCP_SUBNET=...`, or the Portainer stack's variable) and update again. With
  `--hardened`, the host firewall's rules for `mcp` and `mcp-kommun-egress` come from the new bundle's script: re-run
  `sudo deploy/host/install.sh` from the new `deploy/`, as every upgrade does.
- **The tool-call audit key is generated** (A-56): `kalla-bootstrap` writes `Security__ToolAuditKey` for kalla-api and
  kalla-admin on the first update; the warning about a random key goes away. Nothing to do.
- **Tools are opt-in** (A-56): nothing runs until you add the profile `mcp`. To run `kalla-mcp-kommun`, follow the
  production setup's *Tools: hosted MCP servers* (Keycloak: `rag-additions.tools.json` and `KALLA_TOOLS_CLIENT_SECRET`,
  the same value in both; `docs/keycloak.md`, *Tools*).
