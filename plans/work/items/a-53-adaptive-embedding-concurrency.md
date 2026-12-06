---
id: A-53
status: done
order: 150
waits-on: [A-44]
area: worker
wave: "P2 wave 3: ingestion breadth"
---

# A-53 Adaptive embedding concurrency (processing §11, engine §18) (#1420)

- **Do:** the worker tracks the p95 latency of its embedding calls per minute against a baseline (the lowest
  per-minute p95 of the last 24 hours, floor 200 ms); above 2× the baseline, or on a `429` or a capacity refusal, it
  halves `embed` concurrency (min 1), else adds one per minute up to `Worker:Concurrency:embed`; the gauge
  `rag.embed.concurrency_limit`. The fleet-wide cap (`Embedding:GlobalMaxInFlight`, Redis) and the bulk-load share stay
  with the first multi-host deployment.
- **Paths:** `src/Kalla.Worker*/**`, `tests/Kalla.Worker.Tests/**`; the FakeGateway's embedding latency, if it needs a
  mode, through an `area:worker` issue.
- **Done when:** unit tests with a fake clock: latency over 2× the baseline halves the limit, recovery adds one per
  minute, a `429` halves it, it never exceeds the configured value or falls below 1; an integration test against the
  FakeGateway with added embedding latency shows the gauge falling and recovering.
- **Waits on:** A-44.
- **Read:** processing §11; engine §18; performance pass §3.9.
