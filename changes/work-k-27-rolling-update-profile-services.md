- **A rolling update moves the profile services to the new images** (#1380): `deploy/rolling-update.sh` now also
  replaces `kalla-mcp-kommun` and `kalla-openwebui`, where their profiles run, last and one at a time (a short
  interruption of that service alone), runs `kalla-openwebui-setup` after Open WebUI as `up` does, and its last lines
  name every service and whether it was replaced, left as it was, run, or left for the operator. The stack's TLS proxy
  (`kalla-proxy`) is never replaced by the script; where it runs, the last lines give the command.
  `deploy/tests/compose-rolling-e2e.sh` runs with the profiles `mcp`, `openwebui` and `proxy` and checks every
  service's image after the update.
