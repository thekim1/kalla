---
id: K-32
status: done
order: 660
waits-on: []
area: deploy
wave: "Triage proposals (user, 2026-12-13)"
---

# K-32 A tested backup and restore for the Portainer stack (#1379) (#1607)

- **Do:** build Decisions "Postgres hosting"'s Portainer form and repo-and-deployment §7.4's *The Portainer stack*
  (user, 2026-12-13; [`../../proposals/portainer-restore.md`](../../proposals/portainer-restore.md)):
  - **`deploy/backup-stack.sh --project <stack> --to <dir>`** writes:
    - a `pg_dump -Fc` of `ragdb` and of the gateway's `gatewaydb`;
    - `kalla-blobs`'s `uploads/` as stored;
    - a manifest of the release and image digests.

    It reaches the stack by its project label, as `escrow-keys.sh` does.
  - **`deploy/restore-stack.sh --project <stack> --from <dir>`** restores in §7.4's order:
    1. the escrow set;
    2. the stack deployed at the backup's release;
    3. the application services stopped;
    4. `pg_restore --clean --if-exists` as the superuser, `gatewaydb` first;
    5. `integration-secrets/Kalla/*` deleted, and the one-shot services started again (the gateway's migrations,
       `kalla-roles`, `kalla-migrate`, `kalla-bootstrap`);
    6. the uploads, then start;
    7. the reprocess and the re-crawl.
  - **`escrow-keys.sh`** gains, in a joined stack, the gateway's `.pepper` and `data-protection.pfx`, and in every
    stack `Security__CacheKeyPepper`, `Security__CrawlKeyPepper`, `.tool-audit-key` and `.openwebui-rag-api-key`.
    Its CI test follows.
  - Open WebUI's data stays out (W2/G1), and the guide says chats are lost on a restore.
  - **The restore guide** goes into `docs/portainer.md` and `docs/backup-and-restore.md`, with a cron example.
  - The backup exits non-zero with one summary line when it fails, for the operator's scheduler to alert on. It emits
    no gauge (Decisions "Monitoring": the backup gauges come only where `Backup:StatusFile` is set,
    which the Portainer stack does not set).
  - thekim1 is asked on the pull request whether Fors's runbook points at the scripts.
- **Paths:** `deploy/backup-stack.sh`, `deploy/restore-stack.sh`, `deploy/escrow-keys.sh`,
  `deploy/build-release-bundle.sh`, `deploy/tests/**`, `.github/workflows/release.yml`, `docs/**`.
- **Done when:** `deploy/tests/portainer-restore.sh` runs in `release.yml` after the boot test, and has been run once on
  this branch by hand (the item asks for that dispatch). It:
  1. changes a value in the seeded `Settings` row and adds a marker row by SQL;
  2. writes a known file into `uploads/`;
  3. backs up, removes the stack and every volume, restores, and boots again.

  Then it checks:
  - the rows are back and the file is byte-identical;
  - Open WebUI's escrowed key opens `/v1/models`;
  - kalla-admin's organisation sync succeeds (its log line and health check).

  `escrow-keys.sh`'s test covers the new files. Closes #1379 for the Portainer stack; Kubernetes stays on a new
  issue.
- **Waits on:** nothing.
- **Read:** #1379; the proposal; repo-and-deployment §7.4; `deploy/escrow-keys.sh`; `deploy/tests/portainer-boot.sh`;
  Fors's `deploy/Restore-Database.ps1` and `docs/integrations.md` (re-provisioning).
