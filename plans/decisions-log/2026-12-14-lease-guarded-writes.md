- 2026-12-14, user (main session, one question with four alternatives, #1519): the failure count's reset on a seen
  page checks the job's lease in the same statement, and a crawl's abandon commits in the fenced terminal commit as the
  give-up already does, so a reclaimed stale execution writes nothing (engine design §7.5). Item K-39.
