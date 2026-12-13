- **Runbook: how a rendered page is paced, and the freshness window between sources** (#1424, #1418): *Crawl politeness
  per host* now says that a page rendered in the browser is one visit to each of its hosts, and that a scheduled crawl
  reuses a page another source fetched within `freshnessHours` (12 by default; 0 turns it off).
