---
id: K-37
status: waiting
order: 710
waits-on: [K-30]
area: worker
wave: "Triage proposals (user, 2026-12-13)"
---

# K-37 A crawled page that fails for good counts towards persistent-failure, as a URL list's does (#1505)

- **Do:** connectors §5.4 and §13.1 (user, 2026-12-13): a crawled page whose fetch fails for good raises
  `Documents.ConsecutiveFailures` in its job's fenced terminal commit, as a URL list's page does after K-23 and K-30.
  That covers both crawl paths: the attempts used up in `CrawlSourceRunner.FetchAsync`, and the releaser's give-up
  in `CrawlSourceRunner.GiveUpAsync`. The counter is reset as today whenever the page is seen again. The deletion rule
  `persistent-failure` (`DeletionProposals`, ≥ 4 runs and ≥ 14 days unseen) then applies to crawled pages. Their
  `failedInRun` protection from `not-seen` stays.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`CrawlSourceRunner`, the terminal commit),
  `src/Kalla.Worker.Connectors/Connectors/**` where the crawl's failure paths are, `tests/Kalla.Worker.Tests/**`.
- **Done when:**
  - a test fails a crawled page for good in four runs over 14 days and gets a `persistent-failure` proposal;
  - a page seen again resets the count;
  - a give-up counts once, even when its job runs twice.

  The changed classes pass 10 repeats. Closes #1505 with K-30.
- **Waits on:** K-30 (the increment inside the fenced commit).
- **Read:** #1505; connectors §5.4, §13.1; K-23's pull request #1497; K-30.
