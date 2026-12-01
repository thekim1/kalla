- **The admin assistant's run and content-gap tools** (B-110, second part; admin design §18.4): `list_runs` (a source's
  runs newest first, paged by the route's `after` cursor), `get_run` (one run with its crawl report as JSON text cut at
  8,000 characters) and `get_content_gaps` (an assistant's content-gap report for `from` to `to`) run the queries of
  `GET /api/sources/{id}/runs`, `GET /api/runs/{id}` and `GET /api/assistants/{id}/gaps`, which moved out of the route
  lambdas unchanged. Each object comes with its admin UI path, and the level is that of the run's source and knowledge
  base, or of the assistant and the knowledge bases the report names. Arguments a route refuses with its 400 (a period
  ending before it starts or longer than 400 days, an unknown cursor) give the tool's `invalid_arguments`. Nothing
  calls the registry yet (B-109).
