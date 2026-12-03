# Stream A: work queue

Stream A owns the worker, parser, connectors, pipelines, evaluation runs, Compose, CI and scripts
(`.github/stream-ownership.txt`). Rules: [`../../AGENTS.md`](../../AGENTS.md). Context: [`../roadmap.md`](../roadmap.md).

**How to use:** take the first item that is not ticked and not waiting. One PR per item (branch `a/<id>-<slug>`), and
tick it here in that PR (`[x] … (#PR)`). Record `to-verify` rows in [`results-a.md`](results-a.md). If an item is
waiting, take the next one. Live items need the inputs named in *Waits on*; don't start them early.

Finished items move to [`../archive/work/`](../archive/work/) at each release (the main session); find one by its ID.

## Code

## P2 wave 3: ingestion breadth (user, 2026-11-26; #1135; Decisions "P2 starts before go-live")

The roadmap's *P2 Broaden*, wave 3. #511's split comes first, so the later items land in the split libraries: an
item's `src/Kalla.Worker*/**` means the worker host and its libraries (not the stream-b paths the ownership map keeps,
`Processing/Pii/**` and `Engine/HnswIndexHealth.cs`, wherever #511 moves them). A table or column the design names goes
into a migration by stream b (`src/Kalla.Infrastructure/Persistence/**` is b's): the item names the B item that
carries it. Show what a crawl or preview changes on the FakeGateway stack with the demo seed before the PR.

### [ ] A-46 Site-profile re-learning, the guardrail and proposals (connectors §5.6, *Applied automatically*, *Re-learning*)
- **Do:** re-learn when a run report shows a quality drop (empty-root rate, boilerplate share or text yield moved by
  more than a threshold), at most weekly per host (`NextLearnAfter`); the check on the sample: no page loses more than
  10 % of its main-text words, no page ends empty, the boilerplate share does not rise. A passing profile is applied
  with its effects (§5.6 *Effects of a new version*: the `reprocess`, or the `sync` when `excludedTypes`, `identityRule`
  or `ignoreQueryParams` change); a failing one is stored `proposed` with the check result in `Sample`. The commands
  `approve-site-profile` (applies it, same effects) and `reject-site-profile` (`rejected`), with `decidedBy`, in
  `contracts/jobs/`; tune the thresholds on the fixture corpus.
- **Paths:** as A-45.
- **Done when:** a fixture redesign (the umea.se pages with a new root) triggers a re-learn; a lossy one is stored
  `proposed` with the words lost per page, empty pages and the boilerplate share before and after; `approve` applies it
  and enqueues the reprocess per source with live HTML on the host, `reject` leaves the applied version; a passing
  re-learn applies itself; a second trigger inside the week does nothing; to-verify #159 recorded with the thresholds.
- **Waits on:** A-45. B-101 (the admin side) waits on this item's command contracts.
- **Read:** connectors §5.6, §12.3; engine §12.2 (the plan for a new profile version); admin §4.5 (*Site profiles*),
  §4.7; to-verify #159.

### [ ] A-47 Crawled legacy Office and RTF (Decisions "Parser"; postponed Z1)
- **Do:** crawled and URL-list `.doc`, `.xls`, `.ppt` and `.rtf` no longer end `http.format_deferred`: they are
  downloaded and sent to the parser's LibreOffice route as uploads are (parser §4), with the same limits and error
  codes; the detect stage lets them through. `.eml` and `.msg` stay deferred until A-48.
- **Paths:** `src/Kalla.Worker*/**`, `src/parser/**` and `contracts/parser/**` only if the parser refuses them by
  origin, `tests/Kalla.Worker.Tests/**`, `tests/fixtures/**`.
- **Done when:** a crawl of a fixture host serving one file of each type indexes all four with their converted text and
  the legacy media type; an `.eml` still ends `http.format_deferred`; the parser's legacy tests unchanged.
- **Waits on:** A-44.
- **Read:** Decisions "Parser"; parser §3, §4; connectors §9.2; postponed Z1.

### [ ] A-49 Macro-enabled Office files read as text (parser §3.1; Z1 decided 2026-11-29)
- **Do:** `.docm`, `.xlsm` and `.pptm`, uploaded and crawled, go the way of `.docx`, `.xlsx` and `.pptx`: the parser
  writes a **macro-free copy** into the job directory (the package without `vbaProject.bin`, `vbaData.xml`, their
  signature parts and the relationships that name them, the main part's content type set to the plain format's), under
  the OOXML zip limits of §11, and converts the copy; nothing reads, decompiles or runs the removed parts. The result
  keeps `input.format` `docm`/`xlsm`/`pptm` with the warning `macros_removed`; the stored original is the file as
  received, ClamAV-scanned. `upload.macro_enabled` and the parser's `macro_enabled` reason go. **Archives stay
  refused** (`upload.archive`, `unsupported_format` `archive`), for uploads and crawls; nothing changes for them. The
  knowledge API never serves the original (no `download_url`, `content` 404 `content_not_served`): B-103.
- **Paths:** `src/parser/**`, `contracts/parser/**`, `src/Kalla.Worker*/**`, `tests/**` (a's), `tests/fixtures/**`.
- **Done when:** an uploaded and a crawled fixture of each of the three formats is indexed with the plain format's
  text and its macro-enabled media type; the malicious corpus's `.docm` is converted with a test that the VBA part's
  bytes are in no output and the part was never opened (parser §15.3); a zip upload still ends `unsupported`
  `upload.archive`; to-verify #188 recorded.
- **Waits on:** A-44.
- **Read:** parser §3, §3.1, §11, §15.3; connectors §9.2, §11; knowledge §3.5; to-verify #188.

### [ ] A-50 The shared crawl frontier: claims, one request for every source (connectors §6.1, §6.2)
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

### [ ] A-51 The frontier releaser (connectors §6.3)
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

### [ ] A-53 Adaptive embedding concurrency (processing §11, engine §18)
- **Do:** the worker tracks the p95 latency of its embedding calls per minute against a baseline (the lowest
  per-minute p95 of the last 24 hours, floor 200 ms); above 2× the baseline, or on a `429` or a capacity refusal, it
  halves `embed` concurrency (min 1), else adds one per minute up to `Worker:Concurrency:embed`; the gauge
  `rag.embed.concurrency_limit`. The fleet-wide cap (`Embedding:GlobalMaxInFlight`, Redis) and the bulk-load share stay
  with the first multi-host deployment.
- **Paths:** `src/Kalla.Worker*/**`, `tests/Kalla.Worker.Tests/**`; the FakeGateway's embedding latency, if it needs a
  mode, through a `stream-b` issue.
- **Done when:** unit tests with a fake clock: latency over 2× the baseline halves the limit, recovery adds one per
  minute, a `429` halves it, it never exceeds the configured value or falls below 1; an integration test against the
  FakeGateway with added embedding latency shows the gauge falling and recovering.
- **Waits on:** A-44.
- **Read:** processing §11; engine §18; performance pass §3.9.

### [ ] A-54 Renderer: a rendered page is one visit, its own subrequests a burst (connectors §8.3 *Politeness*; A-13)
- **Do:** as connectors §8.3 *Politeness* (user, 2026-11-29): the main document is a `fetch` that takes the host's
  slot (§6.3); the page's own subrequests take no slot and go as the browser issues them, bounded per host by its
  connection cap and per page by `Render:MaxRequests` and `Render:MaxBytes`; when the page is done every host it sent
  a subrequest to gets `NextAllowedAt = greatest(NextAllowedAt, now() + interval)` (the interval includes
  `Crawl-delay`, which spaces visits, not subrequests); no burst on a host in back-off or paused (slots one by one, as
  before), a blocked host's refused; the guard, robots.txt, the method policy and the blocked-hosts list on every
  subrequest; cache hits and blocked requests cost nothing; `renderPerHost` unchanged; subrequest latencies feed
  `LatencyEwmaMs`. Every rendered host, municipal and external. Measured in A-13: ≈ 5.7 s a page at 1 req/s against
  ≈ 0.6 s in a browser.
- **Paths:** `src/Kalla.Worker*/**` (Connectors), `tests/Kalla.Worker.Tests/**`.
- **Done when:** on the fixture single-page app at 1 req/s a page renders in well under `Render:PageTimeout` with its
  subrequests not paced (page time measured again and recorded in `results-a.md` beside A-13's); the next page on the
  host starts no earlier than the interval after the previous one finished; a `Crawl-delay` host spaces pages, not
  subrequests; a host in back-off gets no burst; a disallowed or blocked subrequest is still refused.
- **Waits on:** A-44.
- **Read:** connectors §6.3, §6.4, §8.3, §8.8; `results-a.md` "item A-13 (live sites)".

## P2 wave 3: stream b's tools in the deployment (user, 2026-11-26; #1135)

## P2 wave 4: the admin assistant's Settings section and docs (user, 2026-12-01; Decisions "Admin assistant")

Stream b builds the assistant (B-108 to B-111; admin §18). These two are stream a's paths. **Picked by the user on
2026-12-01** as the wave after wave 3's tool items (the roadmap's *P2 Broaden*); both wait on stream b's items.

## P2 wave 5: writes through the admin assistant, the switch, the audit page and the docs (user, 2026-12-02)

Stream b builds the protocol, the tools and the card (B-113 to B-115; admin §18.11 to §18.15). **Adopted by the user
on 2026-12-02.**

## P2 wave 6: the handbook (user, 2026-12-02; Decisions "Handbook")

The handbook comes before the tool that searches it (admin §19; the record of why is
`plans/proposals/admin-assistant/07-the-handbook-as-a-knowledge-base.md`). Stream b builds the knowledge base, the
tool and Help (B-116 to B-118). A page is written against the running page in a browser, not from the code alone;
the main session reads every file that way before it merges.

## Held (user, 2026-11-29; #1135): not in a wave, don't take

### [ ] A-55 Renderer: an asset cache kept across runs with conditional revalidation (A-13)
- **Held** 2026-11-29 (user, #1135 answer 10): left wave 3. The asset cache lives for the run (connectors §8.3); one
  kept across runs is held until a measurement shows that a run's cold first pages matter, which A-54's burst makes
  cheap.
- **Do:** connectors §8.3 *Asset cache* across runs with conditional revalidation, if the user releases it.
- **Paths:** as A-54.
- **Done when:** set when the user releases it.
- **Waits on:** the user's release after a measurement (A-54's page times); A-54.
- **Read:** connectors §8.3; roadmap *P2 Broaden* (*Held until measured*); `results-a.md` "item A-13 (live sites)".

## Live (the live block, see the roadmap)

### [ ] A-L1 umea.se inventory and the `lastmod` sample's first pass
- **Do:** run the sitemap inventory (formats, legacy share for Z1, JavaScript need); fetch the 500-URL `lastmod`
  sample and note the re-fetch date (≥ 7 days later).
- **Done when:** inventory recorded; renderer confirmed not needed (or reported); first pass stored (#170).
- **Waits on:** U1 with the web editors.
- **Read:** connectors §5.4.

### [ ] A-L2 Parser on real PDFs
- **Do:** OCR acceptance; text layer vs Docling on 200 umea.se PDFs; parser latency.
- **Done when:** #131, #132, #80, #62, #65, #150 recorded, and real municipal legacy Office files converted under
  the 3 GiB limit (the live part of closed row #71).
- **Waits on:** A-L1.
- **Read:** parser §15, §16.

### [ ] A-L3 EU-route capacity and initial-load cost
- **Do:** `scripts/capacity/` against the EU embedding and chat routes.
- **Done when:** numbers recorded, with the TTFT p99 of the slowest pilot answer model for a full 16k-token prompt
  (#149); the user told the expected initial-load time and cost for umea.se.
- **Waits on:** the gateway session (EU routes, pilot keys).
- **Read:** performance pass §3.9.

### [ ] A-L4 The pilot crawl in full
- **Do:** with the platform team: the pilot collection, the umea.se crawl source with the manual profile, the pilot
  URL list, one upload; a full traversal with EU embeddings; the Compose stack's first run.
- **Done when:** crawl report reviewed (traversal complete, failures understood); #94, #92 recorded.
- **Waits on:** A-L1, A-L3; the user's go-ahead (no full crawl until then).
- **Read:** connectors §5.5; admin §12.

### [ ] A-L5 Test host: deploy and restore drill
- **Do:** deploy the current release behind the municipal proxy; point-in-time restore drill at a realistic size;
  read escrowed keys back.
- **Done when:** health green through the proxy; RPO ≤ 5 min and RTO ≤ 4 h achieved and documented (#90, #129,
  #145, #161); Chromium's sandbox under the host's Docker Engine (#29).
- **Waits on:** test host, backup target, key-escrow location (user).
- **Read:** repo-and-deployment §7.4.

### [ ] A-L6 R1 performance test on the test host
- **Do:** `perf.yml` (or the same harness by script); set the pilot CPU caps from the result. Also record the p95 of
  `rag.admin.config_lock.wait` (to-verify #23, after B-13) and whether the chat conversation writer keeps up; only if it
  falls behind does stream B batch its statements into one round trip (#392, to-verify #20).
- **Done when:** chat p95 TTFT in phase 2 ≤ 1.10 × phase 1, no errors; caps in `compose.host-24g.yaml` (#6, #21, #100,
  #101, #102, #104, #106, #140, #141, #162, #181).
- **Waits on:** A-L5; the self-hosted runner or the accepted stopgap.
- **Read:** repo-and-deployment §6.2, §8.3.

### [ ] A-L7 A week of nightly evaluation
- **Done when:** a week of nightly runs on the pilot collection recorded, with the run-to-run variance (#44).
- **Waits on:** A-L4, A-L5.
- **Read:** processing §14.8.

### [ ] A-L8 `lastmod` sample result
- **Done when:** re-fetched ≥ 7 days after A-L1; `lastmodReliable` set (incremental runs on) or full traversals kept
  (#170).
- **Waits on:** A-L1 + 7 days.

### [ ] A-L9 Personal-data dry run on the full crawl
- **Done when:** flags reviewed with the platform team; `PiiOwnDomains` adjusted if needed (#179).
- **Waits on:** A-L4.
- **Read:** processing §9.

### [ ] A-L10 Banner and public-records route
- **Done when:** the runbook names one route, tried once on the pilot Open WebUI (#172, #173).
- **Waits on:** G1 finished.
- **Read:** chat §13.3; `docs/runbook.md`.

### [ ] A-34 (#621, code merged; the live check is open) Gateway phase 2 in the worker: every job's calls as the knowledge base's key, the echo, a spent budget or an unusable key waits (#580, cost-attribution B5, B6, worker part)
- **Do:** the worker registers B-42's context reader and handler with its own credential key (identity §4.7), so it
  acts only while its context shows `act-as-key`; every call of a job (`EmbeddingClient` for indexing, re-embedding and
  preview, `EvalModelClient` for `eval-generate` and `eval-judge`, the evaluation's dedup and query embeddings and its
  rerank) carries the document's or evaluation's collection's `GatewayKeyId` (engine §7.7); a collection without a key
  runs as the credential key. Engine §7.3 on B-42's typed refusal: `402 budget_exceeded` → attempt counted,
  `AvailableAt` the next full hour, after `MaxAttempts` `failed` with `gateway.budget_exhausted`; `403
  delegation_not_allowed`, `403 key_disabled`, `403 key_revoked`/`key_expired` the same with `gateway.key_unavailable`;
  a missing or different echo fatal `gateway.delegation_not_applied` with 5011 and nothing stored; the key's `429` as
  any `429`.
- **Paths:** `src/Kalla.Worker/**` (not `Processing/Pii/**`, `Engine/HnswIndexHealth.cs`),
  `tests/Kalla.Worker.Tests/**`.
- **Done when:** against the FakeGateway with `act-as-key`: a sync of a collection with a key sends every embedding
  call as that key; a collection without a key sends none; with `BudgetExceeded: Key` the job's `AvailableAt` is the
  next full hour and the run item ends `failed` `gateway.budget_exhausted` after `MaxAttempts`; a disabled key gives
  `gateway.key_unavailable`; with `DropOnBehalfOfEcho` the job fails `gateway.delegation_not_applied`, 5011 is logged
  and no vector is stored; a set generation's calls carry the collection's key.
- **Live check:** on the interim gateway on v0.10.1 (not deployed yet): an ingestion run of a knowledge base with an
  assigned key shows under that key in the gateway's usage report, with the worker's credential key as the via key.
- **Waits on:** B-42 (the shared reader and handler, the typed refusal, the FakeGateway's modes), B-36
  (`Collections.GatewayKeyId`), A-31 (the same clients: its cost reading goes first).
- **Read:** engine §7.3, §7.7; identity §4.7, §10; gateway-changes §5.2, §5.7; cost-attribution §4.1, §4.2.

### [ ] A-35 (#643, code merged; the live check is open) Gateway phases 2 and 3 in the deployment and the runbook (#580, cost-attribution B5–B7, deploy and docs part)
- **Do:** `Gateway__IntegrationApiUrl` for kalla-admin (`KALLA_GATEWAY_INTEGRATION_API_URL` in `deploy/.env`; not a
  secret; unset: no read-back) in the Compose, Kubernetes and Portainer templates; `production-setup.md`: a gateway
  admin adds `usage.read` to kalla-admin's credential key, and kalla-admin reaches the gateway's Admin API at
  `/integration/v1`; `docs/runbook.md`: event 5011 (an older gateway instance during a rolling update; fail closed by
  `Gateway:RequireDelegationEcho`, which stays `true`), an assistant shown unavailable (the key disabled, revoked or
  expired, or a budget used up: fixed by the department in the gateway), worker jobs waiting with
  `gateway.budget_exhausted` or `gateway.key_unavailable`, and the read-back's reasons on the *Gateway* page (scope
  missing, rate limit).
- **Paths:** `deploy/**` (not `deploy/postgres/**`, `deploy/keycloak/**`, `deploy/kubernetes/base/app-roles.sql`),
  `docs/**` (not `docs/security-events.md`, `docs/accessibility-statement.md`).
- **Done when:** `deploy-checks` pass; with the variable set the admin container gets `Gateway__IntegrationApiUrl`,
  unset it gets none; the runbook names each refusal reason and its fix.
- **Live check:** on the test host with the gateway on v0.10.1: the admin's budget read-back answers for a real key.
- **Waits on:** B-45 (the setting in code), A-30 (one credential key per service in the deployment).
- **Read:** gateway-changes §5.6, §5.7; admin §8.6; identity §4.7, §10; engine §7.3; repo-and-deployment §6.3, §7.1.

