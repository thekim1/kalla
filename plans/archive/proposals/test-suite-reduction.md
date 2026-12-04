# Test suite: ten refactors for fewer, simpler tests

**Status:** **proposal, for the user's pick** (user, 2026-11-30: "reduce the number of tests / superficial etc so we
get less tests overall … list top 10 test refactors"). Written by the main session, 2026-11-30, from a read-only audit
of `main` at `b82375ac` by three review agents (Worker tests; Api and AdminApi tests; the other projects and the admin
UI). The main session re-checked a sample: the two pooler-safe scanners, the `RobotsTxtTests` one-liners, the
`HnswIndexHealthTests` pairs, `P1a_payloads_…`, the "P2 … absent" schema tests, the seven `FixedBuild`s and the 120
`setActivePinia` calls. Line numbers are as of that commit. Each fix is one pull request by the stream that owns the
paths (`.github/stream-ownership.txt`); none changes product code.

## Where the suite stands

About 2,200 xUnit tests in about 80,000 lines, about 100 Vitest specs and 6 Playwright specs. The frameworks are the
right ones and are mostly used well: xUnit v3 with about 300 `[Theory]`s and `TheoryData<>`,
`TestContext.Current.CancellationToken`, `Assert.SkipWhen`; Shouldly; `FakeTimeProvider`; Testcontainers; a shared
`Kalla.TestKit`. Turning Facts into Theories everywhere would gain little. The gains are duplicated tests, tests that
guard what the rules no longer require, and copied setup.

Doing all ten removes or merges about 60–80 tests and theory rows and about 3,000 lines, and saves about 12 container
starts and about 35 host boots per run. #1–#6 reduce the test count; #7–#10 reduce code and run time.

## The ten

| # | Fix | Owner | Gain |
|---|---|---|---|
| 1 | One pooler-safe SQL scanner | a + b | ~25 rows, ~250 lines, hundreds fewer generated cases |
| 2 | Delete backward-compatibility tests | a, b | ~25 cases |
| 3 | Delete schema tests the EF model check already covers | b | ~8 tests, ~200 lines |
| 4 | Delete role-only 403 checks the permission matrix covers | b | ~7 tests, ~20 asserts |
| 5 | Copy-paste Facts into `TheoryData<>` Theories | a, b | ~25 methods |
| 6 | Delete tests that repeat another at a different level | a, b | ~8 tests, several of them slow |
| 7 | Share expensive fixtures | a, b | ~12 container starts, ~35 host boots |
| 8 | A base class for the database and engine tests | a | ~400 lines |
| 9 | One copy of each fake | a, b | ~800 lines |
| 10 | Admin UI setup boilerplate | b | ~300 lines, ~3 tests |

### 1. One pooler-safe SQL scanner

**Now.** `tests/Kalla.Worker.Tests/PoolerSafeSqlTests.cs` (223 lines) and
`tests/Kalla.IntegrationTests/PoolerSafeSqlTests.cs` (285 lines) both scan the string literals of `src/**/*.cs` for
SQL that leaves session state, each with its own literal scanner, rule regexes and allow-list. Neither is a superset:
the Worker copy also scans `app-roles.sql` and the migration service; the Integration copy also checks
RESET/DISCARD/EXECUTE and emits one `MemberData` case per source file. Neither needs a database.

**Change.** One file with the union of rules, scanned files and allow-list (with reasons), as one `[Fact]` that lists
every offending file and rule in its message, plus one Theory of rule rows. Stream b writes it in
`Kalla.IntegrationTests`; stream a deletes the Worker copy in the same or the next PR.

### 2. Delete backward-compatibility tests

**Now.** "No backward compatibility before production" (AGENTS.md) makes these guards unnecessary:
`tests/Kalla.Pipelines.Tests/P1bJobContractTests.cs:242-262` (`P1a_payloads_…still_validate`, 15 rows),
`tests/Kalla.Pipelines.Tests/SourceSettingsTests.cs:117-125`, and `tests/Kalla.AdminApi.Tests/StoredFormatNamesTests.cs`
(6 cases guarding the decryption of data from before the rename; `:36` only restates constants).

