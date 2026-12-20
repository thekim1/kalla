# Secrets and certificates

Which secrets and certificates a deployment holds, which ones expire or may be rotated and how, and which ones must
never be regenerated.

**For:** the operator of a Compose host; the Portainer and Kubernetes variants are named where they differ.
**Before you start:** a host installed as in the [production setup](production-setup.md), and the escrow media
([backup and restore](backup-and-restore.md#key-escrow)): every rotation of a key in the escrow set is followed by a
new escrow. `dc` below stands for `docker compose --env-file /etc/kalla/.env`, run from the directory that holds
`deploy/`.

Contents: *What each one is* · *Internal certificates* (and a new internal CA) · *Certificates of your PKI* · *Gateway
credential keys* · *Sign-in client secrets* · *The api's signing keys* · *Other generated keys* · *Check it worked* ·
*When something fails*.

`kalla-bootstrap`, the one-shot container that runs before the services at every `up`, generates the internal
certificates and secrets into the volumes `kalla-certs` and `kalla-secrets`. It never regenerates a secret that exists,
and it writes the secrets that follow a setting in `/etc/kalla/.env` (a gateway credential key, a declared client
secret) again at every start. A re-run of `init-deployment.sh` changes only what its options name and keeps every
other variable in `/etc/kalla/.env`; only comments and empty values are dropped.

## What each one is

| Secret or certificate | Where | Lifetime | Rotation |
|---|---|---|---|
| Internal CA (`ca.pem`, `ca.key`) | `kalla-certs` | 10 years | *A new internal CA*, below; escrowed |
| Service certificates | `kalla-certs/<service>/` | 825 days | re-issued by `kalla-bootstrap` (*Internal certificates*) |
| Certificates of your PKI for kalla-api and kalla-admin | `KALLA_PKI_DIR` | your PKI's | *Certificates of your PKI* |
| The TLS proxy's certificate (profile `proxy`) | `KALLA_PROXY_CERTS_DIR` | your PKI's | *Certificates of your PKI* |
| Gateway credential keys (`kalla-secrets/{api,admin,worker}/Gateway__Key`) | from `/etc/kalla/.env` or the gateway's manifest | the gateway's key policy | *Gateway credential keys* |
| Sign-in client secrets of kalla-admin and Open WebUI | the setup wizard, or declared | the provider's | *Sign-in client secrets* |
| The api's signing keys (`Security__DownloadGrantKeys__<kid>`, `Security__ConversationIdKeys__<kid>`) | `kalla-secrets/api/` | none | *The api's signing keys*; conversation id keys escrowed |
| The pepper, the Data Protection certificate, the blob master key, the pgBackRest passphrase | `kalla-secrets`, `kalla-certs` | none | **never regenerated**: *Other generated keys*; escrowed |
| The tool-call audit key, the feedback service account's key, the setup secret | `kalla-secrets` | none | *Other generated keys*; the tool-call audit key escrowed |
| The cache key pepper, the crawl key pepper, the renderer's secret path | `kalla-secrets` | none | *Other generated keys*; both peppers escrowed |
| Open WebUI's key for kalla-api (`kalla-secrets/.openwebui-rag-api-key`, with Open WebUI) | `kalla-secrets` | none | [optional components](optional-components.md#open-webuis-key-for-kalla-api); escrowed |
| The database roles' passwords (`kalla-secrets/postgres/<role>_password`) | `kalla-secrets` | none | generated once; escrowed |
| The tool identity's credential (`kalla-tools`) | a secret or a certificate | Entra certificate: its validity | [tools](tools.md#the-certificate-of-the-tool-identity-entra) |

## Internal certificates

Every connection inside the host is TLS with the internal CA ([production setup](production-setup.md#internal-tls)).
Service certificates last 825 days. `kalla-bootstrap` re-issues one at the first start within 30 days of its expiry
(or when its host names change), which needs `ca.key` in `kalla-certs`.

1. **The warning.** `rag-cert-expiry.timer` (`deploy/host/cert-expiry.sh`, daily) fails and names the certificate from
   60 days before it expires: `systemctl --failed`, `journalctl -u rag-cert-expiry`, or
   `rag_cert_expiry_timestamp_seconds` in `/var/lib/kalla/certs.prom`. Alert on that metric under 60 days ahead, or on
   the failed service.
2. **Once fewer than 30 days remain,** run `dc up -d`. `kalla-bootstrap` re-issues the certificate, and the end of its
   log (`dc logs kalla-bootstrap`) names what to restart.
3. **Restart what it names:** `dc restart kalla-postgres kalla-parser`. They read their certificates only at start;
   without the restart Postgres keeps serving the old certificate, and once that expires every service's database
   connection fails. kalla-api, kalla-admin and kalla-worker serve theirs through Kestrel, which watches the files;
   if a client still sees the old certificate, restart those too.

Portainer: the same, with *Update the stack* and *Restart* in the container list
([Portainer](portainer.md#internal-certificates)). Kubernetes: `create-secrets.sh` again re-issues a certificate within
30 days of expiry, then `kubectl rollout restart` ([Kubernetes](kubernetes.md#install)).

### A new internal CA

The CA lasts 10 years; replace it before it expires, or when `ca.key` may have leaked.

1. Delete `ca.pem` and `ca.key` in `kalla-certs`:

   ```bash
   docker run --rm -v kalla_kalla-certs:/c alpine rm /c/ca.pem /c/ca.key
   ```

2. Run `dc up -d --wait`: `kalla-bootstrap` creates a new CA and re-issues every service certificate.
3. Restart every Källa service, which read the CA only at start: `dc restart`. That includes `kalla-proxy` and
   `kalla-openwebui` where their profiles are on.
4. Read the new `ca.pem` out of the volume for your reverse proxy and checks, as the production setup's *5. Start*
   does, where they verify the listeners against the internal CA.
5. Escrow again: the CA is in the escrow set ([backup and restore](backup-and-restore.md#key-escrow)).

Portainer: delete the two files in `<stack>_kalla-certs` and update the stack, then restart every Källa service and
`kalla-proxy` ([Portainer](portainer.md#internal-certificates)).

## Certificates of your PKI

- **kalla-api and kalla-admin:** put the new `api.crt` and `api.key`, `admin.crt` and `admin.key` in the directory
  `KALLA_PKI_DIR` names and run `dc up -d`: `kalla-bootstrap` copies them at every start. kalla-api and kalla-admin
  serve theirs through Kestrel, which watches the files; if a client still sees the old certificate, restart them.
- **The stack's TLS proxy** (profile `proxy`): replace `tls.crt` and `tls.key` in `KALLA_PROXY_CERTS_DIR` and restart
  `kalla-proxy` (`dc restart kalla-proxy`; Portainer: [*TLS proxy*](portainer.md#tls-proxy)).

## Gateway credential keys

Each service (kalla-api, kalla-admin, kalla-worker) calls the gateway with its own **credential key** of the gateway
integration *Kalla*, kept as `kalla-secrets/<service>/Gateway__Key`. A gateway admin issues and rotates them, with the
gateway's 24-hour grace period; then you re-run `init-deployment.sh --gateway-credential-key-file SERVICE=FILE` for
that service, `dc up -d`, and restart it. The steps, with the Portainer and Kubernetes variants and each key's
settings, are in the production setup's [*Gateway credential keys*](production-setup.md#gateway-credential-keys),
*Rotate one key*.

**They expire, and nothing in Källa reminds anyone**: Home's reminder covers only the sign-in client secret stored by
the setup wizard. When a key is issued or rotated, put its expiry date in the team's calendar with a reminder a month
ahead. A key past its expiry stops every model call of the service that uses it.

## Sign-in client secrets

- **Stored by the setup wizard** (kalla-admin's and Open WebUI's): create the new secret at the provider and keep the
  old one valid, re-open the wizard, type the new secret and its expiry date, test and finish, then remove the old one
  at the provider. Home reminds platform admins from 30 days before the expiry date typed there. Re-opening the
  wizard: [sign-in](keycloak.md#opening-the-setup-wizard-again).
- **Declared by the deployment:** `init-deployment.sh --set-file KALLA_OIDC_CLIENT_SECRET=FILE` and `dc up -d`
  (`kalla-bootstrap` rewrites the file); Kubernetes: `create-secrets.sh --oidc-client-secret-file`; Portainer: the
  variable `KALLA_OIDC_CLIENT_SECRET` and an update of the stack. kalla-admin follows the file at the next sign-in,
  without a restart.

## The api's signing keys

kalla-api signs download links with `Security__DownloadGrantKeys__<kid>` and the conversation ids it gives clients with
`Security__ConversationIdKeys__<kid>`, files in `kalla-secrets/api/`. `kalla-bootstrap` creates `k1` of each. kalla-api
signs with the key whose id is greatest in ordinal order and accepts every key it has, so a rotation adds a new key
with a greater id (`k2` next to `k1`, at least 32 bytes; `kalla-bootstrap` writes `openssl rand -hex 32`) and restarts
kalla-api, which reads them at start. Keep the old key while what it signed is in use: a download link lives up to 7
days, a conversation id as long as the client keeps it. There is no script for it. A new conversation id key goes into
the escrow set.

## Other generated keys

- **Never regenerate the pepper, the Data Protection certificate, the blob master key or the pgBackRest passphrase.**
  A new one makes stored data or backups unreadable: every key hash (the pepper), the protected values and stored
  client secrets (the Data Protection certificate), the `internal` blobs, every backup. They are generated once and
  escrowed; there is no rotation procedure for them yet.
- **The tool-call audit key** (`kalla-secrets/.tool-audit-key`, copied to `api/` and `admin/` as
  `Security__ToolAuditKey`): generated once, the key of the arguments' HMAC in the tool-call audit. A new one (delete
  the three files, `dc up -d`, restart kalla-api and kalla-admin) only makes later hashes unmatchable with earlier ones.
  Escrow again after it.
- **The tool identity's credential** (`kalla-tools`): on Keycloak the secret file `Tools__ClientSecret` of kalla-api
  and kalla-admin, from `KALLA_TOOLS_CLIENT_SECRET`, the same value as in the realm (rotated in both places:
  [sign-in](keycloak.md#tools)); on Entra ID the certificate `kalla-tools-entra.pfx` from the PKI directory, renewed as
  [tools](tools.md#the-certificate-of-the-tool-identity-entra) says. Never in the worker.
- **The feedback service account's Open WebUI key** (`kalla-secrets/openwebui-feedback/OpenWebUi__AdminApiKey`): delete
  the file and `dc up -d` (Portainer: update the stack); `kalla-openwebui-setup` mints a new one, the old one stops
  working at once, and kalla-api reads the new one without a restart. Its password stays in
  `kalla-secrets/openwebui/admin-password` and is never used: password sign-in is off.
- **The setup secret** (`kalla-secrets/admin/Setup__Secret`) only derives the setup wizard's codes: it needs no backup
  or rotation.
- **The cache key pepper** (`kalla-secrets/api/Security__CacheKeyPepper`): kalla-api's key for the hashes it keeps
  cache entries under (query embeddings, Open WebUI's sign-in settings). A new one only starts the caches empty.
- **The crawl key pepper** (`kalla-secrets/worker/Security__CrawlKeyPepper`): the key of the host-name hash in the
  worker's egress security event (5101). A new one makes later hashes unmatchable with earlier ones.
- **The renderer's secret path** (`kalla-secrets/.render-ws-path`, copied to `renderer/ws-path`): the WebSocket path
  only the worker and the renderer know. `kalla-bootstrap` makes it once; it needs no backup.
- **The database roles' passwords** (`kalla-secrets/postgres/<role>_password` for `bootstrap`, `migrator`, `api`,
  `admin` and `worker`): generated once and escrowed with the set; this page has no procedure to change them.

## Check it worked

- After a certificate renewal: `sudo systemctl start rag-cert-expiry.service` ends without a failure, and
  `dc ps` shows every service healthy.
- After a rotation of a key in the escrow set: `sudo deploy/escrow-keys.sh --verify /media/<escrow>` prints `PASS`
  for the new set.
- After a gateway credential key: no gateway `401` in that service's log.

## When something fails

| Symptom | Cause | Fix |
|---|---|---|
| Every service's database connection fails after a certificate date | Postgres serves an expired certificate: it was re-issued but `kalla-postgres` not restarted | `dc up -d`, then `dc restart kalla-postgres kalla-parser` |
| `kalla-bootstrap` exits: "… ca.key is needed to issue the certificate of …: copy it back from where you keep it" | A certificate is due and `ca.key` is not in `kalla-certs` (kept offline, or lost) | Copy `ca.key` back from the escrow set, or replace the CA (*A new internal CA*) |
| Gateway `401` answers in one service's log | Its credential key expired, was revoked, or the rotation's grace period ended first | The production setup's *Gateway credential keys*, *Rotate one key* |
| `escrow-keys.sh --verify`: "FAIL <file>: differs from the deployment's" | A key was rotated after that escrow | Escrow again and verify |
