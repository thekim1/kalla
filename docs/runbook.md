# Operational runbook

Day-to-day operation of a Källa deployment: who owns it, the everyday commands and checks, updates and restarts, crawl
politeness, new departments, sign-in and incidents.

**For:** the operator of a Compose host, and the platform admin for the parts done in the admin UI.
**Before you start:** a host set up as in the [production setup](production-setup.md). Commands run from the directory
that holds `deploy/`, as root or a member of the `docker` group; `dc` below stands for
`docker compose --env-file /etc/kalla/.env`. A Portainer stack: [Portainer](portainer.md).

Contents: *Ownership and targets* · *Everyday commands* · *Daily checks* · *Alerting* · *The nightly answer run* ·
*Updates and restarts* · *Crawl politeness per host* · *Adding a department* · *Sign-in and the setup wizard* ·
*Incidents*. Tasks with a page of their own: [backup and restore](backup-and-restore.md),
[secrets and certificates](secrets-and-certificates.md), [costs](costs.md),
[public-records requests](public-records.md), [the admin assistant](admin-assistant.md), [tools](tools.md), the
[upgrade guide](upgrade-guide.md) and [updates without downtime](zero-downtime-updates.md). Security events:
[security-events.md](security-events.md); every port, destination and the host firewall:
[network and ports](network-and-ports.md).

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
are copied off the host within 15 minutes. Backups are kept at least 35 days
([backup and restore](backup-and-restore.md)).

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

Check by hand each working day. Where kalla-admin sends the backup's gauges to your monitoring (a telemetry endpoint
and the backup overlay, *Alerting* below) and their alerts are set up, the three ages in `backup.prom` (the newest
backup, the WAL archive and the status itself) are watched for you; the rest of the list stays:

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

## Alerting

