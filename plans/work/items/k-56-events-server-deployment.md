---
id: K-56
status: done
order: 806
waits-on: [K-55]
area: deploy
wave: "Events tool (user, 2026-12-22)"
---

# K-56 `kalla-mcp-evenemang` on Compose, Portainer and Kubernetes, off by default (#1698)

- **From K-55 (#1690):** a container started without `Events__SourceUrl` fetches the real page at once, so every image, network and
  Compose check sets a page of its own; the runbook's *Alerting* gets the age above 6 hours **and** no `outcome=ok` for some
  hours (the age is not sent while there is no copy); the server uses no proxy and needs a direct way to the page's host.
- **Do:** `plans/proposals/events-tool.md` §8 (tools design §8.3, §8.6), everything as `kalla-mcp-kommun` has it:
  `git grep -l mcp-kommun` lists the places.
  - **Compose and Portainer:** the service under the profile `mcp-evenemang`, zone `tools-hosted`, on `mcp` and
    `mcp-evenemang-egress` (172.30.9.0/24 in `compose.hardened.yaml`). The bootstrap issues its certificate and names a
    missing provider or credential; `init-deployment.sh` knows the profile; the host firewall allows the provider, the
    OTLP endpoint and the host of `KALLA_EVENTS_URL`; `rolling-update.sh` restarts it. The Portainer file is regenerated.
  - **Kubernetes:** `components/mcp-evenemang` with its NetworkPolicies, and `create-secrets.sh --mcp-evenemang`.
  - **Sign-in:** the client, role and scope in `deploy/keycloak/rag-additions.tools.json`; `evenemang` in
    `infra/entra/tools.bicep`.
  - **Variables**, each with a default: `KALLA_MCP_EVENEMANG_IMAGE`, `KALLA_MCP_EVENEMANG_AUDIENCE`, `KALLA_EVENTS_URL`.
  - **Release and CI:** the image is built, scanned, signed and pinned with the others; until a release has pinned it,
    the default is a placeholder, as `mcp-kommun`'s was. `verify.yml`'s network checks cover the new server.
  - **The page *Platform → Health*** shows it like `kalla-mcp-kommun`; `PlatformHealth.cs` names one server today.
  - **Docs:** `docs/tools.md` (what it is, turning it on and off, the registration values of the proposal's §5, the
    alarm, how old data shows), `docs/network-and-ports.md`, `docs/keycloak.md`, the handbook's tool-server and health
    pages, and advice for a website source on the same page (the proposal's §7). An `.upgrade.md` note says that nothing
    changes until the profile is on and that an existing realm needs the additions again.
- **Paths:** `deploy/**`, `infra/entra/**`, `.github/workflows/**`, `src/Kalla.AdminApi/Health/**`,
  `tests/Kalla.AdminApi.Tests/**`, `docs/**`, `handbook/**`, `changes/work-K-56-events-server-deployment*.md`.
- **Done when:**
  - without the profile, the rendered Compose, Portainer and Kubernetes files have no new running service;
  - with it, on a local Compose stack, the server is healthy, *Test connection* lists one tool, and the worker cannot
    reach it. `KALLA_EVENTS_URL` points at a local `https` page with the fixture, on a certificate of the
    stack's CA, so nothing goes to the live site. The server also trusts the public CAs, as the worker does with the same
    `SSL_CERT_FILE`;
  - the firewall's `--dry-run` shows the three destinations and nothing else for its network;
  - `ToolRealmAdditionsTests` shows a token for this server only, which `kalla-mcp-kommun` refuses, and the reverse;
  - the deploy tests pass, and an upgrade from the last release with the profile `mcp` on changes nothing by itself.
- **Waits on:** K-55.
- **Hand-off:** an `area:deploy` issue for `plans/architecture.md` (a container, a network and a profile).
- **Read:** tools design §8.3, §8.6; repo-and-deployment §6.1, §6.2, §7; Decisions "Deployment values across releases".
