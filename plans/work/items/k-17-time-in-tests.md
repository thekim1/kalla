---
id: K-17
status: done
order: 72
waits-on: [K-13]
area: admin
wave: "Flaky tests (user, 2026-12-06)"
---

# K-17 Where time decides: one `now` per window, bounds measured where the code measures them (#1297, #1226) (#1437)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 3. `RedisRateLimitStoreTests.While_Redis_is_down_the_per_instance_limits_apply`
  (`tests/Kalla.Tools.Tests/ExecutionUnitTests.cs`) takes `now` once and passes it to both calls, as the class's other
  tests do. `WritePathTests` (`tests/Kalla.AdminApi.Tests/WritePathTests.cs`): the held lock's bound is taken when the
  rollback is sent, not after it returns; for `A_lock_held_longer_than_5_seconds_is_503_config_busy`, first tell apart
  whether the recorded wait is another write's or starts late (record each write's measurement with its request), then
  assert on the busy write's own measurement. A search of the test projects for assertions that compare two separate
  `UtcNow` / `Stopwatch` readings across a wait goes in the pull request, each one found fixed or listed as an issue.
  Fake clocks (`FakeTimeProvider`) where the code under test already takes a `TimeProvider`; no product change unless
  the measurement itself is wrong (then it is a bug fix, said so).
- **Paths:** `tests/Kalla.Tools.Tests/**`, `tests/Kalla.AdminApi.Tests/**`, other `tests/**` the search finds.
- **Done when:** the cause of the second `WritePathTests` failure is named in the pull request; `WritePathTests` and
  `RedisRateLimitStoreTests` pass 20 of 20 with `--beside Kalla.Worker.Tests`; the rate-limit test passes with a
  fixed `now` one tick before a minute boundary, and fails with two readings (a negative proof); the classes it adds or
  changes pass 10 repeats. If a flake doesn't fail within 40 repeats (with `--beside`), the change still goes in and the pull request says the failure was not reproduced. Closes #1297, #1226.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 3; #1297, #1226; admin design's config write lock (`config_busy`).
