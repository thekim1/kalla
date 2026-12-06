- **Embedding concurrency adapts to the gateway** (A-53): the worker's limit on concurrent embedding requests is no
  longer fixed. It starts at `Worker:Concurrency:embed` and never goes above it; it halves when a minute's p95 latency
  of the embedding calls is more than twice the baseline (the lowest per-minute p95 of the last 24 hours, at least
  200 ms), and at once on a `429` or a capacity refusal, never below 1; otherwise it grows by one a minute. The new gauge
  `rag.embed.concurrency_limit` shows the current limit.
