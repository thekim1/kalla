- **Site-profile learning** (A-45; connectors design §5.6): a `preview` job of kind `site-profile` learns the site
  profile of a (level, host) without one from 30-50 sitemap pages spread over its path sections, fetched through the
  host budget, and applies it as a `learned` version (sample, audit entry, `LastLearnedAt`/`NextLearnAfter`). A
  crawl's first sync on such a host enqueues it; `Crawl:LearnSiteProfiles` (default `true`) switches that off. The
  stage preview's before/after names a learned version as `learned`.
