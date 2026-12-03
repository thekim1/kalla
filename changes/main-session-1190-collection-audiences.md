- **Access over MCP on a knowledge base's Sharing tab** (#1190): a department administrator chooses which MCP clients
  may search a knowledge base over `/mcp`, by client (an `mcp-client` whose highest information class reaches the
  knowledge base's) or by a value of the user's `groups` claim. Until now these rows could only be written in SQL, so no
  MCP client could search anything. `PUT /api/collections/{id}/audiences` saves the list, audited as
  `collection.audience`; the knowledge base's detail lists `audiences` for its owning department.
