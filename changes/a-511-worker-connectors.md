- **The worker's connectors become the library `Kalla.Worker.Connectors`** (#511, step 3): crawl, render, HTTP fetch,
  egress, hosts, robots, sitemaps, uploads, URL lists, malware scanning, deletion and their stores move out of
  `Kalla.Worker` into a class library that references only `Kalla.Worker.Core` among the worker's projects. The egress
  types (the crawl HTTP client, the egress guard, the DNS resolver) are internal to it, and an architecture test checks
  that no other worker assembly opens a raw socket, HTTP handler or Playwright. Same process, image and
  `Kalla.Worker.dll`, with Playwright's driver and libatomic still in the image; nothing to do for operators.
