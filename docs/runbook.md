# Operational runbook

Day-to-day operation of a Källa deployment: who owns it, the everyday commands and checks, updates and restarts, crawl
politeness, new departments, the admin assistant, tools, sign-in and incidents.

**For:** the operator of a Compose host, and the platform admin for the parts done in the admin UI.
**Before you start:** a host set up as in the [production setup](production-setup.md). Commands run from the directory
that holds `deploy/`, as root or a member of the `docker` group; `dc` below stands for
`docker compose --env-file /etc/kalla/.env`. A Portainer stack: [Portainer](portainer.md).

Contents: *Ownership and targets* · *Everyday commands* · *Daily checks* · *The nightly answer run* · *Updates and
restarts* · *Crawl politeness per host* · *Adding a department* · *The admin assistant* · *Tools: hosted MCP servers* ·
*Sign-in and the setup wizard* · *Incidents*. Tasks with a page of their own: [backup and
restore](backup-and-restore.md), [secrets and certificates](secrets-and-certificates.md), [costs](costs.md),
[public-records requests](public-records.md), the [upgrade guide](upgrade-guide.md) and [updates without
downtime](zero-downtime-updates.md). Security events: [security-events.md](security-events.md); every port, destination
and the host firewall: [network and ports](network-and-ports.md).

## Ownership and targets

Name these before real data arrives (placeholders until then):

| Role | Who |
|---|---|
| Service owner | `<owner>` |
| On-call function | `<owner>` |
| Operations owner (reviews this runbook) | `<owner>` |
| Data protection officer (dataskyddsombud) | `<owner>` |
| Records owner (registrar) | `<owner>` |
| Gateway team (the gateway and the shared Keycloak) | `<owner>` |

Targets for the database: a restore loses at most 5 minutes of changes (RPO) and takes at most 4 hours (RTO); uploads
are copied off the host within 15 minutes. Backups are kept 35 days ([backup and restore](backup-and-restore.md)).

## Everyday commands

```bash
dc ps                                    # state and health of every container
dc logs --since 1h kalla-worker            # one service's log
dc restart kalla-api                       # restart one service
dc stop                                  # stop everything, keep the volumes
dc up -d --wait                          # start (or apply a changed .env or image)
```

Never run `dc down --volumes` on a deployment: it deletes `kalla-postgres-data`, `kalla-blobs`, the certificates and
secrets (`kalla-certs`, `kalla-secrets`), the signatures and, with a `local` backup target, the backup repository. A
plain `dc down` keeps the volumes. Every .NET service answers `/health/live`, `/health/ready` and `/version`; the
published ones are on `https://localhost:8543` (api) and `:9543` (admin), with the internal CA in the `kalla-certs`
volume. Read it out once, as `rag-ca.pem`, for the checks below:

```bash
docker run --rm --network none -v kalla_kalla-certs:/c:ro --entrypoint cat \
  "$(docker compose --env-file /etc/kalla/.env config --images kalla-bootstrap)" /c/ca.pem > rag-ca.pem
```

## Daily checks

