- **Tools in the deployment** (A-56, tools design §2.2, §4.6, §8.3): the hosted MCP server `kalla-mcp-kommun` runs
  with the Compose profile `mcp` (Compose, the Portainer stack) or the Kubernetes component `components/mcp-kommun`,
  in zone `tools-hosted` (0.5 CPU, 384 MB), on the internal network `mcp` with kalla-api and kalla-admin only, never
  the worker; the tool hub's `Tools:HostedNetworks` is that network's fixed subnet (172.30.17.0/24,
  `KALLA_MCP_SUBNET`). Its own network `mcp-kommun-egress` (172.30.8.0/24 with `--hardened`) reaches only the sign-in
  provider's keys and the OTLP endpoint. `kalla-bootstrap` issues its certificate, generates the tool-call audit key
  (`Security__ToolAuditKey` of kalla-api and kalla-admin, also on an existing deployment), writes the tool identity's
  `Tools__ClientSecret` for kalla-api and kalla-admin from the optional `KALLA_TOOLS_CLIENT_SECRET`, and copies an
  Entra certificate `kalla-tools-entra.pfx` from the PKI directory. New optional variables, each with a default:
  `KALLA_TOOLS_CLIENT_SECRET`, `KALLA_TOOLS_CLIENT_ID`, `KALLA_MCP_KOMMUN_AUDIENCE`, `KALLA_MCP_SUBNET`,
  `KALLA_MCP_KOMMUN_IMAGE`, and `KALLA_API_MCP_SCOPE` (`RagApi__McpScope`, #1189). The release builds, pins and
  scans the image `kalla/mcp-kommun`; `infra/entra/tools.bicep` holds approval package 2's registrations
  (`kalla-tools` with a certificate, `kalla-mcp-kommun` with the app role `Tools.Invoke`), applied only with
  `includeTools`. `deploy/tests/compose-mcp.sh` checks a running server's reachability.
