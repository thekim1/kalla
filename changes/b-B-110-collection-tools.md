- **The admin assistant's knowledge base tools** (B-110, first part; admin design §18.4): `list_collections` (`view`
  mine, shared or all, and `q`), `get_collection` and `list_sources` run the queries of `GET /api/collections`,
  `GET /api/collections/{id}` and `GET /api/collections/{id}/sources`, which moved out of the route lambdas unchanged.
  A department a knowledge base is shared with gets its shared summary only from `get_collection`, as from the route,
  and no sources (`not_found`). Results hold at most `limit` rows with the total, every knowledge base, source,
  linking assistant and latest run with its admin UI path, and the level of the objects returned. Nothing calls the
  registry yet (B-109).
