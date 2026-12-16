- 2026-12-16, user (main session, one question with four alternatives, #1528): #1528's slowdown was K-28's
  simulation, not the engine. A `fetch` job serves every released claim of its URL (A-51); connectors §6.2 step 4,
  which #1508 wrote as one claim per job with the others left to the orphan pass, is corrected to the code. The
  simulation is fixed on a `fix/` branch (#1548) and run again, with its result recorded for row 196. No item.
