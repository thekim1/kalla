- **The admin image carries the handbook** (A-60; admin design §19.1): `release.yml` writes the handbook's bundle
  (`handbook/` with `manifest.json`, the release's version and each file's SHA-256) and the admin publish adds it to
  the image. Nothing reads it yet. The pull request template has a *Handbook* section.
