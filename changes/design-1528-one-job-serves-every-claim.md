- **Plans:** connectors §6.2 step 4 says what the code does: one `fetch` job serves every released claim of its URL,
  and the orphan pass enqueues a job only for a URL whose released claims have none (#1528). The releaser's
  measurement is recorded again with every claim served in one job: each host keeps its full rate, p95 97–102 ms
  (to-verify row 196).
