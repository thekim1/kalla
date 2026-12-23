- **The holiday calendar's tool server in every deployment form, off by default** (#1655): `kalla-mcp-evenemang` runs
  with the new profile `mcp-evenemang` (Compose and the Portainer stack) or the component `components/mcp-evenemang`
  (Kubernetes), with or without `kalla-mcp-kommun`. It has a certificate, a sign-in client, a role and a scope of its
  own and sits on the internal network `mcp`. It calls the calendar's page, the sign-in provider and the OTLP endpoint;
  with `--hardened` the host firewall holds it to those three. New variables, each with a default: `KALLA_EVENTS_URL`,
  `KALLA_MCP_EVENEMANG_AUDIENCE` and `KALLA_MCP_EVENEMANG_IMAGE`. Its image is built, scanned and pinned with the others
  from this release on. How to turn it on, the values to register it with and its alarm:
  [tools](docs/tools.md#the-holiday-calendars-server).
- **A space after a comma in `COMPOSE_PROFILES`** (`clamav, openwebui`), which Compose accepts, no longer hides the
  profile from `kalla-bootstrap`, the host firewall, `init-deployment.sh` and `doctor.sh` (#1655).
- **Platform → Health shows both hosted tool servers** (#1655), each while it is registered: `kalla-mcp-evenemang`
  beside `kalla-mcp-kommun`.
