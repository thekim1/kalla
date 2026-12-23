# Work items

The queue: one file per open item, `<id>-<slug>.md` (the ID in lower case). Rules:
[`../../../AGENTS.md`](../../../AGENTS.md) (*Working on an item*). Context: [`../../roadmap.md`](../../roadmap.md).
An item is a slice a user would recognise: worker, migration, API, page, handbook text and Compose variable together.
Finished items move to [`../../archive/work/`](../../archive/work/) at each release; find one there by its ID.

## The file

A short header a script can read, then the item as `# <ID> <title>` with its *Do*, *Paths*, *Done when*, *Waits on*
and *Read* lines:

```
---
id: A-46
status: ready
order: 100
waits-on: [A-45]
area: connectors
wave: "P2 wave 3: ingestion breadth"
---
```

- **`status`:** `ready` (can be taken), `waiting` (an item or input in *Waits on* is not there yet), `held` (the user
  holds it; don't take it), `live` (needs the live block's inputs; don't start it early), `built-live-check-open` (the
  code is merged, only its live check is left), `done` (set by the pull request that finishes it).
- **`order`:** the queue position; lower comes first. The items that came from stream a's queue start at 100, stream
  b's at 300, the main session's at 500; a new item takes a free number where it belongs.
- **`waits-on`:** the IDs and inputs its *Waits on* line names, `[]` when none. `status` says whether it still waits.
- **`area`:** one of `worker`, `parser`, `connectors`, `deploy`, `ci`, `admin`, `api`, `chat`, `knowledge`, `tools`,
  `docs`, `live`.
- **`wave`:** the heading below that holds the wave's notes.

## Taking an item

1. **The next item** is the one with the lowest `order` and `status: ready` that no open pull request claims:
   `python3 -I scripts/plan-entries.py queue` lists the ready ones by `order`, each with the open pull request that
   claims it (a `work/<id>-…` or `design/<id>-…` branch, or the ID at the start of its title), and names the next;
   `--all` lists every status. The guard job's `plan-entries.py check` refuses a header with a missing field, an
   unknown `status` or `area`, a repeated `id` or `order`, or a `waits-on` ID that exists neither here nor in
   [`../../archive/work/`](../../archive/work/).
2. **Claim it** with a draft pull request before any code: branch `work/<id>-<slug>` from an up-to-date `main`, an empty
   first commit `git commit --allow-empty -m "Claim <id>: <slug>"`, then `gh pr create --draft`. The draft is the claim,
   on either machine; there is no other register.
