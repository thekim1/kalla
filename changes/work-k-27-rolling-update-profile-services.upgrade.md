- **Two-slot hosts: no `docker compose up -d` after `rolling-update.sh` for the profile services.** The script now
  replaces `kalla-mcp-kommun` and `kalla-openwebui` itself, one at a time (each is down for a moment while it restarts).
  Only the stack's TLS proxy (`kalla-proxy`, profile `proxy`) is left for you: where it runs, the script's last lines
  give the command (`docker compose --env-file /etc/kalla/.env up -d --no-deps --wait kalla-proxy`).
