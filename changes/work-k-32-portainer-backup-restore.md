- **A tested backup and restore for the Portainer stack** (#1379): `deploy/backup-stack.sh --project <stack> --to
  <dir>` dumps Källa's and the gateway's databases, copies the uploads as stored and writes a manifest of the release
  and the images; it exits non-zero with one `backup-stack: FAILED` line for the scheduler. `deploy/restore-stack.sh`
  restores the escrow set into new volumes, then, once the stack runs at the backup's release, the databases, the
  gateway's credential keys for Källa (written again from the restored database), the uploads, and queues a
  reprocess or a sync of every active source. `escrow-keys.sh` also takes the cache and crawl key peppers, the tool-call
  audit key, Open WebUI's key for kalla-api and, in a Portainer stack, the gateway's pepper and Data Protection
  certificate. The release runs `deploy/tests/portainer-restore.sh` after the Portainer boot test. Open WebUI's
  chats are not backed up.
