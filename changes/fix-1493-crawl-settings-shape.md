- **Settings → Website fetching: a value the worker cannot read is refused on save** (#1493): `freshnessHours` and
  `incompleteRunsAlert` must be whole numbers of 0 or more, `allowedPorts` a list of ports (1–65535), `blockedHosts`
  and `municipalHosts` lists of host names, each written in that case. Before, such a value was saved and the worker
  then stopped reading every crawl setting, host politeness and blocked hosts included, without a word in the admin.
  The save now answers `crawl_settings_invalid` with the member named, by the same rule the worker's reader applies,
  and the worker's warning names the member if a row written outside the admin breaks it.