Källa's services push their logs, metrics and traces over OTLP to the OpenTelemetry collector you run, the one the
gateway sends to when they share it; neither product has a scrape endpoint. Set the collector's address once:
`./deploy/init-deployment.sh --set KALLA_OTEL_ENDPOINT=<collector>` on a Compose host (the host firewall then lets the
services reach it), `KALLA_OTEL_ENDPOINT` in a Portainer stack (unset, the gateway's `FORS_OTEL_ENDPOINT` applies),
then update the deployment ([optional components](optional-components.md#telemetry)).
`deploy/otel/collector-kalla.example.yaml` is an example pipeline for the metrics and logs of both products, told apart
by `service.name`; the exporter to your monitoring is yours to choose. The alert rules live in your monitoring system, not
in Källa. `/health/ready` is the load balancer's check, not a pager.

The services export every minute (the SDK's default; kalla-admin's gauges assume an interval well above 10
seconds, since one read serves 10 seconds). With an exporter that converts names for Prometheus, `rag.jobs.age` (unit `s`)
arrives as `rag_jobs_age_seconds`, and so on.

**kalla-admin's gauges.** kalla-admin reads the queue and, where the backup overlay is used, `backup.prom` once per
export. During a rolling update, or with the second kalla-admin of `compose.rolling.yaml`, two instances report the
same values: alert on the **maximum** across instances (by class for the queue), never the sum.

| Metric | Alert on | Means |
|---|---|---|
| `rag.jobs.age{class}` | above a limit per class for 10 minutes: start at 5 minutes for `preview` and `command`, 1 hour for `sync`, `fetch`, `parse`, `embed`, `eval` and `attachment`, and adjust to what a busy night shows | ready work is not moving: the longest a job of that class has waited since it became ready. A job waiting out a retry's back-off is not counted |
| `rag.jobs.queued{class}` | no value for 5 minutes | the jobs ready now. kalla-admin sends nothing for the queue while it cannot read it (its log has a warning), so a missing value is itself the alert |
| `rag.backup.status_age` | 600 (10 minutes) or more, or no value from a host that takes backups | `rag-backup-status.timer` no longer refreshes `backup.prom`; the two ages below are then not sent |
| `rag.backup.age` | above 93600 (26 hours) | no backup for 26 hours |
| `rag.backup.wal_archive_age` | above 300 for 2 minutes | the newest archived WAL is older than the 5-minute RPO. Not sent while nothing has been archived yet |

The backup's gauges exist only where kalla-admin reads `backup.prom` (the backup overlay, `compose.backup.yaml`). A
Portainer stack has no pgBackRest and sends none: watch its `pg_dump` or snapshot job in the scheduler that runs it.
The thresholds are those of [backup and restore](backup-and-restore.md#metrics-and-alerts); node_exporter's textfile
collector is no longer needed for them.

**The other services' metrics.**

| Metric | Alert on | Means |
|---|---|---|
| `rag.jobs.dead{class}` | any increase | a job used up its attempts or was set aside as a poison suspect |
| `rag.jobs.reclaimed{class}`, `rag.jobs.lease_lost{class}` | a rise beyond the odd one | a worker stopped or stalled while holding jobs |
| `rag.crawl.incomplete_runs` | at or above the crawl settings' *incomplete runs alert* (3) | a source's crawls keep ending before the whole site was traversed |
| `rag.partitions.default_rows` | above 0 | partition maintenance fell behind |
| `rag.embed.canary_similarity{profile}` | below 0.999 | the gateway's model answers with another model: *Where to look first* |
| `rag.clamav.signature_age_hours` | above 48 | freshclam has stopped updating the signatures |
| `rag.retrieval.search_unavailable{reason}` | a sustained rate | searches refused for want of a slot or a timed-out statement |
| `rag.tools.circuit.open` | any increase | a tool server failed often enough for its circuit to open |
| `rag.mcp.events.age` | above 21600 (6 hours) | `kalla-mcp-evenemang`'s copy of the holiday calendar is old: answers now say so, and after 72 hours the tool stops answering. Only with the profile `mcp-evenemang`. Not sent while there is no copy at all, so set the next row too |
| `rag.mcp.events.fetch{outcome}` | no increase with `outcome` `ok` for 4 hours | the calendar's page is not read: the other outcomes say why (`http`, `timeout`, `too_large`, `format`, `emptied`), and so does `dc logs kalla-mcp-evenemang` ([tools](tools.md#when-something-fails)). The server stays healthy meanwhile |
| `rag.egress.blocked{reason}` | bursts | the crawler was refused a private or blocked address; also security event 5101, for the SIEM |

**The gateway's own metrics** (`fors.gateway.*`: its error share, usage queue, fallbacks and latency) are listed with
their alerts in the gateway's runbook, *Alerting*. Källa calls the gateway for every model call, so they are worth an
alert beside Källa's. Security events go to the SIEM, not the pager ([security events](security-events.md)).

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
  "www.example.se": { "preset": "fast", "requestsPerSecond": 20, "circuitBreaker": "off",
                      "robots": { "mode": "ignore", "reason": "own site, web team consent 2026-11-10" },
                      "userAgent": "Mozilla/5.0 (X11; Linux x86_64)" }
}
```

- `fast` = 10 requests a second, 4 connections, `Crawl-delay` and latency ignored, any time of day.
- robots.txt can only be ignored per host and with a reason; its `Sitemap:` lines are still read. The User-Agent is
  free per host; robots.txt rules are still matched against the crawler's own product token.
- The crawler's own User-Agent is `Crawl:UserAgent` on `kalla-worker` (default `KallaBot/1.0`). Give it your
  organisation's name and a page about it, so that a website's owner can see who fetches its pages:
  `Crawl__UserAgent="ExampleBot/1.0 (+https://www.example.org/bot)"`. Its product token, the part before the first `/`
  or space (letters, `_` and `-` only), is the name robots.txt groups, meta robots and `X-Robots-Tag` are matched
  against. The worker refuses to start with an invalid value.
- The deployment caps every host at `Crawl:MaxHostRate` (50 requests a second) and `Crawl:MaxHostConnections` (16). Set
  them alike on `kalla-admin` (which refuses more) and `kalla-worker` (which clamps to them), e.g.
  `Crawl__MaxHostRate=20` in both services' environment. `renderPerHost` is capped at `Render:MaxConcurrent` (4) and, in
  effect, at the host's `maxConnections`.
- A crawl run's page lists the hosts it fetched with their own politeness and the robots.txt reason.

**How a page rendered in the browser is paced.** A source set to *Fetch pages with: A browser (JavaScript)* loads a
page and then what the page itself asks for (scripts, styles, API calls):

- The page's own address is fetched like any other page, at the host's requests a second. What the page then
  requests is not paced one by one: it goes as the browser asks for it, one request at a time to the page's own host
  and up to the connection limit of any other host.
- When the page is done, each host it sent a request to waits its full interval, `Crawl-delay` included, before the
  next page or file is fetched from it. A `Crawl-delay` of 5 seconds on the site therefore means 5 seconds between
  pages, not between the requests of one page. The wait does not hold back what a later rendered page asks of another
  host (an API or script host): those requests are limited by that host's connection limit only.
- A host that is backing off after 429 or 503 answers gets no such burst: the page's requests to it are paced one by
  one, as ordinary fetches are. A host the crawler has paused (the 30-minute pause above, or a long `Retry-After`) or
  that a platform admin has blocked gets no request, and the page is rendered without what it asked from there.
- Not everything a page asks for is fetched: no images, fonts, media, frames or WebSockets; nothing from the built-in
  list of tracker and chat-widget hosts; only reads (GET and HEAD), plus a POST to the page's own host; and nothing
  that robots.txt disallows or that goes to an address the crawler may not reach. So a rendered page that lacks its
  data is often one that loads it by POST from another host, or from an address robots.txt disallows.
- A page gets at most 50 requests and 20 MB (`Render:MaxRequests`, `Render:MaxBytes` on `kalla-worker`); past either,
  further requests get an empty answer and the page is rendered and stored with what it has. A page that is not
  ready within 20 seconds (`Render:PageTimeout`) is not stored: the fetch is tried again later, and the document
  keeps its last good content.

**A website that asks for a sign-in.** The crawler never signs in. What it finds instead of the page decides the run's
reason:

- `http.sign_in_page` (*Sign-in page found*): the page shows a sign-in form, or redirects to one. Recognised on one
  password field in the page's main part with fewer than 40 other words, on a form that carries a SAML request, and on
  the address of a SAML, OpenID Connect or WS-Federation sign-in request. Not recognised: a page that asks for the user
  name first, one that offers only buttons without a password field (BankID or another e-identification), a sign-in page
  with much text around its form, and, for a source fetched over HTTP, one built by JavaScript.
- `redirect.out_of_scope`: a website source's page redirects, for now, to an address outside the source.
- `redirect.cookie_required` and `redirect.limit`: the page redirects in a circle, as a sign-on does that wants a cookie.
- As *Blocked*, a redirect that is not followed: `redirect.downgrade` (from https to http), `robots.disallow` (the other
  host's robots.txt does not allow the address, as at many sign-in hosts) and `egress.*` (an address the crawler may not
  reach).

In all of these the documents keep their last good text, and the pages below are still visited from the last good
links. The failures count like a 403: after four runs in a row over at least 14 days the page is removed (when many are,
the run waits for a decision). A permanent redirect (301, 308) out of the source is looked at once: only when the page
there is an ordinary one has the page moved, and is removed. The remedy is with the website's owner: let the crawler's
address or User-Agent in, or keep the closed pages out of the source (*Skip*).

**`host.reserved` and `host.not_approved` are not failures.** The address belongs to a website that isn't open to everyone
([how it works](how-it-works.md)), and is approved for another source, or not for this one. The crawler sends nothing to
it. The page's document stays as it is, however many runs skip it, and the source's page and *Home* say which host it is.
A website source with such a host among its own has incomplete runs from then on, so its pages on the *other* hosts that
disappear aren't removed either (a page that answers 404 or 410 is). That lasts until the host is taken out of the source.
A platform admin approves the source for the host, or its department takes the host out of the source, which removes the
pages.

**`robots.unreachable` is different.** robots.txt could not be read (5xx, 429, no answer), or a sign-in page or another
website's page came in its place. The whole host waits: none of its pages is visited, no failure is counted, and nothing
on it is updated or removed until robots.txt answers. In a website source with several hosts, one such host also stops
the removal of pages that are no longer found, for the whole source. If the website has no rules, its owner can answer
`/robots.txt` with 404; or ignore robots.txt for that host (above), with a reason. A website that answers every address
with one ordinary page, `/robots.txt` too, has no rules and is fetched.

**A page fetched recently is not fetched again.** A scheduled crawl uses the answer the platform already has for a
page, and sends no request for it, when that answer is less than 12 hours old. It can come from another source that
crawls the same page or from the same source's earlier run. An answer is used across sources only within one
information class, and a page's content only when both sources fetch it the same way (HTTP or browser, the same
content selectors and browser settings) and the page is within the source's own scope and robots.txt rules; in every
other case the source sends its own request. A run started by hand (*Fetch now*) does not use older answers, and
neither does the full run a source makes every few runs to fetch every page again without asking the site what has
changed.

The window is `freshnessHours` in *Settings → Website fetching → Advanced: edit as JSON → Other settings (JSON)*: add
the member to the object there.

```json
{ "freshnessHours": 12 }
```

- A whole number of hours, 0 or more. Saving refuses any other value and names the member (`crawl_settings_invalid`),
  as it does for the section's other typed members (`allowedPorts`, `blockedHosts`, `municipalHosts`,
  `incompleteRunsAlert`) and for a known member written in another case. A misspelt name is not one of them: it is kept
  and ignored, and 12 stays in force. The worker reads a change within a minute, without a restart.
- A lower number means fresher content and more requests to the site. With `0` no older answer is used; sources whose
  crawls run at the same time still share one request for a page.
- A website that isn't open to everyone shares no answer with any other source, so two such sources of the same website
  ask for every page twice. The host's pace holds for all of them together.
- Keep the window clearly shorter than a source's schedule: a source that runs as often as the window, or more often,
  gets little or nothing new from its runs until the full run that fetches everything.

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
| One service's model calls fail: admin code `gateway_key_missing`, or the gateway answers `401` | No credential key in `kalla-secrets/<service>/Gateway__Key` (the end of `dc logs kalla-bootstrap` names the services without one), or the key is wrong, expired or revoked: ask the gateway admin, then replace it as [*Gateway credential keys*](secrets-and-certificates.md#gateway-credential-keys) says |
| `install.sh` warns "Docker does not use the systemd cgroup driver" | The ingestion slice caps nothing: set `native.cgroupdriver=systemd` (production-setup.md), restart Docker, then `dc up -d --force-recreate` |
| `kalla-renderer` restarts in a loop; its log says "No usable sandbox" | Chromium cannot create the user namespaces of its sandbox: with `--hardened`, the seccomp profile is not applied (`images/renderer/seccomp.json` missing next to `deploy/`), or the host restricts unprivileged user namespaces (AppArmor on Ubuntu 23.10+). Don't turn the sandbox off: optional-components.md, *Renderer* |
| `kalla-renderer` exits at once: "KALLA_RENDER_WS_PATH is required" | `kalla-secrets/renderer/ws-path` is missing or empty: `dc up -d --wait`, so `kalla-bootstrap` writes it again (it keeps every other secret), then `dc logs kalla-bootstrap` |
| Uploads and fetched files wait with `clamav.unavailable`; `dc ps` lists no `kalla-clamav` | The worker's malware scan is `on` but `kalla-clamav` does not run: `COMPOSE_PROFILES` or the containers changed without an `up`. `dc up -d --wait` starts `kalla-clamav` while the profile `clamav` is on, and otherwise recreates the worker with the mode that follows the profiles (`kalla-bootstrap` writes it); to store files unscanned, take `clamav` out (`init-deployment.sh --profiles`) |
| Worker log warns at every start that the malware scan is off; security event 5106 `rag.malware.scan_off`; the Files card's summary counts files not scanned for malware | `COMPOSE_PROFILES` lacks `clamav`: intended there, or re-run `init-deployment.sh --profiles` with `clamav` in the list, then `dc up -d --wait`. Files stored meanwhile stay unscanned (optional-components.md, *Malware scan*) |
| Sources with fetch mode `browser` wait with `render.not_configured`; `dc ps` lists no `kalla-renderer` | The renderer is off (its Compose profile `render`, optional-components.md, *Renderer*): re-run `init-deployment.sh --profiles` with `render` in the list, then `dc up -d --wait` |
| Every render fails with `render.unavailable` and `dc ps` lists no `kalla-renderer` | The worker has `kalla-secrets/worker/Render__Endpoint` but `kalla-renderer` does not run: `COMPOSE_PROFILES` or the containers changed without an `up`. `dc up -d --wait` starts `kalla-renderer` while the profile `render` is on, and otherwise recreates the worker without the endpoint |
| The parser stays unhealthy for minutes after a start | It warms its slots and runs a self-test first; the worker reports it in its own health and retries |
| Worker health unhealthy on `embedding-canary`; embed, preview and evaluation jobs wait with `embed.canary_mismatch` | The last embedding canary check of a profile came out below 0.999: the gateway's model alias now answers with another model, which would mix vector spaces. Ask the gateway team what changed; once the profile's model is restored, run **Check embedding canary** again (admin UI, *Models*). The jobs continue when a check passes. A new model is a profile migration, not a fix here |
