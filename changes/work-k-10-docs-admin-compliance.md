- **Admin and compliance pages** (K-10): `docs/admin-assistant.md` (what the admin assistant can look up and propose,
  what it sends to the model and what is kept, switching it on, its cost, limits, metrics and failures) and
  `docs/tools.md` (the hosted MCP server on Compose, Portainer and Kubernetes, the tool identity's sign-in,
  registering a server, approvals, grants, drift, the Entra certificate's renewal, and `/mcp` for MCP clients) are new,
  gathered from the production setup, the runbook, `how-it-works.md`, `portainer.md` and `kubernetes.md`.
  `how-it-works.md` describes `/mcp` as built (`search_knowledge` and `list_collections`), and adds skills and
  tools; `admin-assistant.md` says the handbook search is off by default. `security-events.md` lists only the 5014 `SourceKind` emitted
  (`tool_result`), drops the reason `skill_audience`, names 6005's *Stay signed in* and points each alert to its page.
  `accessibility-statement.md` gives the tested pages, themes and widths as of 2026-12-03. `keycloak.md` says that an
  MCP client is registered through the admin API, since the admin UI still shows the type as *Later*.
