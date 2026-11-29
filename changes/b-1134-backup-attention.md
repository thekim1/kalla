- **Backup items on Home** (#1134): platform admins see in *Needs attention* what `deploy/doctor.sh` blocks on in the
  backups: no pgBackRest stanza, the WAL archive behind (over 5 minutes, or more than 2 segments waiting), no full
  backup or none in 26 hours, and a `backup.prom` that can't be read or is 10 minutes old. kalla-admin reads
  `backup.prom` from `/var/lib/kalla`, which `compose.backup.yaml` mounts read-only (`Backup:StatusFile`); without that
  overlay no backup item is raised. `backup.prom` gains `rag_backup_wal_ready_segments`.
