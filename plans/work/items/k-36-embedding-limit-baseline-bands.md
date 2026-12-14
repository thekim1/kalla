---
id: K-36
status: done
order: 700
waits-on: []
area: worker
wave: "Triage proposals (user, 2026-12-13)"
---

# K-36 The adaptive embedding limit compares like with like: a baseline per batch size (#1421) (#1523)

- **Do:** `EmbeddingConcurrency` keeps each minute's call latencies and its 24-hour baseline per band of the call's
  input count (1–8, 9–32, 33–64; engine §18, processing §11; user, 2026-12-13). A minute is slow when a band with calls
  that minute has a p95 above twice its own baseline (the band's lowest per-minute p95 of the last 24 hours, floor
  200 ms). A band with no calls that minute is not compared. A minute with no call in any band grows the limit only when
  nothing is in flight, as today. `RunAsync` takes the call's input count from the
  embed stage (`EmbedStage.cs`, the batch's length). Refusals (429, capacity) halve as before.
- **Paths:** `src/Kalla.Worker.Processing/Processing/Embedding/**`, `tests/Kalla.Worker.Tests/**`.
- **Done when:** with a fake clock, a test shows:
  - one minute of single-input calls near 200 ms followed by an hour of 64-input calls at 450 ms leaves the limit
    rising, which today's rule halves;
  - a 64-input band that doubles its own p95 halves it;
  - the gauge `rag.embed.concurrency_limit` follows.

  The changed classes pass 10 repeats. Closes #1421.
- **Waits on:** nothing.
- **Read:** #1421; engine §18; processing §11; A-53's pull request #1420.
