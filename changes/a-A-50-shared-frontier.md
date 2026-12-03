- **One request for every crawl source** (A-50): the crawl frontier is shared by every source of a level, one row per
  URL with the last response's facts (`CrawlFrontier` keyed by level and URL hash), and each source's run claims its
  URLs (`CrawlClaims`: run, depth, leaf, listing and removal-check flags, the path form found, the claim's state). Two
  sources crawling one site send one request per page; the other source's documents are served from that response, and
  their run items say `fetch.shared`. A URL fetched in the last `Settings.Crawl.FreshnessHours` (12) is served without
  a request, except in manual and revalidating runs. A removal check rides on another source's `GET` of the URL, and is
  a `HEAD` only when every open claim on the URL is one. Each run's page count stays exact.
