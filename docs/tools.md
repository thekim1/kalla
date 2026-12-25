# Tools: hosted MCP servers and `/mcp`

How assistants call tools on the MCP servers Källa hosts, and how AI tools search Källa's knowledge over its own
`/mcp`: deploying the hosted servers on each target, their sign-in, registering them in the admin UI, approvals, grants,
drift, and operating them.

**For:** the operator who deploys a hosted server, the platform admin who registers and approves its tools, and a
tool's system owner.
**Before you start:** a host installed as in the [production setup](production-setup.md), [Portainer](portainer.md) or
[Kubernetes](kubernetes.md), with the sign-in provider **declared** by the deployment (`--oidc-authority`, the
variable `KALLA_OIDC_AUTHORITY`): a provider set only in the setup wizard is not enough, since both directions check
tokens against it ([sign-in](keycloak.md)). `dc` below stands for `docker compose --env-file /etc/kalla/.env`, run from
the directory that holds `deploy/`.

Contents: *What tools are* · *The hosted servers' parts* · *The holiday calendar's server* · *The tool identity's
sign-in* · *Compose* · *Portainer* · *Kubernetes* · *Registering a server* · *Approvals and grants* · *Links in the
answer* · *Planned changes and drift* · *The certificate of the tool identity (Entra)* · *`/mcp` for MCP clients* ·
*Operating it* · *When something fails*.

## What tools are

A **tool** is a function an assistant's model may call while it answers, such as a fee calculation, offered by an MCP
server (the Model Context Protocol). The **tool hub** inside kalla-api (chat) and kalla-admin (registration, discovery,
drift checks, the test panel) calls the server as the tool identity **`kalla-tools`**. An editor links a tool to an
assistant directly (its *Build* tab) or through a skill, and any tool switches the assistant to answering with tools.
Nothing a server offers is callable before its definition is approved by two people, the tool is allowed, and it is
granted to the assistant's department. Tools only read: a tool that does not mark itself read-only cannot be approved.

Källa hosts two servers. Neither runs until you ask for it, and each works without the other:

| Server | Compose profile | Tools | Prefix for models |
|---|---|---|---|
| **`kalla-mcp-kommun`** | `mcp` | the mock fee calculator: sample data, marked so in every result | `kommun` |
| **`kalla-mcp-evenemang`** | `mcp-evenemang` | `search_events`: the activities of the municipality's holiday calendar (*The holiday calendar's server*, below) | `evenemang` |

The other direction is **`/mcp`**: kalla-api serves Källa's knowledge to AI tools that sign in as a user (*`/mcp` for
MCP clients*, below).

## The hosted servers' parts

