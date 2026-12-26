# Platform repository, build and deployment: detailed design

Covers the repository, build conventions, projects, local development, images, production
Compose, release bundle, CI/CD, observability, Kubernetes and the ordered P0 checklist. Builds on [`../archive/area-plans/platform.md`](../archive/area-plans/platform.md)
§1, §2, §7, §10, §11 and [`data-model.md`](data-model.md) (roles, `init.sql`/`app-roles.sql`, migration service, Redis
prefix, partitions, Swedish search). Choices the plans left open and contradictions found are in §12; what the simplification pass removed is in §13
(archived).

**Rule**: copy the gateway (Fors, https://github.com/thekim1/fors; the first copies were taken at commit `e25b491`,
release 0.8.5) wherever it fits. Every file below is
marked **copy** (as-is apart from names), **adapt** (same structure, our content) or **new**. Versions marked
*to verify* could not be checked against the gateway or the NuGet check in
[`../../platforms/kernel-memory-and-dotnet.md`](../../platforms/kernel-memory-and-dotnet.md) §5 (NuGet, 2026-10-29).

## 1. Repository layout

Code lives in this repository (`thekim1/kalla`): the tree below sits at the repo root beside
`plans/`, `platforms/` and the numbered design documents, `docs/` holds the operations documents (the
stakeholder report of October 2026 is history in `plans/archive/docs/`), and `verify.yml` ignores changes under
`plans/**`, `platforms/**` and the root `*.md` files. Solution `Kalla.slnx` (gateway: `Fors.slnx`),
namespaces and assembly names `Kalla.*`, image repositories `ghcr.io/thekim1/kalla/<service>`, Compose project `kalla`.