**Change.** Delete them, and the compatibility code they guard where it is a shim. Fold `P1bJobContractTests` into
`JobContractTests`: the dedup-key test (`JobContractTests.cs:122`, `P1bJobContractTests.cs:226`) and the "documented
strings" test (`:60`, `P1b…:104`) each become one. `KeyTests.cs:40` stays: Decisions "Product names" binds it.
Owners: a (Pipelines tests), b (`StoredFormatNamesTests`).

### 3. Delete schema tests the EF model check already covers

**Now.** `SchemaTests.cs:22` asserts `HasPendingModelChanges()` is false, which covers columns, types, defaults, keys
and indexes. Still tested by hand: `P1bSchemaPart3Tests.cs:14-40` and the key and index checks in the P2 tests.
`IngestionSchemaTests.cs:24-66` and `ServingSchemaTests.cs:23-57` ("P2 tables and columns are absent") break each
time a P2 item lands. `DailyUsageSchemaTests` tests retention per table four times (`:100`, `:176`, `:256`, `:334`)
and column shapes three times (`:241`, `:319`, `:364`).

**Change.** Delete the absent-table and model-covered tests. In `DailyUsageSchemaTests`, one retention test over all
four tables and one shape Theory on `TheoryData<string, string[]>`. All in `tests/Kalla.IntegrationTests` (b).

### 4. Delete role-only 403 checks the permission matrix covers

**Now.** `tests/Kalla.AdminApi.Tests/PermissionMatrixTests.cs:52` sends every endpoint as every role, and `:77` as
anonymous. Repeating that: `FeedbackEndpointsTests.cs:191-208` (5 rows), `SignInSettingsTests.cs:241` (2 rows, a host
each), and about 20 of the 39 `Forbidden` asserts elsewhere, e.g. `PreviewEndpointsTests.cs:138,229`,
`DocumentEndpointsTests.cs:211,254,284`, `PipelinePublishTests.cs:100,254`, `CostEndpointsTests.cs:233`,
`AuditEndpointsTests.cs:63`.

**Change.** Delete them. Keep every "other department" check (404 or empty): the matrix signs in with one department
only.

### 5. Copy-paste Facts into `TheoryData<>` Theories

- `tests/Kalla.Mcp.Kommun.Tests/AuthTests.cs:44-103`: eight Facts that each change one claim become one Theory on
  `TheoryData<string, Action<Dictionary<string, object>>, HttpStatusCode>` (b).
- `tests/Kalla.AdminApi.Tests/SignInTests.cs:36-92` and its `TenantCheckTests` (`:103-125`): ten Facts of the shape
  (claims, catalogue active) → (applied, codes) become one Theory (b).
- `tests/Kalla.Worker.Tests/Connectors/RobotsTxtTests.cs`: the one-line `Parse(robots).IsAllowed(path)` Facts (`:67`,
  `:88`, `:110`, `:114` and their neighbours) become rows of one `(robots, path, allowed)` Theory (a).
- `tests/Kalla.Worker.Tests/Processing/StageRuleTests.cs:199,206` and `:159,182`: two input→output Theories (a).
- `tests/Kalla.IntegrationTests/SkillsAndToolsSchemaTests.cs:96-118` repeats the clearance table of
  `tests/Kalla.Domain.Tests/ToolDefinitionTests.cs:122-134` in 8 database rows. One Fact inserts every (level,
  residency) pair and compares with `ToolLevels.ResidencyAllowed` (b).
- Small ones: `SourceSettingsTests.cs:110-113` into the Theory at `:26-40` (the `piiMode:block` case is at both `:38`
  and `:151`); `WorkerOptionsTests.cs:47` into `An_unknown_class_fails`; `UrlCanonicalizerTests.cs:143` into the
  canonicalize Theory (a). `OpenWebUiUserJwtTests.cs:64` (11 cases in one Fact) becomes a `MemberData` Theory so each
  refusal reports on its own (b).

### 6. Delete tests that repeat another at a different level

