- **A rendered page is one visit** (A-54): the page's main document takes the host's slot as before, and its own
  subrequests (data, uncached scripts and stylesheets) take none: they go as the browser issues them, each holding a
  connection of the host's cap (on the page's own host the page's own connection, one after another), bounded per page
  by `Render:MaxRequests` and `Render:MaxBytes`. When the page is done, its own host and every host its subrequests
  reached wait the full interval (`Crawl-delay` included) from then, so a `Crawl-delay` spaces pages, not the requests
  of one page. A host in back-off still gets its subrequests' slots one by one, a paused or blocked host is refused, and
  the guard, robots.txt, the method policy and the blocked-hosts list still apply to every subrequest. On a fixture
  single-page app at 1 request a second a page with 8 data requests renders in about 0.6 s instead of 7.8 s.
