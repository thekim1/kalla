# kalla-mcp-example

A hosted MCP server for Källa's tool hub, made from the template `kalla-mcp-server` (Källa's tools design §8.1). Källa
reaches it only from its in-process tool hub, with an app-only token; it is never a public endpoint.

| | |
|---|---|
| Owner team | *(fill in)* |
| System owner per tool | `get_opening_hours`: *(fill in; the sample tool, remove it)* |
| Wrapped systems | none *(list each system, its address and port: they become the server's egress rule)* |
| Data level | public *(the highest level of any result; no personal data)* |
| Repository | *(this repository's URL)* |

## Conventions (Källa's tools design §8.1)

- **Transport:** `MapMcp("/mcp")`, stateless Streamable HTTP; no session, no legacy SSE.
- **Auth:** a JWT for this server only (`aud` = `kalla-mcp-example`, Entra: `api://kalla-mcp-example` and `Mcp:TenantId`),
  app-only, with the role `Tools.Invoke` in `roles`, which only Källa's tool identity `kalla-tools` holds. Anything
  else is 401 or 403. `Mcp:Authority` is the identity provider (Keycloak: the realm URL).
- **Tools:** one `[McpServerToolType]` class per area under `Tools/`, every tool `ReadOnly = true`, not destructive,
  idempotent, closed-world, with structured content (`ToolConventionTests` fails otherwise).
- **Input schemas:** every object schema `"additionalProperties": false`, array items not nullable (`string[]`, not
  `string?[]`), optional parameters omitted rather than `null`. `AddKallaMcpServer` closes what the SDK derives from
  the parameters (`string? area = null` is advertised as an optional `"type": "string"`), and `ContractTests` checks
  the advertised schemas: Källa counts an open object as free text (tools design §5.4).
- **Descriptions:** Swedish, at most 600 characters, what the tool does and when to use it; no instructions about other
  tools, no URLs; a description on every parameter; enums for closed value sets (`ContractTests` lints them).
- **Output:** a structured result and its text mirror, at most 64 KiB, no personal data; each result names its data
  source and validity date. **Errors:** business errors are `isError` results with a short Swedish text, never a stack
  trace; schema-invalid arguments are refused before the tool runs (`ToolCallGuard`).
- **Observability:** OpenTelemetry (set `OTEL_EXPORTER_OTLP_ENDPOINT`), `/health/live`, `/health/ready`, `/version`,
  JSON logs outside Development; tool arguments are never logged.

## Källa's shared projects

`src/Kalla.Mcp.Hosting` (`AddKallaMcpServer`, `MapKallaMcp`, the JWT check, `ToolCallGuard`, `ToolResults`, the service
defaults) and `src/Kalla.Mcp.Testing` (the contract, auth, golden-file and convention test helpers; the golden check
hashes with Källa's own `ToolDefinitionHash` and `CanonicalJson`, in `Domain/`) are copies of Källa's projects, from the
release named in `KALLA_VERSION`. Leave them as they are: to move to a newer Källa, generate a server from that
release's template and copy the two folders and `KALLA_VERSION` over.

## The golden file and a release

`contracts/tools.golden.json` is the server's `tools/list`, and the file the owner **pre-registers** in Källa's admin
before deploying a release that changes a definition (one platform admin approves it). `ContractTests` fails while the
server's list differs from it; after a deliberate change, rewrite it and review the diff:

```bash
KALLA_MCP_UPDATE_GOLDEN=1 dotnet test --solution Kalla.Mcp.Example.slnx --filter-method "*Tools_list_equals_the_golden_file"
```

Each tool is also called with `tests/Kalla.Mcp.Example.Tests/GoldenExamples.json` (the arguments and the expected result
or `isError` text). A release that changes no definition needs nothing from Källa. A breaking schema change ships as a
new tool name (`get_opening_hours_v2`) next to the old one. Versions are SemVer: `-p:Version=X.Y.Z` sets the image's
and `serverInfo.version`.

## Build, test, run

```bash
dotnet test --solution Kalla.Mcp.Example.slnx
dotnet run --project src/Kalla.Mcp.Example --Mcp:Authority=http://localhost:8080/realms/kalla
dotnet publish src/Kalla.Mcp.Example -c Release -t:PublishContainer   # chiseled, non-root image
```

Use SDK 10.0.1xx or 10.0.403 and later: on 10.0.401, `dotnet test` reports "Zero tests ran" for this version of
Microsoft.Testing.Platform.

## Run book

*(fill in: who is on call, how to roll back to the previous image digest, what to do when Källa reports a definition
drift for this server, and how each wrapped system is reached.)*
