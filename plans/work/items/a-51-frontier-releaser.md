---
id: A-51
status: waiting
order: 140
waits-on: [A-50]
area: connectors
wave: "P2 wave 3: ingestion breadth"
---

# A-51 The frontier releaser (connectors §6.3)

- **Do:** `FrontierReleaser` (`PeriodicTimer` 1 s, one leader by `pg_try_advisory_xact_lock`, no in-memory state the
  next tick needs): per host with `pending` entries whose `NextAllowedAt` is within 2 s, not paused or blocked, release
  `max(0, ⌈rate × 2 s⌉ − released-but-unfinished)` as `fetch` jobs spaced by the host interval, entries with a
  removal-check claim of an open run first (§6.2), then manual runs, then depth, then `ClaimedAt`; the night window
  per run (§6.5); `rag.crawl.releaser.duration`. It replaces §6.0's per-source top-up (`Crawl:FetchBatchPerHost`
  retired: on the retired list and in the upgrade guide if a deployment sets it).
- **Paths:** as A-50, plus `deploy/**` and `docs/**` for a retired key.
- **Done when:** a 10,000-URL fixture crawl never holds more than ⌈rate × 2 s⌉ released fetches per host; the slot
  statement still sends one request per interval with two sources and a preview on the host; removal checks go
  first, then a manual run's URLs; a traversal outside its window releases nothing and shows "waiting for crawl window".
- **Waits on:** A-50.
- **Read:** connectors §6.3–§6.6; engine §9.6.
