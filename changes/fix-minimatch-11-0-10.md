- **Admin UI dependencies:** the admin UI's lock takes minimatch 11.0.10 (npm `overrides`, was 11.0.9) for
  GHSA-3924-r96c-gp9w, and the dated audit exceptions for minimatch and cross-spawn are removed. Development
  tooling only; the built bundle is unchanged.
