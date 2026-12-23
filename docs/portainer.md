# Deploying and upgrading with Portainer (0.15.x)

How to run Källa with Fors `v0.16.0` as one Portainer stack: a first deploy on a new VM, and each upgrade.

**For:** the operator of a host where `init-deployment.sh` can't run, because there is no shell access: the stack is
configured only through environment variables.
**Before you start:** *What you need*, below.

The full variable list is in the header of `deploy/portainer/compose.portainer.yaml`; how the stack differs from a
Compose host is under *What the stack is*. The optional parts (the renderer, telemetry and the others) are switched on
as [optional components](optional-components.md) says; sign-in for every provider is on [sign-in](keycloak.md).

> **Each release has its own stack file.** An upgrade from `0.9.1` or later takes only the new release's file, in one
> update (*Upgrade*); releases in between need not be installed. From an older one, go to `v0.14.1` first.

## Which file

Use the **`compose.portainer.yaml` asset of the `v0.15.1` release** (or later). The repository's copy,
`deploy/portainer/compose.portainer.yaml`, gets a release's image pins only after its tag, so at the tag itself it
still names the release before: take the asset. It pins the gateway's images (`v0.16.0` in the
`v0.15.1` and `v0.15.0` assets; `v0.15.0` in the `v0.14.1` and `v0.14.0` assets; `v0.14.0` in the `v0.13.0` and `v0.12.0` assets; `v0.13.0` in the `v0.11.0` and
`v0.10.0` assets;
`v0.12.2` in the `v0.9.2` and `v0.9.1` assets; `v0.12.1` in the `v0.9.0` asset; `v0.11.0` in the `v0.8.0` and `v0.7.0`
assets; `v0.10.3` in the `v0.6.0` asset; `v0.10.1` in the `v0.5.1` asset) and Källa's by digest, so no image variable is
needed, and has Open WebUI as the profile `openwebui`. The `v0.5.0` asset predates both: it has no Open WebUI and leaves
`GATEWAY_IMAGE`, `ADMINAPI_IMAGE` and `MIGRATIONS_IMAGE` to be set by hand. The one typed value, the two setup wizards
and the default integration manifest of *First deploy* need a file built from the gateway's `v0.11.0` or later: the
`v0.6.0` asset has none of them.

## What the stack is

The stack file is the gateway's `deploy/compose.portainer.yaml`, unchanged but for the default of its
`FORS_INTEGRATION_MANIFEST` (*First deploy* step 2), plus Källa's services from `deploy/compose.rag.yaml`, the same file
a Compose host runs: `kalla-postgres`, `kalla-migrate`, `kalla-api` (8543), `kalla-admin` (9543), `kalla-worker`,
`kalla-parser` and, with their profiles, `kalla-clamav` (`clamav`), `kalla-renderer` (`render`), `kalla-openwebui`
(`openwebui`), `kalla-proxy` (`proxy`), `kalla-mcp-kommun` (`mcp`) and `kalla-mcp-evenemang` (`mcp-evenemang`).

kalla-api, kalla-admin and kalla-worker join the gateway's `llm` network and reach it at `https://gateway:8443`,
trusting the gateway's internal CA; kalla-admin's organisation and model syncs call it there with
`KALLA_ADMIN_GATEWAY_KEY` (scope `organisation.read`). The optional variables (ports, a separate admin host,
`KALLA_OIDC_TENANT_ID` for Entra ID, the image overrides `KALLA_*_IMAGE`) are listed at the top of the file.

**Differences from a Compose host** installed with `--hardened` and a backup target:

- **No fixed subnets and no host firewall.** Restrict 8543 and 9543 to your proxy yourself, or use the stack's own
  TLS proxy (*TLS proxy*, below).
