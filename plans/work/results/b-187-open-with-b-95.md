| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 187 | **Open: with B-95.** The same client questions against `/mcp` on Keycloak with one real MCP client; it needs the endpoint that B-95 builds. Blocks turning `/mcp` on in a deployment (postponed M1, the Keycloak part). From the SDK side (row 53): the challenge and metadata document work beside our JWT bearer, and the metadata's `resource` is the exact endpoint URI, which 2.4.0's docs say OAuth clients use as is. | – | 2026-11-30 |
