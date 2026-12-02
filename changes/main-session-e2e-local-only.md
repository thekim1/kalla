- **The browser tests run locally, never in CI** (Decisions "E2E runs locally"; user, 2026-12-02): `release.yml` has no
  e2e job and its dry run no `e2e` input, and the `RELEASE_E2E` variable is no longer read; `e2e.yml` runs only by hand.
  A change to the admin UI, its API or `tests/e2e` runs them on `scripts/Start-E2E.ps1`'s stack before the push, and
  its pull request says which ran.
