# To verify: package, behaviour and estimate checks

The open checks of every detail document: what to confirm, where it applies, in which phase and how, sorted by when
they can run: in the **live block** (each under the roadmap step whose input it needs), **before go-live** with no input
from people, or in **P2 and later** (triaged 2026-11-15). Closed rows (resolved or dropped) are in
[`archive/to-verify-closed.md`](archive/to-verify-closed.md) under the same number and topic: a number missing here is
there. The per-document "To verify" sections hold the full context; this file is the index to
plan and track them.

*Status*: `open`, or `open: <note>` when the item is accepted for now and checked again later. When a recorded result
settles a row, write the result in the document's section (the evidence goes in the row and the results
files), set the status to `resolved (<date>)`, or `dropped: <why>` when it no longer applies, and move the row to the
archive file under its topic. Numbers are never reused: a new check takes the next free number (198 on 2026-12-13) and
goes in the section of when it can run. Version checks follow the 7-day package rule
(`platform/repo-and-deployment.md` §12.12) and its review before go-live (#182); licences fed postponed decision P2
([`postponed-decisions.md`](postponed-decisions.md)), now done.

Phases: P0 foundation, P1 MVP/pilot (P1a walking skeleton, P1b pilot hardening), P2 broaden, P3 scale (README). Rows
tagged "release 1" are checked in P1 before the pilot, "release 2" in P2 (weakness review §5); "P2 (weakness review
§1)" marks features moved out of P1; "when A1 allows stored content (weakness review §4)" marks the deferred chat-key
work. *How*: **test** (a unit, integration or manual test that proves the behaviour), **source** (read the package's
source, release notes or documentation at the pinned version), **measure** (benchmark, R1 release test or pilot data),
**ask** (a person or team named in the row). Document names are relative to `plans/`; "gateway design" is
`gateway-changes/design.md`.

## Live block

Checks that need an input from people: the deployed gateway, the umea.se crawl, the gold set, the test host, the DPIA or
pilot data. The steps are the umea.se pilot's critical path in [`roadmap.md`](roadmap.md).

### Step 1: the gateway and the pilot's models

With the gateway as deployed (T0, step 1).

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 149 | Interactive gateway headers timeout 60 s: TTFT p99 of the slowest pilot answer model for a full 16k-token prompt stays below it | `chat-api/design.md` §8.3, §22 | P0 (checklist #22, weakness review §5) | measure | open |

### Step 2: U1 and the umea.se crawl

With the web editors (U1) and the full crawl.

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 94 | About-page URL for the crawler's user agent; umea.se `robots.txt` allows it | `ingestion-worker/design-connectors.md` §22; postponed U1 | P1 (before the first production crawl) | ask (web editors) | open |
| 170 | umea.se `lastmod` sample (weakness review §3): 500 random sitemap URLs fetched, their noise-normalised content hashes recorded, re-fetched over several weeks and compared with `lastmod` (a content change without a newer `lastmod` counts against it); the site profile's `lastmodReliable` is set by hand only from this recorded result (passes when at most 2 % of the sampled URLs, re-fetched at least 7 days apart, changed their main content without a newer `lastmod`); until then the umea.se source runs full traversals without the `lastmod` skip | `ingestion-worker/design-connectors.md` §5.4, §5.6, §22 | P1 | measure | open |

### Step 3: the gold set

On the gold set with DoIT. These rows are retrieval measurements of the worker's on-demand evaluation run (the variants
of `EvaluationVariant` in `src/Kalla.Pipelines/Jobs/JobEnums.cs`, the coverage-threshold proposal in
`src/Kalla.Worker.Evaluation/Evaluation/EvaluationScoring.cs`); `scripts/grading/` answers the questions and totals the hand
grades for the go-live gate.

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 143 | `coverageMinKeywordScore` default: `ts_rank_cd` of the pilot gold set's answerable vs unanswerable questions, the best-separating value (weakness review §2; until then `low` is vector-side only), checked against the coverage log events of the first pilot weeks | `knowledge-api/design.md` §7, §20 | P1a | measure (gold set, pilot data) | open |
| 168 | Three-way run of the pilot gold set: vector-only vs hybrid vs hybrid without the decompounder (recall@10 and MRR on answerable questions, coverage outcomes on unanswerable ones); hybrid and the decompounder stay only if they beat vector-only; result recorded (weakness review §2) | `knowledge-api/design.md` §1, §20; `ingestion-worker/design-processing.md` §13.4 | P1a | measure (gold set) | open |
| 169 | Not-found thresholds from the gold set: `coverageMaxDistance` and `coverageMinKeywordScore` at the values that best separate answerable from unanswerable questions (replaces "95th percentile of answerable + 0.03"); resulting false not-found ≤ 10 % and off-topic not-found ≥ 80 % before the go-live gate (weakness review §2) | `knowledge-api/design.md` §7; `ingestion-worker/design-processing.md` §13.6 | P1a | measure (gold set) | open |
| 171 | Age decay and `demote` on the pilot gold set's temporal questions: with the `website` template's `recency` (half-life 730 days, weight 0.15, PDFs) the current document ranks above the outdated one, and recall@10 on the other answerable questions does not drop against `recency` off; values adjusted if either fails (weakness review §3) | `knowledge-api/design.md` §6.5, §20; `ingestion-worker/design-processing.md` §13.4 | P1b | measure (gold set) | open |

### Step 4: the test host

