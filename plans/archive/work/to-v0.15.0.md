# Finished queue items up to v0.15.0


The finished items of `plans/work/items/`, moved here unchanged (but for the heading, as `### [x]`) when `v0.15.0` was
released (2026-12-23). History: it does not bind. An item is found by its ID (`K-13`); `plans/work/items/` holds only
open and waiting items.

### [x] K-22 Tests of a host whose start must fail read the start's own error (#1201) (#1496)

- **Do:** three tests expect a host's start to fail on its options validation and sometimes get
  `ObjectDisposedException: IServiceProvider` instead (#1201: six sightings in CI, most under load; #1444 and #1484 are
  joined into it): `TariffTests.The_server_does_not_start_without_an_authority` and `…_with_an_invalid_tariff_file`
  (`tests/Kalla.Mcp.Kommun.Tests/TariffTests.cs`) and
  `AdminOptionsAddressTests.A_set_address_is_kept_and_one_that_is_not_a_url_still_refuses_the_start`
  (`tests/Kalla.AdminApi.Tests/AdminOptionsAddressTests.cs`). Find the cause first: reproduce with `verify-local.sh
  --repeat` under load, or show from `WebApplicationFactory`'s source how a failed start can leave a disposed provider
  behind the exception the test reads. Then fix it in one shared place (a TestKit helper that starts the host and
  returns the start's own exception, or validating the options without a host where the test is only about the options),
  and use it in the three tests and in any other test of a failed start the search finds.
- **Paths:** `tests/Kalla.TestKit/**`, `tests/Kalla.Mcp.Kommun.Tests/**`, `tests/Kalla.AdminApi.Tests/**`; no product
  code unless the cause is in it (then listed in the pull request).
- **Done when:** the cause is named with its evidence (a failing repeat's output, or the framework's code path); the
  changed classes pass 20 repeats with load beside them (`--repeat 20 --class … --beside Kalla.AdminApi.Tests --jobs
  2`), where the rule asks for 10, because the failure is rare; a negative proof that each test still fails when the
  validation is removed. Closes #1201.
- **Waits on:** nothing.
- **Read:** #1201 with its sightings; [`../../proposals/flaky-tests.md`](../../proposals/flaky-tests.md);
  `docs/develop/local-development.md` (*Build and test*, the repeat commands).

### [x] K-23 A URL list's given-up page is a failed item of its document (#1482) (#1497)

- **Do:** when a URL list's URL has its fetch fail for good, `UrlListSource.GiveUpAsync` ends the claim with a `failed`
  item but passes `document: null`: the item has no `DocumentId`, its `Identity` is the row's URL and the document's
  `ConsecutiveFailures` does not advance, unlike the list's own "attempts ran out" path in `DocumentIngest` (#1482, from
  the review of A-51). Look the document up (`documents.FindAsync(source.SourceId, IdentityKinds.Url, row.Url)`) and
  pass it, so the item links to its document and carries its canonical identity; call `FailedAsync` so the
  persistent-failure count advances as on the other path, unless the review shows a reason the two paths must differ
  (then say so in the pull request).
- **Paths:** `src/Kalla.Worker.Engine/**` (`UrlListSource`), `tests/Kalla.Worker.Tests/**`.
- **Done when:** a test gives a URL-list page up and finds the failed item with its `DocumentId`, the document's
  canonical identity and `ConsecutiveFailures` one higher; a URL with no document yet still ends as a failed item by its
  URL; the run counters and *retry failed* behave as before (their tests unchanged and green). The give-up paths the
  issue names as untested get their tests too: a depth-0 give-up (`SeedFailed`), the `RemovalCheck` exclusion, a give-up
  for a running run that has no pipeline version (a normal fetch of that run is still passed over), and
  `OrphanedAsync`'s rows and their order. The changed classes pass 10 repeats. Closes #1482.
- **Waits on:** nothing.
- **Read:** #1482; connectors §4 (URL lists) and §6.3; A-51's pull request #1470, part 6 (#1481).

### [x] K-24 The admin assistant's answers may link to Help (#1403) (#1495)

- **Do:** `/help` joins the list pages the link guard lets through (admin §18.9, changed with this item's design pull
  request; the user, 2026-12-12), so `[Help](/help)` in an answer is a link. The settings route
  (`/plattform/settings/admin-assistant`) stays plain text: only a platform admin can open it. A `/help/<page>` route is
  still a link only when a tool result gave it.
- **Paths:** `src/admin-ui/src/components/assistant/markdown.ts` (`LIST_PAGES`),
  `src/admin-ui/src/components/assistant/AssistantMessage.spec.ts` (the guard's tests), `docs/admin-assistant.md` (its
  sentence on which links an answer may carry).
- **Done when:** the spec shows `[Help](/help)` rendered as a link, `/help/<page>` without a tool result and the
  settings route rendered as text; Vitest, lint and the typecheck green; the browser tests' assistant specs run locally
  and pass (the FakeGateway gives no answer with a `/help` link, so the link itself is shown by the spec, or in a
  browser against a real model as the main handbook describes). Closes #1403.
- **Waits on:** nothing.
- **Read:** admin §18.9 (*The link guard*), §19.3; #1403.

### [x] K-25 The admin assistant knows the page's tab, names the UI as it is written, and says when a search was weak (#1314) (#1541)

- **Do:** three findings of the run against real models (to-verify #194; #1314 points 1, 2 and 4), now in front of users
  since the handbook search is on by default:
  - **The tab:** the page context sends the page's tab (`?tab=…`) with the route
    (`src/admin-ui/src/composables/useAssistantContext.ts` sends `route.path` only), and the frame lists the tab's
    handbook file first, so the first search goes to the right page. Only the `tab` query is sent, never another query
    value.
  - **Names as written:** one frame line: buttons, tabs, fields and roles are named exactly as the UI shows them, in
    English, also in a Swedish answer.
  - **A weak search is said:** the `search_handbook` result already tells the model when a search missed (`Found` is
    false on no hit or low coverage); a frame rule tells it to say it is not sure then, which is what is missing. Points
    3 and 5 of the issue (built routes, link labels) get no change of their own.
- **Paths:** `src/admin-ui/src/composables/useAssistantContext.ts` and its spec, `src/Kalla.AdminApi/AdminAssistant/**`
  (the frame, the page context's contract), `src/Kalla.AdminApi/Handbook/**` (`HandbookPages`: the tab's file),
  `contracts/admin/v1/` where the page context is described, `tests/Kalla.AdminApi.Tests/**`, `tests/e2e/**`,
  `handbook/**` and `docs/admin-assistant.md` where they describe the page context. The design is admin §18.2 (the page
  context's `tab`) and §19.3, changed with this item's design pull request; the two frame lines are the implementer's
  wording, listed in the pull request.
- **Done when:** tests show the tab in the page context and the tab's file first in the frame, no other query value
  sent, an unknown tab ignored, and the frame's two new lines; the browser tests' assistant specs run locally and pass;
  the questions of to-verify #194 run again on both models (the main handbook, *The admin assistant against a real
  model*): the first search on `?tab=topics` and `?tab=quality` hits the tab's file, no Swedish answer translates a UI
  name, and an answer after a weak search says so; the result recorded as `plans/work/results/k-25-194-<slug>.md`.
  Closes #1314.
- **Waits on:** nothing. The run against real models needs a gateway key for them (this machine has the interim
  gateway's; elsewhere the main session runs it on the item's branch).
- **Read:** #1314; admin §18.2, §18.5, §18.9, §19.3; the main handbook, *The admin assistant against a real model*.

### [x] K-30 A reclaimed job's first execution loses its lease: a lease number per job (#1434) (#1516)

- **Do:** the reaper can take a running job back from an instance that is in fact alive (a late heartbeat, a stepping
  wall clock); another instance that takes it is already fenced by `LeaseOwner`, but the same instance can dequeue it
  again while the first execution still works, both under the same job id and `LeaseOwner` (#1434). The user's choice
  (2026-12-13): **a lease number per job**. An `integer` column `LeaseNumber` on the job that every dequeue and every
  reclaim raises; the dequeue returns it, and every statement that checks `LeaseOwner` checks it too: the heartbeat's
  renewal, complete, fail and release (`PostgresJobQueue`), and the two reads of a held lease (`HoldJobSql` in
  `EngineStore`, `LeaseHeldSql` in `ContentJobHandlers`), so a fenced fetch job stops claiming at once. An execution
  whose number is no longer the job's loses its lease at the next heartbeat (its cancellation fires) and its outcome is
  refused. `RunningJobs` and the dispatcher's map of running tasks (`JobDispatcher._jobs`, which a graceful stop waits
  on) are keyed by job id and lease number, so one execution's end never drops or replaces another's entry. The callers
  of `EngineCommit`'s lease members (`CompleteJobAsync`, `HoldJobAsync`) pass the leased job, not its id and owner, so
  the number travels with it.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (a migration of its own: the column),
  `src/Kalla.Infrastructure/Jobs/**` (`PostgresJobQueue`, `JobReaper`), `src/Kalla.Domain/**` (`IJobQueue`, `LeasedJob`,
  `JobLease`, the job entity), `src/Kalla.Worker/Jobs/**` (the dispatcher, the heartbeat), `src/Kalla.Worker.Core/**`
  (`RunningJobs`), `src/Kalla.Worker.Engine/Engine/**` (the two lease reads), `src/Kalla.Worker.Engine/Commands/**`,
  `src/Kalla.Worker.Engine/Engine/UrlListSource.cs` and the other callers of `EngineCommit`'s completion,
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.IntegrationTests/**`.
- **Also (#1505, user 2026-12-13):** a page's failure count (`DocumentStore.FailedAsync` from `DocumentIngest`, for
  crawls and URL lists, and from `UrlListSource.GiveUpAsync`) moves into the fenced terminal commit (`EngineCommit`), so
  a job that loses its lease or runs again does not count twice.
- **Done when:** a test reclaims a running job from a live instance and shows that the first execution is cancelled at
  its next heartbeat, that its complete and fail are refused, that its next claim is refused before that heartbeat, and
  that the second execution finishes the job once, with its usage counted once; a test that a finished first execution
  does not remove the second's `RunningJobs` entry or the dispatcher's task; a test that a page's failure counted by an
  execution whose terminal commit is refused leaves `ConsecutiveFailures` unchanged, and a rerun counts it once; the
  changed classes pass 10 repeats. Closes #1434.
- **Waits on:** nothing (the design's lines are in engine §7.5 and §9.4 and data-model §4.1 and §4.2).
- **Read:** #1434 with its comment; engine design §7.5 (*The lease number*) and §9.4; data-model §4.1 and §4.2;
  K-15's pull request #1433.

### [x] K-1 Platform → Health: every deployed part, its state and its version (#1366) (#1586)

- **Do:** build [`../../proposals/health-page.md`](../../proposals/health-page.md), *The design* 1 to 5. A big item
  ([`../../proposals/big-item-prs.md`](../../proposals/big-item-prs.md); `AGENTS.md` *Big items*): a draft primary
  with one part pull request per part, reviewed per part commit at the end:
  - **p1 Heartbeats:** the `ServiceInstances` table (migration, grants: each role writes only its own rows), a writer
    in `Kalla.ServiceDefaults` that every .NET service runs every 30 s (role, slot, instance, `BuildVersion`,
    `StartedAt`, `LastHeartbeatAt`, readiness check results: name, status, a short description, no secrets or
    exception text), the worker's checks for the parser, the renderer and ClamAV, and the nightly purge of rows silent
    for 24 hours.
  - **p2 The page:** the admin API read (platform admins only; the gateway's version and last context read, Postgres's
    schema version and last migration, `kalla-mcp-kommun`'s last connection test or drift poll joined in), the page
    *Platform → Health* (rows, states *healthy*/*degraded*/*unhealthy*/*silent* at 2 minutes, the version-mismatch
    flag, the line about Open WebUI and the proxy), Home's attention item, the handbook page.
