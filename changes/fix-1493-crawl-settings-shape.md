- **Settings → Website fetching: a value the worker cannot read is refused on save** (#1493): `freshnessHours` must be
  a whole number of 0 or more, `incompleteRunsAlert` a whole number, `allowedPorts` a list of ports (1–65535),
  `blockedHosts` and `municipalHosts` lists of host names, each written in that case. Before, a value such as `1.5`
  was saved and the worker then stopped reading every crawl setting, host politeness and blocked hosts included,
  without a word in the admin. The save now answers `crawl_settings_invalid` with the member named. The worker reads
  the section as before, and when a row written outside the admin cannot be read, its warning names the member.
