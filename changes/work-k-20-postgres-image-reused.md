- **A release reuses the previous release's database image when nothing it is built from changed** (#1469): the
  release names the previous `kalla/postgres` image (its tag and digest) when `images/postgres/` and
  `deploy/pgbackrest/pgbackrest.conf` are unchanged since that release's tag, so updating the stack leaves
  `kalla-postgres` running. The release notes say *Database image: new* or *unchanged from vX.Y.Z*. A dry run's
  `rebuild_postgres` input builds it anyway.
