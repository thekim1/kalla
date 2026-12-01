- **The admin assistant's cost and access tools** (B-110, last part; admin design §18.4): `get_object_costs` (one
  assistant's or one knowledge base's cost for a period, `kind` picking the route; a knowledge base's cost for its
  owning department only), `get_cost_report` (the cost report of the user's departments with the route's period,
  department and kind filters; `Manage`) and `explain_access` (why an assistant is or isn't available to a client and a
  subject; `Manage`) run the queries of `GET /api/assistants/{id}/costs`, `GET /api/collections/{id}/costs`,
  `GET /api/costs` and `POST /api/access/explain`, which moved out of the route lambdas unchanged. Cost results are
  `internal` at least; a `rag-editor` gets `get_object_costs` but not the report or explain access. With these the
  registry holds the twelve tools of §18.4. Nothing calls it yet (B-109).
