- 2026-12-16, user (main session, three questions with four alternatives each, #1529, #1545, and #1200 on
  2026-12-17): a partial index on the failed and dead jobs' `DedupKey` serves the lookup of a URL's fetch that failed
  for good (data-model §4.4, `IX_Jobs_DedupKey_Failed`); every transaction that writes a crawl run's row, frontier rows
  and claims takes them in that order (connectors §6.2 *Lock order*); and #1200's flaky test is diagnosed first (an
  unreachable robots.txt keeps its cause), then fixed by cause. The main session does all three on `fix/` branches,
  without an item (#1553, #1550, and #1557 for #1200).
