- **Runbook: how a rendered page is paced, and the freshness window** (#1424, #1418): *Crawl politeness per host* now
  says how a page rendered in the browser is paced and what it does not fetch, and that a scheduled crawl reuses a
  page fetched within `freshnessHours` (12 by default; 0 turns the window off), by another source or by the same
  source's earlier run.
