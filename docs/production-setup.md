# Production setup

The reference for installing Källa on one Linux host with Docker Compose: prerequisites, sizing, every option of the
install, the gateway's credential keys, the backup target, internal TLS and the reverse proxy.

**For:** the operator who installs and runs a Compose host.
**Before you start:** a gateway (Fors) that Källa's services can reach, a sign-in provider ([sign-in](keycloak.md)),
and root on the host. A first install next to a gateway on the same host takes the shorter
[quick start](compose-quick-start.md); this page is the reference behind it. A host without shell access uses
[Portainer](portainer.md), a cluster [Kubernetes](kubernetes.md).

Källa runs as the Compose project `kalla` from `deploy/compose.rag.yaml`: six long-running containers (`kalla-postgres`,
with pgBackRest inside when backups are on, `kalla-api`, `kalla-admin`, `kalla-worker`, `kalla-parser` and, with the
profile `clamav`, the default, `kalla-clamav`), the [optional components](optional-components.md) and the hosted MCP
server (*Tools*, below), each with its profile, and the one-shots `kalla-bootstrap`, `kalla-roles` (renames database
roles from before the rename to Källa, a no-op after that) and `kalla-migrate`. `kalla-bootstrap` creates the
certificates and secrets in the volumes `kalla-certs` and `kalla-secrets` and copies the static configuration into
`kalla-config`. The same Compose file is Källa's part of the Portainer stack.

`init-deployment.sh` writes the deployment's env file, `/etc/kalla/.env`, whose `COMPOSE_FILE` lists `compose.rag.yaml`
and the overlays your options need, so every command below is `docker compose --env-file /etc/kalla/.env ...` without
`-f`. Run the commands from the directory that holds `deploy/`. Day-to-day operation (backups, restore, key escrow, the
firewall, troubleshooting) is in the [runbook](runbook.md), upgrades in the [upgrade guide](upgrade-guide.md), and the
ports, firewall and proxy rules per setup in [network and ports](network-and-ports.md).

## Host prerequisites

- **Linux with systemd**, Docker 28+ and Compose v2.33.1+ (the Compose files use `gw_priority`, the overlays
  `!override`), and root for the host units.
- **With `--hardened`** (`compose.hardened.yaml` and the host units of `deploy/host/`), three more:
  - **cgroup v2 and Docker's systemd cgroup driver.** The ingestion containers run below `rag-ingestion.slice`
    (`cgroup_parent`), which caps the whole zone; with the `cgroupfs` driver the slice caps nothing. `docker info` must
    show `Cgroup Driver: systemd` and `Cgroup Version: 2`.
  - **`172.30.0.0/16` stays out of Docker's `default-address-pools`.** The Compose networks then use fixed subnets there
    (`kalla-edge` 172.30.1.0/24 to `kalla-mirror` 172.30.7.0/24, `mcp-kommun-egress` 172.30.8.0/24, `backup`
    172.30.16.0/24, `kalla-render` 172.30.18.0/24), so the host firewall can give each its own egress rule. If Docker
    hands out a pool from that range to another network first, `up` fails. `deploy/host/docker-user-firewall.sh
    --print-subnets` lists them.
  - **Docker's iptables integration** (the default), so the `DOCKER-USER` chain exists; not the nftables firewall
    backend. The firewall is IPv4 only (the networks have no IPv6).

  Without `--hardened` there is no slice, no fixed subnet and no host firewall: the networks take subnets Docker
  chooses.