- **Network.** A hosted server is on the internal network `mcp` with kalla-api and kalla-admin only, never the worker,
  and the hub calls a server only at an address inside that network's subnet (`Tools__HostedNetworks__0`). The subnet is
  fixed, `10.217.17.0/24`, outside Docker's default address pools (172.17-31.x, 192.168.x). Each has an egress network
  of its own, `mcp-kommun-egress` and `mcp-evenemang-egress`, for the sign-in provider (its keys) and the OTLP endpoint,
  and for `kalla-mcp-evenemang` the host of the calendar's page; with `--hardened` the host firewall holds it to those
  ([network and ports](network-and-ports.md#31-per-docker-network)).
- **Resources.** Zone `tools-hosted`: 0.5 CPU, 384 MB, CPU weight 256, for each.
- **Tokens.** The hub asks the sign-in provider for a client-credentials token as `kalla-tools`, for one server's
  audience; the server accepts only those, with the role `Tools.Invoke`. Only kalla-api and kalla-admin get the tool
  identity's credential, never the worker.
- **The images.** The release pins them like the others; one built from a clone is set with `KALLA_MCP_KOMMUN_IMAGE` or
  `KALLA_MCP_EVENEMANG_IMAGE` ([production setup](production-setup.md#1-files-and-images)).
- **The audit key.** `kalla-bootstrap` generates the tool-call audit key (`Security__ToolAuditKey` of kalla-api and
  kalla-admin, the key of the arguments' HMAC in the tool-call audit) once, with or without the profile. Nothing to do.

## The holiday calendar's server

`kalla-mcp-evenemang` answers questions such as *what can the children do on Saturday?* from a municipality's holiday
calendar on the web. It covers **holiday activities only**, not everything that happens in the municipality, and every
result says so, with the calendar's first and last day. It is written for one calendar, the default of
`KALLA_EVENTS_URL` in `deploy/compose.rag.yaml`, and reads only a page of the same form.

- **What it fetches.** One web page, with one plain `GET`, when it starts and then every hour; it reads the calendar
  that is embedded in the page and keeps the last good copy in memory. A question never starts a request, and nothing of
  a question leaves the server. It follows no redirect and uses no proxy, so it needs a direct way to the page's host on
  443. The page's certificate must verify against the public certificate authorities or one of yours in the trust
  directory.
- **Another address.** `KALLA_EVENTS_URL` (on Kubernetes `Events__SourceUrl`), only when the page moves: an `https`
  address. With `--hardened` the host firewall opens the address's host, so start `rag-firewall.service` after a change.
- **Text from outside.** Organisers write the events. The server turns them into plain text, shortens them, masks e-mail
  addresses and phone numbers, and returns a link only to alltomvasterbotten.se. Register it with *Returns text written
  by others* on, so that a model gets the text marked as somebody else's.
- **When the page can't be read,** the last good copy goes on answering. After 6 hours every answer says when the
  calendar was fetched and that it may have changed. After 72 hours, or when nothing has been read since the start, the
  tool answers that the calendar can't be read and points to the page. A page that has changed its form is refused as a
  whole, so a redesign shows as old data, never as wrong data. A list that suddenly has no coming events is believed
  only when the next fetch says the same.
- **The alarm.** Källa's pages show whether the server answers, not how old its data is. Alert on its two metrics,
  `rag.mcp.events.age` above 6 hours and no `rag.mcp.events.fetch` with `outcome` `ok` for some hours
  ([runbook](runbook.md#alerting)). Without them: `dc logs kalla-mcp-evenemang` has a line for every fetch, with the
  reason when the page was not taken. The server stays healthy meanwhile, so nothing restarts it: a restart would lose
  the copy.

**The page's general text** (free hours in the sports halls, how an organiser adds an event) is not in the tool. For
that, add the page as a website source of its own, with two settings:

- *Fetch pages with* **HTTP**, not a browser: over HTTP the events stay inside a script and out of the knowledge base.
  In a browser they become passages with cut texts and dates without a year, which are soon old.
- the page's host among the municipality's own (`municipalHosts` in the crawl settings, such as `*.example.se`). The
  page asks search engines not to index it, and the crawler skips such a page on any other host.

## The tool identity's sign-in

- **Keycloak** (the shared realm, or a standalone one): the realm additions `rag-additions.tools.json` create
  `kalla-tools` and, for each hosted server, its client, its role and its client scope, with a secret you choose; the
  steps are in [sign-in](keycloak.md#tools). The same secret goes into Källa as `KALLA_TOOLS_CLIENT_SECRET` (below, per
  target); `kalla-bootstrap` writes it as the secret file `Tools__ClientSecret` of kalla-api and kalla-admin, and
  removes it when the variable is emptied. A Keycloak client secret has no expiry; a new one is changed in both places.
- **Entra ID**: the registrations `kalla-tools` (with a certificate), `kalla-mcp-kommun` and `kalla-mcp-evenemang` (app
  role `Tools.Invoke` assigned to `kalla-tools`) are Bicep in the repository's `infra/entra/tools.bicep`, applied after
  IT's approval. The certificate with its private key, as PKCS #12 without a password, is `kalla-tools-entra.pfx`, which
  the hub prefers to a client secret. Name the registrations with `KALLA_TOOLS_CLIENT_ID` (`kalla-tools`' application
  id), `KALLA_MCP_KOMMUN_AUDIENCE` and `KALLA_MCP_EVENEMANG_AUDIENCE` (each server's application id), and the tenant
  with `KALLA_OIDC_TENANT_ID`. The certificate expires: *The certificate of the tool identity (Entra)*, below.

## Compose

1. **The credential.** Keycloak: `--set-file KALLA_TOOLS_CLIENT_SECRET=FILE` with the realm's value. Entra: put
   `kalla-tools-entra.pfx` in your PKI directory (`--set KALLA_PKI_DIR=...`, the directory of your own listener
   certificates), from where `kalla-bootstrap` copies it to kalla-api and kalla-admin, and set
   `--set KALLA_TOOLS_CLIENT_ID=...`, `--set KALLA_MCP_KOMMUN_AUDIENCE=...`, `--set KALLA_MCP_EVENEMANG_AUDIENCE=...`
   and the tenant.
2. **The profile:** `init-deployment.sh --profiles clamav,mcp --oidc-authority URL` with your other profiles and the
   credential's options; for the holiday calendar `mcp-evenemang`, alone or beside `mcp`. Its first start issues a
   certificate, so with `ca.key` kept offline put it back in `kalla-certs` before that start.
   **With `--hardened`, start the firewall before `up`:** `sudo systemctl start rag-firewall.service` opens the
   calendar's host, and works before the server's network exists. Otherwise the first fetch is rejected and the next one
   comes 5 minutes later. Then `dc up -d --wait`; `kalla-bootstrap`'s checklist names a missing provider or credential.
3. **Register the server** (*Registering a server*, below).

If `up` stops with "Pool overlaps with other one on this address space", another network on the host has the `mcp`
network's range: choose a free /24 outside Docker's pools with `--set KALLA_MCP_SUBNET=10.217.18.0/24` and `up` again.

**Turning it off:** disable the server in the admin first, or its tools fail as unavailable and *Platform → Health*
shows it as unhealthy. Then the profile list without the server's profile, `dc up -d`, and `dc rm -sf kalla-mcp-kommun`
or `dc rm -sf kalla-mcp-evenemang`. The realm's rows, the registration and the certificate in `kalla-certs` stay for the
next time (delete `kalla-certs/mcp-evenemang` when there is none, or `cert-expiry.sh` names it once it expires).

## Portainer

1. **The sign-in provider declared:** `KALLA_OIDC_AUTHORITY` (or the gateway's `FORS_OIDC_AUTHORITY`).
2. **The credential.** Keycloak: the realm's value as `KALLA_TOOLS_CLIENT_SECRET` in the stack. Entra: the certificate
   in the `kalla-certs` volume's `api/` and `admin/` as `kalla-tools-entra.pfx`, and the variables
   `KALLA_TOOLS_CLIENT_ID`, `KALLA_MCP_KOMMUN_AUDIENCE` and `KALLA_MCP_EVENEMANG_AUDIENCE`.
3. **The profile:** `COMPOSE_PROFILES=clamav,mcp` (keep the profiles you have) and update the stack; for the holiday
   calendar `mcp-evenemang`, alone or beside `mcp`. Its first start issues a certificate, so with `ca.key` kept offline
   put it back in `kalla-certs` before that update. `kalla-bootstrap`'s log names what is still missing. The stack has
   no host firewall, so nothing in it restricts where `kalla-mcp-evenemang` can go: do that in your own.
4. **Register the server** (*Registering a server*, below).

A "Pool overlaps" error: set `KALLA_MCP_SUBNET` to a free /24 and update again. **Turning it off:** disable the server
in the admin, remove its profile from `COMPOSE_PROFILES`, update the stack and remove the server's container.

## Kubernetes

The servers are the components `components/mcp-kommun` and `components/mcp-evenemang`, one or both. Their
NetworkPolicies let only kalla-api and kalla-admin reach them on 8443, and let them out on 443 to any address (the
sign-in provider's keys, the calendar's page), since a NetworkPolicy knows no host names: hold them to those hosts in
your egress firewall. The steps are written for `mcp-kommun`; for the holiday calendar read `mcp-evenemang` in every
name.

1. `create-secrets.sh --mcp-kommun` (its certificate, `kalla-mcp-kommun-certs`; give the option on every later run too)
   and the tool identity's credential:
   `--tools-client-secret-file FILE` on Keycloak, or `--tools-certificate-file kalla-tools-entra.pfx` on Entra. Both go
   to kalla-api and kalla-admin only.
2. In the overlay: uncomment `- ../components/mcp-kommun`, set `Mcp__Authority` in `kalla-mcp-kommun-config` (on Entra
   also `Mcp__Audience` and `Mcp__TenantId`), and `Tools__HostedNetworks__0` in `kalla-api-config` and
   `kalla-admin-config`: the cluster's **Service CIDR** (kubeadm `10.96.0.0/12`, k3s `10.43.0.0/16`), since the hub
   calls a server only at an address inside it and the server's name resolves to its Service. On Entra also
   `Tools__ClientId`.
3. `deploy.sh`, then register the server (*Registering a server*, below).

## Registering a server

A platform admin works on the admin UI's *Tool servers* page (under *Build*); the admin API does the same
(`/api/tool-servers`, `/api/tool-definitions`, `/api/tools`; tag *Tool servers* in its OpenAPI document).

1. *Register server*, and fill in:
   - *Name*, and *Prefix for models* (the tools' prefix for the model, for example `kommun`);
   - *Address*: `https://kalla-mcp-kommun:8443/mcp` or `https://kalla-mcp-evenemang:8443/mcp`. It must resolve into the
     `mcp` network (`Tools:HostedNetworks`), or it is refused;
   - *Token scope*: the server's name, `kalla-mcp-kommun` or `kalla-mcp-evenemang` (Keycloak), or
     `api://<the server's name>/.default` (Entra);
   - *May receive conversations up to* and *Returns data up to* (information classes), *Runs at* (residency) and
     *Returns text written by others*;
   - *Owner department*, and the *System owners*: the object ids (`oid`) of the people who own the system behind the
     tools, one per line. They give the second approval.
2. On the server's page, *Test connection*: kalla-admin connects as `kalla-tools` and lists the tools without storing
   anything (two from `kalla-mcp-kommun`, one from `kalla-mcp-evenemang`). A failed test names the step (TLS, the token,
   `401` or `403` from the server, the transport).
3. *Discover tools*: every tool is stored as *Waiting for approval*.

**The values for `kalla-mcp-evenemang`:** *Prefix for models* `evenemang`; *May receive conversations up to*
**Internal**; *Returns data up to* **Public**; *Runs at* **Own servers**; *Returns text written by others* **on**.
Public and internal assistants can then both use it. For an app of the kind `integration` or `entra-app` a platform
admin must also raise the app's tool policy to `read`, as for any tool.

**From a script**, the same steps through the admin API as a platform admin: `POST /api/tool-servers` (the fields
above, with `auth` `client-credentials`), then `POST /api/tool-servers/{id}/test` and `/discover`; the approvals
`POST /api/tool-definitions/{id}/approvals` with `platform-admin` or `system-owner`; `PUT /api/tools/{id}` to allow a
tool and `PUT /api/tools/{id}/grants/{departmentId}` to grant it. A planned change is
`POST /api/tool-servers/{id}/pre-registrations`, *Check now* is `POST /api/tool-servers/{id}/check`, and the
observations are `GET /api/tool-observations`.

## Approvals and grants

1. **Two approvals.** Each tool's definition needs two approvals by two different people, from *Review* on the tool's
   row: *Approve as platform admin* (the security approval), after checking the description and schema (the drawer's
   heuristic warnings point at text that may read as instructions to a model) and confirming *I have checked that the
   tool only reads and changes nothing*; and *Approve as system owner* (the correctness approval), by a listed system
   owner.
2. **Allowed and granted.** *Access* on the tool's row: a platform admin ticks *Allowed* (only an approved tool that
   reads only can be allowed) and grants it to departments (*Grant to department*, or *Every department*), with
   optional *Calls per minute, all users* and *Calls per minute per user*.
3. **Linked.** An editor of a granted department links the tool to an assistant (*Add tool* on its *Build* tab) or to
   a skill.

Withdrawing an approval turns an approved tool off at once, and the assistants that use it lose it until it is
approved again.

## Links in the answer

Every answer is checked before it is delivered: a link or an address stays clickable only when it goes to an allowed
host (*Hosts answers may link to* under *Settings → Chat*), or is exactly the address of one of the documents found for
the question or one that a tool returned for it. Any other address shows as plain text, and a link to one leaves only
its text.

- **What counts as a tool's address:** an `https` address that is the value of a field named `url` in the tool's
  structured result (`structuredContent`). An address in a text, in a field with another name or in a result without
  structured content does not count. Neither does one that is longer than 2,048 characters, holds a user name or was cut
  off with the end of a long result. A structured result over 32 KB gives no links at all.
- **What passes:** exactly that address, character for character. One more character, another case or other
  percent-encoding makes it another address. A link whose text names another site than the one it leads to, or holds
  other characters than letters, digits and ordinary punctuation, leaves only its text. An address with `*` or `~`, or
  one that ends with punctuation, passes only as a link with a text, never written out.
- **For how long:** the answer in which the tool was called. A later answer in the same conversation shows the link only
  if a tool returns it again. An answer keeps the first 200 addresses.

**When you approve a tool**, look at every field named `url` in its result: the tool decides which addresses reach
residents, and Källa does not check where they lead. Don't approve a tool that puts one of its own arguments into such a
field, since the model, or a text it has read, could then choose the address. When you write a server, return a page's
address in `url`, and only addresses you would publish yourself.

## Planned changes and drift

**A planned change** (a release of the server with a changed tool): before deploying it, a system owner uploads the
new golden `tools/list` on the server's page (*Upload planned tools/list*, from the server's
`Contracts/tools.golden.json`), and one platform admin approves it. After the deploy, kalla-admin re-lists the server
every 30 seconds and moves the tool to the new definition when it sees it, without turning it off; *Check now* does so
at once. A release that changes no definition (new tariffs) needs nothing.

**Drift** (a definition the hub did not expect, an added or removed tool, or changed server instructions): the
process that saw it turns the tool off at once and emits security event **5012**. kalla-admin also re-lists every
active server every 15 minutes, and a connection in use is checked again at least every 5 minutes. The tool stays off
until it is approved again, by both approvers, from what the hub saw (*Seen by the tool hub* on the server's page).

## The certificate of the tool identity (Entra)

kalla-api and kalla-admin report the certificate in `/health/ready`: *degraded* within 30 days of its expiry, and
within 7 days *unhealthy*, so they stop being ready while any active server uses client credentials. Renew it in time:

1. Make a new certificate and add its public part to `kalla-tools` (the `toolsCertificate` parameters of
   `infra/entra/tools.bicep`, or by hand).
2. Put the new `kalla-tools-entra.pfx` where the first one went: the PKI directory (Compose), the `kalla-certs`
   volume's `api/` and `admin/` (Portainer), or `create-secrets.sh --tools-certificate-file` (Kubernetes).
3. Restart kalla-api and kalla-admin: on Compose `dc up -d` (the bootstrap copies it), then
   `dc restart kalla-api kalla-admin`; on Portainer restart the two containers; on Kubernetes
   `kubectl rollout restart deploy/kalla-api deploy/kalla-admin`.
4. Remove the old public key from the registration.

## `/mcp` for MCP clients

kalla-api serves `/mcp` (its role `mcp`, on by default) with two tools: `search_knowledge`, which returns ranked
passages with citations from the knowledge bases the caller may search, and `list_collections`, which lists them. It
is mapped only when the deployment declares the sign-in provider, and it takes only a user's token from that provider:

1. **Sign-in and registration:** the scope `Mcp.Use`, the client at the provider, and the app of the type *MCP client*
   in Källa with the provider's client id ([sign-in](keycloak.md#mcp-clients-mcp)). A client that is not registered is
   refused (403 `client_unknown`, security event 5009).
2. **Access:** a knowledge base's owners add the app under *Access over MCP* on the knowledge base's *Sharing* tab.
   Until one does, the client finds no knowledge base to search. A knowledge base with a website that isn't open to
   everyone stays shut to MCP clients until a platform admin chooses *Allow MCP clients* on the same tab.
3. **The proxy:** expose `/mcp` and `/.well-known/oauth-protected-resource/mcp` to the MCP clients you have registered
   ([network and ports](network-and-ports.md#2-inbound-to-the-rag-host)).

A user may make 60 tool calls a minute per client (`Mcp:CallsPerMinutePerUser`, 0 for no limit); past it the client
gets `429` with `Retry-After`. The count is kept by each `kalla-api` instance: while two run (a rolling update's second
slot), a user may make up to twice the limit.

## Operating it

A hosted server runs like the parser: `dc logs kalla-mcp-kommun`, its health in `dc ps`. It logs no arguments. When it
is down, its tools fail as *unavailable* and the assistant answers without them. *Platform → Health* has a row for each
of the two while it is registered.

### Check it worked

*Test connection* on the server's page answers *Connected. The server lists … tools; nothing was stored.*, and after
the approvals, the grant and the link, the assistant's test panel can call the tool.

## When something fails

The tool hub's security events ([security events](security-events.md) has their fields):

- **5012 `rag.tool.definition_changed`**: a tool changed, was removed or added (or the server's instructions changed)
  without a planned change; the tool is off. **What to do:** ask the server's owner whether the release was planned.
  Planned: upload and approve it as a planned change. Not planned: treat the server as suspect, turn it off (*Edit
  server*, *Active*), and review the difference before approving again.
- **5013 `rag.tool.upstream_refused`**: the server refused the hub's token (`unauthorized`, `forbidden`), the hub got
  none (`token_failed`, `credential_unavailable`), or TLS failed (`tls`); the server is off for 30 seconds. **What to
  do:**
  - `token_failed`: the secret differs between Källa and the realm (`KALLA_TOOLS_CLIENT_SECRET`,
    [sign-in](keycloak.md#tools)), the certificate is not the registration's, or the provider is down;
  - `forbidden`: the role `Tools.Invoke` or the scope is missing (the realm additions, or the Entra assignment);
  - `credential_unavailable`: neither a secret nor a certificate is mounted;
  - `tls`: the server's certificate (`kalla-certs/mcp-kommun`) is not the internal CA's (`kalla-certs/mcp-evenemang` for
    `kalla-mcp-evenemang`).
- **5014 `rag.content.tag_neutralised`** with the tool's id as `ResourceId`: reserved tags in a tool's result were
  neutralised before a model read it. **What to do:** once in a while is harmless. Repeated from one tool: tell its
  system owner.
- **5015 `rag.tool.result_refused`**: a result was refused: `too_large`, `level_refused` (the server's result level is
  above the conversation's), `protocol_error`. **What to do:** `level_refused`: the server's or the assistant's levels
  are set wrong, not an attack; `too_large` and `protocol_error` repeated: the server's owner.

| Symptom | Cause | Fix |
|---|---|---|
| kalla-api or kalla-admin not ready; `/health/ready` names the tool identity | No credential while an active server uses client credentials, or the Entra certificate expires within 7 days | Mount the credential (*The tool identity's sign-in*), or renew the certificate |
| *Register server* refuses the address | It does not resolve into the `mcp` network | The address `https://kalla-mcp-kommun:8443/mcp` or `https://kalla-mcp-evenemang:8443/mcp`, with the server's profile on; on Kubernetes, `Tools__HostedNetworks__0` set to the Service CIDR |
| `up` stops: "Pool overlaps with other one on this address space" | Another network has the `mcp` subnet | `KALLA_MCP_SUBNET` to a free /24 (*Compose*, *Portainer*) |
| The assistant answers without the tool; the tool fails as *unavailable* | The server is down, or turned off in the admin | `dc ps`, `dc logs kalla-mcp-kommun` (or `kalla-mcp-evenemang`); the server's *Active* |
| `up` or the stack update stops: the image `.../mcp-evenemang:unreleased@sha256:000…` cannot be pulled (*denied*) | The files are from before the first release with `kalla-mcp-evenemang`'s image | Update to a release that has it, set `KALLA_MCP_EVENEMANG_IMAGE` to one you built, or take `mcp-evenemang` out of the profiles; what runs already was not changed |
| Answers say that the calendar was fetched hours ago, or that it can't be read | The page has not been read since then | `dc logs kalla-mcp-evenemang`: `http` or `timeout` (the site, DNS, the firewall or a certificate that doesn't verify), `format` (the page has changed: the server needs a new version). With `--hardened`: `sudo systemctl start rag-firewall.service`, which looks up the host again; its log has a warning when the host no longer resolves |
| An MCP client gets 403 `client_unknown` | The client is not registered as an *MCP client* app, or is turned off | Register it with the provider's client id ([sign-in](keycloak.md#mcp-clients-mcp)) |
| An MCP client finds no knowledge base | No knowledge base lists the app under *Access over MCP* | Its owners add the app on the *Sharing* tab |
| An MCP client doesn't find a knowledge base that lists it (security event 5002, `closed_collection`) | The knowledge base has a website that isn't open to everyone | A platform admin chooses *Allow MCP clients* on the *Sharing* tab |
