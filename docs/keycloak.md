# Sign-in: Keycloak, Entra ID and AD FS

How to connect Källa to its sign-in provider, whichever it is, on every install target: the clients to create, the
setup wizard, declaring sign-in instead, roles from groups, the clients of `/mcp` and the tool identity.

**For:** the operator who installs Källa, and the identity team that creates its clients.
**Before you start:** an OIDC provider (Keycloak, Entra ID or AD FS) where you may create clients, the admin's host name
(`https://<admin host>`), and an installed deployment that has started once: [Compose](production-setup.md),
[Portainer](portainer.md) or [Kubernetes](kubernetes.md).

Källa's admin UI signs in with OIDC (`Oidc:*`) through the client `kalla-admin`, a confidential client with the
authorization code flow and PKCE (a one-time proof that the code is redeemed by the client that asked for it). Open
WebUI, where it runs, has a client of its own, and kalla-api accepts tokens from the same provider on `/mcp` (*MCP
clients*, below). Any OIDC provider works. Keycloak itself (the Compose project, production settings, two-factor
sign-in, brokering Entra ID or AD, accounts, backup) is operated as the gateway's
[Keycloak guide](https://github.com/thekim1/fors/blob/main/docs/keycloak.md) says: Källa adds realm files to it and does
not run its own. The realm files and their placeholders are described in `deploy/keycloak/README.md`.

## Your setup

| Your setup | What to do |
|---|---|
| **The gateway's Keycloak, shared realm `fors`** | Copy `deploy/keycloak/rag-additions.json` from the Källa release into the gateway's Keycloak additions directory, set its placeholders, and run the gateway's Keycloak `up` again (README, *Shared realm*). It adds the clients `kalla-admin`, `open-webui` and `kalla-api` (an audience only) and the `rag-*` roles; the `departmentCodes` attribute comes from the gateway's realm. The provider address is `https://<keycloak host>/realms/fors` |
| **Gateway and Källa in one Portainer stack** | The same additions file in the gateway's Keycloak. In the stack, `KALLA_OIDC_AUTHORITY` defaults to the gateway's `FORS_OIDC_AUTHORITY`, and without either kalla-admin's setup wizard suggests the provider saved in the gateway's wizard |
| **A Keycloak of Källa's own** (standalone) | `deploy/keycloak/standalone/10-rag-realm.json` in place of the gateway's base realm file, then `rag-additions.json`, applied with keycloak-config-cli (README, *Standalone*). Run Keycloak with the gateway's `deploy/keycloak` project |
| **Entra ID or AD FS directly**, no Keycloak | Register `kalla-admin` there and enter its authority in the setup wizard (*Entra ID and AD FS directly*, below) |
| **Kubernetes** | Any of the above; the overlay's `Oidc__Authority` names the provider when sign-in is declared ([Kubernetes](kubernetes.md#sign-in)) |

In every setup:

- **Redirect URIs** of `kalla-admin`: `https://<admin host>/signin-oidc` and `https://<admin
  host>/signout-callback-oidc` (with the port, when the admin is reached on 9543 directly). `rag-additions.json` takes
  them from `KALLA_ADMIN_PUBLIC_HOST`. `rag-additions.local.json` adds localhost URIs and never goes into production.
- **The client secret** must be the same at the provider and in Källa: entered in the setup wizard, or declared by the
  deployment (*Declaring sign-in instead*, below).
- **Roles** come from the `rag-*` realm roles or from groups mapped in the admin UI (*Roles from groups*, below). One
  Keycloak group can grant a role in both products (README, *One group for both products*, and its example
  `deploy/keycloak/examples/site-groups.json`).
- **Two-factor sign-in** is not enforced by Källa's realm files: it is the gateway Keycloak's setting (its guide,
  *Two-factor sign-in*), or the brokered Entra ID's.

Ports and flows between the admin, the browser and the provider: [network and ports](network-and-ports.md), *3.3
Sign-in*.

## Set up sign-in in the setup wizard

kalla-admin opens its setup wizard on its first start, unless the deployment declares sign-in, and prints a setup code
in its log. The code is valid for one hour. Treat it like a password: whoever holds it chooses the sign-in provider
while setup is open.

1. **Read the setup code.**
   - Compose: `docker compose --env-file /etc/kalla/.env logs kalla-admin | grep 'Setup code'`.
   - Portainer: *Containers → kalla-admin → Logs* ([Portainer](portainer.md), *First deploy* step 5).
   - Kubernetes: `kubectl -n kalla logs deploy/kalla-admin | grep 'Setup code'`; both pods print the same code.

   If the hour ends before you finish, restart kalla-admin (Compose: `docker compose --env-file /etc/kalla/.env restart
   kalla-admin`; Kubernetes: `kubectl -n kalla rollout restart deployment/kalla-admin`; Portainer: *Containers*, select,
   *Restart*): a setup that was never finished opens again with a new code.
2. **Open** `https://<admin host>[:<admin port>]/setup` at the address users will use. The wizard builds the redirect
   URIs from the address you open it at.
3. *Setup code*: paste the code.
4. *Addresses*: the redirect URI and the post-logout redirect URI. Register both on the `kalla-admin` client at the
   provider now. The page also shows what the deployment sets (the gateway's address, kalla-api's public address, the
   platform admin groups).
5. *Sign-in*: the provider address, the client ID (default `kalla-admin`), the client secret and, if you like, the date
   it expires. When the gateway's own setup wizard has saved a provider, the wizard fills in that address ("From the AI
   gateway, which signs in at the same provider. You can change it."), so it is typed once for both; while the gateway
   has none, the wizard says so and links to the gateway's setup. Where the deployment sets the address
   (`--oidc-authority`; in a Portainer stack `FORS_OIDC_AUTHORITY` or `KALLA_OIDC_AUTHORITY`), it is locked instead
   (*Set by the deployment*). *Advanced* holds the claim names, with presets for Keycloak and Entra ID (the tenant ID).
6. **Test sign-in** opens the provider in a new window: sign in there as yourself. The result shows who signed in, the
   roles, groups and departments the token carried, and whether that person is a platform admin. Only a test by a
   platform admin enables *Finish*: the role `rag-platform-admin` in the token's `roles` claim, or a group named in the
   break-glass variable (*Roles from groups*, below). The wizard says which claim it read.
7. *Open WebUI*, shown only when the deployment runs it: its client secret, or **Skip for now**
   ([optional components](optional-components.md#open-webuis-sign-in-settings)).
8. *Summary and finish*: the values to save and where each comes from. **Finish**, then **Sign in**.

After *Finish* setup is closed: the setup API answers 404 and the code is void. The provider, client and secret change
only after a re-open (*Opening the setup wizard again*), never from an admin session.

**With `--hardened`** (a Compose host with the host firewall), give `init-deployment.sh --oidc-authority`: the firewall
lets kalla-admin reach only the provider in `KALLA_OIDC_AUTHORITY`, so without it the wizard's test cannot reach the
provider. The script asks for it, and ends with a reminder while it is empty. Without `--hardened` the wizard takes the
address.

**Check it worked:** **Sign in** at the end of the wizard, or later at `https://<admin host>`, takes you through the
provider and into the admin. The wizard's *Summary and finish* step listed each value with its source (*Set by the
deployment*, *Set here* or *Default*).

## Declaring sign-in instead

A value the deployment sets wins over the wizard's and is shown locked in it (*Set by the deployment*); an empty one is
unset. With an authority and a client secret, the sign-in is declared and the wizard never opens. Secrets stay out of
the repository.

- **Compose:** `init-deployment.sh --oidc-authority URL --set-file KALLA_OIDC_CLIENT_SECRET=FILE`. Each other
  `KALLA_OIDC_*` variable you set with `--set` (`KALLA_OIDC_CLIENT_ID`, `_ROLE_CLAIM`, `_DEPARTMENT_CLAIM`,
  `_TEAM_CLAIM`, `_GROUP_CLAIM`, `_EXTRA_SCOPE`, `_TENANT_ID`, `_REFUSE_GUESTS`) is a deployment value too.
  `kalla-bootstrap` writes the client secret and refusing guests as kalla-admin's secret files at every start, and
  removes them when the variable is removed. Open WebUI's client secret: `--set-file
  KALLA_OPENWEBUI_OIDC_CLIENT_SECRET=FILE`.
- **Portainer:** the stack's variables ([Portainer](portainer.md#declaring-sign-in-instead)).
- **Kubernetes:** the overlay's `Oidc__*` literals and `create-secrets.sh --oidc-client-secret-file`
  ([Kubernetes](kubernetes.md#sign-in)).

## Roles from groups

A role in the token's `roles` claim counts as it is. For a provider whose tokens carry groups instead, a platform admin
maps groups to roles in Källa's admin (*Settings → Role groups*: one list per role, each group a `rag-` name or an Entra
object id); it applies at each user's next sign-in. The only deployment value is the break-glass for the first platform
admin, `KALLA_OIDC_GROUPS_PLATFORM_ADMIN` (`;`-separated; on Kubernetes `Oidc__RoleGroups__rag-platform-admin`),
merged with the setting and never replaced.

The claim names default to `roles`, `groups`, `departmentCodes` and `teamCodes` (`KALLA_OIDC_ROLE_CLAIM`,
`_GROUP_CLAIM`, `_DEPARTMENT_CLAIM`, `_TEAM_CLAIM`), the gateway's defaults too. With the shared Keycloak, users keep
one account and one set of groups for both products. A gateway group cannot grant a Källa role by sharing its name, but
one Keycloak group can carry role mappings for both products (README, *One group for both products*).

## Entra ID and AD FS directly

Switching provider is configuration (`Oidc:*`), not code: enter the provider's authority in the wizard, or declare it.

- **Entra ID:** the authority is `https://login.microsoftonline.com/<tenant>/v2.0`, and the tenant ID goes in the
  wizard or in `KALLA_OIDC_TENANT_ID`. Källa's own registrations (`kalla-admin`, `kalla-open-webui`), their app roles
  and groups are Bicep in the repository's `infra/entra/`, applied after IT's approval. Assign the same security group
  in the gateway's and Källa's registrations to give a person both products' roles.
- **AD FS:** the authority is the AD FS issuer URL; register `kalla-admin` there with the redirect URIs above.

## Opening the setup wizard again

Re-open the wizard for a client secret about to expire, a new provider or client, or a broken sign-in.

1. Set the re-open variable to a new value, for example today's date:
   - Compose: `./deploy/init-deployment.sh --set KALLA_SETUP_REOPEN=$(date +%F)`, then
     `docker compose --env-file /etc/kalla/.env up -d`;
   - Portainer: the stack's variable `KALLA_SETUP_REOPEN`, then update the stack (the gateway's own wizard:
     [Portainer](portainer.md#opening-the-setup-wizard-again));
   - Kubernetes: `Setup__Reopen` in the overlay's `kalla-admin-config`, then deploy.
2. kalla-admin opens the wizard once and prints a new setup code, valid for one hour, in its log. The current sign-in
   keeps working until you finish.
3. Open `https://<admin host>/setup`, enter the code, change what you need (a stored secret is never shown: type the
   new one, and its expiry date), test the sign-in and finish.

The value is used once: a restart doesn't open the wizard again, and an abandoned re-open ends after the hour. The
next re-open needs another new value; `init-deployment.sh` keeps the value on a re-run. Values the deployment sets stay
locked; to change one, change the variable.

**A client secret that expires:** enter its expiry date in the wizard; Home reminds platform admins from 30 days before
it. Create the new secret at the provider before the old one expires, then re-open and enter it.

**Before restoring a database,** remove the variable (Compose: `--set KALLA_SETUP_REOPEN=`), or keep its value
unchanged afterwards: a restored database may have consumed an older value, and the wizard would open again for an
hour. The client secrets the wizard stored need the same `kalla-certs/data-protection.pfx` as the database; with
another certificate they can't be read, and sign-in fails until you re-open and type them again. The runbook has the
lock-out case (*Sign-in and the setup wizard*), [backup and restore](backup-and-restore.md#restore-point-in-time) the
restore.

The code is derived from `kalla-secrets/admin/Setup__Secret` (Kubernetes: `Setup__Secret` in `kalla-admin-secrets`),
which is generated once; it needs no backup, as a new one only changes future codes.

## MCP clients (`/mcp`)

kalla-api serves Källa's knowledge to AI tools over MCP (the Model Context Protocol) on `/mcp`, and accepts there only
a user's token from the deployment's provider. It does so when the deployment declares the provider
(`KALLA_OIDC_AUTHORITY`, or the gateway's `FORS_OIDC_AUTHORITY` in a Portainer stack): kalla-api then fetches the
provider's discovery document and signing keys to check each token. A provider set only in the setup wizard is not
enough.

1. **The scope.** `rag-additions.json` holds the client scope `Mcp.Use` (audience `kalla-api`, carried in the token's
   `scope`). On Entra ID the scope is `api://<kalla-api app id>/Mcp.Use`: set it with `--set KALLA_API_MCP_SCOPE=...` (a
   Portainer stack's variable of the same name).
2. **The client.** Each MCP client application is a public client with code and PKCE at the provider; add `Mcp.Use` to
   it as an optional client scope.
3. **Register it in Källa** as an app of the kind `mcp-client`, with the provider's client id as its OAuth client ID.
   The admin UI's *Add app* still shows the type *MCP client* as *Later*, so a platform admin registers it through the
   admin API (`POST /api/clients` with `kind` `mcp-client` and `oAuthClientId`; tag *Clients* in its OpenAPI document).
   A client that is not registered is refused (403 `client_unknown`, security event 5009).
4. **Let it in:** a knowledge base's owners add the app under *Access over MCP* on the knowledge base's *Sharing* tab.
   Until one does, the client finds no knowledge base to search.

## Tools

A deployment that runs hosted MCP servers (the profiles `mcp` and `mcp-evenemang`, [tools](tools.md)) needs a second
realm file, `deploy/keycloak/rag-additions.tools.json`. It holds the tool hub's identity `kalla-tools` (service account
only, client credentials), and for each hosted server, `kalla-mcp-kommun` and `kalla-mcp-evenemang`, its client (the
audience), its client role `Tools.Invoke` given to `service-account-kalla-tools`, and the optional client scope of the
same name that puts the audience and the role into a token only when the hub asks for it. It is a file of its own
because keycloak-config-cli stops on a placeholder without a value, and a deployment without tools has no such secret.

1. Choose the secret: `openssl rand -hex 32 > kalla-tools.secret`.
2. In the gateway operator's env file (beside `KALLA_OIDC_CLIENT_SECRET`): `KALLA_TOOLS_CLIENT_SECRET=<the secret>`.
3. Copy `rag-additions.tools.json` from the same Källa release into the additions directory, next to
   `rag-additions.json` (the files apply in name order, and add without deleting), and run the gateway's Keycloak `up`
   again. For a standalone Keycloak, the same next to `rag-additions.json`.
4. In Källa, the **same value**: `init-deployment.sh --set-file KALLA_TOOLS_CLIENT_SECRET=kalla-tools.secret` on a
   Compose host (then `up -d`), the variable `KALLA_TOOLS_CLIENT_SECRET` in the Portainer stack, or
   `create-secrets.sh --tools-client-secret-file` on Kubernetes. kalla-api and kalla-admin get it, never the worker.

**A realm that has the file from an earlier release** gets the servers added since by step 3 alone, with this release's
file and the secret unchanged: nothing is deleted, and `kalla-tools` keeps its secret.

A server is then registered with its client scope's name, `kalla-mcp-kommun` or `kalla-mcp-evenemang`. A token of
`kalla-tools` asked for with that scope carries that server as its only audience and `Tools.Invoke` in `roles`, so
another server refuses it; without the scope, neither. A new secret: change both values, re-run the gateway's Keycloak
`up` and Källa's update; the hub fails its calls with security event 5013 (`token_failed`) in between. On Entra ID the
tool identity is a registration with a certificate instead (the repository's `infra/entra/tools.bicep`;
[tools](tools.md#the-tool-identitys-sign-in)).

## When something fails

| Symptom | Cause | Fix |
|---|---|---|
| No setup code in kalla-admin's log | Setup is done already, or the deployment declares an authority and a client secret (the log says *The deployment declares the sign-in*) | Sign in; to change sign-in, re-open the wizard |
| *The setup window has ended* | The hour is over | Setup never finished: restart kalla-admin for a new code. After a finished setup: a new re-open value |
| The wizard: *kalla-admin could not reach the provider address* | The address, DNS or a firewall; on a hardened Compose host, the host firewall does not know the provider | Re-run `init-deployment.sh --oidc-authority <provider>`, `docker compose --env-file /etc/kalla/.env up -d` and `sudo systemctl start rag-firewall.service`; kalla-admin must also trust the provider's certificate |
| The provider says the redirect URI is invalid | The URI registered differs from the wizard's | Register the wizard's redirect URI exactly, with the host name you opened the wizard at |
| The test fails at the token (*The provider refused kalla-admin’s sign-in request*) | A wrong client secret or client ID, or a public client tested with a secret | Correct the client's values, or leave the secret empty for a public client |
| The test passed, but *Finish* stays off: *not a platform admin* | The token has neither the role nor a break-glass group | Give the person `rag-platform-admin` at the provider, or name one of their groups in `KALLA_OIDC_GROUPS_PLATFORM_ADMIN`; then test again |
| After sign-in the reverse proxy answers 502 | The sign-in callback's cookies outgrow the proxy's header buffers | Give response headers at least 32 KB (the production setup's [*Reverse proxy and PKI*](production-setup.md#reverse-proxy-and-pki)) |
