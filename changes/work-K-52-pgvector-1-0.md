- **The database image carries pgvector 1.0.0** (from 0.8.7; #1626), and the deployment updates the extension in an
  existing database itself. In the Portainer stack and on a Compose host the one-shot `kalla-roles` runs `ALTER
  EXTENSION vector UPDATE` before the migrations; `rolling-update.sh --with-postgres` and the Kubernetes `deploy.sh`
  ran it already. It changes nothing when the version is current, and a failure stops before the migrations. The search
  finds the same documents as before, as fast as before, and no index is rebuilt.
