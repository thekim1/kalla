---
id: A-50
status: done
order: 130
waits-on: [A-44, B-100]
area: connectors
wave: "P2 wave 3: ingestion breadth"
---

# A-50 The shared crawl frontier: claims, one request for every source (connectors §6.1, §6.2) (#1416)

- **Do:** `CrawlFrontier` one row per (level, URL) with the last response's facts, the per-source fields in
  `CrawlClaims` (B-100 added the table). **The re-key migration** (split from B-100): `CrawlFrontier` keyed
  (`Classification`, `UrlHash`), dropping `SourceId`, `RunId`, `Depth`, `Leaf`, `RemovalCheck` and
  `CK_CrawlFrontier_Depth`, with the Domain entity and EF model; development data is re-crawled (no backward
  compatibility). **The worker port** to frontier plus claims: `PostgresCrawlStore.cs` (about 13 statements, plus
  `FrontierColumns` and `ReadRow`), `CrawlSourceRunner.cs` (4), `EngineStore.cs` (3), `Runs.cs` (1),
  `SourceReruns.cs` (2), `UrlListSource.cs` (1), and the admin's EF reads in `RunContinuation.cs` and `RunProgress.cs`.
  `FetchUrl` (#228) is on neither table in the design; where it lives is A-50's call (#1135). Admission by the claims upsert of §6.2 (only claims new to the run come back, so `Admitted` and the
  page limit stay exact); the freshness window (`Settings.Crawl.FreshnessHours`, 12 h; 0 for manual and forced runs)
  serves a claim from the frontier's last response without a request; the `fetch` job writes the raw blob once and
  serves every open run's claim for its URL with that source's scope and depth, with the fact `fetch.shared` on a run
  item served by another run's request; the nav-link claim cache (LRU of 100k per run and instance). **Removal checks
  on the claim** (§6.2, *Removal checks*): `CrawlClaims.Listed` set by `MarkListed` and cleared, with `RemovalCheck`
  set at depth 0, when a complete listing no longer holds the URL; the claims upsert writes `RemovalCheck`; the `fetch`
  job reads the URL's open claims and sends `HEAD` (then `GET` if refused) only when every claim is a removal check,
  else the normal `GET`, answering each removal-check claim from that response (404/410 → that source's document
  `Gone`, 200 → reached); a redirect target from a removal check gets the source's flagged claim; a run's seed counts
  leave out its own flagged claims. The per-source batch top-up of §6.0 stays until A-51.
- **Paths:** `src/Kalla.Worker*/**`, `contracts/jobs/**`, `tests/Kalla.Worker.Tests/**`, `tests/Kalla.ContractTests/**`,
  and for the re-key `src/Kalla.Infrastructure/**`, `src/Kalla.Domain/**`, `src/Kalla.AdminApi/RunContinuation.cs`,
  `src/Kalla.AdminApi/RunProgress.cs`, `tests/Kalla.IntegrationTests/**`, `tests/Kalla.AdminApi.Tests/**`.
- **Done when:** the re-key migration applies on an empty and a seeded database; `CrawlFrontier`'s key is
  (`Classification`, `UrlHash`) and it has no `RemovalCheck`; the adapted tests pass (`ConnectorStoreTests`,
  `EngineCrawlTests`, `FetchUrlEngineTests`, `SourceEndpointsTests`, `IngestionSchemaTests` for the key and the depth
  check, `P1bSchemaPart3Tests` for `CrawlFrontier.RemovalCheck`); two crawl sources on one fixture host traversed in
  one window send one request per page, and the
  second source's run items carry `fetch.shared`; both runs' page counts exact; a URL fetched within 12 hours is served
  without a request, and a manual run fetches it; a URL that left one source's sitemap but is still in the other's is
  fetched once with `GET`, the first source's document `Gone` on a 404 and kept on a 200, and a URL that left both is
  checked with `HEAD`; the seed counts leave out flagged claims; the existing crawl, continue and deletion-guard tests
  pass.
- **Waits on:** A-44; B-100 (`CrawlClaims`, with `Listed` and `RemovalCheck`).
- **Read:** connectors §5.4, §6.0–§6.3 (§6.2 *Removal checks*); data-model §2.2 (`CrawlFrontier`, `CrawlClaims`,
  `CrawlRuns`); performance pass §3.6.