- **Paths:** `src/Kalla.ServiceDefaults/**`, `src/Kalla.Infrastructure/Persistence/**` (migration, model),
  `deploy/postgres/app-roles.sql` and the regenerated `deploy/portainer/compose.portainer.yaml`, the worker's health
  checks, `src/Kalla.AdminApi/**` (endpoint, `AdminEndpoints.cs`), `src/admin-ui/src/**` (page, route, Platform menu,
  `labels.ts`, Home), `handbook/**`, `contracts/admin/v1/`, the design lines in `plans/platform/data-model.md` and
  `plans/admin/design.md` (written by a design branch first, or listed as design deviations).
- **Done when:** on the FakeGateway stack every service's row appears within a minute with its version and checks;
  stopping the worker turns it *silent* after 2 minutes and Home shows the attention item; two kalla-api slots on
  different builds show the mismatch flag; a department admin gets 403 from the API and no menu entry; a row silent
  for more than 24 hours is gone after the purge; the page shown in a real browser at desktop and mobile widths; the
  browser tests, the handbook checks and the AdminApi contract and permission tests green.
- **Waits on:** nothing.
- **Read:** the proposal; data-model §1.1, §2.2 (`WorkerInstances`); admin §5.10 (Platform menu); engine §5.2 (worker
  registration); Fors's admin UI `OpsHealth` for the layout (adapt, don't copy).

### [x] K-26 The admin pages' faults found while the handbook was written (#1260, #1271) (#1592)

