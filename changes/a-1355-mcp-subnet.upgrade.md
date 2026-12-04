- **The `mcp` network moves to 10.217.17.0/24** (#1355), outside Docker's default address pools. Nothing to do: the
  update recreates the network on the new subnet with kalla-api, kalla-admin and kalla-mcp-kommun. If you set
  `KALLA_MCP_SUBNET` for 0.13.0, it stays in force. If 10.217.17.0/24 is routed on your network, set
  `KALLA_MCP_SUBNET` to a free /24 outside 172.17-31.x and 192.168.x (or to 172.30.17.0/24 to keep 0.13.0's range).
  With `--hardened`, re-run `sudo deploy/host/install.sh` from the new `deploy/` so the firewall follows.
