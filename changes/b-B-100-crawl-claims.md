- **The crawl claims table** (B-100, #1135): one migration adds `content."CrawlClaims"`, one source's claim on a URL of
  the shared crawl frontier (key (`Classification`, `UrlHash`, `SourceId`), `RunId`, `Depth`, `Leaf`, `Listed`,
  `RemovalCheck`, `ClaimedAt`; index on `RunId`). The worker reads and writes it, kalla-admin reads it. Nothing uses it
  yet: A-50 re-keys `CrawlFrontier` and moves the crawl onto it.