- **Do:** fix the faults the two issues list, each checked against `main` on 2026-12-12 (the status tables in the
  issues' last comments name the file and line of each). A big item
  ([`../../proposals/big-item-prs.md`](../../proposals/big-item-prs.md)), one part per page group:
  - **p1 Assistant pages** (#1260): a read-only role is not offered what it cannot do (the draft's fields and *Test*
    disabled for a viewer, 1 and 2); the `gateway_key_required` text names *Edit name and contact* (4); a draft badge
    before the first publish (5); *Shared with us* lists only knowledge bases shared with the assistant's department
    (8); `admin-console` is not listed as an app (9); the *Usage* card for roles without the feedback policy; "this
    platform's key" where the list is the assistant's key's. And the three points the user settled on 2026-12-13
    ([`../../proposals/admin-pages-design-points.md`](../../proposals/admin-pages-design-points.md)): *Access* stays
    visible and read-only for the pipeline and skill editors (3; admin §3.3, no code change); *Keep* goes from the
    assistant test report (6; admin §7.4); the draft's problem list runs publish's key check, so
    `gateway_key_embedding_residency` shows before *Publish*, and `gateway_unavailable` when the gateway does not
    answer (7; V39).
  - **p2 Knowledge base, source, run and publication pages** (#1271: 1 to 5, 10, 11, 13; 11's *Keep* goes from the
    publication page, admin §6.6, §7.2).
  - **p3 Home, Costs, Feedback, Audit log, Apps and keys** (#1271: 6, 8, 9, 12, 15 to 18, 25; and 7: the *Comment*
    filter and column come off the Feedback page until comments are stored, the user, 2026-12-13).
  - **p4 Platform pages and Settings** (#1271: 19 to 24; 23's *Network* half is already fixed).
  #1260 point 10 is not a fault. #1271 point 14 is as designed (the queue's dot has no threshold, admin §5.5.1; the
  queue's alert is K-31's). #1271's design differences are in the design since #1286.
- **Paths:** `src/admin-ui/src/**` (texts only in `labels.ts` and `messages.ts`), `src/Kalla.AdminApi/**` where a fault
  is the API's (`Sources/RunContinuation.cs`, `Sources/RunEndpoints.cs`, `Keys/ClientEndpoints.cs`,
  `Settings/SettingsEndpoints.cs`, `Documents/PiiReportEndpoints.cs`), `src/Kalla.Worker.Evaluation/Preview/**` (the
  publish plan's cost), `docs/costs.md`, `handbook/pages/**` (the sentence that describes each fixed fault),
  `contracts/admin/v1/`, `tests/**`, `tests/e2e/**`.
- **Done when:** every listed point is fixed, or named in the pull request with the reason it is not; each part's pages
  shown in a real browser in the roles the issues name (viewer, department admin, platform admin, reviewer, processing
  editor) at 1,440, 390 and 320 px in the light, dark and Lumen themes, with a keyboard-only pass and a screen-reader
  pass of each changed page (admin §5.12, *How a change is checked*); the handbook follows
  (`scripts/handbook/check.py`), the browser tests run locally and are named in each part; the changed test classes pass
  10 repeats. Closes #1260 and #1271 (the points left for the design get an issue of their own).
- **Waits on:** nothing.
- **Read:** #1260 and #1271 with their status tables; admin §3.3, §5.5, §5.12; the handbook pages of each group.

### [x] K-27 A rolling update also moves the profile services to the new images (#1380) (#1520)

- **Do:** `deploy/rolling-update.sh` replaces the api and admin slots, the worker and the parser, and leaves
  `kalla-mcp-kommun`, `kalla-openwebui` and `kalla-proxy` on the old image until a plain `up -d` (#1380;
  `docs/zero-downtime-updates.md`, step 3). The script updates the enabled profiles' services too, last and one at a
  time with `--no-deps --wait`: `kalla-mcp-kommun` and `kalla-openwebui` (each a single instance, so a short
  interruption of that service alone, which the script says). **`kalla-proxy` is not replaced by the script**
  (repo-and-deployment §7.3): a two-slot deployment has a reverse proxy of the operator's own in front, since the
  stack's proxy knows one slot of each; where the profile `proxy` runs anyway, the script's last lines say that it is on
  the old image and give the command. The last lines name every service and whether it was replaced, left as it was, or
  left for the operator.
- **Paths:** `deploy/rolling-update.sh`, `deploy/tests/compose-rolling-e2e.sh` (the rolling-update test),
  `docs/zero-downtime-updates.md`, `docs/upgrade-guide.md` (*Upgrade procedure*). The design is repo-and-deployment
  §7.3, changed with this item's design pull request.
- **Done when:** the rolling-update test starts a stack with the `mcp` and `openwebui` profiles, runs the script and
  finds every service on the new image, with the requests sent meanwhile answered as the test already asks for the
  slots; with the profile `proxy` enabled the script leaves `kalla-proxy` running and its last lines name it with the
  command; step 3 of the docs' procedure says only what is left (the proxy). Closes #1380.
- **Waits on:** nothing.
- **Read:** #1380; repo-and-deployment §7.3; `docs/zero-downtime-updates.md`; Decisions "Upgrades in one step".

### [x] K-28 The frontier releaser's queries measured on a large frontier (#1476) (#1526)

- **Do:** the releaser runs every second while any crawl runs, and three of its queries read more than they need (#1476,
  from the review of A-51): `OpenLoadSql` reaches every claim of every running run, `ReleaseHostSql` cannot use the
  partial index on pending rows, `ReleasedUrlsSql` and `OrphanedSql` filter on a state no index holds. Measure first
  (to-verify row 196): a generated frontier of umea.se's size, about 14,000 claims over several hosts with two sources,
  `EXPLAIN (ANALYZE, BUFFERS)` of each query and `rag.crawl.releaser.duration`'s p95 against connectors §6.3's 0.5 s.
  Only if the numbers ask for it: the index (for example `CrawlClaims ("RunId") WHERE "State" <> 'idle'`) in a migration
  of its own, or the query changed to use an index that exists, and the measurement repeated.
- **Paths:** `src/Kalla.Worker.Connectors/**` (`PostgresCrawlStore`), `src/Kalla.Infrastructure/Persistence/**` (a
  migration, if needed), `tests/Kalla.Worker.Tests/**`, `plans/work/results/k-28-196-<slug>.md`; the index's lines in
  `plans/platform/data-model.md` (written by a design branch first, or listed as a design deviation).
- **Done when:** the result file's row has each query's time before (and after, when something changed) and the releaser's p95,
  with the four plans in the pull request's body, which the row links; with a change, the releaser's tests are green and
  the changed classes pass 10 repeats; without one, the issue is closed with the numbers. The result file answers row
  196 (a design session sets the row's status); the live crawl (A-L4) is where a different answer on the real site
  would show. Closes #1476.
- **Waits on:** nothing.
- **Read:** #1476; connectors §6.1 to §6.3; data-model (the crawl tables); A-51's pull request #1470.

### [x] K-29 Docling after 2.151.1: evaluate the table headers and the OCR text, then bump or pin (#1373) (#1536)

- **Do:** Dependabot's bump of docling-slim past 2.151.1 changed what the parser produces (#1373): the licence fixture's
  table lost its row headers as header cells, and the scanned goldens' OCR text fell below the 0.98 bar. The user's
  decision (2026-12-11): evaluate first. Read docling's release notes from 2.152 on; convert the licence fixture and the
  scanned pages under 2.151.1 and under the newest release and compare the tables' header cells and the OCR text block
  by block. If the new output is an improvement, take the bump with the test and the goldens updated, and say what
  dropped row headers mean for how a table is chunked. If it is a regression, keep 2.151.1 and tell Dependabot to ignore
  docling's minor releases until a fixed one, with the reason in `dependabot.yml`. transformers' patch release comes
  with the next group bump. Dependabot's #1432 stays held until this is done.
- **Paths:** `src/parser/**` (`pyproject.toml`, `uv.lock`, tests, goldens), `tests/fixtures/**` and the contract
  goldens, `.github/dependabot.yml`, `plans/work/results/k-29-197-<slug>.md` (to-verify row 197).
- **Done when:** the comparison is recorded (the two versions' header cells and OCR text for each fixture, with the
  verdict); `docker build --target test src/parser` and the parser contract tests pass on the version kept; with a bump,
  `2.152.0`'s skip line in `dependabot.yml` goes; #1432 is closed or merged accordingly. Closes #1373.
- **Waits on:** nothing.
- **Read:** #1373, #1346, #1268; parser design §3 (format routing) and §7.3 (the response, its tables); the processing
  design on chunking tables; `HANDOVER.md`, *This machine* (parser work with the local uv).

### [x] K-31 Monitoring over OTLP: Källa's own variables, the queue and backup gauges, an alert list (#1374) (#1606)

- **Do:** build Decisions "Monitoring" (user, 2026-12-13;
  [`../../proposals/monitoring-over-otlp.md`](../../proposals/monitoring-over-otlp.md)):
  - **The variables.** `KALLA_OTEL_ENDPOINT` fills every Källa service's `OTEL_EXPORTER_OTLP_ENDPOINT` in
    `deploy/compose.rag.yaml`. In the Portainer stack (`#@joined`) it falls back to `FORS_OTEL_ENDPOINT`.
  - **The sampler.** `KALLA_OTEL_TRACES_SAMPLER` and `_ARG` (default `parentbased_traceidratio`, 0.1) never fall
    back.
  - **The standalone file** reads no `FORS_OTEL_*`. The three names go onto its retired list: an `#@alone` line in
    `KALLA_RETIRED_SET` and a `retired_hint` in `deploy/portainer/bootstrap.sh`. The marker sits inside a block
    scalar, which no existing line does: test it in both stacks.
  - **What follows the variables:**
    - the firewall script (`deploy/host/docker-user-firewall.sh:151`) and `init-deployment.sh`;
    - `deploy/portainer/stack.env.example` and the stack's header comment;
    - `deploy/otel/collector-siem.example.yaml:5` (Källa's copy);
    - the docs that name the variable;
    - an upgrade-guide step (rename the variable; a joined stack that raised Källa's rate through Fors's sampler sets
      Källa's own).
  - **The gauges.** kalla-admin emits them once per export interval:
    - `rag.jobs.queued` and `rag.jobs.age` by class: the jobs ready now, and the longest wait since one became ready,
      read from `IX_Jobs_Ready`;
    - where `Backup:StatusFile` is set, `rag.backup.age`, `rag.backup.wal_archive_age` (not emitted at -1) and the
      status's own age from `rag_backup_status_timestamp_seconds`, by Home's ten-minute rule.

    These are the first observable gauges in `src/`.
  - **The collector and the runbook.**
    - `deploy/otel/collector-kalla.example.yaml`, an operational pipeline (metrics and logs, both products by
      `service.name`), with the exporter left to the adopter. Fors's file is not edited.
    - An *Alerting* section in `docs/runbook.md`: the metrics to alert on, the gateway's own (Fors's runbook), and
      alert on the maximum across a rolling update's two admins.
    - The *Daily checks* caveat goes where the backup gauges reach monitoring.
- **Paths:** `deploy/compose.rag.yaml`, `deploy/portainer/**`, `deploy/host/**`, `deploy/init-deployment.sh`,
  `deploy/otel/**`, `deploy/tests/**`, `src/Kalla.AdminApi/**` (the gauges), `docs/**`, `tests/Kalla.AdminApi.Tests/**`,
  `plans/work/results/k-31-<row>-<slug>.md`.
- **Done when:**
  - `docker compose config` of the standalone file and of the built Portainer stack shows the variables as decided:
    the joined fallback, no sampler fallback, and the retired names listed when set.
  - The queue query is measured on a backlog of about 2.4 M jobs: to-verify row 198, its result file
    (`plans/work/results/k-31-198-…`), and `EXPLAIN (ANALYZE, BUFFERS)` in the pull request.
  - Tests of the gauges' values (queue by class, backup from a status file, a stale status, WAL -1) pass 10 repeats.
  - The upgrade guide and the runbook are written.
  - It closes #1374. The Portainer stack has no backup gauge; K-32's backup exits non-zero on failure.
- **Waits on:** nothing.
- **Read:** #1374 with thekim1's answer; the proposal; Decisions "Monitoring"; repo-and-deployment §9; data-model §4.1;
  `src/Kalla.AdminApi/Home/BackupStatus.cs`.

### [x] K-32 A tested backup and restore for the Portainer stack (#1379) (#1607)

- **Do:** build Decisions "Postgres hosting"'s Portainer form and repo-and-deployment §7.4's *The Portainer stack*
  (user, 2026-12-13; [`../../proposals/portainer-restore.md`](../../proposals/portainer-restore.md)):
  - **`deploy/backup-stack.sh --project <stack> --to <dir>`** writes:
    - a `pg_dump -Fc` of `ragdb` and of the gateway's `gatewaydb`;
    - `kalla-blobs`'s `uploads/` as stored;
    - a manifest of the release and image digests.

    It reaches the stack by its project label, as `escrow-keys.sh` does.
  - **`deploy/restore-stack.sh --project <stack> --from <dir>`** restores in §7.4's order:
    1. the escrow set;
    2. the stack deployed at the backup's release;
    3. the application services stopped;
    4. `pg_restore --clean --if-exists` as the superuser, `gatewaydb` first;
    5. `integration-secrets/Kalla/*` deleted, and the one-shot services started again (the gateway's migrations,
       `kalla-roles`, `kalla-migrate`, `kalla-bootstrap`);
    6. the uploads, then start;
    7. the reprocess and the re-crawl.
  - **`escrow-keys.sh`** gains, in a joined stack, the gateway's `.pepper` and `data-protection.pfx`, and in every
    stack `Security__CacheKeyPepper`, `Security__CrawlKeyPepper`, `.tool-audit-key` and `.openwebui-rag-api-key`.
    Its CI test follows.
  - Open WebUI's data stays out (W2/G1), and the guide says chats are lost on a restore.
  - **The restore guide** goes into `docs/portainer.md` and `docs/backup-and-restore.md`, with a cron example.
  - The backup exits non-zero with one summary line when it fails, for the operator's scheduler to alert on. It emits
    no gauge (Decisions "Monitoring": the backup gauges come only where `Backup:StatusFile` is set,
    which the Portainer stack does not set).
  - thekim1 is asked on the pull request whether Fors's runbook points at the scripts.
- **Paths:** `deploy/backup-stack.sh`, `deploy/restore-stack.sh`, `deploy/escrow-keys.sh`,
  `deploy/build-release-bundle.sh`, `deploy/tests/**`, `.github/workflows/release.yml`, `docs/**`.
- **Done when:** `deploy/tests/portainer-restore.sh` runs in `release.yml` after the boot test, and has been run once on
  this branch by hand (the item asks for that dispatch). It:
  1. changes a value in the seeded `Settings` row and adds a marker row by SQL;
  2. writes a known file into `uploads/`;
  3. backs up, removes the stack and every volume, restores, and boots again.

  Then it checks:
  - the rows are back and the file is byte-identical;
  - Open WebUI's escrowed key opens `/v1/models`;
  - kalla-admin's organisation sync succeeds (its log line and health check).

  `escrow-keys.sh`'s test covers the new files. Closes #1379 for the Portainer stack; Kubernetes stays on a new
  issue.
- **Waits on:** nothing.
- **Read:** #1379; the proposal; repo-and-deployment §7.4; `deploy/escrow-keys.sh`; `deploy/tests/portainer-boot.sh`;
  Fors's `deploy/Restore-Database.ps1` and `docs/integrations.md` (re-provisioning).

### [x] K-33 Personal-data review: approve and false positive, the decision on the report and Home (#1376 step 2) (#1615)

- **Do:** step 2 of [`../../proposals/pii-review.md`](../../proposals/pii-review.md) as Decisions "Personal data" and
  processing §9.5 state it (user, 2026-12-13):
  - **The columns.** `Documents.PiiDecision`, `PiiDecidedAt`, `PiiDecidedBy` and `PiiFalsePositiveTypes`, in a
    migration of their own (data-model §2.2).
  - **The command.** `clear-pii-flag` takes a `verdict` and the false-positive types (its contract schemas), and the
    endpoint takes them (admin §4.5).
  - **The audit action** is `pii.clear`, as the design says (the code logs `pii-clear`), with the verdict.
  - **A re-flag reopens the review**, wherever a set is marked flagged: the swap, `PiiLifecycle.SwapAsync` and the
    pending sweep.
  - **The report.** It covers every source in a public collection, held sets that are not flagged included, and gains
    a decision column and `notReviewed`.
  - **Home.** *Needs attention* counts a flagged set with no current decision.
  - **The UI.** The document page's decision dialog gets approve and false positive with the types; the report gets
    its *Decision* column and *Not reviewed* filter (texts in `labels.ts` and `messages.ts`); the handbook pages
    follow.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Pipelines/Jobs/**`,
  `contracts/jobs/v1/command.clear-pii-flag.*`, `contracts/admin/v1/**`, `src/Kalla.AdminApi/Documents/**`,
  `src/Kalla.AdminApi/Home/**`, `src/Kalla.AdminApi/Common/CommandJobs.cs`, `src/Kalla.Pipelines/Schemas/**`,
  `src/Kalla.Worker.Engine/**` (the command, the swap), `src/Kalla.Worker.Processing/Processing/Persistence/**`,
  `src/Kalla.Worker.Processing/Processing/Pii/**`, `src/admin-ui/src/**`, `handbook/**`, `tests/**`, `tests/e2e/**`.
- **Done when:** tests show:
  - a clear with each verdict and its stored decision;
  - a false positive refused without types, or with a type that did not fire;
  - a re-flag above the decided counts reopening an approve, both held and, in a `report` source, live;
  - the report of a `hold` source with the decision and *Not reviewed*;
  - Home's count by the one rule.

  The changed classes pass 10 repeats. The pages are shown in a real browser and the browser tests run locally.
- **Waits on:** nothing.
- **Read:** #1376; the proposal, *Steps 2 to 4*; Decisions "Personal data"; processing §9.5; admin §4.5, §5.5.1, V26;
  data-model `Documents`; B-63's pull request #963.

### [x] K-34 Personal-data review: reject a document, in every collection (#1376 step 3) (#1632)

- **Do:** step 3 of [`../../proposals/pii-review.md`](../../proposals/pii-review.md) as processing §9.5 and engine §14
  state it:
  - **The command.** `reject-pii-document` (dedup `pii-reject:{documentId}`, contract schemas) and
    `POST /api/documents/{id}/pii-reject` (Manage, reason ≥ 10, audit `pii.reject`).
  - **The worker** sets `PiiDecision = rejected` and `PiiCleared*` to NULL, and moves the live set to `held` in every
    collection.
  - **The swap rule.** `StateFor` and its callers (the swap, `SwapAsync`, the pending sweep, the preview) hold every
    set of a rejected document before the public-only return.
  - **Undoing it.** A clear undoes a reject even when the current set is not flagged (the `PiiNotFlagged` guard lets
    it through).
  - **The dialog** spells out the consequence, and for a crawled page offers an `exclude` pattern for its URL.
- **Paths:** as K-33, plus `contracts/jobs/v1/command.reject-pii-document.*` and
  `src/Kalla.Worker.Evaluation/Preview/**`.
- **Done when:** tests show:
  - a reject in a public and in an internal collection, held at once, and still held after the collection is made
    non-public;
  - a new version of the document staying held;
  - the drift sweep and a rollback swap-back not releasing it;
  - a rejected document that was cleared before reads as not cleared (no *Cleared for public*, not in `pii=cleared`);
  - a clear undoing it.

  The changed classes pass 10 repeats. The dialog is shown in a real browser and the browser tests run locally.
- **Waits on:** K-33 (the decision columns and the command's verdict).
- **Read:** as K-33; engine §14 rule 3; connectors §5.2.

### [x] K-35 Personal-data review: the false positives per type for platform admins (#1376 step 4) (#1634)

- **Do:** step 4 of [`../../proposals/pii-review.md`](../../proposals/pii-review.md) as processing §9.5 states it: on
  *Settings* → *Personal data*, beside `Settings.PiiFlagRules`, platform admins see, per fired type, the documents whose
  decision is `false_positive` with `PiiDecidedAt` in the last 90 days, read from `Documents` (each document's
  latest decision), with links. It is a report only.
- **Paths:** `src/Kalla.AdminApi/**` (`GET /api/pii/false-positives`, admin §4.5), `contracts/admin/v1/**`,
  `src/admin-ui/src/**`, `handbook/**`, `tests/**`.
- **Done when:**
  - a test counts the types over the window and leaves out other decisions and older ones;
  - the endpoint is platform-admin only;
  - the section is shown in a real browser;
  - the changed classes pass 10 repeats.

  The last of K-33 to K-35 closes #1376.
- **Waits on:** K-33.
- **Read:** as K-33; admin §5.10.

### [x] K-36 The adaptive embedding limit compares like with like: a baseline per batch size (#1421) (#1523)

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

### [x] K-37 A crawled page that fails for good counts towards persistent-failure, as a URL list's does (#1505) (#1521)

- **Do:** connectors §5.4 and §13.1 (user, 2026-12-13): every crawled page that fails for good raises
  `Documents.ConsecutiveFailures`, as a URL list's page does. A terminal failure (403, soft 404, a failed render other
  than a time-out) already does, through `DocumentIngest` (`:151`). Two crawl paths don't: the transient attempts used
  up in `CrawlSourceRunner.FetchAsync` (a 5xx or a time-out to the end, `:372-375`), and the releaser's give-up in
  `CrawlSourceRunner.GiveUpAsync` (`:330-352`). Both raise it in the job's fenced terminal commit (K-30). The counter is
  reset as today whenever the page is seen again (`EngineStore.cs:153`, `:177`). The `failedInRun` protection from
  `not-seen` stays.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`CrawlSourceRunner`, the terminal commit),
  `tests/Kalla.Worker.Tests/**`.
- **Done when:** tests show that:
  - a crawled page answering 5xx until its attempts run out, in four runs over 14 days, gets a `persistent-failure`
    proposal (no proposal today); the test keeps the host under the breaker's pause limit, since a host paused past it
    ends its rows `skipped`, which counts neither today nor after;
  - a page the releaser gives up on counts once per give-up (none today), and a second run of a committed give-up adds
    nothing;
  - a page seen again resets the count.

  The changed classes pass 10 repeats. Closes #1505 with K-30.
- **Waits on:** K-30 (the increment inside the fenced commit).
- **Read:** #1505; connectors §5.4, §13.1; K-23's pull request #1497; K-30.

### [x] K-38 Uploads take the `.markdown` extension (SA-13) (#1537)

- **Do:** gap SA-13 (`plans/cases/support-assistant/06-gaps.md`; user, 2026-12-13): `UploadEndpoints.Allowed`
  (`src/Kalla.AdminApi/Sources/UploadEndpoints.cs`) gains `.markdown`. The worker's `FileTypeSniffer` already maps it
  to `text/markdown` (`:278`); its extension table (`:310`) gains it too. The admin UI's own copy of the list,
  `UPLOAD_EXTENSIONS` in `src/admin-ui/src/utils/uploads.ts` (the picker's `accept`), gains it too, with its spec.
  The case page's SA-13 is marked done.
- **Paths:** `src/Kalla.AdminApi/Sources/**`, `src/Kalla.Worker.Connectors/Connectors/Uploads/**`,
  `src/admin-ui/src/utils/uploads.ts` and `uploads.spec.ts`, `tests/**`; the case page's SA-13 line
  (`plans/cases/support-assistant/06-gaps.md`, as this item's result).
- **Done when:** a test uploads a `.markdown` file, which is accepted and read as Markdown like `.md`; the admin UI's
  spec covers the extension. The changed
  classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** `06-gaps.md` SA-13; connectors §9.2.

### [x] K-39 A stale execution's failure-count reset and abandon write nothing (#1519) (#1533)

- **Do:** engine §7.5 (user, 2026-12-14):
  - **The failure count's reset is lease-guarded.** It sits in `EngineStore`'s `UpdateSql` (`:153`, used by
    `UpsertFetchedAsync`) and `SeenSql` (`:177`, used by `SeenAsync`); their only caller is
    `DocumentIngest.HandleAsync`, for every kind of fetch job. Each statement gets `EXISTS (SELECT 1 FROM content."Jobs"
    WHERE "Id" = $job AND "State" = 'running' AND "LeaseOwner" = $owner AND "LeaseNumber" = $lease)`, from the
    `LeasedJob` the fetch case carries. An `UpdateSql` that returns no row is a lost lease (`LockSql` holds the row):
    the caller stops as on one (today `Read(reader)` at `:279` would throw). `SeenSql` also skips a deleted document, so
    a zero count there is told apart by reading the job's lease. The insert stays unguarded.
  - **A crawl's abandon commits in the fence.** At `CrawlSourceRunner.cs:376`, when a fetch's attempts run out, the
    claim's end and a seed's failure go into `ingest.FailedAsync`'s fenced commit as a `FrontierCompletion`
    (`KeepFacts`, `SeedFailed` when `row.Depth == 0 && !row.RemovalCheck`, as at `:348`), as `GiveUpAsync` already does
    (`:343-351`), in place of `traversal.AbandonAsync`; `FrontierCompletion.KeepFacts`'s comment
    (`EngineStore.cs:88-91`, "no request was made") is widened for this caller. `NotReachedAsync`'s other callers
    (robots unreachable, a challenge, a blocked or paused host) stay as §7.5 accepts them.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`EngineStore`, `DocumentIngest`, `CrawlSourceRunner`),
  `src/Kalla.Worker.Connectors/Connectors/Crawl/**` (if `AbandonAsync` goes), `tests/Kalla.Worker.Tests/**` (including
  `DocumentPurgeTests`'s direct call, and the crawl fakes in `CrawlTestKit`).
- **Done when:** with a job reclaimed from a live instance (`FailureCountLeaseTests.ReclaimFetchAsync`), tests show:
  - the stale execution's successful fetch leaves `ConsecutiveFailures` as the current execution set it;
  - its abandon writes nothing: for a seed (depth 0), the claim stays released and `SeedsFailed` unchanged; for a
    page below depth 0, the current execution records the failure, so the page keeps its `failedInRun` protection.

  The current execution's writes behave as today. The changed classes pass 10 repeats. Closes #1519.
- **Waits on:** nothing (K-30 and K-37 are merged).
- **Read:** #1519 with its comment; engine §7.5; K-30's pull request #1516 and K-37's #1521.

### [x] K-40 The crawl report's failures, traps and deletions, from what is stored (#1530)

- **Do:** connectors §5.5 (user, 2026-12-14): the report sections whose data is already stored, written by the
  worker into `Runs.Report` and shown on the run page (admin §5.5.3). Nothing new is counted during the traversal.
  - **The count basis** is the run's counters' own: each document's or identity's latest item in the run,
    `superseded` items left out (`RunStore.LatestOutcomesCte`, `Runs.cs:53`), read before the reconcile commit. A page
    that failed in the run and is removed as `persistent-failure` in the same reconcile
    (`DeletionCandidates.FromTraversal`, `DeletionProposals.cs:69`) gets a later `deleted` item, so it counts in
    `failures` and not in the *Failed* tile; the totals need not add up to it.
  - **`failures`**, written in `CrawlSourceRunner.PrepareReconcileAsync` (`:429`, beside `completeness` and `verdict`):
    the latest items whose outcome is `failed`, `blocked`, `too-large`, `unsupported`, `encrypted` or `malware`,
    counted per outcome and `Reason`, each with up to 10 example identities (lowest `Id` first). **Broken links** are
    counted on their own: `failed` items with reason `http.404` and no `DocumentId` (a URL that never had a document,
    `DocumentIngest.cs:117`), with up to 10 examples. The counts are exact; only the examples are capped. A
    `retry-failed` or `reprocess` run ends without a reconcile (`CrawlSourceRunner.cs:315-318`) and gets none of the
    four sections.
  - **`traps`**: `CrawlRuns.TrapStats` (kind → `{ count, example }`, written by `PostgresCrawlStore.RecordTrapsAsync`),
    copied as it stands; absent when the run met no trap.
  - **`summary`**, a new section: `lastmodSkipped`, the latest items `unchanged` with reason `crawl.lastmod_skip`
    (`CrawlSourceRunner.cs:391`, `DocumentIngest.cs:167-169`). A skipped page whose live set is not current (after a
    pipeline change) is processed again and counts under that outcome instead; a 304 on a live document leaves an
    `unchanged` item with no reason and is not counted here. The rest of §5.5's *Summary* row stays later.
  - **`deletions`**, for every source type's `sync` or `continue` run: per reason, the count of proposals per
    `ProposalDecisions` value (`pending`, `applied`, `confirmed`, `rejected`, `dropped`, `superseded`), from the
    proposals `DeletionProposalLifecycle.Reconcile` returns in `SyncJobHandler` (`:239`), merged in the reconcile commit
    as the crawl report is (`RunStore.AddReportAsync`). It is written again wherever a run's proposals change decision:
    `ConfirmDeletionHandler` and `RejectDeletionHandler` (`Commands/DeletionCommands.cs`) in their commit, and the older
    run's section where a newer run supersedes its waiting proposal (`SyncJobHandler.cs:231-237`). A URL-list or upload
    run's report then holds `deletions` only; `crawls.RecordIncompleteRunsAsync` (`SyncJobHandler.cs:269-272`) stays
    crawl-only (it runs today whenever `report` is not null).
  - **The run page** (`RunView.vue`) gets three cards after the report card: *Failures by reason* (the reason in plain
    English through `jobMessage`, the count, the examples behind a disclosure, and a link that filters the run's items
    to that reason), *Traps* and *Deletions*. The API takes `reason` already (`GET /api/runs/{id}/items`); the client's
    `runs.items` (`api/index.ts:268`) and the table get a reason filter beside *Only failed*. The list shows every item
    with that reason, earlier attempts included, so it can hold more rows than the card counts; the link says "items",
    not "documents". Each card shows only when its section has an entry; the report card adds `summary.lastmodSkipped`
    as a line. Texts go in `labels.ts` and `messages.ts`.
  - **The admin assistant's `get_run`** cuts the report at `AdminToolRegistry.MaxText` (8,000 characters,
    `AdminTools.Runs.cs:35`). It leaves the `failures` examples out (the counts stay), which keeps the report short
    but does not guarantee it fits; a longer report is cut as today, with its marker. Its description
    (`AdminTools.cs:115`), which already names "failures by reason", names traps and deletions too.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`CrawlSourceRunner`, `SyncJobHandler`, `Runs.cs`),
  `src/Kalla.Worker.Engine/Commands/DeletionCommands.cs`, `src/Kalla.Worker.Connectors/Connectors/Crawl/**` (only
  if a report helper belongs there), `src/Kalla.AdminApi/**` (the `Run` report DTO, `get_run`),
  `src/admin-ui/src/**` (`RunView.vue`, `api/index.ts`, `api/types.ts`, `labels.ts`, `messages.ts`, specs),
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.AdminApi.Tests/**`, `docs/` (the operator's page on the run page, if
  one describes it).
- **Done when:** worker tests show:
  - on a crawl run with failed, blocked and 404 items (one URL failing, then succeeding, in the same run), a trap, a
    `lastmod` skip, a 304 and a held deletion: each count exact on the latest-item basis, the examples capped at 10,
    broken links apart from the other `http.404`, `traps` equal to `TrapStats`, `lastmodSkipped` counting the skip and
    not the 304;
  - `deletions` on three runs: one confirmed, one rejected, one superseded by a newer run, each section rewritten;
  - a URL-list run and an upload run with a deletion get `deletions` and no crawl sections, and no incomplete-runs
    record.

  `get_run`'s test shows the report without the examples and with the counts. The run page's Vitest specs cover each
  card shown and hidden and the reason filter; the page is shown in a browser on the FakeGateway stack with the demo
  seed (light and dark, 390 px), and the browser tests run locally. The changed classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** connectors §5.5 (the table) and §13 (the deletion guard and the proposals); admin §5.5.3 (the run page);
  engine §10.2 (run items); the report code in `CrawlSourceRunner.PrepareReconcileAsync`.

### [x] K-41 The admin assistant's page context sends the tab shown, the default one too (#1542) (#1620)

- **Do:** admin §18.2 (user, 2026-12-15): the page context's `tab` is the tab the page shows, not the address's `tab`
  query value. `useTabQuery` leaves a page's first tab out of the address, so today an assistant's *Build*, a knowledge
  base's *Overview* and a skill's *Draft* send no tab; two tabbed pages (`platform/ClientsView.vue`,
  `platform/PlatformResourceView.vue`) keep their tab without `useTabQuery`, and on `SkillView` the tab shown
  (`shown`, `:83`) is not always the query's.
  - `PageHeader` (`src/admin-ui/src/components/ui/PageHeader.vue`) registers its `helpTab`, which every tabbed page
    passes for *Help* (admin §19.4), the tab it shows but for the case below, with the page context, as
    `usePageObjectName` registers the object's name (`useAssistantContext.ts`): set while mounted, followed when it
    changes, cleared on unmount when it is still its own. *Help* and the assistant then name the same tab, defaults
    included, with no code in the pages.
  - A shared knowledge base's page (`CollectionView.vue`, the `shared` variant, `:374`) passes the address's tab, which
    may be one of the four it does not show (`?tab=content` shows *Overview*): it gets a `shown` as `SkillView` has
    (the tab when the variant has it, else `overview`), for `helpTab` and its tab panels, so *Help* and the assistant
    name the tab on screen.
  - The page context (K-25's `useAssistantContext`) sends the registered tab while the route is that page's, and the
    query value no longer. K-25's check of the value (`TAB`, a plain tab name) stays on what is sent.
  - The server side is unchanged: it orders the handbook files by the tab (§19.3) and ignores a value with no file.
- **Paths:** `src/admin-ui/src/components/ui/PageHeader.vue`, `src/admin-ui/src/composables/useAssistantContext.ts`
  and their specs; `src/admin-ui/src/views/CollectionView.vue` and its spec; `src/admin-ui/src/views/SkillView.spec.ts`.
- **Done when:** Vitest shows the context's `tab` on a page's first tab with no `tab` in the address, a change of tab
  followed, `SkillView`'s *Versions* sent when a non-owner's address says `draft`, a shared knowledge base's *Overview*
  sent (and its *Help* opening *Overview*) when the address says `content`, the tab dropped when the page is left, and a
  page without tabs sending none. In a browser on the FakeGateway stack, a question on an assistant's *Build* tab and on
  *Platform → Clients*' first tab names that tab's handbook file first (the frame's file order, admin §19.3). The
  changed specs pass 10 repeats.
- **Waits on:** K-25 (#1541), which adds the page context's `tab`.
- **Read:** #1542; admin §18.2 and §19.3; K-25's pull request.

### [x] K-42 `search_handbook` puts the open tab's file first (#1551) (#1623)

- **Do:** admin §18.2 and §19.3 (user, 2026-12-18): with a page context whose tab has a handbook file, the admin
  assistant's `search_handbook` puts that file's sections first. Today `HandbookSearch` ranks by the query alone, and
  the tab only orders the files the frame names. In the run against real models (to-verify row 194), the first search
  returned the tab's file in 17 of 18 tab turns but ranked it first in only 9.
  - **The reorder:** when the turn has a tab file (`HandbookPages.TabFile`, which `AdminAgentLoop` already computes for
    the frame), the tool searches for `HandbookSearch.MaxLimit` sections, whatever `limit` it was given. It then moves
    the sections whose `page` is the tab's file to the front, keeping the order of each group, and cuts the list to
    `limit`. The retrieval core caps one document at `MaxChunksPerDocument` sections (3 by default), so at most that
    many come to the front. With no tab file (no page context, no tab, a tab the bundle lists no file for, or the search
    off), it searches for `limit` as today.
  - **What stays the same:** one search and one embedding call per tool call, so the cost and its count against the
    turn don't change. `found` and `missed` don't change either: the coverage comes from the candidate lists before the
    cut, not from the number returned (`CoverageEvaluator`), and a search with no hits stays `missed`. The search is
    counted once in `HandbookSearchCounts`. The links (`tool_read`) and `routes[]` follow the new order.
  - **Help's search box is unchanged** (`POST /api/handbook/search`): it has no page context, and `HandbookSearch`
    keeps the query as its only input. The reorder is a pure public static function, `HandbookSearch.TabFirst(hits,
    tabFile, limit)`, that the tool calls after `SearchAsync`. It is not in `SearchAsync` or the retrieval core.
    `HandbookSearchContent`'s doc comment no longer says "in rank order".
  - **The plumbing:** `AdminToolCall` has no page context, and the tab file is a local of the loop's run method. It
    travels on `TurnState` to `AdminAgentLoop.CallAsync`, which passes it through `AdminToolRegistry.CallAsync` as an
    optional value on `AdminToolCall`. No other tool reads it, and the browser still sends only `route` and `tab`
    (§18.2).
  - **The frame's sentence stays** ("search for the open tab's subject first and prefer its file's sections"), and so do
    the tool's description and schema: `limit` still means the most sections returned.
- **Paths:** `src/Kalla.AdminApi/AdminAssistant/AdminTools.Handbook.cs`, `AdminToolRegistry.cs` and
  `AdminAgentLoop.cs`; `src/Kalla.AdminApi/Handbook/HandbookSearch.cs`;
  `tests/Kalla.AdminApi.Tests/AdminAssistantTests.Handbook.cs`, `AdminAssistantTests.HelpSearch.cs` and
  `HandbookSearchUnitTests.cs`.
- **Done when:** the unit tests show the reorder: the tab's sections first in their rank order, then the rest in
  theirs, the list cut to `limit`, and the input unchanged when no section is the tab's file or there is no tab file.
  The turn tests on the FakeGateway show these cases:
  - with a tab whose file ranks below `limit` among `MaxLimit` hits, `search_handbook` returns that file's sections
    first, and its `tool_read` links in that order (for example `limit: 1` with the tab's section ranked second);
  - with no page context, a page without a tab, or a tab with no file, it returns the query's order for `limit`;
  - the search is counted once and its cost is that of one search;
  - Help's search box keeps the query's order: its request has no page input, and its tests pass unchanged.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing. K-41 sends a tab on more pages (the default tab), which gives this reorder more turns to act
  on; neither waits on the other.
- **Read:** #1551 and its comment of 2026-12-16; admin §18.2 and §19.3;
  `plans/work/results/k-25-194-tab-file-names-weak-search.md`; K-25's pull request (#1541).

### [x] K-43 The audit log and quarantined files are kept as their settings say; the preview budget leaves the page (#1601) (#1635)

- **Do:** three settings are saved but nothing reads them (#1601). The user chose on 2026-12-20 to apply two and take
  the third off the page.
  - **The audit log's retention** (data-model §8, `audit.*`): `audit.rag_retention_audit_step(batch)`, a
    `SECURITY DEFINER` step function in a new migration, as `config.rag_retention_config_step` is
    (`20261030170604_AdminSessions.cs`): owner the migrator, `SET search_path = pg_catalog, pg_temp`, `EXECUTE` for
    `kalla_admin` only. It deletes rows of `audit."AuditLog"`, `"ToolCallEvents"` and `"ToolDefinitionObservations"`
    older than `Settings.AuditRetentionDays` in batches, does nothing while the value is null (kept for ever), and
    enforces the minimum of 90 days inside the function. Each run that deleted rows writes one `audit."AuditLog"` entry
    as actor `system:retention`. `RetentionService` runs it after the chat step, under an advisory lock of its own,
    `0x5241_4730_0016` (0x14 and 0x15 are taken; the list in `RetentionService`'s remarks is brought up to date).
    `ToolDefinitions.ObservationId` (no foreign key) may then name a purged observation; the drift check reads only the
    last 24 hours (`DefinitionDriftMonitor`). The `EXECUTE` grant goes into the three role scripts beside the config
    step's.
  - **Quarantined files' retention** (data-model §8, `content."QuarantinedFiles"`): `DocumentIngest` passes
    `Settings.QuarantineRetentionDays` to `QuarantineRecord.For`, read through `EngineSettings` (which gains it), so a
    new row's `PurgeAfter` follows the setting. Rows already written keep theirs.
  - **The preview budget:** `Settings.PreviewMaxUsd` stays a column (engine design §11), but the Settings page no longer
    shows it, and the handbook no longer names it, until a preview runs an LLM stage. Its field, label and hint go from
    `labels.ts` and the page's schema. The API keeps reading and writing it, so a later item only shows it again.
  - The two applied settings' hints and the handbook drop "saved but not applied yet"
    (`python3 -I scripts/handbook/generate.py`).
- **Paths:** `src/Kalla.Infrastructure/Persistence/Migrations/` (one new migration);
  `src/Kalla.AdminApi/Settings/RetentionService.cs`; `src/Kalla.Worker.Engine/Engine/DocumentIngest.cs`,
  `src/Kalla.Worker.Engine/Engine/EngineSettings.cs`,
  `src/Kalla.Worker.Connectors/Connectors/Malware/QuarantineRecord.cs`; `src/admin-ui/src/utils/labels.ts`,
  `src/admin-ui/src/platform/SettingsView.vue` (and the Settings schema, with their specs); `handbook/` (regenerated,
  and `handbook/pages/audit.md`, `handbook/pages/platform-settings.md`); `deploy/postgres/app-roles.sql`,
  `deploy/kubernetes/base/app-roles.sql`, `deploy/portainer/compose.portainer.yaml` (the `EXECUTE` grant);
  `handbook/reference/settings.md` (regenerated); the tests of each, `tests/Kalla.IntegrationTests/DatabaseRoleTests.cs`
  included.
- **Done when:**
  - **The audit step:** a test against the migrated database deletes an audit row older than the setting, keeps a newer
    one, and keeps both while the setting is null. The run writes one `system:retention` entry. `kalla_admin` can
    execute the function and cannot delete from `audit.*` directly.
  - **The quarantine setting:** a worker test shows a quarantined upload's `PurgeAfter` following
    `Settings.QuarantineRetentionDays`.
  - **The page:** Vitest shows the Settings page without the preview budget, and the handbook check passes.
  - The changed test classes pass 10 repeats. The admin UI change runs the browser tests locally, as AGENTS.md asks.
- **Waits on:** nothing.
- **Read:** #1601; data-model §1 (the roles), §8; engine design §11 (the preview); `RetentionService` and the config
  step's migration.

### [x] K-44 Admin follow-ups from K-26's reviews: model lists, prices, data protection, target sizes (#1605, #1602, #1597) (#1637)

- **Do:** the small admin faults thekim1 found during K-26 and its reviews, one pull request. Check each against the
  code first; a point that turns out not to hold is said so in the pull request, not built.
  - **#1605.1, whose model list:** the models response says whose list it is, the assistant's key's or the platform's.
    `GatewayModelAvailability.ListedAsync` lists the key's models only while `features.ActAsKey` is on.
    `AssistantView.vue`'s *not available* text and `handbook/pages/assistant-build.md` then name the right one.
  - **#1605.2, the draft preview as the key:** `AssistantDrafts.ProposeDraftAsync` calls `WarningsAsync` with `asKey`,
    as the Build tab does. The admin assistant's `save_assistant_draft` preview then warns as the Build tab does for the
    same draft.
  - **#1605.3, `admin-console` in an audience:** the audience route refuses `admin-console` (it is not an app the Access
    tab lists), with the route's validation error. An assistant that holds it in development data is rebuilt (no
    backward compatibility before production).
  - **#1605.4, an unpriced model:** the publish plan marks the estimate unknown when a model in it has no input price
    (`PublishPlan`, `prices.GetValueOrDefault`). The dialog then says that the price is unknown, as the test-question
    dialog does, instead of showing 0.
  - **#1605.5, the plan's token count:** `PublishPlan.PlanSql` sums `TokenCount` only over the chunk kinds the embed
    stage sends. Check this against the embed stage before changing it.
  - **#1602:** the `policy_rule` text at `DataProtectionEndpoints.cs:97` says what the operator can do today without the
    phase name, for example "only the history mode 'none' is available: chat content is not stored yet". Find what
    `GET /api/data-protection`'s first load of about 32 s waits on, and fix it when it is in the admin API. If it is
    elsewhere, open an issue naming the cause.
  - **#1597, target sizes:** the start-time links in a source page's *Runs* card and *Edit on the Topics tab* in the
    *Processing* card (`PipelineCard.vue`) are at least 24 px high, or spaced as WCAG 2.2 SC 2.5.8 allows, at 390 and
    320 px. `specs/accessibility.spec.ts` checks the source page at those widths too.
- **Paths:** `src/Kalla.AdminApi/` (`Gateway/GatewayEndpoints.cs`, where `GatewayModelAvailability` is,
  `Assistants/AssistantDrafts.cs`, `Assistants/AssistantAudiences.cs`, `Settings/DataProtectionEndpoints.cs`);
  `src/Kalla.Worker.Evaluation/Preview/PublishPlan.cs` and `src/Kalla.Pipelines/Jobs/PreviewPayloads.cs` (the
  unknown-price flag); `src/admin-ui/src/` (`views/AssistantView.vue`, `components/sources/PipelineCard.vue`,
  `views/SourceView.vue` (the Runs card), `components/sources/PublishPlanTable.vue`, `utils/labels.ts`,
  `utils/messages.ts`, `api/types.ts`); `handbook/pages/assistant-build.md`; `tests/e2e/specs/accessibility.spec.ts`;
  the tests of each.
- **Done when:** for each point, a test that fails before the change and passes after it (backend or Vitest; #1597's in
  the browser test below), or the pull request's note why the point did not hold. The first-load cause is named, with
  its fix or its issue. The browser tests (`pilot`, `accessibility`) pass locally, the source page at 390 and 320 px
  included. The changed test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** #1605, #1602, #1597; admin design §5 (the pages named) and §10.1 (accessibility); K-26's pull request
  (#1592) for the context.

### [x] K-52 pgvector 1.0.0, and the deployment updates the extension itself (#1626) (#1642)

- **Do:** take pgvector 1.0.0 (released 2026-12-08) in place of 0.8.7, on Postgres 17 as today, with an upgrade path that
  needs no SQL by hand (Decisions "Postgres hosting"; repo-and-deployment §5.2).
  - **The pins, together:** `images/postgres/Dockerfile` (`1.0.0-pg17-trixie` by digest, and its comment),
    `PostgresTag` in the AppHost, `TestPostgres.cs` in the TestKit, `expected_vector` in `deploy/postgres/test.sh`, and
    `SchemaTests` (its name no longer holds the version). Check that the image's Postgres minor is not older than today's.
  - **The extension's update.** `kalla-roles`, the superuser one-shot that runs before every `kalla-migrate` in the
    Compose form and the Portainer stack, also runs `ALTER EXTENSION vector UPDATE` in `ragdb`, from a file that
    kalla-bootstrap writes as it does the role rename's. It changes nothing when the version is current. A failure
    stops the update before the migrations. `rolling-update.sh` and the Kubernetes `deploy.sh` keep their own step.
  - **1.0's changes, checked against ours** (its upgrade notes): iterative HNSW scans on by default (the three service
    roles set `hnsw.iterative_scan` themselves; the migrator and the superuser get the new default), index scans no
    longer used without `LIMIT`, and the statement `VectorApproximate`, which has no distance filter. Read the source of
    1.0.0 for whether the HNSW index's on-disk format or version changed.
  - **Docs:** the upgrade guide's *Extensions* paragraph and `docs/portainer.md` say what happens by itself; the change's
    `.upgrade.md` says that the database image is new, so the database restarts (a short outage), and whether an index
    rebuild is needed.
- **Paths:** `images/postgres/**`, `deploy/postgres/**`, `deploy/compose.rag.yaml`, `deploy/portainer/**`,
  `deploy/upgrade/**`, `deploy/rolling-update.sh`, `deploy/kubernetes/**`, `src/Kalla.AppHost/Program.cs`,
  `tests/Kalla.TestKit/TestPostgres.cs`, `tests/Kalla.IntegrationTests/**`, `tests/Kalla.Benchmarks/**`, `docs/**`.
- **Done when:**
  - **An upgrade is shown** on a database made by the released `kalla/postgres` image (0.8.7) with the migrated schema
    and the partial HNSW `halfvec` index over at least 50,000 vectors: on the new image, through `kalla-roles` itself,
    `extversion` goes from 0.8.7 to 1.0.0, a second run changes nothing, and the index still serves the search without a
    rebuild, or the upgrade note says that a rebuild is needed and how long it took.
  - **Search is no worse:** on that data, recall@10 against the exact search and the p95 latency of `VectorApproximate`,
    with and without a collection filter, before and after, in the pull request, as the api's role. A loss of recall
    beyond the runs' spread, or p95 more than 20 % slower, goes to the user before the merge.
  - `deploy/postgres/test.sh` passes, the backend suite passes on the new image, and the Portainer stack's file is
    regenerated.
  - A backup made on 0.8.7 restores into a stack on the new image (`pg_restore` of `ragdb`), or the restore's existing
    refusal of another release is shown to cover it.
- **Waits on:** nothing.
- **Read:** #1626; pgvector's changelog and its README's *Upgrade Notes*; repo-and-deployment §5.2, §7.3, §7.4; data-model
  §1, §3.2; knowledge design §6.4. The `uv` image in #1626 comes again in a Dependabot pull request of its own.

### [x] K-53 *Reject* on a document already approved or marked a false positive (#1639) (#1644)

- **Do:** admin design §5.5 (*Documents*) and processing §9.5 (user, 2026-12-21): a wrong approval is corrected directly.
  The API and the worker accept a reject on any document (K-34), so this is the admin UI.
  - A document whose decision is `approved` or `false_positive` offers **Show highlights** and **Reject**, on the
    knowledge base's *Documents* tab and in the source page's personal-data report, to the same users as today. It does
    not offer *Approve* or *False positive* again. When a later set is flagged anew, the document needs a decision and
    offers all three, as today.
  - A rejected document still offers the two undo decisions, and an unflagged document with no decision offers nothing.
  - The rule is one function that both pages use (`piiActionable` is written twice today).
- **Paths:** `src/admin-ui/src/components/documents/PiiActions.vue`, `src/admin-ui/src/views/CollectionView.vue`,
  `src/admin-ui/src/views/SourceView.vue`, `src/admin-ui/src/utils/**`, their specs, `handbook/pages/**`.
- **Done when:**
  - Vitest shows, on both pages, which actions each state offers: needing a decision, approved, false positive, rejected,
    approved but flagged anew, and no decision and no flag;
  - an approved document is rejected in a real browser on the FakeGateway stack, and the row then says *Rejected*;
  - the browser tests (`pilot`, `accessibility`) pass locally, and the handbook says it.
- **Waits on:** nothing.
- **Read:** #1639; admin design §5.5; processing §9.5; K-34's pull request (#1632).

### [x] K-45 Re-learning proposes instead of replacing a hand-checked profile; a sample floor; the outcome reported (#1649)

- **Do:** connectors §5.6 as changed on 2026-12-20 (`proposals/self-learning-crawl.md`, findings 2 to 4 and 13). Worker,
  and the admin API's create; no migration (`SiteProfiles.AppliedVersionId` is nullable already).
  - **Proposed, not applied**, in the re-learning's commit (`LearnedSiteProfiles.cs:165-195`): a version whose check
    passes is still stored `proposed` when the applied version's origin is `manual`, or when
    `SiteProfileFollowUp.ChangesCrawl(applied, learned)` is true (with `excludedTypes` kept, only an identity change can
    make it so). The reasons (`check`, `manual`, `identity`) are written into the version's `Sample` beside the check
    (`src/Kalla.Pipelines/SiteProfiles/SiteProfileSample.cs` and its contract). A first learning (no applied version) is
    applied as today.
  - **Kept from the applied version**, before the check and the `unchanged` comparison: `excludedTypes`,
    `lastmodReliable`, the union of the applied and the learned `ignoreQueryParams`, and the applied `identityRule` when
    the identity check got fewer than two answers (`SiteProfileLearning.VerifyIdentityAsync`, `:189-224`, which today
    returns no rule then). With umea.se's manual profile (`contracts/site-profiles/v1/www.umea.se.profile.json`) a
    re-learning then differs only where learning saw something.
  - **A floor on the sample:** fewer than 10 HTML pages fails `site_profile.small_sample` beside `no_sample`
    (`SiteProfileLearning.cs:100-110`); the host keeps its preset or its applied version, and the learning is deferred
    as `no_sample` is.
  - **A failed first learning waits a week:** it inserts a `SiteProfiles` row (today's `DeferSql` only updates one,
    `LearnedSiteProfiles.cs:74-76`) with no applied version and `NextLearnAfter` a week on. The first-sync trigger
    (`CrawlSourceRunner.cs:142-144`, `:251-289`) learns when the host has no row, or a row with no applied version whose
    `NextLearnAfter` has passed. Every reader of `SiteProfiles` copes with such a row: `PostgresSiteProfileReader`, the
    re-learn trigger's join, the edit command (a first manual edit on such a row applies it), the admin list (it shows
    the host with no version), and `POST /api/site-profiles`, which refuses an existing row today
    (`SiteProfileEndpoints.cs:98`) and must take a row with no applied version as the host's first manual version, so a
    platform admin can still set what learning missed.
  - **The outcome in the report:** when a re-learning queued by a run finishes, it merges `outcome` (`applied`,
    `proposed`, `unchanged`, `failed`) and `version` into that host's entry of the queuing run's `siteProfiles` (the
    payload's `RunId`, stored as `LearnedFromRunId`): in the version's commit, or for `failed` (`no_sample`,
    `small_sample`, which return without a commit today, `SiteProfileLearning.cs:100-110`) in a write of its own. The
    comparisons keep `>=`; §5.6 says "by at least".
  - New SQL statements regenerate `tests/Kalla.Worker.Tests/sql-shapes.json` (`KALLA_UPDATE_CONTRACTS=1`).
- **Paths:** `src/Kalla.Worker.Engine/Commands/LearnedSiteProfiles.cs`,
  `src/Kalla.Worker.Engine/Commands/SiteProfileCommands.cs`, `src/Kalla.Worker.Engine/Engine/CrawlSourceRunner.cs`,
  `src/Kalla.Worker.Engine/Engine/SiteProfileRelearnTriggers.cs`,
  `src/Kalla.Worker.Evaluation/Preview/SiteProfileLearning.cs`,
  `src/Kalla.Worker.Processing/Processing/Html/SiteProfileLearner.cs`,
  `src/Kalla.Worker.Connectors/Connectors/Persistence/PostgresSiteProfileReader.cs`,
  `src/Kalla.Pipelines/SiteProfiles/**`, `contracts/` (the sample's schema, if it has one),
  `tests/Kalla.Worker.Tests/**`, `src/Kalla.AdminApi/Sources/SiteProfileEndpoints.cs` (the list and the create on a row
  with no version), `tests/Kalla.AdminApi.Tests/**`.
- **Done when:** worker tests show:
  - umea.se's manual profile re-learned on the fixture site after the `article` redesign
    (`SiteProfileRelearnCheckTests.Redesign`): stored `proposed` with the reason `manual`, the applied version and its
    five hand-set `ignoreQueryParams` unchanged, no follow-up sync;
  - a learned profile re-learned while only one id-only URL answers: the applied rule kept, the version applied when the
    text check passes, no full `sync`;
  - a re-learning that finds a new noise parameter: `proposed` with the reason `identity`;
  - a host whose sample has 9 HTML pages: `small_sample`, no version, a row with `NextLearnAfter` a week on; a sync a
    day later enqueues no learning, one eight days later does;
  - the run report's `siteProfiles` entry carries `outcome` and `version` after the re-learning it queued, and `failed`
    after one whose sample was too small;
  - an admin API test creates a manual profile on a host whose first learning failed.

  The changed test classes pass 10 repeats (`SiteProfileLearningTests` was flaky once, #1417).
- **Waits on:** nothing.
- **Read:** connectors §5.6, §12.3 and §13 (the deletion guard); `proposals/self-learning-crawl.md` (findings 2, 3, 4
  and 13); the A-46 result rows for #137 and #159 in `plans/archive/work/results-to-v0.14.0.md`.

### [x] K-46 The source preview learns a new host's profile and shows it, storing nothing (#160) (#1654)

- **Do:** connectors §5.6 *Learning* and admin design §6.4 as changed on 2026-12-20. Today the preview shows the
  detected preset for a host without a profile (`PreviewSegment.BeforeAfterAsync`, `PreviewSegment.cs:356-380`;
  `CrawlOptions.cs:25`).
  - In a `stage-preview` of crawl URLs or documents (the add drawer's unsaved source too), for each host the preview
    samples that has no applied profile at the level, the preview runs the learning (the sampling of
    `SiteProfileLearning` and `SiteProfileLearner.Learn`, the identity check included) without its store, and extracts
    the *After* text with the learned profile: origin `learned`, no version id, and a flag that it is not stored.
    Nothing is written to `SiteProfiles` or `SiteProfileVersions`; the crawl's first `sync` learns again.
  - The fetches go through the host budget with purpose `Preview`, as the learning job's do. `StagePreview` today
    fetches and processes one document at a time in one loop; it fetches the preview's own pages first, then learns with
    what is left of the 2-minute deadline less the 15 s margin and 30 s kept for the stages, then extracts and runs the
    stages. When the learning cannot reach K-45's 10 pages in time, the *After* is the preset's, with the reason.
  - The listing needs the source's sitemaps: the `stage-preview` payload carries them (an unsaved source's from the
    drawer, a saved one's from its settings); without them the learning lists robots.txt, `/sitemap.xml` and
    `/sitemap_index.xml` as the job does.
  - With `Crawl:LearnSiteProfiles` off (`CrawlOptions.cs:27`) the preview does not learn either and shows the preset, as
    today.
  - The preview panel (`src/admin-ui/src/components/sources/PreviewResult.vue`) says "Learned from N sampled pages;
    saved when the source first fetches" or why it fell back to the preset (texts in `labels.ts` and `messages.ts`).
- **Paths:** `src/Kalla.Worker.Evaluation/Preview/**`, `src/Kalla.Pipelines/Jobs/PreviewPayloads.cs` and the preview's
  result contract in `contracts/jobs/v1/`, `src/Kalla.AdminApi/**` (only if the preview result's DTO needs the new
  fields), `src/admin-ui/src/components/sources/**`, `src/admin-ui/src/api/types.ts` (`PreviewSiteProfile.origin` gains
  `learned`, `:1085`), `src/admin-ui/src/utils/labels.ts`, `messages.ts`, `handbook/pages/source.md` (regenerated),
  `tests/Kalla.Worker.Tests/**`, `plans/work/results/k-46-160-*.md`.
- **Done when:**
  - a worker test on the umea fixture site with no profile: the preview's *After* equals the learned profile's
    extraction, no `SiteProfiles` row is written, and at the external 1 request a second the preview finishes inside 2
    minutes, its time printed (#160 on the fixtures);
  - a test where the deadline leaves too little time: the *After* is the preset's, with the reason;
  - Vitest covers both texts of the panel; the panel is shown in a browser on the FakeGateway stack with the demo seed
    (light and dark, 390 px), and the browser tests run locally;
  - **live:** one preview of www.umea.se on a level with no profile, from a developer machine, within the user's
    go-ahead of 2026-12-20 (a local crawl of at most 300 umea.se pages at the municipal rate; this preview fetches about
    60), its time and the learned fields recorded as `plans/work/results/k-46-160-…`.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing any more: K-45 is merged (#1649; both change `SiteProfileLearning.cs`, and the 10-page floor is K-45's).
- **Read:** connectors §5.6, §6.3; admin design §6.4; engine design §11 (the preview's deadline and isolation).

### [x] K-59 A site that starts to need a sign-in loses no content (#1660) (#1673)

- **Do:** the proposal's phase 0 (`plans/proposals/signed-in-sources.md`, *What the code does today* and *Knowing that it is
  signed out*), for every source, open ones too. No new setting and no credential.
  - **One detector** of a sign-in page for every fetched HTML answer, HTTP and rendered: a password field on a page with
    little other text, or a redirect (HTTP, HTML, script) that ends on one. A page whose content is there, with a sign-in
    box in its header, is not one. The outcome is `failed` `http.sign_in_page`: nothing is stored, and the good content stays.
  - **A wall never deletes.** A known document whose page answered with a sign-in page, or with a temporary redirect out of
    the scope, is not a `not-seen` candidate, nor are the pages below a start page that did so (connectors §3.2). Such a
    failure counts towards `persistent-failure` only as 401 and 403 do today.
  - **A URL list** follows a redirect to another host only when the answer there is not a sign-in page. Find out whether a
    listed address that redirects inside its site to an unlisted page is stored and then removed in every run; if so, open
    an issue.
  - **The preflight and the source preview** say *sign-in page found* and name the host, and don't report the page as readable.
  - **A robots.txt answered with HTML** is no rule file: treated as an unreachable one (connectors §5.1), not as "no rules".
  - **The renderer's requests:** headers and bodies that belong to a host are dropped at a change of host.
  - Texts in `labels.ts` and `messages.ts`; the runbook and the handbook's source page say what the failure means.
- **Paths:** `src/Kalla.Worker.Connectors/Connectors/**`, `src/Kalla.Worker.Engine/Engine/CrawlSourceRunner.cs`,
  `src/Kalla.Worker.Engine/Engine/SyncJobHandler.cs`, `src/Kalla.Worker.Evaluation/Preview/**`, `src/Kalla.Pipelines/**` (the
  outcome codes), `src/admin-ui/src/**` (texts, the preflight's result), `handbook/**`, `docs/runbook.md`, the tests of each.
- **Done when:** each row of the proposal's table has a test that fails before the change: a page that turns into a sign-in
  form, by 200, by a redirect inside the scope and by one to another host, keeps its text and is not deleted, in a crawl, a
  URL list and a rendered source; a small source (under 5 documents) whose start page gets a wall loses nothing; robots.txt
  as HTML; a cross-host redirect in the renderer without the first host's headers. Pages that are not sign-in pages pass:
  one with a sign-in box in the header, an article about signing in, a short page with a search form. The corpus of saved
  umea.se pages gives no false hit. The changed test classes pass 10 repeats. For the admin UI's texts the browser tests run
  locally.
- **Waits on:** nothing.
- **Read:** #1660; the proposal; connectors §3.2, §5.1, §5.3, §8.3, §13; `PageSignals.cs`, `CrawlSourceRunner.cs`.

### [x] K-54 The server `kalla-mcp-evenemang` and its tool `search_events`, on a fixture (#1657)

- **Do:** tools design §8.6 and the contract in `plans/proposals/events-tool.md` §3 and §5. A new project beside
  `src/Kalla.Mcp.Kommun`, by the same conventions (§8.1), which reads a file and makes no outbound request but the token
  check's.
  - **The reader:** `IEventSource` with one implementation, `Events:SourceFile`, refused outside Development. A parser
    takes a whole HTML page, finds the marker `angular.module("SchoolBreakListing").value("config", angular.fromJson(`
    and reads one JSON value after it (`Utf8JsonReader`, no regular expression over the JSON). It validates as the
    proposal's §4 says and returns either a catalogue or the reason it was refused. Times are Europe/Stockholm; the
    page's `timeZone` is ignored.
  - **The tool** as the contract has it: input, rules, grouping, statuses, notes, limits, masking and link hosts. "Now"
    comes from `TimeProvider`; `Events:Now` (refused outside Development) sets a start time for it, since the fixture ends
    2027-01-10 and K-58 needs each question's clock. The text block is written without escaping å, ä and ö and measured against 12,000
    characters after it is serialised (`ToolResults.Structured` escapes them, so it is not used).
  - **Copy, don't point:** `plans/proposals/events-tool/events.json` and `questions.json` go to the test project's
    `Fixtures/`, with `events-page.html`, a small page with the marker around that JSON, which is the file the source
    reads. The plan's files stay as they are.
  - **Locally:** the AppHost runs it as `mcp-evenemang` (7406, 5406) on `events-page.html` with `Events:Now` 2026-12-22 08:00, with the client, role and client
    scope `kalla-mcp-evenemang` in `dev/keycloak/fors-realm.json`, as `kalla-mcp-kommun` has them.
    `docs/develop/local-development.md` says so.
  - The golden `tools/list`, and the lines in `Kalla.slnx` (a small pull request of its own, `AGENTS.md`).
- **Paths:** `src/Kalla.Mcp.Evenemang/**`, `tests/Kalla.Mcp.Evenemang.Tests/**`, `src/Kalla.AppHost/**`,
  `dev/keycloak/fors-realm.json`, `Kalla.slnx`, `docs/develop/local-development.md`,
  `changes/work-K-54-events-server-and-tool.md`.
- **Done when:**
  - all 15 rows of `questions.json` pass: with the row's clock and arguments, the tool returns the expected status,
    range, number and events with their occurrences;
  - tests cover: every `period` on a weekday, a Saturday and a Sunday, and over New Year; an event over midnight; a
    summer date; `period` with `from`, and `to` before `from`; one name with two texts staying two events; more than 14
    occurrences; the 12,000 limit with `more`; `no_match` with `other_titles`; `outside_data` on both sides; `empty`;
    stale at 6 hours and the error at 72;
  - parser tests: no marker, two markers, cut JSON, no `categories`, 4 % and 6 % bad rows, a row on another host;
  - text tests: tags, control characters, an e-mail address, a phone number, a web address, and a text that gives the
    model orders, which comes out as plain data;
  - the contract, auth, golden, convention and description tests of `Kalla.Mcp.Testing` pass; a test shows that the
    process makes no request during a call;
  - on the AppHost with the FakeGateway: the server is registered, approved and granted, and a test-panel question that
    scripts a call to `evenemang_search_events` shows the result (screenshot in the pull request).

  The new test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** tools design §4.8, §5.4, §8.1, §8.5, §8.6; `plans/proposals/events-tool.md` §1, §3, §4 (*Validation*), §5, §9;
  `src/Kalla.Mcp.Kommun` and its tests.

### [x] K-47 Parse observations record the rule, the build and the full type, and show on the document page (#1651)

- **Do:** processing §3.5 *Observations*, data-model `ParseObservations` and admin design §4.5
  (`GET /api/documents/{id}`) as changed on 2026-12-20 (`proposals/self-learning-crawl.md`, finding 8).
  - **A migration:** `DocumentType` and `Strategy` widen to `varchar(255)` (today cut to 30 characters,
    `ParseObservations.cs:33-34`: every OOXML type reads `application/vnd.openxmlformats`); new
    `ParseRule varchar(200) NULL` and `ParserBuild varchar(100) NULL`; the index on (`Domain`, `PathPattern`,
    `DocumentType`) gains `Classification` in front, and a new one on (`DocumentId`, `ObservedAt`) serves the document
    page.
  - **The writer** (`ParseObservations.Create`, `DocumentIngest.cs:334-338`): the applied rule from
    `ParsedDocument.ParseRule` (`ParserRoute.cs:116`, `:245`; `default@…` included, null for HTML and text), the
    parser's `build` from its result (`src/Kalla.Worker.Processing/Parsing/ParserContract.cs`), and `Metrics.tables`,
    the sum of the pages' `table_count`, which `ParserRoute` carries to the parsed pages (today dropped, `:425-432`).
  - **`reprocess-document`** writes its row where its segment ends in the embed hand-off (the `Embed` case,
    `ReprocessDocumentHandler.cs:163-167`, which sets the facts and enqueues the embed job), as `DocumentIngest` does.
  - **The unused store goes:** `PostgresParseObservationStore` and its registration
    (`PostgresProcessingStores.cs:243-262`, `EngineExtensions.cs:70`).
  - **The document page:** `GET /api/documents/{id}` returns the latest five observations, newest first (observed at,
    strategy, rule, parser build, score, metrics); the document drawer (`DocumentDrawer.vue`) shows a *Parse quality*
    section with the latest one (strategy and page shares, rule, score, OCR confidence, tables, empty pages) and the
    older ones behind a disclosure. Texts in `labels.ts`.
  - A-46's trigger reads `DocumentType IN (html, xhtml)` and keeps working. New SQL regenerates the worker's and the
    admin API's `sql-shapes.json`.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (one migration, `IngestionContentModel.cs`),
  `src/Kalla.Domain/Entities/IngestionEntities.cs`, `src/Kalla.Worker.Processing/Processing/Persistence/**`,
  `src/Kalla.Worker.Processing/Processing/Parse/ParserRoute.cs`,
  `src/Kalla.Worker.Processing/Processing/ProcessingModel.cs` (`DocPage` carries the table count, `:88`), the
  public-surface suppressions of the removed store (`src/Kalla.Worker.Processing/PublicSurface.cs:274`, `:290`),
  `src/Kalla.Worker.Processing/Parsing/ParserContract.cs`, `src/Kalla.Worker.Engine/Engine/DocumentIngest.cs`,
  `src/Kalla.Worker.Engine/Engine/EngineStore.cs`, `src/Kalla.Worker.Engine/Engine/EngineExtensions.cs`,
  `src/Kalla.Worker.Engine/Commands/ReprocessDocumentHandler.cs`, `src/Kalla.AdminApi/Documents/DocumentEndpoints.cs`,
  `src/admin-ui/src/components/documents/**`, `src/admin-ui/src/api/**`, `src/admin-ui/src/utils/labels.ts`, the tests
  of each.
- **Done when:**
  - worker tests: a DOCX's row has its full media type; a PDF matched by `protokoll` has `ParseRule` `protokoll@…`, a
    parser build and `tables`; an HTML page's `Strategy` is whole and its `ParseRule` null; a `reprocess-document` of an
    HTML page writes a row;
  - a test against the migrated database shows the columns and both indexes;
  - the admin API's document test shows the observations, newest first; Vitest covers the drawer's section;
  - the drawer is shown in a browser on the FakeGateway stack with the demo seed (light and dark, 390 px), and the
    browser tests run locally.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** processing §3.5, §8; data-model `ParseObservations`; admin design §4.5 (documents); the parser's result
  contract (`src/parser/ume_parser/models.py`, `PageSignals`).

### [x] K-48 What learning did, shown: the run page's site-profile card, the profile's history, one-click rollback (#1663)

- **Do:** admin design §4.5 (site profiles), §5.5.3 (the run page's cards) and §5.8 (site profiles) as changed on
  2026-12-20 (`proposals/self-learning-crawl.md`, finding 5).
  - **The run page:** a *Site profile* card in `RunView.vue` from `Runs.Report.siteProfiles` (the admin API's run DTO
    carries the section): per compared host, the three measures (baseline → run), the drop's reasons in plain English,
    and what the re-learning did (none, queued, scheduled for a date, and K-45's outcome) with a link to the version
    under Settings → Site profiles. Shown only when the section has an entry.
  - **The profile's history:** `GET /api/site-profiles/{id}/versions` returns, per version, origin, state, who created
    and applied it and when, the check's summary, a proposal's reasons (K-45) and `LearnedFromRunId`; the detail on
    Settings → Site profiles lists them, newest first, the run linked to its page.
  - **One-click rollback:** a migration adds `SiteProfiles.PreviousVersionId` (data-model), set wherever a version is
    applied (`SiteProfileRows.ApplyAsync`) to the one it replaces; `POST /api/site-profiles/{id}/rollback` without
    `toVersion` goes to it (409 when there is none; `SiteProfileRollbackRequest.ToVersion`, a required `[Range]` int
    today, `SiteProfileEndpoints.cs:365-366`, becomes optional). The detail gets **Restore the previous version** (one
    click with a confirmation naming the version) beside **Restore to version …**. Times are not used to order versions.
  - The handbook's run and site-profile pages say what the card and the history show
    (`python3 -I scripts/handbook/generate.py`). Texts in `labels.ts` and `messages.ts`.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (one migration),
  `src/Kalla.Domain/Entities/IngestionEntities.cs`, `src/Kalla.Worker.Engine/Commands/SiteProfileCommands.cs` (and where
  `ApplyAsync` lives), `src/Kalla.AdminApi/Sources/SiteProfileEndpoints.cs`,
  `src/Kalla.AdminApi/Sources/RunEndpoints.cs`, `src/admin-ui/src/views/RunView.vue`, `src/admin-ui/src/platform/**`,
  `src/admin-ui/src/api/**`, `src/admin-ui/src/utils/labels.ts`, `messages.ts`, `handbook/`, the tests of each.
- **Done when:**
  - admin API tests: the versions list with origin, who, reasons and the run; a run's detail with `siteProfiles`;
    rollback without `toVersion` after learn → edit → rollback → rollback goes back and forth between the last two
    applied versions, and answers 409 on a profile with one version;
  - a worker test shows `PreviousVersionId` set by a learning, an approval, an edit and a rollback;
  - Vitest covers the card shown and hidden, the history and the one-click restore; the pages are shown in a browser on
    the FakeGateway stack with the demo seed (light and dark, 390 px), and the browser tests run locally.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing any more: K-45 is merged (#1649; the outcome in the report and the proposal's reasons).
- **Read:** admin design §4.5, §5.5.3, §5.8; connectors §5.5 (the report table) and §5.6; data-model `SiteProfiles`.

### [x] K-67 A rejected site profile is not proposed again (#1650) (#1683)

- **Do:** connectors §5.6 as changed on 2026-12-22 (#1650, its first point only). On a host whose quality drop stays, every
  due re-learning can store the profile an admin has already rejected again, with a new item on Home each week.
  - In the re-learning's commit (`LearnedSiteProfiles.RelearnAsync`), under the profile's row lock: when the learned profile
    equals a `rejected` version that was checked against the version applied now (`Sample.check.againstVersion`), nothing is
    stored. `NextLearnAfter` moves as for any outcome, and the run's entry gets the outcome `rejectedBefore` with the
    rejected version's number. Profiles are compared as the `unchanged` test compares them.
  - A rejected version without a check, or one checked against another version, does not count: once another version is
    applied, the same profile can be proposed again.
  - The run page's card (K-48) says "Yes, with a result that was already rejected as version N. Nothing was proposed." The
    handbook's site-profile text says it.
- **Paths:** `src/Kalla.Worker.Engine/Commands/LearnedSiteProfiles.cs`, `src/Kalla.Pipelines/**` (the result's outcome),
  `contracts/**`, `src/admin-ui/src/components/runs/**`, `src/admin-ui/src/utils/labels.ts`, `handbook/**`, the tests of each.
- **Done when:** worker tests show: rejected, then learned again the same: no version, no Home item, the outcome in the
  report; learned differently: proposed; rejected, another version applied, learned the same: proposed; two rejected
  versions, the older one learned again: not proposed. Vitest covers the card's text. The browser tests run locally. The
  changed test classes pass 10 repeats.
- **Waits on:** K-48 (the card).
- **Read:** #1650; connectors §5.6; K-45's and K-48's pull requests (#1649, #1663).