- **No ingestion slice**, which caps the CPU and memory of the worker, the parser, ClamAV and the renderer together.
- **No pgBackRest:** WAL archiving is off (*Backup and restore*, below).
- **The renderer runs without Docker's seccomp filter**, since Portainer cannot load its profile from a file
  (Chromium's own sandbox stays on; [optional components](optional-components.md#renderer)).
- **Certificates from your PKI go on the stack's TLS proxy**; the services' own listeners keep the internal CA.

The secrets that follow a variable (the gateway credential keys, a declared OIDC client secret) live in the stack's
environment, so restrict who can view the stack. `kalla-bootstrap` writes them again on every deploy, and removes them
when the variable is emptied.

**Into a gateway stack that runs already:** in the gateway's stack, *Editor*, replace the file with this one and keep
the stack name (the gateway's volumes `<stack>_fors-certs`, `<stack>_fors-secrets` and its database are found by it),
add Källa's variables as *First deploy* step 2 says, and *Update the stack*. Then go on from *First deploy* step 3.

**Building the stack file.** The file is generated: edit `deploy/compose.rag.yaml`, `deploy/portainer/bootstrap.sh` or
`deploy/portainer/stack-header.txt`, then run `deploy/portainer/build-stack.sh`. It takes the gateway's
`compose.portainer.yaml` (a release's asset from GitHub, or a path argument), adds Källa's services and inlines the
config files. Run it again after a gateway release too.

## What you need

- A VM with Docker (Compose v2) and Portainer. Sizing: 4 vCPU, 16 GB RAM and 100 GB SSD for a first installation
  (floor 4 vCPU, 8 GB, 50 GB; the production setup's [*Hardware*](production-setup.md#hardware)); ClamAV alone takes
  about 1 GB of RAM.
- **Registry access:** none needed. Källa's images on `ghcr.io/thekim1/kalla/*` and the gateway's are public, so
  Portainer pulls them without a registry entry.
- An **OIDC provider** (the shared Keycloak realm, AD FS or Entra ID) with clients for the gateway's admin
  (`fors-admin`) and Källa's admin (`kalla-admin`). The clients must exist
  before you set up sign-in. Their redirect URIs: `https://llm-admin.<domain>/signin-oidc` and
  `/signout-callback-oidc` for `fors-admin`, `https://rag-admin.<domain>/signin-oidc` and `/signout-callback-oidc` for
  `kalla-admin` (the two setup wizards show them,
  ready to copy). The client secrets are entered in the setup wizards, not in the stack.
- **Host names** and **real certificates** for the gateway API, the gateway admin, kalla-api and Källa's admin. The
  services serve certificates from their own internal CAs, so something in front
  terminates TLS: your own reverse proxy (routes and body sizes:
  [production-setup.md](production-setup.md#reverse-proxy-and-pki)), or the stack's optional **proxy profile** (*TLS
  proxy* below).
  **One DNS record and one certificate are enough:** every name is one label under `FORS_DOMAIN` (`llm.`,
  `llm-admin.`, `rag.`, `rag-admin.` and, with Open WebUI, `chat.`), so a wildcard record `*.<domain>` pointing at
  the proxy and a wildcard certificate for `*.<domain>` cover them all. Give the installation a sub-domain of its own
  (`FORS_DOMAIN=ai.example.se`, the record `*.ai.example.se`) and the wildcard touches none of your other names.
  The services are not served under paths of one name (`example.se/admin`): each keeps a host name of its own.
- The **embedding and chat models** on the gateway, EU-hosted for now.
- **Open WebUI, the chat for users, is optional** and not part of the first deploy: an installation that only serves
  its API to your own applications never needs it. It takes one more client, host name and profile: *Adding Open
  WebUI*, below, at the first deploy or any time later.

## TLS proxy

With `proxy` in `COMPOSE_PROFILES` the stack runs `kalla-proxy`: nginx on `KALLA_PROXY_BIND:KALLA_PROXY_PORT`
(`0.0.0.0:443`) in front of all five host names, with the routes and body sizes of production-setup.md. It re-encrypts
to the services and verifies them against their internal CAs, so nothing else needs to be published.

1. On the host, put one certificate for every name (four; five with Open WebUI; SAN or wildcard) in a directory, as
   `tls.crt` (with its chain) and `tls.key`, readable by uid 101 (`chown 101 tls.key && chmod 0400 tls.key`), and set
   `KALLA_PROXY_CERTS_DIR` to it (default `/etc/kalla/proxy-certs`). Without it `kalla-proxy` doesn't start.
2. Give each service a host name of its own. `FORS_DOMAIN` names them all: the gateway API `llm.<domain>`, the gateway's
   admin `llm-admin.<domain>`, kalla-api `rag.<domain>`, its admin `rag-admin.<domain>` and, with the profile
   `openwebui`, Open WebUI `chat.<domain>` (`FORS_GATEWAY_HOST`, `FORS_ADMIN_HOST`, `KALLA_API_HOST`, `KALLA_ADMIN_HOST`
   and `KALLA_OPENWEBUI_HOST` override one each). A name shared with another service gets no route, and
   `kalla-bootstrap`'s checklist says which. The public URLs are then plain `https://<host>`, which is their default:
   leave `FORS_GATEWAY_PUBLIC_URL`, `FORS_ADMIN_PUBLIC_URL` and `KALLA_API_PUBLIC_URL` unset (the OIDC redirect URIs
   have no port).
3. Bind the other published ports to loopback (`FORS_GATEWAY_BIND`, `FORS_ADMIN_BIND`, `KALLA_API_BIND`,
   `KALLA_ADMIN_BIND` = `127.0.0.1`), so only the proxy is reachable.
4. After the first deploy, list the proxy as a trusted proxy in both admins (the gateway's *Settings → Trusted proxies*,
   Källa's *Settings → Network*): its address on the stack's `edge` and `kalla-edge` networks (Portainer: *Networks*),
   or the clients' addresses are the proxy's.

**Renewing the certificate:** replace both files and restart `kalla-proxy` (*Containers*, select, *Restart*).

## Internal certificates

`kalla-bootstrap` keeps Källa's internal CA (10 years) and the service certificates (825 days) in `kalla-certs`. On
every deploy it re-issues a service certificate that expires within 30 days, and the checklist at the end of its log:

- says **restart `kalla-postgres` `kalla-parser`** after re-issuing theirs (*Containers*, select, *Restart*). They read
  their certificates only at start, and a stack update recreates neither when its configuration is unchanged. kalla-api,
  kalla-admin and kalla-worker serve theirs through Kestrel, which watches the files; if a client still sees the old
  certificate, restart those too. Without the restart Postgres keeps serving the old certificate, and once it
  expires every service's database connection fails.
- names **every certificate that expires within 60 days**. For a service certificate, update the stack once fewer than
  30 days remain (nothing needs to change): `kalla-bootstrap` then re-issues it.

The same checklist names **every variable the stack still sets that this version no longer reads**, with what
replaced it (*… is set and no longer read (…): remove it from the stack's variables*). Such a variable has no effect;
Home in the admin UI shows platform admins the same names until they are removed and the stack is updated.

The checklist is written only when the stack is deployed. Update the stack at least once a year, or, with a shell on
the host, run `deploy/host/cert-expiry.sh --certs-dir /var/lib/docker/volumes/<stack>_kalla-certs/_data` as root daily
(cron or a systemd timer): it names each certificate that expires within 60 days and then exits non-zero.

**Replacing the CA** (the checklist names it 60 days before it expires): delete `ca.pem` and `ca.key` in `kalla-certs`
(`docker run --rm -v <stack>_kalla-certs:/c alpine rm /c/ca.pem /c/ca.key`) and update the stack. `kalla-bootstrap`
creates a new CA and re-issues every service certificate; then restart every Källa service and `kalla-proxy`, which
read the CA only at start.

## First deploy

1. **Create the stack.** *Stacks → Add stack*, a name you will keep (the volumes are found by it), *Web editor*: paste
   the file.
2. **Variables:** *Environment variables → Load variables from .env file* with
   `deploy/portainer/stack.env.example` (in the release bundle), then replace the one value its
   comments mark CHANGE, your domain. It is not a secret:

   ```text
   FORS_DOMAIN=example.se        # llm., llm-admin., rag. and rag-admin.example.se
   ```

   `FORS_DOMAIN` gives the host names: the gateway API `llm.<domain>` (its public URL `https://llm.<domain>`), the
   gateway's admin `llm-admin.<domain>`, kalla-api `rag.<domain>` (its public URL `https://rag.<domain>`) and Källa's
   admin `rag-admin.<domain>`. To use another name for one, set `FORS_GATEWAY_HOST`,
   `FORS_ADMIN_HOST`, `KALLA_API_HOST` or `KALLA_ADMIN_HOST`; for a public address with a
   port, `FORS_GATEWAY_PUBLIC_URL`, `FORS_ADMIN_PUBLIC_URL` (Källa's admin links to the gateway's admin there) or
   `KALLA_API_PUBLIC_URL`. The file lists each, commented out. A stack that sets the names and no `FORS_DOMAIN` works
   as before: it needs `FORS_GATEWAY_HOST` and `KALLA_API_HOST` then, and Källa's admin shares kalla-api's name unless
   `KALLA_ADMIN_HOST` is set. `COMPOSE_PROFILES=clamav` (the malware scan) is already in the file; Open WebUI is one
   more profile (*Adding Open WebUI*).

   Leave `FORS_INTEGRATION_MANIFEST` unset (the file has it commented out) and keep `FORS_INTEGRATION_API_URL` as the
   file has it. The stack file then gives the gateway its default manifest,
   `deploy/portainer/integration-manifest.json`: the gateway creates the integration `Kalla` and its three credential
   keys, and hands kalla-admin the Integration API's address. The manifest names no owner, so the gateway places the
   integration in a team and a department of its own, both named `Kalla` with the code `kalla` (a team that already has
   the code `kalla` is used instead). You move it to your own team in step 7. Two other choices:
   - **Your own team at once:** set `FORS_INTEGRATION_MANIFEST` to the default manifest on one line, with an `"owner"`
     in `"integration"`: `{"teamCode":…,"teamName":…,"departmentCode":…,"departmentName":…}`. The team is found by
     `teamCode`; when it doesn't exist, it is created in the department whose cost centre code is `departmentCode`
     (created too when absent).
   - **No integration from the stack:** set `FORS_INTEGRATION_MANIFEST` with an empty value. Nothing is created; issue
     the keys by hand (step 8).

   The other optional variables (ports, binds, groups, the gateway's settings) are in the file's header. Sign-in is not
   a variable: you set it up in steps 4 and 5. To set it in the stack instead, see *Declaring sign-in instead* below.
3. **Deploy the stack.** The one-shot `bootstrap` (the gateway's) and `kalla-bootstrap` create the internal CAs,
   certificates and secrets in the volumes; both databases are created and migrated; the gateway's `migrations` creates
   the integration `Kalla` and its keys `rag-api`, `rag-admin` and `rag-worker` from the manifest and writes their
   secrets to the volume `<stack>_integration-secrets`, from which `kalla-bootstrap` gives each service its key; the
   services start. With the default manifest, `migrations`' log has the warning `Integration 'Kalla' names no owner in
   the manifest, so it is placed in the team 'Kalla' (code 'kalla') …` (step 7 moves it). **The end of
   `kalla-bootstrap`'s log lists what is still missing** (example values left in, Open WebUI's settings); it is printed
   again on every deploy, until it says every setting it checks is in place. Its last lines point at the setup wizard on
   every deploy, since `kalla-bootstrap` can't see whether setup is done: skip that when you can already sign in. The
   end of the gateway's `bootstrap` log does the same for the gateway's wizard: `bootstrap: sign-in to the admin console
   is set in the setup wizard: https://llm-admin.example.se:9443/setup …`.
4. **Set up the gateway's sign-in first.** With no `FORS_OIDC_AUTHORITY` in the stack, the gateway's admin opens its own
   setup wizard on its first start and prints a setup code. Do it before Källa's: kalla-admin's wizard then offers the
   provider address you save here.
   - **Find the code:** *Containers → adminapi → Logs*, the line
     `adminapi: setup mode is open until 2026-11-20 14:05 UTC. Setup code: XXXXX-XXXXX-XXXXX-XXXXX-XXXXXX`. It is valid
     for one hour and is worth a gateway admin while setup is open: its holder chooses the gateway's sign-in provider.
     If the hour ends before you finish, restart adminapi: a setup that was never finished opens again with a new code.
   - **Open** `https://llm-admin.<domain>/setup` (with `:9443` when no proxy is in front) and enter the code.
   - **The wizard** shows the redirect URI and the post-logout redirect URI to register on the `fors-admin` client, then
     takes the provider address, the client ID (default `fors-admin`), the client secret (none for a public client) and,
     under *Claims and scopes*, the claim names. **Test sign-in** opens the provider in a window of its own: sign in
     there. **Save and close setup** is offered only after a passed test by someone who comes out as `gateway-admin`
     (the role in the token, or a group in `FORS_OIDC_GROUPS_GATEWAY_ADMIN`).

   The gateway's own steps and failure cases are in
   [its runbook](https://github.com/thekim1/fors/blob/main/docs/runbook.md), *First start without an authority: the
   setup wizard*.
5. **Set up Källa's sign-in.** kalla-admin opens its setup wizard on the first start and prints a setup code.
   - **Find the code:** *Containers → kalla-admin → Logs*, the line
     `kalla-admin: setup mode is open until 2026-11-20 14:05 UTC. Setup code: XXXXX-XXXXX-XXXXX-XXXXX-XXXXXX`. The code
     is valid for one hour. Treat it like a password: whoever holds it chooses the sign-in provider while setup is open.
     If the hour ends before you finish, restart kalla-admin (*Containers*, select, *Restart*): a setup that was never
     finished opens again with a new code.
   - **Open** `https://rag-admin.<domain>/setup`, at the public address users will use, enter the code and follow the
     wizard as [sign-in](keycloak.md#set-up-sign-in-in-the-setup-wizard) says, from its step 3. In this stack the
     wizard fills in the provider address you saved in step 4; where the stack sets `FORS_OIDC_AUTHORITY` (or
     `KALLA_OIDC_AUTHORITY`), the address is locked instead. *Finish* needs a test sign-in by a platform admin (the
     role `rag-platform-admin`, or a group named in `KALLA_OIDC_GROUPS_PLATFORM_ADMIN`).

   After *Finish* setup is closed: the sign-in provider, client and secret change only after a re-open (*Opening the
   setup wizard again*), never from an admin session.
6. **Open WebUI is not part of this path.** To give users the chat, now or later: *Adding Open WebUI*, below.
7. **In the gateway's admin**, as a gateway admin ([production-setup.md](production-setup.md#gateway-credential-keys)
   has every field): **move the integration to your own team** (skip it if your manifest names an owner): *Access →
   Integrations → Kalla*, *Edit*, the owner team. The team must be active, in an active department. Every credential key
   of the integration that is not revoked moves with it; usage already recorded stays with the team `kalla`, and the new
   team's budgets count the keys from the move on. Then, under *Access → Integrations → Kalla*, check the three
   credential keys (residencies `OnPrem` and `Eu`: Källa's ceiling while there is no on-prem model hardware), then
   create the **assigned keys** the assistants and knowledge bases will run on, one or more per department, in the
   integration with role *Assigned*. The manifest never changes a key that exists: change one here. **Rotate** a
   credential key here (with a grace period), then delete its file `Kalla/rag-<service>` in
   `<stack>_integration-secrets` and update the stack; the gateway writes the new secret and the service picks it up
   within seconds.
8. **Keys issued by hand instead** (`FORS_INTEGRATION_MANIFEST` set empty, or the gateway runs elsewhere): create the
   integration `Kalla` and the three credential keys as production-setup.md says, set `KALLA_API_GATEWAY_KEY`,
   `KALLA_ADMIN_GATEWAY_KEY` and `KALLA_WORKER_GATEWAY_KEY` (set, a variable wins over the manifest's key) and
   update the stack. The services pick them up within seconds. **Address list** of a credential key: the services reach
   the gateway over the stack's internal network `llm`, whose subnet Docker chose
   (`docker network inspect <stack>_llm`); allow that subnet, or leave the list empty.
9. **Check** in Källa's admin (`https://rag-admin.example.se`): *Models* (side menu) shows the gateway's
   version and features with `act-as-key`, a recent organisation sync without a *degraded* reason, and the models.
   Then **create the embedding profile** (*Home* asks for it until one exists): *Models → Embedding profiles → Create
   profile*, pick the gateway's embedding model. The ceiling and the input limit come from the model; the test
   embedding measures its dimensions (or tick *Send dimensions* and give the size, for a model such as
   `text-embedding-3-large` that shortens its vectors) and is stored as the profile's canary. Every Källa credential key
   must allow the model. The first profile is the default, which new knowledge bases use.
10. **First content:** follow *Get started* on Källa's *Home* (a knowledge base, a source, the first fetch, test
    questions, an assistant). Your applications call kalla-api with an app and its key from *Apps and keys*.
11. **Escrow the keys** on the Docker host, with `escrow-keys.sh` from the release bundle (`deploy/`): one set with
    everything a restored database needs that no backup holds. What it holds and how to keep it:
    [backup and restore](backup-and-restore.md#key-escrow).

    ```bash
    sudo deploy/escrow-keys.sh --project <stack> /media/<escrow>
    sudo deploy/escrow-keys.sh --project <stack> --verify /media/<escrow>     # PASS
    ```

    The set holds the gateway's two keys too: its pepper and its Data Protection certificate (which protects the
    client secret its wizard stored and the credential keys it gives Källa). Backups: *Backup and restore*, below.

Then the knowledge bases and assistants: each gets one of its department's assigned keys; a published assistant
must have one once the gateway acts as keys.

### Declaring sign-in instead

A value set in the stack is the deployment's: it wins, and the wizard shows it locked (*Set by the deployment*). An
empty variable counts as unset. The gateway counts its setup as done at its first start when the stack sets
`FORS_OIDC_AUTHORITY`; kalla-admin, when the stack sets an authority and a client secret. Then that wizard never opens,
and a re-open shows those values locked.

- **The gateway:** `FORS_OIDC_AUTHORITY` declares the provider of the gateway's admin and keeps the gateway's wizard
  closed. It is kalla-admin's provider too, locked in both wizards, unless `KALLA_OIDC_AUTHORITY` names another one for
  kalla-admin. Optionally `FORS_OIDC_CLIENT_ID` (default `fors-admin`) and, for a confidential client,
  `FORS_OIDC_CLIENT_SECRET`: the gateway's `bootstrap` writes the secret only together with the authority, and without
  one its log says `bootstrap: FORS_OIDC_CLIENT_SECRET is left out: it is used only with FORS_OIDC_AUTHORITY. …`. The
  claim names (`FORS_OIDC_ROLE_CLAIM` and the others in the file's header) lock their fields in the gateway's wizard
  when set.
- **kalla-admin:** `FORS_OIDC_AUTHORITY` (or `KALLA_OIDC_AUTHORITY` for another provider than the gateway's) and
  `KALLA_OIDC_CLIENT_SECRET`; optionally `KALLA_OIDC_CLIENT_ID` (default `kalla-admin`) and the token's shape:
  `KALLA_OIDC_ROLE_CLAIM`, `_DEPARTMENT_CLAIM`, `_TEAM_CLAIM`, `_GROUP_CLAIM`, `_EXTRA_SCOPE`, `_TENANT_ID` (Entra ID)
  and `_REFUSE_GUESTS` (`true` or `false`). The secret and refusing guests reach kalla-admin as files that
  `kalla-bootstrap` writes on every deploy (and removes when the variable is emptied).
- **Open WebUI:** `KALLA_OPENWEBUI_OIDC_CLIENT_SECRET`, and only to change the defaults
  `KALLA_OPENWEBUI_OIDC_CLIENT_ID`, `KALLA_OPENWEBUI_OIDC_PROVIDER_URL` and `KALLA_OPENWEBUI_OIDC_PROVIDER_NAME`.

The stack's variables are readable by everyone who may edit the stack; the wizards keep the secrets encrypted in the
databases instead.

## Adding Open WebUI

Open WebUI is the chat for users. It is optional: without the profile `openwebui` the stack creates nothing for it (no
secrets, no client in Källa's admin, no `chat.` host name in the TLS proxy) and Källa's admin has no Open WebUI
step in its setup wizard. The steps are the same at a first deploy and on a running installation.

1. **At the sign-in provider,** create the client `open-webui` (confidential, code flow, no PKCE) with the redirect URI
   `https://chat.<domain>/oauth/oidc/login/callback`.
2. **A host name and its certificate:** `chat.<domain>` under `FORS_DOMAIN`, or `KALLA_OPENWEBUI_HOST` for another
   name. With the stack's TLS proxy the certificate in `KALLA_PROXY_CERTS_DIR` must cover that name too; with your
   own proxy, route the name to `KALLA_OPENWEBUI_BIND` (`127.0.0.1`) `:` `KALLA_OPENWEBUI_PORT` (`3000`), plain
   HTTP.
3. **Add the profile:** `COMPOSE_PROFILES=clamav,openwebui` (keep the profiles you have), and update the stack.
   `kalla-bootstrap` generates Open WebUI's secrets and its key for kalla-api, `kalla-migrate` registers it as the
   deployment's own client, and `kalla-openwebui` starts. With the TLS proxy on, restart `kalla-proxy` so it reads the
   new block.
4. **Its sign-in** is the setup wizard's *Open WebUI* step. At a first deploy it comes after the sign-in test. On a
   running installation setup is closed: open it again (*Opening the setup wizard again*), or declare the secret in
   the stack (`KALLA_OPENWEBUI_OIDC_CLIENT_SECRET`, *Declaring sign-in instead*).
   Open WebUI asks kalla-api for its sign-in settings when it starts, and
   restarts by itself within a minute when they change. Its provider defaults to kalla-admin's authority's
   `/.well-known/openid-configuration` and its client to `open-webui` (the wizard shows the redirect URI with a copy
   button). The step takes the client secret (leave the provider address empty to
   follow the admin's provider) and **Check** asks the provider whether it accepts the client: *accepted*, *refused*
   (a wrong client id or secret), or *could not be verified* (then a wrong secret shows when the first user signs in;
   saving is still allowed). **Save**, or **Skip for now** and open setup again later. Without a secret Open WebUI
   signs in as a public client (PKCE). Its log says what it started with:
   `kalla-openwebui: starting with OIDC sign-in from kalla-api's sign-in settings`.
5. **Choose its assistants:** Open WebUI connects by itself. Its client is shown in Källa's admin under *Apps and
   keys* as *Managed by the deployment*; open it there to choose the assistants it offers (an assistant's *Who can use
   it* works too). Users sign in through OIDC and get the role `user`.
6. **The feedback import** (thumbs, score and reason into Källa) needs nothing: the one-shot `kalla-openwebui-setup`
   mints the feedback service account's key once Open WebUI runs (password sign-in stays off) and keeps it while it
   works, and kalla-api finds Open WebUI in the stack by itself. Its log says *minted* or *kept*. A new key: delete
   `kalla-secrets/openwebui-feedback/OpenWebUi__AdminApiKey` and update the stack.

**Taking it out again:** remove `openwebui` from `COMPOSE_PROFILES`, update the stack and remove the stopped
`kalla-openwebui` container. Its store (the volume `kalla-openwebui-data`) and its keys stay for the next time; the
managed client stays in *Apps and keys* with its key, unused: `kalla-migrate` touches it only while the profile is on,
and kalla-api accepts no Open WebUI user without the profile.

## Tools

The hosted MCP servers `kalla-mcp-kommun` (the mock fee calculator) and `kalla-mcp-evenemang` (the municipality's
holiday calendar) are optional, like Open WebUI: they run with the profiles `mcp` and `mcp-evenemang` in
`COMPOSE_PROFILES`, with the stack variables `KALLA_OIDC_AUTHORITY` (or the gateway's `FORS_OIDC_AUTHORITY`) and
`KALLA_TOOLS_CLIENT_SECRET`, or on Entra the certificate in the `kalla-certs` volume. The steps, registering them and
taking them out again: [tools](tools.md#portainer).

## Backup and restore

The stack has no WAL archiving (pgBackRest's continuous copy of the database's changes) and no backup timer. On the
Docker host, from the release bundle's `deploy/`:

```bash
sudo deploy/backup-stack.sh --project <stack> --to /srv/backups/kalla
```

dumps Källa's and the gateway's databases and copies the uploaded files; schedule it with cron or a systemd timer. With
the escrow set of *First deploy* step 11, `deploy/restore-stack.sh` restores a backup into a new stack: the keys first,
then the stack deployed at the backup's release, then the databases and the uploads. Open WebUI's chats are not in the
backup. The steps, a cron example and the checks: [backup and restore](backup-and-restore.md#the-portainer-stack).
Before a restore, remove `KALLA_SETUP_REOPEN` and `FORS_SETUP_REOPEN` (*Opening the setup wizard again*).

## Upgrade

**From 0.9.1 or later** the update is short. Releases in between need not be installed; the upgrade guide's sections
say what each one adds to do by hand.

1. Read this release's section of the [upgrade guide](upgrade-guide.md), and those of the releases in between.
2. Paste the release's `compose.portainer.yaml` asset over the stack's file, and keep your variables.
3. *Update the stack* with *Re-pull image and redeploy*.
   A release whose notes say *Database image: new* restarts `kalla-postgres` here, a short outage of every service. The
   one-shot `kalla-roles` then updates the database's vector extension (pgvector) before the migrations: no console and no
   SQL. The last line of its log names the version.
4. With the profile `proxy`, restart `kalla-proxy` (*Containers*, select it, *Restart*): it reads the configuration
   `kalla-bootstrap` rewrites only at start.

**Check it worked:** the end of `kalla-bootstrap`'s log lists what is still missing and every variable the stack sets
that this version no longer reads (*Internal certificates*, above), and *Models* in Källa's admin shows the gateway's
version and a recent organisation sync.

**From 0.5.x to 0.9.0** it takes two updates: first to `v0.14.1`, then to this release. This release's gateway (Fors
0.16.0) no longer converts a stack from before the rename to Källa and Fors; the one in `v0.14.1` does.

1. Update to `v0.14.1` with that release's `compose.portainer.yaml`. From 0.9.0, as above. From 0.5.x to 0.8.x, rename
   the stack's variables first, as [this page at `v0.12.0`, *Upgrade*](https://github.com/thekim1/kalla/blob/v0.12.0/docs/portainer.md#upgrade)
   says, with `v0.14.1`'s file in place of that release's.
2. Check that Källa answers, and replace the gateway keys from before the rename as the
   [upgrade guide](upgrade-guide.md) says: they stop working in the next step.
3. Update to this release, as above.

## Upgrade from before 0.5.0

First to 0.5.1, with the steps and the stack file of that time:
[*Upgrade from 0.2.0–0.4.0* in this page at `v0.7.0`](https://github.com/thekim1/kalla/blob/v0.7.0/docs/portainer.md#upgrade-from-020040)
and the `v0.5.1` release's `compose.portainer.yaml`. Then *Upgrade*, above.

## Opening the setup wizard again

Set `KALLA_SETUP_REOPEN` to a new value (for example today's date) and update the stack; kalla-admin then prints a new
setup code in its log (*Containers → kalla-admin → Logs*). The rest of the procedure, and what to do before restoring a
database, is in [sign-in](keycloak.md#opening-the-setup-wizard-again). Values the stack sets stay locked in the wizard;
to change one, change the variable.

**The gateway's wizard** re-opens the same way with its own variable: set `FORS_SETUP_REOPEN` to a new value and update
the stack; `adminapi` prints a new setup code in its log, valid for an hour, for `https://llm-admin.<domain>/setup`.
The gateway's current sign-in keeps working meanwhile, and values the stack sets stay locked. Empty `FORS_SETUP_REOPEN`
before restoring the gateway's database. `KALLA_SETUP_REOPEN` opens only Källa's wizard, `FORS_SETUP_REOPEN` only
the gateway's.

## When something fails

| Symptom | Look at |
|---|---|
| The stack won't deploy: `pull access denied` for `ghcr.io/thekim1/...` | the image names (`kalla/*` and `fors/*` are public); an expired login on the host (`docker logout ghcr.io`) |
| `kalla-bootstrap` exits non-zero | its log; `the gateway's CA is missing` means the gateway's `bootstrap` didn't run first (keep the stack name) |
| `kalla-roles` exits non-zero, `kalla-migrate` and Källa's services wait | its log (`psql`'s error). It renames database roles from before the rename to Källa (nothing on a later update) and updates the vector extension. *kalla-postgres runs an image with pgvector …*: `kalla-postgres` was not recreated from the new image; update the stack again with *Re-pull image and redeploy*. On an upgrade from 0.8.x or earlier, [this page at `v0.12.0`](https://github.com/thekim1/kalla/blob/v0.12.0/docs/portainer.md#upgrade), *If `kalla-roles` fails* |
| Källa's services log `gateway_key_missing` or the gateway answers `401` | the three `KALLA_*_GATEWAY_KEY` variables and `kalla-bootstrap`'s checklist; update the stack. A key that begins with `ume-sk-` no longer works: rotate it (*First deploy* step 7) |
| The gateway answers `403` to Källa | the credential key's address list (the `llm` subnet) and its integration role *Credential* |
| *Models* shows `degraded` or `scope_missing` | `organisation.read` (and `usage.read` for the read-back) on the admin's credential key |
| Uploads wait with `clamav.unavailable` | `clamav` in `COMPOSE_PROFILES`, `kalla-clamav` healthy (its first signature download takes minutes) |
| `kalla-openwebui` restarts | its log: a restart after *sign-in settings changed* is expected; otherwise the wrapper's secret files in `kalla-secrets/openwebui/`, the CA bundle, write access to its volume |
| Open WebUI lists no models | *Apps and keys*: the Open WebUI app managed by the deployment offers assistants, and they are published; `kalla-migrate`'s log names the client |
| No setup code in `adminapi`'s log | The stack sets `FORS_OIDC_AUTHORITY` (the gateway's `bootstrap` log says sign-in *is declared by the stack's variables*), or the gateway's setup is done already (to change it, a new `FORS_SETUP_REOPEN` value) |
| Källa's wizard suggests no provider address and links to the gateway's wizard | The gateway's setup isn't finished (*First deploy* step 4), or kalla-admin hasn't read the gateway's context since: it reads it with its credential key, so check `kalla-bootstrap`'s checklist for a missing key. Or type the address |
| No setup code in kalla-admin's log | Setup is done already (sign in; to change sign-in, re-open). Or the stack declares an authority and `KALLA_OIDC_CLIENT_SECRET` (the log says *The deployment declares the sign-in*), or a placeholder such as `CHANGE` is left in that variable (`kalla-bootstrap`'s checklist names it). Or the log says *the setup secret (Setup__Secret …) is missing*: update the stack, so `kalla-bootstrap` writes it, then restart kalla-admin. *The settings row is missing*: `kalla-migrate` didn't complete (its log) |
| The wizard says *Too many attempts* | More than 20 wrong codes a minute reached kalla-admin. The right code still works at once: paste it again, exactly. If it wasn't you, someone is guessing: security event 6009 has the address ([security-events.md](security-events.md)) |
| *The setup window has ended* | The hour is over. Setup never finished: restart kalla-admin for a new code. After a finished setup: a new `KALLA_SETUP_REOPEN` value |
| The test sign-in fails: the provider can't be reached, or its certificate isn't trusted | kalla-admin itself fetches the provider's discovery document: the address (the issuer, `https`), DNS and firewalls from the VM, and that kalla-admin trusts the provider's certificate |
| The provider's own page says the redirect URI is invalid | Register the wizard's redirect URI (step *Addresses*) on the client exactly, with the host name you opened the wizard at |
| The test sign-in fails at the token (*The provider refused kalla-admin’s sign-in request*) | A wrong client secret or client ID, or a public client tested with a secret (leave the field empty) |
| The test passed, but *Finish* stays off: *not a platform admin* | Give the person the role `rag-platform-admin` at the provider, or name one of their groups in `KALLA_OIDC_GROUPS_PLATFORM_ADMIN` and update the stack; then test again |
| After setup the sign-in page says sign-in is not set up | No usable authority, or a stored secret that can't be read (a different `data-protection.pfx`): re-open and enter the values again, or declare them in the stack (*Declaring sign-in instead*) and update it |
| Open WebUI shows no sign-in button | `kalla-openwebui`'s log: *kalla-api did not answer within 60 s* (kalla-api down or unreachable from the wrapper: it asks again every minute and restarts Open WebUI once it answers), or *no sign-in settings yet* (no provider: kalla-admin has no authority yet) |
