# Optional components

How to switch on, or off, each part of Källa that a deployment may leave out, on a Compose host, a Portainer stack and
Kubernetes.

**For:** the operator who installed Källa and now adds or removes a component. **Before you start:** a running
installation: [Compose](production-setup.md) (or the [quick start](compose-quick-start.md)), [Portainer](portainer.md)
or [Kubernetes](kubernetes.md). On a Compose host the commands run from the directory that holds `deploy/`, with the
deployment's env file `/etc/kalla/.env` that `init-deployment.sh` writes.

| Component | On by default | Compose | Portainer | Kubernetes |
|---|---|---|---|---|
| [Malware scan](#malware-scan) | yes | the profile `clamav` | the profile `clamav` | `components/clamav` and `ClamAv__Mode` |
| [ClamAV signatures through a proxy](#clamav-signatures) | no | `--freshclam-proxy` | not available | not available |
| [Renderer](#renderer) for JavaScript pages | no | the profile `render` | the profile `render` | `components/renderer` |
| [Rerank](#rerank) | no | admin setting | admin setting | admin setting |
| [Telemetry](#telemetry) | no | `KALLA_OTEL_ENDPOINT` | `KALLA_OTEL_ENDPOINT`, else the gateway's `FORS_OTEL_ENDPOINT` | `OTEL_EXPORTER_OTLP_ENDPOINT` |
| [Open WebUI](#open-webui) | no | the profile `openwebui` | the profile `openwebui` | not available |

A Compose **profile** is a named group of services in `deploy/compose.rag.yaml` that runs only while its name is in
`COMPOSE_PROFILES`. On a Compose host `init-deployment.sh --profiles LIST` sets that list, and the list replaces the
current one, so name every profile you keep (`--profiles ''` runs none). In a Portainer stack `COMPOSE_PROFILES` is a
variable of the stack. `docker compose up` leaves the container of a profile that is switched off alone: remove it by
hand, as each section says.

The hosted MCP servers for tools (the profiles `mcp` and `mcp-evenemang`) are described in [tools](tools.md).

## Malware scan

The worker can scan every upload and every fetched file other than HTML, text and CSV with ClamAV before storing it.
The scan is the deployment's choice, and it is on by default. `kalla-bootstrap`, the one-shot container that writes the
services' secrets and settings at every start, sets the worker's mode (`ClamAv:Mode`) from the profile `clamav`: `on`
with it, `off` without it.

- **`on`** (the default): `kalla-clamav` runs and the worker scans each file. The scan fails closed: while clamd is down
  or still loading its signatures, those files wait with `clamav.unavailable` and are retried.
- **`off`**: no `kalla-clamav` runs and the worker contacts no clamd. Files are stored and parsed **without a malware
  scan**, and nothing is quarantined. The worker says so at every start with a warning and security event 5106
  `rag.malware.scan_off` ([security events](security-events.md)); its `clamav` health check stays healthy and says the
  scan is off. Upload slots are `unscanned` (never `clean`), a run's report has `malwareScan: "off"`, and in the admin
  UI the Files card's summary, each such file's details and those runs say that the files were not scanned.

Choose `off` only where the files come from sources you trust, or are scanned before they reach Källa. **Files stored
while the scan is off are not scanned when you turn it on later**: they stay as they are, still counted in the Files
card's summary and noted in their details. Only new and changed files are scanned from then on. Without the scan the
host needs less: the `kalla-clamav` row of the production setup's [*Sizing*](production-setup.md#sizing) drops out.

**Compose:**

1. Re-run `init-deployment.sh` with the new profile list, with or without `clamav`, for example
   `./deploy/init-deployment.sh --profiles clamav,render` or `--profiles ''`.
2. Run `docker compose --env-file /etc/kalla/.env up -d --wait`. It recreates the worker with the new mode.
3. When turning it off, remove the scanner: `docker compose --env-file /etc/kalla/.env rm -sf kalla-clamav`.

When turning it on, freshclam downloads the signatures first, which takes several minutes; files wait with
`clamav.unavailable` until clamd is ready.

**Check it worked:** with the scan on, `docker compose --env-file /etc/kalla/.env ps kalla-clamav` shows it healthy (its
health check scans a file through clamd, after a start period of up to ten minutes for the first signatures). With the
scan off, the worker's log has the warning at start and security event 5106 is logged.

**Portainer:** add `clamav` to `COMPOSE_PROFILES`, or take it out, and update the stack; when turning it off, remove the
stopped `kalla-clamav` container. **Kubernetes:** the component `components/clamav` and the worker's `ClamAv__Mode`
literal, both changed in the overlay ([Kubernetes](kubernetes.md#malware-scan) has the steps).

## ClamAV signatures

With the malware scan on, freshclam (the signature updater inside `kalla-clamav`) fetches new signatures straight from
`database.clamav.net` four times a day. There is no internal mirror. On a Compose host it does so through the
`kalla-mirror` network, which reaches nothing else.

With `--hardened` (the Compose host's firewall, [production setup](production-setup.md#host-prerequisites)), that host
name is served by a content delivery network whose addresses change. The firewall resolves the name when it runs, at
Docker's start and every 15 minutes, so an address change can block updates until the next run. **Where IT provides an
egress proxy, use it.**

**Compose:**

1. Re-run `./deploy/init-deployment.sh --freshclam-proxy HOST:PORT`. It adds `compose.clamav-conf.yaml` to the env
   file's `COMPOSE_FILE`.
2. Run `docker compose --env-file /etc/kalla/.env up -d --wait`. `kalla-bootstrap` copies the image's ClamAV
   configuration (`images/clamav/`, at the same path in a release bundle) to the `kalla-config` volume and writes
   `HTTPProxyServer` and `HTTPProxyPort` into its copy of `freshclam.conf`; the overlay mounts the copies.
3. With `--hardened`, run `sudo systemctl start rag-firewall.service`: the `kalla-mirror` network then reaches only the
   proxy.

`--host-memory 24` adds the same overlay, for two settings that need the larger host: ClamAV keeps its old engine while
it reloads signatures (`ConcurrentDatabaseReload yes`) and test-loads updates (`TestDatabases yes`). Otherwise the
image's own configuration is used.

**Portainer:** the stack has no setting for a freshclam proxy; freshclam fetches from `database.clamav.net` directly.
**Kubernetes:** `components/clamav` sets no proxy for freshclam; its NetworkPolicy lets `kalla-clamav` reach public
addresses on ports 80 and 443. To go through a proxy, an overlay of your own would have to add both freshclam's proxy
settings and an egress rule for the proxy ([Kubernetes](kubernetes.md#network-policies)).

## Renderer

`kalla-renderer` renders the pages of sources whose fetch mode is `browser`, for sites that build their content with
JavaScript. It is Chromium behind Playwright's `launch-server` (`images/renderer/`), driven by the worker over a
WebSocket on port 3000. It sits only on the internal `kalla-render` network, so the scripts of the pages it runs reach
nothing but the worker, which fetches every request itself through the crawler's egress guard (the check that keeps
the crawler away from private and internal addresses).

The worker finds the renderer through its secret file `Render__Endpoint` (`ws://kalla-renderer:3000/<secret path>`).
Without that file, `browser` sources wait with `render.not_configured`. `kalla-bootstrap` writes it only while
`render` is in `COMPOSE_PROFILES` and removes it otherwise, so the profile and the endpoint always go together. The
renderer is **off unless you ask for it**.

**Compose:**

1. Re-run `init-deployment.sh --profiles` with the new list, with or without `render`, for example
   `./deploy/init-deployment.sh --profiles clamav,render`.
2. Run `docker compose --env-file /etc/kalla/.env up -d --wait`. It recreates the worker with the new endpoint.
3. When turning it off, stop the renderer: `docker compose --env-file /etc/kalla/.env rm -sf kalla-renderer`.

**The sandbox.** Chromium runs its own sandbox, which needs unprivileged user namespaces. With `--hardened`
(`compose.hardened.yaml`) the renderer gets a seccomp profile of its own (`images/renderer/seccomp.json`: Docker's
default with `clone`, `unshare` and `chroot` allowed), so the sandbox can create them. Without that overlay it runs
without Docker's seccomp filter, as in the Portainer stack, and Chromium's own sandbox stays on. One browser serves
every render; `launch-server` exits when Chromium does, and Docker restarts it.

**Rotating the secret path:** delete `.render-ws-path` in the `kalla-secrets` volume
(`docker run --rm -v kalla_kalla-secrets:/s alpine rm /s/.render-ws-path`), run
`docker compose --env-file /etc/kalla/.env up -d`, then
`docker compose --env-file /etc/kalla/.env restart kalla-renderer kalla-worker`.

**Portainer:** add `render` to `COMPOSE_PROFILES` and update the stack. Portainer cannot load the seccomp profile from a
file, so the renderer runs without Docker's seccomp filter. **Kubernetes:** the component `components/renderer`, with
the seccomp profile copied to the nodes and `create-secrets.sh --renderer` ([Kubernetes](kubernetes.md#renderer)).

**Check it worked:** `docker compose --env-file /etc/kalla/.env ps kalla-renderer` shows it healthy, and a `browser`
source no longer waits with `render.not_configured`.

**When something fails:** Chromium refuses to start ("No usable sandbox") and the renderer restarts in a loop, which
`docker compose --env-file /etc/kalla/.env logs kalla-renderer` shows. With `--hardened`, check that
`images/renderer/seccomp.json` is next to `deploy/`. On Ubuntu 23.10 and later, AppArmor may restrict unprivileged user
namespaces (`sysctl kernel.apparmor_restrict_unprivileged_userns`). Do not turn the sandbox off: agree a fix with IT,
an AppArmor profile for the renderer or the sysctl.

## Rerank

Rerank is optional: while the platform has no model for an assistant's reranker, chat, the assistant test panel and
`/v1/retrieve` make no rerank call and degrade nothing. Two rerankers exist, each with its own platform model, a
run-time setting a platform admin chooses in the admin UI (`PUT /api/settings/retrieval`), and its own time limit, a
deployment knob. The time limit includes reading the text; past it the order from the search stands and the answer
notes `rerank_unavailable`.

| Reranker | Model (`Settings.Retrieval.*`) | Time limit (`Retrieval:*`, environment `Retrieval__*`) |
|---|---|---|
| Chat-model reranker (a chat call that scores the passages) | `rerankModel`: a chat model of the model list | `RerankTimeout`, default 3 s |
| Gateway reranker (`POST /v1/rerank`, Cohere-compatible) | `gatewayRerankModel`: a model of kind `rerank` in the model list (for example `Cohere-rerank-v5-fast` at `Eu`) | `GatewayRerankTimeout`, default 1.5 s |

The model is the same setting on every target. Neither the Compose file nor the Portainer stack sets the time limits,
so the defaults apply; on Kubernetes they can be set as ConfigMap literals in the overlay. A gateway rerank model is
billed per input token: its row in the model list has an input price and no output price.

## Embedding request size

Nothing to switch on: this section says what the worker sends, for a gateway admin who sets the embedding model's
limits. The worker sends at most 64 chunks per embedding request, with no cap on the request's total tokens. From
gateway v0.9.0 the gateway checks each input of an embedding request against the model's context window (its longest
input, estimated at about 4 bytes per token), so the embedding deployment may have a `ContextWindow`. A chunk holds at
most about 920 tokens (a template's `chunkTokens` of at most 800, plus the merged tail), far below the embedding
profile's `MaxInputTokens`. A refused input fails the document with `embed.input_rejected`, and is a bug to report.

## Telemetry

The services export OpenTelemetry (logs, metrics and traces) only when a collector's endpoint is set. Health-check
requests are not traced, and query strings are removed from HTTP spans. Traces are sampled: a tenth of the requests that
start at a service (`KALLA_OTEL_TRACES_SAMPLER`, default `parentbased_traceidratio`, and `KALLA_OTEL_TRACES_SAMPLER_ARG`,
default `0.1`; `always_on` records every request). A request that arrives with a sampled parent is always recorded.
Logs and metrics are not sampled. The rate is Källa's own: the gateway's `FORS_OTEL_TRACES_SAMPLER*` set the
gateway's, and the gateway follows Källa's decision for the requests Källa sends it. Which metrics to alert on:
[runbook](runbook.md#alerting), *Alerting*.

**Compose:**

1. Run `./deploy/init-deployment.sh --set KALLA_OTEL_ENDPOINT=<collector>`.
2. Run `docker compose --env-file /etc/kalla/.env up -d`.
3. With `--hardened`, run `sudo systemctl start rag-firewall.service`: the firewall then allows the endpoint from the
   `llm`, `kalla-crawl` and `mcp-kommun-egress` networks, and `mcp-evenemang-egress` with its profile.

**Portainer:** the stack's variable `KALLA_OTEL_ENDPOINT`, or only the gateway's `FORS_OTEL_ENDPOINT` to send both
products to one collector (Källa's services use it while their own is unset); update the stack.
**Kubernetes:** the ConfigMap literal `OTEL_EXPORTER_OTLP_ENDPOINT` in the overlay (the example overlay has it commented
out), and an egress rule for the collector's port ([Kubernetes](kubernetes.md#network-policies)).

**Check it worked:** the collector receives logs, metrics and traces under the service names `kalla-api`,
`kalla-admin`, `kalla-worker` and, with the profiles `mcp` and `mcp-evenemang`, `kalla-mcp-kommun` and
`kalla-mcp-evenemang` (`OTEL_SERVICE_NAME`).

With the backup overlay, kalla-admin also sends the backup's age, the WAL archive's age and the age of the backup
status as metrics ([backup and restore](backup-and-restore.md#metrics-and-alerts)). An example pipeline for the
operational metrics and logs of both products is `deploy/otel/collector-kalla.example.yaml`.
Security events (logger category `Kalla.Security`,
[security events](security-events.md)) go to the SIEM through a collector: `deploy/otel/collector-siem.example.yaml`
keeps only that category and sends it as syslog (RFC 5424), with Splunk, Elastic and Sentinel alternatives, as the
gateway's does. One collector can serve both products.

## Open WebUI

Open WebUI is a chat for staff, in front of Källa's assistants. It is optional and off by default: an installation that
serves its API only to your own applications never needs it. On a Compose host it is the profile `openwebui`
(`kalla-openwebui` and its one-shot `kalla-openwebui-setup`), and it needs the 24 GB host profile
(`--host-memory 24`). Start it only once the data protection impact assessment (DPIA) has decided how Open WebUI's own
copies of the chats are pruned; until then they stay unpruned.

**Portainer:** [*Adding Open WebUI*](portainer.md#adding-open-webui) has the steps. **Kubernetes:** the manifests have
no Open WebUI.

**Compose:**

1. At the sign-in provider, create Open WebUI's client: `open-webui` on Keycloak (confidential, code flow, no PKCE),
   with the redirect URI `https://<owui host>/oauth/oidc/login/callback` ([sign-in](keycloak.md)).
2. Add the profile and its host name, keeping the profiles you have:

   ```bash
   ./deploy/init-deployment.sh --profiles clamav,openwebui --set KALLA_OPENWEBUI_HOST=chat.intern.example.se
   docker compose --env-file /etc/kalla/.env up -d --wait
   sudo systemctl start rag-firewall.service   # with --hardened: allow kalla-edge Open WebUI's provider now
   ```

   `KALLA_OPENWEBUI_HOST` defaults to `chat.<domain>` with `--domain`.
3. Set its sign-in in the setup wizard's Open WebUI step (*Open WebUI's sign-in settings*, below), or declare its
   client secret with `--set-file KALLA_OPENWEBUI_OIDC_CLIENT_SECRET=FILE`.
4. Route its host name through your reverse proxy, or the stack's own (the profile `proxy`), to the plain-HTTP port
   (the production setup's [*Reverse proxy and PKI*](production-setup.md#reverse-proxy-and-pki)).

**Check it worked:** `kalla-openwebui`'s log has *starting with OIDC sign-in from kalla-api's sign-in settings*, *Apps
and keys* in Källa's admin shows the *Open WebUI* app as managed by the deployment, and `kalla-openwebui-setup`'s log
says *minted* or *kept*.

**What it connects to.** Open WebUI has one connection, to `kalla-api` inside the stack, and signs in only through its
own OIDC client (`open-webui` on Keycloak; on Entra ID `kalla-open-webui`, with `KALLA_OPENWEBUI_OIDC_CLIENT_ID` and
`KALLA_OPENWEBUI_OIDC_PROVIDER_URL`). It listens on plain HTTP on `127.0.0.1:3000` (`KALLA_OPENWEBUI_BIND`,
`KALLA_OPENWEBUI_PORT`), so a TLS proxy in front terminates TLS. Its settings come from the Compose file on every
start; an admin's edit in Open WebUI lasts until the next restart. Its fixed input warning (`WEBUI_BANNERS`) still shows
a close button, and a closed banner returns on the next reload.

**What a chat may load and run.** The page loads nothing from other sites (`CONTENT_SECURITY_POLICY` in the Compose file),
so an image or a frame in an answer or a cited document stays empty. Open WebUI's preview of HTML code from an answer
does not open by itself, runs no script and loads nothing (`IFRAME_CSP`, `DEFAULT_INTERFACE_SETTINGS`), and the text
behind a citation is shown as plain text. People can change how the preview and the citation text behave for themselves
under *Settings → Interface*, and one who already had keeps that choice; the two policies apply all the same. Diagrams
(Mermaid, Vega) are still drawn, without loading anything. A logo or a font from another site, or an assistant's picture
given as an address, needs its site added to `CONTENT_SECURITY_POLICY` in the Compose file, again after each upgrade.

### Open WebUI's key for kalla-api

`kalla-bootstrap` generates Open WebUI's key for kalla-api once (`kalla-secrets/.openwebui-rag-api-key`, given to Open
WebUI as `openwebui/rag-api-key`, which its start wrapper passes on as `OPENAI_API_KEYS`), and `kalla-migrate` registers
it as the deployment's own Open WebUI client while the profile is on: there is nothing to create in the admin. Its JWT
secret, generated once, is shared with kalla-api's `OpenWebUi__JwtSecret`.

A new key: delete `.openwebui-rag-api-key` in `kalla-secrets`
(`docker run --rm -v kalla_kalla-secrets:/s alpine rm /s/.openwebui-rag-api-key`), run
`docker compose --env-file /etc/kalla/.env up -d --wait` and restart `kalla-api` and `kalla-openwebui`. `kalla-migrate`
revokes the old key.

### The feedback service account

kalla-api's feedback importer reads Open WebUI's feedback list, and deletes feedback past retention, with the API key
of an Open WebUI admin account that is never a person. Its email is `feedback-import@localhost` (`WEBUI_ADMIN_EMAIL`);
its password is generated once by `kalla-bootstrap` (`kalla-secrets/openwebui/admin-password`, which the start wrapper
passes on as `WEBUI_ADMIN_PASSWORD`). Open WebUI creates it as its first user, and so as its only admin, when it starts
on an empty store. Everyone who signs in through OIDC gets the role `user` (`DEFAULT_USER_ROLE`), so no person becomes
admin, and password sign-in is always off (`ENABLE_PASSWORD_AUTH`).

Nobody signs in as the account: the one-shot `kalla-openwebui-setup` mints its key when Open WebUI starts
(`deploy/openwebui/feedback-key-setup.py`). It runs Open WebUI's own image as Open WebUI's user, reads the account's id
from Open WebUI's store, signs a 5-minute session token with Open WebUI's `WEBUI_SECRET_KEY` and mints the key with
it. It checks that the key reads the feedback list (only `API_KEYS_ALLOWED_ENDPOINTS` is open to API keys) and writes
it to `kalla-secrets/openwebui-feedback/OpenWebUi__AdminApiKey`, which kalla-api reads without a restart.
`kalla-bootstrap` points kalla-api's importer at the stack's `kalla-openwebui` while the profile is on.

A key that still works is kept on the next `up`. A new key: delete that file
(`docker run --rm -v kalla_kalla-secrets:/s alpine rm /s/openwebui-feedback/OpenWebUi__AdminApiKey`) and run
`docker compose --env-file /etc/kalla/.env up -d` again.

**When something fails:** if the store had users before the account was created (a store Open WebUI used before), the
job stops because the account is not admin. Create it as an existing admin with `POST /api/v1/auths/add` (name, the
email above, the password from `kalla-secrets/openwebui/admin-password`, role `admin`), then run `up` again.

### Open WebUI's sign-in settings

Open WebUI's sign-in settings are not Open WebUI's own: kalla-api holds them. Open WebUI's start wrapper
(`deploy/openwebui/start-with-sign-in.py`, the container's entrypoint) asks kalla-api's internal route
`/internal/openwebui/sign-in` for them with Open WebUI's key; only the deployment's own Open WebUI client may. It waits
up to a minute for kalla-api at start, then starts Open WebUI with the provider URL, client id, client secret and
button label it answers, and asks again every minute. When an answer differs it stops Open WebUI and exits, and
`restart: unless-stopped` starts it with the new values; users then sign in again.

Each value comes from the deployment when set (the `KALLA_OPENWEBUI_OIDC_*` variables in `/etc/kalla/.env`; the client
secret reaches kalla-api and kalla-admin as secret files from `kalla-bootstrap`), else from kalla-admin's setup wizard,
else the default: client `open-webui`, kalla-admin's authority's discovery document, and the label *SSO*, which you
replace with your organisation's name: `KALLA_OPENWEBUI_OIDC_PROVIDER_NAME`, or a setting in Källa's admin (*Settings*,
`PUT /api/settings/openwebui`) unless the deployment sets it.

**When something fails:** with no provider at all, or a stored secret kalla-api can't read, the wrapper starts Open
WebUI without OIDC sign-in, so nobody can sign in, and its log says so. With `--hardened`, a provider the wizard sets on
another host than the authority needs `--allow kalla-edge=HOST` for the host firewall, in a drop-in for
`rag-firewall.service` ([network and ports](network-and-ports.md#34-operating-the-host-firewall)).
