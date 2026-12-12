- **Crawling: one releaser paces every source on a host** (A-51): the worker releases crawl fetches from one shared
  releaser instead of each source topping up its own hosts. A host never holds more than its rate × 2 seconds of
  fetches at once, whichever sources crawl it; removal checks go first, then a manual run's pages, then the shallowest.
  Sources that crawl the same page share one fetch: one request serves them all. A scheduled crawl outside its night
  window shows "Waiting for crawl window" and when it opens on the run and source pages. `Crawl:FetchBatchPerHost` is
  gone; no deployment set it.
- **Crawling: a new site's `Crawl-delay` holds from its first request** (#1423): its robots.txt was read before the site
  had a pacing record, so the delay was lost and the first requests ignored it.
