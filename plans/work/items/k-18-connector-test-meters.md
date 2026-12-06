---
id: K-18
status: ready
order: 74
waits-on: []
area: connectors
wave: "Flaky tests (user, 2026-12-06)"
---

# K-18 A meter factory per connector test, not one static for the process (#1288)

- **Do:** `ConnectorTestKit.Meters` (`tests/Kalla.Worker.Tests/Connectors/ConnectorTestKit.cs:82`) stops being one
  static `IMeterFactory`: `Metrics()`, `Collect<T>()` and `TestSite.Fetch()` take a factory the test owns (a small
  disposable pair of the metrics and their collector, or a factory per test class instance), so no two parallel tests
  record on, or listen to, one meter. First show #1288's failure under repeats (the class with the other connector
  classes, `--repeat 20`); if it does not fail in 20, the change still goes in (the shared state is real) and the pull
  request says the failure was not reproduced.
- **Paths:** `tests/Kalla.Worker.Tests/Connectors/**`, other `tests/Kalla.Worker.Tests/**` callers of
  `ConnectorTestKit.Meters`.
- **Done when:** no static `IMeterFactory` or `Meter` is left in `tests/Kalla.Worker.Tests` (a search in the pull
  request); `FreshnessRulesTests` and the classes that collect metrics pass 20 of 20 with the rest of
  `Kalla.Worker.Tests`; the tests it touches pass 10 repeats. Closes #1288.
- **Waits on:** nothing.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 4; #1288; `Microsoft.Extensions.Diagnostics.Testing`'s
  `MetricCollector` (checked against the package source, not memory).
