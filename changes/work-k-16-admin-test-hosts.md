- **The admin's query embedding takes the `Retrieval` limits** (#1273): the test panel and the retrieval test now read
  `Retrieval:AttemptTimeout` and `Retrieval:TotalTimeout` as kalla-api does, instead of the built-in 1.5 s and 2 s that
  no configuration reached. The defaults are unchanged.
