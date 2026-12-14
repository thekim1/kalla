---
id: K-28
status: done
order: 630
waits-on: []
area: worker
wave: "Issue triage (user, 2026-12-12)"
---

# K-28 The frontier releaser's queries measured on a large frontier (#1476) (#1526)

- **Do:** the releaser runs every second while any crawl runs, and three of its queries read more than they need (#1476,
  from the review of A-51): `OpenLoadSql` reaches every claim of every running run, `ReleaseHostSql` cannot use the
  partial index on pending rows, `ReleasedUrlsSql` and `OrphanedSql` filter on a state no index holds. Measure first
  (to-verify row 196): a generated frontier of umea.se's size, about 14,000 claims over several hosts with two sources,
  `EXPLAIN (ANALYZE, BUFFERS)` of each query and `rag.crawl.releaser.duration`'s p95 against connectors §6.3's 0.5 s.
  Only if the numbers ask for it: the index (for example `CrawlClaims ("RunId") WHERE "State" <> 'idle'`) in a migration
  of its own, or the query changed to use an index that exists, and the measurement repeated.
- **Paths:** `src/Kalla.Worker.Connectors/**` (`PostgresCrawlStore`), `src/Kalla.Infrastructure/Persistence/**` (a
  migration, if needed), `tests/Kalla.Worker.Tests/**`, `plans/work/results/k-28-196-<slug>.md`; the index's lines in
  `plans/platform/data-model.md` (written by a design branch first, or listed as a design deviation).
- **Done when:** the result file's row has each query's time before (and after, when something changed) and the releaser's p95,
  with the four plans in the pull request's body, which the row links; with a change, the releaser's tests are green and
  the changed classes pass 10 repeats; without one, the issue is closed with the numbers. The result file answers row
  196 (a design session sets the row's status); the live crawl (A-L4) is where a different answer on the real site
  would show. Closes #1476.
- **Waits on:** nothing.
- **Read:** #1476; connectors §6.1 to §6.3; data-model (the crawl tables); A-51's pull request #1470.
