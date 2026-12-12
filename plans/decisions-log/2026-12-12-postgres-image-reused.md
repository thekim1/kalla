- 2026-12-12, user (main session, the issue's three options with one recommendation; #1469): a release reuses the
  previous release's `kalla/postgres` reference when `images/postgres/**` and the pgBackRest configuration the image
  copies are unchanged since that release's tag, so a stack update no longer restarts the database for a release that
  does not change it (Decisions "Postgres hosting"). Dropping the per-release labels (not reliable: a rebuild may still
  change the image) and only announcing the restart in each release were not taken.
