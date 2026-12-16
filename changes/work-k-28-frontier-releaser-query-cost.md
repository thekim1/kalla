- **The frontier releaser measured on a frontier of umea.se's size** (#1476): over a whole crawl with two running runs,
  its tick's p95 (`rag.crawl.releaser.duration`) is about 97 ms against the 500 ms budget, and about 220 ms in the first
  tenth of a crawl, so no index or query changes. Each host keeps its full rate where the two runs share URLs: one
  `fetch` job serves every claim of a URL (#1528 came from a simulation that served one claim per job). Known: the
  orphan pass reads the whole `Jobs` table once per orphan, which comes only from a failed or lost job or a claim its job
  passed over (#1529).