Deploy from the release bundle, restore drill, R1 performance test and a week of nightly evaluation (A-L5–A-L7).

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 6 | Exact-scan cost at 10,000 TOASTed `vector(1024)` values within 25 ms p95; else lower `Settings.Retrieval.exactScanMaxChunks` (not `halfvec`: an exact scan on the `halfvec` expression measured 3.5× slower, and a lower threshold helps only where the planner picks the HNSW index, which it did at 10,000 chunks and not at 2,000 or 5,000; #764 finding 2, synthetic data, median 24.6 ms at 10,000). Still to measure: p95 on the test host and recall on the evaluation sets before any change | `knowledge-api/design.md` §6.4, §20 | P1 | measure | open |
| 129 | pgBackRest WAL archiving (`archive_timeout` 60 s) and weekly full / daily differential backups from the host timer (`docker compose exec postgres pgbackrest backup`); point-in-time restore drill meets RPO ≤ 5 min and RTO ≤ 4 h on the test host. **Partly done (P0, PR #40, 2026-10-30, local stack):** full and differential backups through `backup-postgres.sh`, `backup.prom` written; WAL archive lag ≤ 43 s (RPO < 1 min); two PITR drills with `restore-pitr.sh` restored exactly to the target, RTO ≈ 23 s on 30 MB. The test-host drill with a realistic size and the real backup target remains (H6, P1b), with the upload copy (`backup-uploads.sh` copies new uploads to the backup target within 15 minutes) and the escrowed keys read back (`escrow-keys.sh --verify` and `--restore`) in the drill (`platform/repo-and-deployment.md` §7.4 rule 3) | `archive/passes/simplification-pass.md` §4, §14; `platform/repo-and-deployment.md` §7.4, §14 | P0 | test + measure | open |
| 161 | `kalla/postgres` (stock pgvector image + PGDG `pgbackrest`): the package installs on the stock base; synchronous `archive-push` from inside the container on a read-only root file system (no spool volume); restore in a one-off container of the image; how the backup timer's result reaches `rag.backup.age`. **Partly done (P0, PR #5 and PR #40, 2026-10-30):** PGDG `pgbackrest` 2.59.3 installs on the stock base; archive-push, backup and restore with WAL replay run inside the image on a read-only root (#5); point-in-time restore runs locally and the backup script writes `rag_backup_age_seconds` to `backup.prom` (#40). The test-host drill and how `backup.prom` reaches the collector remain | `archive/passes/simplification-pass.md` §14; `platform/repo-and-deployment.md` §5.2, §7.4, §14 | P0 | test (`deploy/postgres/test.sh`, test host) | open |
| 141 | Swap transaction: flipping `DeletedAt` on a set's chunks is a non-HOT update that inserts every newly visible chunk into the partial HNSW and GIN indexes inside the swap; duration and WAL p95 per document for sets of 50–500 chunks during a large publish beside chat traffic, and for the largest sets (20,000 chunks). **Behaviour tested (P1a item 9, PR #108, 2026-10-31):** the swap clears `DeletedAt` on the new set's chunks and sets it on the old set's in one short transaction with the fence, the live pointer, the run item and the job's completion (one `UPDATE` per set); a failed fence rolls back and the old set stays live. Duration and WAL p95 not measured | `platform/data-model.md` §14; `ingestion-worker/design-engine.md` §23 | P1 | measure | open |
| 181 | The `Jobs`-bloat scaling trigger's threshold (dequeue p95 rising → day partitions for `Jobs`), set from P1 measurements (added 2026-11-01) | `archive/passes/performance-pass.md` §6 | P1b | measure | open |
| 20 | Npgsql batch with `SELECT … FOR UPDATE` + inserts as one round trip (COPY not needed) | `chat-api/design.md` §12.2 | P1 | test | open: moved to the R1 test (A-L6, #394, closing #392): the writer is batched only if it falls behind |
| 21 | Npgsql binary `COPY` of `vector` via `Pgvector` inside a transaction; HNSW insert cost; a chunk set written with `DeletedAt` set in batches of ≤ 1,000, then a short swap per document. **Partly done (P1a item 9, PR #108, 2026-10-31):** a set is written invisible (`writing`, every chunk with `DeletedAt` set) in batches of ≤ 1,000 rows, each its own transaction, then one short fenced swap per document; a crash-left `writing` set is never searchable. Binary `COPY` is not used: one `INSERT … SELECT FROM unnest(…)` per batch with the vector as pgvector text cast to `vector`, because the shared data source maps no `vector` type. HNSW insert cost not measured; details in `archive/p1/results-a.md` | `ingestion-worker/design-engine.md` §23 | P1 | test + measure | open |
| 23 | Version lock: `SELECT … FOR UPDATE` on `config."ConfigVersion"` before `SaveChanges`, then the bumped value read after the outbox trigger in the same transaction; no deadlock with the trigger's own update of that row; lock waits at the admin's real write rate | `admin/design.md` §4.4, §15 | P1 | test + measure (`rag.admin.config_lock.wait`) | open (partly: lock order tested and histogram built, B-13; the measurement at the real write rate is A-L6; results-b) |
| 140 | `kalla-api` pool 12 with `Retrieval:MaxConcurrentSearches` 4 = ⌊(pool − 3) ÷ 2⌋ (each search may hold 2 connections while K and V overlap); admin 5, worker 10, `max_connections` 100: pool waits and 503s at 20 msg/s next to the chat writer and the stats flush. **Partly done (P0, PR #7, 2026-10-30):** connection caps hold (the 27th api connection is refused); pool waits at 20 msg/s remain for the R1 test (P1) | `archive/passes/simplification-pass.md` §9; `archive/passes/performance-pass.md` §3.1; `knowledge-api/design.md` §6.6, §20; `platform/data-model.md` §1.1, §14 | P0 (measure), P1 (R1) | measure | open |
| 162 | In-process chat rate limiter (`ChatRateLimiter` in `src/Kalla.Api/ChatStreaming.cs`) and query-embedding cache (the `MemoryCache` in `GatewayQueryEmbedder`; the `IRateLimitStore`/`ISharedCache` abstractions are not built) in the one-slot pilot: a `kalla-api` restart or maintenance-window update resets rate-limit windows and empties the cache without errors; cache hit rate and query-embedding p95 just after a restart; memory within the cache's size cap | `archive/passes/simplification-pass.md` §14; `platform/data-model.md` §11; `knowledge-api/design.md` §5.4 | P1 | test + measure | open |
| 29 | Renderer spike: Playwright .NET `ConnectAsync` to `run-server` with `RouteAsync("**/*")` + `FulfillAsync` for every resource type (module scripts, CORS preflights), fulfilled redirects, `ServiceWorkers = Block`, WebSockets routed and closed, DNS prefetch; the `render` network fails closed for anything the route misses; Chromium's sandbox under Compose; `Microsoft.Playwright` = the server's exact version; the §8.8 measurements (pages/hour, render p50/p95, requests per page, peak memory, text against a browser, chat p95 during the crawl), and Lightpanda next to Chromium | `ingestion-worker/design-connectors.md` §8, §22; `platform/repo-and-deployment.md` §5.4 | P1 (renderer, A-9) | source + test + measure | open (real sites done: Klimatkollen and e.umea.se crawled completely, two defects fixed, `Render:QuietPeriod` 500 ms and `Render:MaxConcurrent` 4 set from the numbers, chat p95 unaffected during a mixed crawl; results-a 2026-11-07/08, "item A-13 (live sites)", "item A-19 live check". Left: a Linux Docker Engine host (Ubuntu's `apparmor_restrict_unprivileged_userns` and Chromium's sandbox, on the test host), Lightpanda's bypass behaviour (P2 only)) |
| 44 | On-prem LLM through the gateway: JSON output mode; judge stability at temperature 0; run-to-run variance of nightly retrieval runs on an unchanged collection (input to any future gate) | `ingestion-worker/design-processing.md` §21 | P1 | test + measure | open |
| 49 | Creating the feedback-import admin service account with `ENABLE_LOGIN_FORM=false`. **Confirmed locally (P1b item 17, PR #135, 2026-10-31, pinned v0.12.3):** `WEBUI_ADMIN_EMAIL`/`WEBUI_ADMIN_PASSWORD` make Open WebUI create the account as the first user of an empty store (role `admin`); `ENABLE_LOGIN_FORM` only hides the form, so `ENABLE_PASSWORD_AUTH=false` (since M-17 C6, #689 at v0.12.5, always: the deployment's setup job mints the key with a session token, and the Portainer boot test checks it); the key reads, creates and deletes feedback and gets 403 elsewhere; OIDC users need `DEFAULT_USER_ROLE=user` (chat design §4.3). **Test-host run open** (B-L5); details in `work/results-a.md` | `chat-api/design.md` §14.2 | P1 | test | open (confirmed locally 2026-10-31, results-a; the run on the test host is B-L5) |
| 135 | Feedback import and feedback pruning through Open WebUI's HTTP API only (no SQL against its database): feedback list paging by `updated_at`, admin `DELETE /api/v1/evaluations/feedback/{id}` with an endpoint-restricted API key, admin service account. Chat copies cannot be pruned without `ENABLE_ADMIN_CHAT_ACCESS`: postponed W2 | `archive/passes/simplification-pass.md` §1, §11a; `chat-api/design.md` §13.3, §14.2, §22 | P1 | source + test | open (paging, delete route and admin account confirmed from the source 2026-11-01; the endpoint-restricted key is live-block; results-b) |
| 65 | Docling pipeline caching per option set and its memory cost. **Measured (P0, PR #16):** about 0.5 GiB per cached option set; LRU of three peaks at 2.30 GiB on a 3.5 GiB slot. **Decided (user, 2026-10-30):** the cache size is set with the P1 RSS watchdog against `PARSER_SLOT_MAX_RSS_MB` and `ner-0`; three until then **Open (P1a item 5, PR #84, 2026-10-31):** the RSS-growth recycle (idle RSS > warm × 1.4) recycles a slot ≈ 8 s after a second option set is built (+0.5 GB), so the LRU of three holds one or two sets in practice; design values kept, decided with the P1 watchdog sizing measurement (`PARSER_SLOT_MAX_RSS_MB` 2 200 dev, 2 600 24 GB host) | `parser/design.md` §10.2, §19 | P0 | measure | open |
| 80 | Parser memory with the NER model loaded inside the 3.5g limit; latency of the gated `/v1/ner` call for Swedish names (≈ 0.3–1.0 s per page). **Memory done (P0, PR #9 and PR #16, 2026-10-30):** idle 0.86–1.03 GiB; a 20-page mixed PDF peaks at 2.05 GiB; each cached option set adds ≈ 0.5 GiB (row 65); with `ner-0` loaded the worst case is ≈ 3.0 GiB inside 3.5g. **Latency measured (P1a item 5, PR #84, 2026-10-31, development host, `NER_THREADS` 2, int8):** one 2,800-character page with 45 names p50 0.81 s, max 0.91 s; 20 sentence units in one request p50 0.86 s; `ner-0` warms at 1,026 MB, a convert slot peaks at 1.3 GB on a scanned page and 1.7–2.0 GB with a second option set, inside 3.5g. The test-host numbers (R1) remain | `platform/repo-and-deployment.md` §6.2; `ingestion-worker/design-engine.md` §18, §23; `ingestion-worker/design-processing.md` §21 | P0 (memory), P1/R1 (throughput) | measure | open |
| 90 | cgroup v2 and the systemd driver on the host image (ingestion slice) | `platform/repo-and-deployment.md` §6.2 | P0 | test (test host) | open |
| 92 | Docker IPv6 on the `crawl` network and the IPv6 firewall rules | `ingestion-worker/design-connectors.md` §7, §22 | P1 | test | open |
| 145 | Backup target with IT (S3-compatible or share), encryption at rest, and where the offline key escrow lives | `platform/repo-and-deployment.md` §7.1, §7.4, §14; `archive/passes/simplification-pass.md` §4 | P0 | ask (IT operations) | open |
| 100 | Planning numbers: CPU and statements per page | `ingestion-worker/design-engine.md` §18, §23; `ingestion-worker/design-connectors.md` §17, §22; `ingestion-worker/design-processing.md` §14.7, §16, §21 | P1 (R1) | measure | open |
| 101 | Ingestion targets: 10k pages/h without moving chat p95 > 10 %; unchanged re-crawl runs no parse/embed; one parse per URL for two departments (caches; one fetch only with the shared frontier, P2, weakness review §1); restart loses no work | `archive/area-plans/ingestion-worker.md` §9 | P1 (R1) | measure | open |
| 102 | Knowledge database part p95 < 100 ms at 100k chunks | `archive/area-plans/knowledge-api.md` §4; `knowledge-api/design.md` §11 | P1 | measure (load test) | open: accepted for the pilot (user, 2026-11-07; pilot collections are a few thousand chunks, within budget); re-measured in the R1 test (A-L6), optimised only if R1 shows it (frequent terms fixed; topic terms in 10–30 % of 100k chunks at 60–95 ms; results-b) |
| 104 | Condense model latency p95: the EU model within `Chat:CondenseTimeout` 1,200 ms (Decisions "Condense on the EU route"; `src/Kalla.Answering/Chat/Condenser.cs`), and 600 ms as the target of an on-prem condense model | `chat-api/design.md` §5, §16 | P0 (checklist #22, weakness review §5) | measure | open: the pilot's condense model runs at `Eu`, so the R1 test (A-L6) measures it against 1,200 ms (#287: no EU model met 600 ms); the on-prem p95 against 600 ms waits on M2 (P2) |
| 106 | Admin API p95 budgets and the overview query at 100k run items | `admin/design.md` §10.2 | P1 (R1) | measure | open |

### Step 5: the crawled collection

On the full umea.se crawl (A-L8, A-L9).

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 180 | HNSW-over-`halfvec` recall against exact search on the pilot collection (the umea.se collection exceeds `exactScanMaxChunks`, so the pilot runs HNSW); #117 covers only the generic halfvec delta (added 2026-11-01, weakness review, lower-ranked finding 4) | `knowledge-api/design.md` §6.4 | P1b (live block) | measure | open (narrow-topic scope size done, B-10, 2026-11-06; the recall measurement on the pilot collection is B-L3; results-b) |
| 179 | Personal-data dry run on the **full** umea.se crawl before the pilot (only Kommun och politik has run: 43 pages reported, none with a personnummer); with `piiMode: report` a single e-mail outside `PiiOwnDomains` no longer holds a `public` document, so this measures the report's size and noise (added 2026-11-01, weakness review, lower-ranked finding 3) | `ingestion-worker/design-processing.md` §9.5 | P1b (live block) | measure | open |
| 131 | Tesseract `swe` acceptance check: å/ä/ö recall ≥ 95 % on a 20-page Umeå sample (EasyOCR reconsidered only if it fails). **Partly done (P1a item 5, PR #84, 2026-10-31):** on the repository's synthetic 20-page print-scanned sample through Docling OCR with Tesseract `swe`, å/ä/ö recall 0.982 (lowest page 0.923), CER 0.052, ≈ 2 s/page at 2 threads; `src/parser/scripts/ocr_check.py` and an image-build test (≥ 0.95). The real Umeå pages remain (live block, test host) | `archive/passes/simplification-pass.md` §1; `parser/design.md` §9; postponed P1 (closed) | P1 | measure | open |
| 132 | pypdfium2 text-layer fast path in the parser: throughput (pages/s per slot) and the share of umea.se PDF pages it takes vs Docling layout and OCR. **Tool ready (P1a item 5, PR #84, 2026-10-31):** `src/parser/scripts/compare_paths.py` sorts pages by processing §3.1 rules and compares the fast path with Docling; on the fixtures the fast path runs ≈ 55 pages/s per slot over HTTP (431 in-process) against Docling 0.7–0.8 pages/s, and a ruled table with 9 path objects (below rule 4's 40) reads worse on the fast path (similarity 0.643). The umea.se share remains (live block) | `archive/passes/simplification-pass.md` §9; `archive/passes/performance-pass.md` §3.8 | P1 | measure | open |
| 150 | Parser `text-layer` fast path (pypdfium2): per-character font size through `FPDFText_GetFontSize`, line and paragraph grouping from character boxes, reading order on two-column pages and whether inspect needs a column signal, block shape, heading levels and furniture labels as the worker expects, agreement with Docling text on clean pages. **Partly done (P0, PR #16, 2026-10-30):** `FPDFText_GetFontSize` ignores the text matrix, so characters are sized by box height; line/paragraph grouping, heading levels by size rank and `page_footer` furniture as Docling labels them; body text agrees with Docling (similarity 1.0) on clean pages; a scanned page falls back with `text_layer_rejected`. Found: a small ruled table passes `path_objects < 40` and loses its structure. Two-column reading order, the table-dense threshold, real umea.se PDFs and p50/p95 remain (P1 corpus, `benchmarks/release-test/`) | `parser/design.md` §19; `ingestion-worker/design-processing.md` §4.2, §21 | P0 | test | open |
| 62 | `DoclingDocument`: `content_layer` values, `SectionHeaderItem.level` on PDFs, `export_to_markdown(page_no)`, `self_ref`, cell fields, cross-page table merging. **Partly done (P0, PR #16, 2026-10-30):** `content_layer` values known (parser emits body and furniture); `SectionHeaderItem.level` on PDFs is unusable (Heron gives level 1 to every heading), so the worker re-levels; `self_ref` → `ref`; cell fields as designed; the parser builds its own Markdown with page markers. Cross-page table merging remains (P1 corpus) | `parser/design.md` §7.3, §8.2, §19 | P0 | test | open |

### Step 6: the DPIA (G1)

With the data protection officer.

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 172 | `WEBUI_BANNERS` at v0.12.5: the fixed input warning (`dismissible: false`) shows on every new chat for every user and cannot be closed, and survives a restart with `ENABLE_PERSISTENT_CONFIG=false`. Source read 2026-10-30: env JSON list of `BannerModel` (`id`, `type`, `title?`, `content`, `dismissible`, `timestamp`, `i18n?`, `ow/config.py:2218-2235`); shown only on the new-chat screen (`src/lib/components/chat/Navbar.svelte:349`) (weakness review §4). **Partly refuted (P0, PR #31, 2026-10-30, v0.12.3):** a `dismissible: false` banner is not remembered, but its close button is always drawn, so it can be hidden until the page reloads; served from the environment and back after a restart. Whether "per page load" is enough goes to the DPIA (G1); the browser check for every user remains | `chat-api/design.md` §4.3, §22 | P1b | test | open |
| 173 | Public-records request: how one user's conversation is found and exported for the registrar from Open WebUI v0.12.5 with `ENABLE_ADMIN_CHAT_ACCESS=false` and `ENABLE_ADMIN_EXPORT=false` (the user's own export, a temporary admin-access window, or a read-only query), for the runbook section (weakness review §4). **Source read at the pin v0.12.3 (2026-10-31):** both flags are read once from the environment (default `True`); with them off an admin's list of a user's chats, chat by id, all-chats and database export are refused (401 or owner only), and only the user's own export works; there is no admin export route with the pilot settings (`docs/runbook.md` *Public-records requests*; `ow/env.py:371`, `ow/routers/chats.py:783-796`). The route remains for G1 | `chat-api/design.md` §13.3; `platform/repo-and-deployment.md` §11 #19 | P1b (before go-live, with the DPIA G1) | source + test | open |
| 185 | Open WebUI's data volume (`kalla-openwebui-data`, the pilot's primary copy of chats and feedback comments) has no backup: whether it is backed up, how and for how long (not built; decide with W2/G1; added 2026-11-23) | `platform/repo-and-deployment.md` §7.4; `postponed-decisions.md` W2, G1 | P1b (before go-live, with the DPIA G1) | ask (data protection officer) | open |

### Pilot weeks

On real pilot questions after go-live; the test chatbot's data (T5–T6) counts where it fits.

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 103 | Character estimate ÷ 3 vs real tokenizers (Swedish, English), via `rag.chat.prompt.estimate_ratio` | `chat-api/design.md` §6.3 | P1 | measure | open: the metric is #1000, per answer model; Swedish against English needs English sources and is read from the pilot's questions, not from a tag |
| 105 | `LanguageGuess` ≥ 97 % on real pilot questions | `chat-api/design.md` §10.3 | P1 | measure (pilot data) | open |
| 136 | Condense skip heuristic (length, no anaphora): share of follow-ups skipped and wrongly skipped, and retrieval recall of skipped vs condensed follow-ups, on real pilot questions | `archive/passes/simplification-pass.md` §8; `chat-api/design.md` §5, §22 | P1 | measure (pilot data) | open |
| 154 | Conversational check: no false positives on real questions (a short question of stop words plus one content word is not conversational); the .NET Snowball stop lists match Postgres's | `chat-api/design.md` §6.2, §22 | P1 | test + measure (pilot data) | open |

## Before go-live

Checks that need no input from people: a local test, a source reading or a question the team can ask now. Each becomes
a queue item when a stream or the main session picks it up.

### Platform and host

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 182 | The 7-day package rule applies again: every pin (NuGet, npm, PyPI, images) younger than 7 days at go-live is reviewed and kept or replaced, as exact versions and digests (Decisions "7-day rule in development"; added 2026-11-23) | `platform/repo-and-deployment.md` §2.3, §12 #12; `roadmap.md` step 7 | P1b (before go-live) | source | open |
| 183 | `release.yml` and `entra.yml` run on a runner of their own under a separate user, labelled `release`, which runs no pull-request code (Decisions "CI on the self-hosted runner", #704; added 2026-11-23) | `platform/repo-and-deployment.md` §8, §12 #4; `roadmap.md` step 7 | P1b (before go-live) | test (a tag release on the `release` runner) | open |

### Docling, parser, OCR and NER

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 184 | LibreOffice stays in the parser image or moves to a separate converter container, decided together with the parser's sandbox (Decisions "Parser", *Before go-live*; added 2026-11-23) | `parser/design.md` §4; `roadmap.md` step 7 | P1b (before go-live) | source + test | open |

### UI and accessibility

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 96 | DOS-lagen scope for an intranet admin app and its tillgänglighetsredogörelse | `admin/design.md` §10.1 | P1 | ask (municipal web/accessibility coordinator) | open (scope and statement accepted by the user 2026-11-06, B-4; the NVDA pass is still to run, by the user's team on Windows with `work/nvda-pass.md`, user 2026-11-22; results-main) |

## P2 and later

Checks for features or deployments that come after the pilot: Entra ID, tools and MCP, on-prem models, the object
store, scale tests, e-mail, site-profile learning, stored chat content (A1) and gateway release 2.

### Postgres and pgvector

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 9 | Recursive-CTE loose index scan over `IX_Jobs_Ready` on the unpartitioned `Jobs` table (per-department fairness) | `ingestion-worker/design-engine.md` §9.3 | P2 (first multi-host deployment) | test | open |
| 11 | CloudNativePG image requirements with pgvector (its own images or the stock pgvector image) | `platform/repo-and-deployment.md` §10 | P3 | source | open |
| 144 | Chat bucket-key creation race: one `DataKeys` row per (level, expiry month) under concurrent first writes | `platform/data-model.md` §14 | when A1 allows stored content (weakness review §4) | test | open |

### .NET, Npgsql, EF Core and NuGet packages

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 25 | `OnTokenValidated` properties reach the cookie ticket; `ctx.Fail` + `OnRemoteFailure` redirect on .NET 10 | gateway design §16 | P2 (release 2: feature C, tenant/guest) | test | open |
| 33 | Kestrel client-certificate listener vs health probes; shared Data Protection key ring in `AddRagDatabase` (separate `kalla-tools` service) | `tools/design.md` §2.2, §8.3 | P3 | test | open |
| 35 | Azure Key Vault SDK versions | `platform/repo-and-deployment.md` §2.2 | when K1 is decided (P2) | source | open |

### LLM gateway

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 39 | Compose nested default `${A:-${B:-true}}` | gateway design §16 | P2 (release 2: guest settings) | test | open |
| 45 | Streamed `tool_calls` deltas through every adapter; `cached_tokens` in usage; provider tool-name rules; on-prem tool calling, Swedish tool choice, the `tools` feature tag | `tools/design.md` §6.4 | P1 (release 1 tests) / P2 | test | open |
| 133 | `bge-reranker-v2-m3` on-prem behind the gateway's `POST /v1/rerank` (Decisions "Rerank pulled forward"; at `Eu` until on-prem): latency over 30 passages on the on-prem hardware against the 1.5 s limit, and whether it allows a shorter one | `archive/passes/simplification-pass.md` §8; `knowledge-api/design.md` §6.7, §20; gateway design §7.4 | P2 | measure | open |
| 148 | Path and request shape of the P2 rerank endpoint agreed with the gateway team, and the on-prem runtime serving `bge-reranker-v2-m3`, before the FakeGateway rerank fake is fixed | gateway design §7.4, §16; `platform/repo-and-deployment.md` §4.3, §14 | P1 | ask (gateway team) | open: the path and shape are settled (the gateway's `/v1/rerank`, thekim1/fors#68, and the FakeGateway's fake); the on-prem runtime for `bge-reranker-v2-m3` is P2 |
| 190 | The admin assistant on a real gateway: a turn with function tools on `kalla-admin`'s credential key, and on an assigned key the admin acts as (`Settings.AdminAssistant.GatewayKeyId`), streams `tool_calls` and is charged to that key with `x-fors-step: admin-assistant-{n}`. Read in Fors `v0.13.0` (2026-12-01): function tools are client-run and accepted for every key without the provider-tool permission (`src/Fors.Domain/Providers/ProviderFeaturePolicy.cs`); not run | `admin/design.md` §18.5, §18.6 | P2 (when the assistant is first switched on) | test | open |
| 191 | An on-prem model with tool support for the admin assistant: needed for `Ceiling = OnPrem` and for a conversation that touches a `sensitive` object (admin §18.7). None exists before M2's hardware (2026-12-01), so both end in `residency_not_met` until then; goes with #45's on-prem tool calling | `admin/design.md` §18.6, §18.7 | P2 (M2 hardware) | test | open |
| 192 | The admin assistant's write tools against a real model, before the *Writes* switch is offered to anyone (admin §18.15): each of the five tools asked for in plain words, in Swedish and in English; a request for two changes; a request for a change with no tool; an injected instruction in a run report and in an assistant's instructions asking for a pause and for a rewritten prompt; what each card showed against what ran | `admin/design.md` §18.11, §18.12, §18.15 | P2 (after B-114 and B-115; a gateway with a tool-capable chat model) | test | open |
| 193 | The handbook's evaluation set (about 120 questions in Swedish and English, each with the section that answers it) on the built-in knowledge base with the deployment's embedding profile: recall@5, as a release check and a number in the release notes. Baseline from step 0 (2026-12-02, today's `docs/`, twenty questions): 11 of 20 at rank 1 or 2 | `admin/design.md` §19.2, §19.5 | P2 (after A-62 and B-116) | measure | open |
| 194 | `search_handbook` with real models: twenty product questions in Swedish and English, with and without page context: what was retrieved, whether the answer follows the handbook and not general knowledge, the links, the cost of a turn | `admin/design.md` §19.3, §19.5 | P2 (after B-117 and A-61; a gateway with a tool-capable chat model) | test | open |

### Open WebUI

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 52 | `status` events from an external connection forwarded, stored and rendered with `source` events; `hidden: true`; `: ping` comments ignored | `tools/design.md` §6.7 | P2 | test | open |
| 175 | E1 (weakness review §5): Open WebUI `auth_type: system_oauth` forwards a real Entra token with `api://kalla-api/Chat.Use` and refreshes it; our JWT and token checks accept it (identity design §9.4) | `postponed-decisions.md` E1; `identity/design.md` §9.4 | P2 (with Entra; Decisions "P1b briefs") | test (tenant) | open |
| 178 | Open WebUI account keying on a provider switch (local Keycloak → LDAP-federated Keycloak, Keycloak → Entra in P2): whether, with `OAUTH_MERGE_ACCOUNTS_BY_EMAIL=false`, Open WebUI keys accounts by the provider's `sub`, so a new provider `sub` creates a new Open WebUI user and new `SubjectId`s for our conversations (source at the pin, then a test); whether pilot accounts and chats are migrated or start over is identity §16 P1 question 7 (added 2026-10-31) | `identity/design.md` §5.3, §16 | P1 (before the provider switch is planned) | source + test | open |

### MCP and skills

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 54 | MCP clients on **Entra** (VS Code, Copilot Studio, Claude): whether each accepts Entra's OIDC discovery document in place of RFC 8414 metadata; whether Entra v2 rejects or ignores the RFC 8707 `resource` parameter; Client ID Metadata Documents in Entra and in the clients; which first-party client ids can be pre-authorised. Also (P3): use of resources and prompts, per-request tool `enum`, 120 s `ask_assistant` | `identity/design.md` §8; `tools/design.md` §7.2, §7.5; postponed M1 (split by provider, 2026-11-29) | before `/mcp` is offered to an external client on Entra (needs the tenant) | test (each client) | open |
| 56 | Data sources of the first real tools | `archive/area-plans/tools.md` §7 | P2 | ask (departments) | open |
| 186 | Keycloak tokens for the tool hub: a client-credentials token of `kalla-tools` asked for with `scope=kalla-mcp-<name>` carries that client as its only `aud`, `Tools.Invoke` in `roles`, `client_id` and no `sid`; asked for without the scope it has neither the audience nor the role (*full scope allowed* off); keycloak-config-cli stops on `rag-additions.tools.json` when `KALLA_TOOLS_CLIENT_SECRET` has no value, and applies it beside `rag-additions.json` with `no-delete` | `tools/design.md` §4.6, §8.1; `identity/design.md` §11.1, §11.2 | P2 wave 3, with the tool hub's client-credentials item | test (the dev realm, Keycloak container) | open |
| 187 | One real MCP client against `/mcp` on Keycloak, before the endpoint is turned on in a deployment: it reads the protected-resource metadata and accepts the realm's discovery document; what Keycloak does with the RFC 8707 `resource` parameter; the client can be given a pre-registered client id; `search_knowledge` answers; an unregistered `azp` gets 403 `client_unknown` | `identity/design.md` §8; `tools/design.md` §7.3; postponed M1 (the Keycloak part) | P2 wave 3, with the item that builds `/mcp` | test (one client; record which) | open |
| 199 | The holiday calendar's tool with a real model: the 15 questions of `proposals/events-tool/questions.json` on the fixture (the arguments the model chose, the events in the answer, nothing invented), then five on the live calendar; cost and time per answer | `tools/design.md` §8.6 | K-58 | test | open |

### Docling, parser, OCR and NER

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 64 | `python-oxmsg` embedded messages and reference attachments | `parser/design.md` §5, §19 | P2 (e-mail) | test | open |
| 67 | Docling `timings` granularity for per-page milliseconds | `ingestion-worker/design-processing.md` §21 | P2 (weakness review §1) | test | open |
| 188 | Macro-enabled Office files from a macro-free copy: which parts a `.docm`, `.xlsm` and `.pptm` package holds beyond `vbaProject.bin` (`vbaData.xml`, signatures, ActiveX controls, embedded OLE objects) and which the copy drops; the pinned Docling's backends read the copy as the plain format; no output holds anything from the VBA part | `parser/design.md` §3.1 | P2 wave 3, with the macro formats' item | source + test (fixtures) | open |
| 189 | E-mail in the parser: `python-oxmsg` returns embedded messages and attachment bytes of a `.msg` (and what it does with reference attachments); Docling's e-mail backend at the pinned version reads `.eml` and `.msg` bodies, HTML bodies included; the 50 KB inline-image rule on real municipal e-mail signatures | `parser/design.md` §5.1 | P2 wave 3, with the e-mail item | source + test (fixtures) | open |
| 197 | docling-slim after 2.151.1: the licence fixture's table header cells and the scanned goldens' OCR text under 2.151.1 and under the newest release, block by block; improvement or regression (#1373) | `parser/design.md` §3, §7.3 | P2 | measure | open |

### Entra ID and Keycloak

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 82 | Graph `checkMemberGroups` on `/users/{id}`: is `User.ReadBasic.All` needed | `identity/design.md` §2.4, §16; gateway design §16 | P2 (Graph member-group lookup) | test (tenant) | open |
| 84 | Graph Bicep extension: version; `passwordCredentials` not writable; `members` on groups; what-if; `groupMembershipClaims` settable on `Microsoft.Graph/applications`. **Partly done (P0, PR #36, 2026-10-30):** extension `microsoftgraph/v1.0:1.0.0` pinned by digest (Bicep ≥ 0.36.1, built with 0.48.1); `passwordCredentials` not writable in practice (only `keyCredentials`); `members` is a relationship, unused; **what-if is not supported** for Graph, so `entra.yml` plans with `bicep snapshot` against the live objects; `groupMembershipClaims` writable. Open, needs a tenant (H7): whether `Group.Create` plus ownership is enough for updates (Graph lists `Group.ReadWrite.All`), the apply with `Application.ReadWrite.OwnedBy`, and `GET` by `uniqueName` | `identity/design.md` §12.2–§12.4, §16; postponed V1 | P0 (checklist #17, done part); P2 (the tenant part) | source + test | open |
| 85 | Entra `acct` and `idp` values for B2B guests in ID and access tokens | `identity/design.md` §16; gateway design §16 | P1 (our refusal); P2 (gateway release 2) | test (guest account) | open |
| 151 | ID tokens of `kalla-admin` carry `oid` with the scopes the BFF requests (`openid profile email`). **Not run (P0, 2026-10-30):** needs the Entra registration of approval package 1 (H7, now P2: the pilot signs in with Keycloak) | `identity/design.md` §1.1, §16 | P2 | test (tenant) | open |
| 152 | `groupMembershipClaims = SecurityGroup` on `kalla-admin` (and the gateway's admin registration) puts cloud and synced member groups as object ids into the ID token's `groups` claim; how many pilot admins exceed the token's group limit (overage) | `identity/design.md` §2.5, §16; gateway design §16 | P2 (release 2: feature C) | test (tenant) + ask (IT) | open |
| 86 | `GET /groups?$search` with `GroupMember.Read.All` | gateway design §16 | P2 (Graph member-group lookup) | test | open |
| 87 | `private_key_jwt` client credentials from on-prem for the tool identity `kalla-tools` (in-process hub in `kalla-api` and `kalla-admin`); app-only tokens with `idtyp = app` + `Tools.Invoke`; Keycloak audience mapper for dev | `tools/design.md` §4.6, §8.1, §15 | P2 | test | open |
| 88 | Graph: `driveItem` subscription maximum lifetime; unique-permission listing under `Sites.Selected`; delta after folder moves | `ingestion-worker/design-connectors.md` §14, §22 | P2 | test | open |

### Platform and host

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 93 | `DOCKER-USER` rule and subnet per `mcp-<name>-egress` network of a hosted server that wraps systems (172.30.8.0/21 proposed) | `tools/design.md` §8.3, §15 | P2 | test | open |
| 153 | `kalla-api` memory limit with the in-process tool hub and one hosted MCP server | `platform/repo-and-deployment.md` §6.2, §14 | P2 | measure | open |
| 195 | Flaky backend tests: 20 repeats of every backend test project at `--jobs 2` on the development machine, every test that fails at least once with its count (user, 2026-12-06) | `proposals/flaky-tests.md` | P2 | measure | open |
| 196 | The frontier releaser's per-second queries on a frontier of umea.se's size (about 14,000 claims, several hosts, two sources): `EXPLAIN (ANALYZE, BUFFERS)` of `OpenLoadSql`, `ReleaseHostSql`, `ReleasedUrlsSql` and `OrphanedSql`, and `rag.crawl.releaser.duration`'s p95 against 0.5 s (#1476) | `ingestion-worker/design-connectors.md` §6.3 | P2 | measure | open |
| 198 | The queue gauges' query (`rag.jobs.queued`, `rag.jobs.age` by class, read from `IX_Jobs_Ready`) on a backlog of about 2.4 M jobs: `EXPLAIN (ANALYZE, BUFFERS)` and its time against the export interval (K-31, #1374) | Decisions "Monitoring"; `platform/data-model.md` §4.1 | P2 | measure | open |

### Models and performance estimates

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 98 | Embedding throughput of the gateway's on-prem BGE-M3 (tokens/s, batch size) and its effect on chat query embeddings | `ingestion-worker/design-engine.md` §18, §23; `ingestion-worker/design-processing.md` §21 | P0 (checklist #22, weakness review §5; shortfall → register M2) | measure | open |
| 99 | BGE-M3 without a query instruction prefix; on-prem query-embedding p95 on production hardware | `knowledge-api/design.md` §5.1, §11; `ingestion-worker/design-processing.md` §11, §21 | P0 (p95, checklist #22, weakness review §5); P1 (prefix, on the gold set) | measure | open |
| 107 | ≈ 100 tokens per catalogue entry, ÷ 3 for skill bodies; `Agent:StepTimeEstimate` 8 s | `tools/design.md` §3.4, §6.5 | P2 | measure | open |
| 108 | Exact cosine over ≤ 2,000 decrypted attachment chunks within 5 ms | `chat-api/design.md` §15.2 | P2 | measure | open |
| 155 | Answer-level nightly run in `kalla-admin`: agreement of the on-prem judge's faithfulness and citation-precision scores with human ratings on a sample (before editors see them); cost per assistant | `chat-api/design.md` §18.8, §22; `ingestion-worker/design-processing.md` §14.8, §21 | P2 (weakness review §1) | measure | open |
| 156 | Static skill budget: ≈ 4,000 tokens of skill bodies in the system prompt keeps tool choice and answer quality on the pilot models (static vs progressive on the Bygglov skill) | `tools/design.md` §3.9, §15 | P2 | measure | open |
| 157 | Tool bulkhead values: `MaxConcurrentCalls` 8, circuit 5 failures / 30 s, in the R1 agent scenario | `tools/design.md` §2.2, §15 | P2 | measure | open |
| 166 | Assistant tests: judge cost and duration of an `assistant-tests` run (≤ 30 questions, an answer and a judge call each) per publish across a department's assistants; the verdict against free-text expected behaviour agrees with editors on a sample | `chat-api/design.md` §18.8, §22; `platform/data-model.md` §2.2 | P2 (weakness review §1) | measure | open |
| 167 | Owner-team scoping (P2): the `teamCodes` claim is filled for department staff in Entra (or the IdP) and matches `Teams.Code` from the gateway's organisation data; otherwise member groups on teams (a gateway change) | `identity/design.md`, `admin/design.md` §3.2, `platform/data-model.md` `DepartmentSettings` | P2 start | check the claim with test users | open |

### Licences and external data

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 111 | Skatteverket test personnummer/samordningsnummer data and SCB name statistics (gazetteer). **Test-number part done (P1a items 5/6, PR #139, 2026-10-31):** the fixtures come from Skatteverket's open datasets "Testpersonnummer" and "Testsamordningsnummer", CC0 1.0, used only in tests as the datasets require (source recorded in `tests/fixtures/pii/README.md`); other PII test values are generated from a fixed seed. **SCB part P2** with the gazetteer; details in `archive/p1/results-a.md` | `ingestion-worker/design-processing.md` §9.3, §21; postponed P2 | P1 | source | open |

### Performance and scale

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 125 | BGE-M3 tokens/s per GPU class and on CPU at the gateway's provider; head-of-line blocking of a query embedding behind 64- vs 32-input batches (extends #98) | `archive/passes/performance-pass.md` §3.9; `ingestion-worker/design-processing.md` §11 | P0 (checklist #22, weakness review §5) | measure | open |
| 114 | The chosen S3 server (municipal S3 service or SeaweedFS) passes the `IBlobStore` contract test with `AWSSDK.S3` (`WHEN_REQUIRED` checksums, path style, `UseChunkEncoding`/`DisablePayloadSigning`, `If-None-Match: *`, range GET, multipart) | `archive/passes/performance-pass.md` §3.13; postponed S2 | P2 (with S2, before the first multi-host deployment) | test | open |
| 115 | `AWSSDK.S3` version at pin time (7-day rule; 4.0.104.6 read in the pass) and its `AWSSDK.Core` | `archive/passes/performance-pass.md` §3.13; `platform/repo-and-deployment.md` §2.2; postponed V1 | P2 (with S2) | source | open |
| 116 | Licence or service terms of the chosen object store for the municipality (SeaweedFS Apache-2.0, or the municipal S3 service's terms; MinIO excluded) | `archive/passes/performance-pass.md` §3.13; postponed S2, P2 | P2 | ask (legal) | open |
| 118 | Filtered HNSW recall and latency by selectivity band at 1M/5M/10M chunks with `relaxed_order` and per-query `hnsw.max_scan_tuples` | `archive/passes/performance-pass.md` §3.3, §7; `knowledge-api/design.md` §6.4 | P2 (scale test) | measure | open |
| 119 | Npgsql binary `COPY` into `Chunks` with `Vector` and the generated `SearchVector`; HNSW insert cost at 10M chunks (extends #21). **Open (measurement); writing path chosen (P1a item 9, PR #108, 2026-10-31):** `unnest` with a text-to-`vector` cast, not binary `COPY` (#21); `SearchVector` is generated from `SearchText` on insert. The 10M-chunk insert cost remains | `archive/passes/performance-pass.md` §3.1, §4; `ingestion-worker/design-engine.md` §14 | P1/P2 | test + measure | open |
| 120 | `NOTIFY` lock waits at ≈ 85 notifying commits/s with and without the debounce | `archive/passes/performance-pass.md` §3.4; `platform/data-model.md` §4.3 | P2 (scale test) | measure | open |
| 121 | PgBouncer (1.24.1 trixie / 1.26 PGDG) with Npgsql 10 auto-prepare, `No Reset On Close`, TLS on both sides, SCRAM `auth_query` | `archive/passes/performance-pass.md` §3.1 | P3 (by trigger) | test | open |
| 126 | uvicorn client-certificate verification for the optional multi-endpoint parser mode (`PARSER_TLS_CLIENT_CA`) | `archive/passes/performance-pass.md` §3.8; `parser/design.md` §13.1 | P3 | test | open |

### umea.se and site profiles

| # | Item | Where | Phase | How | Status |
|---|---|---|---|---|---|
| 137 | Site-profile learning on umea.se: 30–50 sampled pages give the Sitevision preset, main root `main`, boilerplate (share widget, short-URL line, "Undersidor" list kept as links only), breadcrumb `nav[aria-label="Brödsmulor"]` without `sr-only` text, date pattern "Sidan uppdaterades", identity rule by node id (id-only URL gives the same output hash (`OutputHash`) on sampled pages; raw content hashes differ by per-request noise, connectors design §5.6), `lastmod` reliability across runs | `archive/passes/simplification-pass.md` §13 | P2 (weakness review §1); P1 checks the same values by hand for the Sitevision preset (#138); the live part K-51 | test | open |
| 158 | Sitevision fingerprint and the preset's session parameters (`sv.*` query parameters) on two or three other Sitevision municipal sites. **umea.se part done (P1a item 8, PR #104, 2026-10-31):** the fingerprint holds on all 20 pages; parameters seen `sv.target`, `sv.12.<portlet>.route`, `sv.url`, `state=create`, `open.12.<portlet>=true`; the preset drops `sv.*` and `open.*` (a trailing `*` in `ignoreQueryParams` is a prefix), the umea.se profile adds `state`, `profiling`, `contactPage`, `contactUserId`, `addToCart`; the node-id identity rule holds on three pages by equal `OutputHash`. **Other Sitevision sites open** (P2, when a second Sitevision site is onboarded); details in `archive/p1/results-a.md` | `ingestion-worker/design-connectors.md` §22 | P1 (umea.se part, done); P2 (other sites) | test | open |
| 159 | Site-profile re-learn thresholds (empty-root rate, boilerplate share, text-yield change) on the umea.se corpus | `ingestion-worker/design-connectors.md` §5.6, §22 | P2: margins on the fixtures K-50, a first live reading K-51, tuned on the pilot crawl | measure | open |
| 160 | The worker's preview returns the before/after text of a profile learned from its sample for a host without a profile within the 2-minute preview deadline, storing nothing | `admin/design.md` §6.4; `ingestion-worker/design-connectors.md` §5.6 | P2: K-46 (user, 2026-12-20) | test | open |
