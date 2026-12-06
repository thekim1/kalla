---
id: K-15
status: ready
order: 71
waits-on: []
area: admin
wave: "Flaky tests (user, 2026-12-06)"
---

# K-15 The admin API's test hosts start no background service unless the test asks (#1398, #1273)

- **Do:** the admin API test factories (`AdminDatabaseFixture`'s factories in `tests/Kalla.AdminApi.Tests/AdminSessionTests.cs`,
  `SetupHosts.cs`, and the helpers built on them) remove every `IHostedService` the host registers but the ones the
  host cannot serve without (the config version monitor and the schema admission, if a request needs them; say which in
  the pull request), and take a list of the ones a test wants (`WithBackground<OrganisationSync>()` or the like). The
  three hand-written removals (`AdminSessionTests.cs:126`, `HandbookTests.cs:66`,
  `AdminAssistantTests.Handbook.cs:59`) go. Every test that relied on a background service asks for it.
  `HealthEndpointTests.Readiness_answers_ok` asks for the services whose checks it means (the organisation sync, the
  retrieval warm-up) and waits for readiness with a deadline, reporting the health report's entries when it fails.
  `AssistantTestPanelUsageTests` compares the turn's cost with the fake's records of the turn's own calls (its run
  id), not every record under a panel step.
- **Paths:** `tests/Kalla.AdminApi.Tests/**`.
- **Done when:** a test host without a request lists no background service of `AdminServices.cs` but the kept ones
  (a test checks the registered hosted services); `HealthEndpointTests` and `AssistantTestPanelUsageTests` pass 20 of
  20 with `Kalla.AdminApi.Tests` and `Kalla.Worker.Tests` running beside them (the load of #1398); the whole
  `Kalla.AdminApi.Tests` passes; the tests it touches pass 10 repeats. Closes #1398, #1273.
- **Waits on:** nothing.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 2; #1398, #1273; `src/Kalla.AdminApi/AdminServices.cs`,
  `src/Kalla.Answering/KnowledgeExtensions.cs`, `src/Kalla.Answering/RetrievalWarmup.cs`.
