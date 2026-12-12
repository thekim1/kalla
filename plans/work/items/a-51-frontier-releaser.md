---
id: A-51
status: done
order: 140
waits-on: [A-50]
area: connectors
wave: "P2 wave 3: ingestion breadth"
---

# A-51 The frontier releaser (connectors §6.3) (#1470)

- **Do:** `FrontierReleaser` (`PeriodicTimer` 1 s, one leader by `pg_try_advisory_xact_lock`, no in-memory state the
  next tick needs): per host with `pending` entries whose `NextAllowedAt` is within 2 s, not paused or blocked, release
  `max(0, ⌈rate × 2 s⌉ − released-but-unfinished)` as `fetch` jobs spaced by the host interval, entries with a
  removal-check claim of an open run first (§6.2), then manual runs, then depth, then `ClaimedAt`; the night window
  per run (§6.5); `rag.crawl.releaser.duration`. It replaces §6.0's per-source top-up (`Crawl:FetchBatchPerHost`
  retired: on the retired list and in the upgrade guide if a deployment sets it). **Since A-50** (#1416, its design
  deviations 1 and 2): the releaser releases frontier rows (`CrawlFrontier.State`, the URL's request), and one `fetch`
  job per URL serves every open claim of it, as §6.2 step 4 says; A-50's interim of one job per claim that waits on the
  URL's request lease (`fetch.shared_wait`) goes, and so does `CrawlClaims.State` if nothing but the per-source top-up
  reads it; the finalizer reads it too (`IdleRunsSql` in `Runs.cs`: a run with a claim out of `idle` is not idle), and
  so does the admin's run progress (`RunProgress.cs`), so either they move to another signal or the state stays (say
  which). The order reads the claims (removal check, manual run, `Depth`, `ClaimedAt`). **To settle with one job per
  URL** (or take as a listed design deviation): the run accounting, since `IdleRunsSql` counts a run busy only by jobs
  with its `RunId`, so a run whose claims another run's job serves looks idle while that job runs; the job's identity,
  since §6.2 step 3's `DedupKey` is per source (`fetch:{sourceId}:{urlHash}`, `JobDedupKeys.FetchUrl`) and
  `FetchPayload` carries one `SourceId` and `RunId`; and the night window per run (§6.5) when one URL's open claims
  belong to runs with different windows or triggers.
- **Paths:** as A-50, plus `deploy/**` and `docs/**` for a retired key.
- **Done when:** a 10,000-URL fixture crawl never holds more than ⌈rate × 2 s⌉ released fetches per host; the slot
  statement still sends one request per interval with two sources and a preview on the host; removal checks go
  first, then a manual run's URLs; two sources' open claims of one URL are served by one `fetch` job; a traversal
  outside its window releases nothing and shows "waiting for crawl window".
- **Waits on:** A-50.
- **Read:** connectors §6.3–§6.6; engine §9.6.
