- **The database image is new, so the database restarts** (pgvector 1.0.0, #1626): a short outage of every service while
  `kalla-postgres` is replaced. **No SQL by hand:** the vector extension is updated before the migrations. In the
  Portainer stack and on a Compose host the one-shot `kalla-roles` does it, and its log ends with *updated the vector
  extension from 0.8.7 to 1.0.0* (*vector extension 1.0.0 is current* on later starts); if it fails, `kalla-migrate`
  and the services after it don't start, and its log says why. On a two-slot host run
  `deploy/rolling-update.sh --with-postgres`; on Kubernetes `deploy.sh` does it. **No index rebuild:** the search
  index's format is unchanged. If you run your own Postgres on Kubernetes, there is nothing to do: pgvector 0.8 is
  still enough.
- **Rolling back past this release** works with the earlier release's own files: its database image (pgvector 0.8.7)
  serves the updated database. Don't set only `KALLA_POSTGRES_IMAGE` back while keeping this release's files:
  `kalla-roles` then stops with *no update path*.
