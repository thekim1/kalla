# docs/: structure and readability

**Status:** built 2026-12-04 by K-7 to K-11 (#1383, #1384, #1385, #1390, #1391) and the closing design pull request
(the moves into `plans/`); the user's four answers under *Decided* (#1378). Kept as the record of why.

The request (#1378): make `docs/` better structured and easier to read, so that an operator, a developer and a
stakeholder each find their page quickly and every page reads plainly and is current against the release as built
(0.13.0). This paper holds the inventory (2026-12-04, on `main` at `11ccccff`), the proposed structure, what a rename
touches, and the questions for the user.

## 1. What a rename or move touches

A `docs/` page is read in five places, and each names it by path:

| Where | How it names the page | What a rename needs |
|---|---|---|
| Help in the admin UI and the handbook bundle | `scripts/handbook/generate.py` lists every `docs/*.md` (flat glob, not recursive) as `operations/<name>.md`, except `OPERATIONS_EXCLUDED` (accessibility-statement, ci-runner, local-development, p1a-local-run, test-host) | nothing in the generator for a flat rename; a page in a subfolder of `docs/` drops out of Help unless the glob changes; Help's address `/help/operations/<name>` changes with the name |
| Handbook links | `../../docs/<name>.md` from `handbook/pages/*.md` (platform-settings, costs, platform-models-embedding, platform-models-list, audit) and `handbook/reference/metrics.md`, `security-events.md` | repoint; `check.py` fails on a miss |
| The handbook evaluation | `scripts/evaluation/handbook/questions.jsonl`: 36 questions expect an `operations/*.md` page and section (runbook 9, how-it-works 8, upgrade-guide 4, production-setup 3, network-and-ports 3, …) | a question whose section moves gets its new page and heading; recall@5 is re-run before the next release |
| The website | `site/content.mjs` `DOCS` groups (Get started, Deploy, Run it, Security and compliance, Reference): `source` per page, `slug` as its URL; `site/build.mjs` footer links by slug | the `source` changes, the `slug` can stay; a new page gets an entry; `pages.yml` fails the pull request on a broken link |
| The release bundle | `deploy/build-release-bundle.sh:69-72` copies 11 named pages into `docs/` of the bundle | the list changes with the pages |

Also by path: `tests/Kalla.IntegrationTests/SecurityEventsDocTests.cs` reads `docs/security-events.md`, and
`verify.yml:86` runs the backend for a change to it; `release.yml` and `verify.yml` comments; `deploy/` files'
comments and the Portainer stack header (`deploy/portainer/stack-header.txt`, `compose.portainer.yaml`,
`stack.env.example`); `plans/platform/repo-and-deployment.md` §1 lists the pages by name; Decisions "One Compose
upgrade page" names *Upgrade procedure (Compose host)* in `docs/upgrade-guide.md`; admin design §19.2 states the
operations rule. `scripts/check-doc-refs.py` checks every relative link in `src`, `tests`, `plans`, `docs`, `scripts`,
`deploy`, `.github`.

Links from an operations page to a file that is not in the bundle render as plain text in Help
(`src/admin-ui/src/utils/help.ts`) and break in the release bundle: today `introduction.md` → `local-development.md`,
`../CHANGELOG.md`, `../plans/README.md`; `production-setup.md` → `p1a-local-run.md`, `how-it-works.md` (not in the
bundle's 11), `../plans/…`, `../scripts/…`, `../infra/entra`; `network-and-ports.md` → `how-it-works.md`,
`local-development.md`, `../plans/…`; `runbook.md`, `kubernetes.md`, `zero-downtime-updates.md` → `../plans/…`.

## 2. Inventory

Readers: **O** operator (installs and runs it), **D** developer, **S** stakeholder, **A** auditor (SIEM, DPO,
accessibility). Lines and the last commit as of `11ccccff`. Evidence: three read-only audits of 2026-12-04, each
claim spot-checked in the files by the design session.

| Page | Reader | Lines | Last change | Main findings |
|---|---|---|---|---|
| `introduction.md` | O, S | 47 | 2026-12-01 | Feature list and services miss 0.10–0.13 (skills, tools and MCP, `/mcp`, the handbook, e-mail, renderer, proxy, `kalla-mcp-kommun`); three links dead in Help |
| `how-it-works.md` | O, admin | 323 | 2026-12-02 | *MCP* (:318) says there is no `/mcp`: there is (`Kalla.Api/McpPlatform.cs:32`); :187 says the handbook search is on by default: off (`AdminAssistantSettings.cs:22`); no skills or tools; the admin assistant is one 95-line section |
| `compose-quick-start.md` | O | 235 | 2026-12-03 | Clearest install page; :127 gateway CA "to `deploy/gateway-ca`" (it is the state directory, `init-deployment.sh:24-26`); :176 names the gateway's env file wrongly; no `doctor.sh` |
| `production-setup.md` | O, A | 904 | 2026-12-03 | Four reader tasks in one page; repeats portainer.md (:738-776), kubernetes.md, keycloak.md, the runbook (escrow, firewall, certificates); stale: profiles without `mcp` (:204), overlays without `host-paths` and no `--data-root` (:214), no `KALLA_MCP_KOMMUN_IMAGE` (:141-150), the pre-0.13 `kalla-mcp-kommun` note (:592), "Ume Rag" (:740); 18 prose blocks over 8 lines; design citations an operator cannot follow |
| `portainer.md` | O | 585 | 2026-12-03 | First deploy is good; ~190 lines (:339-521) are the 0.5–0.9 rename upgrade; no backup or restore steps (:236) |
| `kubernetes.md` | O | 298 | 2026-12-03 | Table misses `components/mcp-kommun/` and `sync-config.sh`; :67-70 an obsolete migration note; no restore, no troubleshooting |
| `keycloak.md` | O | 57 | 2026-12-03 | Right home for sign-in; misses the `/mcp` client scope (`deploy/keycloak/README.md:13`); "to-verify #186" (:55) |
| `network-and-ports.md` | O, infra | 460 | 2026-12-03 | :102 "MCP itself is not served yet" and :178 "`RagApi:Authority` is not built": both built (`McpAuthentication.cs`); no Portainer or Kubernetes rows; heading "5.1 Pilot"; "to-verify #93" |
| `test-host.md` | project | 152 | 2026-11-26 | A project checklist before go-live ("Status: not deployed", milestone M2, RPO/RTO records); its install is the Compose install with three flags; restore-drill specifics belong to the restore page |
| `runbook.md` | O, admin, DPO | 1105 | 2026-12-03 | 22 sections for eight tasks, no index; :942 "no page for tool servers yet" (`ToolServerView.vue` exists); :689 firewall override with `$KALLA_DEPLOY_DIR/.env` (the unit uses `$KALLA_ENV_FILE`); firewall table without `mcp`, `mcp-kommun-egress`; the restart timer only with `--hardened` (not said); retention "proposed" (configured, `pgbackrest.conf:13`); no rollback; incident section is contacts only |
| `security-events.md` | A | 119 | 2026-12-02 | Right reference; 5014 `SourceKind` lists values never emitted (only `tool_result`); reason `skill_audience` not in `src/`; 6005 quotes a Swedish label (now *Stay signed in*); :118 "once tools are built" |
| `zero-downtime-updates.md` | O | 172 | 2026-11-26 | :153's list of non-rolling releases stops at 0.9.1 (0.12.0 and 0.13.0 too); *Update* is out of step with the upgrade procedure |
| `upgrade-guide.md` | O | 779 | 2026-12-03 | The procedure every upgrade uses starts at line 600, after the release notes; :608 says the doctor reads the bundle's `.env` without `--env-file` (it reads `/etc/kalla/.env` first, `doctor.sh:36`); image pins without `KALLA_MCP_KOMMUN_IMAGE`; history sections hold project vocabulary (left as history) |
| `local-development.md` | D | 382 | 2026-12-03 | Current in the main; misses `mcp-kommun` and the realm's tool clients; vocabulary (#165, stream B, B-37, P1a, A-39 …); *Working notes* are team notes; on the website's *Get started* |
| `ci-runner.md` | D (maintainer) | 140 | 2026-12-02 | Current; misses release's `portainer_upgrade_from`; issue numbers; neither shipped nor on the website |
| `p1a-local-run.md` | D | 325 | 2026-11-26 | History: the 2026-11-01 milestone (passed), "now / after #NNN" markers, findings table, ~40 vocabulary hits; only §4.4–4.5 (seed script, SQL checks, `/v1/retrieve` curl) are not elsewhere |
| `phase1-guide.html` | S (Swedish) | 571 | 2026-11-20 | Snapshot of 2026-10-31: admin API, chat and sign-in "inte påbörjat" (all in 0.2.0); two streams; not on the website |
| `stakeholder-report.html` | S | 526 | 2026-11-20 | Says of itself "out of date (written during P0)" (:491); tools, test questions, site profiles "phase 2" (built); protected path |
| `accessibility-statement.md` | A | 58 | 2026-12-01 | Draft, consistent with to-verify row 96; the tested scope (:20-22) predates the pages added since 2026-11-05 (`tests/e2e/specs/accessibility.spec.ts`) |

Findings that are code or deploy, not docs (issues, not edits): no restore procedure exists for Portainer or for
the Kubernetes `components/datastores`; `rolling-update.sh` never updates `kalla-mcp-kommun`, `kalla-openwebui` or
`kalla-proxy`; `SecurityEventsDocTests` reflects only over `SecurityEvents`, so 5103 (`PiiLifecycle.cs:13`) is not
covered. Opened as #1379, #1380 and #1381; until they are fixed the pages say plainly what is missing.

## 3. The structure

`docs/` stays flat, with an index, `docs/README.md`, that lists every page by reader. Developer pages move to
`docs/develop/`. Kept pages keep their names, so their Help address, website URL, bundle path and the deploy files'
comments stay; a split adds pages beside them.

| Group (index and website) | Pages |
|---|---|
| **Overview** | `introduction.md` (the entry for operators and stakeholders: what Källa does, where the project stands, where to go next), `how-it-works.md` |
| **Install** | `compose-quick-start.md` (the short path), `production-setup.md` (the Compose reference), `portainer.md`, `kubernetes.md`; beside them `keycloak.md` (every sign-in provider), `optional-components.md` (new: malware scan, renderer, rerank, embedding request size, Open WebUI, telemetry, each with its Compose, Portainer and Kubernetes switch), `network-and-ports.md` |
| **Run it** | `runbook.md` (ownership, everyday commands, daily checks with `doctor.sh`, updates and restarts, crawl politeness, adding a department, incidents), `backup-and-restore.md` (new), `secrets-and-certificates.md` (new), `upgrade-guide.md`, `zero-downtime-updates.md` |
| **Admin and compliance** | `admin-assistant.md` (new: what it sends, switching it on, operating it), `tools.md` (new: hosted MCP servers and `/mcp`, setup and operation), `costs.md` (new: the platform's cost beside the gateway's, keys and budgets), `public-records.md` (new), `security-events.md`, `accessibility-statement.md` |
| **Develop** (`docs/develop/`) | `local-development.md`, `ci-runner.md` |

Where each page's text comes from:

- `runbook.md` gives *Backups*, *Restore*, *Restore drill*, *Key escrow*, *Upload copy* to `backup-and-restore.md`;
  *Secrets and certificates* to `secrets-and-certificates.md`; *Reading the platform's cost beside the gateway's* and
  *Gateway keys, budgets and the read-back* to `costs.md`; *Public-records requests* to `public-records.md`; *The
  admin assistant* to `admin-assistant.md`; *Tools: hosted MCP servers* to `tools.md`; *Portainer and other hosts
  without shell access* to `portainer.md`; *Host firewall* to `network-and-ports.md`.
- `production-setup.md` gives *Malware scan*, *ClamAV signatures*, *Renderer*, *Embedding request size*, *Rerank*,
  *Telemetry* and *Open WebUI* to `optional-components.md`; *Tools: hosted MCP servers* to `tools.md`; *Admin
  assistant* to `admin-assistant.md`; *Install* step 3 (sign-in) to `keycloak.md`; its *Kubernetes* and *Portainer*
  sections become one line each.
- `how-it-works.md` gives the operating detail of *The admin assistant* to `admin-assistant.md` and keeps what it is.
- `upgrade-guide.md` puts a contents line, *Upgrade procedure (Compose host)*, *Image pins*, *Superuser steps*,
  *Change types* and a rollback section before the release notes; *Certificate and secret rotation* goes to
  `secrets-and-certificates.md`. The release sections are not changed (history).
- `test-host.md` moves to `plans/work/test-host.md` (a project checklist); its restore-drill details go to
  `backup-and-restore.md`. `p1a-local-run.md` (its §4.4–4.5 into `develop/local-development.md` first),
  `phase1-guide.html` and `stakeholder-report.html` move to `plans/archive/docs/`.
- `portainer.md`'s upgrade from before the rename (0.5 to 0.9) is replaced by a link to the page at `v0.12.0`, as its
  *Upgrade from before 0.5.0* already does.

Reading paths:

- **Operator:** `introduction` → an install page for the target (Compose: `compose-quick-start`, then
  `production-setup` for options) with `keycloak`, `optional-components` and `network-and-ports` beside it →
  `runbook`, `backup-and-restore`, `secrets-and-certificates`, `upgrade-guide`.
- **Admin, DPO, auditor:** `how-it-works` → `admin-assistant`, `tools`, `costs`, `public-records`, `security-events`,
  `accessibility-statement`.
- **Developer:** the root `README.md` → `develop/local-development` → `develop/ci-runner`.
- **Stakeholder:** `introduction` (its *Where the project stands*), then `CHANGELOG.md` and `plans/roadmap.md`.

## 4. The page template

Every page starts the same way, and a task page goes on the same way. Nothing is written to fill a heading: a part
the page has nothing true for is left out.

1. `# Title`, then one sentence: what the page is for.
2. **For:** who reads it. **Before you start:** what must be in place, with links.
3. A task page: numbered steps, one action each, with what the reader should see; then *Check it worked*; then
   *When something fails* (symptom, cause, fix).
4. A reference page (ports, events, options): its tables, each row readable alone.
5. Terms explained where first used (stanza, escrow set, pepper, slot, the read-back), or linked to where they are.

On every operator page: no phase names, item IDs, issue numbers or design-section citations; a link only to a page
the bundle and Help carry (another `docs/` page, `CHANGELOG.md` through the website); prose paragraphs of eight lines
at most; lines of 120 characters at most.

## 5. What it changes elsewhere

- **Help and the bundle:** new pages appear as `operations/<name>.md` with no generator change. `docs/develop/` is
  out of the flat glob, so `OPERATIONS_EXCLUDED` loses `ci-runner.md`, `local-development.md`, `p1a-local-run.md`
  and `test-host.md` and gains `README.md` (the index is for GitHub and the website; Help has its own contents).
- **The website:** `site/content.mjs` gets the new pages in its groups (*Admin and compliance* added, *Develop* for
  `docs/develop/local-development.md`), `test-host` out; existing slugs stay.
- **The release bundle:** `deploy/build-release-bundle.sh` copies every operator page (the new ones included,
  `test-host.md` out), so its links resolve.
- **The handbook evaluation:** every question whose section moves gets its new page; recall@5 is re-run before the
  next release (main handbook, *Plan files*).
- **Design:** `repo-and-deployment.md` §1's `docs/` line and §7.5's order follow in this proposal's pull request.
  Decisions "One Compose upgrade page" holds as it is.

## 6. Items

Five items, one pull request each, in this order (each waits on the one before, as they share pages):

| Item | Reader area | Pages |
|---|---|---|
| K-7 | developer | `docs/develop/` |
| K-8 | install | `production-setup`, `optional-components`, `keycloak`, `portainer`, `kubernetes`, `compose-quick-start`, `network-and-ports` |
| K-9 | run it | `runbook`, `backup-and-restore`, `secrets-and-certificates`, `costs`, `public-records` |
| K-10 | admin and compliance | `admin-assistant`, `tools`, `how-it-works`, `security-events`, `accessibility-statement` |
| K-11 | overview and upgrades | `docs/README.md`, `introduction`, `upgrade-guide`, `zero-downtime-updates`, the root `README.md`'s list |

The moves into `plans/` (`test-host.md`, `p1a-local-run.md`, `phase1-guide.html`, `stakeholder-report.html`, a
protected path) are made on a `design/…` branch after K-11, with the links that point at them.

## Decided

User, 2026-12-04 (the question tool, four questions, each answered with the recommendation):

1. **Layout:** flat, with an index (`docs/README.md`) by reader; kept pages keep their names.
2. **Developer pages:** to `docs/develop/`, out of Help, on the website under *Develop*.
3. **The phase-named and stakeholder pages:** all three archived; `introduction.md` becomes the stakeholder entry.
4. **Depth:** split by task (§3): the runbook and production-setup into task pages, the upgrade guide's procedure
   first, `test-host.md` to `plans/work/`.
