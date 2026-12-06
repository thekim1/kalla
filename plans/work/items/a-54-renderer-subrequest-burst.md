---
id: A-54
status: done
order: 160
waits-on: [A-44]
area: connectors
wave: "P2 wave 3: ingestion breadth"
---

# A-54 Renderer: a rendered page is one visit, its own subrequests a burst (connectors §8.3 *Politeness*; A-13) (#1422)

- **Do:** as connectors §8.3 *Politeness* (user, 2026-11-29): the main document is a `fetch` that takes the host's
  slot (§6.3); the page's own subrequests take no slot and go as the browser issues them, bounded per host by its
  connection cap and per page by `Render:MaxRequests` and `Render:MaxBytes`; when the page is done every host it sent
  a subrequest to gets `NextAllowedAt = greatest(NextAllowedAt, now() + interval)` (the interval includes
  `Crawl-delay`, which spaces visits, not subrequests); no burst on a host in back-off or paused (slots one by one, as
  before), a blocked host's refused; the guard, robots.txt, the method policy and the blocked-hosts list on every
  subrequest; cache hits and blocked requests cost nothing; `renderPerHost` unchanged; subrequest latencies feed
  `LatencyEwmaMs`. Every rendered host, municipal and external. Measured in A-13: ≈ 5.7 s a page at 1 req/s against
  ≈ 0.6 s in a browser.
- **Paths:** `src/Kalla.Worker*/**` (Connectors), `tests/Kalla.Worker.Tests/**`.
- **Done when:** on the fixture single-page app at 1 req/s a page renders in well under `Render:PageTimeout` with its
  subrequests not paced (page time measured again and recorded in `results/` beside A-13's); the next page on the
  host starts no earlier than the interval after the previous one finished; a `Crawl-delay` host spaces pages, not
  subrequests; a host in back-off gets no burst; a disallowed or blocked subrequest is still refused.
- **Waits on:** A-44.
- **Read:** connectors §6.3, §6.4, §8.3, §8.8; `results/a-item-a-13-live-…`.
