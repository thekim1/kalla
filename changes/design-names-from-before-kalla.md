- **Nothing carries an installation over from before the rename to Källa any more:** every deployment runs a later
  release. The script for Compose hosts (`deploy/upgrade/`), the Portainer stack's copy of the old volumes and the
  renaming of the database roles at every start are gone, with their tests, the guides' steps and this file's releases
  before 0.9.0. `kalla-roles` now only updates the database's vector extension. What was encrypted before the rename
  and the keys issued then work as before.
- **The documentation names no municipality as the platform's owner or as the example:** addresses are under
  `example.se`, and the website's pictures show *Exempelkommun*. The admin API's text about general knowledge on a
  public assistant says *your organisation*, as the admin UI's does.
