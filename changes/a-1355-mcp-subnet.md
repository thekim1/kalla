- The `mcp` network's default subnet moves from 172.30.17.0/24 to 10.217.17.0/24, outside Docker's default address
  pools, so an update no longer fails ("Pool overlaps", HTTP 500 in Portainer) on a host whose networks took that
  range (#1355). `KALLA_MCP_SUBNET` still sets it; the firewall and `Tools:HostedNetworks` follow.
