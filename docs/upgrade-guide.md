# Upgrade guide and release checklist

How to upgrade a Källa deployment to a later release: the procedure every upgrade follows, then what each release adds
to it, newest first.

**For:** the operator of a Compose host, and of a Portainer stack or a Kubernetes deployment for the release notes
(their own steps: [Portainer](portainer.md#upgrade), [Kubernetes](kubernetes.md#updates-without-downtime)).
**Before you start:** a host installed as in the [production setup](production-setup.md), its backups set up
([backup and restore](backup-and-restore.md)), and the new release's bundle. `dc` below stands for
`docker compose --env-file /etc/kalla/.env`, run from the directory that holds `deploy/`.

Each release says whether it supports a **rolling update**: the previous version keeps running against the new schema
while its containers are replaced. A deployment runs **one slot** (one `kalla-api`, one `kalla-admin`) unless it was set
up with two, so an upgrade is a short, announced maintenance window whatever the answer. With two slots
(`init-deployment.sh --rolling`) a "yes" release is updated without downtime by `deploy/rolling-update.sh`
([Updates without downtime](zero-downtime-updates.md)). Until the first production deployment releases may break
compatibility, so check the answer every time; from then on migrations are expand/contract only and "no" is the
exception.

**A "no" release needs no manual stop on one slot.** `kalla-migrate` itself keeps the services a migration can't run
beside out of the database until their new version starts: its log says *Migration … stops the services of role …*, the
old container answers errors for the seconds until it is replaced, and the new one gets its access back when it starts.
With two slots or on Kubernetes, stop or scale down those services first. **An upgrade may skip releases** (each
release tests it by booting an earlier release's stack and applying the new file): read each skipped release's section
for what it asks of you, and do the update once.

Contents: *Upgrade procedure (Compose host)* (with *Your host differs from the bundle*) · *Image pins* · *Superuser
steps* · *Change types* · *Rolling back* · then a section per release, newest first: *Unreleased* (what the next
release brings so far), and *0.16.0* down to *0.9.1*. The release sections are kept as written: where an older one
says the procedure is "below", it means the procedure at the top of this page.

## Upgrade procedure (Compose host)

The one procedure for a host that runs the bundle with `docker compose` (one slot; with two,
[Updates without downtime](zero-downtime-updates.md); the Portainer stack, [portainer.md](portainer.md#upgrade)). A
release's own section
below says what that release adds to these steps (the older ones still repeat some of them). `deploy/doctor.sh` comes
first and last: it is read-only, and exits 1 on what blocks an upgrade.

1. **Check the host** with the new release's doctor. Unpack the release's bundle beside the live one (here
   `~/kalla-<version>/`) and point its doctor at the live env file with `--env-file` (0.11.0 and older have no doctor
   of their own). Without the option the doctor reads `/etc/kalla/.env`, and only when that file is missing the `.env`
   beside its own `deploy/`, which the unpacked bundle doesn't have; a host that still keeps its env file in the old
   `deploy/.env` names that file instead:

   ```bash
   sudo ~/kalla-<version>/deploy/doctor.sh --env-file /etc/kalla/.env --escrow-dir /media/<escrow>
   ```

   It names the project, the services' versions, where each volume's data is on the host and its free space, the
   overlays and profiles, the pgBackRest stanza, the WAL backlog and the newest backups, the newest key set, and which
   deploy directory the host units run from (run from the unpacked bundle, it warns that they run from another
   directory: expected until step 5). Fix every `BLOCK` line before going on, and read the `warn` lines: each one that
   applies is in *Your host differs from the bundle* below. Keep the output for step 9.
2. **Read** this guide's section for every release between yours and the target: *Rolling update*, migrations, new
   grants, superuser steps, settings. Review the release's image digests, SBOM and advisories.
3. **Announce** the window. `kalla-api` and `kalla-admin` are replaced together: the admin's test panel and answer judge
   run the same answering code as the api.
4. **Back up and check the escrow:**

   ```bash
   sudo deploy/backup-postgres.sh --type full --start-fast
   sudo deploy/escrow-keys.sh --verify /media/<escrow>
   ```

   Note the time: with the WAL archive, any later moment is restorable too
   ([backup and restore](backup-and-restore.md#restore-point-in-time)).
5. **New files and images.** Replace `deploy/` with the release's, or unpack it beside the old one. What is yours is
   outside it (the internal certificates and the generated secrets are in the Docker volumes):
   - the env file and the gateway's CA are in the state directory, `/etc/kalla`. Point the new `deploy/` at them with
     its own `sudo deploy/init-deployment.sh` (no options: it keeps every value and writes `COMPOSE_FILE` with the new
     directory), and remove or update any image pins you set (*Image pins* below). A host from before keeps its env
     file in the old `deploy/.env`: copy that file into the new `deploy/` first, and this run moves it to
     `/etc/kalla/.env`;
   - any other directory a `KALLA_*_DIR` names (your own trust, certificate or gateway-secrets directory): keep it
     outside `deploy/`. Their binds are not created when missing, so `up` fails without them;
   - your own Compose overlays. Keep them outside `deploy/` (for example in `/etc/kalla/`), named by an absolute path
     in `COMPOSE_FILE`, so the next upgrade doesn't replace them. Don't drop one from `COMPOSE_FILE` to make `up` start:
     an overlay that puts the data on a host disk would then start on empty volumes.

   Re-run `sudo deploy/host/install.sh` from the new `deploy/`: the units then act on it, through
   `/etc/kalla/host.env`. `sudo deploy/host/install.sh --check` says whether they do.
6. **Superuser steps**, only if the release lists them (below), all before step 7. Role caps and per-role settings
   run against the running database. A new `KALLA_POSTGRES_IMAGE` (the release notes say *Database image: new*;
   *unchanged from* means the release names the image you run) is not one of them: step 7 replaces kalla-postgres (a
   short outage of every service) and updates its extension.
7. **Migrate and replace.** Nothing is stopped first, also for a release marked *Rolling update: no*: `up` runs the
   migration while the old containers are still running, `kalla-migrate` keeps the ones that can't run beside it out of
   the database, and they are replaced right after.

   ```bash
   dc up -d --wait
   ```

   Compose recreates every container whose image or settings changed. `kalla-bootstrap` runs first, then
   `kalla-migrate`; api, admin and the worker start only after it has finished successfully, so no service runs against
   an older schema. The worker is stopped before its replacement starts (its leases make the pause harmless; an overlap
   would exceed its role's connection limit). The parser and ClamAV are recreated only if their image changed. On a host
   with two slots, `deploy/rolling-update.sh` takes this step's place
   ([Updates without downtime](zero-downtime-updates.md#update)): after the slots and the worker it recreates the
   parser, ClamAV, the renderer, `kalla-mcp-kommun`, `kalla-mcp-evenemang` and `kalla-openwebui` where they run and
   their image or settings changed, and runs `kalla-openwebui-setup` after Open WebUI. It never replaces the stack's TLS
   proxy (`kalla-proxy`): where that runs, the script's last lines give the command.
8. **Verify:** `dc ps` all healthy, `/health/ready` and `/version` of api and admin, `dc logs kalla-migrate` shows the
   expected migration, a test question in the admin's test panel, and the backup-status metrics are back to normal
   within a few minutes.
9. **Check the host again**, now with the live `deploy/doctor.sh --escrow-dir /media/<escrow>` (as root): the new
   versions, the same project, volumes and host paths as in step 1, the units warning of step 1 gone, and no `BLOCK`
   line.
10. **Record** the release, the image digests, the schema migration, both doctor outputs and the test evidence in
    change management.

> **Your host differs from the bundle** when step 1 shows any of these. Each one changes a step above.
>
> - **Another project name** than `kalla` (a `warn` line under *Project*): every `dc` command needs it. Set
>   `COMPOSE_PROJECT_NAME=<name>` in `/etc/kalla/.env` once, or Compose starts a second, empty deployment named `kalla`
>   beside yours. With two projects on the host, pass `--project <name>` to the doctor.
> - **Data on a host disk** (a *bind-backed volume* or a *bind* under *Volumes and free space*): this procedure leaves
>   the data where it is. Keep the overlay or the volume definitions that put it there (step 5): the bundle's
>   `compose.host-paths.yaml` with `KALLA_DATA_ROOT` (`init-deployment.sh --data-root`), or an overlay of yours outside
>   `deploy/`. Check in step 9 that the same host paths are listed.
> - **Changed ports or a hand-edited Compose file**: carry the change over in step 5 as an overlay of your own outside
>   `deploy/`, not as an edit of the release's files, which step 5 replaces. Compare `dc config --services` and
>   `dc config --images` before and after (plain `dc config` prints the gateway credential keys from `/etc/kalla/.env`).
> - **Host units from another directory or for another project** (a line under *Host units*): they run the old
>   bundle's scripts (or none, when that directory is gone), or back up a project that isn't this one. Units from before
>   0.12.0 have no `host.env` and act on `deploy/.env`'s project. Re-run `sudo deploy/host/install.sh` from the new
>   `deploy/` in step 5; with a project other than `kalla`, set `COMPOSE_PROJECT_NAME` in `/etc/kalla/.env` first, or
>   pass `--project <name>`.
> - **No backups configured** (no `compose.backup.yaml`, a `BLOCK` line under *Backups*): there is nothing to restore
>   from if step 7 fails, step 4's `backup-postgres.sh` fails, and step 8's backup metrics don't exist. Set up a backup
>   target first ([production-setup](production-setup.md)). To go on without one (a test host you can rebuild), pass
>   `--no-backups-ok` to the doctor in steps 1 and 9, and replace step 4 with a copy of the data:
>   `dc stop`, then copy each path the doctor lists under *Volumes and free space* (the host path of a bind-backed
>   volume, or the volume's `_data` directory) with `sudo cp -a` to a disk of its own, and `dc start`. Rolling back is
>   then copying it back with the services stopped.

## Image pins

Production runs images pinned by digest. A release bundle has each digest written into the Compose
files' `${KALLA_X_IMAGE:-…}` defaults by `deploy/build-release-bundle.sh`, which refuses an unpinned image; in a clone
the defaults of `deploy/compose.rag.yaml` are the last release's pins. To run images from a registry or built on the
host, or to override one, set the variable in `/etc/kalla/.env` (`init-deployment.sh --set
KALLA_API_IMAGE=<image>@sha256:…`; `--set KALLA_API_IMAGE=` removes it again):

| Variable | Image |
|---|---|
| `KALLA_POSTGRES_IMAGE` | `kalla/postgres` (pinned `pgvector/pgvector` plus pgBackRest) |
| `KALLA_MIGRATIONS_IMAGE`, `KALLA_API_IMAGE`, `KALLA_ADMIN_IMAGE`, `KALLA_WORKER_IMAGE` | the .NET services |
| `KALLA_PARSER_IMAGE` | the parser |
| `KALLA_CLAMAV_IMAGE` | `kalla/clamav` |
| `KALLA_RENDERER_IMAGE` | `kalla/renderer` |
| `OPENWEBUI_IMAGE` | Open WebUI, the profile `openwebui` (pinned in `deploy/compose.rag.yaml`) |
| `KALLA_PROXY_IMAGE` | nginx of the TLS proxy, the profile `proxy` (pinned in `deploy/compose.rag.yaml`) |
| `KALLA_MCP_KOMMUN_IMAGE` | `kalla/mcp-kommun`, a hosted MCP server, the profile `mcp` |
| `KALLA_MCP_EVENEMANG_IMAGE` | `kalla/mcp-evenemang`, a hosted MCP server, the profile `mcp-evenemang` |

## Superuser steps

The migrator (`kalla_migrator`) owns ragdb but is not a superuser and cannot create or alter roles or update an
extension, so two kinds of change need the bootstrap superuser. The deployment updates the extension itself; a change
to a role you run inside the kalla-postgres container over its socket, as the `postgres` user (peer authentication):

```bash
dc exec -T kalla-postgres psql -X -v ON_ERROR_STOP=1 -U postgres -d ragdb -c '<statement>'
```

**Role caps and per-role settings.** Connection limits, timeouts and the `hnsw.*` defaults of the service roles are
set only by `deploy/postgres/init.sql`, which runs once, when the database is created. `app-roles.sql`, which the
migration service applies on every run, re-grants table privileges but cannot change a role. A release that changes a
cap or a per-role setting lists the statements here; run them on existing databases before `dc up`, for example:

```sql
ALTER ROLE kalla_api CONNECTION LIMIT 26;
ALTER ROLE kalla_api IN DATABASE ragdb SET statement_timeout = '5s';
```

New sessions pick up a per-role setting; restart the service to make all its connections use it. Check the current
values with `SELECT rolname, rolconnlimit FROM pg_roles WHERE rolname LIKE 'kalla_%'` and `\drds`.

**Extensions: nothing to run.** A new `KALLA_POSTGRES_IMAGE` with a newer pgvector needs `ALTER EXTENSION vector UPDATE`
once the new image runs and before the migrations. The deployment does it: on a Compose host and in the Portainer stack
the one-shot `kalla-roles`, each time the stack starts (it changes nothing when the version is current); on a two-slot
host `deploy/rolling-update.sh --with-postgres`; on Kubernetes `deploy.sh`. The last line of `kalla-roles`' log says
which version ragdb has, for example *updated the vector extension from 0.8.7 to 1.0.0* or *vector extension 1.0.0 is
current*. If it fails, `kalla-migrate` and the services behind it don't start, and its log says why. Recreating
kalla-postgres restarts the database: a short outage of every service.

Two cases need the statement by hand, once the new Postgres runs:

- **Argo CD or Flux applies your overlay**, so `deploy.sh` doesn't run
  ([Kubernetes](kubernetes.md#updates-without-downtime)).
- **`rolling-update.sh` or `deploy.sh` stopped at the database step.** Run the statement before you run the script
  again: the image is no longer new to it, so it would go on to the migrations without the update.

On a Compose host the statement is `ALTER EXTENSION vector UPDATE` in the command above; on Kubernetes (`kalla`
is the example overlay's namespace):

```bash
kubectl -n kalla exec statefulset/postgres -- psql -X -v ON_ERROR_STOP=1 -U postgres -d ragdb -c 'ALTER EXTENSION vector UPDATE;'
```

## Change types

| Change | Procedure |
|---|---|
| pgvector (a newer version) | new `KALLA_POSTGRES_IMAGE`; the extension's update is above. The release says whether the search index must be rebuilt |
| Postgres major (17 → 18) | not rolling: `pg_upgrade` where possible (else `pg_dump`/`pg_restore` into a new volume), then a new pgBackRest stanza and a full backup |
| Word list or decompounder | changes the stored search text: the release ships a worker command that recomputes it in batches; the evaluation smoke set is compared before and after |
| Parser image (Docling, models) | the parse cache key includes the parser build, so old outputs stay valid; re-parsing is an opt-in publish |
| Embedding profile | never a migration: a background re-embed with the evaluation report |

A release that brings one of these says so in its section below, with any commands it needs.

## Rolling back

An image rollback is safe only when the previous version supports the new schema (a release with *Rolling update:
yes*). Never run a destructive down-migration: restore the backup of step 4 of the *Upgrade procedure* in place
(`restore-pitr.sh`, [backup and restore](backup-and-restore.md#restore-point-in-time)) and start the previous images.

An earlier database image can find a newer vector extension in ragdb. `kalla-roles` then leaves the extension as it is
and warns in its log (*ragdb has … and this database server offers the earlier …*); the stack starts. The release's
section says whether the earlier image serves the updated database.

## Unreleased

## 0.16.0

- **Rolling update: yes** from 0.15.1 for kalla-api and kalla-admin, **not for the worker**, and **the database keeps
  running** (the same image). Six migrations (`ClosedSources`, `SourceLevelChange`, `ChunkSetsByContent`,
  `SourceApprovals`, `ClosedSourcePartition`, `ParseOutputPartition`); no variable is required. `SourceLevelChange`
  changes a key that the worker of 0.15.1 writes with, so `kalla-migrate` keeps that worker out of the database until
  the new one starts, in every deployment form: nothing has to be stopped by hand. Crawling and document processing
  pause for that time and then go on by themselves. The migrations rebuild three indexes and add four, some seconds
  with half a million documents and a million chunk sets; questions are answered meanwhile.
- **Update the stack once** with the release's `compose.portainer.yaml` asset. A Compose host follows *Upgrade procedure
  (Compose host)*; a two-slot host runs `deploy/rolling-update.sh` (no `--with-postgres`). From 0.14.1 or earlier, go
  straight to 0.16.0 with the 0.15.0 section below too, its old gateway keys first: from there the database restarts
  once, with its new image.
- **Take a backup before the update: going back to 0.15.1 needs it**, because its worker does not start on the new
  schema (*Rolling back*). On a Compose host that is step 4 of the procedure; for a Portainer stack
  `deploy/backup-stack.sh` ([backup and restore](portainer.md#backup-and-restore)) or a snapshot of the server.

**Before the update**

- **Enter your own values where the installation relied on a default.** The defaults named one municipality and now name
  none. What you have saved stays as it is: settings, templates, assistants with their instructions. These change:
  - **Whom the assistants work for:** *Settings → Prompt texts*, *First line*. The default now says *en assistent för
    kommunen*; write your organisation's name there.
  - **Links in answers:** *Settings → Chat*, *Hosts answers may link to*. An empty list meant `umea.se` and
    `*.umea.se`, and now means none: an answer links to the documents it was given, and other links are removed. Add
    the hosts of your own websites.
  - **The crawler's name** was `UmeaKommunBot/1.0` and is `KallaBot/1.0`, in robots.txt too. If a website lets the old
    name in, in its robots.txt or its firewall, keep it with `Crawl__UserAgent="UmeaKommunBot/1.0"` on
    `kalla-worker`.
  - **Open WebUI's sign-in button** says *SSO* unless you have set `KALLA_OPENWEBUI_OIDC_PROVIDER_NAME` or the
    provider name in *Settings*.
- **Look at *Settings → Personal data*, *Our own e-mail domains*:** every installation so far began with `umea.se`
  there. Remove it if it is not yours, or a page with such an address is not flagged.
- **If you run `kalla-mcp-kommun`:** the descriptions of its two tools have changed. Upload its new
  `Contracts/tools.golden.json` as a planned change before the update
  ([tools](tools.md#planned-changes-and-drift)), or the hub turns the tools off until they are approved again.
- **Programs that read `owned_by`** in `GET /v1/models` now get `kalla`. MCP clients see kalla-api's server as
  `kalla-kunskap`, *Kommunens kunskapsbanker*. On Entra ID the registrations get names without the municipality the
  next time you apply `infra/entra`.

**The gateway**

- **The stack moves to Fors 0.17.1** (from 0.16.0: a rolling update, no variable to change; Fors's upgrade guide,
  *0.17.0* and *0.17.1*). The stack file pins its images: if you set `GATEWAY_IMAGE`, `ADMINAPI_IMAGE`,
  `MIGRATIONS_IMAGE` or `DATAAPI_IMAGE` to run a version of your own, remove them, or the gateway stays on that one. A
  gateway key with a personal data policy finds more than before, so one with *Block* can refuse a request it let
  through. A request policy's `reasoning_effort` works in more places, which can change costs and answers.
- **Amazon Bedrock, Google Vertex AI and the Gemini API** are new provider types in the gateway. They need outbound
  HTTPS from the gateway and its admin API to the provider (Fors's *Network and ports*). Delete such providers before
  you go back to an earlier gateway: it can't read them and answers every request with an error.

**After the update, by itself**

- **Sources whose information class was changed earlier are fetched again** (#1708), once, within a minute of the
  worker's start (a website with a night window at night, a paused source when it is resumed). It takes about as long
  as the source's first fetch and uses the embedding model as much. Nothing is fetched for a source whose documents
  have its class.
- **What nothing uses any more leaves the store** (#1708, #1712, #1716, #1735), also what was left there before the
  update: files that were deleted or replaced, attachments that never became a document, processed copies of old page
  versions and of deleted documents, and what an interrupted processing left. The nightly maintenance finds them within
  about a week, so its first runs can take longer, and they are removed after *Deleted files kept (days)* (35 unless
  changed): the store gets smaller five to six weeks after the update. Uploads that were never finished go in the second
  night. A file deleted in the last 14 days can still be restored. The upload copy of the backup is not changed: files
  that are gone from the store stay there until you prune it (*Upload copy* in the backup guide).

**When you want to**

- **A website that isn't open to everyone** (#1658), such as an intranet, can be added now. A platform administrator
  approves it before anything is fetched: ask its owner first, since the approval records who agreed and when.
- **A second hosted tool server, off by default** (#1655): `kalla-mcp-evenemang`, over the municipality's holiday
  calendar. Nothing changes until you turn on its profile `mcp-evenemang` (on Kubernetes its component): no service,
  network, port or firewall opening is added, also where the profile `mcp` is on. It is the only hosted server that
  fetches something from the web: one page, every hour. Only `--hardened` restricts where it can go (the page, the
  sign-in provider and the OTLP endpoint). To turn it on, an existing realm first needs this release's
  `rag-additions.tools.json`: copy it over the old one in the gateway's additions directory and run the gateway's
  Keycloak `up` again. The secret stays the same and nothing is deleted. On Entra ID, apply `infra/entra` again and
  assign `Tools.Invoke` on the new registration to `kalla-tools`. Then follow
  [tools](tools.md#the-holiday-calendars-server): the profile, the firewall and the registration. With `ca.key` kept
  offline, put it back in `kalla-certs` for the first start with the profile, since the server gets a certificate of its
  own.
- **Portainer: remove five old volumes** that are no longer used: `<stack>_rag-certs`, `<stack>_rag-secrets`,
  `<stack>_rag-blobs`, `<stack>_rag-openwebui-data` and `<stack>_rag-postgres-data`. In a stack first installed with
  0.9.0 or later they are empty. In one that began before, they still hold its data from the day it was updated to
  Källa: uploads, chats and the database, so personal data. Nothing has read them since. When the stack runs on this
  release, remove them under *Volumes*.

## 0.15.1

- **Rolling update: yes** from 0.15.0, **and the database keeps running**: no migration, no variable changes, the same
  gateway (Fors 0.16.0) and the same database image. Update the stack once with the release's `compose.portainer.yaml`
  asset. On a two-slot host run `deploy/rolling-update.sh` (no `--with-postgres`). From 0.14.1 or earlier, straight to
  0.15.1 by the 0.15.0 section below, its old gateway keys first.
- **Open WebUI restarts with new settings**: it loads nothing from other sites, does not open a preview of code by itself,
  and shows the text behind a citation as plain text. If you added `CONTENT_SECURITY_POLICY`, `IFRAME_CSP`,
  `DEFAULT_INTERFACE_SETTINGS` or `DEFAULT_MODEL_PARAMS` to the stack file yourself, this release's file has them. A logo
  or an assistant's picture given as an address on another site no longer shows
  ([optional components](optional-components.md)). People who have a chat open reload the page.
- **Links to other sites in answers may turn into plain text.** Only the hosts under *Settings → Chat*, *Hosts answers
  may link to*, and the exact addresses of the documents found are clickable. If your assistants refer to other sites,
  such as an authority's, add them there, one a line; `*.example.se` covers every subdomain.

## 0.15.0

- **Rolling update: no**: `kalla-postgres` gets a new image (pgvector 1.0.0), so the database restarts once, a short
  outage of every service (announce it). Seven migrations (`JobLeaseNumber`, `FailedFetchIndex`, `ServiceInstances`,
  `PiiDecisions`, `AuditRetentionStep`, `ParseObservationsComplete`, `SiteProfilePreviousVersion`); no variable is
  required. Update the stack once with the release's `compose.portainer.yaml` asset. A Compose host follows *Upgrade
  procedure (Compose host)*; on a two-slot host run `deploy/rolling-update.sh --with-postgres`. On Kubernetes nothing
  has to be scaled down first: the *no* is only the database's restart. **Before the update:** replace old gateway keys,
  and look at what is removed afterwards (the next four points).
- **Installed before 0.9.0, also when upgraded since: replace the old gateway keys before this update.** A key that
  begins with `ume-sk-` (or `ume-dk-`, the Data API's) is refused with `401` as soon as the gateway runs 0.16.0, also
  during a grace period. In the gateway's admin, search for `ume-` under *Access → Keys*:
  - **Role *Assigned*** (the keys assistants and knowledge bases run on): do nothing. They are never sent, so they keep
    working, and they can't be rotated.
  - **An application's key:** *Rotate*, and give the application the new key before the update.
  - **Källa's three keys** (`rag-api`, `rag-admin`, `rag-worker`), in a Portainer stack: *Rotate* each with a grace
    period, and give Källa the new secret in one of two ways. *Only Portainer:* paste the secret that *Rotate* shows
    into the stack variable `KALLA_API_GATEWAY_KEY`, `KALLA_ADMIN_GATEWAY_KEY` or `KALLA_WORKER_GATEWAY_KEY`; a set
    variable wins over the file. *With a shell on the host:* remove the old files, and the gateway writes the new
    secrets:

    ```bash
    docker run --rm -v <stack>_integration-secrets:/s alpine sh -c \
      'rm -f /s/*/rag-api /s/*/rag-admin /s/*/rag-worker'
    ```

    Then update the stack with its **present** file, check that Källa answers, and only then do this update. On a
    Compose host, rotate as in [the production setup](production-setup.md#gateway-credential-keys).
  - **A Data API key (`ume-dk-`)** is under *Access → Data API access* and can't be rotated: create a new one, give it to
    the reporting tool, then revoke the old one.
- **Old audit entries are removed**: from the first night after the upgrade, audit log entries older than
  *Audit log kept (days)* under *Settings* → *Retention* are deleted, with the records of tool calls and of changed tool
  definitions of the same age. The default is 730 days, so nothing goes until an entry is two years old; look if you
  lowered it. To keep every entry, empty the setting before the upgrade (0.14.1 calls it *Audit retention days*).
  The database grant the nightly job needs comes with the migration service's role script, which runs at every start:
  nothing to run by hand.
- **Old quarantined files are removed**: in the first night after the upgrade every file the malware scan held
  back whose *Deleted on* date has passed (30 days after it was found, unless changed) leaves the source's quarantine
  list, and its stored copy is purged after *Deleted files kept (days)* (in 0.14.1 *Blob purge
  delay days*). Note what you need from the list (*Held and
  quarantined* on the source's page) before the upgrade.
- **A website page that keeps failing is now removed**: one that answers with a server error or times out in four
  runs in a row over at least 14 days, as a page answering 403 already was. When many pages are, the run waits for a
  decision. *Failures by reason* on a run's page lists them.
- **The database image is new, so the database restarts** (pgvector 1.0.0): a short outage of every service while
  `kalla-postgres` is replaced. **No SQL by hand** in the Portainer stack or on a Compose host: the one-shot
  `kalla-roles` updates the vector extension before the migrations, and its log ends with *updated the vector extension
  from 0.8.7 to 1.0.0* (*vector extension 1.0.0 is current* on later starts); if it fails, `kalla-migrate` and the
  services after it don't start, and its log says why. On a two-slot host run
  `deploy/rolling-update.sh --with-postgres`; on Kubernetes `deploy.sh` does it. **No index rebuild:** the search
  index's format is unchanged.
- **If you set `KALLA_POSTGRES_IMAGE`** to keep the 0.14.0 database image, remove the variable, or the stack stays on
  pgvector 0.8.7.
- **Run `ALTER EXTENSION vector UPDATE` yourself in two cases** (the commands are above, under *Superuser steps*): Argo
  CD or Flux applies your Kubernetes overlay; or `rolling-update.sh` or `deploy.sh` stopped at the database step, and
  then before you run the script again. With Argo CD's or Flux's migration hook the migrations run first, which is fine
  for this release. If you run your own Postgres on Kubernetes, there is nothing to do: pgvector 0.8
  is still enough.
- **The gateway moves to Fors 0.16.0** (from 0.15.0: a rolling update of the gateway, no variable to change; Fors's
  upgrade guide, *0.15.1* and *0.16.0*). The stack file pins its images. If `Chat__GatewayHeadersTimeoutSeconds` is
  set to less than 60, remove it: it now also covers the time until the model begins to answer. A proxy of your own in
  front of kalla-api needs a read timeout well above 60 seconds (the examples have 300 to 600): nothing is sent while
  the model thinks.
- **An application of your own that sends `x-ume-…` headers to the gateway** must send `x-fors-…` before the update. The
  old names are ignored without an error, `x-ume-max-residency` among them: the request is then limited only by what
  its key allows. `/v1/ume/context` is gone (`/v1/fors/context`).
- **A gateway that runs elsewhere**: update Källa first, then the gateway. From Fors 0.12.1 or older, it goes to 0.15.1
  before 0.16.0.
- The volumes `<stack>_ume-certs` and `<stack>_ume-secrets` are no longer used. Remove them when the stack runs.
- **Alerts to Teams or Slack** (new, optional): set `FORS_ALERT_WEBHOOK_URL` and `FORS_ALERT_WEBHOOK_FORMAT` (`Teams`,
  `Slack` or `Json`). The gateway then needs outbound HTTPS to that service.
- **GDM prices at Riksbanken's daily rate** (Fors 0.15.1): turn it on for a GDM provider in the gateway only after every
  admin API instance runs the new version; the admin API then needs outbound HTTPS to `api.riksbank.se`.
- **Escrow the keys again** after this update, on every installation (`deploy/escrow-keys.sh`, then `--verify`): the
  set now also holds the cache and crawl key peppers, the tool-call audit key and Open WebUI's key for kalla-api, and
  on a Portainer stack the gateway's pepper and Data Protection certificate. Until then `--verify` names them as
  `FAIL … not in the escrow set`. A Portainer stack can now be backed up with `deploy/backup-stack.sh` on a schedule
  of your own ([backup and restore](backup-and-restore.md#the-portainer-stack)).
- **Telemetry has Källa's own variables**. On a Compose host, rename `FORS_OTEL_ENDPOINT` to
  `KALLA_OTEL_ENDPOINT` in `/etc/kalla/.env` (`sudo ./deploy/init-deployment.sh --set KALLA_OTEL_ENDPOINT=<collector>`,
  then delete the `FORS_OTEL_ENDPOINT` line), and the same for `FORS_OTEL_TRACES_SAMPLER` and
  `FORS_OTEL_TRACES_SAMPLER_ARG` if you set them (`KALLA_OTEL_TRACES_SAMPLER`, `KALLA_OTEL_TRACES_SAMPLER_ARG`); then
  `docker compose --env-file /etc/kalla/.env up -d --wait`, and with `--hardened`
  `sudo systemctl start rag-firewall.service`. Until then the services send no telemetry, the host firewall no longer
  opens the collector's port, and kalla-bootstrap's checklist and Home name the old variables as no longer read. In a
  Portainer stack nothing has to change for the endpoint: Källa's services still use `FORS_OTEL_ENDPOINT` while
  `KALLA_OTEL_ENDPOINT` is unset. A stack that raised Källa's trace rate through `FORS_OTEL_TRACES_SAMPLER` or
  `FORS_OTEL_TRACES_SAMPLER_ARG` sets `KALLA_OTEL_TRACES_SAMPLER` or `KALLA_OTEL_TRACES_SAMPLER_ARG` instead: the
  gateway's variables now set the gateway's rate alone. Then set up the alerts the runbook lists under *Alerting*.
- **Two-slot hosts: no `docker compose up -d` after `rolling-update.sh` for the profile services.** The script now
  replaces `kalla-mcp-kommun` and `kalla-openwebui` itself, one at a time (each is down for a moment while it restarts).
  Only the stack's TLS proxy (`kalla-proxy`, profile `proxy`) is left for you: where it runs, the script's last lines
  give the command (`docker compose --env-file /etc/kalla/.env up -d --no-deps --wait kalla-proxy`).
- **A sign-in page stored as a document before this release** is not found by itself. It goes when its address next
  answers in full: the page is read again if it is open, or fails as a sign-in page and is removed after four such
  runs over 14 days. A website that answers "not modified" keeps it until a run that asks for every page in full:
  every fourth full run of a website source, but no scheduled run of an address list. Search the documents for the
  sign-in page's text, and for an address list take the address out and add it again.
- **A website that shows its sign-in page also as its robots.txt** is not fetched until robots.txt answers with
  rules or with 404. A run then says that robots.txt could not be read, and nothing is removed. robots.txt can be
  ignored for the host under *Settings → Website fetching → Host politeness*, with a reason.
- **Rolling back past this release** works: 0.14.1's services run on the new schema. They know nothing of documents
  rejected in the personal-data review since, so such a document can return to the search. The database image can stay
  or go back too: pgvector 0.8.7 serves the updated database, with the earlier release's files or with only
  `KALLA_POSTGRES_IMAGE` set back. In the second case `kalla-roles` warns in its log that the extension is newer than
  the server's, and the stack starts.

## 0.14.1

- **Rolling update: yes** from 0.14.0, **and the database keeps running**: no migration, no variable changes, the same
  gateway (Fors 0.15.0). Update the stack once with the release's `compose.portainer.yaml` asset (or set Källa's image
  variables to `0.14.1`). On a two-slot host run `deploy/rolling-update.sh` (no `--with-postgres`), then
  `docker compose up -d` for kalla-mcp-kommun, which the script leaves on the old image. From 0.13.0 or earlier,
  straight to 0.14.1 by the 0.14.0 section below.
- **The database image is unchanged from 0.14.0** (the release notes say *Database image: unchanged from v0.14.0*):
  the release names the image your stack already runs,
  `ghcr.io/thekim1/kalla/postgres:0.14.0@sha256:b0735236e5693eb5d12870afca5ac1cb74c00d937d05c2a203dbe5ded42dd558`, so
  `kalla-postgres` is not recreated. If you set `KALLA_POSTGRES_IMAGE` to that reference to avoid a restart, you can
  take the variable away now.
- **Källa's other services restart on this release's images; `kalla-parser`, `kalla-renderer` and `kalla-worker` are
  the ones whose contents changed** (Debian's and Ubuntu's security fixes, LibreOffice 26.8.3 in the parser; the
  crawl releaser in the worker). The gateway, Open WebUI and the proxy keep their images. A page being rendered or a
  document being converted at that moment is tried again by the worker. Nothing is parsed again because of the
  update: documents already processed stay as they are.
- **A crawl running across the update goes on**: its pages already queued are fetched by the new worker, and from
  then on one releaser paces each host for every source that crawls it. Nothing to set: `Crawl:FetchBatchPerHost`,
  which no deployment set, is no longer read.
- **The release notes say from now on whether the database image is new.** *Database image: unchanged from vX.Y.Z*:
  the release names the image your stack already runs, `kalla-postgres` keeps running and `rolling-update.sh` needs no
  `--with-postgres`. *Database image: new*: updating the stack restarts the database, a short outage of every service,
  as before.

## 0.14.0

- **Rolling update: no** from 0.13.0: `kalla-postgres` gets a new image (glibc and openssl fixes), so the database
  restarts once, a short outage of every service (announce it). Three migrations (`AssistantTemplateClassification`,
  `ParseObservationsByTime`, `SharedCrawlFrontier`); no variable is required. Update the stack once with the release's
  `compose.portainer.yaml` asset (or set Källa's image variables to `0.14.0` and the gateway's to `0.15.0`). A Compose
  host follows *Upgrade procedure (Compose host)*; on a two-slot host run `deploy/rolling-update.sh --with-postgres`,
  then `docker compose up -d` for the profile services it leaves on the old image (kalla-mcp-kommun, kalla-openwebui,
  kalla-proxy).
- **Each website source fetches every page once in full** after the upgrade: `SharedCrawlFrontier` empties
  `CrawlFrontier` and `CrawlClaims`, so the next crawl sends no conditional requests and skips nothing by `lastmod`.
  Plan the first crawls of large sites for a quiet time.
- **The `mcp` network moves to 10.217.17.0/24** (#1355), outside Docker's default address pools. Nothing to do: the
  update recreates the network on the new subnet with kalla-api, kalla-admin and kalla-mcp-kommun. If you set
  `KALLA_MCP_SUBNET` for 0.13.0, it stays in force. If 10.217.17.0/24 is routed on your network, set
  `KALLA_MCP_SUBNET` to a free /24 outside 172.17-31.x and 192.168.x (or to 172.30.17.0/24 to keep 0.13.0's range).
  With `--hardened`, re-run `sudo deploy/host/install.sh` from the new `deploy/` so the firewall follows.
- **The seeded assistant templates are renamed to English** with their information class: Allmän rådgivning becomes
  Citizen service, Intern policy Staff policy questions, and Handläggningsstöd Case handling support. Nothing to do: the
  migration renames only a template no one has changed since it was seeded, and only where the English name is free. An
  edited template keeps its name; give it a class under *Settings → Assistant templates* if you want one preselected.
- **Install pages moved**: the optional components (malware scan, ClamAV signatures, renderer, rerank,
  telemetry, Open WebUI) are in `docs/optional-components.md`, and the sign-in steps for every provider in
  `docs/keycloak.md` (*Sign-in* on the website), no longer in `docs/production-setup.md`. Nothing to do.
- **Runbook pages moved**: the steps for backup and restore (with key escrow and the upload copy), secrets and
  certificates (renewal and rotation), costs (with gateway keys and budgets) and public-records requests moved out of
  `docs/runbook.md` into `docs/backup-and-restore.md`, `docs/secrets-and-certificates.md`, `docs/costs.md` and
  `docs/public-records.md`; *Certificate and secret rotation* is no longer in this guide. Nothing to do.
- **Admin assistant and tools pages**: switching on the admin assistant moved from `docs/production-setup.md`
  and its operation from `docs/runbook.md` into `docs/admin-assistant.md`; the hosted MCP server's setup and operation
  moved from the production setup, the runbook, `portainer.md` and `kubernetes.md` into `docs/tools.md`. Nothing to do.
- **This guide starts with the procedure**: *Upgrade procedure (Compose host)*, *Image pins*, *Superuser steps*,
  *Change types* and *Rolling back* come first, the release sections follow, newest first. `docs/README.md` lists
  every page by reader. Nothing to do.
- **The handbook search turns on** in a deployment that never saved *Search the handbook* (*Settings → Admin
  assistant*): after the upgrade the admin assistant searches the handbook, and Help has a search box, once the
  handbook is indexed. A deployment that saved it off keeps it off. Each search makes one embedding call through the
  gateway on the handbook's embedding profile. To keep it off, switch it off there and save.
- **The gateway moves to Fors 0.15.0** (from 0.14.0: a rolling update; its two migrations only add columns; Fors's
  upgrade guide, *0.15.0*). The Portainer stack pins its images; a separate gateway follows Fors's guide. Add a GDM
  provider in the gateway only after every gateway instance runs 0.15.0. With `FORS_OTEL_ENDPOINT` set, the gateway
  now keeps a tenth of its own traces, through the same `FORS_OTEL_TRACES_SAMPLER*` variables that already set
  Källa's services' sampling: `FORS_OTEL_TRACES_SAMPLER_ARG=1.0` keeps every trace of both. A proxy of your own in
  front of the gateway: allow 100 MB request bodies if GDM's document conversion is used.

## 0.13.0

- **Rolling update: no** for the Portainer stack, from 0.12.0: the migration `HandbookKnowledgeBase` makes
  `Collections.DepartmentId` nullable for the handbook's row, which 0.12.0's services cannot read, so `kalla-migrate`
  keeps the old kalla-api, kalla-admin and worker out of the database until their new versions start (nothing to stop
  by hand on one slot; with two slots or on Kubernetes, stop or scale them down first). Twelve migrations in all; no
  variable is required, and the new ones have defaults. Paste this release's stack file (or set the image variables to
  0.13.0's) and update the stack once. A Compose host follows *Upgrade procedure (Compose host)*.
- **The gateway stays on Fors 0.14.0.** Nothing to do there.
- **The handbook search is off** after the upgrade: Help's pages are there, and a platform admin switches the search on
  under *Settings → Admin assistant* when wanted. The admin assistant's *Writes* switch is off too; leave it off until
  the data protection officer has answered (Decisions "Admin assistant").
- **Home reads the backup status** (#1134): with `compose.backup.yaml`, kalla-admin mounts the host's `/var/lib/kalla`
  read-only and reads `backup.prom` there. Nothing to set; install the host units (`deploy/host/install.sh`) if
  `rag-backup-status.timer` isn't running, or Home says the backup status can't be read.
- **`/mcp` and the realm's `Mcp.Use` scope** (B-95): `rag-additions.json` adds the client scope `Mcp.Use`; pull the
  new file into the gateway's additions directory. kalla-api maps `/mcp` wherever `Rag__Roles` has `mcp` and an
  authority is set, but serves no one until a platform admin registers an `mcp-client` and a knowledge base's
  owners let it in under *Access over MCP* on the *Sharing* tab (#1190). Don't register one before a real MCP client
  has been tried against your realm (to-verify #187). On Entra set `RagApi__McpScope` (env `KALLA_API_MCP_SCOPE`) to
  `api://<kalla-api app id>/Mcp.Use`.
- **Building the admin image from a clone has one more step** (`docs/production-setup.md`, *From a clone*): write
  the handbook's bundle with `python3 -I scripts/handbook/generate.py --bundle src/Kalla.AdminApi/obj/handbook
  --version <version>` before `dotnet publish … -p:PublishAdminUi=true`; the publish stops with a message without
  it. Released images need nothing.
- **A new internal network `mcp` with a fixed subnet** (A-56): kalla-api and kalla-admin join it on every deployment,
  with or without tools, at 172.30.17.0/24. If the update stops with "Pool overlaps with other one on this address
  space", another network on the host holds that range: set `KALLA_MCP_SUBNET` to a free /24
  (`init-deployment.sh --set KALLA_MCP_SUBNET=...`, or the Portainer stack's variable) and update again. With
  `--hardened`, the host firewall's rules for `mcp` and `mcp-kommun-egress` come from the new bundle's script: re-run
  `sudo deploy/host/install.sh` from the new `deploy/`, as every upgrade does.
- **The tool-call audit key is generated** (A-56): `kalla-bootstrap` writes `Security__ToolAuditKey` for kalla-api and
  kalla-admin on the first update; the warning about a random key goes away. Nothing to do.
- **Tools are opt-in** (A-56): nothing runs until you add the profile `mcp`. To run `kalla-mcp-kommun`, follow the
  production setup's *Tools: hosted MCP servers* (Keycloak: `rag-additions.tools.json` and `KALLA_TOOLS_CLIENT_SECRET`,
  the same value in both; `docs/keycloak.md`, *Tools*).

## 0.12.0

- **Rolling update: yes** for the Portainer stack, from 0.11.0: one migration adds the nullable column
  `config."Assistants"."UnusedKeptUntil"`; no variable is required. Paste this release's stack file (or set the image
  variables to 0.12.0's) and update the stack once. A Compose host follows the steps below and *Upgrade procedure
  (Compose host)*.
- **The gateway moves to Fors 0.14.0** (from 0.13.0: a rolling update with no migration and nothing to do; Fors's
  upgrade guide, *0.14.0*). The stack file pins its images.
- **One upgrade procedure for a Compose host** (#1101): *Upgrade procedure (Compose host)* below replaces *Upgrade
  procedure (single slot)*. It starts with the new release's `deploy/doctor.sh`, run from the unpacked bundle with
  `--env-file` pointing at the live `deploy/.env`, and ends with the doctor again. Step 5 lists what to carry forward
  when `deploy/` is replaced: `deploy/.env`, `deploy/gateway-ca/` and any other directory a `KALLA_*_DIR` names there,
  and your own overlays, best kept outside `deploy/`. The box *Your host differs from the bundle* says what changes
  when the doctor shows another project name, data on a host disk, changed ports, host units from another directory or
  no backups.
- **`deploy/doctor.sh` blocks a deployment without backups** (#1121): no `compose.backup.yaml` is now a `BLOCK` line.
  On a test host you can rebuild, pass `--no-backups-ok` (*Upgrade procedure (Compose host)*, *Your host differs from
  the bundle*).
- **Re-run `sudo deploy/host/install.sh` after this upgrade** (#1101 D6, Compose hosts with the host units).
  - It writes `/etc/kalla/host.env`, which the units now read; without it they don't start.
  - With a project other than `kalla`, set `COMPOSE_PROJECT_NAME` in `deploy/.env` first, or pass `--project <name>`.
  - `sudo deploy/host/install.sh --check` then says `ok`.
- **`deploy/.env` moves to `/etc/kalla/.env`** (#1101 D4, Compose hosts).
  - Run the new bundle's `sudo deploy/init-deployment.sh` with no options, with the old `deploy/.env` copied into the
    new `deploy/` first. It moves the file to `/etc/kalla/.env`, still mode 600, owned by the user who ran sudo. A
    `--gateway-ca-file` given again goes to `/etc/kalla/gateway-ca/`.
  - Then re-run `sudo deploy/host/install.sh`: the units read the env file's path from `/etc/kalla/host.env`.
  - `dc` is now `docker compose --env-file /etc/kalla/.env`.

## 0.11.0

- **Rolling update: yes** from 0.10.0: three migrations, each a new table (`chat."AssistantDailyOutcomes"`,
  `chat."AssistantDailyGaps"`, `chat."DocumentDailyFeedback"`), whose grants the migration service applies at start; no
  variable changes. Paste this release's stack file (or set the image variables to 0.11.0's) and update the stack once.
  From 0.9.2 or earlier, first to 0.10.0 by its section below.
- **The gateway stays at Fors 0.13.0**: nothing to do on the gateway side.

## 0.10.0

- **Rolling update: yes** from 0.9.2: three migrations, all additive (new tables, nullable columns and one column with
  a default, wider check constraints), no variable changes. Paste this release's stack file (or set the image variables
  to 0.10.0's) and update the stack once. From 0.9.1, straight to 0.10.0 by the 0.9.2 section below.
- **The gateway first, or together: Fors 0.13.0** (the Portainer stack pins it; rolling update yes from Fors 0.12.2; a
  separate gateway follows Fors's guide, *0.13.0*). With it the admin UI shows the organisation's logo; with an older
  gateway it keeps the built-in mark.
- **The stack's TLS proxy** (profile `proxy`): kalla-bootstrap writes its new nginx.conf at the update, but the running
  `kalla-proxy` reads it only at start. After the update, restart `kalla-proxy` (Portainer: *Containers*, select,
  *Restart*; Compose: `dc restart kalla-proxy`). Without that, users can still get `502 Bad Gateway` after signing in
  until they clear their cookies.
- **Kubernetes with ingress-nginx:** add `nginx.ingress.kubernetes.io/proxy-buffer-size: 32k` to the annotations of
  the `kalla-admin` Ingress (as in `deploy/kubernetes/example/ingress.yaml`) and apply it.
- **A proxy of your own in front of Källa or the gateway:** add `proxy_buffer_size 32k; proxy_buffers 8 32k;
  proxy_busy_buffers_size 64k; large_client_header_buffers 4 32k;` at its `http` level (Nginx Proxy Manager: each
  proxy host's *Advanced* tab, or `/data/nginx/custom/http_top.conf`), then reload it. An F5 or another proxy: allow
  response headers of at least 32 KB. **Check:** sign in with a browser that still has old cookies for the host; the
  proxy's log has no `upstream sent too big header`.
- **The nightly answer evaluation is on after the upgrade.** From the first night every published, active assistant
  whose knowledge bases have test questions answers up to 100 of them, and the judge model rates each answer: up to 100
  answers and 100 judge calls per assistant and night, charged to the assistant's gateway key. Nothing runs while no
  judge model is set. To run fewer, or none, set *Questions per assistant and night*, or switch *Run the nightly answer
  evaluation* off, in *Settings › Evaluation* (`Settings.EvaluationAnswerQuestions`, 0 = off).

## 0.9.2

- **Rolling update: yes** from 0.9.1: no migration, no variable changes, the same gateway (Fors 0.12.2). Paste this
  release's stack file (or set the image variables to 0.9.2's) and update the stack once.
- **Sources that render JavaScript**: on 0.9.1 their pages failed with `render.unavailable` and went back to the
  queue. Nothing to do but update: the queued fetch jobs run once the new worker is up. A source whose fetch mode was
  set to plain HTTP as a workaround can be set back to the browser mode.
- **Topics:** a topic rule (*Edit processing* › *Topics*) whose `match` was written as an address
  (`https://www.example.se/…/`) tagged nothing until now. From 0.9.2 it matches; the topics appear when the pages are
  next processed again (publish the processing, or reprocess the source).

## 0.9.1

- **Rolling update: no**, though there is no migration and no variable changes: the update recreates
  `kalla-postgres` (its socket moves into the volume `kalla-postgres-socket`) and, with Fors 0.12.2 in the Portainer
  stack, the gateway's `postgres`: a short restart of each database. Update the stack once.
- **The gateway first, or together: Fors 0.12.2** (the Portainer stack pins it; a separate gateway follows Fors's
  guide, *0.12.2*).
- **New volume `kalla-postgres-socket`** (Compose and Portainer): `kalla-postgres`'s Unix socket, in memory
  (`tmpfs`), shared with `kalla-roles`. `kalla-postgres` is recreated once by the update, a restart of the database.
  Nothing to set.
