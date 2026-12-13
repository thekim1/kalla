- **The release notes say whether the database image is new** (#1469). *Database image: unchanged from vX.Y.Z*: the
  release names the image your stack already runs, `kalla-postgres` keeps running and `rolling-update.sh` needs no
  `--with-postgres`; drop a `KALLA_POSTGRES_IMAGE` you set only to avoid the restart. *Database image: new*: updating
  the stack restarts the database, a short outage of every service, as before.
