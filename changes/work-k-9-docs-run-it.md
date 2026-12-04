- **Running it: the runbook split by task** (K-9): `docs/backup-and-restore.md` (backups, the point-in-time restore and
  its drill, key escrow, the upload copy), `docs/secrets-and-certificates.md` (renewals and rotations, one procedure for
  the internal certificates and the CA), `docs/costs.md` (the platform's cost beside the gateway's, gateway keys and
  budgets) and `docs/public-records.md` are new; the runbook keeps ownership, the everyday commands, the daily checks
  (now with `deploy/doctor.sh`), updates and restarts, crawl politeness, new departments and incidents, with a contents
  line. The Portainer specifics went to `portainer.md`, the host firewall's commands to `network-and-ports.md`. Stale
  statements are fixed against `deploy/` and `src/` (the admin UI's *Tool servers* page, the firewall override's env
  file, the restart timer only with `--hardened`, the configured 35-day retention, the escrow set's files). The
  website's *Security and compliance* group is now *Admin and compliance*, with the costs and public-records pages.
