---
id: K-51
status: ready
order: 850
waits-on: []
area: live
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-51 Live: learning on umea.se from a local crawl of at most 300 pages (#137, a first #159)

- **Do:** the live part of to-verify #137 and a first live reading for #159, on the user's go-ahead of 2026-12-20: a
  crawl of at most 300 umea.se pages from a developer machine, umea.se as a municipal host, the web editors not told
  first (as A-19's e.umea.se crawl). No code changes.
  - A local stack (the FakeGateway stack) on a database with no profile for www.umea.se at the source's level (not the
    pilot set-up, which writes the manual profile); `Settings.Crawl.municipalHosts` `["www.umea.se"]` (10 requests a
    second, 4 connections; robots.txt respected; the default User-Agent).
  - A `crawl` source on www.umea.se with its sitemap and `maxPages` 300, fetched with **Fetch now** during the day. Stop
    and record it if the site answers 429 or 503 more than now and then.
  - **#137:** the learned profile field by field against `contracts/site-profiles/v1/www.umea.se.profile.json` and
    against the fixture-learned one; the pages that fell to `body`; the identity check's answers; the learning job's
    time.
  - **#159, first reading:** the spread of the empty-root rate, boilerplate share and text yield over the run's HTML
    observations; then a second **Fetch now** at least 7 days later on the same database, and its report's
    `siteProfiles` comparison (no drop expected; if there is one, what the re-learning did).
  - The database and its stored pages are dropped after the second run; only the results stay.
- **Paths:** `plans/work/results/k-51-137-*.md`, `plans/work/results/k-51-159-*.md`.
- **Done when:** both results are recorded with the commands, the figures and the dates of both runs.
- **Waits on:** nothing (the user's go-ahead is given).
- **Read:** to-verify #137 and #159; connectors §5.6, §6.6 (politeness); `docs/develop/local-development.md` (the local
  stack); the A-19 result in `plans/archive/work/results-to-v0.14.0.md`.
