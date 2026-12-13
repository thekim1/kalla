---
id: K-37
status: waiting
order: 710
waits-on: [K-30]
area: worker
wave: "Triage proposals (user, 2026-12-13)"
---

# K-37 A crawled page that fails for good counts towards persistent-failure, as a URL list's does (#1505)

- **Do:** connectors §5.4 and §13.1 (user, 2026-12-13): every crawled page that fails for good raises
  `Documents.ConsecutiveFailures`, as a URL list's page does. A terminal failure (403, soft 404, challenge, failed
  render) already does, through `DocumentIngest` (`:151`). Two crawl paths don't: the transient attempts used up in
  `CrawlSourceRunner.FetchAsync` (a 5xx or a time-out to the end, `:~378`), and the releaser's give-up in
  `CrawlSourceRunner.GiveUpAsync` (`:330-352`). Both raise it in the job's fenced terminal commit (K-30). The
  counter is reset as today whenever the page is seen again (`EngineStore.cs:153`, `:177`). The `failedInRun`
  protection from `not-seen` stays.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`CrawlSourceRunner`, the terminal commit),
  `tests/Kalla.Worker.Tests/**`.
- **Done when:** tests show that:
  - a crawled page answering 5xx until its attempts run out, in four runs over 14 days, gets a `persistent-failure`
    proposal (no proposal today);
  - a page the releaser gives up on counts once per give-up, even when its job runs twice;
  - a page seen again resets the count.

  The changed classes pass 10 repeats. Closes #1505 with K-30.
- **Waits on:** K-30 (the increment inside the fenced commit).
- **Read:** #1505; connectors §5.4, §13.1; K-23's pull request #1497; K-30.
