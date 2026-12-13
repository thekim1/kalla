---
id: K-32
status: ready
order: 670
waits-on: []
area: deploy
wave: "Issue triage (user, 2026-12-12)"
---

# K-32 A tested backup and restore for the Portainer stack (#1379)

- **Do:** the Portainer stack has no pgBackRest, and its docs say only "use `pg_dump` or volume snapshots" (#1379). The
  user's decision (2026-12-13): the Portainer stack first, tested. Two scripts run with `docker exec` from the host or a
  Portainer console: a backup (`pg_dump` of the database in the custom format to a file the operator names, with the
  roles' part that a restore needs) and a restore into a freshly deployed stack of the same release (stop the services
  that write, restore, run the migration step, start). The docs give the commands, what a `pg_dump` backup does not give
  (no point in time: everything since the last dump is lost) and that the escrow set is needed beside it. Kubernetes
  stays documented as the platform's own until there is a cluster to test on.
- **Paths:** `deploy/portainer/**` (the scripts, shipped in the bundle), `deploy/tests/portainer-boot.sh` or a test
  beside it, `.github/workflows/release.yml` only if a new test needs a line, `docs/portainer.md` (*Backup and
  restore*), `docs/backup-and-restore.md`, `docs/kubernetes.md` (says plainly what is missing).
- **Done when:** the release's Portainer boot test writes a document and a setting, takes the backup, deploys a new
  stack with empty volumes, restores, and finds both, with every service healthy and the search answering; the docs'
  commands are the ones the test runs; no project vocabulary on the pages. Closes #1379 (the Kubernetes part is named on
  the page and in the roadmap's later work).
- **Waits on:** nothing.
- **Read:** #1379; `docs/backup-and-restore.md` (*Key escrow*, *Restore*); `docs/portainer.md`; repo-and-deployment
  §7.4; Decisions "Postgres hosting", "One deployment bootstrap".