3. **Tick it** in the pull request that does the work: set `status: done` and add `(#PR)` to the heading. That pull
   request may change its own item file and its results (`plans/work/results/<id>-…`), nothing else under `plans/`
   (the guard job's protected-paths check, `scripts/check-ownership.py`, refuses the rest). So an item names no line of
   a case page (`plans/cases/**`) or another design document as its result: the design session that next touches the
   page records it, as it brings `roadmap.html` up to date (user, 2026-12-15; #1540).

## Where items come from

A request for work, from the user, another session or an implementer, arrives as a GitHub issue (#1366, the health
page, for example). A design session takes it on a `design/<slug>` branch: it writes a proposal in
[`../../proposals/`](../../proposals/) when there is something to choose (open questions go to the user as four
alternatives with one recommendation), records the answers (a Decisions entry or the proposal's *Decided*), and writes
the item files: vertical (migration, API, page and docs together), and a big item when it needs parts
([`big-item-prs.md`](../../proposals/big-item-prs.md)). New items take the next free number of the series `K-` (from
`K-1`); `A-`, `B-` and `M-` stay for the items that had them. Only `design/…` branches create item files, so two
sessions never take the same number. The issue gets a comment naming the items and is closed when they are written.
Implementers never write `plans/**` to get work queued: they open the issue.

## Waves

Each wave's notes as they stood in the queues. Those written for the two streams name the side that built a part
("stream a" for the worker, parser, connectors, deploy, CI and docs; "stream b" for the schema, the APIs, the admin
pages and chat); read them as areas, not owners.

### P2 wave 3: ingestion breadth

User, 2026-11-26; #1135; Decisions "P2 starts before go-live".

The roadmap's *P2 Broaden*, wave 3. #511's split comes first, so the later items land in the split libraries: an
item's `src/Kalla.Worker*/**` means the worker host and its libraries (not the paths the old ownership map kept for stream b,
`Processing/Pii/**` and `Engine/HnswIndexHealth.cs`, wherever #511 moves them). A table or column the design names goes
into a migration by stream b (`src/Kalla.Infrastructure/Persistence/**` is b's): the item names the B item that
carries it. Show what a crawl or preview changes on the FakeGateway stack with the demo seed before the PR.

### P2 wave 3: tools and MCP

User, 2026-11-26; #1135; Decisions "Skills", "Tools and MCP".

The roadmap's *P2 Broaden*, wave 3: read-only tools under Källa's own identity (`client-credentials`, tools §4.6, §5.5);
per-user tools (on-behalf-of, identity §9), write tools, `external` servers, the separate `kalla-tools` service, `/mcp`
resources, prompts and `ask_assistant`, per-skill endpoints and skill import/export stay P3. B-84 comes first; the rest
in order where *Waits on* says so. **Since 2026-11-30** (user; Decisions "Skills", "Tools and MCP") an assistant links
tools directly (B-105), so the tool path (B-90, B-91, B-92 → B-94) works with or without skills; B-90 adds the pool's
verify age that B-89 was built without; B-106 hardens the trifecta's free-text rule; and B-107 extracts the shared
server projects and switches B-99's template to copies of them. Each table goes in a migration of its own (no
backward compatibility before production). Model-facing texts are the design's Swedish ones; admin UI texts go in
`labels.ts` and `messages.ts`. Show each page and each agent turn in a real browser on the FakeGateway stack with the
demo seed before the PR. The deployment side (the `mcp` network, the server's container, the credential's mount, the
audit key in the bootstrap, the Entra registrations) is stream a's A-56.

### Health page (user, 2026-12-04; #1366)

The page *Platform → Health* and the heartbeats behind it: [`health-page.md`](../../proposals/health-page.md), with
the user's four answers under *Decided*. K-1 is a big item in two parts.

### Handbook search on (user, 2026-12-04; #1386)

The admin assistant's handbook search on by default from the next release, and a frame line that says why when the
tool is not listed (admin design §19.1, §19.3; Decisions "Handbook"). One item, K-12.

### Docs structure (user, 2026-12-04; #1378)

`docs/` by reader: an index, task pages split out of the runbook and production-setup, developer pages in
`docs/develop/` ([`docs-structure.md`](../../archive/proposals/docs-structure.md), the user's four answers under *Decided*).
K-7 to K-11 go one after another, as they share pages; the moves into `plans/` (test-host, the phase-named and
stakeholder pages) follow on a `design/…` branch after K-11. Every claim on a page touched is checked again against
the code and `deploy/`; a page that is wrong because the code is wrong gets an issue, not an edit.

### Work by item: the rest of the adoption (user, 2026-12-04; #1357, #1371)

What Adoption step 1 (#1369) left: the ownership check as the protected-paths list (K-2), the CI changes for big
items (K-3), `verify-local.sh` (K-4), `plan-entries.py queue` (K-5) and the area labels (K-6). Lowest `order` of all,
so they are taken first. K-2 (#1388), K-3 (#1395), K-4 (#1397), K-5 (#1400) and K-6 (#1401) are done; each changed protected
paths, so their branches were `design/…`.

### Flaky tests (user, 2026-12-06)

Measure first, then fix by cause in shared code, one item per cause:
[`flaky-tests.md`](../../proposals/flaky-tests.md), the strategy and the user's three answers under *Decided*. K-13
(`--repeat`, `--class`, `--projects`, `--beside`, `--jobs`) comes first, as every later pull request uses it; K-14 is the
20-repeat measurement at `--jobs 2` (to-verify row 195); K-15 to K-19 each fix one cause and close its issues. They wait
on K-13's commands, not on K-14's data. Every item's changed classes pass 10 repeats before its pull request; until a
test's cause item lands, its failure is re-run by hand and added to its issue; no CI retry. None changes a protected
path.

### Postgres image reused (user, 2026-12-12; #1469)

Every release built `kalla/postgres` again with its version and commit in the image labels, so the digest changed and
every stack update restarted the database. The user took the issue's first option: a release reuses the previous
release's image when nothing it is built from changed (Decisions "Postgres hosting"). One item, K-20; it changes no
protected path.

### Issue triage (user, 2026-12-12)

The open issues were checked against `main` on 2026-12-12 and 13; these are the ones that were still true and needed no
further decision, or got one from the user on those days. The faults and flaky tests come first by `order` (K-21 to K-25
and K-30, before K-1); K-26 is a big item in four parts by page group, with the points that wait for the design named in
it; K-27 to K-29 are deploy, worker and parser work that waits on nothing. K-30's lease number is in engine §7.5 and
§9.4 and data-model §4. K-24's rule is in admin §18.9, K-25's page context in §18.2, K-27's in repo-and-deployment §7.3;
K-28's and K-29's measurements are to-verify rows 196 and 197. Still with a design session, not items yet (each issue's
last comment says what is open): #1374 (monitoring over OTLP), #1190 (the shared `/mcp` limit needs a Redis of Källa's
own, which no deployment has; now later work in the roadmap), #1379 (a restore for the Portainer stack: the keys, the uploads and the gateway's
database beside `pg_dump`), #1376 (personal-data review steps 2 to 4) and K-26's excluded points; all of them became
items on 2026-12-13 (below), and #1421 became K-36. #1493 (the crawl settings checked on save) is taken by a `fix/`
branch (#1498), without an item.

### Triage proposals (user, 2026-12-13)

Four proposals put to the user on 2026-12-13, each option's premise checked in the code first. Every answer was the
recommended one (#1507). K-31 is monitoring over OTLP (Decisions "Monitoring"). K-32 is the Portainer stack's tested
backup and restore (Decisions "Postgres hosting"). K-33 to K-35 are the personal-data review's steps 2 to 4 (Decisions
"Personal data"; K-34 and K-35 wait for K-33's columns). The three admin-page points went into K-26. K-36 is the
adaptive embedding limit's baseline per batch size (#1421, engine §18). K-37 counts a crawled page's failures like a URL
list's (#1505; after K-30, which moves the count into the fenced commit), K-38 takes `.markdown` uploads (SA-13), and
K-39 fences a stale execution's failure-count reset and abandon (#1519).

### Crawl run report (user, 2026-12-14)

The crawl report's rows that connectors §5.5 listed as not built, put to the user as four alternatives after a check
of what the worker stores and what the run page derives (it listed run items and filtered them to failed, and counted
nothing per reason). The answer was the recommended one: the sections built from stored data only (`RunItems`,
`CrawlRuns.TrapStats`, `DeletionProposals`), one item, K-40. Exclusions, duplicate groups, short pages and noise need
new counters in the traversal and stay later in §5.5; the site profile's numbers are already in the report
(`siteProfiles`).

### Issue triage (user, 2026-12-15)

Three issues thekim1 opened while building K-25, K-38 and K-39, put to the user on 2026-12-15, each answered with the
recommended option. #1542: the admin assistant's page context sends the tab the page shows, registered by `PageHeader`
from its `helpTab`, so a page's default tab is sent too (admin §18.2); K-41, after K-25. #1540: SA-13 is marked done on
the support-assistant case page, and items no longer name a case-page line as their result (*Taking an item*, step 3).
#1535 (a failed seed counted twice) is fixed on a `fix/` branch without an item.

### Issue triage (user, 2026-12-18)

#1551, from K-25's run against real models: `search_handbook` returned the open tab's file but often not first. The user
chose the smallest of four options: the tool alone reorders, searching for `MaxLimit` sections, putting the tab's file
first and cutting to `limit` (admin §18.2, §19.3). Help's search and the retrieval core stay as they are. One item,
K-42.

### Issue triage (user, 2026-12-20)

thekim1's issues from K-1, K-26 and their reviews, put to the user on 2026-12-20, each answered with the recommended
option. **#1601:** K-43 applies the audit log's and the quarantined files' retention as data-model §8 says, and takes
the preview budget off the Settings page until a preview runs an LLM stage. **#1605, #1602 and #1597:** K-44, one admin
item for the small faults. **#1599** (two stale doc lines) is fixed on a `fix/` branch without an item. **#1590 and
#1591:** K-1's design lines and the heartbeat flow are written on this branch. Its two open points, the tool server's
last check kept per kalla-admin instance and `StartedAt` on the service's clock, are recorded as built.

### Self-learning crawl (user, 2026-12-20)

The design session's research of site-profile learning and parse rules against the code
([`self-learning-crawl.md`](../../proposals/self-learning-crawl.md)), put to the user in seven questions with four
alternatives, each answered with the recommended option (Decisions "Site profiles"). **First the learning's own gaps:**
K-45 stops a re-learning from replacing umea.se's hand-checked profile or changing identity and scope by itself, and
adds the sample's floor and the outcome in the run report; K-46 (after K-45) lets the source preview learn a new host's
profile without storing it (#160). **Then what is stored and shown:** K-47 completes the parse observations and puts
them on the document page; K-48 (after K-45) shows what learning did on the run page and in the profile's history, with
a one-click rollback; K-49 gives parse rules a page with a preview of an unsaved rule. **Measurement:** K-50 measures
the thresholds' margins on the fixtures and a second umea.se capture; K-51 is the live crawl of at most 300 umea.se
pages the user approved, ready now, run from a developer machine (#137, a first #159). Parse-rule proposals from the
observations wait for the pilot crawl's data; more CMS presets wait for a source on another CMS; signals from use come
later; A-55 stays held.

### User decisions (user, 2026-12-21)

Two answers from the user while K-34 to K-44 were built. **#1626:** K-52 takes pgvector 1.0.0 and closes the gap that a
Portainer stack has no step that updates the extension. **#1639:** K-53 offers *Reject* on a document already approved or
marked a false positive; the API and the worker accept it since K-34. **#1617:** K-66 refuses a second personal-data
decision while the first is queued, instead of auditing and dropping it.

### Events tool (user, 2026-12-22)

#1655: assistants answer questions about the municipality's holiday calendar (*Händer på lovet*) through a tool
(Decisions "Tools and MCP"; [`events-tool.md`](../../proposals/events-tool.md); tools design §8.6). K-54 builds the server
`kalla-mcp-evenemang` and its tool on an invented fixture, K-55 the hourly fetch of the page, K-56 the deployment on
Compose, Portainer and Kubernetes under a profile of its own, off by default, K-57 the event's link in the answer, and
K-58 the live run, which waits for the user. The repository is public: no real event text, image or person goes into it,
and no test calls the live sites.

### Sources that need a sign-in (user, 2026-12-22)

#1658 and #1660: Decisions "Sources that need a sign-in"; [`signed-in-sources.md`](../../proposals/signed-in-sources.md) is
the design until each item moves its part. **K-59 first**, for every source: today's faults at a sign-in wall. Then the
access rules, before any secret exists: K-60 (closed sources), K-61 (approval and reserved hosts) and K-62 (the partition).
Then K-63 (header and HTTP Basic) and K-64 (signed out). K-65 is the spike of a service account at single sign-on, whose
answer goes to the user. Client credentials, certificates and a scripted upload come after these. The repository is
public: nothing about a real organisation's sign-in goes into it.

### Held

User, 2026-11-29; #1135: not in a wave, don't take.

### Live

The live block, see the roadmap. Live items need the inputs named in *Waits on*; don't start them early.

### Earlier waves (no open item)

**P2 wave 1: assistants and answer quality** (Decisions "P2 starts before go-live"). `v0.9.0` is released, so these can
start (the roadmap's *P2 Broaden*). Each adds its tables in one migration of its own (no backward compatibility before
production). The UI texts go in `labels.ts` and `messages.ts`; show each page in a real browser before the PR
(FakeGateway stack with the demo seed).

**Support chatbot F10 and F7** (user, 2026-11-21). After P2 wave 1, or beside it when a wave item waits. Each adds its
table in a migration of its own.

**Topics editor** (user, 2026-11-22; Decisions "Topics editor"). Beside P2 wave 1: take B-64 when a wave item waits, or
after it. `archive/proposals/topics-editor.md` is the record of why.

**P2 wave 2: assistants, the rest** (user, 2026-11-22; Decisions "P2 starts before go-live"). After wave 1, or beside it
when a wave-1 item waits.

**Chat extension for streaming clients** (user, 2026-11-23; #959). Decisions "Progress, timings and the nearest subject
in the chat extension". After the wave items, or beside them when one waits. Neither changes an answer that doesn't
ask.

**Admin UI UX pass** (user, 2026-11-23; Decisions "Admin API and UI"). The rules are admin §5.12, the pages §5.2,
§5.5.1, §5.5.2, §5.5.4, §5.5.7, §5.7 and §5.10;
[`archive/proposals/admin-ui-ux-pass.md`](../../archive/proposals/admin-ui-ux-pass.md) is the record of why, with the
mockups. One pull request per step, in this order, smallest first; each step adapts to what has landed before it (B-55's
*Copy*, B-56's *Compare*, B-64/B-65's *Topics*, B-67's Map switch, B-68's *Archive* and *Keep*). New UI text in
`labels.ts` and `messages.ts`; the four shared components (`MenuButton`, `FilterChip` with `PeriodPicker`, `SaveBar`,
`SummaryTile`) go in `components/ui/` and are offered to Fors (an issue on thekim1/fors) when built.

**Every step's checks** (admin §5.12, *How a change is checked*): shown in a browser at 1,440, 390 and 320 px in the
light, dark and Lumen themes, with a keyboard-only pass and a screen-reader pass (NVDA or VoiceOver) of each changed
page; the accessibility spec and `router/*.spec.ts` updated where the step changes them; the `tests/e2e` specs that
drive a renamed tab, button or filter (`pilot.spec.ts` mostly) run locally (main handbook, *Browser tests locally*)
and fixed in the same pull request, named in its body. **Every step's hand-offs**, listed in the pull request: a
`area:docs` issue when the step renames a tab, button or menu group that `docs/` names (grep `docs/` for the old
names), and an `area:admin` issue for any change in `src/admin-ui/src/platform/**` (stream a's), built against the
design meanwhile.

**P2 wave 4: the admin assistant** (user, 2026-12-01; Decisions "Admin assistant"). From stream b's queue: a read-only
chat assistant in the admin UI that answers as the signed-in user (admin §18; what it shares with the agent loop, tools
§17). **Picked by the user on 2026-12-01** as the wave after wave 3's tool items (the roadmap's *P2 Broaden*): wave
3's open items come first by the queue rule, and B-108 and B-110 wait on none of them, so either can be taken when a
wave 3 item waits. Nothing here writes, and nothing about writes through the assistant is to be built (not decided).
Texts go in `labels.ts` and `messages.ts`; the model-facing frame and tool descriptions are English. Show the panel in a
real browser on the FakeGateway stack with the demo seed before the pull request. The Settings section and the docs are
stream a's (A-57, A-58). From stream a's queue: stream b builds the assistant (B-108 to B-111; admin §18). These two
are stream a's paths. **Picked by the user on 2026-12-01** as the wave after wave 3's tool items (the roadmap's *P2
Broaden*); both wait on stream b's items.

**P2 wave 5: writes through the admin assistant** (user, 2026-12-02; Decisions "Admin assistant"). The model proposes a
change on a card; the user's click runs it, as that user (admin §18.11 to §18.15; the record of why is
`plans/archive/proposals/admin-assistant/06-writes-as-the-signed-in-user.md`). **Adopted by the user on 2026-12-02**, to
build now and ship off. Order: B-113, then B-114 and B-115 side by side, then stream a's A-59. No write tool ever runs
in the loop, no model output appears on a card, and nothing of a message, an argument or a result goes into a log, a
trace, a metric or browser storage. Show the card in a real browser before the pull request. From stream a's queue (the
switch, the audit page and the docs): stream b builds the protocol, the tools and the card (B-113 to B-115; admin §18.11
to §18.15). **Adopted by the user on 2026-12-02.**

**P2 wave 6: the handbook** (user, 2026-12-02; Decisions "Handbook"). The handbook comes before the tool that searches
it (admin §19; the record of why is `plans/archive/proposals/admin-assistant/07-the-handbook-as-a-knowledge-base.md`).
Stream b builds the knowledge base, the tool and Help (B-116 to B-118). A page is written against the running page in a
browser, not from the code alone; the main session reads every file that way before it merges. From stream b's queue
(the knowledge base, its tool and Help): stream a writes the handbook (A-60 to A-62; admin §19.2). These three make it
searchable and readable in the admin. `search_handbook` is the thirteenth read tool and the only one whose policy is
not its route's; nothing of a query or a result goes into a log, a trace, a metric or a table.

**Admin UI aligned with Fors** (user, 2026-12-01; admin §5.2), **Support chatbot F6** (user, 2026-11-22), **Sources**
(user, 2026-11-22) and **Uploads** (user, 2026-11-23) had no notes.
