- **Plans:** connectors §6.2 names one lock order for a crawl's rows (the crawl run, then the frontier rows in
  `UrlHash` order, then the claims; #1545), and data-model §4.4 the index on failed and dead jobs' `DedupKey` (#1529).
