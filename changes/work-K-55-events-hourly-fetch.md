- **The holiday calendar's tool server reads the real page** (#1655): `kalla-mcp-evenemang` fetches the municipality's
  page *Händer på lovet* when it starts and then every hour (`Events:RefreshMinutes`, 15 to 300), and keeps the last
  good copy in memory; a question never starts a fetch. An answer that fails, is slow, is over 2 MiB, is a redirect or
  no longer looks like the calendar leaves the old copy in place, and a calendar that suddenly has no coming events is
  taken only when the next fetch says the same. After a failure the server tries again in 5, 15 and 30 minutes and
  keeps the site's `Retry-After`. The metrics `rag.mcp.events.fetch` (by `outcome`) and `rag.mcp.events.age`, a
  warning in the log and *Degraded* on `/health/ready` say when something is wrong. No deployment starts the server
  yet.