```
.editorconfig  .gitattributes  .gitignore  global.json  Directory.Build.props  Directory.Build.targets
Directory.Packages.props  dotnet-tools.json  aspire.config.json  Kalla.slnx  README.md  CHANGELOG.md
.githooks/pre-commit                 admin UI lint (copy) + parser ruff check (new)
.github/workflows/                   verify.yml parser.yml release.yml entra.yml perf.yml evaluation.yml audit.yml e2e.yml pages.yml; P2, not built: deploy-e2e.yml flake-hunt.yml scale.yml parser-robustness.yml (§8.1)
src/
  Kalla.Domain/                    entities, classification, IAccessPolicy, ports (IRetriever, IBlobStore, IKeyProvider, IJobQueue, IReranker)
  Kalla.Retrieval/                 search core (keyword/vector candidates, RRF, dedup, diversity, coverage; knowledge design §2.1) and `SwedishDecompounder` (`sv_SE` word list shipped as files, used by the worker too), shared by the knowledge API, the evaluator (processing design §13.5) and the admin test panel
  Kalla.Answering/                 knowledge core (KnowledgeService without HTTP) and chat answer core (RagAnswerStrategy, PromptBuilder, TokenBudget, Condenser, AnswerFilter, CitationEmitter, LanguageGuess); referenced by Api and AdminApi only (never the worker), so the test panel runs the real chat path (admin design §2.1) and the admin runs the P2 answer-level judge (`answers` runs) and the P2 skill gate; P2: AgentAnswerStrategy, AgentPromptBuilder, BuiltInTools, ToolCallStreamParser, SkillFileCache (tools design §2.1)
  Kalla.Pipelines/                 fixed pipeline templates per source type, versioned parameter sets, validator, per-stage cache keys, re-processing plan (every document in P1; from effect tags in P2, weakness review §1) (admin + worker; engine design §4)
  Kalla.Infrastructure/            RagDbContext, queue + LISTEN/NOTIFY, config-version monitor, `IRateLimitStore`/`ISharedCache` (in-memory; Redis from P2) and RedisKeys, Postgres admin session store, gateway client, blob stores, key providers, SecurityEvents
  Kalla.ServiceDefaults/           copy of the gateway's (OpenTelemetry, health, ShutdownDrain, WebDefaults, problem responses)
  Kalla.Api/                       data plane: Knowledge, Chat, MCP endpoint groups (Rag:Roles)
  Kalla.Worker/                    ingestion host: the process, its composition (`Program.cs`), the dispatcher and maintenance; one process and one image, `Kalla.Worker.dll`
  Kalla.Worker.Core/               (#511) the bottom of the worker's libraries: job contracts, `Db`, media types and sniffing, `DailyRun`
  Kalla.Worker.Processing/         (#511) the processing stages and the parser client (`Processing/`, `Parsing/`)
  Kalla.Worker.Connectors/         (#511) crawl, render, HTTP and egress, uploads, malware scanning; the only library that may send raw HTTP, its egress types `internal`
  Kalla.Worker.Engine/             (#511) runs, the index writer and the chunk-set store, commands (`Engine/`, `Commands/`)
  Kalla.Worker.Evaluation/         (#511) the retrieval evaluator (recall/MRR through Kalla.Retrieval), question generation and preview
  Kalla.Worker.Libraries.globalconfig  (#511) turns CA1515 on in the five libraries; each lists the types that stay public in its `PublicSurface.cs`
  Kalla.AdminApi/                  control plane BFF; serves admin-ui/dist as wwwroot
  Kalla.MigrationService/          one-shot migrator, app-roles.sql, dev seeder
  Kalla.FakeGateway/               OpenAI-compatible fake gateway (chat, 1024-dim embeddings, residency headers, catalog)
  Kalla.AppHost/                   Aspire orchestration
  Kalla.Mcp.Kommun/                P2 wave 3: the first hosted MCP server, `kalla-mcp-kommun` (tools design §8.1, §8.5)
  Kalla.Mcp.Evenemang/             K-54: the second hosted MCP server, `kalla-mcp-evenemang`, the holiday calendar (tools design §8.6)
  Kalla.Mcp.Hosting/               P2 wave 3: shared plumbing of hosted MCP servers (`AddKallaMcpServer`, the server's JWT check, `ToolCallGuard`, `ToolResults`; tools design §8.1)
  Kalla.Mcp.Testing/               P2 wave 3: shared contract, auth, golden-file and convention test helpers for hosted MCP servers (tools design §8.1)
  Kalla.Tools/                     P2: tool hub library (IToolHub), hosted in-process by Kalla.Api's chat role and by Kalla.AdminApi (skill gate, discovery, drift polling): registry snapshot, MCP client, credential resolver, policy re-check, audit (tools design §2.1)
  admin-ui/                          Vue 3 + Pinia + Vue Router, design system copied from the gateway
  parser/                            Python sidecar (FastAPI + Docling), own Dockerfile, own tests
contracts/pipeline/v2/               definition.schema.json (template id + parameter set, engine design §3.1)
contracts/parser/v1/                 convert-request, convert-result, inspect-result, info, error, ner-request, ner-result (.schema.json; generated by the parser, checked in CI; parser design §7, NER §7.8)
contracts/skill/v1/                  manifest.schema.json (`kalla.json` skill manifest, tools design §3.2)
contracts/admin/v1/                  error-codes.json (admin API error codes; CI checks the UI's texts cover every code, admin design §4.1)
images/
  postgres/Dockerfile                stock pgvector image (digest-pinned) + PGDG `pgbackrest` package and `pgbackrest.conf` (§5.2)
  renderer/Dockerfile                Playwright run-server + Chromium (connectors design §8)
  clamav/Dockerfile                  ClamAV + freshclam updating directly from database.clamav.net (decided: no mirror, §5.5); clamd.conf, freshclam.conf, test.sh (image test)
templates/mcp-server/                P2 wave 3: `dotnet new kalla-mcp-server` template, packaged as `Kalla.Templates`, minimal with one sample tool, carrying copies of `src/Kalla.Mcp.Hosting` and `src/Kalla.Mcp.Testing` (the shared server and test plumbing, user 2026-11-30) (tools design §8.1; stream b's). The first server is not generated into here: it is `src/Kalla.Mcp.Kommun` with `tests/Kalla.Mcp.Kommun.Tests` (user, 2026-11-29)
infra/entra/                         Bicep (Graph extension) for RAG's own app registrations, applied by entra.yml (§8.1)
tests/
  Directory.Build.props              copy
  Kalla.TestKit/                   TestPostgres (stock pgvector image), TestSecrets, TestClock, FakeLogs (helpers over `Microsoft.Extensions.Diagnostics.Testing`'s log capture), TestCategory (copy + adapt); `FakeMcpServer` (P2, tools design §11.2)
  Kalla.Domain.Tests/              access policy, classification, residency matrix, cache keys
  Kalla.Api.Tests/                 WebApplicationFactory + FakeGateway: chat, knowledge, keys, fail-closed config
  Kalla.Worker.Tests/              pipeline stages (golden fixtures), site profiles (umea.se regression corpus), queue, SSRF guard, ClamAV client
  Kalla.AdminApi.Tests/            BFF, OIDC claim mapping (copy of OidcClaimMappingTests), audit, outbox
  Kalla.Tools.Tests/               P2: tool hub (normaliser, resolvers, drift, policy re-check; tools design §11.1)
  Kalla.Pipelines.Tests/           parameter validation, cache keys, re-processing plan, template validity (engine design §19)
  Kalla.Retrieval.Tests/           fusion, diversity, coverage, section assembly, query normalisation, SwedishDecompounder cases (knowledge design §16.1)
  Kalla.IntegrationTests/          migrations, DatabaseRoleTests, SwedishTextSearchTests (a decompounded part matches through Postgres), RunItems partitions, job dedup, retrieval statements
  Kalla.ContractTests/             worker parser client vs parser image (golden responses)
  e2e/                               Playwright TypeScript browser tests (copy of the gateway's setup)
  evaluation/smoke/                  fixture collection (documents) + 30 questions, used by CI
  fixtures/                          documents for parser and node tests (Swedish PDFs, DOCX, scanned pages); `processing/`, `pii/` (processing design §17); `umea/` (≈ 20 saved umea.se pages, HTML and PDF: the site-profile regression corpus, simplification pass §13.2)
  Kalla.Benchmarks/                BenchmarkDotNet, local only (not in the solution): Retrieval, PostgresRetrieval, ChatStream, ChatTurn (chat design §16.2), Access and Ingestion benchmarks, baselines in `results/` (knowledge design §11)
benchmarks/
  release-test/                      R1 test: k6 chat streams during crawl + OCR (from the gateway's benchmarks/compare/k6); chat overhead run (k6/chat.js, FakeGateway, chat design §16.2)
deploy/
  compose.rag.yaml                   the one Källa service file: kalla-bootstrap, kalla-postgres, kalla-migrate, the services and the profiles `clamav`, `render`, `openwebui` and `proxy`; Compose runs it directly and `portainer/build-stack.sh` merges it into the Portainer stack (§7.1). Open WebUI (profile `openwebui`): env of chat design §4.3 (title, tag and follow-up generation off; fixed `WEBUI_BANNERS` input warning, weakness review §4), feedback pruning through its HTTP API; chat-copy retention is open item W2, decided within the DPIA G1 (chat design §13.3)
  compose.backup.yaml                overlay: WAL archiving and pgBackRest inside kalla-postgres, the `backup` network, the upload copy `rag-upload-backup` (§7.4)
  compose.hardened.yaml              overlay: fixed subnets for the host firewall, the ingestion slice, the CPU weights, the restart-unhealthy labels, the renderer's seccomp profile (§6.1, §6.2)
  compose.host-24g.yaml              overlay for the 24 GB host profile (§6.2)
  compose.clamav-conf.yaml           overlay that mounts the ClamAV confs kalla-bootstrap writes (§5.5)
  compose.ingestion-remote.yaml      P2, not built: overlay for a separate ingestion host
  compose.rolling.yaml               overlay: b slots for kalla-api and kalla-admin (`init-deployment.sh --rolling`)
  init-deployment.sh  rolling-update.sh  build-release-bundle.sh       init-deployment.sh writes `deploy/.env` (§7.1)
  backup-postgres.sh  restore-pitr.sh  backup-uploads.sh  escrow-keys.sh
  backup-stack.sh  restore-stack.sh  (the Portainer stack's backup and restore, §7.4)
  postgres/                          init.sql, app-roles.sql, pg_hba.conf, postgresql.conf, test.sh (image test)
  pgbackrest/                        pgbackrest.conf (copied into `kalla/postgres`), repo.conf.example (the repository settings kalla-bootstrap writes; §7.4)
  redis/                             P2, not built: redis.conf, users.acl.example (first multi-host deployment)
  proxy/                             nginx.conf.example (an operator's own reverse proxy: one slot, or both with the lines marked `#rolling`), nginx.portainer.conf.template (the nginx.conf of `kalla-proxy`, profile `proxy`, which kalla-bootstrap writes from it)
  otel/                              collector-siem.example.yaml (security category), collector-kalla.example.yaml (operational pipeline, §9)
  host/                              install.sh, rag-ingestion.slice, docker-user-firewall.sh + rag-firewall.service/.timer (egress per network, no connections to the host, §6.1), rag-backup, rag-backup-status and rag-upload-backup services and timers (§7.4), restart-unhealthy.sh + rag-restart-unhealthy.service/.timer (§5.5), cert-expiry.sh + rag-cert-expiry.service/.timer (internal certificates within 60 days, #705)
  kubernetes/                        base/, components/, example/, create-secrets.sh, deploy.sh, sync-config.sh (§10)
  keycloak/                          RAG's realm additions for the shared Keycloak, the standalone realm, examples (§4.2)
  openwebui/                         start-with-sign-in.py (Open WebUI's entrypoint), feedback-key-setup.py
  empty/                             an empty directory: the default of compose.rag.yaml's optional host directories (§7.1)
  portainer/                         bootstrap.sh (`kalla-bootstrap`: the one bootstrap of every deployment form), build-stack.sh, stack-header.txt, compose.portainer.yaml (generated: the gateway and Källa as one stack), stack.env.example, integration-manifest.json (§7.1)
  tests/                             compose-init.sh, compose-bootstrap.sh, kubernetes-secrets.sh, pilot-stack.sh, compose-rolling-e2e.sh, release-smoke.sh, portainer-{boot,upgrade,rerun,hosts}.sh
dev/keycloak/fors-realm.json          realm `fors` with the gateway's claims + rag-* roles
docs/                                README (the index by reader; Decisions "Documentation by reader"), introduction,
                                     how-it-works, compose-quick-start, production-setup, portainer, kubernetes, keycloak,
                                     optional-components, network-and-ports, runbook, backup-and-restore,
                                     secrets-and-certificates, upgrade-guide, zero-downtime-updates, admin-assistant,
                                     tools, costs, public-records, security-events, accessibility-statement
  develop/                           local-development, ci-runner (out of Help and the release bundle)
scripts/Start-Dev.ps1  scripts/Start-E2E.ps1
```

`site/` is the product page and the operators' documentation as a website, built and published to GitHub Pages by
`pages.yml` (adapted from the gateway's; Decisions "Product names").

| Gateway file | Here | Mode | Change |
|---|---|---|---|
| `global.json` | same | copy | – |
| `Directory.Build.props` | same | adapt | `<Product>Källa</Product>`; same suppressions |
| `Directory.Build.targets` | same | copy | same `KallaServiceContainer` opt-in and digest-pinned base image |
| `Directory.Packages.props` | same | adapt | §2.2 |
| `.editorconfig`, `.gitattributes` | same | copy | `.gitattributes` adds `images/**` and `src/parser/**/*.sh` |
| `dotnet-tools.json` | same | copy | `dotnet-ef` 10.0.12 |
| `aspire.config.json` | same | adapt | path `src/Kalla.AppHost/Kalla.AppHost.csproj` |
| `tests/Directory.Build.props` | same | copy | TestKit name |
| `src/*.ServiceDefaults/*` | `Kalla.ServiceDefaults` | copy | `TelemetryName = "Kalla"` |
| `src/*.FakeLlm/FakeLatency.cs` | `Kalla.FakeGateway` | copy | rest new (§4.3) |
| `src/*.MigrationService/*` | `Kalla.MigrationService` | adapt | `RunItems` partition maintenance (data-model §10) |
| `src/*.AppHost/Program.cs` | `Kalla.AppHost` | adapt | §4.1 |
| `scripts/Start-Dev.ps1`, `Start-E2E.ps1` | same | adapt | wait for `admin-ui`; volume `kalla-e2e-postgres` |
| `dev/keycloak/fors-realm.json` | same name (Keycloak's directory import needs `<realm>-realm.json`) | adapt | §4.2 |
| `deploy/*` | `deploy/*` | adapt | §6, §7 |
| `.github/workflows/*` | same names | adapt | §8; `pages.yml` builds `site/` |
| `.githooks/pre-commit` | same | adapt | adds parser lint |
| `src/admin-ui/{.npmrc,eslint.config.js,tsconfig*.json,tailwind.config.cjs,vite.config.ts}` | `src/admin-ui/` | copy | port 5174 |
| `src/admin-ui/src/styles/*`, `components/ui/*`, `components/layout/*`, `scripts/subset-icons.py` | same | copy | design system (§2.4) |
| `tests/e2e/{playwright.config.ts,helpers.ts,package.json,.npmrc}` | `tests/e2e/` | adapt | – |

## 2. Build conventions

### 2.1 .NET

| Setting | Value | Source |
|---|---|---|
| SDK | `10.0.100`, `rollForward: latestFeature`; CI installs `10.0.401` | `global.json`, `verify.yml` |
| Test runner | Microsoft.Testing.Platform, xUnit v3, Shouldly | `global.json`, `tests/Directory.Build.props` |
| Language | `net10.0`, `LangVersion latest`, `Nullable enable`, `ImplicitUsings enable`, `InvariantGlobalization false` | `Directory.Build.props` |
| Warnings | `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`, `EnforceCodeStyleInBuild`, `GenerateDocumentationFile` (for IDE0005); same `NoWarn` list with one reason each | `Directory.Build.props` |
| Raised rules | CA2016, CA1848, CA1873, CA1304–CA1311, CA5394 as warnings (= errors) | `.editorconfig` |
| Packages | `ManagePackageVersionsCentrally`, `CentralPackageTransitivePinningEnabled=false` | `Directory.Packages.props` |
| Version | `0.0.0-local`; release overrides `-p:Version` from the tag | `Directory.Build.props`, `release.yml` |
| Containers | SDK container publish (`-t:PublishContainer`), **no Dockerfiles for .NET**; base `mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra@sha256:d423…00a8` (Microsoft's rebuild of 2026-12 with libc6 2.39-0ubuntu8.13), user 1654 | `Directory.Build.targets` |
| Aspire | AppHost SDK `Aspire.AppHost.Sdk/13.6.5` (the gateway's too), `AspireUseCliBundle`, stays on the 13.6 family together with the gateway | AppHost csproj, `docs/upgrade-guide.md` |

### 2.2 Initial `Directory.Packages.props`

| Group | Package | Version | Status |
|---|---|---|---|
| Aspire AppHost | `Aspire.Hosting.Docker`, `.PostgreSQL`, `.Redis`, `.JavaScript` | 13.6.5 | gateway |
| | `Aspire.Hosting.Keycloak` | 13.6.5-preview.1.26559.7 | gateway |
| | `CommunityToolkit.Aspire.Hosting.Ollama` | 13.6.0 | gateway (optional local BGE-M3, §4.4) |
| | `MessagePack` | 2.5.307 | gateway (GHSA pin) |
| | `Aspire.Hosting.Python` | 13.6.5 | checked in Stage 0 (2026-10-07 release; only for `Parser:Mode=local`, §4.1) |
| Runtime (gateway) | `Microsoft.Extensions.Http.Resilience`, `Microsoft.Extensions.ServiceDiscovery` | 10.11.0 | gateway |
| | `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Extensions.Hosting` | 1.19.1 | gateway |
| | `OpenTelemetry.Instrumentation.AspNetCore`, `.Http`, `.Runtime` | 1.19.0 | gateway |
| | `Microsoft.Extensions.Hosting`, `Microsoft.EntityFrameworkCore.Relational`, `.Design`, `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`, `.OpenApi`, `.Authentication.JwtBearer`, `.Authentication.OpenIdConnect` | 10.0.16 | gateway |
| | `Microsoft.Bcl.Cryptography` (transitive via `Microsoft.IdentityModel.Tokens`, which asks for 10.0.2; referenced by the projects that bring IdentityModel in) | 10.0.16 | gateway (GHSA-jhxf-6qff-p2jg) |
| | `Npgsql.EntityFrameworkCore.PostgreSQL` | 10.0.3 | gateway |
| | `Aspire.Npgsql.EntityFrameworkCore.PostgreSQL`, `Aspire.StackExchange.Redis` | 13.6.5 | gateway |
| | `Scalar.AspNetCore` | 2.18.0 | gateway |
| Vectors | `Pgvector` / `Pgvector.EntityFrameworkCore` | 0.3.2 / 0.3.0 | NuGet-checked; dependency ranges admit Npgsql EF 10.0.3 (Stage 0); EF 10 compatibility test in P0 #6 |
| | `CommunityToolkit.VectorData.PgVector`, `Microsoft.Extensions.VectorData.Abstractions` | 1.0.2 / 10.11.0 | **not added**: retrieval is hand-written SQL (knowledge design §6) |
| AI | `Microsoft.Extensions.AI`, `Microsoft.Extensions.AI.OpenAI` | 10.11.0 | NuGet-checked (`.OpenAI` 10.11.0 released 2026-10-14 with the abstractions, Stage 0); **not used by the chat role**, whose gateway calls are a raw `HttpClient` + copied `SseReader` (response headers must be read before the body, chat design §2.1) |
| | `Microsoft.ML.Tokenizers` | 2.0.1 | NuGet-checked (chunk sizing) |
| Ingestion | `AngleSharp` (1.10.3 in `Directory.Packages.props`), `SmartReader` 0.11.1 (**not added**: the fallback extractor is not built, processing §21) | as listed | NuGet-checked (the worker parses HTML, text, Markdown and CSV only; every PDF goes to the parser) |
| | `Microsoft.Graph` | 6.9.0 | NuGet-checked; P2, worker only (SharePoint). The P2 Graph member-group lookup needs no SDK: the admin copies the gateway's plain `GraphTokenClient` + `HttpClient` (identity design §2.4, gateway design §4.4) |
| | `Microsoft.Playwright` | same as renderer image (§5.4) | the worker's renderer client; exact match with the server required (to-verify #29) |
| | `Cronos` | 0.13.0 (2026-04-29; syntax and DST tests with the scheduler) | schedules (worker) |
| Pipelines | JSON Schema 2020-12 validator `LateApexEarlySpeed.Json.Schema` | 4.2.2 (BSD-3-Clause; to-verify #17: `JsonSchema.Net` 9.x binaries ship under an Open Source Maintenance Fee Agreement, so they are not used; Corvus' validator was checked first and left out because its analyzers flow into every consuming project) | P1, `Kalla.Pipelines` (template parameter schemas, admin and worker; generic schema-driven admin forms) |
| Text | `sv_SE` Hunspell word list (LibreOffice dictionaries, pinned commit and SHA-256) | – | content files of `Kalla.Retrieval` (`Text/sv_SE/`: `.aff`, `.dic` and the licence texts), copied to `dictionaries/sv_SE` next to the application and replaceable: `Text:SwedishWordListDirectory` names another directory (data-model §3.1) |
| MCP | `ModelContextProtocol`, `ModelContextProtocol.AspNetCore` | 2.4.0 | NuGet-checked (knowledge design step 7: attribute and transport names); P2 (MCP endpoint group, tool hub, template); re-checked at the tools wave's start (2026-11-30, `work/results-b.md` row 53). No further JSON-Schema, YAML or MSAL package in P2; MSAL in P3 for OBO |
| Blobs | `AWSSDK.S3` (only dependency `AWSSDK.Core`) | **not added**: exact pin under the package rule of §2.3 when it is (4.0.104.6 checked 2026-10-30) | `Kalla.Infrastructure` `S3BlobStore` (not built; with the first multi-host deployment, contract-tested against the chosen server; `Minio` not used) ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.13) |
| Keys | `Azure.Security.KeyVault.Keys`, `Azure.Identity` | *to verify* | `IKeyProvider` for Azure; OpenBao via plain `HttpClient` (transit API), no package |
| Testing | `xunit.v3` 4.0.2, `xunit.runner.visualstudio` 4.0.1, `Microsoft.NET.Test.Sdk` 18.11.0, `Shouldly` 4.3.0, `Microsoft.AspNetCore.Mvc.Testing` 10.0.16, `Microsoft.Extensions.TimeProvider.Testing` 10.11.0, `Testcontainers.PostgreSql` / `.Redis` 4.16.0 | as listed | gateway (no `EntityFrameworkCore.Sqlite`: every DB test needs pgvector) |
| Benchmarks | `BenchmarkDotNet` | 0.15.8 | gateway |

### 2.3 Frontend (`src/admin-ui`)

- Same `package.json` scripts and toolchain as the gateway: `dev` (Vite), `build` (`vue-tsc -b && vite build`), `test`
  (Vitest), `lint` (`eslint . --max-warnings 0`), `typecheck`. Runtime dependencies copied with the gateway's ranges:
  `vue` ^3.5.43, `pinia` ^4.0.3, `vue-router` ^5.3.1, `@fontsource-variable/geist(-mono)` ^5.3.0, `material-symbols`
  ^0.47.6; dev: `vite` ^8.3.3, `vitest` ^5.0.3, `typescript` ~6.0.3, `tailwindcss` / `@tailwindcss/vite` ^4.3.3,
  `eslint` ^10.12.0 with `eslint-plugin-vue` and `eslint-plugin-vuejs-accessibility`.
- **No new runtime packages** beyond the gateway's (no canvas library, no UI kit, no i18n library).
- **UI texts**: English as in the gateway, every string in `utils/labels.ts` and `utils/messages.ts` (error codes → texts,
  new) so Swedish can be added later; `utils/problem.ts` is adapted (admin design §4.2, §5.1).
- **Size budget**: a CI build step reports gzip sizes and fails above budget (initial JS ≤ 200 KB, lazy route ≤ 100 KB;
  admin design §10.2).
- **npm policy copied unchanged**: `.npmrc` with `ignore-scripts=true`, `min-release-age=7`, `allow-git=none` in
  `src/admin-ui` and `tests/e2e`; `npm ci` only in CI; any npm audit advisory fails the build, except a dated exception (`scripts/audit/`): dev-only,
  or for a production dependency only when the built bundle doesn't contain the package (#853).
- **7-day package rule** (NuGet, npm, PyPI, images): pin exact versions released at least 7 days ago, images by
  digest. **Suspended during development** (Decisions "7-day rule in development"): until the first production
  deployment (the pilot's go-live) newer releases may be pinned, still as exact versions and digests; the rule applies
  again before go-live (P1b), when every pin younger than 7 days is reviewed. `min-release-age` and uv's
  `exclude-newer` stay as the default; a newer pin is a deliberate, recorded exception.
- **Design system**: the gateway has no package; it is `src/styles/tokens.css`, `main.css`, `icons.css`,
  `components/ui/*`, `components/layout/*` and `tailwind.config.cjs`. They are copied and listed in
  `src/admin-ui/design-system.lock` (gateway commit + SHA-256 per file). A CI step reports drift as a warning, never a
  failure, so the two UIs stay a family without coupled releases (admin plan, answered question 1).

### 2.4 Python parser (`src/parser`)

```
src/parser/
  pyproject.toml   uv.lock   .python-version (3.12)   Dockerfile   README.md
  ume_parser/      app.py (FastAPI), supervisor.py, slot.py, inspect.py, textlayer.py (pypdfium2 text-layer fast path), convert.py (Docling), ner.py (`/v1/ner` lane, parser design §7.8),
                   signals.py (garble detector), limits.py, sniff.py, models.py (pydantic contract), info.py, health.py, settings.py
  tests/           test_contract.py, test_convert.py (fixtures from ../../tests/fixtures), test_offline.py
  scripts/         download_models.py, export_schema.py (writes contracts/parser/v1/*.json), bench.py, ocr_check.py (OCR acceptance check, parser design §9.3), remove_ffmpeg.py (image build, parser design §12), update_goldens.py
```

| Topic | Choice |
|---|---|
| Lock tool | **uv** (lockfile with hashes for every wheel; `uv sync --frozen --no-dev` in the image). pip-tools rejected: two tools for one job |
| npm-policy equivalent | `[tool.uv] no-build = true` (wheels only, so no package runs `setup.py`: same intent as `ignore-scripts`), `exclude-newer = "7 days"`, relative to each lock (same intent as `min-release-age`; Dependabot's cooldown for uv is 8 days, so it never proposes a file the lock would refuse), `uv lock --check` in CI, `pip-audit` against the export |
| Packages | `docling-slim` with selected extras (2.145 reviewed, parser design §12), `pypdfium2`, `defusedxml`, `psutil`, `pillow`, `transformers`/`tokenizers`/`safetensors` (NER, already pulled in by `docling-ibm-models`), `fastapi`, `uvicorn`, `pydantic`, `python-multipart` (`opentelemetry-instrumentation-fastapi` + OTLP exporter in P2: parser telemetry is logs only in P1, #453); dev: `pytest`, `ruff`, `pip-audit`. Exact versions *to verify* at lock time (V1) |
| PyTorch | CPU wheels from the PyTorch CPU index (`[[tool.uv.index]]` with `explicit = true`), saving ~2 GB against the CUDA build |
| Models | Docling layout and TableFormer, KB BERT NER (`KBLab/bert-base-swedish-cased-ner`, rev `f3c83af`, `/opt/models/kb-ner`) downloaded at **image build** by `scripts/download_models.py` with pinned revisions and SHA-256 into `/opt/models`; runtime sets `HF_HUB_OFFLINE=1`, `TRANSFORMERS_OFFLINE=1`, Docling `artifacts_path=/opt/models`; `test_offline.py` converts a PDF with networking disabled |
| OCR | **Tesseract 5 CLI, `swe` only** (Debian package); P1 acceptance check: å/ä/ö recall ≥ 95 % on a 20-page Umeå sample (parser design §9.3; postponed P1 closed) |
| Worker tokenizer | `Microsoft.ML.Tokenizers` 2.0.1 (MIT) with BGE-M3's `sentencepiece.bpe.model` (a Unigram model, pinned revision and SHA-256) as a worker resource; parity test against Hugging Face (processing design §6.1) |
| Licences | `src/parser/LICENSES.md`, generated by `scripts/licences.py` from installed package metadata, Debian copyright files and the model table, checked by the image's test build (parser design §12) |

## 3. Projects and roles

| Project | SDK | References | Image | Runs as |
|---|---|---|---|---|
| `Kalla.Domain` | `Microsoft.NET.Sdk` | – (no packages except `Microsoft.Extensions.AI.Abstractions` types if needed) | – | – |
| `Kalla.Infrastructure` | `Microsoft.NET.Sdk` + `Microsoft.AspNetCore.App` | Domain; Npgsql EF, Pgvector, Aspire Npgsql EF/Redis (no `Aspire.Npgsql`: the plain data sources, e.g. for LISTEN, come from Npgsql's `NpgsqlDataSourceBuilder`), DataProtection EF, M.E.AI.OpenAI (not on the chat path: `IGatewayClient` uses a raw `HttpClient`, chat design §2.1) | – | – |
| `Kalla.ServiceDefaults` | `Microsoft.NET.Sdk`, `IsAspireSharedProject` | OTel, resilience, service discovery | – | – |
| `Kalla.Retrieval` | `Microsoft.NET.Sdk` | Domain, Infrastructure; Pgvector (knowledge design §2.1) | – | – |
| `Kalla.Pipelines` | `Microsoft.NET.Sdk` | Domain; JSON Schema validator (§2.2) (engine design §4) | – | – |
| `Kalla.Answering` | `Microsoft.NET.Sdk` | Domain, Retrieval, Infrastructure | – | – |
| `Kalla.Api` | `Microsoft.NET.Sdk.Web` | Infrastructure, ServiceDefaults, Answering; JwtBearer, OpenApi, Scalar, MCP SDK and `Kalla.Tools` (P2) | `kalla/api` | `kalla-api` (+ `kalla-api-b` from P2) |
| `Kalla.Worker` | `Microsoft.NET.Sdk.Web` (health + metrics endpoint) | Infrastructure, ServiceDefaults, Pipelines, Retrieval (retrieval evaluator, decompounder; neither `Kalla.Answering` nor `Kalla.Tools`); AngleSharp, Graph (P2), Playwright (only with the renderer), Cronos, Tokenizers (no SmartReader: dropped 2026-11-29, connectors §5.6). Since #511 the code is in five class libraries the host references (`Kalla.Worker.Core` at the bottom, then `Processing`, `Connectors`, `Engine`, `Evaluation`); `WorkerArchitectureTests` checks the allowed references and that raw HTTP is sent only from Connectors. A type is `internal` unless its library's `PublicSurface.cs` names it, and only `Kalla.Worker.Tests` sees internals. `Directory.Build.props`' CA1515 suppression for applications doesn't apply to the libraries | `kalla/worker` | `kalla-worker` |
| `Kalla.AdminApi` | `Microsoft.NET.Sdk.Web` | Infrastructure, ServiceDefaults, Answering, Pipelines, `Kalla.Tools` (P2); OIDC, OpenApi, Scalar (the P2 Graph member-group lookup uses a plain `HttpClient`, §2.2) | `kalla/admin` (`PublishAdminUi=true`) | `kalla-admin` (+ `kalla-admin-b` from P2) |
| `Kalla.MigrationService` | `Microsoft.NET.Sdk.Worker` | Infrastructure, ServiceDefaults | `kalla/migrations` | `kalla-migrate` |
| `Kalla.FakeGateway` | `Microsoft.NET.Sdk.Web`, `ContainerFamily noble-chiseled` (as FakeLlm) | ServiceDefaults | `kalla/fake-gateway` (tests, R1 test) | dev/CI only |
| `Kalla.AppHost` | `Aspire.AppHost.Sdk/13.6.5` | all runnable projects; links `ServiceDefaults/HealthEndpoints.cs` as the gateway does | – | dev |
| `Kalla.Tools` (P2) | `Microsoft.NET.Sdk` | Domain, Infrastructure, MCP SDK | – (in `kalla/api`; its own host `kalla-tools` only with the first external, OBO or write tool, P3) | chat role of `kalla-api`; `kalla-admin` |

Every service project starts with `if (await WebDefaults.ExitIfHealthProbeAsync(args)) return;`, then
`AddDeploymentSecrets()` (key-per-file from `Security:SecretsDirectory`; kalla-api also reads `Security:ExtraSecretsDirectory`, a
directory another job writes, and takes only `OpenWebUi__AdminApiKey` from it), `AddServiceDefaults()`, `AddRagDatabase()`.

**One binary, several roles.** Configuration switches, validated at start (`ValidateOnStart`, unknown values fail):

| Setting | Values | Default | Effect |
|---|---|---|---|
| `Rag:Roles` (env `Rag__Roles`) on `Kalla.Api` | comma list of `knowledge`, `chat`, `mcp` | unset means `knowledge`; the AppHost and `compose.rag.yaml` set `knowledge,chat,mcp` (the `mcp` endpoint group arrives in P2) | maps only those endpoint groups; health reports the active roles; `/version` lists them |
| `Retrieval:Mode` (arrives with `HttpRetriever`; not read yet) | `InProcess`, `Http` | `InProcess` | until then `chat` without `knowledge` refuses to start (`Kalla.Api` `Program.cs`, knowledge §2.2); afterwards it requires `Http` and `Retrieval:BaseUrl`, and `IRetriever` is the HTTP client with a `kalla-sk-` service key |
| `Worker:Classes` on `Kalla.Worker` | job classes (`preview`, `command`, `sync`, `fetch`, `parse`, `embed`, `eval`; P2 `attachment`; crawling is part of `sync`/`fetch`; data-model §4.2) | all | lets a later deployment run e.g. a `parse`-only worker next to the parser host; per-instance concurrency per class is the deployment setting `Worker:Concurrency:<class>` (defaults = engine design §9.1 table), `Settings.WorkerConcurrency` keeps only fleet-wide shares and caps ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.4) |
| `Worker:HeartbeatSeconds`, `Worker:InstanceTimeoutSeconds`, `Worker:ReaperSeconds`, `Worker:IdleWaitSeconds`, `Worker:StopGraceSeconds` on `Kalla.Worker` | seconds | 10, 30, 10, 30, 90 | heartbeat and instance timeout, reaper interval, dispatcher poll, grace for running jobs on stop (engine design §9.1, §9.4). `Worker:Classes` is a comma list. `Worker:FinalizerSeconds` (run finalizer interval, engine design §10.4, default 30) is a `double` in 0.1–600, so tests can go below 1 s |
| `Worker:Maintenance` | `true`/`false` | `true` | partition maintenance, content retention, blob purge and the drift sweep; `true` on exactly one instance until P2, where several instances may run it, each task as a lease leader (`content."LeaderLeases"`, failover ≤ 30 s, [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.5) |
| `Admin:Retention` on `Kalla.AdminApi` | `true`/`false` | `true` | runs the config/chat/audit retention steps; each batch is idempotent under `pg_try_advisory_xact_lock(<step>)`, so the P2 a/b slots share or skip work; `false` is an off switch ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.5) |

Splitting Chat from Knowledge later is a Compose change: a second `kalla-api` service with `Rag__Roles=chat`,
`Retrieval__Mode=Http`; no code change (plan §1).

**Settings rule (one for every document).** Deployment and infrastructure knobs (timeouts, pool sizes, concurrency
limits of one process, endpoint-protection limits such as `Admin:RequestsPerMinute`, `Api:AuthFailuresPerMinute`,
`Knowledge:DownloadsPerMinutePerAddress`, `Mcp:CallsPerMinutePerUser`, URLs, modes, secrets) are .NET configuration `Section:Key` (env `Section__Key`, appsettings or a
secret file), fixed per deployment and changed by a redeploy. Values that editors or platform admins change at run time
(models, thresholds, product quotas such as `Settings.Chat.MessagesPerMinutePerUser` and
`Settings.Tools.CallsPerMinutePerUser`, allow-lists, defaults, caps) are columns (or jsonb sections) of the database singleton
`config."Settings"` and are written `Settings.<Section>.<Key>` (`Settings.<Key>` for top-level columns; key case as
the section's jsonb defines it), validated by the admin API (admin design §4.6 V30, V32) and read at the confirmed config version. A value
lives in exactly one of the two places; a document that needs it names it in that form.

Knowledge-role settings (knowledge design §2.3, §3.5, §4.6, §5.3, §6, §9, §13): `Knowledge:OpenToClientKinds`
(default `["internal"]` in P1), `Knowledge:PublicBaseUrl` (= `KALLA_API_PUBLIC_URL`, else `https://` and kalla-api's host name; for download links),
`Knowledge:DownloadGrantLifetime` (7 days; `sensitive` 1 hour), `Knowledge:DownloadsPerMinutePerAddress` (120),
`Knowledge:PublishApiReference` (default `true`, off in production until P2); `Retrieval:AttemptTimeout` (1,500 ms),
`Retrieval:MaxConcurrentSearches` (4 = ⌊(pool 12 − 3) ÷ 2⌋, data-model §1.1), `Retrieval:ExpandNeighbourChunks` (8), `Retrieval:Index` (`postgres` \|
`opensearch` \| `shadow`). The exact-scan threshold and the total expansion budget are **platform values in
`config."Settings".Retrieval`** (`exactScanMaxChunks` 10,000, `expandTotalMaxTokens` 8,000; data-model §2.1, knowledge
design §12.1), not deployment settings, so the API, the evaluator (worker) and the admin test panel always agree. The
admin host also needs `Gateway:*` for test-panel query embeddings (knowledge design §4.2). There is no
residency knob: each service's model-call ceiling is capped by its credential key's residencies from the gateway's
context, `min(ForLevel(level), maximum)` (identity design §4.7; `Eu` while register M2 holds).

Chat-role settings (chat design §3.7, §8, §12, §14.2): `Chat:PublishApiReference` (default `true`, off in production
until P2), `Chat:CondenseTimeout` (1,200 ms, hard; falls back to the raw question), `Chat:LongQuestionCondenseTimeout` (3 s, hard; falls back to the question's first 2,000 characters, chat design §5.1), `Chat:FollowUpTimeout` (2 s, hard; 0 = no follow-up suggestions, chat design §9.8), `Chat:EscalationTimeout` (2 s, hard; 0 = no escalation summary, chat design §9.9), `Chat:GatewayHeadersTimeoutSeconds` (60), `Chat:StreamIdleTimeout` (60 s),
`Chat:MaxAnswerDuration` (240 s), `Chat:WriterEnqueueTimeout` (2 s), `Chat:CharsPerToken` (3); `Gateway:RequireDelegationEcho` (api, admin and worker; default `true`; a missing or different
`x-fors-on-behalf-of` echo fails closed; used from the gateway's integration phase 2, identity design §4.7; the ceiling header is always sent, plan §6); `OpenWebUi:BaseUrl`, `OpenWebUi:AdminApiKey` (feedback import), `OpenWebUi:JwtSecret`,
`OpenWebUi:MaxLifetimeSeconds` (600) (user JWT, identity design §5.2), and kalla-migrate's `OpenWebUi:ApiKey` (the key of
the deployment's Open WebUI client, which kalla-migrate registers; identity design §5.2); one instance today, a second
department's instance gets its own managed client.
Platform-wide chat values (condense model, link allow-list, per-user rate) live in `config."Settings".Chat`
(data-model §2.1).

Tool settings (P2, tools design §2–§7), on the chat role of `kalla-api` and on `kalla-admin` (the hub runs in-process in both; no `ToolHub:*` settings):
`Tools:DriftCheckInterval` (15 min), `Tools:MaxResultChars` (16,000), `Tools:MaxArgumentBytes` (8 KiB),
`Tools:MaxPooledClients` (200), `Tools:AllowWrite` (`false`, `ValidateOnStart`), `Agent:HoldBackChars` (200),
`Agent:StepTimeEstimate` (8 s), `Agent:SkillFileCacheBytes` (32 MB); on the mcp role `Mcp:CallsPerMinutePerUser` (60).
Platform-wide tool values (agent defaults and hard caps, skill gate model) live in `config."Settings".Tools`.

Admin settings (admin design §2.2–§2.3, §4.10): `Admin:GatewayAdminUrl` (cross-links to the gateway admin UI),
`Admin:RequestsPerMinute` (120), `Admin:MaxSessionHours` (12), `Admin:AuditSourceAddress` (`Full`) (identity design §1.4),
`Admin:Retention` (above); `OrgSync:*` for the organisation, `GatewayKeys` and `GatewayModels` sync (interval 5 min, P2
`OrgSync:MaxAgeHours` 24 with the Graph member-group lookup (identity design §2.1); no key of its own: the admin's
credential key with `organisation.read`, admin design §4.10); no setting for the cost and budget read-back: its address is the gateway context's `gateway.integration_api_url`
(feature `integration-api-url`, gateway v0.10.2; the gateway's own `FORS_INTEGRATION_API_URL`; M-17 C11), and kalla-admin
sends its credential key there only over `https` (or `http` while `Gateway:BaseUrl` is `http`); none: no read-back.

Worker settings besides `Worker:*` (connectors design §7, §8): `Crawl:AllowedPrivateRanges` (fed from
`KALLA_CRAWL_ALLOW`, §7.1); `Crawl:MaxHostRate` (50 req/s) and `Crawl:MaxHostConnections` (16), the ceilings of a host's politeness profile (connectors design §6.6); `Crawl:CompletenessRule` (`Ratio` default, `Strict`; connectors design §5.4); `ClamAv:Mode` (`on` default, `off`: no malware scan, §5.5) with `ClamAv:Host` and `ClamAv:Port`; the renderer's `Render:Endpoint` (the `kalla-renderer` WebSocket URL with its secret path, a secret; empty: no renderer, `browser` sources wait with `render.not_configured`), `Render:MaxConcurrent` (4; also the most a host's `renderPerHost` may be), `Render:PageTimeout` (20 s), `Render:MaxRequests` (50), `Render:MaxBytes` (20 MB), `Render:QuietPeriod` (500 ms), `Render:AssetCacheMb` (128), `Render:Viewport` (1280×2000), `Render:BlockedHosts` (connectors design §8.3). Platform-wide crawl values live in `config."Settings".Crawl`.

Platform settings (data-model §5): `Config:MaxUnconfirmedSeconds` (90 s grace window for security-relevant decisions
on every service).

Scale-out settings ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.1, §3.4, §3.8, §3.9, §3.13; all deployment
values): `Worker:Concurrency:<class>` (per instance, above); P2 `Embedding:GlobalMaxInFlight` (fleet-wide embedding cap
via a Redis lease, default 2 × provider replicas; Redis down: per-instance AIMD only, engine design §18); `Parser:Endpoints` (optional multi-endpoint parser list, not used in the
3- and 5-host topologies); `BlobStore:Root` (the file-system store's container, an absolute path, default
`/data/blobs/rag`: the `rag/` container on the `kalla-blobs` volume, §6.3); with the S3 store (not built yet): `BlobStore:Kind` (`FileSystem` | `S3`; `FileSystem` on the single-host pilot),
`BlobStore:S3:ServiceUrl`, `BlobStore:S3:Bucket` (`rag`); `ConnectionStrings__ragdb-listen`
(LISTEN on its own connection string, same server today, so the pooled strings stay pooler-safe),
`ConnectionStrings__ragdb-maintenance` (the worker's HNSW rebuild, unpooled, falls back to `ragdb`; the AppHost sets
it to the same database) and
`ConnectionStrings__ragdb-read` (read replica for K, V, H+D and the evaluator, only when its trigger fires).

## 4. Local development

### 4.1 AppHost resource graph (`src/Kalla.AppHost/Program.cs`)

Same structure as the gateway's `Program.cs`: `AddDockerComposeEnvironment("compose").WithDashboard(false)`, generated
persistent secrets through the same `Secret(name, length)` helper, `WaitFor`/`WaitForCompletion(migrations)`,
`WithHttpHealthCheck(HealthEndpoints.ReadyPath)`, and feature toggles read from AppHost user secrets.

| Resource | Aspire call | Toggle | Notes |
|---|---|---|---|
| `postgres` + database `ragdb` | `AddPostgres("postgres").WithImage("pgvector/pgvector", <pinned tag>)` `.WithDataVolume(DevelopmentVolumes:Postgres)` | – | the stock pgvector image `kalla/postgres` is built from (§5.2; pgBackRest is not needed in dev), superuser in dev as in the gateway |
| `redis` | `AddRedis("redis", password: Secret("redis-password", 48))` | `Redis:Enabled` (default false: the pilot shape, in-memory `IRateLimitStore`/`ISharedCache`) | P2 path: sets `ConnectionStrings:redis`; prefix `kalla:` |
| `keycloak` | `AddKeycloak("keycloak").WithRealmImport("../../dev/keycloak")` | off when `Oidc:Authority` is set | env `KALLA_OIDC_CLIENT_SECRET`, `KALLA_DEV_USER_PASSWORD`, `KALLA_API_CLIENT_SECRET` |
| `fake-gateway` | `AddProject<Projects.Kalla_FakeGateway>` | `FakeGateway:Enabled` (default true) | §4.3; `FakeGateway:Latency:*` passed through as in the gateway |
| `ollama` | `AddOllama("ollama").AddModel("bge-m3")` | `Ollama:Enabled` (default false, dev only, throws in publish mode as the gateway does) | real BGE-M3 embeddings behind the fake gateway |
| `parser` | `AddDockerfile("parser", "../parser")` | `Parser:Mode` = `container` (default) / `local` (`AddUvicornApp` from `Aspire.Hosting.Python`, hot reload) / `off` | internal endpoint only |
| `clamav` | `AddDockerfile("clamav", "../../images/clamav").WithVolume("kalla-clamav-db")` | `ClamAv:Mode` = `on` (default) / `off` (no container; the worker gets `ClamAv__Mode=off` and stores files unscanned, connectors design §11) | dev freshclam uses the public mirror |
| `migrations` | `AddProject<…MigrationService>` | `Seed:Enabled` | `WaitFor(database)`; seeds dev key, the development embedding profile (§4.4), demo data |
| `api` | `AddProject<…Api>("api", "https")` | – | `Rag__Roles=knowledge,chat,mcp`; `Gateway__BaseUrl` = fake or real gateway |
| `worker` | `AddProject<…Worker>("worker", "https")` | – | references parser, clamav |
| `mcp-kommun` | `AddProject<Kalla.Mcp.Kommun>` (`src/Kalla.Mcp.Kommun`, an ordinary project of this repository that follows the template's conventions; tools design §8.1) | P2 wave 3 | `kalla-mcp-kommun`, first tool the mock fee calculator (tools design §8.5), reached by the api's in-process tool hub only |
| `mcp-evenemang` | `AddProject<Kalla.Mcp.Evenemang>`, HTTPS port 7406 | K-54 | `kalla-mcp-evenemang`, the holiday calendar (tools design §8.6), reading the invented fixture file; no request leaves the machine |
| `adminapi` | `AddProject<…AdminApi>("adminapi", "https")` | – | `Oidc__ClientId=kalla-admin`; `Oidc:*` passed through when external |
| `admin-ui` | `AddViteApp("admin-ui", "../admin-ui")`, port **5174** (gateway: 5173), `PublishWithContainerFiles(adminUi, "wwwroot")` | – | both stacks can run side by side |
| `open-webui` | `AddContainer("open-webui", "ghcr.io/open-webui/open-webui", <pinned tag>)` | `OpenWebUi:Enabled` (default true in run mode; the resource also needs `Seed:Enabled`, since its key is the seeded client's) | env of chat design §4.3 (one connection = our api endpoint with the seeded dev key, `X-Rag-Owui-*` headers, title, tag and follow-up generation off); tag **v0.12.5** by digest (go-live pin review A-4, #457); local sign-in (`ENABLE_SIGNUP`/`ENABLE_LOGIN_FORM` true, the first account is Open WebUI's admin), not OIDC, because routing OIDC between the container and the browser through the dev Keycloak is not worth it for a dev stack; the pilot signs in over OIDC (`deploy/compose.rag.yaml`, profile `openwebui`) |

Ports in `launchSettings.json` and the AppHost's dashboard port are chosen outside the gateway's (gateway admin
7212, Vite 5173), so a developer can run the gateway's AppHost and ours at once (§4.4).

### 4.2 Keycloak realm (`dev/keycloak/fors-realm.json`)

Realm `fors` (same name as the gateway's, so issuer paths look the same), adapted from `dev/keycloak/fors-realm.json`:

| Element | Content |
|---|---|
| User profile | declares `departmentCodes`, `teamCodes` (Keycloak ≥ 24 drops undeclared attributes) |
| Client `kalla-admin` | confidential, code + PKCE, redirect URIs `https://localhost:5174/signin-oidc` and the adminapi https port; mappers copied: `roles` (realm role mapper), `departmentCodes`, `teamCodes` (user attribute mappers); **new** `groups` mapper (group membership, full path off: department scope from groups in the claim) |
| Client `kalla-api-dev` | client credentials (as the gateway's `fors-data-dev`), audience mapper `kalla-api`, roles mapper; service-account roles `Knowledge.Read.All`, `Chat.Invoke.All` for integration and machine-token tests |
| Client `kalla-chat-dev` | public, code + PKCE, loopback redirect; default scope `Chat.Use`, optional `Knowledge.Read`, `Mcp.Use`; delegated-token and MCP tests |
| Client `open-webui-dev` | for `OpenWebUi:Enabled` with OIDC login |
| Client scopes | `Chat.Use`, `Knowledge.Read`, `Mcp.Use` (optional, audience mapper `kalla-api`, in `scope`) |
| Realm roles | `rag-platform-admin`, `rag-department-admin`, `rag-pipeline-editor`, `rag-reviewer`, `rag-skill-editor` (P2), `rag-editor`, `rag-viewer` (identity design §1.3), plus app permissions `Knowledge.Read.All`, `Chat.Invoke.All` |
| Groups | `Byggnadsnämnden`, `rag-pilot-users` (all test users) |
| Users | `rag-platform-admin` (`departmentCodes` 1000, 3000, 5000), `rag-department-admin` (1000), `rag-pipeline-editor` (1000), `rag-reviewer` (1000), `rag-skill-editor` (1000, P2), `rag-viewer` (1000), `rag-group-member` (no attribute, role `rag-viewer`; member of group `Byggnadsnämnden`, a member group of department 3000, tests department scope from groups), `rag-no-role` (1000, no role: every `/api` call 403), `rag-chat-user` (no admin role; delegated chat tokens) — codes as the gateway's demo data. Full realm: identity design §11 |
| Passwords / secrets | from `KALLA_DEV_USER_PASSWORD`, `KALLA_OIDC_CLIENT_SECRET`, `KALLA_API_CLIENT_SECRET`, `KALLA_OWUI_CLIENT_SECRET` (realm import placeholders, as the gateway; the AppHost generates them) |
| Keycloak image | the shared Keycloak's version (the gateway's `deploy/keycloak/Dockerfile`), pinned by digest in the AppHost (`KeycloakTag`, `KeycloakDigest`; 26.8.1 on 2026-11-21); the AppHost and `KeycloakFixture` share the pin and are updated together |

**P1: realm additions for the shared Keycloak** (identity design §11.2, 2026-10-31). The pilot signs in with the
Keycloak shared with the gateway (Decisions table "P1 pilot sign-in"), defined and run from the gateway repo. Next to the
dev realm, Källa keeps a **realm-additions file** in `deploy/keycloak/`: its clients
`kalla-admin`, `open-webui` and `kalla-api`, the `rag-*` realm roles, full scope allowed off on every RAG client,
pilot hosts, no test users. It is imported into realm `fors` by the gateway's Keycloak project (keycloak-config-cli, every resource type with
`no-delete`; Decisions "P1 pilot sign-in", [`deploy/keycloak/README.md`](../../deploy/keycloak/README.md)).

### 4.3 FakeGateway (not the gateway's FakeLlm)

The gateway's FakeLlm cannot be reused: its `/v1/embeddings` returns **8-dimensional** vectors (`Vector()` takes 8
hash bytes) and it sends no `x-fors-residency` header. `Kalla.FakeGateway` copies `FakeLatency.cs` and the chat
streaming code, and adds:

| Endpoint / behaviour | Purpose |
|---|---|
| `POST /v1/embeddings`: **1024 dimensions**, L2-normalised feature hashing of word unigrams and character trigrams | texts that share words are close, so retrieval and evaluation tests mean something |
| `POST /v1/chat/completions` (stream and not), answers built from the last user message and any `[n]` context, so citation tests can assert | chat, condense, evaluation generation and judging |
| Stream modes (chat design §18.4): configurable usage-only final chunk (on/off), broken stream mid-way, stall (> idle timeout), missing `[DONE]`, empty deltas, `finish_reason: length`; echoes `x-fors-session` | streaming edge cases |
| `GET /v1/models`; per-model residency in `appsettings.json` (`OnPrem`, `Eu`, `External`: the gateway's `DataResidency` names); lists only models with a target within the request's `x-fors-max-residency`, as the gateway does from release 1 for every key (gateway design §3.4) | model validation on assistant save (plan §6) |
| Response header `x-fors-residency`; honours `x-fors-max-residency` (case-insensitive names; other values 400 `invalid_request`; `403 max_residency_not_met` if no configured target fits) and answers `400 invalid_request` without it for keys flagged `RequireMaxResidency` (every dev key, on every endpoint incl. `/v1/models`; the switch `FakeGateway:RequireMaxResidency`, default on); three dev keys with per-level ceilings (`OnPrem`, `Eu`, open) and a key/level mismatch refusal, used by tests only: the AppHost's services use the integration's credential and assigned keys (gateway design §3, §13.4) | fail-closed and key-layer tests (plan §6, §7) |
| The organisation in `GET /v1/fors/context`: with the scope `organisation.read` on the admin's dev credential key, every department and team (an inactive one included, `is_active: false`; department 3000 with its teams); without it only the assigned keys' and the owner team's | organisation sync without the gateway |
| **Gateway integration** (gateway-changes §5; built against the gateway's OpenAPI document `docs/openapi/integrations.json`, pinned with its gateway commit in `contracts/gateway/`): `GET /v1/fors/context` in the gateway's snake_case shape (`gateway.features` from `FakeGateway:Features`, so a test runs as gateway phase 1 or 2; `admin_url`; departments, teams and assigned keys from `appsettings.json`, an active, a disabled and an expired key in department 3000), with an `ETag` and `304` on `If-None-Match`; the `kalla` fields on `GET /v1/models` (`kind`, `residency`/`residencies`, `context_window`, `max_output_tokens`, `features`, `pricing`), the same `ETag` rule | the admin's context, key and model sync; the key picker; V39 |
| **Acting as a key**: one dev credential key per service; `x-fors-on-behalf-of` resolved as the gateway does (gateway-changes §5.2: `400 invalid_request` malformed or repeated, `403 delegation_not_allowed` for an id that is not an assigned key of the integration or shares no residency with the credential key, `403 key_disabled` for a disabled one, `403 key_revoked` or `403 key_expired` for a revoked or expired one, as gateway v0.10.1), the request then served under the assigned key's models and its residencies within the credential key's, and the id echoed in the `D` form on every later answer, errors included; `/v1/models` with the header lists the assigned key's models; modes `FakeGateway:DropOnBehalfOfEcho` (an older instance during a rolling update: the header ignored, the credential key served, no echo) and a per-key spent budget (`FakeGateway:AssignedKeys:<n>:BudgetExceeded` = `Key`, `Team` or `Department`: `402 budget_exceeded` with the gateway's message for that scope) | echo fail-closed, unavailable-assistant and V39 tests |
| **Stream cost**: with `x-fors-stream-cost: 1` one SSE comment `: fors-cost-usd=<usd>` (six decimals) just before `data: [DONE]` (from the request's token counts and the model's `pricing`); `x-fors-cost-usd` on JSON answers | stage 1 metering; the comment never reaches kalla-api's clients |
| `GET /integration/v1/usage`, `/budgets` (gateway phase 3, `usage.read` on the admin's dev credential key; parameters, fields and `400`/`401`/`403`/`404` as gateway-changes §5.6) from the requests the fake served, by the key each ran as, its `x-fors-step` and `x-fors-run-id`; budgets from `FakeGateway:AssignedKeys:<n>:Budgets` | cost and budget read-back |
| Fault injection: model names `fake-fail-500` (502 `all_providers_failed`, as the gateway after its own fallbacks), `fake-fail-timeout` (504), `fake-fail-fallback` (its `OnPrem` target fails: 502 at an `OnPrem` ceiling, an answer from `Eu` at `Eu`), `fake-slow`, `fake-wrong-residency`, `fake-drained` (503 with `Retry-After`: targets within the ceiling exist but are drained); a bad or missing key is 401 `invalid_api_key`, the gateway's code | resilience and residency tests |
| Cohere-compatible `POST /v1/rerank` (`results[{index, relevance_score}]`, gateway #68; scores from word overlap), off unless `FakeGateway:RerankEnabled` (while off, a rerank model answers 404 `model_not_found` and `/v1/models` and the catalogue list none); its model `bge-reranker-v2-m3` is an `Eu` target | the `IReranker` seam and the evaluator's with/without comparison |
| `FakeGateway:Upstream:Embeddings=http://ollama…` | real BGE-M3 vectors from Ollama when enabled |
| Scripted tool modes (P2): a fixture lists the assistant messages per step (`tool_calls` with ids and arguments, streamed in deltas, or text) | deterministic agent-loop tests (tools design §11.2) |
| **Throughput model** (P1, not built yet): `Embed:TokensPerSecond` (a token bucket emulating a GPU-served embedding model), `Embed:Replicas`, `Embed:MaxQueue` (beyond it `429` with `Retry-After`), `Embed:QueryLane` (a separate bucket for query embeddings); chat keeps the latency profile (`FirstTokenMs` 400, `TokenIntervalMs` 25, `JitterPercent` 30, as the gateway's `benchmarks/compare`) | the embedding caps, the query-lane trigger and the scale test (`scale.yml`, §8.1; reasoning: performance pass §7) |

**Contract test** (`tests/Kalla.ContractTests`): the FakeGateway's answers to `/v1/fors/context`, `/v1/models`, an
acted request and a streamed request with the stream cost are validated against the pinned OpenAPI document, so the
fake cannot drift from the gateway's contract; the pin is bumped with each gateway integration phase.

The gateway's FakeLlm honours the OpenAI `dimensions` parameter (gateway-changes §6) and a `fake-embed-<n>` model-name suffix, so the gateway's own fake serves 1024-dim
vectors when we run against a real local gateway.

### 4.4 Start scripts, seed data, real gateway

- `scripts/Start-Dev.ps1 [-Empty]` and `scripts/Start-E2E.ps1 [-Stop] [-Keep] [-Setup]`: copies with the AppHost path. They pass
  their settings to `aspire start` as arguments, since the user secrets can win over environment variables; for E2E the
  volume `kalla-e2e-postgres` and `--FakeGateway:Enabled=true`. With `E2E:Enabled` the AppHost refuses to start without
  the fake gateway. `-Setup` starts the setup wizard's stack on `kalla-e2e-setup-postgres`, with `--Setup:Try=true` and the
  fake gateway, without `E2E:Enabled`.
- **Seed** (migration service, only when `config."Collections"` is empty; never in Production): the development
  embedding profile `dev-embedding` with its fixed id (gateway model `bge-m3`, which the FakeGateway serves, 1024 dims,
  ceiling `Eu` like the pilot's EU-hosted profile); demo departments 1000/3000/5000 synced from the
  fake catalog; a `public` collection *Exempelkommun* with an upload source holding
  `tests/evaluation/smoke/documents/*` (no crawl needed offline) and its 30 smoke questions as the evaluation set;
  assistant *Demo-assistent* (`public`); client *Open WebUI (dev)* at ceiling `internal` with key `kalla-sk-` from
  `Secret("dev-key", 43)` and `PortalUrl` the stack's Open WebUI (`Seed:DevClientPortalUrl`, set by the AppHost); a
  local `IKeyProvider` key file under the AppHost's user-secrets directory.
- **Dev URL-list seed** (dev and test hosts only, until the admin's set-up endpoints exist): `scripts/dev/seed_url_list.py` runs `seed-url-list.sql` with psql against a local
  database only (`--docker` runs psql in the Postgres container, `--socket` over its Unix socket as `postgres`). It
  finds or creates a hand-made department (unless `--department-id` names a synced one; the org sync then marks it
  inactive, which the worker ignores), a published `public` collection on the embedding profile named by `--profile`
  (not by `IsDefault`) and a URL-list source on the migrator's published platform `url-list` pipeline (it creates no
  pipelines), and enqueues a sync as "sync now" does (priority 10, dedup `sync:{id}`, `MaxAttempts` 3). It takes the
  version lock as `ConfigWrites` does and leaves the version bump to the config triggers; it writes no audit entry.
  Steps: `docs/develop/local-development.md`, *Seed a URL-list source and query retrieval* (the first run's steps are
  history in `plans/archive/docs/p1a-local-run.md` §4). `--api-key` also creates, insert-if-absent, an
  `internal` client at ceiling `public`, an `sk` key scoped to the seeded collection and valid for 30 days (hashed in
  Python as HMAC-SHA256 under `KALLA_DEV_KEY_PEPPER`, tied to `KeyHasher` by a shared test vector, so the plaintext
  never reaches psql; printed once when created) and the `public` `DataProtectionPolicies` row if absent. A key can
  also come from `POST /api/keys`.
- **Against a real local gateway** (gateway AppHost running): AppHost user secrets `FakeGateway:Enabled=false`,
  `Gateway:BaseUrl=https://localhost:<gateway port>`, `Gateway:Key=<the service's dev credential key>`. In the gateway's admin,
  add the Ollama provider with model `bge-m3` (the gateway's `Ollama:Enabled` brings `qwen2.5:0.5b` for chat) and an
  alias matching our profile's model name, or (from gateway release 1) point that alias at FakeLlm model
  `fake-embed-1024`. Older gateways' FakeLlm embeddings (8 dims) are refused by our dimension check with a clear error.
- **Gateway key PII policy**: every key embeddings run as (the credential keys of api and worker, and the assigned keys
  of assistants and knowledge bases) must have gateway `PiiPolicy` `Off` or `Allow` for `/v1/embeddings`, never
  `Redact`/`Block` (a redacting key would silently change queries containing personnummer); the knowledge role checks
  its credential key at startup with a canary embedding, and every call's `x-fors-pii` answer (knowledge design §5.2,
  §5.6).

## 5. Container images

### 5.1 Overview

| Image | Built by | Base | User | Root fs | Health probe | Expected size |
|---|---|---|---|---|---|---|
| `kalla/api`, `worker`, `admin`, `migrations` | `dotnet publish -t:PublishContainer` | `aspnet:10.0.16-noble-chiseled-extra@sha256:d423…` | 1654 | read-only, tmpfs `/tmp` | `dotnet Kalla.<X>.dll --health-check` (`ExitIfHealthProbeAsync`, `FORS_HEALTHCHECK_URL` default `https://localhost:8443/health/ready`) | 160–220 MB (admin + UI ~230 MB) |
| `kalla/fake-gateway` | SDK container | `noble-chiseled` | 1654 | read-only | same | ~130 MB |
| `kalla/postgres` | `images/postgres/Dockerfile` (a few lines, §5.2) | stock `pgvector/pgvector`, digest-pinned (pgvector 1.0.0 on Postgres 17) + PGDG `pgbackrest` package | 999 (`postgres`) | read-only, tmpfs `/tmp` (pgBackRest lock path), `/var/run/postgresql` | `pg_isready -d ragdb` | stock image + the `pgbackrest` package, *to verify* |
| `kalla/parser` | `src/parser/Dockerfile` | `python:3.12-slim-trixie` (digest-pinned; parser design §12) | 10001 | read-only, tmpfs `/tmp` (1 GB: tmpfs counts against the memory limit) | `python -m ume_parser.health` (HTTPS GET `/health/ready`, exit code; no curl) | budget ≤ 4.0 GB with the NER model (measured 2.88 GB; torch CPU + models; Tesseract `swe` only; no LibreOffice, EasyOCR or `python-oxmsg`; parser design §12) |
| `kalla/clamav` | `images/clamav/Dockerfile` | `clamav/clamav-debian:1.4.7_base` (1.4 LTS, `_base` = no bundled signatures; digest-pinned) | 1000 (the image's `clamav`; entrypoint `/init-unprivileged`) | read-only, volume `/var/lib/clamav`, tmpfs `/tmp` (clamd's local socket) | a real scan of a small file through clamd (`clamdscan`), not `--ping`: after a failed reload clamd still answers PONG with no engine (§5.5) | 223 MB (measured) + ~110 MB signatures in the volume |
| `kalla/renderer` | `images/renderer/Dockerfile` (§5.4) | `mcr.microsoft.com/playwright:v1.65.1-noble`, digest-pinned, its Ubuntu packages upgraded at build time from a dated snapshot of Ubuntu's archive (`UBUNTU_SNAPSHOT`, so a cached build and a fresh one install the same packages) and Node from NodeSource at an exact version (`NODEJS_VERSION`, checked after the upgrade); the release records the digest and the SBOM; npm and yarn removed, Chromium headless shell only, flattened | 10002 | read-only, tmpfs `/tmp` (512 MB) | TCP connect to port 3000 (no secret) | 1.48 GB (A-10) |

All Dockerfiles: digest-pinned `FROM`, multi-stage, `apt-get` versions from the pinned base only (the renderer and the parser: from a dated snapshot of the archive, their rows above), no package caches,
`LABEL org.opencontainers.image.source/version/revision`, `USER` numeric, no shell needed at runtime for the .NET
images (chiseled). Compose adds `read_only`, `cap_drop: [ALL]`, `no-new-privileges` (the gateway's `x-hardened`
anchor). The renderer image (`images/renderer/`, Playwright server + Chromium, §5.4) is built with the others.

### 5.2 Postgres (stock image + pgBackRest)

- **Image**: `kalla/postgres`, derived from the stock `pgvector/pgvector` image for pgvector 1.0.0 on Postgres 17
  (`FROM` by digest) with only the PGDG `pgbackrest` package and `pgbackrest.conf` added (simplification pass §14);
  pinned by digest in the release bundle (`KALLA_POSTGRES_IMAGE`). **Reused across releases** (#1469): `release.yml`
  writes the previous release's `KALLA_POSTGRES_IMAGE` (its tag and digest) into the new bundle when nothing the image
  is built from (`images/postgres/**`, `deploy/pgbackrest/pgbackrest.conf`) changed since that release's tag, and
  builds and publishes a new image only when something did; the release notes say which. No compile, no dictionary, no extension build. Supersedes
  the "own container everywhere" decision (simplification pass §3). Managed Postgres is allowed where pgvector ≥ 0.8 and the settings of
  §6.2 are available.
- **Init scripts are mounted, not baked**, as in the gateway: kalla-bootstrap copies `deploy/postgres/init.sql` into the
  `kalla-config` volume as `postgres-init/10-roles.sql`, mounted at `/docker-entrypoint-initdb.d` (roles from
  `/run/postgres-secrets/*_password`, database `ragdb`, `CREATE EXTENSION vector` as bootstrap superuser, data-model
  §1); `postgresql.conf` and `pg_hba.conf` are mounted from `kalla-config` the same way, at `/run/config`.
- **A newer pgvector on an existing database** (user, 2026-12-21): `ALTER EXTENSION vector UPDATE` runs in `ragdb` as
  the superuser once the new image runs and before the migrations, never by hand. In the Compose form and the Portainer
  stack the one-shot `kalla-roles` runs it on every update (nothing happens when the version is current);
  `rolling-update.sh --with-postgres` and `deploy/kubernetes/deploy.sh` run it themselves (§7.3).
- **Image test** (CI job `images`, `deploy/postgres/test.sh`): start the pinned image, run `init.sql`; `SELECT
  extversion FROM pg_extension WHERE extname='vector'` equals the expected version; an HNSW index builds on 1024-dim
  vectors; `pg_stat_statements` loads; `wal_compression=lz4` is accepted; `pgbackrest` runs as uid 999 on the
  read-only root file system and `archive_command` pushes WAL from inside the container to a local test repository
  (`pgbackrest check`). The Swedish search tests are .NET tests (`SwedishTextSearchTests`, data-model §3.1).
- **The decompounder against Postgres `ispell`** (done in P0, to-verify 128): with the same `sv_SE` word list on a
  103-word umea.se sample the .NET decompounder loses no recall and gains a lot
  ([`../archive/p0/results-b.md`](../archive/p0/results-b.md)).

### 5.3 Parser image (`src/parser/Dockerfile`)

Stage 1 `python:3.12.16-slim-trixie` by digest + uv (copied from the pinned `ghcr.io/astral-sh/uv` image): `uv sync
--frozen --no-dev --no-install-project` (`docling-slim` with selected extras at the pin in `pyproject.toml`, `pypdfium2`, `defusedxml`,
`psutil`, `pillow`, and `opencv-python-headless` and `pandas` as direct dependencies, so no `libgl1` or fonts are
needed), then `python scripts/download_models.py --out /opt/models` (pinned revisions and SHA-256, Docling models and
the KB NER model; the **only** step with network) and `python scripts/remove_ffmpeg.py` (OpenCV without the FFmpeg its
wheel bundles, parser design §12). Stage 2 same base, apt from a dated `snapshot.debian.org` (≥ 7 days
old): only `tini tesseract-ocr tesseract-ocr-swe`; copy the venv and models; `USER 10001`; env `HF_HUB_OFFLINE=1 TRANSFORMERS_OFFLINE=1 OMP_NUM_THREADS=${PARSER_THREADS}`;
`ENTRYPOINT ["tini","--"]`, `CMD ["python","-m","ume_parser"]`: a supervisor that starts uvicorn (API only) and
`PARSER_WORKERS` pre-warmed conversion processes plus one inspect process and one NER process `ner-0` (parser design
§10.1; env `NER_THREADS` 2, `NER_QUANTIZE` 1, `NER_QUEUE` 4, `NER_PERSON_LABELS`; called only when the personal-data
stage's gate allows, processing design §9.6). **No `uvicorn --workers` and no `--limit-concurrency`**: the latter
counts every connection, so health probes would be refused while all slots are busy. Request limits: 60 MB body, 20
pages per request, 2 000 pages per document, 120 s deadline, inspect 10 s (parser design §11.1). GPU variant later as
a second target (`--target gpu`). A `test` target runs the offline tests during the build. Port **8000**: plain HTTP
in dev, TLS through `PARSER_TLS_*` in production Compose. Size budget ≤ 4.0 GB with the NER model; measured 2.88 GB.

### 5.4 Renderer image (`images/renderer/Dockerfile`)

Decided 2026-11-07 (Decisions "JavaScript rendering"; connectors design §8), checked in the spike (A-9, results-a row
29): the official Playwright image pinned by digest (`mcr.microsoft.com/playwright:v1.65.1-noble@sha256:1507cbfc…`,
2.56 GB with Firefox and WebKit), kept to the Chromium headless shell and flattened to one layer (1.48 GB, A-10), plus
`playwright-core` installed at
build time from a lockfile (`npm ci`; the image carries no Playwright package, and `npx` would download at start,
which fails without a network). It runs only `node …/cli.js launch-server --browser chromium --config <file>` with
`{ chromiumSandbox: true, wsPath: <secret from the environment> }` (`run-server` launches with `--no-sandbox` and
ignores the client's sandbox option); the path is a secret that kalla-bootstrap generates (`kalla-secrets/renderer/ws-path`,
mounted read-only): the service's entrypoint reads it into `KALLA_RENDER_WS_PATH` and starts the image's `start.sh`,
and without it the renderer refuses to start; WebRTC disabled by one
Chromium flag in the config (`--force-webrtc-ip-handling-policy=disable_non_proxied_udp`). No other process, no
logic, no volume but that secret. User 10002, `read_only` with a sized `tmpfs` `/tmp` (no `shm_size`: Playwright passes
`--disable-dev-shm-usage`), `cap_drop: [ALL]`, `no-new-privileges`, and a **seccomp profile kept in
`images/renderer/`: Moby's default plus `clone`, `unshare` and `chroot`**, so Chromium's own sandbox (user namespaces
and its seccomp filter) works; Docker's default profile fails it. `compose.hardened.yaml` applies that profile
(`images/renderer/seccomp.json`); `compose.rag.yaml` alone, and with it the Portainer stack (Portainer cannot read the
file), runs the renderer with `seccomp=unconfined`, Chromium's own sandbox still on. To check on the production Linux host: Ubuntu's
`apparmor_restrict_unprivileged_userns` may block the user namespaces. Memory 2 GB and 2 CPUs by default
(`compose.host-24g.yaml` may raise them; the spike peaked at 215 MB), `pids_limit`, a health check; one shared browser
per container, so a restart is the recycle. Only on the internal `kalla-render` network (§6.1): Chromium has no route out
and no external DNS; the worker fetches and fulfils every request.

### 5.5 ClamAV image (`images/clamav/Dockerfile`)

Official ClamAV LTS image plus our `freshclam.conf` and `clamd.conf`. **Decided: no internal mirror**; freshclam uses
the official `database.clamav.net` directly, checks 4 times a day; `clamd` on TCP 3310 for the worker (`INSTREAM`),
`StreamMaxLength 60M` (uploads are ≤ 50 MB), `MaxFileSize 60M`, `MaxScanSize 200M`, `ConcurrentDatabaseReload no` on a
16 GB host (avoids doubling memory during reload; scans wait ~30 s) and `yes` on 24 GB. If `database.clamav.net` is
unreachable the signatures age; the worker reads their age with `zVERSION` every 10 minutes (connectors design §11) and
reports `degraded` after 48 h and `unhealthy` after 7 days, and then stops ingesting new files (fail closed).

The base and user are in §5.1. The image's unprivileged entrypoint ignores the `CLAMD_CONF_*`/`FRESHCLAM_CONF_*` variables and passes
`--checks=${FRESHCLAM_CHECKS}`, so the image sets `FRESHCLAM_CHECKS=4`, and a deployment changes a setting only by
mounting a conf file: with the overlay `compose.clamav-conf.yaml`, kalla-bootstrap writes copies of the image's two confs
into `kalla-config/clamav`, which kalla-clamav mounts at `/etc/clamav`. `init-deployment.sh` adds the overlay for
`--host-memory 24` (the 24 GB profile: `ConcurrentDatabaseReload yes`, `TestDatabases yes`) or for
`--freshclam-proxy HOST:PORT` (freshclam through IT's
egress proxy). Other settings: **`TestDatabases no`** on the 16 GB profile, because freshclam's test load of an update
reaches 1.9–2.0 GiB, over the 1.5 GB limit (CVD signature verification still runs; accepted); **`AlertExceedsMax
yes`**, so a limit hit comes back as `Heuristics.Limits.Exceeded.*` and is never reported clean (connectors design
§11). The health check is a real scan, because with `ConcurrentDatabaseReload no` a failed reload leaves clamd
answering PONG with no engine. An unhealthy container keeps running (the entrypoint ends in `tail -f`), so
`rag-restart-unhealthy.timer` (every minute, `deploy/host/`) restarts containers labelled
`kalla.restart-unhealthy=true`, a label `compose.hardened.yaml` sets on kalla-clamav and kalla-renderer; no autoheal
container and no Docker socket in a container. `images/clamav/test.sh`
re-runs these checks and runs in the `images` CI job (§8.2).

**The scan is optional** (Decisions "Malware scan optional"; connectors design §11): the worker's `ClamAv:Mode` is
`on` (default) or `off`.

- **Compose and Portainer** (one definition, `compose.rag.yaml`): `kalla-clamav` runs only with the profile `clamav`,
  and the worker's dependency on it is not required. The worker's `ClamAv__Mode` is a secret file that kalla-bootstrap
  writes on every run: `on` while `COMPOSE_PROFILES` has `clamav`, else `off`; a change of the profiles recreates
  the worker.
- **`init-deployment.sh`** (§7.1): a first run writes `COMPOSE_PROFILES=clamav`; `--profiles LIST` sets the list, and
  one without `clamav` (an empty one too) leaves the scan off. A re-run without the option keeps the `.env` value.
- **Kubernetes:** `kalla-clamav` is its own component, `components/clamav`, in the example by default. Leaving it out
  goes together with `ClamAv__Mode=off` in the worker's configuration.

A worker asked for `on` with no clamd running fails closed: files wait with `clamav.unavailable`.

## 6. Production Compose

### 6.1 Networks

The networks are `compose.rag.yaml`'s. The overlay `compose.hardened.yaml` (`init-deployment.sh --hardened`) gives each
a fixed subnet in 172.30.0.0/16, so the host firewall (`deploy/host/docker-user-firewall.sh`, `DOCKER-USER` chain) can
target each one; `deploy/host/install.sh` enables the firewall only with that overlay, and without it Docker assigns
the subnets and the Egress column below does not apply. `(+b)` = the P2 b slots (`compose.rolling.yaml`); the pilot
runs one slot.

A container sends **all** its egress through the network that holds its default route, so Compose pins that route
with `gw_priority`: kalla-api and kalla-admin leave through `llm`, kalla-worker through `kalla-crawl` (measured: without it
kalla-api's default route went via `kalla-edge`). Each network's allow-list is therefore everything its members call, and
networks with an allow-list may also reach the host's upstream DNS resolvers. New connections from every Compose
subnet to the host itself are rejected (`INPUT`). `rag-firewall.service` applies the rules after Docker starts and
`rag-firewall.timer` re-applies them every 15 minutes, because the allow-lists name hosts. When the gateway and
Keycloak run on the same host (the interim gateway of Decisions "Interim gateway for P1a"), an allow-listed endpoint (gateway, OIDC authority,
OTLP, the ClamAV mirror, the backup endpoint) that resolves to this host is an exception to the `INPUT` reject for the subnets
allowed to reach it, and the egress chain matches such endpoints by their original destination
(`--ctorigdst`/`--ctorigdstport`), since a proxy container on the host is reached through DNAT.

`llm` is the gateway's network in the Portainer stack, where kalla-admin and kalla-proxy also join the gateway's `edge`
network (§7.1). A stack without the gateway defines `llm` itself and has no `edge` network.

| Network | Subnet (`compose.hardened.yaml`) | `internal` | Members | Egress |
|---|---|---|---|---|
| `kalla-edge` | 172.30.1.0/24 | no | kalla-api(+b), kalla-admin(+b); with their profiles kalla-openwebui, kalla-openwebui-setup (`openwebui`) and kalla-proxy (`proxy`) | none: inbound only (the published ports; replies pass as established connections). With the profile `openwebui`, whose default route it holds: Open WebUI's OIDC provider (`KALLA_OPENWEBUI_OIDC_PROVIDER_URL`, else `KALLA_OIDC_AUTHORITY`); Open WebUI calls kalla-api inside the network |
| `kalla-data` | 172.30.2.0/24 | **yes** | kalla-postgres, kalla-api(+b), kalla-admin(+b), kalla-worker, kalla-migrate | none |
| `backup` (`compose.backup.yaml`) | 172.30.16.0/24 | no | kalla-postgres (pgBackRest `archive-push` and backups, §7.4) | firewall: only the S3 endpoint of the backup target (`KALLA_BACKUP_ENDPOINT`); none with a mounted share (§7.4) |
| `llm` | 172.30.3.0/24 | no | kalla-api(+b), kalla-worker, kalla-admin(+b) | firewall: the gateway's address and port (`KALLA_GATEWAY_URL`); for api and admin, whose default route it holds, also the OIDC authority (`KALLA_OIDC_AUTHORITY`: the shared Keycloak in the pilot, `login.microsoftonline.com` with Entra from P2; from P2 Graph for the admin's member-group lookup and the api's JWKS, Graph and OBO, identity design §7–§9) and the OTLP endpoint (`KALLA_OTEL_ENDPOINT`); one more destination per `--allow llm=HOST[:PORT]` (the gateway's Integration API for the admin's cost and budget read-back) |
| `kalla-ingestion` | 172.30.4.0/24 | **yes** | kalla-worker, kalla-clamav | none |
| `kalla-render` | 172.30.18.0/24 | **yes** | kalla-worker, kalla-renderer (connectors design §8.3) | none: the renderer has no other network, so Chromium reaches nothing but the worker; the host's `INPUT` rule rejects the subnet (the bridge gateway answers at the IP level, A-9) |
| `kalla-parser` | 172.30.5.0/24 | **yes** | kalla-worker, kalla-parser | none (parser has no other network) |
| `kalla-crawl` | 172.30.6.0/24 | no | kalla-worker (default route; the renderer is **not** on it: the worker fetches and fulfils every browser request, connectors design §8.3) | firewall: the gateway and the OTLP endpoint (the worker's calls leave here), the allow-list `KALLA_CRAWL_ALLOW` (municipal hosts), then nothing private (RFC 1918, CGNAT, loopback, link-local, documentation, multicast, reserved), the rest of the Internet; app-level `IEgressGuard` in addition |
| `kalla-mirror` | 172.30.7.0/24 | no | kalla-clamav | firewall: only `database.clamav.net:443` (decided: no internal mirror), or only freshclam's proxy (`KALLA_FRESHCLAM_PROXY`) |
| `mcp` (P2) | *to allocate* | **yes** | kalla-api(+b) and kalla-admin(+b) (in-process tool hub; skill gate, discovery, drift polling), hosted MCP servers; never kalla-worker | none |
| `mcp-<name>-egress` (P2) | one per hosted server (172.30.8.0/21 proposed, tools design §15) | no | that MCP server | firewall: only its wrapped system's address and port |

Ports (`${KALLA_*_BIND:-0.0.0.0}`): `kalla-api` `0.0.0.0:8543`, `kalla-admin` `0.0.0.0:9543` (with `compose.rolling.yaml`:
`kalla-api-b` `:8544`, `kalla-admin-b` `:9544`) → container 8443, and with the profile `proxy` `kalla-proxy` `0.0.0.0:443` →
container 8443. A reverse proxy terminates public TLS and re-encrypts to kalla-api and kalla-admin: the operator's own
(gateway runbook *Reverse proxy and PKI*; `deploy/proxy/nginx.conf.example` has the routes) or the stack's `kalla-proxy`
with the operator's certificate (`KALLA_PROXY_CERTS_DIR`). Open WebUI (profile `openwebui`) publishes
`127.0.0.1:3000` (`KALLA_OPENWEBUI_BIND`, `KALLA_OPENWEBUI_PORT`) → container 8080 in plain HTTP, a proxy
terminating TLS. Nothing else is published. With `compose.hardened.yaml` and `KALLA_PROXY_SOURCES`
(`--proxy-address`) the host firewall admits only those source addresses to the published ports of kalla-api, kalla-admin,
their second slots and Open WebUI. These networks are per host;
across hosts (§6.4) services talk over the routed LAN with TLS, never a Docker overlay network.
The proxy keeps the gateway's 1 MB body limit except on the admin upload route
(`PUT /api/upload-batches/{batchId}/files/{n}`): `client_max_body_size 60m` and `proxy_request_buffering off` there
(admin design §2.2).

### 6.2 Resource zones on the pilot host (8 vCPU)

Compose keys per service: `cpus`, `mem_reservation`, `mem_limit`, `pids_limit` (`compose.rag.yaml`; the 24 GB column is
`compose.host-24g.yaml`) and, with `compose.hardened.yaml`, `cpu_shares` (cgroup v2 maps it to `cpu.weight`). With that
overlay the ingestion services also get `cgroup_parent: rag-ingestion.slice` (`KALLA_INGESTION_SLICE`; empty where the
slice is not installed), a systemd slice installed by `deploy/host/install.sh` from `deploy/host/rag-ingestion.slice`
that caps the **whole zone** (requires cgroup v2 with the systemd cgroup driver: *to
verify* on the host image).

| Container | Zone | `cpus` | `cpu_shares` | `mem_reservation` | `mem_limit` 16 GB | `mem_limit` 24 GB | `pids_limit` | Notes |
|---|---|---|---|---|---|---|---|---|
| kalla-postgres | data | 3.0 (development: 2.0) | 1024 | 2g | 3g | 5g | 512 | `shm_size: 1g`; settings below; limit sized from the P0 measurement, including `archive-push` and the scheduled `pgbackrest backup` running inside it (§7.4) |
| kalla-api (P2 + kalla-api-b) | data | 2.0 each | 1024 | 384m | 1g each | 1.5g each | 512 | `DOTNET_GCHeapHardLimitPercent=0x4B` |
| kalla-admin (P2 + kalla-admin-b) | control | 1.0 each | 512 | 256m | 512m each | 768m each | 256 | `DOTNET_GCHeapHardLimitPercent=0x4B` |
| kalla-migrate | – | 1.0 | 512 | – | 512m | 512m | 128 | one-shot; `DOTNET_GCHeapHardLimitPercent=0x4B` |
| kalla-worker | ingestion | 1.5 | 256 | 512m | 1.5g | 2g | 512 | `DOTNET_GCHeapHardLimitPercent=0x4B` |
| kalla-parser | ingestion | **4.0** (half the host; development: 2.0, 1 worker × 2 threads) | 128 | 2g | 3.5g (1 worker × 4 threads) | 6g (2 workers × 2 threads) | 256 | `PARSER_WORKERS`, `PARSER_THREADS`, `PARSER_SLOT_MAX_RSS_MB`, `NER_*`; the NER process (`ner-0`, ≈ 0.5 GB model) shares this limit with a 2 800 MB slot watchdog, tight at 3.5g: measured in P0/R1 (*to verify*) |
| kalla-clamav | ingestion | 1.0 | 128 | 1.2g | 1.5g | 3g | 128 | only with the Compose profile `clamav` (a first `init-deployment.sh` run's default; `--profiles` without it leaves it out, §5.5); `ConcurrentDatabaseReload`, `TestDatabases` §5.5; 1.05–1.13 GiB with signatures loaded (measured) |
| kalla-renderer | ingestion | 2.0 | 128 | 256m | 2g | 2g | 512 | only with the Compose profile `render` (`init-deployment.sh --profiles`, #505; without it `browser` sources fail with `render.not_configured`); one shared Chromium (§5.4); 167–215 MB peak measured on fixtures (A-9, A-10); real sites in A-13. The worker also carries Playwright's Node driver (≈ 150–175 MB RSS), inside its own limit |
| `rag-ingestion.slice` | ingestion | `CPUQuota=500%` | `CPUWeight=25` | – | `MemoryMax=7G` | `MemoryMax=11G` | – | zone cap |
| kalla-openwebui (profile `openwebui`) | edge | 1.0 | 512 (in `compose.rag.yaml`) | 512m | not co-hosted | 1.5g | 256 | §12.8 |
| `kalla-mcp-<name>` (P2) | tools-hosted | 0.5 each | 256 | – | 384m each | 384m each | – | hosted MCP servers, profile `mcp` in `compose.rag.yaml` (tools design §8.3) |

**During development** (user, 2026-10-31) `compose.rag.yaml` keeps every `cpus` cap at 2 or less, so the stack starts
on any host with 2 cores or more (the CI runner included): postgres 2.0, parser 2.0 with `PARSER_THREADS=2`.
`compose.host-24g.yaml` restores the pilot caps (postgres 3.0, parser 4.0). The pilot's CPU sizing is set again before
go-live with the R1 release test (§8.3). Memory limits are unchanged.

The renderer is inside `rag-ingestion.slice`, so the sum of the ingestion containers' limits (8.5 GB on a 16 GB host) is
above the slice's `MemoryMax=7G`: the slice is the cap, and the parser, ClamAV and the renderer do not peak together
(to measure in A-13 and R1). Sum of memory limits (ingestion containers counted at the slice cap, the one-shot migrator included), pilot with one
slot (seven long-running containers, no Redis): 16 GB host ≈ 12 GB (OS and Docker keep ~2 GB; limits are not all
reached at once); 24 GB host ≈ 18.75 GB, ≈ 20.25 GB with Open WebUI. P2 adds the b slots, Redis (256m,
[`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.12) and 384m per hosted MCP server (`kalla-mcp-kommun`): ≈ 14.1 GB on a
16 GB host and ≈ 21.6 GB on a 24 GB host, so P2 uses the 24 GB host **with Open WebUI on its own VM** (decided by the user
2026-10-30 in the consistency pass); the in-process tool hub may need a larger `kalla-api` limit, measured in P2. Under
CPU contention the data plane (weight 1024) gets about 4× the CPU of each ingestion container; the slice keeps the ingestion zone at 5 cores even when every ingestion container is
busy. The R1 release test (§8.3) confirms or corrects these numbers.

**Postgres settings** (`deploy/postgres/postgresql.conf`, copied into `kalla-config` by kalla-bootstrap, mounted and passed with `-c config_file=`; 16 GB / 24 GB):
`max_connections=100` (data-model §1.1), `shared_buffers=768MB / 1536MB`, `effective_cache_size=2GB / 3500MB`,
`work_mem=8MB`, `maintenance_work_mem=512MB / 1GB` (HNSW builds), `max_parallel_maintenance_workers=2`,
`max_worker_processes=8`, `jit=off`, `random_page_cost=1.1`, `effective_io_concurrency=200` (SSD storage and
short queries, #500; measured in results-a A-22), `wal_level=replica`, `archive_mode=on` (in effect with `compose.backup.yaml`; `compose.rag.yaml` alone passes `-c archive_mode=off`, §7.4),
`archive_command = 'pgbackrest --stanza=ragdb archive-push %p'` (synchronous, inside the container, §7.4), `archive_timeout=60`, `wal_compression=lz4` (the stock image
is built `--with-lz4`, checked by `deploy/postgres/test.sh`), `ssl=on` with the internal CA, `log_statement=none` (gateway),
(autovacuum stays at the server defaults; `autovacuum_vacuum_scale_factor=0.02` and `autovacuum_vacuum_cost_limit=2000` are
storage parameters of `content."Jobs"` only, data-model §4.1, settled at the H2 sync point),
`shared_preload_libraries='pg_stat_statements'` (capacity metrics, §9). The file also sets `listen_addresses='*'`,
`ssl_cert_file`/`ssl_key_file`/`ssl_ca_file` under `/run/certs/` and `hba_file='/run/config/pg_hba.conf'` (the gateway's
mount paths); it holds the 16 GB profile with the 24 GB values as comments, and for a 24 GB host kalla-bootstrap writes
the three memory settings into `kalla-config`'s copy (`KALLA_HOST_MEMORY=24`, which `compose.host-24g.yaml` sets on
kalla-bootstrap), so there is one `postgresql.conf`
(`init-deployment.sh --host-memory 24` adds the overlay). `DOTNET_GCHeapHardLimitPercent=0x4B` (75 %) is set on
**every** .NET container (api, worker, admin, migrations), not only the api ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §4).
GC settings in the environment are **hexadecimal**: `75` would be read as 117 % and ignored (measured, to-verify #124).

**Multi-host database profile** (P2; 64 GB database host D, §6.4; estimate, confirmed by the scale test):
`max_connections=100` (budget rule: data-model §1.1; the sums per topology are 35 connections on the pilot, 56 at three
hosts and 93 at five, performance pass §3.1; a further processing host at five-host scale exceeds 100, which is the
PgBouncer trigger below), `shared_buffers=16GB`, `effective_cache_size=48GB`,
`autovacuum_work_mem=2GB`, `autovacuum_max_workers=5`, `max_parallel_maintenance_workers=4`, `max_wal_size=16GB`,
`checkpoint_timeout=15min`, `random_page_cost=1.1`, `effective_io_concurrency=200`; per-table settings on `Chunks`,
`CrawlHosts`, `CrawlRuns` are in data-model §2.2 ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.2). When an HNSW
vacuum on `Chunks` takes more than 6 hours, the index is rebuilt monthly with `REINDEX INDEX CONCURRENTLY` (needs twice
the index's space). **No connection pooler up to five hosts**: the budget fits, and backends hold no dictionaries
(stock image, decompounding in .NET), so a backend takes ≈ 10 MB (*estimate*); the Postgres memory limit is sized from
the P0 measurement. PgBouncer (transaction mode for `kalla_api` and `kalla_worker`) comes only when the budget
exceeds `max_connections` at the planned instance count, backend memory exceeds 15 % of RAM, or on Kubernetes (§10;
recipe: performance pass §3.1).

### 6.3 Volumes, secrets, hardening

| Volume | Mounted in | Notes |
|---|---|---|
| `kalla-postgres-data` | kalla-postgres (rw; backups run inside it, a restore runs in a one-off container of the same image, §7.4) | LUKS-encrypted host disk (plan §8a baseline) |
| `kalla-blobs` → `/data/blobs` | kalla-worker (rw), kalla-admin (rw, uploads), kalla-api (**read-only**, citation downloads, knowledge design §3.5) | one container `rag/` and the worker's `spool/`, both created by kalla-bootstrap (`1654:1654`, mode 0750); write-once keys (data-model §9); single host only: beyond one host the S3-compatible object store (bucket `rag`) replaces this volume (§6.4). Master key files (file key provider, plan §8a): `rag-chat-<level>` only in kalla-api and kalla-admin, and only once A1 allows stored chat content (none in P1, weakness review §4); `rag-blob-internal` in kalla-worker and kalla-admin (uploads) and read-only in kalla-api (downloads); `public` blobs are not encrypted. P2: kalla-api also writes `chat-tmp/` (chat attachments, chat design §15.2), so its mount becomes read-only plus a writable `chat-tmp/` sub-mount |
| `kalla-clamav-db` → `/var/lib/clamav` | kalla-clamav | signatures |
| `kalla-certs`, `kalla-secrets`, `kalla-config` | written by kalla-bootstrap (§7.1); every other service mounts only its own sub-path, read-only | certificates, secrets and static configuration (below); `kalla-secrets/openwebui-feedback` is the one sub-path another service writes (kalla-openwebui-setup) |
| `${KALLA_BACKUP_DIR}` (`DIR/pgbackrest`) → `/var/lib/pgbackrest` | kalla-postgres (`compose.backup.yaml`) | posix pgBackRest repository on the backup share mounted on the host; the volume `kalla-pgbackrest-repo` instead only with `--backup-target local` (test hosts: not off the host); unused with S3 (§7.4) |
| `${KALLA_UPLOAD_BACKUP_DIR}` (`DIR/uploads`) → `/backup` | rag-upload-backup (`compose.backup.yaml`; with `kalla-blobs` read-only) | the upload copy (§7.4); the volume `kalla-upload-copy` with `--backup-target local` |
| `kalla-openwebui-data` → `/data` | kalla-openwebui (`DATA_DIR=/data`, uid 1000), kalla-openwebui-setup | its own SQLite DB (§12.8) |

**On a host disk** (Decisions "Compose host layout and upgrades"): `deploy/compose.host-paths.yaml` binds
`kalla-postgres-data`, `kalla-blobs`, `kalla-pgbackrest-repo` and `kalla-upload-copy` under `KALLA_DATA_ROOT`
(`postgres/` owned by 999, `blobs/` by 1654, `pgbackrest/`, `upload-copy/`); `init-deployment.sh --data-root <dir>`
selects the overlay and creates them. The upgrade scripts and `doctor.sh` read the mounts from `docker inspect`, so a
site's own layout is found too.

Open WebUI runs on SQLite with one worker and task generation off. When its trigger fires (CPU > 80 % of its VM, or
p95 overhead > 100 ms at peak; P2 onwards, on its own VM) it gets its own Postgres (never `ragdb`), `UVICORN_WORKERS` > 1
and `WEBSOCKET_MANAGER=redis` with its own Redis.

The services read their secrets and certificates as files, never from their environment (gateway `compose.prod.yaml`). kalla-bootstrap generates them, or writes them from its own variables (a gateway key issued by hand, a declared client secret, the backup target's S3 credentials: values kept in `deploy/.env`, mode 600, as Portainer keeps them in the stack's variables), into the volumes `kalla-secrets` and `kalla-certs` (§7.1). The client secrets typed in the setup wizard are settings encrypted with Data Protection instead (Decisions "Setup wizard", identity §19), and `Setup__Secret` (kalla-admin; the setup code's key) is one more generated file. Each service mounts its own sub-path, read-only: `kalla-secrets/<service>`
→ `/run/app-secrets` (key-per-file: `ConnectionStrings__ragdb`, `ConnectionStrings__redis` (P2, multi-host only; without it the in-memory `IRateLimitStore`/`ISharedCache` are used), `Security__KeyPepper`,
`Gateway__Key` (the service's credential key of the gateway integration *Källa*, gateway-changes §5.1; the worker's allows `OnPrem` and `Eu` only, and its non-on-prem LLM calls send `Eu`), `BlobStore__S3__AccessKey`/`BlobStore__S3__SecretKey` (**per service**, only with `BlobStore:Kind=S3`; bucket policies mirror the mounts above: worker read/write, admin write on `uploads/` and read, api read-only, P2 write on `chat-tmp/`; [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.13), `Security__CrawlKeyPepper` (worker; **from P1** the HMAC key of `HostHash` in security event 5101, generated by kalla-bootstrap; P2 also: HMAC of host names in the Redis crawl leases, [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.6), `ClamAv__Mode` and `Render__Endpoint` (worker; they follow the profiles, §5.5, §5.4), `Oidc__ClientSecret`, `OpenWebUi__JwtSecret`, `KeyProvider__*` (with a key service, K1),
`Security__DownloadGrantKeys__<kid>` and `Security__CacheKeyPepper` (api; knowledge design §4.6, §5.4), `Security__ConversationIdKeys__<kid>` (api; chat design §11.1; the feedback import's `OpenWebUi__AdminApiKey` is in `kalla-secrets/openwebui-feedback`, §7.1), `Security__ToolAuditKey` (api and admin; P2), `Api__ServiceKey` (worker, P2: client `rag-internal`, posts chat-attachment chunks
to the api's internal route, chat design §15.2; issued in the admin UI)), `kalla-certs/<service>` →
`/run/certs` (service cert/key, `ca.pem`, `data-protection.pfx`; P2: the tool identity's Entra client-credentials certificate for
hosted MCP servers, in api and admin only, never the worker, tools design §2.2, §4.6; on a Keycloak deployment the tool identity's credential is instead the secret file `Tools__ClientSecret` in `kalla-secrets/api` and `kalla-secrets/admin`, written by `kalla-bootstrap` from the optional `KALLA_TOOLS_CLIENT_SECRET`, user 2026-11-29), `kalla-secrets/keys` → `/run/keys` (the file key provider's master keys; api, admin and worker), `kalla-secrets/postgres` → `/run/postgres-secrets`, and with `compose.backup.yaml` the pgBackRest repository settings and passphrase
(`kalla-secrets/pgbackrest`, with `repo.conf`) → `/etc/pgbackrest/conf.d` (kalla-postgres only, read-only). Hosted MCP servers get a sub-path of their own, `kalla-secrets/mcp-<name>` (P2, tools
design §8.3). Two services take a secret only from their environment, and neither gets it from `deploy/.env`: Open
WebUI's start wrapper (`deploy/openwebui/start-with-sign-in.py`) and the renderer's entrypoint read the files of their
sub-paths (`kalla-secrets/openwebui`, `kalla-secrets/renderer`) and export them to the process they start.

Hardening: every service but the one-shot kalla-bootstrap (no network; it gives the files to the services' users) uses the `x-hardened` anchor (`read_only`, `cap_drop: [ALL]`, `no-new-privileges`, tmpfs
`/tmp`), numeric `user`, `restart: unless-stopped`, `stop_grace_period` 60 s (api/admin; postgres, so the shutdown
checkpoint is not cut short), 120 s (worker: running jobs get `Worker:StopGraceSeconds` 90 s to finish, then are
released; the worker raises its host shutdown timeout to that grace + 15 s, so Compose must give it at least 105 s).
`compose.rag.yaml` is self-contained (no `aspire publish` output is deployed).

### 6.4 Moving the ingestion zone to its own host

On one host every zone is in `compose.rag.yaml`. `init-deployment.sh` writes the deployment's file list (that file and
the overlays in use) as `COMPOSE_FILE` into `deploy/.env`, so the pilot runs
`docker compose --env-file deploy/.env up -d --wait` (project `kalla`, the file's `name:`).

| Step | Host A (data plane) | Host B (ingestion) |
|---|---|---|
| Compose | the data-plane and control services of `compose.rag.yaml` | its ingestion services (kalla-worker, kalla-parser, kalla-clamav, kalla-renderer) with `compose.ingestion-remote.yaml` (P2: neither the split nor the remote overlay is built) |
| Postgres | publish `5432` on host A's LAN address; `pg_hba.conf` adds `hostssl ragdb kalla_worker <host B>/32 scram-sha-256` | worker connection string `Host=<host A>;SSL Mode=VerifyFull` |
| Blobs | switch `IBlobStore` to S3 (`BlobStore:Kind=S3`, `AWSSDK.S3`; server: the municipality's S3-capable storage if IT offers one, else SeaweedFS, never MinIO built from archived source; postponed decision S2) or Azure Blob (plan §12.1) for admin uploads and worker; migrate `kalla-blobs` with `rag-blob-migrate` command | – |
| Gateway | – | worker on its own `llm` network to the gateway |
| Sizes | ingestion rows removed; postgres gets 4 cpus / 6 GB | parser gets ≥ 6 cpus, 2–4 workers |

P2: a role per host (`data`, `ingestion`, `all`) selects that host's services and gives it only its secrets (host B
gets the worker's secrets only). Nothing of it is built: `init-deployment.sh` has no role option, and one host runs
everything.

**Three and five hosts** (Compose per host, roles per host, decided 2026-10-30; three hosts in P2, five in P3 when
their triggers fire; host sizes and roles per topology: plan §2). Same images on every host; each host runs a chosen set of services and `Worker:Classes`; all share one Postgres, one
Redis and one object store (single node on its own encrypted disk) on the data host D.

| Topic | Rule |
|---|---|
| Networks | routed LAN + host firewall + TLS, no Docker overlay; each host publishes only the ports its peers need on its LAN address (D: 5432, 6379 TLS, 443 S3); `deploy/host/docker-user-firewall.sh` gains a peer list per role; `pg_hba.conf` lists each peer host per role; every host with `fetch` gets the same `kalla-crawl` network, firewall script and `KALLA_CRAWL_ALLOW`, with its own egress canary |
| Compose files | a file per role (`compose.data.yaml`, `compose.api.yaml`, `compose.admin.yaml`, `compose.ingestion.yaml`, `compose.parser.yaml`; none is built: one host runs `compose.rag.yaml`), and a role per host (`data`, `api`, `ingestion`, `processing`, `all`) that gives it its `.env`, certificates and only its secrets |
| Host-local only | parser (each parser host runs its own `parse` worker on its internal `kalla-parser` network), clamd and the renderer (one per fetch host): never published on the LAN |
| Blobs | the object store replaces the `kalla-blobs` volume beyond one host; the upload copy (§7.4) by bucket replication or `rclone`/server tooling |
| Must be single | Postgres primary (plus a streaming standby on another host, required before production beyond the pilot, §7.4), Redis, object store, migrations (one-shot), lease leaders |
| Connections | Σ over instances of pool + LISTEN per role within the role's limit (data-model §1.1), checked at deploy time by `deploy/postgres/connection-budget.sh` |
| Secrets | generated once on the operator's machine, copied per role; master key files reach more hosts, so postponed decision K1 is decided before the first multi-host deployment |
| Scaling ingestion | a sixth host is a second processing host **P** (same Compose files, more parser slots): that is how ingestion grows beyond 10× |
| Failure domains | D down: failover to the streaming standby (register D1), else point-in-time restore from pgBackRest (RPO ≤ 5 min, RTO ≤ 4 h, §7.4); A1 or A2 down: chat continues on the other; F (fetch) down: crawls pause (its leases are reaped within 45 s), uploads are still accepted; P (processing) down: parse and embed jobs queue up, nothing is lost |

## 7. Release bundle and upgrades

### 7.1 `init-deployment.sh` (writes `deploy/.env`; `kalla-bootstrap` generates and never overwrites secrets)

**One bootstrap, one service file** (Decisions "One deployment bootstrap"). Every deployment form gets its
certificates, secrets and derived files from `deploy/portainer/bootstrap.sh`: Compose and the Portainer stack run it
as the one-shot `kalla-bootstrap` into the volumes `kalla-certs`, `kalla-secrets` and `kalla-config`, and Kubernetes'
`create-secrets.sh` runs the same script on the operator's machine (§10). The services are defined once, in
`deploy/compose.rag.yaml`, which Compose runs directly and the Portainer stack is built from (below).
`init-deployment.sh` generates no certificate and no secret.

**The script writes only `deploy/.env`** (mode 600): `COMPOSE_FILE` (`compose.rag.yaml` and the overlays in use, §6.4)
and the variables of `compose.rag.yaml`, which are the Portainer stack's (`deploy/portainer/stack.env.example` lists
them). A re-run reads the file, changes what its options name and keeps every other line; a value set empty removes
its line. A secret it is given (a key file, S3 credentials, `--set-file`) is kept in `deploy/.env`, as Portainer keeps
it in the stack's variables, and `kalla-bootstrap` writes it into `kalla-secrets`. Required are the domain or kalla-api's
host name, and the gateway's URL: an interactive run asks for a missing one, and with `--yes` or without a terminal a
missing one stops the run. The script's header (`--help`) is the option list and wins where this table differs.

| Option | Sets | Notes |
|---|---|---|
| `--domain DOMAIN` | `FORS_DOMAIN` | the host names default to `rag.`, `rag-admin.` and `chat.` under it |
| `--api-host HOST`, `--admin-host HOST` | `KALLA_API_HOST`, `KALLA_ADMIN_HOST` | a name of its own instead; without the domain, kalla-admin's name defaults to kalla-api's. The names go into the two services' certificates |
| `--gateway-url URL` | `KALLA_GATEWAY_URL` | required, an `https://` URL |
| `--gateway-ca-file FILE` | `KALLA_GATEWAY_CA_DIR` (`deploy/gateway-ca`) | the gateway's CA certificate (a gateway on this host: `deploy/certs/ca.pem` of its directory), copied alone to `deploy/gateway-ca/ca.pem`; a file that holds a private key is refused, and the gateway's certificate directory, which holds its keys, is never mounted. Not needed for a gateway with a public certificate |
| `--gateway-secrets-dir DIR` | `KALLA_GATEWAY_SECRETS_DIR` | a gateway on the same host: the directory its migration writes a manifest's keys to (`deploy/portainer/integration-manifest.json`), read as `DIR/Kalla/rag-{api,admin,worker}` |
| `--gateway-credential-key-file SERVICE=FILE` (`api`, `admin`, `worker`) | `KALLA_<SERVICE>_GATEWAY_KEY` | a credential key issued by a gateway admin (gateway-changes §5.1); it wins over the manifest's |
| `--profiles LIST` | `COMPOSE_PROFILES` | `clamav`, `render`, `openwebui`, `proxy`; a first run writes `clamav` (§5.5) |
| `--backup-target DIR\|s3://ENDPOINT/BUCKET[/PATH]\|local` | `KALLA_BACKUP_TARGET`; adds `compose.backup.yaml` | IT's backup storage (S3-compatible or a mounted share; decided with IT). A mounted share gives `DIR/pgbackrest` (`KALLA_BACKUP_DIR`) and `DIR/uploads` (`KALLA_UPLOAD_BACKUP_DIR`); S3 needs `--backup-s3-credentials-file` (`KALLA_BACKUP_S3_KEY`, `KALLA_BACKUP_S3_KEY_SECRET`; `--backup-s3-region`) and sets `KALLA_BACKUP_ENDPOINT` for the firewall, and the upload copy to S3 is not built; `local` = two Docker volumes (test hosts only: not off the host). kalla-bootstrap writes pgBackRest's `repo1` settings from it (§7.4) |
| `--host-memory 16\|24` | `KALLA_HOST_MEMORY` | the §6.2 profile: 24 adds `compose.host-24g.yaml` and `compose.clamav-conf.yaml` (§5.5) |
| `--freshclam-proxy HOST:PORT` | `KALLA_FRESHCLAM_PROXY`; adds `compose.clamav-conf.yaml` | the mounted `freshclam.conf` (§5.5); the `kalla-mirror` network then reaches only the proxy (§6.1) |
| `--hardened` | adds `compose.hardened.yaml` | the host firewall, the ingestion slice and what else §6.1 and §6.2 name; `deploy/host/install.sh` runs before the first `up` |
| `--oidc-authority URL` | `KALLA_OIDC_AUTHORITY` | the sign-in provider; asked for only with `--hardened` (below) |
| `--proxy-address LIST` | `KALLA_PROXY_SOURCES` | the reverse proxy's IPv4 addresses or CIDRs, which the host firewall alone admits to the published ports (#453) |
| `--rolling` | adds `compose.rolling.yaml` | second slots on 8544 and 9544 (§7.3) |
| `--overlays LIST` | `COMPOSE_FILE` exactly | `backup`, `hardened`, `host-24g`, `clamav-conf`, `rolling`; empty: none |
| `--set NAME=VALUE`, `--set-file NAME=FILE` | any other variable | an empty value removes the line, except `KALLA_INGESTION_SLICE`, whose empty value is kept (a host without the slice); for example `KALLA_CRAWL_ALLOW` (the firewall's input and `Crawl__AllowedPrivateRanges` for the worker's `IEgressGuard`, connectors design §7), `KALLA_API_PUBLIC_URL`, the `*_BIND` and `*_PORT` variables, `KALLA_TRUST_DIR`, `KALLA_PKI_DIR`, `KALLA_OIDC_CLIENT_SECRET`; `--set-file` takes the file's first line. `COMPOSE_FILE` and a retired variable (Decisions "Deployment values across releases") are refused |
| `--yes` | – | no questions |

It checks the host names, the two URLs, the profiles, the overlays and the proxy addresses before writing, and the
backup overlay needs a target. Its closing lines are the next steps: `deploy/host/install.sh` (before the first `up`
with `--hardened`), `docker compose --env-file deploy/.env up -d --wait`, kalla-bootstrap's log, the setup code in
kalla-admin's log, `stanza-create` with a backup target, and `escrow-keys.sh`. `KALLA_API_PUBLIC_URL` is not derived:
kalla-api's public address is `https://` and its host name, and where no TLS proxy is in front (neither the profile
`proxy` nor `--proxy-address`) the script notes that the address is then on port 8543 and how to set it.

**`kalla-bootstrap`** (one-shot, `network_mode: none`) is the same service in Compose and in the Portainer
stack. Existing secrets are never overwritten (re-run tests `deploy/tests/compose-bootstrap.sh` and
`deploy/tests/portainer-rerun.sh`, #697). It generates: the internal CA and service certificates (api, admin, worker, parser, postgres), the Data
Protection certificate, passwords for `bootstrap`, `kalla_migrator`, `kalla_api`, `kalla_admin`, `kalla_worker` and the connection strings from them, the pgBackRest repository passphrase (with a backup target; escrowed, §7.4), the key
pepper, the download-grant key (`Security__DownloadGrantKeys__<kid>`, ≥ 32 bytes; a new `kid` on rotation) and the query
cache-key pepper (`Security__CacheKeyPepper`), the conversation-id key (`Security__ConversationIdKeys__<kid>`, ≥ 32 bytes, chat design §11.1), kalla-admin's setup secret (`Setup__Secret`), the crawl key pepper (`Security__CrawlKeyPepper`, worker, from P1a), the renderer WebSocket path secret (`kalla-secrets/renderer/ws-path`, §5.4) and the blob master key of the file key provider (`kalla-secrets/keys/rag-blob-internal`, mode 0400; the only provider built, `openbao` and `azure` come with K1, plan §8a; `rag-chat-<level>` only once A1 allows stored chat content, weakness review §4). Not built: the tool audit HMAC key (`Security__ToolAuditKey`, P2, tools design §9.1) and, on the first multi-host deployment, the Redis certificate, password and ACL from `users.acl.example` (user `kalla`, `~kalla:*`) with `ConnectionStrings__redis` for api and worker.

- **Certificates:** a service certificate is re-issued when it expires within 30 days or its host names change, the CA
  never; there is no renew option. The end of the log names every certificate within 60 days of expiry and the
  services to restart after a re-issue (#705); `deploy/host/cert-expiry.sh` reads the `kalla-certs` volume daily.
- **Files that follow a variable** are written again on every run and removed when the variable is empty: the
  gateway credential keys (the variable, else the manifest's file; identity §4.7, M-17 C7), the declared client
  secrets and `Oidc__RefuseGuests`, the worker's `ClamAv__Mode` and `Render__Endpoint` and Open WebUI's address and
  client key (they follow `COMPOSE_PROFILES`), the pgBackRest `repo.conf` (`kalla-secrets/pgbackrest`, §7.4), and the
  names of the retired variables the deployment still sets (`KALLA_RETIRED_SET`).
- **Static configuration** goes into `kalla-config` on every run, since the services run read-only: Postgres' init
  script, `pg_hba.conf` and `postgresql.conf` (with the 24 GB memory settings for `KALLA_HOST_MEMORY=24`, §6.2),
  `app-roles.sql`, Open WebUI's two scripts, the ClamAV confs where `compose.clamav-conf.yaml` gives them (§5.5) and,
  with the profile `proxy`, `kalla-proxy`'s `nginx.conf`.
- **Ownership:** it creates the blob directories and gives every directory to its service's user: 999 (postgres, the
  pgBackRest repository; P2 redis), 1654 (.NET services, the upload copy), 10001 (parser), 10002 (renderer), 1000
  (Open WebUI; `kalla-secrets/openwebui-feedback` is `1000:1654`, mode 2750). ClamAV runs as 1000 and `kalla-proxy` as 101.
- **What an operator supplies as a file** is a host directory mounted read-only into kalla-bootstrap, each defaulting to
  the empty `deploy/empty`: the gateway's CA (`KALLA_GATEWAY_CA_DIR`; optional), the gateway's manifest keys
  (`KALLA_GATEWAY_SECRETS_DIR`), more CAs to trust (`KALLA_TRUST_DIR`, `*.pem`: a sign-in provider's or a
  database's) and PKI certificates for the two public listeners (`KALLA_PKI_DIR`: `api.crt` and `api.key`,
  `admin.crt` and `admin.key`, used instead of the internal CA's). `kalla-proxy`'s certificate is
  `KALLA_PROXY_CERTS_DIR`, mounted into `kalla-proxy`. In the Portainer stack the gateway's CA and manifest keys come
  from the gateway's volumes instead.
- **A checklist** at the end of its log says what is still missing (a gateway key, an example value, a certificate
  near expiry, a retired variable), then names the setup wizard's address. Its words follow the form: a Compose host is
  pointed at `docs/production-setup.md` and `docker compose` commands, the Portainer stack at `docs/portainer.md`.

**Open WebUI's secrets only with the profile `openwebui`** (not every installation has a chat): its user-JWT secret
(also kalla-api's `OpenWebUi__JwtSecret`), its session key, its key for kalla-api, the feedback service account's password
and its CA bundle. Without the profile none of them is generated, kalla-api, kalla-admin and `kalla-migrate` get no Open
WebUI file, and a profile turned off keeps what was generated for the next time.
The Open WebUI feedback key (`OpenWebUi__AdminApiKey`) is not generated by the bootstrap: it generates the service
account's password once (the account is `WEBUI_ADMIN_EMAIL`, `feedback-import@localhost`;
Open WebUI creates it as its first user on an empty store), and always creates `kalla-secrets/openwebui-feedback`
(`1000:1654`, mode 2750). The one-shot `kalla-openwebui-setup` (profile `openwebui`) mints the key into that directory, and
kalla-api mounts it read-only as `Security:ExtraSecretsDirectory` (chat design §4.3, §14.2). Nothing is done by hand.

**Sign-in is set in the setup wizard** (Decisions "Setup wizard", identity §19), the same in every form: the script
asks for no sign-in value, and its closing lines and kalla-bootstrap's log point at the wizard
(`https://<admin host>/setup`, with the setup code in kalla-admin's log). The declared sign-in values are the stack's
variables (`KALLA_OIDC_AUTHORITY`, `KALLA_OIDC_CLIENT_ID`, `KALLA_OIDC_CLIENT_SECRET`, the
`KALLA_OPENWEBUI_OIDC_*` ones; `--set`, `--set-file`): given, they are the deployment's values and lock the wizard's
fields, and with an authority and a client secret the wizard never opens. The one prompt is with `--hardened`: an
interactive run asks once for the provider's address (`--oidc-authority`; empty leaves it for now, and the closing
lines say that kalla-admin reaches no provider yet), because the host firewall (§6.1)
lets kalla-admin reach only that provider, so the wizard's test sign-in can't reach one the deployment doesn't name.
`compose.rag.yaml` and the Kubernetes base set no `Oidc__*` default.
**P1 sign-in is the shared Keycloak** (identity §11.2, 2026-10-31): the provider's address is realm `fors`
(`https://<keycloak host>/realms/fors`), and the redirect URIs are registered on the Keycloak clients `kalla-admin`
and `open-webui` (realm additions, §4.2).
The embedding profile has no deployment knobs: a platform admin creates it in the admin UI after the first sign-in
(admin design §4.5, Decisions "Deploy configuration").
**Gateway keys per deployable** (plan §6; [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.9): the worker's keys
are its own and carry the gateway's existing per-key `MaxConcurrentRequests` cap, so a misconfigured worker fleet
cannot starve chat's query embeddings. A separate query-embedding route/replica follows only when its trigger fires
(query embedding p95 during ingestion > 2 × idle).

**The Portainer stack** (M-17, `deploy/portainer/`; operators' guide `docs/portainer.md`): the gateway and Källa as
one stack, configured only through variables, with no script run on the host.
- **Built, not hand-edited:** `build-stack.sh` joins the gateway release's own `compose.portainer.yaml` (images pinned
  by digest; unchanged but for one line, the default of its `FORS_INTEGRATION_MANIFEST`, which becomes
  `integration-manifest.json`) with `deploy/compose.rag.yaml`. It applies that file's line marks (a comment
  `#@joined <line>` becomes the line, and a line that ends in `#@alone` is left out), turns each `file:` config into
  inline `content:` (`bootstrap.sh` as `kalla-bootstrap`'s script among them) and puts `stack-header.txt`, the comment
  operators read, before the gateway's `name:`.
  `build-stack.sh --check` (deploy-checks) fails when the committed `compose.portainer.yaml` differs. `release.yml`
  pins the stack's `KALLA_*_IMAGE` defaults to the release's images and publishes the file as a release asset, and its
  pull request afterwards pins `compose.rag.yaml` and the committed stack the same way (`build-stack.sh --images`); its boot test
  (`deploy/tests/portainer-boot.sh`) starts it as Portainer does: a plain `up -d`, then `--wait` on the long-running
  services only (a one-shot that exits counts as a failure under `--wait` unless a service waits for it, #751). A manual
  `release.yml` run with the input `portainer_boot: X.Y.Z` runs only this boot test, on that ref's stack file pinned to
  that version's images on ghcr.io (#752). `stack.env.example` is the variables file.
- **What the marks say:** joined with the gateway, `kalla-bootstrap` waits for the gateway's `bootstrap` and
  `migrations` and reads the gateway's CA and manifest keys from its volumes `fors-certs` and `integration-secrets`,
  `Gateway__BaseUrl` defaults to `https://gateway:8443`, and `llm` and `edge` are the gateway's networks. Alone, the
  file has its own project name, `x-hardened` anchor and `llm` network, the four host directories above,
  `KALLA_GATEWAY_URL` as a required variable, the gateway's CA as optional and no gateway blocks in the TLS proxy.
  Every other line is the same in both, so no test compares the two forms.
- **`kalla-bootstrap`** is the service described above: RAG's CA and
  certificates, the Data Protection certificate, passwords, peppers and keys in the `kalla-certs`/`kalla-secrets` volumes,
  never overwritten; the gateway credential keys from the
  gateway's manifest (identity §4.7, M-17 C7); and the checklist at the end of its log.
- **Profiles:** the gateway's `data` (its Data API); `clamav` (the malware scan; without it `ClamAv__Mode` is `off`),
  `render` (the renderer), `openwebui` (Open WebUI with `kalla-openwebui-setup`, which mints the feedback key, M-17 C6)
  and `proxy` (`kalla-proxy`, nginx with the operator's certificate in front of the stack's host names, five with the
  gateway, re-resolving its upstreams, M-17 C8, #692).
- **Networks:** kalla-admin joins the gateway's `edge` network to reach `adminapi` for the Integration API (C7, C11),
  and `kalla-proxy` joins it for the gateway's two services.

### 7.2 `build-release-bundle.sh`

Same as the gateway's: `KALLA_API_IMAGE KALLA_ADMIN_IMAGE KALLA_WORKER_IMAGE KALLA_MIGRATIONS_IMAGE KALLA_PARSER_IMAGE
KALLA_CLAMAV_IMAGE KALLA_RENDERER_IMAGE KALLA_POSTGRES_IMAGE` (`kalla/postgres`), the Portainer stack's variables, each
pinned by digest, are written into every `${X_IMAGE:-…}` default; the
script fails on an unpinned image. Output `kalla-X.Y.Z.tar.gz` with `deploy/` (`compose.rag.yaml` and its overlays,
the scripts, `postgres/`, `pgbackrest/`, `proxy/`, `otel/`, `host/`, `kubernetes/`, `openwebui/`, `keycloak/`, `empty/`
and `portainer/bootstrap.sh` with `portainer/integration-manifest.json`), `docs/` (the operator guides) and the files
the overlays name relative to `deploy/`: `images/renderer/seccomp.json` and the ClamAV confs
(`images/clamav/clamd.conf`, `freshclam.conf`). The Portainer
stack is a release asset of its own (§7.1).

### 7.3 Updates (single slot in the pilot, rolling from P2)

A single-slot stack updates with `docker compose --env-file deploy/.env up -d --wait` on the new release's files
(`docs/upgrade-guide.md`). `rolling-update.sh` (adapted; it needs the second slots of `compose.rolling.yaml`
(`init-deployment.sh --rolling`) and refuses to run
without them; options `--pull`, `--force`, `--with-postgres`): pull → `run --rm kalla-bootstrap` → **extensions** (with `--with-postgres`:
`ALTER EXTENSION vector UPDATE`, as the
bootstrap user through `docker compose exec kalla-postgres`, for a new pinned `KALLA_POSTGRES_IMAGE`; the migrator
cannot, since it is not superuser) → `run --rm kalla-migrate` → services. The second slots need a reverse proxy of the
operator's own that lists both ports of each service (`deploy/proxy/nginx.conf.example`, the lines marked `#rolling`):
the stack's `kalla-proxy` (profile `proxy`) knows one slot of each. `rolling-update.sh` replaces the slots, the
worker, the parser and the profile services it replaces today (`kalla-clamav`, `kalla-renderer`), then the other
enabled profiles' single-instance services (`kalla-mcp-kommun`, `kalla-openwebui`) one at a time; it never replaces
`kalla-proxy`, and says so with the command when that profile runs (#1380: an item by the user's word of 2026-12-12,
the proxy rule by the design session of 2026-12-13; item K-27). **Pilot (one slot)**: `kalla-api` and `kalla-admin`
are replaced together in a short announced maintenance window (`release.yml` ships them from the same release: the
admin test panel and answer judge run the same `Kalla.Answering` as the api). **From P2 (a/b slots)**: replace `kalla-api`/`kalla-api-b`, then
`kalla-admin`/`kalla-admin-b`, each only while the other is healthy (gateway logic). Always: **worker stop-then-start** (no
overlap: its pool would exceed the role's connection limit, and job leases make a short pause harmless) → parser and
clamav recreated if their image changed (the worker retries the in-flight range).

**Several hosts** (P2, §6.4, [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §5.4): `rolling-update.sh --role` per
host, in order: extensions + migrations once (from D's operator shell) → A1 then A2 (each a/b as above) → admin → F → P
(worker stop-then-start per host; parser recreated). Mixed versions are safe because migrations are expand/contract and
jobs that need a newer build carry `MinBuild` in their payload (older instances requeue them without an attempt).

**Until the first production deployment no backward compatibility is kept** (Decisions "No backward compatibility
before production"): a release may change schemas, payloads and settings in one step, with no expand/contract steps,
and development and pilot data are rebuilt or re-crawled instead. From the first production deployment on, migrations
are expand/contract only (data-model §10, gateway ADR 017), which the rolling updates above rely on; every release notes
*Rolling update: yes/no*.
**A release marked *Rolling update: no* needs no manual stop on one slot** (Decisions "Upgrades in one step"):
`kalla-migrate` holds the service roles its migrations stop out of the schemas until the new version of each starts
(the service fences of data-model §10), so `up -d` (Compose) or *Update the stack* (Portainer) is the whole step. With
the second slots (`rolling-update.sh`) and on Kubernetes (`deploy.sh`) the old instances of such a release are stopped
or scaled to 0 first, as before. **An upgrade may skip releases:** migrations are cumulative, a retired variable is
ignored and named, and `release.yml` boots the oldest supported release's Portainer stack (`UPGRADE_FROM`) and applies
the new stack file over it with nothing added, changed or stopped (`deploy/tests/portainer-upgrade-boot.sh`).
Postgres image changes that restart Postgres itself are never rolling (a short data-plane outage, announced); a
release whose `KALLA_POSTGRES_IMAGE` is the previous release's (§5.2) leaves `kalla-postgres` running, and
`rolling-update.sh` needs no `--with-postgres` for it.

**A Compose host** keeps its state (`.env`, `secrets/`, `certs/`, the host units' configuration) in `KALLA_STATE_DIR`
(default `/etc/kalla`), outside every bundle: an upgrade unpacks the new bundle beside the old one, runs
`deploy/doctor.sh`, and starts the new files against the same state directory; `kalla-roles` and `kalla-migrate` run the
superuser step and the migrations as in the Portainer stack (Decisions "Compose host layout and upgrades").

### 7.4 Backup, recovery and key escrow

Targets for the pilot: **RPO ≤ 5 min, RTO ≤ 4 h** (simplification pass §4).

**The Portainer stack** has no pgBackRest (Decisions "Postgres hosting", #1379). `deploy/backup-stack.sh --project
<stack> --to <dir>` writes a `pg_dump -Fc` of `ragdb` and of the gateway's `gatewaydb`, a copy of `kalla-blobs`'s
`uploads/` as stored, and a manifest of the release and image digests; the operator schedules it.
`deploy/restore-stack.sh --project <stack> --from <dir>` restores in this order:

1. the escrow set into new volumes;
2. the stack deployed at the backup's release;
3. the application services stopped;
4. `gatewaydb`, then `ragdb`, by `pg_restore --clean --if-exists` as the superuser;
5. `integration-secrets/Kalla/*` deleted, and the gateway's migrations, `kalla-roles`, `kalla-migrate` and
   `kalla-bootstrap` run again, so the credential keys' files are written anew from the restored database;
6. the uploads restored and the services started;
7. the uploaded sources reprocessed and the others re-crawled, without validators; a run of a re-crawled source that has
   begun is cancelled for it. Paused sources are left as they are.

The escrow set of a joined stack also holds the gateway's `.pepper` and `data-protection.pfx`, and in every stack
`Security__CacheKeyPepper`, `Security__CrawlKeyPepper`, `.tool-audit-key` and `.openwebui-rag-api-key`. Open WebUI's
data stays out (below). The release's `deploy/tests/portainer-restore.sh` writes data by SQL and a file, backs up,
removes every volume, restores and checks them.

| What | Tool | Notes |
|---|---|---|
| Postgres | **pgBackRest** inside the `kalla-postgres` container (`kalla/postgres`, §5.2), with the overlay `compose.backup.yaml` (`init-deployment.sh --backup-target`; `compose.rag.yaml` alone runs Postgres with `archive_mode=off` and has no repository): continuous WAL archiving by `archive_command` (`archive-push`, synchronous, so no spool volume; `archive_timeout` 60 s), weekly full, daily differential, 35-day retention (proposed); repository `repo1` on the backup target, encrypted (`repo1-cipher-type=aes-256-cbc`, passphrase escrowed); kalla-bootstrap writes the repository settings and generates the passphrase once (`kalla-secrets/pgbackrest`). Scheduled backups: one host timer `rag-backup.timer` (daily 01:30) runs `backup-postgres.sh --type auto`, i.e. `docker compose exec -T kalla-postgres pgbackrest --stanza=ragdb --type=full\|diff backup`, full on Sundays or when the newest full is 7 days old or more, differential otherwise (expiry follows each backup); `rag-backup-status.timer` refreshes the health metrics every 2 minutes (rule 5); no long-running sidecar. The stanza is created once per database or repository after the first `up` (WAL archiving fails until it exists). The overlay puts `kalla-postgres` on the `backup` network (§6.1) | **point-in-time restore** with `restore-pitr.sh --target-time … --confirm`: a WAL switch first (so the newest changes are archived), stops api, admin, worker and postgres; `pgbackrest restore --type=time --delta --target-action=pause` in place, in a one-off container of the `kalla-postgres` service on `kalla-postgres-data` (`docker compose run --rm`); starts Postgres, which recovers to the target and pauses; `pg_promote()` (a new timeline), `pgbackrest check`, then the services |
| Open WebUI data (the volume `kalla-openwebui-data`) | **not built; decide with W2/G1** (2026-10-31) | in the pilot (history mode `none`) Open WebUI's store is the primary copy of chats and feedback comments (chat design §13.3), but no script backs it up; whether it is backed up, how and for how long is open with W2 and the DPIA (G1), postponed decisions |
| Uploads | `backup-uploads.sh`, run by `rag-upload-backup.timer` every 10 minutes: copies new `uploads/` objects to the backup target **within 15 minutes** (the only content that cannot be fetched again); write-once keys make the copy incremental, and it never overwrites. It runs the profiled Compose service `rag-upload-backup` of `compose.backup.yaml` (kalla-bootstrap's image for its shell and coreutils, uid 1654, `kalla-blobs` read-only, `network_mode: none`: a posix target needs no network), not a member of `backup` | `rclone`/bucket replication beyond one host (§6.4); the S3 upload copy is not built |
| Derived blobs | raw fetches, parse and stage outputs | re-creatable: backed up nightly or not at all (a restore re-fetches and re-parses) |
| Secrets and long-lived keys | **one escrow set** (M-22 S6), `escrow-keys.sh`, the same in every form (a Compose installation by `--env-file`, a Portainer stack by `--project`, Kubernetes' directories by `--secrets-dir`/`--certs-dir`): what `kalla-bootstrap` generates once and never again, and no backup holds: the pepper (`kalla-secrets/.pepper`), the blob master keys (`rag-blob-internal`; chat master keys `rag-chat-<level>` join once A1 allows stored chat content, weakness review §4), the pgBackRest passphrase (with a backup target), the database roles' passwords (`postgres/*_password`: a restored cluster keeps its roles), the conversation id keys (`api/Security__ConversationIdKeys__<kid>`), `kalla-certs/data-protection.pfx` and the internal CA (`ca.pem`, `ca.key`), exported to the offline escrow (sealed media in two places, or the key service's own backup). `Security__CacheKeyPepper`, `Security__CrawlKeyPepper`, `.tool-audit-key` and `.openwebui-rag-api-key` too, and in a joined Portainer stack the gateway's `.pepper` and `data-protection.pfx` (#1379). The rest of `kalla-secrets` and `kalla-certs` is generated again | retention ≥ the data they protect; re-run after every rotation; `--verify` reads a set back against the deployment, `--restore` writes it into new volumes before the first start, refusing to replace a file that differs (given media rather than one set, both take the deployment's newest set, and another deployment's only when it is the only one there); the restore drill uses both |
| Shred-class keys | per-month chat shred keys, only once `Settings.ChatShreddingEnabled` is on (after A1) | never escrowed beyond their shred date; key-service snapshots that hold them are kept no longer than the shred schedule, and a key-service restore is followed by `reconcile-shredded-keys` (re-destroys keys listed as destroyed in `audit."AuditLog"`) |

Rules:

1. **Blobs are write-once**: a key is never overwritten and a deletion is a tombstone row in the database, written
   with the caller's change and purged after the backup retention (35 days), so a point-in-time restore of the database
   always finds the blobs it references (data-model §9).
2. After a database restore the worker's orphan audit (not built) reports blobs without a referencing row (left to the purge) and
   documents whose derived blob is missing (re-fetched or re-parsed on the next sync; a missing upload is restored from
   the upload copy).
3. **Restore drill** (on the test host before go-live, P1b; then quarterly; runbook): a point-in-time restore onto an
   isolated host with blobs and the escrowed keys, and with a **copy** of the pgBackRest repository, never production's:
   `restore-pitr.sh` restores in place, and the restored host archives WAL and takes backups into the repository it
   uses; then a chat history read (metadata only while the pilot runs history mode `none`,
   weakness review §4), a document preview and a search query; record the achieved RPO and RTO.
4. **Standby** (register D1): a streaming replica (pgBackRest-seeded, on another host) is an **availability**
   requirement before production beyond the pilot (P2). It also serves `ConnectionStrings__ragdb-read` (K, V, H+D and
   the evaluator; writes stay on the primary) when that trigger fires (primary CPU > 70 % in office hours with retrieval
   > 50 % of it, or retrieval p95 > 250 ms during ingestion), with `hot_standby_feedback=on` and
   `max_standby_streaming_delay=30s`.
5. Health: the last successful backup age (`pgbackrest info`, read by `backup-postgres.sh`) and the WAL archive age
   (`pg_stat_archiver`) are exported as metrics (§9): the scripts write Prometheus text files (`backup.prom`,
   `upload-backup.prom`) to `/var/lib/kalla/`, and kalla-admin emits `backup.prom`'s values over OTLP (§9, Decisions
   "Monitoring"); node_exporter's textfile collector is optional;
   alerts when the last backup is older than 26 h, the timer unit failed, or the newest archived WAL is older than the
   RPO (5 min) (proposed).

### 7.5 Upgrade guide (`docs/upgrade-guide.md`)

A contents line, then the procedure every upgrade uses: *Upgrade procedure (Compose host)* (the gateway's six steps,
adapted), *Image pins*, *Superuser steps*, *Change types* and the rollback; then a section per release (*Rolling
update: yes/no*, migrations, new grants, settings), newest first. *Certificate and secret rotation* is in
`docs/secrets-and-certificates.md` (Decisions "Documentation by reader"). RAG additions:

| Change type | Procedure |
|---|---|
| pgvector minor | new pinned `KALLA_POSTGRES_IMAGE`; extensions step (§7.3) |
| Postgres major (17 → 18) | not rolling: `pg_upgrade` where possible (else `pg_dump`/`pg_restore` into a new volume), then a new pgBackRest stanza and full backup |
| Word list or decompounder update | changes `SearchText`: the release ships a `reindex-fts` worker command (recomputes the column in batches); search quality is checked by the evaluation smoke set before and after |
| Parser image (Docling, models) | the parse cache key includes the parser build, so old outputs stay valid; re-parsing is an opt-in publish plan |
| Embedding profile change | never a migration: a background re-embed with the advisory evaluation report (plan §9) |

## 8. CI/CD

**Decided (2026-10-29): GitHub Actions for everything, as in the gateway; no Azure DevOps.** App registrations
(identity §2 approval packages) are also created by a GitHub workflow (`entra.yml`, below).

**Runners**: every workflow runs on the self-hosted runners `ume-rag` and `ume-rag2` (labels `[self-hosted, linux,
x64]`; one machine, one user and one Docker daemon, `docs/develop/ci-runner.md`), not on GitHub-hosted runners. `verify.yml` and `parser.yml` run for every
non-draft pull request to `main`; a draft, and a pull request to another branch (a big item's part, `AGENTS.md` *Big items*), run only
`verify.yml`'s guard job (`changes, ownership, doc-refs`), whose outputs are then all false, so the other jobs skip and
report success. `pages.yml`, `entra.yml` and `parser.yml` take only pull requests to `main`.
`main` is protected (the ruleset *Protect main*, user, 2026-11-16): a pull request needs one approving review and the
required checks, and is squash-merged; a red `main` is fixed before the next merge. The scheduled
workflows (`perf.yml`, `evaluation.yml`) stay off until the test host exists (Decisions "CI on the
self-hosted runner for every pull request", "Merge on local evidence, then check main").

### 8.1 Workflows

| Workflow | Phase | Trigger | Mirrors | Content |
|---|---|---|---|---|
| `verify.yml` | P0 | PR to `main` (not a draft; a draft or a PR to another branch runs only the guard job), dispatch (input `base`: empty for every job, `main` for the jobs of the paths changed on `origin/main...HEAD`), `workflow_call`; nothing on a push to `main` | gateway `verify.yml` | §8.2 |
| `parser.yml` | P0 | PR to `main` (not a draft), dispatch, `workflow_call`: always runs; its jobs skip unless the parser, `contracts/parser/`, the parser contract tests, `tests/fixtures/parser/`, the worker's parser client or the workflow changed (a skipped job counts as passed for a required check; a workflow left out by an `on.*.paths` filter never reports) | new | jobs `parser`, `parser-image`, `contract` (§8.2), out of `verify.yml` so only a parser change builds the 3 GB image |
| `release.yml` | P0 | tag `v*.*.*` | gateway `release.yml` | a `gate` job first: when a `release.yml` dry run (`workflow_dispatch`) of the same commit is green, `verify.yml` and `parser.yml` are skipped, and `e2e.yml` too when that dry run ran it (Decisions "CI on the self-hosted runner", #1084); otherwise `verify.yml` and `parser.yml` (both called, in full) run beside the build, which doesn't wait for them, and `e2e.yml` when asked, after all three; publish only when all that ran are green. The four Dockerfile images build at the same time, with the registry build cache only release jobs write, and the bundle's boot tests run side by side where memory allows. Build: the admin UI (`npm ci`, `npm run build`) and push all images to `ghcr.io/<owner>/kalla/<service>:X.Y.Z` (`latest` moves in publish, for non-pre-releases; the admin image is published with `-p:PublishAdminUi=true`, which adds the built UI as `wwwroot/`, the gateway's switch) → bundle pinned by digest → smoke test (`deploy/tests/release-smoke.sh`: `init-deployment.sh` with a backup target and no sign-in value, `up --wait`, `/v1/models` = 401 without a key, admin `/` = 200, the setup wizard open, a Swedish compound query through the API, `pgbackrest check` in the kalla-postgres container, parser `/v1/info` from the worker container), then the Portainer stack's boot test (§7.1) → GitHub release with bundle, SBOM, `SHA256SUMS` |
| `deploy-e2e.yml` | P2 (with a/b slots) | PR touching `deploy/**`, `images/**`, ServiceDefaults | gateway `deploy-e2e.yml` | rolling update under load behind nginx (`compose-rolling-e2e.sh`), fails on one lost request; kind cluster only once §10 exists |
| `flake-hunt.yml` | P2 | weekly Mon 03:17, dispatch | copy | 5 runs incl. `Category=Flaky` |
| `parser-robustness.yml` | P2 | weekly, nightly once stable; dispatch | new | Atheris fuzzing of our own parser code (zip pre-check, sniffing, name sanitiser; the attachment splitter with email), 10 minutes each, and the mutation run against the container (parser design §15.4) |
| `perf.yml` | P1 (before the pilot) | weekly + before each release (dispatch) | new | R1 release test (§8.3) |
| `scale.yml` | P2 | dispatch (manual) on 3 test hosts: before the P2 multi-host rollout and after changes to the scale decisions; not per release | new | scale test ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §7): `tests/scale/Kalla.FakeSites` (synthetic multi-host site), `tests/scale/Kalla.ScaleSeed` (1M/5M/10M-chunk binary-COPY seed), FakeGateway with a GPU throughput model, 300-VU k6 chat; same pass rule as R1 for chat p95 TTFT |
| `evaluation.yml` | P1 (before the pilot) | nightly, dispatch | new | evaluation sets against the **test** deployment with that deployment's own embedding profile (EU-hosted `text-embedding-3-large` in the pilot; on-prem BGE-M3 once it exists; runner on the test host, §12.4) |
| `audit.yml` | P1 | daily 04:17, dispatch; no push or PR trigger (as built; no decision names it, it is CI practice) | new | the dependency audits of `main` (§8.4): `dotnet list … --vulnerable`, `npm audit` and `pip-audit` (`parser.yml`'s two commands), so an advisory against unchanged code is found without waiting for a PR; the .NET and npm reports are read by `scripts/audit/audit.py`, shared with `verify.yml` (npm exceptions, dated: dev-only ones in `scripts/audit/npm-audit-exceptions.txt`; production ones in `npm-production-exceptions.txt`, only for a package the built bundle doesn't contain, checked against a source-map build's packages, #853); runs on the self-hosted runner, so its schedule is on |
| `entra.yml` | P0 (package 1) | dispatch, PR to `main` touching `infra/entra/**` (plan only) | new | `azure/login` with OIDC federation (no stored secret) → `what-if`/plan on PR → apply after approval by the GitHub environment `entra-test` / `entra-prod` (required reviewers = the municipality's approvers, or a link to their change ticket); Bicep with the Microsoft Graph extension (or Terraform `azuread`, §12.5) in `infra/entra/`, which owns **only RAG's own registrations** (`kalla-admin` and the API registration; never the gateway's); deployer identity `Application.ReadWrite.OwnedBy`, plus `Group.Create` or `Group.ReadWrite.All` for the groups (open for P2, H7; identity design §12.4), so admin consent, role assignments and client secrets stay manual steps (identity design §12) |

### 8.2 What runs on every PR (`verify.yml`, `parser.yml`)

Pull requests stay lean (user, 2026-11-05): `backend` runs unless the pull request changes only design documents, `docs/`, `deploy/`, the admin UI's sources (`src/admin-ui/`) and the browser tests (`tests/e2e/`), where it still runs for the files its tests read (`deploy/postgres/`, `deploy/keycloak/`, `docs/security-events.md`, `docs/openapi/`); `backend` runs its tests through `scripts/ci/backend-tests.sh`: every test project as a process of its own, all at once, and `Kalla.AdminApi.Tests` as five processes (the classes of its database collections `admin-db-N` by collection, the rest in a fifth), because its collections wait for one another inside one process (measured 2026-11-15: 234–259 s as one process, 148 s as two); `images` runs only when `images/postgres/`, `images/clamav/` or
`deploy/postgres/` changed, the evaluation smoke (inside `backend`, after `backend-tests.sh`, on the same build, #1084) only when the code on its path (worker, retrieval, answering, api,
infrastructure, pipelines, domain), `tests/evaluation/`, the Postgres image or the package and build files changed, and
the parser jobs only when the parser changed; `e2e` is never run by CI (a pull request, a push, a release or a
schedule): the browser tests run locally before a push, and `e2e.yml` only by hand (Decisions "E2E runs locally"). A
dispatch and `release.yml` run every other job; a dispatch with `base=main` filters as a pull request to `main` would,
on the branch's changes since `main` (a big item's one mid-way run). Locally, a change runs the test projects it touches; the full suite is CI's.

| Job | Steps | Source of the pattern |
|---|---|---|
| deploy-checks | `docker compose … config --quiet` for `compose.rag.yaml` alone and with each supported combination of its overlays (backup, hardened, both, the 24 GB and ClamAV confs overlays, rolling, all of them), each also with every profile; every image pinned by digest; each optional service only with its profile; the Kubernetes manifests render; `build-stack.sh --check` (the committed Portainer stack is what `compose.rag.yaml` gives); the release bundle's pins; `deploy/tests/kubernetes-secrets.sh` (`create-secrets.sh` on the stacks' bootstrap, run twice); `deploy/tests/compose-init.sh` (`init-deployment.sh`: a first run, a re-run, the options and their overlays, the refusals, and the host firewall's rules and subnets against `compose.hardened.yaml`); `deploy/tests/compose-bootstrap.sh` (kalla-bootstrap in its Compose form run twice on the same volumes keeps every secret, owner and mode; `escrow-keys.sh` and `cert-expiry.sh` read the volumes); `deploy/tests/pilot-stack.sh` (the caps and limits of §6.2, Open WebUI's restrictions, the upload copy); the Portainer stack's `kalla-bootstrap` run twice (`deploy/tests/portainer-rerun.sh`, #697), its host names (`portainer-hosts.sh`) and the previous release's variables (`portainer-upgrade.sh`); the certificate expiry check; `shellcheck` on the deployment scripts and `systemd-analyze verify` on the host units | gateway |
| images (when an image changed) | build `kalla/postgres` from `images/postgres/Dockerfile` and run `deploy/postgres/test.sh` (pgvector version, HNSW build, `pg_stat_statements`, `wal_compression=lz4`, `archive-push` from inside the image, §5.2); build `kalla/clamav` and run `images/clamav/test.sh` (§5.5). The parser image is built in `parser.yml` | new |
| backend | `dotnet build Kalla.slnx -c Release`; `dotnet test --filter-not-trait "Category=Flaky"` — unit, API (WebApplicationFactory + FakeGateway), **integration against `kalla/postgres` built from the commit** (the job builds `images/postgres/Dockerfile` as `kalla.local/postgres:ci` and sets `KALLA_TEST_POSTGRES_IMAGE`, read by `TestPostgres.Image`; it builds `kalla.local/clamav:ci` the same way for the ClamAV client test) and, for the P2 Redis implementations of `IRateLimitStore`/`ISharedCache`, Redis (`TESTCONTAINERS_HUB_IMAGE_NAME_PREFIX=mirror.gcr.io/`), `DatabaseRoleTests`, `SwedishTextSearchTests`, the gateway-client ceiling handler test per call site (plan §6); vulnerable-package audit (gateway's `dotnet list … --vulnerable` + python assert) | gateway + new |
| base-image scan (`audit.yml`, `images`) | Grype on the last release's images, daily (A-27, #507; ten since 0.16.0); `scripts/audit/audit.py grype` fails on a High or Critical finding with a fix, except one listed with a last day in `scripts/audit/image-scan-exceptions.txt` (only for code the image cannot reach, #818; an expired or unused exception is a warning) | gateway (extended) |
| admin-ui | `npm ci`, `npm audit` (any advisory fails, except the dated exceptions in `scripts/audit/`; a production one only for a package a source-map build shows is not in the bundle), `lint`, `typecheck`, `test`, `build`, the size budget (§2.3; initial JS includes the landing route `OverviewView`) in `src/admin-ui`; design-system drift report (warning). `tests/e2e` joins this job once it exists (named `admin-ui`, not `ui`) | gateway |
| parser (`parser.yml`) | `uv lock --check`, `ruff check`, `pytest` (incl. supervisor tests with a fake converter and `test_offline.py` with network disabled), `export_schema.py` + `git diff --exit-code contracts/` , `pip-audit` | new |
| parser-image (`parser.yml`) | builds the parser image's `test` target, whose tests run during the build with no network; built without `REVISION`, so an unchanged parser reuses the cached test result (re-running the job does not re-run the tests) | new |
| contract (`parser.yml`) | `Kalla.ContractTests` start the parser image (built with `REVISION`) (Testcontainers) and convert `tests/fixtures/parser/*` with the worker's client; compare structure to golden JSON (tolerant to timings and versions); responses and error fixtures validated against `contracts/parser/v1/` | new |
| evaluation smoke (inside `backend`, when its path changed) | a `dotnet test` of its trait after `backend-tests.sh`, on `backend`'s build (`--no-build`), its log printed in a group; AppHost-free, the trait `Category=EvaluationSmoke` in `Kalla.Worker.Tests` (it hosts the worker and kalla-api in process, with FakeGateway and Testcontainers Postgres), which `backend` leaves out: ingest `tests/evaluation/smoke` (13 pages, through the worker as one `public` upload batch; no parser or ClamAV image), run the 30 questions through kalla-api; recall@10 ≥ 0.8 and every answer has a citation; the smoke collection uses `{"coverageMaxDistance":0.85}` (`SmokeSet.RetrievalSettings`), because the FakeGateway's feature-hashing embeddings put the best chunk at cosine distance 0.33–0.78; with it the job also checks that the worker's evaluator and `POST /v1/retrieve` return the same chunks in the same order | new |
| e2e | browser tests (gateway `tests/e2e` setup): the admin **pilot journey** (admin design §5.4, §11.4) run with mouse and keyboard only, against a static fixture site container (nginx, Swedish pages and PDFs); the extended accessibility spec (axe, target size, reflow; zero CSP violations); role journeys | gateway (release and dispatch, not every PR: the gateway only checks types on PR; no schedule; Decisions "E2E only on release or by hand") |
| sbom (in `release.yml` only, not on a PR) | `dotnet publish` + `Microsoft.Sbom.DotNetTool@4.1.13`, artifact `kalla-spdx`; Syft SBOMs for the non-.NET images (Syft v1.55.0 in `release.yml`; to-verify #91 resolved) | gateway (extended) |

### 8.3 R1 release test (`perf.yml`, P1)

Runs before the pilot and then before each release, on the pilot-shaped **test host** (8 vCPU / 16 GB, self-hosted runner, §12.4) with the release bundle and
FakeGateway as the model (latency profile `FirstTokenMs=400`, `TokenIntervalMs=25`, `JitterPercent=30`, as in the
gateway's `benchmarks/compare`). Phase 1 idle: k6 (from `benchmarks/compare/k6`) sends streamed chat at 5 req/s for
10 min; phase 2 the same during a full crawl of a static copy of 2 000 umea.se pages (served by nginx on the runner) plus
an OCR batch of 50 scanned PDFs. Pass: chat p95 TTFT (phase 2) ≤ 1.10 × phase 1, no error responses, no Postgres
connection refusals. Output: a Markdown report as the gateway's `latency_report.py`, attached to the release. The same
harness runs the chat **overhead run** (chat design §16.2 item 3: Open WebUI-shaped requests, `rag.chat.overhead`
p50/p95/p99).

### 8.4 Supply chain

| Item | Gateway today | Here |
|---|---|---|
| Actions | pinned by major tag (`actions/checkout@v4`, `setup-dotnet@v5`, …) | pinned by commit SHA, bumped by Dependabot (Decisions "CI/CD"; A-20, A-27) |
| Images | base digests pinned; release images referenced by digest in the bundle | same, for every image incl. the stock pgvector image |
| SBOM | SPDX via `Microsoft.Sbom.DotNetTool` | same + image SBOMs |
| Signing / provenance | none (listed as the operator's responsibility in `security-and-compliance.md`) | `actions/attest-build-provenance` for pushed images in both repos: open with postponed S1 (§12.10) |
| Dependency audits | `dotnet list --vulnerable`, `npm audit` | same + `pip-audit`; Grype on every released image, daily in `audit.yml` (A-27, #507; dated exceptions for unreachable code, #818) |
| npm / Python policy | `.npmrc` (§2.3) | same + uv `no-build`, `exclude-newer` |

## 9. Observability

- **ServiceDefaults copied**: OTel logs (formatted message + scopes), metrics (`AddMeter("Kalla")`, ASP.NET Core,
  HttpClient, runtime) and traces (`AddSource(appName)`, `AddSource("Kalla")`, health filtered, `url.query` removed);
  JSON console outside Development; OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, filled from
  `KALLA_OTEL_ENDPOINT` (in the Portainer stack falling back to `FORS_OTEL_ENDPOINT`) and the sampler from
  `KALLA_OTEL_TRACES_SAMPLER`/`_ARG` without a fallback (Decisions "Monitoring").
  Npgsql (and, from P2, Redis) tracing comes from the Aspire client integrations. The parser writes JSON logs to
  stdout only in P1 (no OTel, no OTLP egress; Decisions "Parser telemetry is logs only in P1", #453); the worker's
  spans around the parse call carry its timing. From P2 the parser adds `opentelemetry-instrumentation-fastapi` with
  the same endpoint, and the worker's `traceparent` makes fetch → scan → parse → embed one trace.
  Chat traces continue into the gateway (it already traces incoming requests).
- **No content in telemetry** (plan §8a): no prompts, chunk text, document titles or URLs of `sensitive` sources;
  query strings stripped (gateway); the worker's trace filter also removes `url.full` and `server.address` from fetch
  spans (connectors design §16). A unit test scans captured telemetry from a test chat for the test content.
- **Security events**: category `Kalla.Security` (`SecurityEvents` copied from the gateway, `Printable()` included),
  same collector rules (`deploy/otel/collector-siem.example.yaml`, filter extended to both categories). Gateway ids are
  1001–3003 (2008, 3003 added by gateway release 2; 2007 with the P2 Graph lookup); ours **5001–6999**: `5001 rag.auth.failed`, `5002 rag.access.denied`, `5003 rag.residency.refused`,
  `5004 rag.config.stale_refused`, `5005 rag.ceiling.refused`, `5101 rag.egress.blocked` (SSRF), `5102
  rag.malware.detected`, `5103 rag.pii.flagged`, `6001 rag.admin.change`, `6002 rag.admin.signin`, `6003
  rag.admin.signout`, `6004 rag.conversation.access`; 5101/5102 attributes per connectors design §7, §11 (SIEM: any 5102; 5101 from `Render`); the engine design adds `5105 rag.pipeline.refused` and log scopes `ExecutionId`, `Stage`; the parser design adds `5104 rag.parser.limit_exceeded` (worker); identity adds `5006 rag.auth.throttled`, `5007` (reserved for the P2 Graph member-group lookup), `5008 rag.key.unexpected_use`, `5009 rag.mcp.client_refused`, `5010 rag.obo.refused`,
  `6005 rag.admin.session.extended`, `6006 rag.admin.access.denied`, `6007 rag.admin.data.read`; the chat design adds `5011 rag.gateway.delegation_missing`; the tools design adds (from `kalla-api` and `kalla-admin`) `5012 rag.tool.definition_changed`,
  `5013 rag.tool.upstream_refused`, `5014 rag.content.tag_neutralised`, `5015 rag.tool.result_refused` (tools design §9.3)
  (full table: identity design §10). Names and ids are a public contract (add, never rename).
- **Log scopes** (`BeginScope` in middleware and job runner): `ConfigVersion` (every service, every request and job),
  `RunId`, `JobId`, `JobClass`, `DocumentId`, `SourceId` (worker), `AssistantId`, `ClientId`, `Classification`,
  `ConversationId` hash (api).
- **Metrics** (meter `Kalla`): `rag.chat.ttft` (histogram, by `level`, `client_kind`, `outcome`), `rag.retrieval.duration`, `rag.retrieval.coverage` with near-threshold distances (never query text),
  `rag.gateway.request.duration` and `rag.gateway.residency_refusals`, `rag.jobs.queued` / `rag.jobs.age` by class
  (emitted by kalla-admin once per export interval: the ready jobs and the longest wait since a job became ready),
  `rag.parse.duration_per_page`, `rag.clamav.detections`, `rag.config.version` per instance, `rag.config.lag` and `rag.config.unconfirmed_seconds` (grace window),
  `rag.db.pool.in_use` per role, `rag.retention.deleted` by table, `rag.backup.age` and `rag.backup.wal_archive_age` (emitted by kalla-admin from `backup.prom` where `Backup:StatusFile` is set, with the status's own age; §7.4), `rag.ingest.incomplete_runs` per source, `rag.evaluation.recall_at_10` by collection;
  ingestion adds `rag.jobs.*`, `rag.engine.*`, `rag.runs.*`, `rag.index.*`, `rag.scheduler.lag`, `rag.preview.duration`,
  `rag.reconcile.drift` (engine design §17), `rag.connector.*`, `rag.crawl.*`, `rag.render.*`, `rag.clamav.*`,
  `rag.deletion.*` (connectors design §16), `rag.parse.*`, `rag.chunk.*`, `rag.pii.*`, `rag.embed.*`, `rag.evaluation.*`
  (processing design §15), and the parser `rag.parser.*` (parser design §13.2), plus the egress canary in worker health
  (connectors design §7);
  retrieval adds `rag.retrieval.stage.duration`, `.embedding.cache`, `.embedding.failures`, `.degraded`, `.coverage`,
  `.candidates`, `.results`, `.collections_skipped`, `.concurrency_rejections`, `.stats.flush` and
  `rag.documents.downloads` / `.download.bytes` (knowledge design §15); chat adds `rag.chat.overhead`,
  `.stage.duration`, `.requests`, `.condense`, `.citations`, `.filtered`, `.tokens`, `.prompt.estimate_ratio`,
  `.stream.stalls`, `.writer.queue` / `.queue_bytes` / `.batch.duration` / `.dropped`, `.feedback`, `.uncited`,
  `.gateway.pii` (chat design §17; low-cardinality dimensions only, never assistant slugs on hot histograms); tools add
  `rag.agent.*`, `rag.tools.*`, `rag.mcp.requests`, `rag.skills.loads`, `rag.skills.gate` (tools design §10); the admin
  adds `rag.admin.validation.refusals`, `.jobs.enqueued`, `.sync`, `.test_panel` (+ `.duration`),
  `.conversation_access`, `.uploads` (+ `.bytes`), `.publish` (admin design §10.3); capacity metrics ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md)
  §3.14): `rag.jobs.slots.busy` / `.slots.total`, `rag.crawl.host_budget.utilisation`, P2 `rag.crawl.inflight_refusals` and
  `rag.embed.global_refusals`, `rag.embed.tokens_per_second`, `rag.embed.queue_wait` (by lane `ingest`/`query`),
  `rag.parser.slots_busy` / `slots_ready`, `rag.parser.ner.queue`, `rag.db.connections` per role vs limit,
  `rag.db.pool.wait`, `rag.db.hnsw.bytes`, `rag.db.hnsw.cache_hit`, `rag.db.vacuum.duration`, `rag.db.dead_tuples`,
  `rag.db.wal.bytes_per_second`, `rag.db.replication.lag` (P2 standby), `rag.blob.duration`, P2 `rag.leader.changes`.
  Postgres-side values come from `pg_stat_statements` (§6.2) and, from P2, the OpenTelemetry Collector's
  `postgresql` receiver (role `kalla_monitor`, data-model §1.1; metric set *to verify*).
- **Dashboards** (`deploy/otel/dashboards/`, Grafana JSON, *new*: the gateway ships none; **not built yet**): *Data plane* (TTFT p50/p95,
  retrieval p50/p95 per stage, degraded rate, coverage `low` share per level, embedding cache hit rate, downloads,
  gateway latency, refusals), *Ingestion* (queue depth and age, parse throughput, failures, ClamAV),
  *Database* (connections per role vs. limits, pool waits, slow statements, partition sizes, backup and WAL archive age), *Config & security*
  (version lag per instance, fail-closed refusals, security events; admin refusals by code, conversation access events,
  sync health), *Tools* (P2: calls and outcomes per server, p95
  duration, drift observations, approvals pending, agent limit hits, cost per run p95, MCP requests; tools design §10),
  *Capacity* (per-stage saturation, queue age per class, host budget utilisation, embedding tokens/s vs cap, HNSW
  memory, connections vs budget; [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.14). The Aspire dashboard is used in development only.

## 10. Kubernetes (mirrors `docs/kubernetes.md`)

**Built** (#538, 2026-11-10; rendered in CI, not run on a cluster): the same shape as the gateway's `deploy/kubernetes`.
[`docs/kubernetes.md`](../../docs/kubernetes.md) is the description and wins where this section differs. `base/` holds
api, admin, the migrations Job, the blob volume claim and the NetworkPolicies; `components/` holds `datastores`
(`kalla/postgres` as a StatefulSet, pgBackRest inside), `ingestion` (worker, parser), `clamav` (optional, §5.5),
`renderer` and `ingress-controller`; `example/` is an overlay to copy; `create-secrets.sh`, `deploy.sh` and
`sync-config.sh` are the scripts; `create-secrets.sh` runs `deploy/portainer/bootstrap.sh`, the bootstrap of the
Compose and Portainer stacks (§7.1), on the operator's machine into `deploy/certs` and `deploy/secrets` and creates the
Kubernetes secrets from those files. Not built: Redis, PgBouncer, priority classes, resource quotas and an autoscaler,
which come only when a scaling trigger fires. What changes against Compose:

| Compose | Kubernetes |
|---|---|
| internal networks, firewall on bridges | NetworkPolicies in `base` with default-deny (#706): parser and renderer ingress only from worker, egress none; Postgres only from the four app roles; the worker's and freshclam's 80/443 egress to `0.0.0.0/0` except the private, link-local, CGNAT and loopback ranges (`Crawl__AllowedPrivateRanges` and a private gateway each get an overlay rule); ClamAV's rules in `components/clamav`, the Ingress controller's in `components/ingress-controller` |
| CPU shares, slice | requests and limits per container |
| file blob volume | a volume claim (`base/blobs.yaml`): ReadWriteMany with more than one node |
| Postgres container | the pgvector image in the StatefulSet (`components/datastores`), or a database of your own |
| the single-slot `up`, `rolling-update.sh` | `deploy.sh`: the migrations Job, then a rolling update |

## 11. P0 checklist (ordered)

P0 is a skeleton that builds, deploys, is observable and can be restored (simplification pass §1). References: plan
§11, identity §8 (P0), [`../README.md`](../README.md) P0 row.

**P0 is finished** (`v0.1.0`, 2026-10-31); the table stays because other documents cite its rows. Three items moved
(Decisions "M2 and test hosting"): the test-host deploy (#16) and the test host's restore drill (#14) run in P1b before
go-live, and the on-prem capacity run (#22) waits until the on-prem model hardware exists (register M2); until then the
pilot's models are EU-hosted through the gateway.

| # | Task (each a small, verifiable deliverable) | Done when | Refs |
|---|---|---|---|
| 1 | Add the code layout to this repo (§1); copy `global.json`, `Directory.Build.*`, `.editorconfig`, `.gitattributes`, `dotnet-tools.json`, `aspire.config.json`, `.githooks/pre-commit` | `dotnet build` of an empty solution passes with warnings as errors | plan §11.1 |
| 2 | Projects from §3 (empty endpoints; P2 `Kalla.Tools` and the MCP template not yet), incl. the `Kalla.Retrieval`, `Kalla.Pipelines` and `Kalla.Answering` skeletons, `Kalla.slnx`, `tests/` projects and `TestKit` | `dotnet test` runs (0 tests is fine) | plan §11.1, knowledge design §17, engine design §20 |
| 3 | `verify.yml` (backend, admin-ui, deploy-checks, images) | green PR in GitHub | plan §11.1 |
| 4 | `Kalla.ServiceDefaults` copied; health `/health/live`, `/health/ready`, `/version`, `--health-check` in every service | probe exits 0/1 in a container; OTLP traces visible in the Aspire dashboard | plan §11.2 |
| 5 | Postgres: `kalla/postgres` (pinned stock pgvector image + PGDG `pgbackrest`) + `deploy/postgres/test.sh`; `SwedishDecompounder` with the `sv_SE` word list and its unit tests; P0 comparison against Postgres `ispell` recorded | `bygglovsansökan` → `bygglov`, `ansökan` passes; image test green; comparison recorded (data-model §14) | plan §11.3, knowledge P0 |
| 6 | `deploy/postgres/init.sql`, `pg_hba.conf`, `app-roles.sql` from data-model §1; `Kalla.MigrationService` with schemas, config outbox, unpartitioned `Jobs` with the partial unique `DedupKey` index, day-partitioned `RunItems`, `rag_partition_maintain()`; role defaults `hnsw.ef_search`/`hnsw.iterative_scan`/`hnsw.max_scan_tuples`; `content.rag_or_query`; `DatabaseRoleTests`, connection caps and `statement_timeout` asserted; `SwedishTextSearchTests` (a part matches through Postgres); pool sizes measured | integration tests green against the pinned image; pool measurement recorded | plan §11.3, knowledge design §17 |
| 7 | Config-version library (`ConfigVersionMonitor`: LISTEN `rag_config` + 2 s poll, grace window `Config:MaxUnconfirmedSeconds`) and log scope; serialised config writes (`FOR UPDATE` on the version row) | tests: a revoked key is refused as soon as the notification arrives; keyed requests get 503 after the window without confirmation; readiness stays green within it; two concurrent saves cannot both pass a cross-rule | plan §4, §11.2 |
| 8 | `Kalla.FakeGateway` (1024-dim embeddings, residency headers, per-level dev keys, `400` without a ceiling for `RequireMaxResidency` keys, `403 max_residency_not_met` and 503 `Retry-After` modes, `/v1/models` filtered by the ceiling, rerank fake, catalog); gateway client `DelegatingHandler` that refuses a call without an explicit ceiling or with a key of another level | API tests use it; a wrong-residency answer is aborted; the handler test covers every call site that exists | README P0 (fake gateway), plan §6 |
| 9 | `dev/keycloak/fors-realm.json` (incl. `rag-reviewer`, admin design §12); OIDC/BFF and claim mapping copied from the gateway admin API (`KALLA_OIDC_*`); `OidcClaimMappingTests` copied; audit actor `oid` | sign-in to the empty admin UI as each test user shows the right roles and departments (incl. a department from a group claim) | identity §8 P0 |
| 10 | Keys in gateway style (`kalla-sk-`, HMAC + pepper, prefix, rotation grace) in `config."Keys"` | key auth tests copied from the gateway's `KeyTests` pass | README P0 (keys) |
| 11 | Admin UI skeleton with the copied design system in Swedish (`labels.ts`/`messages.ts` skeleton), Vite on 5174, `design-system.lock`; admin API write path (`AdminContext`: change + outbox + audit in one transaction), `PermissionMatrix` role tests, org sync against the FakeGateway catalogue, `contracts/admin/v1/error-codes.json` export | lint/typecheck/test/build green; shell looks like the gateway's; a saved change bumps the config version with one audit entry; synced departments visible | admin P0 (admin design §12) |
| 12 | AppHost (§4.1) with postgres (pinned pgvector image), keycloak, fake-gateway, parser (P0 image with Docling, Tesseract `swe` and models baked, size measured; supervisor with one slot; health + `/v1/info` with `build_hash`; parser design §16), clamav, migrations, api, worker, adminapi, admin-ui; `Start-Dev.ps1`, `Start-E2E.ps1`; seeder | `.\scripts\Start-Dev.ps1` brings every resource to healthy on a clean machine | plan §11.4, parser P0 |
| 13 | Parser contract skeleton: `contracts/parser/v1/*.json`, `ContractTests`, parser CI jobs (`parser.yml`) | contract job green; `test_offline.py` passes with networking disabled | parser P0 |
| 14 | Single-host `compose.prod.yaml` + `compose.ingestion.yaml` with networks, zones and limits (§6; one slot), `init-deployment.sh`, `rag-ingestion.slice`, firewall script; **pgBackRest** inside the postgres image with WAL archiving, `rag-backup.timer` + `backup-postgres.sh`, `restore-pitr.sh`, `backup-uploads.sh`, `escrow-keys.sh` (§7.4) | `docker compose config` passes in CI; **point-in-time restore drill** on the test host documented with achieved RPO/RTO; escrowed keys read back | plan §11.5 |
| 15 | `release.yml` + `build-release-bundle.sh`; tag `v0.1.0` | release with digest-pinned bundle and SBOM; smoke test green | plan §10 Releases |
| 16 | Deploy `v0.1.0` to the test host (8 vCPU / 16 GB) behind the municipal proxy | health green through the proxy | plan §11.5 |
| 17 | `infra/entra/` + `entra.yml` (plan only on PR); approval package 1 (RAG's own registrations: `kalla-admin` with redirect URIs and `rag-*` roles incl. `rag-reviewer`, its own credential, the `open-webui` registration, pilot groups) **submitted**. *Changed 2026-10-31* (Decisions table "P1 pilot sign-in", identity §11.2): package 1 is **kept, not submitted**; it is submitted for P2 (H7 deferred); the pilot signs in with the shared Keycloak | workflow run awaiting the environment approval; ticket id recorded | plan §11.7, identity §2/§8 |
| 18 | Gateway **release 1** agreed with the gateway team (weakness review §5): feature B (residency ceiling, key flag `RequireMaxResidency`, the 503/403 split, `/v1/models` filtered by the ceiling) with ADR draft 018 (`../gateway-changes/adr-drafts.md`), and FakeLlm `dimensions` (§12.2); release 2 (features C and A, ADRs 019–020) planned for P2; the pilot team's per-level keys for pilot attribution agreed | design and ADR 018 accepted by the gateway team; release 1 scheduled before the pilot | README P0, gateway-changes plan §4, design §13 |
| 19 | Docs: `local-development.md`, `production-setup.md` (sizing from §6.2), `runbook.md` (incl. restore and escrow; before go-live also a section on finding and exporting one Open WebUI conversation for the registrar on a public-records request, weakness review §4, plan §8), `upgrade-guide.md`, `security-events.md` | reviewed by the operations owner | plan §10 |
| 20 | Worker dispatcher skeleton (after #6): `WorkerInstances` heartbeat, leases, reaper (reclaim ≠ attempt; poison suspect after 3 reclaims), `LISTEN rag_jobs`; one `command` kind end to end (admin enqueues, worker applies) | integration test: the command is applied; a killed worker's job is reclaimed within 45 s without using an attempt | engine design §20 (P0) |
| 21 | Scale seams (after #6, #20): `IBlobStore` write-once contract (`IfAbsent`; `DeleteAsync` is the purge, the tombstone is a database row, data-model §9) with the file-system implementation; `IJobQueue` seam (Postgres implementation); pooler-safe SQL rules + scan test; `ConnectionStrings__ragdb-listen`; `Worker:Concurrency:<class>` and `Worker:Classes` per instance; `DOTNET_GCHeapHardLimitPercent=0x4B` on every .NET service (the halfvec HNSW index follows in P1) | unit test finds no forbidden session-state SQL; contract tests pass on the file-system store (an overwrite attempt is refused) | [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §8 (P0) |
| 22 | When the on-prem model hardware exists (register M2; no P0 or P1b gate): on-prem capacity on the real gateway hardware (weakness review §5): BGE-M3 embedding throughput (tokens/s by batch size, query-embedding p95 under an ingestion load) and the latency of the condense and answer models (p95, TTFT p99 for a full 16k-token prompt), by scripts in `scripts/capacity/` against the gateway with the user's access | numbers recorded against the performance-pass estimates (`to-verify.md` #98, #99, #104, #125, #149); a shortfall raised as register M2 | [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §2, §3.9; `postponed-decisions.md` M2 |

`perf.yml` and the nightly `evaluation.yml` follow in P1, before the pilot (§8.1).

**Who does what (decided 2026-10-30):** the main session runs Stage 0 (#1, #2 and the shared files), then two
streams build the rest in parallel; the split, file ownership and hand-offs are in [`../archive/p0/`](../archive/p0/). The parts that
need other people are owned by the user, outside both streams: Entra package 1 (#17; moved to P2, kept but not submitted), agreeing gateway
release 1 with the gateway team (#18; it is built in P1, before the pilot; release 2 follows in P2, weakness review
§5), the backup target and key escrow with IT (`to-verify.md` #145), access to the test host (#16) and to the gateway
hardware for #22, the DPIA with the data protection officer (register G1; moved to P1b, before go-live) and a named person and date for
A1, G1, W1, W2, N1, U1 and P2 (`postponed-decisions.md` phase-start rule; P0 ends only when all have both).

## 12. Open decisions and contradictions found

Each row states where its topic stands now; how the rows were reviewed and decided (2026-10-29, 2026-10-30) is in
[`../archive/design-history/repo-and-deployment.md`](../archive/design-history/repo-and-deployment.md) §12.

| # | Topic | Finding | Recommendation |
|---|---|---|---|
| 1 | FakeLlm reuse (plan §1 "or reuse gateway FakeLlm") | FakeLlm embeddings are 8-dim and it sends no residency header | Own `Kalla.FakeGateway` (§4.3), copying `FakeLatency.cs`; update plan §1 wording |
| 2 | Real local gateway | Its FakeLlm cannot feed our 1024-dim profile | Delivered in gateway release 1 (`../gateway-changes/design.md` §6: `dimensions`, `fake-embed-1024`; weakness review §5); before it, Ollama `bge-m3` in the gateway |
| 3 | Connection caps vs rolling slots (data-model §1.1) | Two slots double a role's connections | Smaller pools (api 12 with `Retrieval:MaxConcurrentSearches` 4, admin 5, worker 10 per instance (the worker sets `Maximum Pool Size=10` when its connection string names none); `max_connections` 100), limits with room for the P2 b slots; worker stop-then-start (§7.3); measured in P0, confirmed in the R1 test |
| 4 | Self-hosted runner | The test host and its gateway are on the municipal network; GitHub-hosted runners cannot reach them | The self-hosted runners `ume-rag` and `ume-rag2` run every workflow (§8). **Open: IT security must approve** a runner on the test host for `perf.yml`/`evaluation.yml`. Fallback: run both manually on the test host with a script |
| 5 | Entra IaC tool | Bicep vs Terraform | **Decided: Bicep** with the Microsoft Graph extension in `infra/entra/` |
| 6 | Hunspell memory per backend | Ispell dictionaries load per backend; with many backends this can be GBs inside a 3 GB Postgres limit | **Closed** (simplification pass §3, postponed H1): no dictionary in Postgres; decompounding in .NET (data-model §3.1) |
| 7 | P0 Entra registrations | Identity §2/§9.6 say none is needed for P0 and package 1 is only *submitted* in P0 | P0 = package 1 (RAG's own registrations) built (checklist #17); submitting it moved to P2 (Decisions table "P1 pilot sign-in") |
| 8 | Open WebUI hosting | Chat-api §6 configures it but no plan says where it runs or what database it uses | **Built** as the profile `openwebui` of `compose.rag.yaml` (§7.1), on the pilot host (24 GB) or its own VM: its own SQLite in the volume `kalla-openwebui-data` (never in `ragdb`, §6.3), no pruning sidecar; ceiling `internal`; v0.12.5 by digest (§4.1), uid 1000 with `DATA_DIR=/data`, secrets from `kalla-secrets/openwebui` through its start wrapper (§6.3), plain HTTP on loopback behind the proxy, on `kalla-edge` (§6.1). Env per chat design §4.3: **one connection** (ours, no gateway connection), title, tag and follow-up generation off, `X-Rag-Owui-*` headers, uploads, admin chat access and export off, API keys restricted to the feedback endpoints, a fixed non-dismissible banner `WEBUI_BANNERS` ("Skriv inte in sekretessbelagda uppgifter eller känsliga personuppgifter.", weakness review §4); feedback older than `ClientRetentionDays` pruned through Open WebUI's HTTP API, never SQL against its database (chat design §13.3). Chat copies of other users cannot be pruned at v0.12.5 without `ENABLE_ADMIN_CHAT_ACCESS=true`: they stay unpruned in the pilot (stated in Open WebUI's data-handling profile) until register item **W2** is decided within the DPIA (**G1**, weakness review §4), which covers this store as the primary copy |
| 9 | Portainer | The gateway ships `compose.portainer.yaml`; operations may expect it | **Built** (M-17, from 0.5.0): `deploy/portainer/`, §7.1 |
| 10 | Supply chain in both repos | Gateway pins actions by tag and signs nothing | Actions pinned by SHA with automated bumps: built (Decisions "CI/CD"; A-20, A-27). `attest-build-provenance` on images (`release.yml` has `provenance: false`): open in postponed S1, decided with the gateway team |
| 11 | Pilot key service | Envelope encryption needs a production `IKeyProvider` from P1 (for `internal` blobs; chat content keys only once A1 allows stored content, weakness review §4) | **Postponed: file key provider in the pilot** with the rules in plan §8a (`--key-provider file --allow-file-keys`, chat master keys only in api/admin, the blob master key in worker/admin and read-only in api (§6.3), long-lived keys escrowed (§7.4), no `sensitive` data); Azure Key Vault later via the `rewrap` command (`../postponed-decisions.md` K1) |
| 12 | Package versions | Docling, FastAPI, MCP SDK (2.3.0 checked, knowledge design), Playwright (the renderer, to-verify #29), Cronos, the JSON Schema validator (engine design §23), Azure Key Vault SDK, `Aspire.Hosting.Python`, the `pgvector/pgvector` tag for 0.8.7 on Postgres 17 (0.8.7 checked, knowledge design), ClamAV tag, Open WebUI tag, the pgBackRest package | Exact versions and digests, under the 7-day rule of §2.3 (suspended until go-live; every pin younger than 7 days is reviewed before go-live). Recorded: ClamAV `1.4.7_base` by digest (§5.1); Open WebUI v0.12.5 by digest (§4.1); JSON Schema validator `LateApexEarlySpeed.Json.Schema` 4.2.2 (§2.2); parser `docling-slim` in `src/parser/pyproject.toml` (§5.3) |
| 13 | Aspire minor | `kernel-memory-and-dotnet.md` lists `Aspire.Hosting.PostgreSQL` 13.6.4; the gateway pins 13.6.1 | **Decided (user, 2026-11-02, #339):** the 13.6 family, then ahead of the gateway; both are on 13.6.5 now (§2.1) |
| 14 | Blob volume shared by admin and worker | File volume works only on one host; uploads arrive at the admin | Accepted for the pilot (plan §12.1); S3/Azure Blob is a precondition of §6.4 |
| 15 | ClamAV updates | Plan §2 assumed a controlled mirror | **Decided: direct, no mirror**: freshclam updates from `database.clamav.net`, allowed through the host firewall for the `mirror` network only |

## 13. Deferred or removed (simplification pass)

Moved to [`../archive/design-history/repo-and-deployment.md`](../archive/design-history/repo-and-deployment.md) on 2026-11-13 (M-14): history, not binding. A citation of §13 or a section under it resolves there.

## 14. To verify (simplification pass)

The checks this document raised, each with its row in [`../to-verify.md`](../to-verify.md), which tracks their state (closed rows are in [`../archive/to-verify-closed.md`](../archive/to-verify-closed.md)); a resolved row's result is written here.

| Item | Where | Phase | How | Row |
|---|---|---|---|---|
| `pgvector/pgvector` tag and digest for pgvector 0.8.7 on Postgres 17; its user id; `pg_stat_statements` and `wal_compression=lz4` available | §5.1, §5.2, §6.2 | P0 | source + test (`deploy/postgres/test.sh`) | 127 and 122, resolved (2026-10-30): `0.8.7-pg17-trixie` by digest, uid/gid 999, `pg_stat_statements` shipped, built `--with-lz4` |
| `kalla/postgres`: the PGDG `pgbackrest` package installs on the stock image's base (PGDG repository already configured there); synchronous `archive-push` from inside the container on a read-only root file system; `docker compose exec postgres pgbackrest backup` from `rag-backup.timer`; restore in a one-off container of the image; how the timer's result reaches `rag.backup.age` | §5.1, §5.2, §7.4, §9 | P0 | test | 161, open |
| RPO ≤ 5 min and RTO ≤ 4 h achieved in the point-in-time restore drill on the test host | §7.4 | P1b (before go-live) | measure | 129, open (the drill, A-L5) |
| Backup target with IT (S3-compatible or share), encryption at rest, and where the escrow lives | §7.1, §7.4 | P0 | ask (IT operations) | 145, open |
| FakeGateway rerank endpoint path matching the gateway's planned P2 endpoint | §4.3 | P1 | ask (gateway team) | 148, open |
| Open WebUI environment variables that switch off title, tag and follow-up generation at the pinned tag | §4.1, §12.8 | P0 | source | 134, open |
| Parser image ≤ 4.0 GB with the NER model, without LibreOffice and EasyOCR (measured 2.88 GB) | §5.1, §5.3 | P0 | measure | 78, resolved (2026-10-30): 2.88 GB with the NER model |
| `kalla-api` memory limit with the in-process tool hub and one hosted MCP server | §6.2 | P2 | measure | 153, open |
| CloudNativePG images include pgvector ≥ 0.8 | §10 | P3 | source | 11, open |