- `tests/Kalla.Worker.Tests/Engine/HnswIndexHealthTests.cs`: the service-level `:87` and `:108` repeat the command
  tests `:372` and `:397`, and `:63` mostly overlaps the healthy case. Move the file-node and `indisvalid` asserts into
  the command tests and delete the three (b; each seeds 30 documents and runs a REINDEX).
- `tests/Kalla.Worker.Tests/Processing/EmbedStageTests.cs:163` is covered by `:133` and `:152`; `:308` and `:333`
  become one Theory on `requestsDimensions` (a).
- `tests/Kalla.Worker.Tests/Connectors/UploadTests.cs`: the plain/damaged half repeats
  `UploadEngineTests.An_internal_upload_stored_plain_or_with_a_damaged_segment_fails_…`, which asserts more (a).
- `UrlCanonicalizerTests.cs:171` recomputes SHA-256; `WorkerOptionsTests.cs:17` restates the default constants and
  becomes `Validate(new WorkerOptions()).Succeeded` (a). `:182` pins .NET's `Uri` behaviour for to-verify #27 and
  stays.
- `tests/Kalla.Api.Tests/FakeGatewayTests.cs:136` checks by hand what `FakeGatewayContractTests.cs:94` checks against
  the schema; delete it if the schema check covers the enum values (b).
- `tests/e2e/specs/setup.spec.ts:73,156,165` repeat `src/admin-ui/src/setup/SetupWizard.spec.ts:80,390,236`. The e2e
  keeps only what needs a browser and the identity provider: redirect, reload and resume, secrets (b).
- The `/health/live` and `/version` rows of the three `HealthEndpointTests.cs` repeat ServiceDefaults' own checks and
  the deploy smoke scripts (a, b).

### 7. Share expensive fixtures

- **Worker fake gateway.** 34 classes declare `IClassFixture<FakeGatewayFactory>` and each boots a host. Use
  `[assembly: AssemblyFixture(typeof(FakeGatewayFactory))]` (xUnit v3) and drop the interface. `TestGatewayKeys.Served`
  filters by run id, so sharing is safe; `EvalGatewayFactory` stays one per class, because its chat scripts cycle
  (`Evaluation/EvalSetTestKit.cs:42`) (a).
