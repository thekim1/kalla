# Finished queue items up to v0.16.0


The finished items of `plans/work/items/`, moved here unchanged (but for the heading, as `### [x]`) when `v0.16.0` was
released (2026-12-26). History: it does not bind. An item is found by its ID (`K-13`); `plans/work/items/` holds only
open and waiting items.

### [x] K-56 `kalla-mcp-evenemang` on Compose, Portainer and Kubernetes, off by default (#1698)

- **From K-55 (#1690):** a container started without `Events__SourceUrl` fetches the real page at once, so every image, network and
  Compose check sets a page of its own; the runbook's *Alerting* gets the age above 6 hours **and** no `outcome=ok` for some
  hours (the age is not sent while there is no copy); the server uses no proxy and needs a direct way to the page's host.
- **Do:** `plans/proposals/events-tool.md` §8 (tools design §8.3, §8.6), everything as `kalla-mcp-kommun` has it:
  `git grep -l mcp-kommun` lists the places.
  - **Compose and Portainer:** the service under the profile `mcp-evenemang`, zone `tools-hosted`, on `mcp` and
    `mcp-evenemang-egress` (172.30.9.0/24 in `compose.hardened.yaml`). The bootstrap issues its certificate and names a
    missing provider or credential; `init-deployment.sh` knows the profile; the host firewall allows the provider, the
    OTLP endpoint and the host of `KALLA_EVENTS_URL`; `rolling-update.sh` restarts it. The Portainer file is regenerated.
  - **Kubernetes:** `components/mcp-evenemang` with its NetworkPolicies, and `create-secrets.sh --mcp-evenemang`.
  - **Sign-in:** the client, role and scope in `deploy/keycloak/rag-additions.tools.json`; `evenemang` in
    `infra/entra/tools.bicep`.
  - **Variables**, each with a default: `KALLA_MCP_EVENEMANG_IMAGE`, `KALLA_MCP_EVENEMANG_AUDIENCE`, `KALLA_EVENTS_URL`.
  - **Release and CI:** the image is built, scanned, signed and pinned with the others; until a release has pinned it,
    the default is a placeholder, as `mcp-kommun`'s was. `verify.yml`'s network checks cover the new server.
  - **The page *Platform → Health*** shows it like `kalla-mcp-kommun`; `PlatformHealth.cs` names one server today.
  - **Docs:** `docs/tools.md` (what it is, turning it on and off, the registration values of the proposal's §5, the
    alarm, how old data shows), `docs/network-and-ports.md`, `docs/keycloak.md`, the handbook's tool-server and health
    pages, and advice for a website source on the same page (the proposal's §7). An `.upgrade.md` note says that nothing
    changes until the profile is on and that an existing realm needs the additions again.
- **Paths:** `deploy/**`, `infra/entra/**`, `.github/workflows/**`, `src/Kalla.AdminApi/Health/**`,
  `tests/Kalla.AdminApi.Tests/**`, `docs/**`, `handbook/**`, `changes/work-K-56-events-server-deployment*.md`.
- **Done when:**
  - without the profile, the rendered Compose, Portainer and Kubernetes files have no new running service;
  - with it, on a local Compose stack, the server is healthy, *Test connection* lists one tool, and the worker cannot
    reach it. `KALLA_EVENTS_URL` points at a local `https` page with the fixture, on a certificate of the
    stack's CA, so nothing goes to the live site. The server also trusts the public CAs, as the worker does with the same
    `SSL_CERT_FILE`;
  - the firewall's `--dry-run` shows the three destinations and nothing else for its network;
  - `ToolRealmAdditionsTests` shows a token for this server only, which `kalla-mcp-kommun` refuses, and the reverse;
  - the deploy tests pass, and an upgrade from the last release with the profile `mcp` on changes nothing by itself.
- **Waits on:** K-55.
- **Hand-off:** an `area:deploy` issue for `plans/architecture.md` (a container, a network and a profile).
- **Read:** tools design §8.3, §8.6; repo-and-deployment §6.1, §6.2, §7; Decisions "Deployment values across releases".

### [x] K-60 Closed sources, for sites that everyone who works here can read (#1658) (#1707)

- **Do:** the proposal's *Choice 2* (with *As built first*) and the rows of its risk table that it names. A crawl or URL-list
  source can be marked **closed**, with the answer to *Who can read these pages today?* No credential yet: this serves a
  site that lets the server's address in.
  - **Three answers are shown, one is accepted:** *everyone who works here*. *Some departments or groups* and *it differs, or I
    don't know* are refused with the proposal's texts, in the API as in the page. K-68 adds the second.
  - Never `public`: a closed source is refused in a `public` knowledge base, and neither level can be lowered.
  - The mark can't be taken away. The knowledge base stays closed until every closed source in it is deleted and its
    documents are purged. An open source can be marked closed; its knowledge base is closed from then on.
  - MCP is off for a closed knowledge base until a platform admin turns it on: `/mcp` and the knowledge routes for token
    callers, checked at each request, so that audiences saved before the mark give nothing. Saving audiences is `Manage`
    today; the switch is a platform admin's, and audited.
  - Sharing works as for any `internal` knowledge base, with the proposal's *inform* lines on the sharing page and where an
    app without users of its own gets an assistant that links it.
  - The confirmations of the risk table that need no credential (everyone gets what the server can read; the site's owner
    has agreed, by whom and when), on one page, once, saved with who and when, and in the audit log. The mark takes `Manage`.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Domain/**`, `src/Kalla.AdminApi/**`, `src/Kalla.Api/**` and
  `src/Kalla.Answering/**` (only where access is checked), `contracts/**`, `src/admin-ui/src/**`, `handbook/**`, `docs/**`, tests.
- **Done when:** a test for each rule and for each way around it (API, UI, admin assistant's tools, a copied or changed
  source, another knowledge base's level, a move to another department, `/mcp`, a snapshot from before the mark); the
  permission matrix; the pages in a browser and the browser tests locally. The changed test classes pass 10 repeats.
- **Waits on:** K-59.
- **Hand-off:** the rules' place in the design documents, for a design session, listed in the pull request.
- **Read:** the proposal, *Choice 2*, *Risks*; Decisions "Sources that need a sign-in", "Organisation"; identity design §8.

### [x] K-61 The connection is approved for a year, and its hosts are reserved (#1658) (#1722)

- **Do:** the proposal's *Choice 3*: the source's admin (`Manage`) states account, consent and readers; a platform admin
  approves hosts, method, account and consent for 12 months. A new host, account, method or wider readers need a new
  approval. Home reminds 30 days before the end; then the crawl stops, and after 90 more days the closed content leaves the
  index until somebody renews. An approved closed host is reserved: no other source, preflight or preview fetches it, and
  previews of it are for `Manage` in the owning department, audited. Hosts closed before this item are approved again.
- **Paths:** as K-60, with `src/Kalla.Worker.Engine/**` (the stop, the 90 days) and `src/Kalla.Worker.Evaluation/Preview/**`.
- **Done when:** tests for each step with a fake clock, for the reservation from every path that can fetch, and for the
  renewal bringing the content back without a crawl; the browser tests locally; the handbook. 10 repeats.
- **Waits on:** K-60.
- **Read:** the proposal, *Choice 3*; admin design §5.5, §8 (Home).

### [x] K-62 A closed source has its own frontier and raw content (#1658) (#1723)

- **Do:** the proposal's *The crawl itself*, "A partition per closed source": frontier, claims, fetch jobs, links and raw
  content keyed by source, so that a page fetched for a closed source never serves another one, or the reverse. Site
  profiles stay per level and host; a learning for a closed source samples only within it, and its sample addresses are
  shown only to those who may see the source. Turning a source closed fetches everything again into its partition, by K-69's path.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Worker.Connectors/**`, `src/Kalla.Worker.Engine/**`, tests.
- **Done when:** tests with one address in a closed and an open source at the same level, in both orders, at the same time
  and after a restart: two requests, two raw objects, no shared row; deletion, purge and the orphan passes work per
  partition; the releaser's query cost is measured as K-28 did. 10 repeats.
- **Waits on:** K-60 and K-69.
- **Read:** the proposal, *What the code does today* (sharing), *The crawl itself*; connectors §6; K-28's result.

### [x] K-66 A second personal-data decision is refused, not audited and dropped (#1617) (#1677)

- **Do:** #1617 (user, 2026-12-21): `POST /api/documents/{id}/pii-clear` while an earlier clear of the document is still
  queued or running writes the audit entry and answers with a `jobId`, but the queue drops the job (dedup
  `pii-clear:{documentId}`), so the audit names a verdict that never applied.
  - A job the admin's change path enqueues can be marked as **one that must run**. The change path reads the ids the queue
    returns; when a marked job was deduplicated away, the whole change rolls back, its audit entry with it, and no
    security event 6001 is written. The endpoint answers 409 with an error code of its own.
  - `clear-pii-flag` is marked, and `reject-pii-document` (user, 2026-12-23; #1667): a second reject dropped behind the
    first would lose to an approval decided between them. Every other command keeps its dedup as it is: a second identical request still answers as
    today.
  - The admin UI says that another decision on the document is being applied and asks to try again; the dialog keeps what
    was typed.
- **Paths:** `src/Kalla.Domain/Ports/IJobQueue.cs` (the mark), `src/Kalla.AdminApi/Common/AdminContext.cs`,
  `src/Kalla.AdminApi/Common/CommandJobs.cs`, `src/Kalla.AdminApi/Documents/DocumentEndpoints.cs`,
  `src/Kalla.Domain/Admin/AdminErrorCodes.cs`, `src/admin-ui/src/components/documents/PiiActions.vue`,
  `src/admin-ui/src/utils/messages.ts`, `handbook/**`, the tests of each.
- **Done when:**
  - with a clear of the document queued, and with one running, a second clear with another verdict answers 409, and the
    audit log, the security events and the queue hold only the first; the test fails without the change;
  - once the first has run, the same request is accepted and `Documents.PiiDecision` is the second verdict;
  - a command that is not marked, sent twice, answers as before;
  - Vitest shows the message and the kept reason; the changed .NET test classes pass 10 repeats, and the browser tests
    (`pilot`, `accessibility`) pass locally.
- **Waits on:** nothing.
- **Read:** #1617; processing §9.5; admin design §4.4 and §5.5; data-model §4 (*Dedup*); K-33's pull request (#1615).

### [x] K-69 A source's new level reaches the documents it has (#1708) (#1710)

- **Why:** a document keeps the level it was created with (`DocumentStore.UpdateSql`), so a source raised from `public` to `internal`
  goes on storing new text of its old pages as `public`, without encryption, and the purge leaves a raw copy behind.
- **Do:** engine design §15, *A source's level changes*, all six rules, for crawls, URL lists and uploads, raised and lowered.
  - The edit drawer says what the change does before it is saved: everything is fetched or processed again, and what that takes.
    The source's page shows how many documents are still at the old level.
  - Purges of raw content built from a document's level find what was written (`DocumentPurge`, and every other place that builds
    a blob key from a level).
  - Sources whose level was changed before this release are brought right by the same path, without anybody asking for it.
  - A source with documents at a lower level can be marked as not open to everyone once none is left; K-60's refusal then
    says that the pages are being fetched again, when they are.
- **Paths:** `src/Kalla.Worker.Engine/**`, `src/Kalla.Worker.Connectors/**`, `src/Kalla.AdminApi/Sources/**`,
  `src/Kalla.Infrastructure/**`, `src/admin-ui/src/**`, `contracts/**`, `handbook/**`, `docs/**`, tests.
- **Done when:**
  - an engine test per source type raises the level and then finds **no** row, chunk set or blob of the source at the old level
    after the sync and the sweeps, reading the store itself; the same lowered; answers work all the way through;
  - tests of a run and of each job class in progress at the change, a page gone from the site, an attachment, a page that two sources
    at one level share, a paused source, a held document, and a failed embedding halfway;
  - an upload stored before the change can still be read and downloaded after it;
  - the browser tests locally. The changed test classes pass 10 repeats.
- **Waits on:** K-60.
- **Read:** engine design §7.5, §8, §15; connectors design §12.3, §13; data-model §7, §8, §9.
