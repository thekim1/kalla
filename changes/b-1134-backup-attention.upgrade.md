- **Home reads the backup status** (#1134): with `compose.backup.yaml`, kalla-admin mounts the host's `/var/lib/kalla`
  read-only and reads `backup.prom` there. Nothing to set; install the host units (`deploy/host/install.sh`) if
  `rag-backup-status.timer` isn't running, or Home says the backup status can't be read.
