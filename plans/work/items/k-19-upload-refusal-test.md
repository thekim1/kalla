---
id: K-19
status: done
order: 74
waits-on: [K-13]
area: admin
wave: "Flaky tests (user, 2026-12-06)"
---

# K-19 The oversized upload on Kestrel reads the server's 413, not a broken pipe (#1323) (#1452)

- **Do:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 5. The test already sends with `Expect: 100-continue`; its client (`KestrelHost.CreateClient()`,
  `tests/Kalla.TestKit/KestrelHost.cs`) keeps `SocketsHttpHandler.Expect100ContinueTimeout` at its default of 1 s, after
  which it sends the body anyway. Either give the test's client a long `Expect100ContinueTimeout` (a parameter of
  `CreateClient`, or a handler of the test's own; a change in `Kalla.TestKit` makes `verify-local.sh` run every
  project, say so in the pull request), or catch the write failure and read the response the server sent. Check first,
  in the runtime's source, that a 413 arriving before the timeout stops the body from being sent. The 50 MB request that
  must pass stays as it is. No product change.
- **Paths:** `tests/Kalla.AdminApi.Tests/UploadEndpointsTests.cs`, `tests/Kalla.TestKit/KestrelHost.cs` if the
  client gets the parameter.
- **Done when:** the test passes 20 of 20 with `--beside Kalla.Worker.Tests`; a negative proof: with the timeout back
  at 1 s and the server's answer delayed past it (a test-only delay), the old failure comes back; the classes it adds or
  changes pass 10 repeats. Closes #1323.
- **Waits on:** K-13 (its commands; not K-14's data).
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 5; #1323; `SocketsHttpHandler.Expect100ContinueTimeout` in the .NET runtime's source.
