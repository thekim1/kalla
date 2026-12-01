- **The admin assistant's tool registry and its first three tools** (B-108, admin design §18.3, §18.4):
  `AdminToolRegistry` in `Kalla.AdminApi` lists the tools a user may call (`AdminToolPolicy`, the routes' policies
  from the permission matrix, sorted by name) and calls one by name in the user's own request: arguments checked
  against the tool's closed JSON Schema (`invalid_arguments`), a refused or unknown name `denied` with event 6006
  through the routes' throttle, an object outside the user's departments `not_found`. `get_overview`,
  `list_assistants` and `get_assistant` run the queries of `GET /api/overview`, `GET /api/assistants` and
  `GET /api/assistants/{id}`, which moved out of the route lambdas unchanged, and return at most `limit` rows (20, at
  most 50) with the total, instructions cut at 8,000 characters, every object with its admin UI path, the level of
  the objects returned and their links. Nothing calls the registry yet: the loop and its routes follow (B-109).