Until the backup metrics reach your monitoring ([backup and restore](backup-and-restore.md#metrics-and-alerts)), check
by hand each working day:

```bash
sudo deploy/doctor.sh                           # read-only; every line ok, warn or BLOCK
systemctl list-timers 'rag-*'                   # every timer has a next run; the backup ran last night
systemctl list-units --failed 'rag-*'           # no failed unit
cat /var/lib/kalla/backup.prom /var/lib/kalla/upload-backup.prom
dc ps                                           # every service healthy (kalla-migrate exited 0)
curl --cacert rag-ca.pem https://localhost:8543/health/ready
curl --cacert rag-ca.pem https://localhost:9543/health/ready
dc exec -T kalla-postgres pgbackrest --stanza=ragdb info
```

`deploy/doctor.sh` is the same read-only check the upgrade guide runs before and after every upgrade; it changes
nothing. It reports the Compose project and its services' versions, each volume's host path and free space, the
overlays and profiles, the pgBackRest stanza, the WAL archive's backlog and the newest backups, the newest key escrow
set against the newest key (with `--escrow-dir DIR`), and which deploy directory and project the host units act on and
whether their timers run. It exits 1 when something blocks an upgrade: fix each `BLOCK` line, and read the `warn`
lines.

In `backup.prom`: `rag_backup_age_seconds` under 93600 (26 h), `rag_backup_repo_status 0`,
`rag_backup_wal_archive_age_seconds` under 300, `rag_backup_last_run_success 1`, and
`rag_backup_status_timestamp_seconds` within the last 10 minutes. In `upload-backup.prom`:
`rag_upload_backup_last_success_timestamp_seconds` within the last 30 minutes (not with an S3 target). These are the
thresholds of the backup alerts; anything else: *Where to look first*.

Then open the admin's **Home** and read **Needs attention**. It lists what the platform found that a person has to act
on: a source whose last three runs failed or whose crawls stay incomplete, a run held for the deletion decision,
personal data flagged in a public knowledge base, an assistant's or knowledge base's gateway key that can no longer be
used, a failing organisation or model sync, a retrieval or answer evaluation that got worse, an Open WebUI feedback
import that keeps failing, and an assistant nobody has used in 90 days. Each item links to the page where it is fixed;
an item goes once its cause is gone.

**Gateway credential keys expire**, and nothing in Källa reminds anyone: keep their expiry dates in the team's calendar
([secrets and certificates](secrets-and-certificates.md#gateway-credential-keys)).

## The nightly answer run

Every night, every published and active assistant whose knowledge bases have test questions answers up to
*Questions per assistant and night* of them (100 by default), and the evaluation's judge model rates each answer. A
night therefore costs up to that many answers **and** as many judge calls per such assistant, charged to the
assistant's gateway key. Nothing runs while no judge model is set (*Settings → Evaluation*).

- **Switch:** *Settings → Evaluation*, *Run the nightly answer evaluation* (off stores
  `Settings.EvaluationAnswerQuestions = 0`; on again starts at 100), and *Questions per assistant and night* (1–100).
  There is no switch per assistant.
- **In the cost figures:** the steps `eval-answer-chat` (the answers) and `eval-answer` (the judge), under the client
  `admin-console` ([costs](costs.md)).
- **Results:** each assistant's *Quality* tab; an answer score 5 points under its 28-day median is an item on Home's
  *Needs attention*.

## Updates and restarts

Upgrades follow the [upgrade guide](upgrade-guide.md#upgrade-procedure-compose-host): the new release's
`deploy/doctor.sh` first, announce the window, take a full backup and verify the escrow, replace `deploy/` and carry
your files forward, run the superuser steps if the release lists them, then `dc up -d --wait`, which runs
`kalla-migrate` first (after `kalla-bootstrap`), and the doctor again. With one slot each (the default) `kalla-api` and
`kalla-admin` are replaced together in one announced window. With `init-deployment.sh --rolling` there are two of each
behind your own proxy, and `deploy/rolling-update.sh` replaces them one at a time for releases marked *Rolling update:
yes* ([Updates without downtime](zero-downtime-updates.md)).

**The worker is stop-then-start, never overlapping.** Two `kalla-worker` processes at once would exceed its role's
connection limit; its job leases make a short pause harmless. Never scale it (`--scale kalla-worker=2`) or start a
second worker against the same database. To restart it by hand:

```bash
dc stop kalla-worker              # it gets its stop grace period (120 s) before it is killed
dc up -d --wait kalla-worker
```

`dc restart kalla-worker` also stops it before it starts. The parser, ClamAV (when its `clamav` profile is on) and the
renderer (when its `render` profile is on) can be restarted on their own: the worker reports them in its own health
and retries (a render that loses the renderer fails as `render.unavailable` and keeps the page's last good content).

**After any change to the gateway's models** (a new deployment behind an alias, a provider switch, a gateway upgrade),
a platform admin runs **Check embedding canary** on *Models*. The platform makes no model calls of its
own to notice a changed embedding model: the check embeds each active profile's canary text once and stores the
similarity on the profile. Below 0.999 the worker refuses the profile until a later check passes (*Where to look
first*).

### Restarting unhealthy containers

Docker restarts a container only when its main process exits. ClamAV's does not, so a hung clamd would stay
unhealthy. On a host installed with `--hardened`, `rag-restart-unhealthy.timer` runs `deploy/host/restart-unhealthy.sh`
every minute: it restarts every container labelled `kalla.restart-unhealthy=true` (`kalla-clamav` and `kalla-renderer`,
where they run) that Docker reports unhealthy. A container in its start period counts as starting, not unhealthy, so a
slow first download does not loop.

**Only with `--hardened`:** the label is set by `compose.hardened.yaml`, and `deploy/host/install.sh` enables the timer
only when `COMPOSE_FILE` lists that file. Without it, restart an unhealthy `kalla-clamav` or `kalla-renderer` yourself
(`dc restart kalla-clamav`).

```bash
deploy/host/restart-unhealthy.sh --dry-run      # what it would restart now
journalctl -u rag-restart-unhealthy.service --since today
```

## Crawl politeness per host

By default the crawler is polite: 1 request a second and 1 connection per external host (10 and 4 on the municipal
hosts in `Settings.Crawl.MunicipalHosts`), robots.txt and its `Crawl-delay` respected, slower when the site is slow,
back-off on 429/503, a 30-minute pause when half of the last 100 answers fail, and scheduled crawls only in the source's
night window. A platform admin can change that **per host** in the admin UI:
*Settings → Website fetching → Host politeness*. Each row is one host name (no scheme or port) with a
preset (`polite`, `municipal`, `fast`, `custom`) and the settings that override it; it is stored in
`Settings.Crawl.HostOverrides`, checked on save (`crawl_politeness_invalid`) and audited as `settings.update`.

```json
"hostOverrides": {
  "www.umea.se": { "preset": "fast", "requestsPerSecond": 20, "circuitBreaker": "off",
                   "robots": { "mode": "ignore", "reason": "own site, web team consent 2026-11-10" },
                   "userAgent": "Mozilla/5.0 (X11; Linux x86_64)" }
}
```

- `fast` = 10 requests a second, 4 connections, `Crawl-delay` and latency ignored, any time of day.
- robots.txt can only be ignored per host and with a reason; its `Sitemap:` lines are still read. The User-Agent is
  free per host; robots.txt rules are still matched against the crawler's own product token.
- The crawler's own User-Agent is `Crawl:UserAgent` on `kalla-worker` (default `UmeaKommunBot/1.0`), e.g.
  `Crawl__UserAgent="ExampleBot/1.0 (+https://www.example.org/bot)"`. Its product token, the part before the first `/`
  or space (letters, `_` and `-` only), is the name robots.txt groups, meta robots and `X-Robots-Tag` are matched
  against. The worker refuses to start with an invalid value.
- The deployment caps every host at `Crawl:MaxHostRate` (50 requests a second) and `Crawl:MaxHostConnections` (16). Set
  them alike on `kalla-admin` (which refuses more) and `kalla-worker` (which clamps to them), e.g.
  `Crawl__MaxHostRate=20` in both services' environment. `renderPerHost` is capped at `Render:MaxConcurrent` (4) and, in
  effect, at the host's `maxConnections`.
- A crawl run's page lists the hosts it fetched with their own politeness and the robots.txt reason.

## Adding a department

A department comes from the gateway's organisation, so it starts there:

1. **In the gateway's admin** (a gateway admin): create the department and its team or teams, and, if people are to
   join by group, the department's member groups. Then, under *Access → Integrations → Kalla*, create the department's
   **assigned keys** (role *Assigned*), with the models, residencies and budget its assistants and knowledge bases
   may use ([portainer.md](portainer.md), step 7; [production setup](production-setup.md), *Gateway credential keys*).
2. **In Källa's admin:** *Organisation → Fetch now* (or wait up to 5 minutes). The department appears with its teams
   and member groups, and its assigned keys become choices on its knowledge bases and assistants.
3. **People:** a role from the provider's role claim or from *Settings → Role groups*, and the department from the
   `departmentCodes` claim or from a member group of the department ([how it works](how-it-works.md), *Signing in to
   the admin UI*). Both apply at each person's next sign-in.
4. **Content:** the department's admins create its knowledge bases and assistants and pick one of its assigned keys on
   each. An object of another department stays invisible to them.

## The admin assistant

The admin UI's chat assistant ([how it fits together](how-it-works.md), *The admin assistant*) runs in kalla-admin. It
is off until a platform admin sets its model and ceiling ([production setup](production-setup.md), *Admin
assistant*). Each question is one **turn**: a few model steps through the gateway, with the person's read tools in
between, ending in an answer or an error. A person may ask 15 questions a minute (more answer `429`), and one at a
time per conversation (a second one answers `409 turn_in_progress`).

**Proposed changes** are off by default (*Let the assistant propose changes* under *Settings → Admin assistant*;
[production setup](production-setup.md), *Admin assistant*). With them on, a turn can end `proposed`: the assistant
shows a card with one change (pause, resume or fetch a source, cancel a run, save an assistant's draft), and nothing
runs until the person selects *Apply* on it. *Apply* is a request of its own, without a model call, made as that
person through the same check and write as the page's button.

**Where the origin shows.** A change applied from a card is in the *Audit log* under the person who applied it, never
under a service or a bot, with *via the assistant* beside the person's name and an *Origin* line in the entry's
detail. The *Origin* filter of the *Audit log* shows *All*, *The pages* (every entry without an origin: the pages and
the services) or *The assistant*, and is kept in the address (`/audit?origin=admin-assistant`). The entry's
before-and-after holds the proposal's id (`actionId`), so it can be matched to what the card showed. Department admins
see their own departments' entries, with or without the filter.

**Its cost** is the gateway's alone. The calls run as kalla-admin's credential key, or as the key assigned under
*Settings → Admin assistant*, and are charged there; the gateway's usage for that key shows them per step
(`admin-assistant-1`, `admin-assistant-2`, …). Källa's *Costs* page and the *Cost* cards never include them, as they
belong to no assistant. A `search_handbook` call's query embedding (step `query-embed`) runs as the handbook's
knowledge base would, on kalla-admin's credential key, as the retrieval test does; its cost counts in the question's
cost limit. Each answer's caption shows its tokens and cost (the embedding's cost included, not its tokens), and the
metrics below add them up.

**Metrics** (kalla-admin; a message, an argument or a result is never in a metric, a log or a trace):

| Metric | Kind | Tags | Counts |
|---|---|---|---|
| `rag.admin.assistant.turns` | counter | `outcome` | every question that started, by how it ended (below) |
| `rag.admin.assistant.tool_calls` | counter | `tool`, `outcome` | every tool call the model asked for: `tool` the tool's name (`unknown` for a name that is no tool), `outcome` below |
| `rag.admin.assistant.step.duration` | histogram (s) | `kind` | each model step, from the request to the end of its stream: `tool` for a step that may call tools, `final` for the step after a limit, which may not |
| `rag.admin.assistant.tokens` | counter | `kind` | input and output tokens (`input`, `output`) |
| `rag.admin.assistant.cost_usd` | counter (USD) | – | the gateway's cost of each step and of `search_handbook`'s query embedding, or the estimate from the model list's prices when the gateway sent none; a call with neither adds nothing |
| `rag.admin.assistant.actions` | counter | `tool`, `outcome` | each proposed change and what became of it: `tool` the write tool's name, `outcome` below (only with proposed changes on) |
| `rag.admin.assistant.handbook_searches` | counter | `outcome` | each `search_handbook` call that searched: `found`, or `missed` when nothing came back or the best section was under the not-found threshold. The same counts per Europe/Stockholm day are in `config."HandbookSearchDays"` (kept two years); never the question |

A trace has one span per turn (`admin_assistant.turn`) with a child per step (`admin_assistant.step`) and per tool
call (`admin_assistant.tool`).

**Turn outcomes**, with the text the person sees when there is no answer:

| `outcome` | Means | What to look at |
|---|---|---|
| `answered` | The model answered within the limits | – |
| `proposed` | The model proposed a change: the card is shown, and a last step without tools said what it proposed. Nothing has changed yet | Only with proposed changes on. What became of the card is in `rag.admin.assistant.actions` |
| `limited` | A limit per question was reached (tool calls, time, or estimated cost, which counts the next two steps ahead), and a final step without tools answered with what the lookups had found | A few are normal on long questions. Many: compare `tool_calls` per turn with *Tool calls*, `step.duration` with *Time until the answer starts* (a step is counted at 8 seconds ahead), and `cost_usd` per turn with *Estimated model cost*; raise the limit up to its cap or choose a cheaper model. **Every** turn `limited`, with no tool calls at all: the model has no input or output price in the model list (*Models*), and an unknown price fails closed (or *Estimated model cost* is 0) |
| `cancelled` | The browser closed the connection mid-turn: *Stop*, a reload or a lost connection | – |
| `gateway_unavailable` | *The AI gateway could not be reached. Try again in a moment.* The gateway refused the step, could not be reached or broke off the answer, or kalla-admin has no credential key | kalla-admin's log: "Admin assistant step … refused by the gateway: <code>" or "… broke off (<type>)". Then as any gateway failure: [costs](costs.md#gateway-keys-budgets-and-the-read-back), *Where to look first* below (`gateway_key_missing`, a `401`) |
| `budget_exceeded` | *The AI gateway's budget for the assistant is used up. Try again later.* The gateway answered `402`: a budget of the key the calls run on (its own, its team's or its department's) is used up | The budget in the gateway, of kalla-admin's credential key's owner team or of the assigned key. Budgets are never set in Källa. A key of its own for the assistant keeps it from using up the platform team's budget |
| `residency_not_met` | *This chat touched sensitive content, which needs an on-prem model. None is available.* The conversation runs at `OnPrem` and the model has no on-prem route | Expected for a tightened chat (one that touched a `sensitive` object) until an on-prem model with tool support exists. On every question, even a first one: the ceiling is set to *On-prem*, or kalla-admin's credential key allows no `Eu`, or (at `OnPrem`) kalla-admin has no credential key. Nothing was sent to an EU model |
| `limit_reached` | *The question needed more work than one answer may use. Ask something narrower, or start a new chat.* Even the final step gave no answer: it wrote nothing, or the conversation no longer fits the model's context | Occasional: a long chat, so *New chat*. Often: check the model's context window in the model list |

**Tool call outcomes:** `ok`; `not_found` (the object does not exist or is outside the person's departments, as the
page answers 404); `invalid_arguments` (the model's arguments did not fit the tool, or the page's query refused them;
often means a model weak at tool calling); `denied` (a tool the person may not use, see 6006 below; nothing ran);
`unavailable` (the tool's query failed: kalla-admin logs "Admin assistant tool … failed (<type>); the model got the
fixed result"); `limit` (past the *Tool calls* limit, not run); `repeated` (the third identical call, not run). With
proposed changes on, also: `proposed` (a change was previewed and its card shown; nothing ran);
`one_change_at_a_time` (a second change in one step, or a change beside lookups whose results the model had not seen
yet; not previewed); `confirm_with_user_first` (a change asked for in a question where a lookup's result held text that
looked like instructions, see 5014 below; not previewed, and the person has to ask again in a new question).

**Proposal outcomes** (`rag.admin.assistant.actions`):

| `outcome` | Means |
|---|---|
| `proposed` | A card was shown |
| `applied` | The person selected *Apply* and the change was made |
| `rejected` | The person selected *Reject*; nothing changed |
| `expired` | The person selected *Apply* or *Reject* after the card's five minutes; nothing changed. A card nobody touches is not counted |
| `replaced` | A newer proposal in the same conversation replaced a card that was still waiting; nothing changed |
| `concurrent_change` | The object changed after the card was shown (someone else, or another tab); nothing changed, and the card offers *Preview again* |
| `invalid` | *Apply* was refused: the person's role no longer allows the change (also a 6006, below), or the page's own rules refused it (an upload source cannot be paused, a finished run cannot be cancelled); nothing changed |

Many `invalid` or `concurrent_change` against few `applied` mean the cards go stale before people act on them; many
`replaced` mean people ask again instead of answering the card.

**What the card says when *Apply* does not go through**, which a person may ask about:

| Code | The card says | Means | What to do |
|---|---|---|---|
| `action_gone` (404) | *This proposal can no longer be applied. Ask the assistant again.* | The card was already applied or rejected (a double click, a second tab), its five minutes are over, or it is not the person's own: another session's or another person's (that case also raises 6006, below) | Ask the assistant again; a new card is made from the current state |
| `concurrent_change` (409) | *Changed by someone else since this was proposed. Nothing was changed.*, with *Preview again* | The object changed between the card and *Apply* | *Preview again*, or make the change on the page |
| `admin_assistant_writes_off` (409) | *The assistant cannot make changes now. A platform administrator turns them on under Settings.* | Proposed changes were switched off, or the assistant was, after the card was shown | Expected after switching them off. Otherwise make the change on the page |

**Security events** ([security-events.md](security-events.md)):

| Event | Means | What to do |
|---|---|---|
| 6006 `rag.admin.access.denied` with `Method` `TOOL` | The model called a tool the person's roles do not allow, or one that does not exist; `Path` is `admin-assistant/tools/<tool>`, or `admin-assistant/tools/(unknown)`. The model is offered only the person's own tools, so this is a model mistake or text that tried to steer it. Also when *Apply* runs a change the person's role no longer allows (roles changed since the card was shown). At most once a minute per person, with the count | Several from one person: see who (`Actor`) and what they asked the assistant to do; the alert for repeated 6006 covers it |
| 6006 `rag.admin.access.denied` with `Method` `POST` and `Path` `admin-assistant/actions` | *Apply* or *Reject* was sent for a proposal that belongs to another sign-in session or another person; nothing ran, and the request answered `404 action_gone`. The browser sends only the cards it showed, so this is a card from before the person signed in again (another tab still open), or a replayed or forged request. Throttled with the other 6006 of the person | See who (`Actor`, `SourceAddress`). One right after signing in again is harmless; a series is not: treat it as the alert for repeated 6006 |
| 5014 `rag.content.tag_neutralised` with `SourceKind` `tool_result` | Text a tool returned (a crawled title or address, a run's error, instructions another editor wrote) held reserved tags, which were neutralised before the model read it; `ResourceId` is `admin-assistant/<tool>`. With proposed changes on, the rest of that question proposes nothing (`confirm_with_user_first`) | Once in a while is harmless. Repeated from one tool: the event names only the tool, so ask the person what they were looking at, and find the text that carries the tags (often a crawled page's title) |

## Tools: hosted MCP servers

Assistants with tools call them through the tool hub inside kalla-api and kalla-admin, as the tool identity
`kalla-tools`. The first server is `kalla-mcp-kommun` (profile `mcp`; [production
setup](production-setup.md#tools-hosted-mcp-servers-optional) has the deployment, the credential and the network). A
platform admin works on the admin UI's *Tool servers* page (under *Build*): *Register server*, then on the server's page
*Test connection*, *Discover tools*, each pending definition to *Approve*, *Access* for the departments a tool is
granted to, the planned changes a system owner uploads, and *Check now*. The admin API does the same
(`/api/tool-servers`, `/api/tool-definitions`, `/api/tools`; its OpenAPI document, tag *Tool servers*), and the steps
below name its calls. Nothing a server offers is callable before it is approved, allowed and granted.

**Registering a server and approving its tools:**

1. `POST /api/tool-servers`: name, slug (the tools' prefix for the model, `kommun`), URL
   `https://kalla-mcp-kommun:8443/mcp`, auth `client-credentials` with the scope (Keycloak `kalla-mcp-kommun`, Entra
   `api://kalla-mcp-kommun/.default`), clearance, result level, residency, owner team and the system owners (their
   `oid`). The URL must resolve into the `mcp` network (`Tools:HostedNetworks`), or it is refused.
2. `POST /api/tool-servers/{id}/test`, then `/discover`: kalla-admin connects as `kalla-tools` and stores every tool as
   *pending approval*. A failed test names the step (TLS, token, `401`/`403` from the server, transport).
3. Each tool's definition needs two approvals by two different people:
   `POST /api/tool-definitions/{id}/approvals` with `platform-admin` (security: the description and schema, which the
   page's heuristics warn about) and with `system-owner` (correctness, by a listed system owner).
4. `PUT /api/tools/{id}` allows it, and `PUT /api/tools/{id}/grants/{departmentId}` grants it to a department. Then an
   editor links it to a skill or an assistant.

**A planned change** (a release of the server with a changed tool): before deploying it, a system owner uploads the
new golden `tools/list` (`POST /api/tool-servers/{id}/pre-registrations`, from the server's
`Contracts/tools.golden.json`) and one platform admin approves it; after the deploy, kalla-admin re-lists the server
every 30 s and moves the pin when it sees the new definition (*Check now*: `POST /api/tool-servers/{id}/check`). A
release that changes no definition (new tariffs) needs nothing.

**Drift** (a definition the hub did not expect): the process that saw it disables the tool at once and emits **5012**;
kalla-admin re-lists every active server every 15 minutes as well. The tool stays off until it is approved again
(both approvals), from the observation (`GET /api/tool-observations`).

| Event ([security-events.md](security-events.md)) | What it means | What to do |
|---|---|---|
| **5012** `rag.tool.definition_changed` | A tool changed, was removed or added (or the server's instructions changed) without a pre-registration; the tool is off | Ask the server's owner whether the release was planned. Planned: pre-register and approve it. Not planned: treat the server as suspect, disable it, and review the diff before approving again |
| **5013** `rag.tool.upstream_refused` | The server refused the hub's token (`unauthorized`, `forbidden`), or the hub got none (`token_failed`, `credential_unavailable`), or TLS failed (`tls`); the server is off for the circuit's 30 s | `token_failed`: the secret differs between Källa and the realm (`KALLA_TOOLS_CLIENT_SECRET`, [keycloak.md](keycloak.md#tools)), the certificate is not the registration's, or the provider is down. `forbidden`: the role `Tools.Invoke` or the scope is missing (the realm additions, or the Entra assignment). `credential_unavailable`: neither a secret nor a certificate is mounted. `tls`: the server's certificate (`kalla-certs/mcp-kommun`) is not the internal CA's |
| **5014** `rag.content.tag_neutralised` with `SourceKind` `tool_result` or `tool_description` | Reserved tags in a tool's result or description were neutralised before a model read them | Once in a while is harmless. Repeated from one tool: tell its system owner; a description with them should not have been approved |
| **5015** `rag.tool.result_refused` | A result was refused: `too_large`, `level_refused` (the server's result level is above the conversation's), `protocol_error` | `level_refused`: the server's or the assistant's levels are set wrong, not an attack; `too_large` and `protocol_error` repeated: the server's owner |

**The tool identity's certificate (Entra) is about to expire.** kalla-api and kalla-admin report it in `/health/ready`:
*degraded* within 30 days, and within 7 days *unhealthy*, so they stop being ready while any active server uses client
credentials. Renew it in time: a new certificate, its public part added to `kalla-tools` (the `toolsCertificate`
parameters of `infra/entra/tools.bicep`, or by hand), the new `kalla-tools-entra.pfx` in the PKI directory, `dc up -d`
(the bootstrap copies it), then `dc restart kalla-api kalla-admin`, and remove the old public key from the registration.
A Keycloak client secret has no expiry; rotate it in both places ([keycloak.md](keycloak.md#tools)).

**The hosted server itself** runs like the parser: `dc logs kalla-mcp-kommun`, its health in `dc ps`. It logs no
arguments. When it is down, its tools fail as *unavailable* and the assistant answers without them.

## Sign-in and the setup wizard

kalla-admin's sign-in provider, client and secret, and Open WebUI's, are set in the setup wizard; the first setup and
re-opening the wizard are on [sign-in](keycloak.md). After setup they change only in the wizard after a re-open, never
from an admin session. A value the deployment sets (`/etc/kalla/.env`, the Portainer variables, the Kubernetes literals
and secret files) wins and is locked there.

- **The setup code** after a re-open: `dc logs kalla-admin | grep 'Setup code'` (Kubernetes:
  `kubectl logs deploy/kalla-admin`, either pod).
- **Rotating a client secret:** [secrets and certificates](secrets-and-certificates.md#sign-in-client-secrets).
- **Locked out** (sign-in broken: a revoked secret, a moved provider, a certificate kalla-admin no longer trusts):
  re-open and fix the values in the wizard, which tests them before saving. Or declare the working values
  (`--oidc-authority` and `--set-file KALLA_OIDC_CLIENT_SECRET=FILE` with a re-run of `init-deployment.sh`, then
  `docker compose --env-file /etc/kalla/.env up -d` and, with `--hardened`, `sudo systemctl start rag-firewall.service`,
  since a restart alone does not read a changed `/etc/kalla/.env`; Portainer: the variables and an update of the
  stack): a deployment value always wins. *Sign-in is not set up* on the sign-in page means no usable authority, or a
  stored secret kalla-admin can't read.
- **Restoring a database:** empty the re-open value first
  ([backup and restore](backup-and-restore.md#restore-point-in-time)). The secrets the wizard stored can be read only
  with the same `data-protection.pfx`; with another certificate sign-in fails until you re-open and type them again.

**Security events** ([security-events.md](security-events.md) has the fields and the alerts):

| Event | Means |
|---|---|
| 6008 `rag.admin.setup.opened` | Setup opened at kalla-admin's start: `first_run` or `reopen`. Expect one per re-open you asked for |
| 6009 `rag.admin.setup.code_refused` | Wrong setup codes (sampled, with a count); bursts mean someone is guessing |
| 6010 `rag.admin.setup.session` | Someone entered the right code and got a setup session |
| 6011 `rag.admin.setup.test` | A test finished: kalla-admin's test sign-in or Open WebUI's client check, passed or the step that failed |
| 6012 `rag.admin.setup.completed` | Sign-in values saved and setup closed; the audit entry names the tested person |
| 6013 `rag.admin.setup.openwebui_saved` | Open WebUI's sign-in values saved in setup mode (setup stays open) |

## The read-back's reasons

The admin UI's model list points here for the reasons a gateway key's cost and budget read-back fails. They are in
[costs](costs.md#the-read-backs-reasons), with what each means and how to fix it.

## Incidents

- **Security events** go to the SIEM under `Kalla.Security`; what each one means and which alerts to set up is in
  [security-events.md](security-events.md).
- **Who to tell:** the service owner `<owner>` and on-call `<owner>` first; the data protection officer `<owner>` for
  any suspected personal-data breach (the GDPR breach assessment: a notifiable breach is reported within 72 hours of
  discovery); the municipality's IT security `<owner>` per its reporting routine; the gateway team `<owner>` when the
  gateway or sign-in is involved (with the Keycloak shared with the gateway, sign-in runs on the gateway's host); the
  records owner `<owner>` before anything that may be an allmän handling is deleted.
- **Preserve evidence**: logs, the audit log and the security events. Do not capture conversations to investigate.
- **Safe shutdown**: `dc stop` (keeps the volumes). For a bad data change: a point-in-time restore to just before it
  ([backup and restore](backup-and-restore.md#restore-point-in-time)).

### Where to look first

| Symptom | Where to look and what to do |
|---|---|
| A backup alert, WAL archiving, the upload copy, a restore or the escrow check | [Backup and restore](backup-and-restore.md#when-something-fails), *When something fails* |
| A certificate about to expire, or `kalla-bootstrap` asking for `ca.key` | [Secrets and certificates](secrets-and-certificates.md#when-something-fails) |
| `rag-firewall.service` failed | [Network and ports](network-and-ports.md#34-operating-the-host-firewall), *3.4 Operating the host firewall* |
| After signing in (back from Keycloak to Källa's or the gateway's admin) the browser shows `502 Bad Gateway`; a private window or clearing the site's cookies works; the proxy's log says `upstream sent too big header` | The sign-in response's cookies are larger than the proxy's header buffer (nginx's default is 4 KB). The stack's proxy and `deploy/proxy/nginx.conf.example` have room for them (`proxy_buffer_size 32k`, `proxy_buffers 8 32k`, `proxy_busy_buffers_size 64k`, `large_client_header_buffers 4 32k`); add the same to a proxy of your own (an F5 or other proxy: its response header limit, at least 32 KB) |
| `kalla-clamav` unhealthy after a signature update | On a 16 GB host a failed reload leaves clamd without an engine (it still answers PING; every scan fails). With `--hardened` the restart timer restarts it within a few minutes, without it `dc restart kalla-clamav`; meanwhile nothing can be scanned (the worker's scan step fails closed). `journalctl -u rag-restart-unhealthy.service` (with `--hardened`), `dc logs kalla-clamav`. On a 24 GB host clamd keeps its old engine during a reload |
| Admin API answers 503 `config_busy` | Another config change held the config version lock for more than 5 s. Retry; if it persists, look for a long transaction holding the lock on `config."ConfigVersion"` in `pg_stat_activity` |
| `kalla-migrate` exited non-zero; api, admin and worker do not start | `dc logs kalla-migrate`. They wait for a successful migration, so the old schema is untouched; fix the cause and `dc up -d --wait` again |
| A service exits at once with a permission error on `/run/app-secrets` or `/run/certs` | The files in the volumes belong to the wrong user: `kalla-bootstrap` gives them to their users at every start, so `dc up -d --wait` again and read `dc logs kalla-bootstrap` |
| One service's model calls fail: admin code `gateway_key_missing`, or the gateway answers `401` | No credential key in `kalla-secrets/<service>/Gateway__Key` (the end of `dc logs kalla-bootstrap` names the services without one), or the key is wrong, expired or revoked: ask the gateway admin, then re-run `init-deployment.sh --gateway-credential-key-file SERVICE=FILE`, `dc up -d` and restart that service (production-setup.md, *Gateway credential keys*) |
| `install.sh` warns "Docker does not use the systemd cgroup driver" | The ingestion slice caps nothing: set `native.cgroupdriver=systemd` (production-setup.md), restart Docker, then `dc up -d --force-recreate` |
| `kalla-renderer` restarts in a loop; its log says "No usable sandbox" | Chromium cannot create the user namespaces of its sandbox: with `--hardened`, the seccomp profile is not applied (`images/renderer/seccomp.json` missing next to `deploy/`), or the host restricts unprivileged user namespaces (AppArmor on Ubuntu 23.10+). Don't turn the sandbox off: optional-components.md, *Renderer* |
| `kalla-renderer` exits at once: "KALLA_RENDER_WS_PATH is required" | `kalla-secrets/renderer/ws-path` is missing or empty: `dc up -d --wait`, so `kalla-bootstrap` writes it again (it keeps every other secret), then `dc logs kalla-bootstrap` |
| Uploads and fetched files wait with `clamav.unavailable`; `dc ps` lists no `kalla-clamav` | The worker's malware scan is `on` but `kalla-clamav` does not run: `COMPOSE_PROFILES` or the containers changed without an `up`. `dc up -d --wait` starts `kalla-clamav` while the profile `clamav` is on, and otherwise recreates the worker with the mode that follows the profiles (`kalla-bootstrap` writes it); to store files unscanned, take `clamav` out (`init-deployment.sh --profiles`) |
| Worker log warns at every start that the malware scan is off; security event 5106 `rag.malware.scan_off`; the Files card's summary counts files not scanned for malware | `COMPOSE_PROFILES` lacks `clamav`: intended there, or re-run `init-deployment.sh --profiles` with `clamav` in the list, then `dc up -d --wait`. Files stored meanwhile stay unscanned (optional-components.md, *Malware scan*) |
| Sources with fetch mode `browser` wait with `render.not_configured`; `dc ps` lists no `kalla-renderer` | The renderer is off (its Compose profile `render`, optional-components.md, *Renderer*): re-run `init-deployment.sh --profiles` with `render` in the list, then `dc up -d --wait` |
| Every render fails with `render.unavailable` and `dc ps` lists no `kalla-renderer` | The worker has `kalla-secrets/worker/Render__Endpoint` but `kalla-renderer` does not run: `COMPOSE_PROFILES` or the containers changed without an `up`. `dc up -d --wait` starts `kalla-renderer` while the profile `render` is on, and otherwise recreates the worker without the endpoint |
| The parser stays unhealthy for minutes after a start | It warms its slots and runs a self-test first; the worker reports it in its own health and retries |
| Worker health unhealthy on `embedding-canary`; embed, preview and evaluation jobs wait with `embed.canary_mismatch` | The last embedding canary check of a profile came out below 0.999: the gateway's model alias now answers with another model, which would mix vector spaces. Ask the gateway team what changed; once the profile's model is restored, run **Check embedding canary** again (admin UI, *Models*). The jobs continue when a check passes. A new model is a profile migration, not a fix here |
