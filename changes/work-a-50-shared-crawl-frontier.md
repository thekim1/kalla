- **One request for every source** (A-50): website sources that crawl the same pages share one crawl frontier, so
  two sources on one host in one window send one request per page; the second source's documents are served from that
  response, and their run items carry `fetch.shared`. A page fetched less than 12 hours ago
  (`Settings.Crawl.freshnessHours`, 0 turns it off) is served without a request in a scheduled run; a manual or
  revalidating run fetches it. A page that left one source's sitemap but not another's is checked with the normal `GET`
  both need; `HEAD` only when every source's claim is a removal check.
- **The crawl frontier is re-keyed** (A-50): the migration empties `CrawlFrontier` and `CrawlClaims`, so each website
  source's next crawl fetches every page in full once (no conditional requests, no `lastmod` skips).
