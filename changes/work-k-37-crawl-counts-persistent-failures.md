- **A crawled page that fails for good counts towards persistent-failure** (#1505): a crawled page whose fetch answers
  a server error or times out until its attempts run out, or whose fetch the crawl gives up on, now raises its
  document's failure count as a URL list's page does, once per failing fetch and in the same commit as its outcome. A
  page that keeps failing for four runs and 14 days becomes a `persistent-failure` deletion candidate; a page seen
  again starts its count over.
