- **A stale fetch no longer resets a page's failure count or ends a crawl claim** (#1519): when the platform takes a
  fetch back from a worker that is in fact still running it, the first execution's late success no longer resets the
  page's failure count after the second execution has counted a failure, and a crawl fetch whose attempts run out ends
  its claim and counts a failed seed in the same commit as its failed outcome, so a fetch that has lost its job writes
  neither. The page then keeps its failed outcome for the run, and the count towards `persistent-failure` stays exact.
