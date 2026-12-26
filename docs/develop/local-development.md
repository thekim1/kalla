# Local development

How to run Källa's full stack on your own machine with Aspire, the fake gateway and the test users, and how to build
and test it.

**For:** developers working on this repository. Installing a release on a server is in the operator pages (start
from [the introduction](../introduction.md)).

You need:

- the .NET SDK that [`global.json`](../../global.json) selects: 10.0.100 or a later 10.0 feature band (`rollForward:
  latestFeature`; CI uses 10.0.403);
- Docker 28+ (Docker Desktop on Windows, or Docker Engine on Linux and WSL);
- PowerShell 7 (`pwsh`) for the start scripts in `scripts/`;
- the Aspire CLI 13.6 on `PATH` as `aspire`: `dotnet tool install --global Aspire.Cli --version 13.6.5`. The AppHost
  sets `AspireUseCliBundle`, so a restore also puts a copy in the NuGet cache
  (`~/.nuget/packages/aspire.cli.<rid>/13.6.1/tools/net10.0/<rid>/aspire`), which you can call by that path;
- [uv](https://docs.astral.sh/uv/) for the parser, and Node 22 or later for the admin UI in `src/admin-ui` (CI uses 24).

Enable the pre-commit hook once per clone. It runs the admin UI lint and the parser's ruff check on staged changes:

```bash
git config core.hooksPath .githooks
```

## Start the stack

```powershell
.\scripts\Start-Dev.ps1          # with demo data (default)
.\scripts\Start-Dev.ps1 -Empty   # empty database, only the Keycloak test users
```

The script runs `aspire start` on `src/Kalla.AppHost` with `--Seed:Enabled=true` or `false`, then `aspire wait` for the
admin UI. You can run the same commands yourself, or start the AppHost directly:

```bash
aspire run      # or: dotnet run --project src/Kalla.AppHost
```

The Aspire dashboard is at `https://localhost:17470` (the AppHost's `https` launch profile). It is for development
only: production never runs it. To stop the stack:

```bash
aspire stop --apphost src/Kalla.AppHost/Kalla.AppHost.csproj --non-interactive
```

Stop **this** AppHost before you build the backend or edit the AppHost (as in the gateway).

**Demo data.** The migration service seeds only an empty database, and never in Production. `-Empty`
(`Seed:Enabled=false`) starts without it. To switch an
existing environment between demo and empty, stop the stack, delete the AppHost's Postgres volume
(`docker volume ls`, then `docker volume rm <name>`, or the volume named in `DevelopmentVolumes:Postgres`), and start
again.

**Generated secrets.** The AppHost generates its passwords and keys on the first run and keeps them in its user secrets
(`UserSecretsId` `kalla-apphost-dev`) as `Parameters:<name>`: `postgres-password`, `key-pepper`, `dev-key`,
`oidc-client-secret`, `dev-user-password`, `api-client-secret`, `openwebui-client-secret`, `tools-client-secret`,
`cache-key-pepper`, `download-grant-key`, `tool-audit-key`, `render-ws-path`, `openwebui-jwt-secret`,
`openwebui-secret-key`, the services' dev credential keys for the fake gateway (`gateway-key-api`, `gateway-key-admin`,
`gateway-key-worker`) and, when their switch is on, `setup-secret` and `redis-password`. Keep them stable. The Postgres
volume stores the password it was created with, and the key pepper hashes every key in the database, so changing either
breaks the existing data. Do not print them into logs, transcripts or screenshots; the dashboard shows a parameter's
value when you need it.

## AppHost switches

The resource graph is in [`src/Kalla.AppHost/Program.cs`](../../src/Kalla.AppHost/Program.cs) and
[`plans/platform/repo-and-deployment.md`](../../plans/platform/repo-and-deployment.md) §4.1. Set a switch in the AppHost
user secrets, for example:

```bash
dotnet user-secrets --project src/Kalla.AppHost set Parser:Mode off
```

| Setting | Default | Effect |
|---|---|---|
| `Parser:Mode` | `container` | `container` builds `src/parser/Dockerfile`; `local` runs `uvicorn ume_parser.app:app` from `src/parser` with hot reload (see [the parser's README](../../src/parser/README.md) for the models it then needs); `off` starts no parser |
| `ClamAv:Mode` | `on` | `off` starts no ClamAV and gives the worker `ClamAv__Mode=off`: files are stored without a malware scan and marked as not scanned (Decisions "Malware scan optional"). With `on` and no clamd configured, a Development worker run outside the AppHost uses its EICAR-only scanner |
| `Render:Mode` | `container` | `container` builds `images/renderer` (Chromium behind Playwright's `launch-server`, hardened as in Compose with `images/renderer/seccomp.json`) and gives the worker `Render__Endpoint` with a generated secret path (parameter `render-ws-path`); `off` starts no renderer, and `browser` sources wait with `render.not_configured`. Unlike production the renderer is on Aspire's network, not an internal one |
| `OpenWebUi:Enabled` | `true` | `false` starts no Open WebUI |
| `FakeGateway:Enabled` | `true` | `false` runs against a real gateway (below) |
| `FakeGateway:Latency:*` | 0 (off) | a real gateway's timing on the fake (below) |
| `Ollama:Enabled` | `false` | real BGE-M3 embeddings from Ollama behind the fake gateway (development only: the AppHost refuses it outside run mode) |
| `Redis:Enabled` | `false` | adds Redis (for running several hosts; one host keeps rate limits and caches in process) |
| `Oidc:Authority` | unset | an existing identity provider instead of the bundled Keycloak, which then does not start; every `Oidc:*` setting is passed to the admin API |
| `Setup:Try` | `false` | `true` starts the admin API without `Oidc__Authority` and `Oidc__ClientSecret` and with a generated `Setup__Secret` (parameter `setup-secret`), so the setup wizard opens (identity design §19); below |
| `Seed:Enabled` | `true` | demo data on an empty database |
| `DevelopmentVolumes:Postgres` | generated | the Postgres volume's name |
| `DevelopmentVolumes:Ollama` | generated | the Ollama volume's name |

**For one start, pass a switch as an argument**, after `--`: `aspire start --apphost src/Kalla.AppHost/Kalla.AppHost.csproj
-- --FakeGateway:Enabled=true`. An argument wins over the user secrets with every way to start the AppHost. An
environment variable (`Section__Key`) does not: started by Aspire CLI 17, the AppHost reads the user secrets after the
environment, so a switch that is in both keeps the secret's value. `Start-E2E.ps1` and `Start-Dev.ps1` pass arguments.
With `E2E:Enabled` the AppHost refuses to start without the fake gateway, so a test stack never reaches a real one.

**Blob master key.** `internal` blobs are envelope-encrypted (`URB2`, data-model §7) with the master key file
`rag-blob-internal` in `KeyProvider:Directory` (default `/run/keys`, the Compose mount). Without it, syncs of `internal`
sources fail with "Master key 'rag-blob-internal' is not available"; `public` sources need no key. In run mode the
AppHost creates a development key once under `~/.kalla/keys/rag-blob-internal` (32 random bytes, base64, mode 600)
and passes `KeyProvider__Directory` to the worker, the api and the admin; `KeyProvider:Directory` in the AppHost's
configuration wins. Keep the file as long as the development blobs: without it their `internal` blobs cannot be read.
An earlier manual key in the same place is used as it is.

**The handbook.** A Debug build of the AppHost writes the handbook's bundle to `src/Kalla.AppHost/obj/handbook` with
`python3 -I scripts/handbook/generate.py --bundle … --version 0.0.0-local`, as the release does for the admin image, and
the AppHost passes that folder to the admin API as `Handbook__Path`. On start the admin API creates the built-in
*Källa handbook* knowledge base (platform admins see it under *Knowledge bases*, read-only) once an embedding profile
exists, and ingests the bundle's Markdown files through the worker; a later start ingests only the files that changed.
Without `python3` nothing is written: the admin API logs that it found no bundle, and the stack runs without the
handbook. Another bundle: set `Handbook:Path` in the admin API's user secrets (`kalla-adminapi`).

**Trying the setup wizard.** With `Setup:Try=true` the admin API prints the setup code in its console log: the
dashboard's `adminapi` resource, or `aspire logs adminapi` when the stack runs under `aspire start`; the wizard is the
admin UI's `/setup`. A database whose setup is already done (any earlier run signed in with the AppHost's values) stays
closed: also set `Setup:Reopen` to a new value, which the AppHost passes on. In the wizard the values to test are the
bundled Keycloak's realm, `https://localhost:7411/realms/fors`, and the AppHost parameter `oidc-client-secret` as the
client secret; the client ID `kalla-admin` is set by the AppHost and shows as locked. Remove both settings to go back.

Service ports (launch profiles): api `https://localhost:7401`, worker `7403`, admin API `7402`, fake gateway `7404`, the
hosted MCP servers `mcp-kommun` `7405` and `mcp-evenemang` `7406`. The admin UI is on `https://localhost:5174`, beside the gateway's 5173, so both
stacks can run side by side. Container ports are fixed too: Open WebUI `http://localhost:7410`, Keycloak
`https://localhost:7411`, Postgres `7412`, parser `7413`, ClamAV `7414`, Redis `7415` (when `Redis:Enabled`), renderer
`7417` (WebSocket, the path is secret), and with `E2E:Enabled` the browser tests' static website `fixture-site` on
`7416`.

**The hosted MCP server.** In run mode the AppHost also starts `mcp-kommun`, the hosted MCP server with the mock fee
calculator, which only the tool hub inside the api and the admin API calls. With the bundled Keycloak the hub signs in
as the realm's `kalla-tools` client (its secret is the `tools-client-secret` parameter) and gets tokens for the
audience `kalla-mcp-kommun`; loopback stands for the deployment's `mcp` network (`Tools:HostedNetworks`). With
`Oidc:Authority` set, the server takes tokens of that provider. Deployments run it as `kalla-mcp-kommun`, the `mcp`
profile of `deploy/compose.rag.yaml`, and the next one as `kalla-mcp-evenemang`, the profile `mcp-evenemang`.

**The holiday calendar's server.** `mcp-evenemang` (`kalla-mcp-evenemang`) runs beside it in the same way, with the
client, role and client scope `kalla-mcp-evenemang` in the realm. Its one tool, `search_events`, answers from a file here
and never from the municipality's site: `Events:SourceFile` is `tests/Kalla.Mcp.Evenemang.Tests/Fixtures/events-page.html`,
whose events are invented, and `Events:Now` starts the server's clock at 2026-12-22 08:00, since the events end on
2027-01-10. The clock runs on from there, so after six hours the answers say that the calendar is old and after three days
the tool answers with an error: restart `mcp-evenemang` in the dashboard. Both settings are refused outside Development.
To try the tool, register the server under *Tool servers* with `https://localhost:7406/mcp`, the scope
`kalla-mcp-evenemang` and *returns text written by others*, then approve the tool and give a department access.

A deployment has neither setting: the server then fetches the page at `Events:SourceUrl` (default: the municipality's
calendar) when it starts and every `Events:RefreshMinutes` (60, from 15 to 300), and keeps the last good copy in memory.
**The AppHost, both launch profiles and the tests never do**: the first two use the file, and the tests have a web site of
their own in the test process. `dotnet run --no-launch-profile`, the built program started by itself and an image run by
hand do fetch the real page, at once: give them an `Events:SourceUrl` of your own. To see the server read the real page, once and by hand,
start it alone and empty the two settings:

```bash
dotnet run --project src/Kalla.Mcp.Evenemang --launch-profile http -- \
  --Events:SourceFile= --Events:Now= --Mcp:Authority=http://localhost/none
```

That is one request at the start and one an hour for as long as it runs, and after a failure sooner (5, 15 and 30
minutes), so stop it when you have seen the log:
*Read the calendar from its page*, with the number of rows, or *The calendar's page was not taken* with what was missing.
`http://localhost:5406/health/ready` says *Healthy* or *Degraded* accordingly. The address given as the sign-in provider
answers nothing, so the tool itself cannot be called this way. `--Events:SourceUrl=http://localhost:<port>/<page>` reads a
page you serve yourself; plain `http` is accepted in Development only.

## Keycloak test realm

Without `Oidc:Authority` the AppHost starts Keycloak and imports the realm `fors` from `dev/keycloak/` (identity
design §11). Every test user has the same password, the `dev-user-password` parameter.

| User | Roles | Department codes |
|---|---|---|
| `rag-platform-admin` | `rag-platform-admin` | 1000, 3000, 5000 |
| `rag-department-admin` | `rag-department-admin` | 1000 |
| `rag-pipeline-editor` | `rag-pipeline-editor` | 1000 |
| `rag-reviewer` | `rag-reviewer` | 1000 |
| `rag-skill-editor` | `rag-skill-editor` | 1000 |
| `rag-viewer` | `rag-viewer` | 1000 |
| `rag-group-member` | `rag-viewer` | none: 3000 through its group `Byggnadsnämnden` |
| `rag-no-role` | none (every `/api` call answers 403) | 1000 |
| `rag-chat-user` | none (delegated chat tokens) | none |

Clients: `kalla-admin` (the admin BFF, code + PKCE), `kalla-api-dev` (client credentials, roles `Knowledge.Read.All` and
`Chat.Invoke.All`), `kalla-chat-dev` (public, PKCE, loopback redirect, scopes `Chat.Use`, `Knowledge.Read`, `Mcp.Use`),
`open-webui-dev`, `kalla-tools` (client credentials: the tool hub's identity, with the optional scopes
`kalla-mcp-kommun` and `kalla-mcp-evenemang`), and those two (the hosted MCP servers' audiences, with no secret of their
own). The confidential clients' secrets are AppHost parameters as well.

## Fake gateway

Every model call goes through the gateway; locally that is `Kalla.FakeGateway`
([`repo-and-deployment.md`](../../plans/platform/repo-and-deployment.md) §4.3). It serves 1024-dimension embeddings,
chat completions built from the prompt (streamed or not), `/v1/models`, `/v1/rerank` and `/v1/fors/context` (the
organisation and the assigned keys, which the admin's syncs read). Like the real gateway it requires
`x-fors-max-residency` and answers with `x-fors-residency`. Each service has its own dev credential key, as the gateway
integration *Kalla* gives (production-setup.md, *Gateway credential keys*): the service gets it as `Gateway__Key`, and
the fake accepts api's and admin's at every ceiling and the worker's up to `Eu`, narrowing a higher ceiling to the key's
residencies as the gateway does. Only the admin's holds the scope `organisation.read`.

Its models are in [`src/Kalla.FakeGateway/appsettings.json`](../../src/Kalla.FakeGateway/appsettings.json), including
fault models for tests: `fake-fail-500` (502 `all_providers_failed`, as the gateway answers when every target within
the ceiling fails; there is no circuit-open 503), `fake-fail-timeout` (504 `all_providers_failed`),
`fake-fail-fallback` (its `OnPrem` target fails: 502 at `OnPrem`, an answer from `Eu` at `Eu`), `fake-slow`,
`fake-wrong-residency`, `fake-wrong-residency-embed`, `fake-drained` (503 `no_eligible_provider` + `Retry-After`) and
the stream faults `fake-stream-broken`, `fake-stream-stall`, `fake-stream-no-done`, `fake-stream-empty-deltas` and
`fake-stream-length`. `fake-no-cost` answers without `x-fors-cost-usd` and without the stream cost comment, as a
gateway that can't price the call (the usage is then recorded at Källa's estimate).

Switches:
- `FakeGateway:RerankEnabled` (default `false`): rerank is optional, so by default `/v1/rerank` answers 404
  `model_not_found` like a gateway without a rerank model. `true` serves `bge-reranker-v2-m3` as an `Eu` target (like
  Berget AI).
- `FakeGateway:RequireMaxResidency` (default `true`): `false` lets a request without `x-fors-max-residency` run with
  no ceiling.
- `FakeGateway:StrictKeyLevel` (default `true`): with one of the fake's per-level keys (`FakeGateway:Keys:<level>`,
  which the AppHost does not set), a ceiling other than the key's level answers 403 `key_level_mismatch` (fake-only).
  It does not apply to the credential keys.
- `FakeGateway:CachedInputTokens` (default `0`): the prompt tokens every chat answer reports as cached
  (`usage.prompt_tokens_details.cached_tokens`, at most the prompt), priced at the cached rate. Tests set it to check
  the cached-input price (chat design §8.3).

Every gateway client registered with `AddGatewayClient` sends a 502 or 504 once more with the same request (same
ceiling, key and body; `GatewayRetryHandler`, `Gateway:RetryDelay` 250 ms) before any job retry. 403, 503 and 404
are not retried.

By default it answers at once. `FakeGateway:Latency:*` in the AppHost user secrets gives it a real gateway's timing
(all 0 by default): `FirstTokenMs`, `PrefillMsPer1kInputTokens`, `TokenIntervalMs`, `JitterPercent`, `AnswerWords`,
`StallProbability`, `StallMs`.

**Against a real local gateway** (its AppHost running): set `FakeGateway:Enabled=false`,
`Gateway:BaseUrl=https://localhost:<gateway port>` and each service's credential key of a local integration *Kalla*
in the AppHost user secrets, made as production-setup.md, *Gateway credential keys*, says:
`Gateway:Services:<service>:Key` (service `api`, `admin` or `worker`), which the service gets as `Gateway:Key`. The
AppHost stops on an unknown service, and on the old per-level keys (`Gateway:Keys:<level>`): remove them.
Every other `Gateway:*` setting (`BaseUrl`, ...) goes to all three, and `OrgSync:IntervalMinutes` to the admin API,
whose organisation and model syncs read the gateway with its credential key (scope `organisation.read`). The AppHost
stops on `OrgSync:BaseUrl` and `OrgSync:DataApiKey`, the Data API settings of before: remove them. The gateway's
FakeLlm needs gateway release 1 for 1024-dimension embeddings (`fake-embed-1024`); with an older one, use its Ollama
provider with `bge-m3`. Every credential key must have PII policy `Off` or `Allow` for embeddings, never `Redact` or
`Block`.

## Build and test

```bash
dotnet build Kalla.slnx -c Release --nologo
dotnet test --solution Kalla.slnx -c Release --no-build --filter-not-trait "Category=Flaky"
```

`--filter-not-trait` skips the tests marked `[Trait(TestCategory.Name, TestCategory.Flaky)]`, as CI does; plain
`dotnet test --solution Kalla.slnx` runs them too. A flaky mark is a to-do: say why next to the trait and fix the test.

CI runs the same tests with `scripts/ci/backend-tests.sh` (after `dotnet build Kalla.slnx -c Release`): every test
project as a process of its own and `Kalla.AdminApi.Tests` as five, which takes about half the time of
`dotnet test --solution`. It works locally too and prints each process's totals; a failed process's output follows.
`--jobs N` keeps at most N test processes alive at a time (the five of `Kalla.AdminApi.Tests` count as five), which
spares memory when every project starts its own Postgres container.

**Repeat a test class** before you trust it, a new or changed one in particular: a test that fails only under load
passes a single run. `scripts/ci/verify-local.sh` builds once, runs the guard checks once and then the class as many
times as you ask:

```bash
# Ten runs of one class, by its full name or with '*' at the start or end of the name:
scripts/ci/verify-local.sh --repeat 10 --class Kalla.Worker.Tests.Preview.SiteProfileLearningTests
scripts/ci/verify-local.sh --repeat 10 --class '*.SiteProfileLearningTests'

# The same with a whole project running beside each run as load, two test processes at a time:
scripts/ci/verify-local.sh --repeat 10 --class '*.SiteProfileLearningTests' --beside Kalla.Worker.Tests --jobs 2

# A long run in batches: each call adds its runs after the last finished one in the directory.
scripts/ci/verify-local.sh --repeat 5 --projects Kalla.Api.Tests --jobs 2 --out ~/repeats/api
scripts/ci/verify-local.sh --repeat 5 --projects Kalla.Api.Tests --jobs 2 --out ~/repeats/api
```

- `--class` finds the project that declares the class under `tests/` and runs only that project, with the filter; a
  name that no project, or more than one, declares is refused. Repeat `--class` for more classes. A class of
  `Kalla.AdminApi.Tests` runs in one process, not in the project's five.
- `--projects <name,...>` runs whole projects instead, and `--all` every project. With either, or with `--class`, the
  script runs on a tree without changes too; without them it runs the projects your change reaches.
- `--beside <name,...>` (or `--beside-all`) runs whole projects, unfiltered, beside every run. Their failures are
  printed apart and don't change the exit code: they are load, not what you are testing. With `--jobs N` the load
  takes at most N-1 places, one project after another, so the tests you repeat always run while it does; `--jobs 1`
  with `--beside` is refused. Once the tests you repeat have ended, no further load project starts.
- `--repeat`, `--beside`, `--jobs` and `--out` need tests to run: without `--class`, `--projects` or `--all`, and
  with no test project reached by your change, the script refuses them.
- `--out <dir>` keeps every run's logs in `<dir>/repeat-<k>/`. Ctrl-C ends the test processes too; a run stopped
  part-way loses only the run it was in, and the next call with the same `--out` carries on after the last finished
  one.

At the end it prints one line per test that failed at least once, with its failures out of the runs
(`Kalla.Tools.Tests.RedisRateLimitStoreTests.While_Redis_is_down_the_per_instance_limits_apply  1/3`), the failures of
the projects beside it under a heading of their own, and a summary line: the runs, `--jobs`, the tests per run, the
tests that failed at least once and the wall time, across every run in the directory. The exit code is 1 when any run
of the selected tests failed. The full option list is in `scripts/ci/verify-local.sh --help`.

The integration tests start Postgres with Testcontainers, so Docker must be running. By default they use the same
pinned `pgvector/pgvector` image as the AppHost (`TestPostgres.DefaultImage`). To run them against the production
image, build it and name it in `KALLA_TEST_POSTGRES_IMAGE`:

```bash
docker build -f images/postgres/Dockerfile -t kalla.local/postgres:dev .
KALLA_TEST_POSTGRES_IMAGE=kalla.local/postgres:dev dotnet test --solution Kalla.slnx -c Release
```

**Name local images with a registry part that has a dot** (`kalla.local/...`). When
`TESTCONTAINERS_HUB_IMAGE_NAME_PREFIX` is set (CI sets `mirror.gcr.io/` to avoid Docker Hub's pull limit),
Testcontainers puts the prefix in front of every image without a registry, so `kalla/postgres:dev` would be pulled as
`mirror.gcr.io/kalla/postgres:dev` and not found.

The contract tests (`tests/Kalla.ContractTests`) run the worker's parser client against a parser image. Without
`KALLA_TEST_PARSER_IMAGE` the tests that need the image skip:

```bash
docker build -t kalla.local/parser:ci src/parser
KALLA_TEST_PARSER_IMAGE=kalla.local/parser:ci dotnet test --project tests/Kalla.ContractTests
```

**Image tests.** Each image has a test script that runs it hardened, as Compose does:

```bash
docker build -f images/postgres/Dockerfile -t kalla/postgres:latest .
bash deploy/postgres/test.sh kalla/postgres:latest      # pgvector, HNSW, TLS, archive-push, backup and restore
docker build -t kalla/clamav:dev images/clamav
bash images/clamav/test.sh kalla/clamav:dev             # offline: a one-line EICAR signature
bash images/clamav/test.sh --online kalla/clamav:dev    # downloads the real signatures (about 115 MB)
docker build -t kalla/renderer:dev images/renderer
bash images/renderer/test.sh kalla/renderer:dev         # sandbox, a rendered page, nothing outside its network
```

The renderer test uses the subnets `10.214.0.0/24` and `10.214.1.0/24`; set `RENDER_TEST_SUBNET` and
`RENDER_TEST_OUTSIDE_SUBNET` where they are taken.

**Browser tests.** `Start-E2E.ps1` starts the stack on its own Postgres volume (`kalla-e2e-postgres`), reset on every
start, with demo data and the fake gateway forced on. It uses the dev stack's ports, so stop the dev stack first. The
Playwright tests are in `tests/e2e` ([its README](../../tests/e2e/README.md)).

```powershell
.\scripts\Start-E2E.ps1          # reset the test volume, start
.\scripts\Start-E2E.ps1 -Keep    # start without resetting it
.\scripts\Start-E2E.ps1 -Setup   # the setup wizard's stack instead (below)
.\scripts\Start-E2E.ps1 -Stop    # stop the stack and remove both test volumes
```

The setup wizard's spec (`tests/e2e/specs/setup.spec.ts`) needs `Setup:Try` on a fresh database, so `-Setup` starts that
stack on a volume of its own (`kalla-e2e-setup-postgres`, reset on every start, without parser, renderer, ClamAV and
Open WebUI). Run it with `npx playwright test --project=setup` in `tests/e2e`, and the other specs with `--project=pilot
--project=accessibility` on the normal stack. Finishing closes setup, so start `-Setup` again before another run.
Without pwsh, pass the script's settings by hand, as arguments (`aspire start --apphost … -- ` and
`--DevelopmentVolumes:Postgres=kalla-e2e-setup-postgres --Seed:Enabled=true --FakeGateway:Enabled=true --Setup:Try=true
--Parser:Mode=off --Render:Mode=off --ClamAv:Mode=off --OpenWebUi:Enabled=false`), and set `ASPIRE_CLI` when `aspire` is
not on the path: the spec reads the setup code with it.

## Parser

The parser is a Python service in `src/parser` with its own README: [`src/parser/README.md`](../../src/parser/README.md)
(uv, ruff, pytest, the image's test target, the contract and its goldens, updating pins). In short:

```bash
cd src/parser
uv sync --frozen
uv run ruff check . && uv run ruff format --check .
uv run pytest
docker build --target test -t kalla/parser:test .
docker run --rm --network none kalla/parser:test     # the tests that need Docling, the models and Tesseract
```

The image is about 3 GB. After changing `ume_parser/models.py`, run `uv run python -m scripts.export_schema` and
commit `contracts/parser/v1/`; CI fails when they differ.

## Seed a URL-list source and query retrieval

`scripts/dev/seed_url_list.py` gives a local stack a public URL-list source without the admin UI, in the local
database only. It creates a department (`Pilot (dev seed)`), a public, published knowledge base (`pilot-public`) on
the embedding profile you name, and a URL-list source (`Pilot URL list`) with `piiMode: report`, then queues a sync
as *Fetch now* does. A re-run finds the same rows and replaces the URL list. It refuses any database host but
`localhost`, `127.0.0.1` or `::1`. The SQL is `scripts/dev/seed-url-list.sql`; `DevSeedScriptTests` runs the same
file against the test database.

1. Point the script at the AppHost's Postgres (port 7412) without putting the password in the shell history:

   ```bash
   C=$(docker ps --format '{{.Names}}' | grep -E '^postgres-' | head -1)
   P=$(docker exec "$C" printenv POSTGRES_PASSWORD)
   export KALLA_DEV_DB="Host=localhost;Port=7412;Username=postgres;Password=$P;Database=ragdb"
   ```

2. Seed a handful of public pages. The worker fetches them with its own User-Agent, reads robots.txt first and keeps
   its per-host budget. `dev-embedding` is the profile the demo data seeds:

   ```bash
   python3 -I scripts/dev/seed_url_list.py --profile dev-embedding \
     https://www.example.se/<page 1> https://www.example.se/<page 2>
   ```

   The output lists every row it found or created, the sync job's id (the run's id) and the config version. Options:
   `--urls-file` (one URL per line), `--no-sync` (leave the first run to the schedule), `--docker <container>` (run
   psql inside the Postgres container when the machine has none), `--department-id` (use a synced department),
   `--pii-mode hold` (hold flagged pages instead of reporting them).

3. Get a key for `/v1/retrieve`. kalla-api's knowledge routes take an `internal` client's key. Either sign in to the
   admin API's Scalar (`https://localhost:7402/scalar`) as `rag-platform-admin` and `POST /api/clients` (`"kind":
   "internal"`, `"classificationCeiling": "public"`), then `POST /api/keys` for it, scoped to `pilot-public`'s id;
   or let the script make one with `--api-key` (it reads the key pepper, the `key-pepper` parameter, from
   `KALLA_DEV_KEY_PEPPER` and prints the new key once, at the end of its output):

   ```bash
   read -rs KALLA_DEV_KEY_PEPPER && export KALLA_DEV_KEY_PEPPER
   python3 -I scripts/dev/seed_url_list.py --profile dev-embedding --api-key https://www.example.se/<page 1>
   ```

4. Ask a question about one of the pages:

   ```bash
   read -rs KALLA_KEY   # paste the kalla-sk-… key
   curl -sS https://localhost:7401/v1/retrieve -H "Authorization: Bearer $KALLA_KEY" \
     -H 'Content-Type: application/json' \
     -d '{"query": "Hur ansöker jag om bygglov?", "collections": ["pilot-public"], "top_k": 5}'
   ```

**Check it worked**, in `psql` (`docker exec -it "$C" psql -U postgres -d ragdb`):

| Check | Query | Expected |
|---|---|---|
| The run finished | `SELECT "State", "Added", "Failed" FROM content."Runs" WHERE "Id" = '<sync job id>';` | `succeeded`, `Added` = the number of URLs |
| Chunks with vectors | `SELECT count(*), min(vector_dims(c."Embedding")) FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" WHERE d."SourceId" = '<source id>' AND c."DeletedAt" IS NULL;` | at least one chunk per page, 1024 |
| Failures | `SELECT "Identity", "Outcome", "Reason" FROM content."RunItems" WHERE "RunId" = '<sync job id>' ORDER BY "Id";` | none, or the reason per page |

**When something fails:** `401 invalid_key` is a mistyped key or one hashed under another pepper (a new user-secrets
store: revoke it, as below, and run again); `403 client_not_allowed` a client of another kind; `404
collection_not_found` a knowledge base the client may not see; `503 config_unconfirmed` right after a start, so try
again. With `--pii-mode hold`, or for a personnummer or samordningsnummer in report mode, a page the personal-data check
flagged is held: it counts in `Added` with `pii.flagged` in its run item, and is not served until an admin clears it. On
Linux, where curl does not trust the development certificate, add `-k`.

A re-run with `--api-key` finds the usable key and prints nothing secret. To replace a key whose text is lost, revoke
it first (or in the admin UI's *Apps and keys*):

```sql
UPDATE config."Keys" SET "RevokedAt" = now() WHERE "Name" = 'dev seed: pilot-public' AND "RevokedAt" IS NULL;
```

## Production Compose on your machine

To try the production files locally, build the images, then run `init-deployment.sh` in a scratch copy of `deploy/`
(not in the clone), with `KALLA_STATE_DIR` naming that copy: on a host the env file goes to `/etc/kalla/.env`, here
next to the scripts. The certificates and secrets go into the project's Docker
volumes (`kalla-bootstrap` creates them at the first `up`). The image defaults in `compose.rag.yaml` are the released
pins, so name the local builds with `--set`:

```bash
docker build -f images/postgres/Dockerfile -t kalla/postgres:latest .
docker build -t kalla/clamav:latest images/clamav
docker build -t kalla/parser:latest src/parser
docker build -t kalla/renderer:latest images/renderer
for p in Api AdminApi Worker MigrationService; do dotnet publish src/Kalla.$p -c Release -t:PublishContainer; done
mkdir -p ~/rag-deploy-test && cp -r deploy ~/rag-deploy-test/
images=()
for s in postgres migrations api admin worker parser clamav renderer; do
  images+=(--set "KALLA_${s^^}_IMAGE=kalla/$s:latest")
done
KALLA_STATE_DIR=~/rag-deploy-test/deploy ~/rag-deploy-test/deploy/init-deployment.sh \
  --api-host localhost --gateway-url https://<a gateway> \
  --backup-target local "${images[@]}" --yes
docker compose --env-file ~/rag-deploy-test/deploy/.env up -d --wait
docker compose --env-file ~/rag-deploy-test/deploy/.env logs kalla-admin | grep 'Setup code'
```

Sign-in is then set in the setup wizard at `https://localhost:9543/setup`, with the setup code from kalla-admin's log. A
gateway whose certificate comes from its own CA needs `--gateway-ca-file` (its CA certificate, `ca.pem`). With
`--hardened` (the host firewall's subnets, the ingestion slice, the renderer's seccomp profile) the copy also needs
`images/renderer/seccomp.json` at `~/rag-deploy-test/images/renderer/` (the layout of a release bundle) and, without the
slice installed, the line `KALLA_INGESTION_SLICE=` in `deploy/.env` (`--set KALLA_INGESTION_SLICE=`; the script keeps
this one empty value on a re-run). The .NET images are tagged `kalla/<service>:latest` (`ContainerImageTag` in
`Directory.Build.props`). With the `mcp` profile on (`--profiles …,mcp`; it is off by default) the hosted MCP server
needs its image too: `dotnet publish src/Kalla.Mcp.Kommun -c Release -t:PublishContainer` and `--set
KALLA_MCP_KOMMUN_IMAGE=kalla/mcp-kommun:latest`. `mcp-evenemang` is the same with `src/Kalla.Mcp.Evenemang` and
`KALLA_MCP_EVENEMANG_IMAGE`, but **it fetches the municipality's real page the moment it starts**: set
`KALLA_EVENTS_URL` to a page of your own first. `deploy/tests/compose-mcp.sh IMAGE evenemang` starts it with a local
page over https on networks without a way out. See [production-setup.md](../production-setup.md) for what
`kalla-bootstrap` generates.

## Working notes

Things the code will not tell you, collected from earlier sessions.

**Admin API from a script.** Sign in through the BFF as a browser does: `GET /bff/login` → the Keycloak form
(`#username`, `#password`, `#kc-login`; the dev user's password is the AppHost user secret
`Parameters:dev-user-password`, in a `secrets.json` that starts with a BOM) → the `form_post` page (its `FORM` and
`INPUT` attributes are upper case: match case-insensitively) → `GET /bff/user` to confirm. Writes need
`X-Requested-With: XMLHttpRequest` and `X-XSRF-TOKEN` with the value of the `RAG-XSRF-TOKEN` cookie. The OpenAPI
document is `/openapi/v1.json` through the BFF. An assistant draft created by API needs `collectionLinks`, or it
searches nothing. The admin's test endpoint is rate limited (20 calls a minute, then 429): pace latency samples at
about one per 10 s.

**Browser checks outside `tests/e2e`.** Use `playwright-core` (the version in `tests/e2e/package.json`) in a scratch
folder, with `executablePath` set to the Chromium that `npx playwright install chromium` put under
`~/.cache/ms-playwright/`, and `ignoreHTTPSErrors`. The admin UI's drawers are `dialog[open]`. Wait for the data to
show, not only for `networkidle`.

**Worktrees.** Running the AppHost from a worktree makes it `npm install` into `src/admin-ui/node_modules`, replacing a
symlink with a real directory (git-ignored, but `git worktree remove` then needs `--force`). Never `git add -A` in a
worktree. Admin UI checks in a worktree: symlink `node_modules` from the main clone, run `npx vitest run
--pool=threads`, `npx eslint --max-warnings 0 …` and `npx vue-tsc -p tsconfig.app.json --noEmit --composite false
--incremental false`, then remove the symlink.

**Tests.** Read the first real failure, and don't run two `Worker.Tests` runs at once. A test that listens to a
process-wide `ActivitySource` or meter must filter to its own scope, or another test's activity leaks in.

**Settings that surprise.**

- `Chat:*Timeout` knobs are TimeSpans (`00:00:03`); a bare `3` means three days.
- Some knobs live in two services: `Render:MaxConcurrent` is the worker's render cap *and* the admin API's ceiling for
  `renderPerHost`, so a local test value needs both user secrets (`kalla-worker`, `kalla-adminapi`).
- kalla-api writes snake_case JSON on every route (its OpenAI routes set it globally), including `/version`.
- AppHost containers cannot have a read-only root: DCP copies files into a container before it starts. The production
  Compose files keep it read-only.

**A real gateway instead of the fake** (the interim gateway, whose address is never in the repository): Claude models
refuse `temperature`; Python's default `User-Agent` gets 403; embeddings answer 429 under load (the worker requeues);
its front proxy answers an intermittent `error code: 502`, so chat-model rerank runs carry fallbacks.

**Changes that need a second step.**

- **A PR that changes `deploy/postgres/*.sql`, `deploy/portainer/bootstrap.sh` or the Portainer template** must also
  regenerate `deploy/portainer/compose.portainer.yaml` (`sh deploy/portainer/build-stack.sh current`: the gateway
  release the file already names), or the Portainer stack lacks the change (new database grants went missing that way
  once). `verify.yml`'s deploy-checks fail on a stale file (`build-stack.sh --check`).
- **xunit v3 test output** (`TestOutputHelper.WriteLine`) shows only in a report: `--report-xunit-trx
  --results-directory DIR`, then the TRX's `<Message>` elements.
- **Two open PRs with an EF migration each:** the second to merge regenerates its own. Keep a copy of the migration's
  `.cs`, remove it and its designer, restore `RagDbContextModelSnapshot.cs` from `main`, `dotnet ef migrations add
  <Name> --project src/Kalla.Infrastructure --startup-project src/Kalla.Infrastructure --output-dir
  Persistence/Migrations`, compare the new `.cs` with the copy (it should differ only by the header and hand-written
  SQL) and put the copy back under the new timestamp. The file needs `// <auto-generated />` as its first line or the
  build fails on style rules. A new worktree needs `dotnet restore` first. Say so on the other pull request.
- **SQL in `src/Kalla.Infrastructure/` is in the API's SQL contract** (`tests/Kalla.Api.Tests/sql-shapes.json`),
  not only the worker's: an agent that adds a statement there must also run `tests/Kalla.Api.Tests` (regenerate with
  `KALLA_UPDATE_CONTRACTS=1`). Running only the worker tests misses it, and CI fails.

**Shell.** `pkill -f <pattern>` kills its own shell when the pattern appears in its command line: use
`pgrep -f '<pat>[.]sh' | xargs -r kill`, or kill by PID.

## Common problems

| Problem | Cause and fix |
|---|---|
| On WSL, the first `aspire` command asks to trust the development certificate in the Windows certificate store | Trust it once with `dotnet dev-certs https --trust`; the dashboard and the services' HTTPS endpoints use that certificate |
| On WSL with Docker Desktop, tests fail with "Failed to connect to 127.0.0.1:5xxxx" while the container's log shows the database ready | Docker Desktop publishes a container's port even when a process in WSL already uses that port number, and the connections then go to that process. WSL's own ports default to 32768–60999, which overlaps the ports Docker Desktop picks. Move WSL's range below them once: `echo 'net.ipv4.ip_local_port_range = 32768 49151' \| sudo tee /etc/sysctl.d/90-docker-ports.conf && sudo sysctl --system` (it is applied at each start when WSL runs systemd). Docker Engine on Linux is not affected |
| `docker compose up` of the production files fails with "Pool overlaps with other one on this network" | With `compose.hardened.yaml` the Compose networks use fixed subnets in `172.30.0.0/16`, and another Docker network on your machine already uses one. List them with `docker network inspect $(docker network ls -q) --format '{{.Name}} {{range .IPAM.Config}}{{.Subnet}} {{end}}'`; remove the network that collides, or keep `172.30.0.0/16` out of Docker's `default-address-pools` |
| Integration tests pull `mirror.gcr.io/kalla/...` and fail | A local image without a registry part while `TESTCONTAINERS_HUB_IMAGE_NAME_PREFIX` is set: name it `kalla.local/...` |
| The parser stays unhealthy for minutes after a start | It warms up its slots (Docling, the models) and runs a self-test first; set `Parser:Mode=off` when you do not need it |
| ClamAV is slow to become healthy on the first start | freshclam downloads the signatures into the `kalla-clamav-db` volume first; later starts reuse them. `ClamAv:Mode=off` skips it |
| Postgres authentication fails after you cleared the user secrets | The volume keeps the old password: restore `Parameters:postgres-password`, or delete the volume (and its data) |
| `kalla-e2e-postgres` cannot be removed | A stack still uses it: `.\scripts\Start-E2E.ps1 -Stop`, or stop the AppHost first |
