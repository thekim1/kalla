---
id: K-16
status: done
order: 71
waits-on: [K-13]
area: admin
wave: "Flaky tests (user, 2026-12-06)"
---

# K-16 The admin API's test hosts start no background service unless the test asks (#1398, #1273) (#1435)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 2.
  1. **Find out first** for #1273: when `AssistantTestPanelUsageTests` fails, log whether the turn degraded (its query
     embedding timed out: `GatewayQueryEmbedder`'s 1.5 s attempt, no retry on a timeout) and the run id and step of
     the fake's extra record. For #1398, `HealthEndpointTests` logs the health report's entries when it fails. Repeat
     both until each has failed once with the log (`--repeat 20 --class …` with `--beside Kalla.Worker.Tests`).
  2. **The hosts:** every admin API test factory (`AdminDatabaseFixture.Factory()` in `AdminSessionTests.cs`,
     `SetupHosts.cs`, and the direct `new WebApplicationFactory<Program>()` of `KeycloakSignInTests.cs:87`,
     `RealmAdditionsTests.cs:266`, `OrganisationSyncTests.cs:49`, `GatewayModelSyncTests.cs:46`) goes through one
     helper that removes the hosted services of `AdminServices.cs` (the organisation sync, the gateway model sync, the
     assistant test runner, the skill gate runner, the answer evaluation service, retention, the publish report linker,
     the drift monitor, the handbook sync) and takes a list of the ones a test wants. `SetupStartup` and
     `ShutdownDrain` stay if a request path needs them (setup mode's state; the drain's start-up filter), as do the
     config version monitor and the gateway context reader (the `config` readiness check and the gateway ceiling): the
     pull request says which stay and why. The three hand-written removals (`AdminSessionTests.cs:124`,
     `HandbookTests.cs:66`, `AdminAssistantTests.Handbook.cs:59`) go; every test that relied on a background service
     asks for it.
     `ToolCallAuditWriter` (`ToolsServiceCollectionExtensions.cs:102`, the tool hub's audit queue) stays: tests read the
     audit rows it writes, and it starts no work of its own.
  3. **The two tests:** `HealthEndpointTests.Readiness_answers_ok` asks for the organisation sync and waits for
     readiness with a deadline. `AssistantTestPanelUsageTests` compares the turn's cost with the fake's records of the
     turn's own calls (its run id). If the cause was the timeout: the admin's query embedder is built with
     `new QueryEmbeddingOptions()` (`TestRetrievalEndpoints.cs:66`), which no configuration reaches, and its attempt
     limit runs on real time (`CancelAfter`, `GatewayQueryEmbedder.cs:181`); the admin binds the `Retrieval` section to
     `QueryEmbeddingOptions` as `Kalla.Api` does (`KnowledgeExtensions.cs:63`; a product fix, said so in the pull request
     and in a `changes/` note), the test sets `Retrieval:AttemptTimeout` above what load reaches, and the turn's
     degradation is asserted absent. The doc comment at `GatewayQueryEmbedder.cs:20`, which names a key nothing binds
     (`Retrieval:EmbeddingTimeout`), names `Retrieval:AttemptTimeout`.
- **Paths:** `tests/Kalla.AdminApi.Tests/**`; if the cause was the timeout, `src/Kalla.AdminApi/TestRetrievalEndpoints.cs`,
  `src/Kalla.Answering/GatewayQueryEmbedder.cs` (the doc comment's line) and `changes/`.
- **Done when:** #1273's cause (a background call or the timeout) is named in the pull request with its log line; a test
  checks a default test host's hosted services against the kept list; `HealthEndpointTests` and
  `AssistantTestPanelUsageTests` pass 20 of 20 with `--beside Kalla.Worker.Tests`; the whole `Kalla.AdminApi.Tests`
  passes; the classes it adds or changes pass 10 repeats. If a flake doesn't fail within 40 repeats (with `--beside`), the change still goes in and the pull request says the failure was not reproduced. Closes #1398, #1273.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 2; #1398, #1273; `src/Kalla.AdminApi/AdminServices.cs`; `src/Kalla.Answering/GatewayQueryEmbedder.cs`.
