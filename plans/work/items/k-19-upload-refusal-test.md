---
id: K-19
status: ready
order: 75
waits-on: []
area: admin
wave: "Flaky tests (user, 2026-12-06)"
---

# K-19 The oversized upload on Kestrel asserts the server's refusal, not the client's write (#1323)

- **Do:** `UploadEndpointsTests.On_Kestrel_the_file_request_takes_60_mb_…` (`tests/Kalla.AdminApi.Tests/`) sends the
  oversized body so that the server's 413 can be read (`Expect: 100-continue`, or a write failure caught and the
  response read), or asserts on the server side that the request was refused at the limit (the endpoint's log or
  metric). The 60 MB request that must pass stays as it is. No product change.
- **Paths:** `tests/Kalla.AdminApi.Tests/**`.
- **Done when:** the test passes 20 of 20 with `Kalla.AdminApi.Tests` and `Kalla.Worker.Tests` running beside it; a
  negative proof: with the limit raised above the body, the test fails; the tests it touches pass 10 repeats. Closes
  #1323.
- **Waits on:** nothing.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md) cause 5; #1323; uploads design (the request size
  limit).
