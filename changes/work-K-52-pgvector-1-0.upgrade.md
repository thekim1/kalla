- **The database image is new, so the database restarts** (pgvector 1.0.0, #1626): a short outage of every service while
  `kalla-postgres` is replaced. **No SQL by hand** in the Portainer stack or on a Compose host: the one-shot
  `kalla-roles` updates the vector extension before the migrations, and its log ends with *updated the vector extension
  from 0.8.7 to 1.0.0* (*vector extension 1.0.0 is current* on later starts); if it fails, `kalla-migrate` and the
  services after it don't start, and its log says why. On a two-slot host run
  `deploy/rolling-update.sh --with-postgres`; on Kubernetes `deploy.sh` does it. **No index rebuild:** the search
  index's format is unchanged.
- **Run `ALTER EXTENSION vector UPDATE` yourself in two cases** (the commands are above, under *Superuser steps*): Argo
  CD or Flux applies your Kubernetes overlay; or `rolling-update.sh` or `deploy.sh` stopped at the database step, and
  then before you run the script again. With Argo CD's or Flux's migration hook the migrations run first, which is fine
  for this release. If you run your own Postgres on Kubernetes, there is nothing to do: pgvector 0.8
  is still enough.
- **If you set `KALLA_POSTGRES_IMAGE`** to keep the 0.14.0 database image, remove the variable, or the stack stays on
  pgvector 0.8.7.
- **Rolling back past this release** works, as far as the database image goes: pgvector 0.8.7 serves the updated
  database, with the earlier release's files or with only `KALLA_POSTGRES_IMAGE` set back. In the second case
  `kalla-roles` warns in its log that the extension is newer than the server's, and the stack starts.
