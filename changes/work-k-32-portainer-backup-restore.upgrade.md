- **Escrow the keys again** after this update, on every installation (`deploy/escrow-keys.sh`, then `--verify`): the
  set now also holds the cache and crawl key peppers, the tool-call audit key and Open WebUI's key for kalla-api, and
  on a Portainer stack the gateway's pepper and Data Protection certificate. Until then `--verify` names them as
  `FAIL … not in the escrow set`. A Portainer stack can now be backed up with `deploy/backup-stack.sh` on a schedule
  of your own ([backup and restore](backup-and-restore.md#the-portainer-stack)).
