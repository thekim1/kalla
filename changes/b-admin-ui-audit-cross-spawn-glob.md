- **Admin UI dependencies:** the admin UI's lock takes glob 14.0.6 and minimatch 11.0.9 (npm `overrides`, were
  14.0.3 and 11.0.3) for GHSA-qxr8-q827-836c, and cross-spawn 7.1.2 (was 7.0.6) for GHSA-ghv9-86vm-4v8m. Development
  tooling only; the built bundle is unchanged.
