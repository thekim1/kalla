- **The tool hub's connection layer** (B-89, tools design §4.1–§4.4, §4.6): the library `src/Kalla.Tools`, run in
  process by the chat role of kalla-api and by kalla-admin (never the worker). One pooled MCP client per tool server and
  config version (Streamable HTTP only, no client capabilities, no redirects, recreated after a closed transport or a
  session 404, closed after 10 minutes idle, at most `Tools:MaxPooledClients`, default 50); the tool identity
  `kalla-tools` asks the OIDC authority (`Tools:Authority`, default `Oidc:Authority`) for a client-credentials token per
  server scope, signed with the certificate `Tools:CertificatePath` when it is mounted, otherwise with the client secret
  `Tools:ClientSecret`; a server's host must resolve into `Tools:HostedNetworks` (the `mcp` network) on every
  connection; every connection re-lists the tools and holds back a tool whose definition changed or vanished (event
  5012 and a row in `audit."ToolDefinitionObservations"`); a refused credential or a failed token is event 5013 and no
  request. Readiness fails while an active server needs the credential and there is none, or the certificate expires
  within 7 days. The policy snapshot now carries the tool servers, tools and their pinned definitions. The Keycloak dev
  realm gains `kalla-tools`, `kalla-mcp-kommun` (client role `Tools.Invoke`) and the client scope `kalla-mcp-kommun`,
  and `deploy/keycloak/rag-additions.tools.json` holds the same rows for a shared realm; the AppHost wires them.
  `FakeMcpServer` in `Kalla.TestKit` is the tool server of the tests.
