- **The release's upgrade tests start the new release beside other networks**: `portainer-upgrade-boot.sh` and
  `compose-upgrade-odd.sh` give the `mcp` network a subnet outside Docker's default pools (`10.216.18.0/24`,
  `10.216.19.0/24`), since the default `172.30.17.0/24` lies inside them and collided on the runner (0.13.0's second
  dry run). Test only; deployments are unchanged.
