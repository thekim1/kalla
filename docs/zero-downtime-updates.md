# Updates without downtime

How to run two instances of `kalla-api` and `kalla-admin` behind a reverse proxy and update them one at a time, so that
chat, API clients and the admin UI keep working through an update.

**For:** the operator of a Compose host whose clients must not see an update, and the team that runs its reverse proxy
or load balancer.
**Before you start:** a host installed as in the [production setup](production-setup.md), and a reverse proxy or load
balancer of your own that can list two addresses per service. `dc` below stands for
`docker compose --env-file /etc/kalla/.env`, run from the directory that holds `deploy/`.

By default Källa runs one instance of each service, and an update stops `kalla-api` and `kalla-admin`, migrates the
database and starts the new version: a minute or two in which Open WebUI, API clients and the admin UI get errors. If
they must keep working through an update, run two instances of `kalla-api` and `kalla-admin` behind the reverse proxy
and replace them one at a time. It is opt-in, as in the gateway (whose
[guide](https://github.com/thekim1/fors/blob/main/docs/zero-downtime-updates.md) this follows): nothing changes
for an installation that does not ask for it.

| You deploy with | Single instance (default) | Without downtime |
|---|---|---|
| Docker Compose (`compose.rag.yaml`) | `dc up -d --wait` ([upgrade guide](upgrade-guide.md)) | `init-deployment.sh --rolling` and `rolling-update.sh` (below) |
| Portainer (`deploy/portainer/compose.portainer.yaml`) | Update the stack | Not supported: Portainer recreates every container at once |
| Kubernetes | – | Built in: see [Kubernetes](kubernetes.md) |

## How it works

All shared state lives in Postgres: the key ring that protects admin sign-ins (Data Protection keys), configuration,
job leases, the background syncs' advisory locks and the retention steps' locks. Any instance can therefore serve any
request, and a user signed in to the admin UI stays signed in when the next request reaches the other instance. Two
things are per instance: the request rate limiters (each slot counts its own, so a client may briefly get up to twice
its limit) and the gateway model sync's run history on the admin's *Models* page.

When an instance is told to stop, it:

1. **Stops being ready.** `/health/ready` answers 503 at once, so a load balancer that polls it stops sending new
   requests. `/health/live` stays 200.
2. **Keeps answering for the drain time** (`Shutdown__DrainSeconds`), each response with `Connection: close`, so the
   proxy closes its pooled connection after the current request instead of sending the next one on a connection that
   is about to close (a POST, such as every chat completion, would not be retried and the client would get a 502).
3. **Closes its listener.** The proxy sends new requests to the other instance; the few connections the operating system
   had accepted but the instance never read are reset, and the proxy retries them (nginx settings below).
4. **Finishes the requests it has** within the shutdown timeout (`DOTNET_SHUTDOWNTIMEOUTSECONDS`), including long
   streamed answers, then exits.

The database is migrated before the first new instance starts, so until the last old instance stops the old version
runs against the new schema. That works only when the release's migration is backward compatible.
**Until the first production deployment, a release may not be:** the [upgrade guide](upgrade-guide.md) marks every
release **Rolling update: yes** or **no**, and a "no" release is updated as for a single instance
(`dc up -d --wait`), after stopping the services its section names (*What is still interrupted*, below).

The worker, parser, ClamAV and the renderer keep one instance. The worker is stopped before its replacement starts: two
would exceed its database role's connection limit, and its job leases make the pause harmless (jobs wait, nothing is
lost). Ingestion pauses for that minute; questions and the admin UI do not. The hosted MCP servers (`kalla-mcp-kommun`,
`kalla-mcp-evenemang`) and Open WebUI keep one instance too, so each is down for the moment it restarts.

## Docker Compose

The overlay `deploy/compose.rolling.yaml` adds `kalla-api-b` and `kalla-admin-b` with the same image and settings, on
the next host ports up (8544 and 9544 by default). A reverse proxy of your own lists both ports of each service:
something has to choose the instance, so clients that reach kalla-api without the proxy cannot use this. The stack's own
TLS proxy (the profile `proxy`) knows one slot of each, so it cannot be used for this. The database roles' connection
limits already have room for both slots (`kalla_api` 26 for 2 × 12, `kalla_admin` 12 for 2 × 5). The two slots add
1.5 GB to the memory limits: on the 16 GB host profile check the headroom (production setup, *Sizing*).

### Set it up

1. **Add the second slots.** On a new installation, give the setup `--rolling`:

   ```bash
   # COMPOSE_FILE then lists compose.rolling.yaml
   ./deploy/init-deployment.sh ... --rolling --proxy-address <your proxy's IPv4 address>
   ```

   On an existing installation, re-run `init-deployment.sh` with only `--rolling`: it keeps every other line of
   `/etc/kalla/.env`, and the certificates and secrets are in the volumes. `--proxy-address` matters only with
   `--hardened`, where the host firewall admits only that address to the published ports; without it the ports are
   open to whoever reaches the host (they bind `0.0.0.0` unless `KALLA_API_BIND` and `KALLA_ADMIN_BIND` say otherwise).
2. **Open the firewall to the proxy.** On a new installation, run `sudo deploy/host/install.sh` (with `--hardened`
   the firewall then also admits the proxy to 8544 and 9544). On an existing one where the firewall is installed,
   restart it: `sudo systemctl restart rag-firewall`.
3. **Start the slots:** `dc up -d --wait`. `dc ps` then lists `kalla-api-b` and `kalla-admin-b` beside `kalla-api`
   and `kalla-admin`.
4. **Add both slots of each service to your proxy**, as below for nginx, Nginx Proxy Manager or a load balancer with
   health monitors.

**nginx** (`deploy/proxy/nginx.conf.example`: fill in its placeholders and enable the lines marked `#rolling`):

```nginx
upstream kalla_api {
    server docker-host:8543;
    server docker-host:8544;
    keepalive 32;
}
upstream kalla_admin {
    server docker-host:9543;
    server docker-host:9544;
}
```

and in the kalla-api and admin `location`s:

```nginx
proxy_next_upstream error timeout non_idempotent;
proxy_next_upstream_timeout 10s;
proxy_next_upstream_tries 2;
proxy_connect_timeout 5s;
```

`proxy_next_upstream` sends a failed connection to the other slot, `non_idempotent` lets nginx retry a POST too. A retry
happens only when the connection failed before any response, and only within 10 seconds, so a request that ran long
and then failed is never repeated. The upload location (`PUT /api/upload-batches/...`) is not retried: its body is not
buffered, so a failed upload is retried by the admin UI.

**Nginx Proxy Manager:** a proxy host has one upstream. Put the `upstream` blocks in a custom configuration
(`/data/nginx/custom/http_top.conf`) and point the proxy host's *Advanced* tab at them
(`proxy_pass https://kalla_api;`).

**F5, HAProxy or another load balancer with health monitors:** add both ports to the pool and monitor
`GET /health/ready` over HTTPS (expect 200). Let it resend a request when the connection fails before a response (F5:
*Reselect Tries*; HAProxy: `retry-on conn-failure empty-response` with `option redispatch`). Set the drain time above
the monitor interval times the failures before a member is marked down, for example `KALLA_DRAIN_SECONDS=15` with a
5-second interval and 2 failures.

### Update

Only for a release whose section in the [upgrade guide](upgrade-guide.md) says **Rolling update: yes**; for a "no"
release, see *What is still interrupted*, below.

1. **Prepare as for every upgrade:** the upgrade guide's
   [Upgrade procedure (Compose host)](upgrade-guide.md#upgrade-procedure-compose-host), steps 1 to 6: the doctor, the
   release's section, the announcement, the backup and the escrow check, the new `deploy/` with `init-deployment.sh`,
   your image pins and `host/install.sh` again, and the superuser statements the release lists. A new
   `KALLA_POSTGRES_IMAGE` is the exception: the script replaces kalla-postgres (this page's step 2).
2. **Replace the slots one at a time**, instead of the procedure's step 7:

   ```bash
   ./deploy/rolling-update.sh            # --pull to pull the images first
   ```

   It checks that all four slots are healthy, runs `kalla-bootstrap` and `kalla-migrate`, then replaces `kalla-api`,
   `kalla-api-b`, `kalla-admin` and `kalla-admin-b` one after the other. It waits until each new slot is healthy, plus
   `KALLA_ROLLING_SETTLE_SECONDS` (15) so the proxy takes it back into rotation, before stopping the next, and refuses
   to stop a slot while its partner is unhealthy. Then it updates the worker (stop, then start), the parser, ClamAV and
   the renderer (the last two where their profiles are on), and last, one at a time, `kalla-mcp-kommun`,
   `kalla-mcp-evenemang` and `kalla-openwebui` where the profiles `mcp`, `mcp-evenemang` and `openwebui` are on: one
   instance each, so the tools of that MCP server, or the chat in Open WebUI, are unavailable while it restarts. After
   Open WebUI it runs the one-shot `kalla-openwebui-setup`, which keeps the feedback import's key, or mints a new one
   when the old one no longer works; if it fails, the script ends with an error after its last lines. Each service is
   replaced only if it changed: one whose image and settings did not change is left alone; `--force` recreates it
   anyway, for example after `kalla-bootstrap` has re-issued its certificate. The script's last lines name every service
   and say whether it was replaced, left as it was, or left for you.

   A new `KALLA_POSTGRES_IMAGE` restarts the database, which is never rolling: the script stops with an error unless
   you pass `--with-postgres`, which replaces `kalla-postgres` (a short outage of every service; announce it), runs
   `ALTER EXTENSION vector UPDATE` and then continues as above. The release notes say which you have: *Database image:
   new*, or *unchanged from* an earlier release, which names that release's image, so `kalla-postgres` keeps running and
   no `--with-postgres` is needed. A release names a new database image only when something it is built from changed.
3. **Only if the profile `proxy` is on: move the stack's TLS proxy yourself.** The script never replaces
   `kalla-proxy`: it knows one slot of each, so it is not the proxy in front of a two-slot host, and replacing it
   interrupts everything behind it for a moment. Where it runs anyway, the script's last lines say it is still on the
   old image and give the command, when you choose to run it:

   ```bash
   dc up -d --no-deps --wait kalla-proxy
   ```
4. **Finish as the procedure does**, its steps 8 to 10: verify, run the doctor again and record the release.

### Settings

In `/etc/kalla/.env`, read by `compose.rolling.yaml`:

| Variable | Default | Meaning |
|---|---|---|
| `KALLA_API_B_PORT`, `KALLA_ADMIN_B_PORT` | 8544, 9544 | Host ports of the second slots (bound to `KALLA_API_BIND` / `KALLA_ADMIN_BIND`) |
| `KALLA_DRAIN_SECONDS` | 5 | Seconds a stopping slot keeps answering with `Connection: close` (`Shutdown__DrainSeconds`) |
| `KALLA_SHUTDOWN_TIMEOUT_SECONDS` | 300 | Longest time a stopping kalla-api finishes its requests, drain included (kalla-admin: 60) |
| `KALLA_ROLLING_SETTLE_SECONDS` | 15 | Pause after each slot is healthy (environment variable for `rolling-update.sh`) |

`Shutdown__DrainSeconds` (0–300, default 0) is a setting of every service, so it also works outside these files.

## What is still interrupted

- **Ingestion** pauses while the worker restarts (about a minute); queued and running jobs resume.
- **The hosted MCP server and Open WebUI** (profiles `mcp` and `openwebui`) are down while each restarts, one after the
  other at the end of the update: one instance each.
- **Requests longer than the shutdown timeout** (300 s for kalla-api) are cut off. Raise
  `KALLA_SHUTDOWN_TIMEOUT_SECONDS` (and `stop_grace_period` in `compose.rolling.yaml`) if you have longer ones.
- **Postgres** is a single instance: a new image is a short outage (`--with-postgres`). Only a release whose notes say
  *Database image: new* has one.
- **Releases whose section in the [upgrade guide](upgrade-guide.md) says *Rolling update: no*** can't be rolled: with
  two slots, stop the services that section names before its migration. (On one slot `kalla-migrate` does that itself
  from 0.8.0.)
- **The single-instance installation's first rolling update** stops instances that had no drain configured; a few POSTs
  can fail at that moment, later updates do not have this.

## Tested

`deploy/tests/compose-rolling-e2e.sh` builds none of the services: it runs against images you have (`compose.rag.yaml`'s
pinned images, or others through `KALLA_API_IMAGE`, `KALLA_ADMIN_IMAGE`, `KALLA_MIGRATIONS_IMAGE`,
`KALLA_POSTGRES_IMAGE` and `KALLA_MCP_EVENEMANG_IMAGE`, such as `kalla/*:latest` built locally). It starts
`compose.rag.yaml` + `compose.rolling.yaml` with the `.env` that `init-deployment.sh --rolling` writes, with the
profiles `mcp`, `mcp-evenemang` (on a network without a way out, so it fetches no page), `openwebui` and `proxy`, puts
nginx with `deploy/proxy/nginx.conf.example` (both slots of each service) in front, pins new images (the ones it started
with, a label added) and runs `rolling-update.sh` while clients send POST and GET requests to kalla-api and load the
admin UI. It fails on a single lost request, on a slot, `kalla-mcp-kommun`, `kalla-mcp-evenemang` or `kalla-openwebui`
not on its new image afterwards, and on `kalla-proxy` replaced or not named with the command in the script's last lines.
Its nginx runs on the stack's `kalla-edge` network and reaches the slots by name: Docker Desktop's port forwarder
accepts connections to a restarting container's published port and then resets them, which a Linux host does not do.

| Run (2026-11-10, Docker Desktop on WSL 2, images built from `main`) | Requests during the update | Lost |
|---|---|---|
| nginx in front, all four slots replaced | 98 127 POST, 289 179 GET, 209 721 admin UI | 0 |

| Run (2026-12-14, Docker Desktop on WSL 2, the 0.14.1 images, a label added for the new ones) | Requests during the update | Lost |
|---|---|---|
| nginx in front, all four slots, `kalla-mcp-kommun` and `kalla-openwebui` replaced, `kalla-openwebui-setup` run, `kalla-proxy` left | 158 217 POST, 422 229 GET, 312 678 admin UI | 0 |