- **Unprivileged user namespaces** for the renderer's Chromium sandbox (`kalla-renderer`, with the profile `render`).
  On Ubuntu 23.10 and later AppArmor may restrict them (`sysctl kernel.apparmor_restrict_unprivileged_userns`): check
  that the renderer becomes healthy after the first `up` ([optional components](optional-components.md#renderer)).
- **An encrypted disk** for the Docker volumes (`kalla-postgres-data`, `kalla-blobs`, `kalla-clamav-db`, `kalla-certs`,
  `kalla-secrets`, `kalla-config`) and `/etc/kalla/.env`, which holds the keys and secrets you give
  `init-deployment.sh`. To keep the database and the blobs on a disk of their own instead of under `/var/lib/docker`,
  give `init-deployment.sh --data-root /srv/kalla` (as root, on a new deployment): `compose.host-paths.yaml` then binds
  `kalla-postgres-data`, `kalla-blobs` and, with `--backup-target local`, the two backup volumes to `postgres/`,
  `blobs/`, `pgbackrest/` and `upload-copy/` under it, created with their owners. The directory must be new, empty or
  Källa's (it gets a `.kalla-data-root` file); the volumes keep their names, so every script finds them.
- **The backup target**, agreed with IT: a share mounted on the host, or an S3-compatible store (below).
- **Escrow media** for the long-lived keys (runbook, *Key escrow*).

`/etc/docker/daemon.json` for the two Docker settings `--hardened` needs, then `sudo systemctl restart docker`:

```json
{
  "exec-opts": ["native.cgroupdriver=systemd"],
  "default-address-pools": [{ "base": "10.210.0.0/16", "size": 24 }]
}
```

The pool is an example: pick a range IT confirms is unused on your network, and never one inside `172.30.0.0/16`.

## Sizing

The reference host has 8 vCPU and 16 GB or 24 GB of memory. `init-deployment.sh --host-memory` picks the profile; 16
is the default.

| Container | Zone | CPUs | Memory reserved | Limit, 16 GB host | Limit, 24 GB host |
|---|---|---|---|---|---|
| `kalla-postgres` | data | 3.0 | 2g | 3g (`shared_buffers` 768MB) | 5g (`shared_buffers` 1536MB) |
| `kalla-api` | data | 2.0 | 384m | 1g | 1.5g |
| `kalla-admin` | control | 1.0 | 256m | 512m | 768m |
| `kalla-roles` (one-shot) | – | 0.5 | – | 128m | 128m |
| `kalla-migrate` (one-shot) | – | 1.0 | – | 512m | 512m |
| `kalla-worker` | ingestion | 1.5 | 512m | 1.5g | 2g |
| `kalla-parser` | ingestion | 4.0 | 2g | 3.5g (1 slot × 4 threads) | 6g (2 slots × 2 threads) |
| `kalla-clamav` | ingestion | 1.0 | 1.2g | 1.5g | 3g |
| `kalla-renderer` | ingestion | 2.0 | 256m | 2g | 2g |
| `rag-ingestion.slice` (zone cap) | ingestion | `CPUQuota=500%` | – | `MemoryMax=7G` | `MemoryMax=11G` |
| `kalla-openwebui` (optional, profile `openwebui`) | – | 1.0 | 512m | not on a 16 GB host | 1.5g |
| `kalla-proxy` (optional, profile `proxy`) | – | 0.5 | – | 128m | 128m |
| `kalla-mcp-kommun` (optional, profile `mcp`) | tools-hosted | 0.5 | – | 384m | 384m |

Until the first production deployment the base Compose file caps every container at 2 CPUs or less:
`kalla-postgres` at 2.0 and `kalla-parser` at 2.0 with 1 slot × 2 threads. Only `--host-memory 24`
(`compose.host-24g.yaml`) restores the CPUs of the table; the CPU sizing is set again with a performance test before
production.

The limits add up to about 12 GB on a 16 GB host and 18.75 GB on a 24 GB host (20.25 GB with Open WebUI;
`kalla-proxy` and `kalla-mcp-kommun` add 128 MB and 384 MB where their profiles are on). The OS and Docker keep about
2 GB, and the limits are not all reached at once. With `--hardened`, under CPU contention the data plane (weight 1024)
gets about four times the CPU of each ingestion container, and the slice holds the ingestion zone at five cores. On a
24 GB host ClamAV keeps its old engine during a signature reload (`ConcurrentDatabaseReload yes`) and test-loads updates
(`TestDatabases yes`); on a 16 GB host it has no room for that.

Without ClamAV (without the profile `clamav`, [optional components](optional-components.md#malware-scan)) the limits
add up to 1.5 GB less on a 16 GB host and 3 GB less on a 24 GB host, with 1.2 GB less reserved and one CPU fewer in the
ingestion zone; the slice's cap stays as it is. A performance test confirms or corrects these numbers before
production. On-prem model capacity is the gateway's.

### Hardware

An estimate for Källa alone, without the language models, Keycloak and Open WebUI, from a local resource test with a
small corpus (2026-11-08):

| | vCPU | Memory | Disk (SSD) |
|---|---|---|---|
| **Realistic minimum** | 4 | 16 GB | 100 GB |
| **Floor** (runs, without headroom) | 4 | 8 GB | 50 GB |

At the floor, the peak working set is about 5.5–5.7 GB plus the OS, and the Compose memory reservations alone add up to
about 6.6 GB. The reference host's 8 vCPU mostly buy a faster first bulk load of PDFs: the parser takes about 0.75 s
per PDF page on 2 cores, and about 1.1 s per scanned page with OCR. Retrieval costs about 8 ms of CPU per query, and the
database grows by about 9 KB per chunk. A performance test before production sets the final numbers.

## Install

### 1. Files and images

**From a release (`v0.1.0` on):** download `kalla-X.Y.Z.tar.gz` and `SHA256SUMS` from the GitHub release, check and
unpack it. Its Compose files already pin every image by digest (`ghcr.io/<owner>/kalla/<service>`), so `/etc/kalla/.env`
needs no image variables:

```bash
sha256sum -c --ignore-missing SHA256SUMS
tar -xzf kalla-X.Y.Z.tar.gz && cd kalla-X.Y.Z
```

The release also carries an SPDX SBOM per image (a list of what each image holds). The bundle holds `deploy/` (with
the bootstrap and the gateway manifest in `deploy/portainer/`), the operator pages in `docs/`, and the files the
overlays name relative to `deploy/`: the renderer's seccomp profile `images/renderer/seccomp.json` and the ClamAV
configuration `images/clamav/clamd.conf` and `freshclam.conf`.

**From a clone (between releases, or to build the images yourself):** check out the commit and build the images on the
host. The admin UI is built first and the handbook's bundle written, and both are published into the admin image with
`-p:PublishAdminUi=true`, as `release.yml` does (the publish stops with a message when either is missing):

```bash
docker build -f images/postgres/Dockerfile -t kalla/postgres:latest .
docker build -t kalla/clamav:latest images/clamav
docker build -t kalla/renderer:latest images/renderer
docker build -t kalla/parser:latest src/parser
(cd src/admin-ui && npm ci && npm run build)
python3 -I scripts/handbook/generate.py --bundle src/Kalla.AdminApi/obj/handbook --version "$(git describe --tags --always)"
for p in Api Worker MigrationService Mcp.Kommun; do dotnet publish src/Kalla.$p -c Release -t:PublishContainer; done
dotnet publish src/Kalla.AdminApi -c Release -t:PublishContainer -p:PublishAdminUi=true
```

The image defaults in `deploy/compose.rag.yaml` are the released pins, so images built on the host or elsewhere are set
in `/etc/kalla/.env` with `init-deployment.sh --set`: `--set KALLA_API_IMAGE=kalla/api:latest` for a local build, or by
digest for one pushed to a registry, `--set KALLA_API_IMAGE=ghcr.io/<owner>/kalla/api@sha256:...`. The variables are
`KALLA_POSTGRES_IMAGE`, `KALLA_MIGRATIONS_IMAGE`, `KALLA_API_IMAGE`, `KALLA_ADMIN_IMAGE`, `KALLA_WORKER_IMAGE`,
`KALLA_PARSER_IMAGE`, `KALLA_CLAMAV_IMAGE`, `KALLA_RENDERER_IMAGE` and, for the profiles `mcp`, `openwebui` and `proxy`,
`KALLA_MCP_KOMMUN_IMAGE`, `OPENWEBUI_IMAGE` and `KALLA_PROXY_IMAGE`.

### 2. `init-deployment.sh`

```bash
./deploy/init-deployment.sh --api-host kalla-api.intern.umea.se --admin-host rag-admin.intern.umea.se \
  --gateway-url https://llm.intern.umea.se --set KALLA_TRUST_DIR=/etc/kalla/trust \
  --gateway-credential-key-file api=kalla-api.key --gateway-credential-key-file admin=kalla-admin.key \
  --gateway-credential-key-file worker=kalla-worker.key \
  --set KALLA_CRAWL_ALLOW=10.20.0.0/16 \
  --backup-target /mnt/backup/kalla --host-memory 24 --freshclam-proxy proxy.intern.umea.se:8080 \
  --hardened --oidc-authority https://<keycloak host>/realms/fors --proxy-address <the proxy's addresses> --yes
```

Without `--yes` it asks for what is missing: the domain (or `--api-host`), the gateway's address and, with
`--hardened`, the sign-in provider's address. It writes only `/etc/kalla/.env` (mode 600): the variables of
`compose.rag.yaml`, which are the Portainer stack's (`deploy/portainer/stack.env.example` lists them), and
`COMPOSE_FILE` with `compose.rag.yaml` and the overlays. A key or secret you give it (a credential
key, the S3 credentials, a file passed with `--set-file`) is kept there as a variable, as the Portainer stack keeps it
in its variables. It generates no certificate and no secret, and asks for no sign-in value unless `--hardened`.

**`kalla-bootstrap`** (`deploy/portainer/bootstrap.sh`, the same script the Portainer stack runs and Kubernetes'
`create-secrets.sh` runs locally) does that at every `up`, before the other services start. It creates what is missing
in `kalla-certs` and `kalla-secrets`:

- an internal CA and certificates for kalla-postgres, kalla-worker, kalla-parser and the two public listeners, and the
  Data Protection certificate;
- the database passwords and connection strings;
- the key pepper (`.pepper`) and the api's download-grant, cache-key and conversation-id keys;
- the admin's setup secret (`admin/Setup__Secret`, the key of the setup wizard's code; it needs no backup, a new one
  only changes future codes);
- the Open WebUI JWT secret, Open WebUI's session key, its key for kalla-api and the feedback service account's
  password;
- the worker's crawl key pepper (`worker/Security__CrawlKeyPepper`, the HMAC key of the host hash in security event
  5101);
- the renderer's secret WebSocket path (`.render-ws-path`, written for the renderer as `renderer/ws-path` and, with the
  profile `render`, for the worker as `worker/Render__Endpoint`);
- the blob master key `keys/rag-blob-internal` (a file: the only key provider until the key service is decided);
- with a backup target, the pgBackRest passphrase `pgbackrest/cipher-pass` and `pgbackrest/repo.conf`.

It copies the static configuration (Postgres's `postgresql.conf` and `pg_hba.conf`, the database roles, the ClamAV
configuration, the TLS proxy's `nginx.conf`) into `kalla-config`, and gives each service's files to its user (uid 999,
1654, 10001, 10002 and 1000), so nothing needs a `chown`. Secrets and certificates reach every service as read-only
files from those volumes, never as environment variables; Open WebUI and the renderer take theirs only from their
environment, so their entrypoints read the files and pass them on. The end of its log
(`docker compose --env-file /etc/kalla/.env logs kalla-bootstrap`) lists what is still missing and points at the setup
wizard.

Both are safe to re-run. `kalla-bootstrap` never overwrites an existing secret, key or Data Protection certificate (a
new one would break existing data or backups); the connection strings and the files that follow a variable (the
credential keys, a declared client secret) are written again at every start. A re-run of `init-deployment.sh` changes
what its options name and keeps every other variable in `/etc/kalla/.env` (an empty one, and comments, are dropped), so
`KALLA_SETUP_REOPEN` and anything you added stays.

| Option | Default | Effect |
|---|---|---|
| `--domain DOMAIN` | – | `FORS_DOMAIN`: kalla-api, kalla-admin and Open WebUI are `rag.DOMAIN`, `rag-admin.DOMAIN` and `chat.DOMAIN` |
| `--api-host HOST`, `--admin-host HOST` | under `--domain`; without it the admin shares kalla-api's name | `KALLA_API_HOST`, `KALLA_ADMIN_HOST`: a name of its own instead; in the listener certificates and kalla-api's public URL `https://<api host>` |
| `--gateway-url URL` | asked for (required) | Fors (HTTPS): `KALLA_GATEWAY_URL` |
| `--gateway-ca-file FILE` | – | The gateway's CA certificate, which the services then trust (a gateway on this host: `<gateway>/deploy/certs/ca.pem`). The script copies it to `gateway-ca/ca.pem` in the state directory (`/etc/kalla/gateway-ca/ca.pem`) and sets `KALLA_GATEWAY_CA_DIR` to that directory; only the certificate is copied, since the gateway's directory also holds its private keys. Give it again when the gateway gets a new CA. Not needed for a gateway with a public certificate |
| `--gateway-secrets-dir DIR` | – | `KALLA_GATEWAY_SECRETS_DIR`: the three keys from a gateway on this host, the directory its migration writes a manifest's keys to (`<gateway>/deploy/integration-secrets`, holding `Kalla/rag-api`, `rag-admin` and `rag-worker`; *Gateway credential keys*, below). `kalla-bootstrap` copies them at every start, and its checklist names a key that is missing |
| `--gateway-credential-key-file SERVICE=FILE` | – | `KALLA_<SERVICE>_GATEWAY_KEY`: `SERVICE`'s credential key of the gateway integration *Kalla* (`SERVICE` is `api`, `admin` or `worker`; repeat, one per service), issued by a gateway admin (*Gateway credential keys*, below). It wins over the key from `--gateway-secrets-dir`. A service without a key has its model calls refused |
| `--profiles LIST` | `clamav` | `COMPOSE_PROFILES`, comma-separated, replacing the current list: `clamav` (the malware scan), `render` (the renderer), `openwebui` (Open WebUI), all three in [optional components](optional-components.md), `proxy` (*Reverse proxy and PKI*) and `mcp` (*Tools: hosted MCP servers*, which needs `--oidc-authority`); `--profiles ''` runs none |
| `--backup-target DIR\|s3://ENDPOINT/BUCKET[/PATH]\|local` | – | `KALLA_BACKUP_TARGET`, with `compose.backup.yaml`: pgBackRest `repo1` and the upload copy (*Backup target*, below) |
| `--backup-s3-credentials-file FILE` | – | with an `s3://` target: access key and secret key on two lines |
| `--backup-s3-region R` | `us-east-1` | with an `s3://` target |
| `--host-memory 16\|24` | 16 | `KALLA_HOST_MEMORY`, the host profile; 24 adds `compose.host-24g.yaml` and `compose.clamav-conf.yaml` |
| `--freshclam-proxy HOST:PORT` | – | `KALLA_FRESHCLAM_PROXY`, with `compose.clamav-conf.yaml`: freshclam reaches `database.clamav.net` through this HTTP proxy |
| `--hardened` | – | `compose.hardened.yaml`: the host firewall's fixed subnets, the ingestion slice, the CPU weights, the restart-unhealthy labels and the renderer's seccomp profile, with the host units of `deploy/host/install.sh` (*4. Host units*) |
| `--oidc-authority URL` | asked for with `--hardened` (empty: none for now) | `KALLA_OIDC_AUTHORITY`: the sign-in provider (HTTPS) as a deployment value, locked in the setup wizard. With the host firewall kalla-admin reaches only this provider, so the wizard's test sign-in needs it. Keycloak: `https://<host>/realms/<realm>`; Entra ID: `https://login.microsoftonline.com/<tenant>/v2.0` ([sign-in](keycloak.md)) |
| `--proxy-address ADDR[,ADDR]` | – | `KALLA_PROXY_SOURCES`: the reverse proxy's IPv4 addresses or CIDRs; the host firewall (`--hardened`) accepts new connections to the published ports only from these |
| `--rolling` | – | `compose.rolling.yaml`: a second `kalla-api` and `kalla-admin` (ports 8544 and 9544) for updates without downtime; see [Updates without downtime](zero-downtime-updates.md) |
| `--data-root DIR` | – | `KALLA_DATA_ROOT`, with `compose.host-paths.yaml`: the database, the blobs and (with `--backup-target local`) the backups on a host disk, in `DIR/postgres`, `DIR/blobs`, `DIR/pgbackrest` and `DIR/upload-copy`, created with their owners (*Host prerequisites*). For a new deployment, not to move one |
| `--overlays LIST` | the options' | the overlays exactly, comma-separated: `backup`, `hardened`, `host-24g`, `clamav-conf`, `rolling`, `host-paths` (empty: none) |
| `--set NAME=VALUE` | – | any other variable (below, and `stack.env.example`); an empty value removes it |
| `--set-file NAME=FILE` | – | the same with `FILE`'s first line as the value, for a secret (`KALLA_OIDC_CLIENT_SECRET`) |
| `--yes`, `-y` | – | no questions: a missing required value stops the run |

`--help` prints the same list. Variables you set with `--set` (or `--set-file`), besides those of
[sign-in](keycloak.md) and [Open WebUI](optional-components.md#open-webui):

| Variable | Default | Effect |
|---|---|---|
| `KALLA_API_PORT`, `KALLA_ADMIN_PORT` | 8543, 9543 | host ports of the two listeners |
| `KALLA_API_BIND`, `KALLA_ADMIN_BIND` | `0.0.0.0` | address the listeners are published on (*Reverse proxy and PKI*, below) |
| `KALLA_API_PUBLIC_URL` | `https://<api host>` | kalla-api's public address, when it has a port or a path (citation links and the admin's *How to connect* use it); the script names it when no proxy is in front |
| `KALLA_TRUST_DIR` | – | a host directory of `*.pem` CA certificates the services trust besides the internal CA: your PKI chain, a sign-in provider's or the gateway's CA from your own PKI, a database's |
| `KALLA_PKI_DIR` | – | a host directory with certificates from your PKI for the public listeners, `api.crt` and `api.key`, `admin.crt` and `admin.key`, used instead of the internal CA's (*Reverse proxy and PKI*, below) |
| `KALLA_CRAWL_ALLOW` | – | private ranges the crawler may fetch (municipal hosts), comma-separated CIDRs: used by the worker and the firewall |
| `FORS_OTEL_ENDPOINT` | – | the OpenTelemetry collector ([telemetry](optional-components.md#telemetry)) |
| `KALLA_*_IMAGE`, `OPENWEBUI_IMAGE` | the release's pins | the images (*1. Files and images*) |

When it is done the script prints the next steps, in the order below: with `--hardened` the host units come
**before** the first `up`, because the ingestion containers run below the slice they install.

### 3. Sign-in (OIDC)

Create the `kalla-admin` client at your sign-in provider before the first start: the setup wizard, which opens after
*5. Start*, shows the redirect URIs to register on it and takes the client secret. A Compose install asks for no
sign-in value before that, except the provider's address with `--hardened`. [Sign-in](keycloak.md) has the steps for
every provider (Keycloak, Entra ID, AD FS), the wizard, declaring sign-in in `/etc/kalla/.env` instead, roles from
groups and re-opening the wizard.

### 4. Host units

```bash
sudo deploy/host/install.sh            # reads KALLA_HOST_MEMORY from /etc/kalla/.env
systemctl list-timers 'rag-*'
```

It installs the units of `deploy/host/` (described in `deploy/host/README.md`) with this deployment's
`deploy/` path filled in, and enables what `COMPOSE_FILE` uses: `rag-ingestion.slice`, `rag-firewall.service` with its
timer and the restart-unhealthy timer with `compose.hardened.yaml` (`--hardened`: run it before the first `up` then),
the backup, backup-status and upload-copy timers with `compose.backup.yaml` (`--backup-target`), and the
certificate-expiry timer always. It warns when Docker does not use the systemd cgroup driver. The upload-copy timer is
not enabled with an S3 backup target. Options: `--host-memory 16|24` (else from `/etc/kalla/.env`),
`--deploy-dir DIR`, `--unit-dir DIR` (only writes the units there) and `--no-enable`. Re-run it after an upgrade or a
change of `--host-memory`.

With `--hardened`, check the firewall rules it applies (no root needed for the dry run):

```bash
deploy/host/docker-user-firewall.sh --dry-run
sudo iptables -S UME-RAG-EGRESS
```

### 5. Start

```bash
docker compose --env-file /etc/kalla/.env up -d --wait
docker compose --env-file /etc/kalla/.env logs kalla-bootstrap                       # its last lines: what is still missing
docker compose --env-file /etc/kalla/.env exec -T kalla-postgres pgbackrest --stanza=ragdb stanza-create
```

`up --wait` returns when every service is healthy and `kalla-migrate` has finished. The end of `kalla-bootstrap`'s log
lists what is still missing (a gateway key, an example value) and the setup wizard's address. Then set up sign-in in
the setup wizard ([sign-in](keycloak.md#set-up-sign-in-in-the-setup-wizard)), unless the deployment declares it.

`stanza-create` sets up pgBackRest's stanza, its configuration for this database in the backup repository. It is
needed once per new database or repository and is safe to repeat: WAL archiving fails until the stanza exists (the
runbook's *Where to look first*), and the backup-status timer reports a non-zero `rag_backup_repo_status` until then.
Then take the first backup and escrow the keys:

```bash
sudo systemctl start rag-backup.service      # a full backup, as there is none yet
sudo deploy/escrow-keys.sh /media/<escrow>   # one set with every key; then --verify it, and seal the media (runbook)
```

The escrow set is a copy of everything a restored database needs that no backup holds: the pepper (the secret key
mixed into every stored API key's hash), the blob key, the pgBackRest passphrase, the database roles' passwords, the
conversation id key, `kalla-certs/data-protection.pfx` and the internal CA (`ca.pem`, `ca.key`). The runbook's *Key
escrow* says how to keep it. `kalla-certs/ca.key` also stays in the volume: `kalla-bootstrap` needs it to re-issue a
service certificate (*Internal TLS*, below), and anyone who can read it can issue certificates the services trust.

Read the internal CA's certificate out of the volume, for your reverse proxy and the checks below:

```bash
image="$(docker compose --env-file /etc/kalla/.env config --images kalla-bootstrap)"
docker run --rm --network none -v kalla_kalla-certs:/c:ro --entrypoint cat "$image" /c/ca.pem > rag-ca.pem
```

### 6. The admin test panel's client

Nothing to do: kalla-migrate creates the **`admin-console` client** on its first run, in every deployment: type
`internal`, highest information class `Sensitive`, *Stores chat history* off, shown under *Apps and keys* as managed by
the deployment. The assistant test panel writes the cost of each test turn under it, so test use shows apart from real
use on the *Costs* pages. A platform admin may edit its settings but not its name; it has no keys, and none can be made
on it. An `admin-console` client of type `internal` made by hand before becomes the managed one, and kalla-migrate
revokes any key it had.

### Check it worked

1. Every service is up, and both listeners answer through the internal CA:

   ```bash
   docker compose --env-file /etc/kalla/.env ps
   curl --cacert rag-ca.pem https://localhost:8543/health/ready
   curl --cacert rag-ca.pem https://localhost:9543/health/ready
   ```

   Every .NET service also answers `/health/live` and `/version`.
2. Run the doctor, `deploy/doctor.sh`, as root: `sudo deploy/doctor.sh`. It is the read-only check before and after
   every upgrade, and changes nothing. It reads `/etc/kalla/.env` and reports the Compose project and its services'
   versions, each volume's host path and free space, the overlays and profiles, the pgBackRest stanza, the WAL
   archive's backlog and the newest backups, the newest key escrow set (with `--escrow-dir DIR`), and whether the host
   units' timers run. Each line is `ok`, `warn` or `BLOCK`; it exits 0 when nothing blocks an upgrade and 1 when
   something does. A test host without a backup target passes `--no-backups-ok`; `--help` lists every option.
3. Sign in to the admin at `https://<admin host>`: *Models* shows the gateway's version, a recent organisation sync and
   the gateway's models.

### When something fails

The quick start's [*When something fails*](compose-quick-start.md#when-something-fails) covers the first start's
common failures (the address pool, the slice, the signatures, a missing gateway key, the provider's address), and the
runbook's *Where to look first* the rest. Fix each `BLOCK` line the doctor prints before you go on.

## Gateway credential keys

Each Källa service calls Fors with its own key: kalla-api, kalla-admin and kalla-worker each hold one **credential key**
of the gateway integration *Kalla* (the integration is the gateway's record of Källa as one client of it, with its keys;
the gateway's `docs/integrations.md`). A service sends every call with its key and an explicit ceiling
(`x-fors-max-residency`), and never holds another service's key. The three keys come about in one of three ways:

- **A gateway on this host creates them from a manifest**, and `kalla-bootstrap` reads them: copy
  `deploy/portainer/integration-manifest.json` to the gateway's `deploy/integration-manifests/kalla.json` (mode 644),
  run the gateway's `up -d --wait` again (its migration service applies the manifest and writes each key's secret to
  `deploy/integration-secrets/Kalla/`), then pass `--gateway-secrets-dir <gateway>/deploy/integration-secrets`
  ([quick start](compose-quick-start.md), step 3; the gateway's `docs/integrations.md`, *Provisioning from a manifest*).
  The integration gets a team and department of its own, `kalla`: move it to your team in the gateway's admin
  afterwards. To rotate, rotate the key in the gateway's admin, delete its file under `integration-secrets/Kalla/`,
  run the gateway's `up` again, then `docker compose --env-file /etc/kalla/.env up -d` (`kalla-bootstrap` copies the new
  key) and restart the service.
- **A gateway admin creates them from the preset:** *Access → Integrations → Add from manifest*, the preset *Källa*.
  The three secrets are shown once; hand them over as step 3 below says.
- **By hand**, field by field, in the gateway's admin UI. The manifest and the preset carry these settings, with an
  empty address list:

1. **The integration.** Under *Access → Integrations*, create `Kalla` with its owner team. Calls made as a credential
   key are charged to that team: the organisation and model syncs, the embedding canary, model checks, and every call
   of an assistant or knowledge base that has no key of its own.
2. **One credential key per service**, in the owner team, with the key form's *Integration* section set to `Kalla`,
   role *Credential*. Name them so the usage report tells them apart, for example `Källa api`, `Källa admin` and
   `Källa worker`. Each key has:
   - **`RequireMaxResidency` on**: the gateway refuses a request without the ceiling header (`400 invalid_request`).
   - **An address list** (`AllowedIpRanges`): the addresses that service's requests reach the gateway from (this host's,
     or the NAT or proxy address the gateway sees; on Kubernetes the cluster's egress addresses).
   - **Allowed residencies capped per service**, at the highest level that service serves. The gateway takes the
     credential key's residencies as an upper bound on every key the service acts as, so the cap also holds for the
     keys that assistants and knowledge bases run on. The worker's key: `OnPrem` and `Eu` (it never sends `External`).
     kalla-api's and kalla-admin's: up to the highest level assistants may use, which is `OnPrem` and `Eu` while there
     is no on-prem model hardware, and all three once External routes exist. **These residencies are Källa's
     ceiling**: each service reads its key's residencies from the gateway's context and no call carries a higher
     ceiling, so changing them in the gateway's admin is the one place to change it.
   - **PII policy `Off` or `Allow`**, never `Redact` or `Block`: every service embeds (the worker documents, kalla-api
     queries, kalla-admin the canary check), and a redacting key would silently change text with personal identity
     numbers in it.
   - **Models**: none listed (all) or every model the platform calls, the embedding model among them.
   - **Scopes** on kalla-admin's key only: `organisation.read` (the whole organisation in `GET /v1/fors/context`, which
     the admin's organisation sync reads) and `usage.read` (the cost and budget read-back, below). kalla-api's and the
     worker's keys hold no scope, so a key that serves public chat reads nothing else.
   - An expiry as your key policy sets it; rotate before it (below).
3. **Hand them over** as one file per key, holding the key alone on one line, and pass them to `init-deployment.sh`:
   `--gateway-credential-key-file api=kalla-api.key --gateway-credential-key-file admin=kalla-admin.key
   --gateway-credential-key-file worker=kalla-worker.key`. It keeps them in `/etc/kalla/.env` (mode 600) as
   `KALLA_API_GATEWAY_KEY`, `KALLA_ADMIN_GATEWAY_KEY` and `KALLA_WORKER_GATEWAY_KEY`, and `kalla-bootstrap` writes each
   as its service's secret file `Gateway__Key` in `kalla-secrets` at every start. Delete the handed-over files
   afterwards. On Kubernetes, `create-secrets.sh` takes the same option and puts each into its service's secret
   ([Kubernetes](kubernetes.md)); on Portainer the keys are the variables `KALLA_API_GATEWAY_KEY`,
   `KALLA_ADMIN_GATEWAY_KEY` and `KALLA_WORKER_GATEWAY_KEY` (runbook, *Portainer and other hosts without shell access*).

Settings, scopes included, are changed by gateway admins only; the key's managers may rotate and revoke it.

**Rotate one key.** A key that leaked is rotated without the grace period (*revoke immediately*): the service fails
its model calls until it is restarted with the new key. Otherwise:

1. In the gateway's admin UI, rotate that service's key with the 24-hour grace period. The new key keeps the
   integration, role, scopes, residencies and address list; the old one works until the grace period ends.
2. Put the new key in a file and re-run `./deploy/init-deployment.sh --gateway-credential-key-file SERVICE=FILE` for
   that service only: it changes that variable and keeps the rest of `/etc/kalla/.env`.
3. Run `docker compose --env-file /etc/kalla/.env up -d` (`kalla-bootstrap` rewrites the key file) and restart the
   service: `docker compose --env-file /etc/kalla/.env restart kalla-api` (or `kalla-admin`, `kalla-worker`).
4. Check its log for gateway `401` answers, then let the grace period end or revoke the old key.

Kubernetes: `create-secrets.sh` again with that option, then `kubectl rollout restart deployment/kalla-<service>`.
Portainer: change the variable, update the stack (`kalla-bootstrap` rewrites the file), then restart that service's
container.

### Cost and budget read-back

From gateway v0.10 the admin UI shows the gateway's own figures for an assistant's or
knowledge base's gateway key beside Källa's: its requests, tokens and cost per day or month and step on the *Cost*
cards, and its budgets with how much is spent (an *Unavailable* badge once one is used up). kalla-admin reads them from
the gateway's **Integration API**, `/integration/v1/usage` and `/integration/v1/budgets` on the gateway's **Admin API**
(not the gateway address of `--gateway-url`), with its own credential key. It is optional; without it the admin UI
shows Källa's figures only.

1. **The scope.** A gateway admin adds the scope `usage.read` to kalla-admin's credential key (`Källa admin` in the
   naming above), next to `organisation.read`. Only kalla-admin's key gets it. The key's status, expiry and address list
   apply on the Admin API as on the gateway, so the list must hold the address the Admin API sees kalla-admin's requests
   from.
2. **The address.** The gateway names it: kalla-admin reads the Integration API's address from its gateway context
   (`integration_api_url`, gateway v0.10.2), which is the gateway's `FORS_INTEGRATION_API_URL`
   (`Gateway:IntegrationApiUrl`) ending in `/integration/v1`, as kalla-admin reaches it: for example
   `https://llm-admin.intern.umea.se/integration/v1` (the gateway's Compose stack publishes the Admin API on 9443;
   behind its proxy, usually its own host name on 443). The gateway admin sets it; Källa has no setting of its own, and
   while the gateway names none there is no read-back.
3. **The firewall.** Add the address's host and port to the `llm` network's allow-list: `docker-user-firewall.sh --allow
   llm=<gateway admin host>:<port>`, in a drop-in for `rag-firewall.service` (`sudo systemctl edit
   rag-firewall.service`: clear `ExecStart=` and repeat it with the option; *Host firewall* in the runbook), with
   `--hardened`. Outside the host, the network firewall must let the Källa host reach `<gateway admin host>:<port>` over
   HTTPS ([Network and ports](network-and-ports.md)). kalla-admin must trust the Admin API's certificate: its CA as a
   `*.pem` in `KALLA_TRUST_DIR` if it is not the gateway's own.
4. **Apply:** restart the firewall with the new allow-list (`sudo systemctl start rag-firewall.service`). kalla-admin
   picks the address up at its next context read (within 5 minutes), without a restart.

**Check:** the *AI gateway* card on the *Models* page, `GET /api/gateway/status`, has `integration.configured: true` and
no `integration.lastError` after an assistant's or knowledge base's *Cost* card has been opened; a reason there is in
the runbook (*Gateway keys, budgets and the read-back*). Kubernetes: the Admin API's port in your egress rules.
Portainer: nothing to set: the stack defaults the gateway's `FORS_INTEGRATION_API_URL` to
`https://adminapi:8443/integration/v1`, which kalla-admin reaches over the gateway's `edge` network.

## Backup target

`--backup-target` decides where pgBackRest's repository `repo1` and the upload copy go, and adds `compose.backup.yaml`
(WAL archiving, the repository settings and the upload copy's service `rag-upload-backup`) to `COMPOSE_FILE`. The
repository is always encrypted client-side (`aes-256-cbc`, passphrase in `kalla-secrets/pgbackrest/cipher-pass`, which
`kalla-bootstrap` generates once and writes into `pgbackrest/repo.conf`; escrowed).

| Target | pgBackRest repository | Upload copy | `/etc/kalla/.env` |
|---|---|---|---|
| `DIR` (a share mounted on the host) | `DIR/pgbackrest`, mounted into kalla-postgres at `/var/lib/pgbackrest` | `DIR/uploads` (`rag-upload-backup.timer`) | `KALLA_BACKUP_DIR`, `KALLA_UPLOAD_BACKUP_DIR` |
| `s3://ENDPOINT/BUCKET[/PATH]` | the bucket, path `/PATH` (default `/kalla`), path-style URIs, over the `backup` network | not built yet: replicate the bucket's `uploads/` prefix once the blob store moves to S3 | `KALLA_BACKUP_ENDPOINT` (the firewall allows only this) |
| `local` (test hosts only) | the `kalla-pgbackrest-repo` Docker volume | the `kalla-upload-copy` Docker volume | – |

`local` is not a backup off the host. With a share, mount it before Docker starts (for example with an `fstab` entry or
a systemd mount unit that `docker.service` requires). Docker creates the two directories at the first `up` when they are
missing, and `kalla-bootstrap` gives them to uid 999 (pgBackRest) and 1654 (the upload copy); a share that refuses
root's `chown` is named on its checklist, and then you `chown` them on the share. Retention is 35 days
(`repo1-retention-full=35`): a full backup expires once a newer one is at least 35 days old.

## Tools: hosted MCP servers (optional)

Assistants with tools call them through the tool hub inside kalla-api (chat) and kalla-admin (registration, discovery,
drift checks, the test panel), and the first tools are those of the hosted MCP server **`kalla-mcp-kommun`** (the mock
fee calculator: sample data, marked so in every result). Nothing of it runs until you ask for it: the service has the
Compose profile `mcp`.

- **Network.** It is on the internal network `mcp` with kalla-api and kalla-admin only, never the worker, and the hub
  calls a server only at an address inside that network's subnet (`Tools__HostedNetworks__0`). The subnet is fixed,
  `10.217.17.0/24`, outside Docker's default address pools (172.17-31.x, 192.168.x); where the range is taken on the
  host (`up` stops with "Pool overlaps with other one on this address space"), choose a free /24 outside those pools
  with `--set KALLA_MCP_SUBNET=10.217.18.0/24`. Its other network, `mcp-kommun-egress`, reaches only the sign-in
  provider (its keys) and the OTLP endpoint; with `--hardened` the host firewall holds it to those
  ([network-and-ports.md](network-and-ports.md#31-per-docker-network)). Zone `tools-hosted`: 0.5 CPU, 384 MB, CPU weight
  256.
- **Tokens.** The hub asks the sign-in provider for a client-credentials token as the tool identity **`kalla-tools`**,
  for one server's audience; the server accepts only those, with the role `Tools.Invoke`. So the profile needs the
  provider declared (`--oidc-authority`; a provider set only in the setup wizard is not enough) and `kalla-tools` a
  credential, which only kalla-api and kalla-admin get (never the worker):
  - **Keycloak** (the shared realm, or a standalone one): the realm additions `rag-additions.tools.json` create
    `kalla-tools`, `kalla-mcp-kommun`, its role and its client scope ([keycloak.md](keycloak.md#tools)). Choose a
    secret (`openssl rand -hex 32`), put it in the gateway operator's env file as `KALLA_TOOLS_CLIENT_SECRET` beside
    that file, and the same value here: `--set-file KALLA_TOOLS_CLIENT_SECRET=FILE`. `kalla-bootstrap` writes it as the
    secret file `Tools__ClientSecret` of kalla-api and kalla-admin, and removes it when the variable is emptied.
  - **Entra ID**: the registrations `kalla-tools` (with a certificate) and `kalla-mcp-kommun` (app role `Tools.Invoke`
    assigned to `kalla-tools`) are Bicep in the repository's `infra/entra/tools.bicep`, applied after IT's approval. Put
    the certificate with its private key, as PKCS #12 without a password, in your PKI directory as
    `kalla-tools-entra.pfx` (`--set KALLA_PKI_DIR=...`, the directory of your own listener certificates);
    `kalla-bootstrap` copies it to kalla-api and kalla-admin, where the hub prefers it to a client secret. Set `--set
    KALLA_TOOLS_CLIENT_ID=<kalla-tools' application id>`, `--set KALLA_MCP_KOMMUN_AUDIENCE=<kalla-mcp-kommun's
    application id>` and the tenant (`KALLA_OIDC_TENANT_ID`). kalla-api and kalla-admin warn 30 days before the
    certificate expires and stop being ready within 7 days of it ([runbook](runbook.md#tools-hosted-mcp-servers)).
- **The image.** The release pins `kalla-mcp-kommun`'s image like the others; one built from a clone is set with
  `KALLA_MCP_KOMMUN_IMAGE` (*1. Files and images*).
- **Turning it on:** `init-deployment.sh --profiles clamav,mcp --oidc-authority URL --set-file
  KALLA_TOOLS_CLIENT_SECRET=FILE` (with your other profiles), then `docker compose --env-file /etc/kalla/.env up -d
  --wait`. kalla-bootstrap's checklist names a missing provider or credential. Then a platform admin registers the
  server and approves its tools ([runbook](runbook.md#tools-hosted-mcp-servers)): URL
  `https://kalla-mcp-kommun:8443/mcp`, authentication *client credentials* with the scope `kalla-mcp-kommun` (Keycloak)
  or `api://kalla-mcp-kommun/.default` (Entra). **Turning it off:** the profile list without `mcp`, `up -d`, then
  `docker compose --env-file /etc/kalla/.env rm -sf kalla-mcp-kommun`; disable the server in the admin first, or its
  tools fail as unavailable.
- **The audit key.** `kalla-bootstrap` generates the tool-call audit key (`Security__ToolAuditKey` of kalla-api and
  kalla-admin, the key of the arguments' HMAC in the tool-call audit) once, with or without the profile. Nothing to do.

## Admin assistant (optional)

The admin UI's chat assistant ([how it fits together](how-it-works.md), *The admin assistant*) is off in every
deployment until a platform admin switches it on. It has no deployment variable and no upgrade step: it is a run-time
setting (`Settings.AdminAssistant`), under *Settings → Admin assistant* in the *Platform* group. Until both a model and
a ceiling are saved the section says *The assistant is off until a model and a ceiling are chosen.*, the *Assistant*
button is absent from the top bar, and the assistant's routes answer that it is off. Saving both switches it on for
everyone; *Switch off* clears them again.

- **Model.** A chat model that can use tools (function calling). The picker lists only models with tool support in the
  model list (*Models*) that the gateway key may use, and marks one that has no route at the chosen ceiling. The model
  must also be among kalla-admin's credential key's models (*Gateway credential keys*, above), or the assigned key's
  when one is set.
- **Ceiling.** *EU* (`Eu`) or *On-prem* (`OnPrem`), neither chosen at first: there is **no default**, and never
  `External`. kalla-admin's credential key caps it as every call (*Gateway credential keys*): a key that allows only
  `OnPrem` turns `Eu` into `OnPrem`.
- **AI gateway key** (optional). Without one, the calls run as kalla-admin's credential key and are charged to its owner
  team. With one of the keys the gateway has assigned to Källa (role *Assigned*, as a department's), the calls run
  as that key, so the gateway holds a budget and a rate limit for the assistant alone. The key must be active, its
  owner active, and it must allow the model and a residency within the ceiling.
- **Limits per question.** When one is reached, the assistant answers once more with what it has found so far:

  | Limit | Default | At most |
  |---|---|---|
  | *Tool calls* | 8 | 20 |
  | *Time until the answer starts* | 60 seconds | 120 seconds |
  | *Estimated model cost* | 0.05 USD | 0.25 USD |

  A model without prices in the model list counts as dearer than any limit (an unknown price fails closed): every
  question then gets an answer without any lookup.

**What each choice sends where.** The assistant's lookups return what the admin pages show, and every question sends
the lookups' results to the model through the gateway, together with the signed-in person's name, roles and
departments and the earlier questions and answers of the chat. That is:

- names and roles of staff: the person asking, and the contact (name and e-mail address) of each assistant and
  knowledge base read;
- names and settings of assistants and knowledge bases, an assistant's instructions included;
- titles, addresses and error texts from crawled pages and runs;
- usage and cost figures.

With `Eu` this goes to a model hosted in the EU; with `OnPrem` only to a model on the municipality's own servers. The
gateway refuses any route further out than the ceiling. A chat that touches a `sensitive` object switches to `OnPrem`
for the rest of that chat, whatever the ceiling (*A tightened chat* in [how it fits together](how-it-works.md)).

**The data protection condition.** Choose `Eu` only when the data protection impact assessment (DPIA) covers the
admin assistant. The form says so beside the ceiling: *The assistant sends names, crawled text and usage figures to
this model. Choose EU only when your data protection assessment covers it.* `OnPrem` needs an on-prem model with tool
support, which no deployment has before the on-prem hardware: until then every question at `OnPrem`, and every
tightened chat, ends with `residency_not_met`.

**Proposed changes (off by default).** While the assistant is on, the section has a switch *Let the assistant propose
changes* (`Settings.AdminAssistant.Writes`: `off`, the default, or `on`), one for the whole platform. It is a run-time
setting like the rest of the section: it adds no deployment value and no upgrade step, and *Switch off* (or clearing the
model or the ceiling) saves it off. Beside it: *The assistant can then propose changes; each one is shown first and runs
only when the person confirms it, as that person.*

With it on, the assistant may propose these five changes, and no other:

- pause a source's scheduled fetching;
- resume a paused source;
- fetch a source now, which spends what *Fetch now* on the source's page spends (a crawl and its embedding calls, on the
  knowledge base's key);
- cancel a running run;
- save a change to an assistant's draft: its instructions, its answer model or the knowledge bases it links. It never
  publishes: the published version keeps answering until someone publishes the draft on the assistant's page.

It never proposes a change to the platform settings, secrets or keys, sign-in or the role groups, an approval, a data
protection decision (clearing personal data, releasing a hold, confirming or rejecting a deletion) or a grant, and it
never publishes or deletes anything: none of those is one of its tools, and it is told to name the page instead.

**Nothing runs without the person's confirmation.** A proposal is a card in the panel with the change's before and
after, built by kalla-admin from the stored values, never from the model's text. The change runs only when the person
selects *Apply*, as that person, with that person's roles and departments: the same check, validation and audit entry as
the page's own button. The assistant offers a person only the changes that person's role may make on the page. A card
lasts five minutes, belongs to that person's own session and runs at most once; *Reject* changes nothing.

**For the data protection assessment.** With proposals on, the sentence is: *it changes only what the signed-in person
confirms, as that person, and each change is in the audit log with its origin*. No new category of data goes to the
model: a proposal is built from what the lookups already send (above). The origin is the mark *via the assistant*
beside the person in the *Audit log*, which can be filtered by it (the runbook's *The admin assistant*).

Where the cost shows (the gateway, not Källa's *Costs* page) and what to check when questions fail: the runbook's
*The admin assistant*.

## Internal TLS

Every connection inside the host is TLS with the internal CA: the services to kalla-postgres (`SSL Mode=VerifyFull`),
the worker to the parser (`https://kalla-parser:8000`, certificate `kalla-certs/parser/` with the name `kalla-parser`,
set through `PARSER_TLS_CERT_FILE` and `PARSER_TLS_KEY_FILE`), and the health probes. Only clamd (TCP 3310) has no TLS,
so it stays on the internal `kalla-ingestion` network, and the renderer's WebSocket (port 3000) is plain, with a secret
path, on the internal `kalla-render` network.

Internal certificates last 825 days, the internal CA 10 years. `kalla-bootstrap` re-issues a service certificate at the
first start within 30 days of its expiry (or when its host names change), which needs `kalla-certs/ca.key`; run `docker
compose --env-file /etc/kalla/.env up -d` then, and restart what its checklist names (`docker compose --env-file
/etc/kalla/.env restart kalla-postgres kalla-parser`: they read their certificates only at start). The
certificate-expiry timer (`deploy/host/cert-expiry.sh`, *4. Host units*) warns 60 days ahead.

**A new internal CA:** delete `ca.pem` and `ca.key` in `kalla-certs` (`docker run --rm -v kalla_kalla-certs:/c alpine rm
/c/ca.pem /c/ca.key`) and run `docker compose --env-file /etc/kalla/.env up -d --wait`: `kalla-bootstrap` creates a new
CA and re-issues every service certificate. Then restart every Källa service (and `kalla-proxy`, `kalla-openwebui` where
their profiles are on), which read the CA only at start: `docker compose --env-file /etc/kalla/.env restart`.

## Kubernetes

Kubernetes instead of Compose: [Kubernetes](kubernetes.md).

## Portainer

The gateway and Källa as one Portainer stack, for a host without shell access: [Portainer](portainer.md).

## Reverse proxy and PKI

The listeners are published on `0.0.0.0:8543` (kalla-api) and `0.0.0.0:9543` (kalla-admin) by default, so whoever
reaches the host reaches them; `KALLA_API_BIND` and `KALLA_ADMIN_BIND` (`--set`) publish them on another address, such
as `127.0.0.1`. Open WebUI's plain-HTTP port is published on `127.0.0.1:3000` (`KALLA_OPENWEBUI_BIND`).

**The names.** Each service has a host name of its own; none is served under a path of a shared name. With
`--domain` they are `rag.<domain>`, `rag-admin.<domain>` and `chat.<domain>` (the gateway's: `llm.` and
`llm-admin.<domain>`), all one label under the domain, so **one wildcard DNS record (`*.<domain>`) and one wildcard
certificate cover them**: ask for a sub-domain of the installation's own (`ai.example.se`, the record
`*.ai.example.se`) instead of a record per service. A test host needs no name beyond its own: without a proxy the
services share the host's name on their ports ([quick start](compose-quick-start.md), *The addresses*).

Two ways to put TLS with real certificates in front:

- **The stack's own TLS proxy**, the profile `proxy` (`--profiles clamav,proxy`): `kalla-proxy`, nginx on
  `KALLA_PROXY_BIND:KALLA_PROXY_PORT` (`0.0.0.0:443`), in front of kalla-api, kalla-admin and, with the profile
  `openwebui`, Open WebUI, each on a host name of its own. `kalla-bootstrap` writes its `nginx.conf` from
  `deploy/proxy/nginx.portainer.conf.template` with the routes and body sizes below, and it re-encrypts to the services,
  verifying them against the internal CA. Put one certificate for the names in a host directory as `tls.crt` (with its
  chain) and `tls.key`, readable by uid 101, and set `KALLA_PROXY_CERTS_DIR` to it (default
  `/etc/kalla/proxy-certs`); [portainer.md](portainer.md#tls-proxy) has the steps. It knows one slot of each
  service, so not with `--rolling`.
- **A reverse proxy of your own** (the municipal one): `deploy/proxy/nginx.conf.example` has the server blocks for
  kalla-api, the admin host and Open WebUI (the lines marked `#owui`) and both slots with `--rolling` (`#rolling`),
  ready for nginx once its placeholders are filled in and your certificates added. For another proxy, the routes: each
  host name forwarded over HTTPS to its port, preserving the `Host` header; `client_max_body_size 60m` and
  `proxy_request_buffering off` on `PUT /api/upload-batches/{batchId}/files/{n}` of the admin host, 2 MB on the api host
  (and on Open WebUI's), because `/v1/chat/completions` takes up to 2 MB of conversation, and 1 MB elsewhere. Give
  response headers at least 32 KB (nginx: `proxy_buffer_size 32k`, `proxy_buffers 8 32k`, `proxy_busy_buffers_size 64k`,
  and `large_client_header_buffers 4 32k` for the cookies sent back): the sign-in callback's cookies outgrow nginx's 4
  KB default, and the proxy then answers 502 after sign-in (runbook, *Where to look first*).

Only the proxy should reach the published ports. With `--hardened`, `--proxy-address` makes the host firewall accept new
connections to them only from the proxy's addresses; otherwise restrict them in a network firewall, or publish them on
an address only the proxy reaches (`KALLA_API_BIND`, `KALLA_ADMIN_BIND`). Without a proxy, kalla-api's public
address carries the port: set `KALLA_API_PUBLIC_URL` (`https://<api host>:8543`), as the script says.

Add the proxy's addresses to the trusted proxies (admin UI, Settings, *Network*) and have it set `X-Forwarded-For`:
kalla-api and the admin then see the client's address (key IP allow-lists, the refused-credential throttle, security
events); without the entry every request comes from the proxy, and a key allow-list holding a client host refuses it.
With certificates from your PKI for the two listeners, put `api.crt` and `api.key`, `admin.crt` and `admin.key` in a
host directory and set `KALLA_PKI_DIR` to it (`--set KALLA_PKI_DIR=DIR`): `kalla-bootstrap` copies a pair found there
at every start instead of issuing one from the internal CA, so a renewed pair is picked up at the next
`docker compose --env-file /etc/kalla/.env up -d`. The chain the services must trust goes into `KALLA_TRUST_DIR` as a
`*.pem` file.
