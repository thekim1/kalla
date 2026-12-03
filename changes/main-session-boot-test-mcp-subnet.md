- **The release boots the Portainer stack beside the smoke test again**: `deploy/tests/portainer-boot.sh` gives the
  stack's `mcp` network a subnet of its own (`10.216.17.0/24`, unless `KALLA_MCP_SUBNET` is set), since the smoke
  stack keeps the default `172.30.17.0/24` and a second network with the same fixed subnet does not start (0.13.0's
  first dry run). Test only; deployments are unchanged.
