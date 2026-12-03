- **The crawl frontier is re-keyed** (A-50): the migration `SharedCrawlFrontier` turns every source's frontier row into
  that source's claim and keeps one frontier row per URL, with the most recently fetched response's facts. Nothing to
  do; crawls in progress during the upgrade finish as usual. `Settings.Crawl.freshnessHours` (default 12) is new and
  optional.
