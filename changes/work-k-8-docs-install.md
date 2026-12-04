- **The install pages, one path per target** (K-8): `docs/optional-components.md` is new (the malware scan, ClamAV
  signatures through a proxy, the renderer, rerank, telemetry and Open WebUI, each with its Compose, Portainer and
  Kubernetes switch), and `docs/keycloak.md` is now the sign-in page for every provider, with the setup wizard, the
  `/mcp` clients' `Mcp.Use` scope and the tool identity. `production-setup.md` stays the Compose reference;
  `portainer.md` points to its `v0.12.0` version for an upgrade from before the rename and says that a stack has no
  restore procedure yet. Stale statements are fixed against `deploy/` and `src/` (the gateway CA's path, the `mcp`
  profile, `--data-root` and `host-paths`, the `kalla-mcp-kommun` image, kalla-api's `/mcp` token checks, the
  development ports), and the install pages end with `deploy/doctor.sh`.
