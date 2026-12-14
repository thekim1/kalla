- **The frontier releaser measured on a frontier of umea.se's size** (#1476): over a whole crawl with two running runs,
  its tick's p95 (`rag.crawl.releaser.duration`) is 59–64 ms against the 500 ms budget, and 183–209 ms in the first
  tenth of a crawl, so no index or query changes. Known: a host where two running runs share many URLs is crawled far
  below its rate (#1528), and the orphan pass reads the whole `Jobs` table once per orphan (#1529).