- **Integration Postgres.** About 19 classes start their own container (`new RagDatabase()` in Settings ×2,
  AssistantTemplate ×2, AssistantTestRetention, InvalidRebuildIndex, DevDatabaseSettings, CrawlClaims, PolicySnapshot,
  SkillsAndTools; raw containers in TestPostgresSmoke and DevMigration; extra fixtures in DemoSeeder, OpenWebUi,
  AdminConsole). Add `FreshDatabaseAsync()` to the shared fixture: a template database made once, then
  `CREATE DATABASE … TEMPLATE` per test (`ragdb` itself can't be the template while it has connections).
  `ServiceAdmissionTests` keeps its own container, because roles are cluster-wide. `TestPostgresSmokeTests` becomes one
  assertion in `SchemaTests` (b).
- **Hosts.** `tests/Kalla.Worker.Tests/HealthEndpointTests.cs:24` boots a worker per row: one Fact checks all three
  paths (a). The 24 `IClassFixture<AdminHost>` could share one host per collection through `AdminDatabaseFixture`,
  if host caches such as the settings snapshot don't leak between classes (b, optional).

### 8. A base class for the database and engine tests

**Now.** 44 files in `tests/Kalla.Worker.Tests` repeat the blobs directory, `InitializeAsync() =>
database.ResetAsync()`, a `DisposeAsync` that deletes it, and `Ct` (e.g. `Engine/ChunkDateEngineTests.cs:21-31`).

**Change.** `abstract class EngineTest(RagDatabaseFixture db, FakeGatewayFactory gw) : IAsyncLifetime` owns them;
xUnit picks up fixture interfaces from the base class. Each class keeps its `[Collection]`, which spreads the classes
over the four database groups (a).

### 9. One copy of each fake

- `FixedBuild` is copied 7 times in `tests/Kalla.Worker.Tests` and `RecordingConverter` 3 times, identically.
- `ProfileReader` (`SiteProfileCanonicalRulesTests.cs:98`) is `InMemorySiteProfiles` (`CrawlTestKit.cs:440`);
  `NoEmbeddingProfiles` (`UploadEngineTests.cs:433`) is `new InMemoryProfiles()`; `FastCrawlPolicy` and
  `PresetCrawlPolicy` are `FixedCrawlPolicy` (`CrawlTestKit.cs:427`).
- `FakeGatewayFactory` exists in `tests/Kalla.Api.Tests/FakeGatewayFactory.cs` and
  `tests/Kalla.Worker.Tests/Processing/ProcessingTestKit.cs:450`; AdminApi has 22 inline
  `new WebApplicationFactory<FakeGatewayProgram>()`, 13 `AdminKey` constants and about 8 `Admin(gateway)` builders.
  One `FakeGateway.Create(configure)` and one `AdminWith(gateway, configureClients)` in `Kalla.TestKit`.
- Three gateway call recorders (`TestKit/RecordingHandler`, `GatewayCallRecorder` at `ProcessingTestKit.cs:97`,
  `CallRecorder` at `EvalSetTestKit.cs:111`): the last two become projections over `RecordedRequest`.
- 29 private `HttpMessageHandler`s while `TestKit.StubHandler` has one user; clear cases:
  `GatewayChatClientTests.cs:24,103,182`, `ActingAsKeyTests.cs:254`, `KnowledgeServiceTests.cs:824,1038,1068`,
  `FeedbackImporterTests.cs:46,238`, `IntegrationReadbackTests.cs:73`, `SetupEndpointsTests.cs:324`.
- The `ChatApiTests` partials: `LongGateway`, `FollowUpGateway` and `EscalationGateway` are one "record, then fault a
  step" handler, and `LongHost`, `FollowUpHost` and `EscalationHost` one host builder.
- Ten hand-written `MeterListener` blocks become `MetricCollector<T>` from
  `Microsoft.Extensions.Diagnostics.Testing` (a new pin in `Directory.Packages.props`).

Owners: a for the Worker kits, b for `Kalla.TestKit`, Api and AdminApi.

### 10. Admin UI setup boilerplate

- `setActivePinia(createPinia())` is in 51 specs (120 calls): one `beforeEach` in `src/admin-ui/src/test/setup.ts`.
- `auth.user = bffUser({ roles }); auth.status = 'authenticated'` is in 21 files (49 times): a `signedInAs(...roles)`
  helper in `src/test/helpers.ts`.
- `src/admin-ui/src/utils/messages.spec.ts`: the unknown-code fallback tests (worker, embedding, setup) become one
  `it.each`; `WORKER_CODES` is a hand-kept copy of `JOB_MESSAGES`'s keys with no contract behind it, so delete it or
  export the worker codes as a contract, as `contracts/admin/v1/error-codes.json` does for the API.

`platform/` specs are stream a's; the rest is b's.

## Housekeeping found on the way

- `NSubstitute` is pinned in `Directory.Packages.props` and used by no test: remove it.
- `tests/Ume.Rag.*` and `src/Ume.Rag.*` hold only untracked `bin/` and `obj/` (about 485 MB) left from the rename:
  delete them by path locally (not `git clean -X`, which removes every ignored file).
- `tests/Kalla.AdminApi.Tests/GatewayClientTests.cs` tests the model sync, not the client that
  `tests/Kalla.Api.Tests/GatewayClientTests.cs` tests: rename it `GatewayModelSyncTests`.

## Left as they are

- The three `SqlSchemaContractTests.cs` cover different assemblies, each with its own `sql-shapes.json`.
- `CrawlTestKit`, `ProcessingTestKit` and `EngineTestKit` barely overlap.
- The Domain, Pipelines and Retrieval unit tests are already table-driven.
- `ListLogger` and `CapturingLoggerProvider`: `FakeLogger` would save about 100 lines across about 50 files.
- Deliberately layered pairs: `DispatcherTests` and `ReaperTests`; `JobQueueTests`, `IdleDispatchTests` and
  `JobWakeUpsTests`.

## Order

#2, #3 and #4 first: deletions the rules already allow, one small PR each. Then #1, #5 and #6. Then #7–#10, which
touch many files and are best done when the streams' queues are quiet in `tests/`.
