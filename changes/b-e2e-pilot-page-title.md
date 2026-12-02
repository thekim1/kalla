- **Browser tests survive the shared runner's network changes** (#1272): Chromium failed requests in flight with
  `net::ERR_NETWORK_CHANGED` whenever the other runner's job changed Docker networks, so pages showed "The server cannot
  be reached" and the pilot journey failed at random steps. The specs now send the admin UI's GETs through Playwright,
  load a page or the sign-in form again when a network change took it, and write failed requests and page errors to the
  test output.
