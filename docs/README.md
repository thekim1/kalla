# Källa documentation

Every page of Källa's documentation, grouped by who reads it, with the order to read them in and how to write a new
one.

**For:** anyone looking for a page: operators, platform admins, data protection officers and auditors, developers and
stakeholders. Writers of a page: *Writing a page*, below.

The admin UI's *Help* carries the operator pages with its own contents, and the release bundle carries them under
`docs/`; the website lists them in the same groups (*Overview* there as *Get started*, *Install* as *Deploy*).

## Overview

- [Introduction](introduction.md): what Källa does, the services a deployment runs, where the project stands and
  where to go next.
- [How it fits together](how-it-works.md): departments, knowledge bases, assistants, skills and tools, apps and keys,
  sign-in, MCP and where the data is kept.

## Install

- [Quick start with Compose](compose-quick-start.md): the short path from an empty Linux host to a first knowledge
  base, with the gateway and Källa on one machine.
- [Production setup](production-setup.md): the Compose reference: prerequisites, sizing, every install option,
  gateway keys, backups, internal TLS and the reverse proxy.
- [Portainer](portainer.md): Källa and the gateway as one Portainer stack, a first deploy and each upgrade.
- [Kubernetes](kubernetes.md): the Kustomize manifests, with the same services, settings and secrets as Compose.
- [Sign-in](keycloak.md): Keycloak, Entra ID or AD FS: the clients, the setup wizard, roles from groups, MCP clients
  and the tool identity.
- [Optional components](optional-components.md): the malware scan, the renderer, rerank, telemetry and Open WebUI,
  each switched on for Compose, Portainer and Kubernetes.
- [Network and ports](network-and-ports.md): every listener, outbound destination and internal port per setup, and
  the host firewall, for the firewall and proxy teams.

## Run it

- [Runbook](runbook.md): day-to-day operation: ownership, everyday commands, daily checks, updates and restarts,
  crawl politeness, new departments and incidents.
- [Backup and restore](backup-and-restore.md): backups, the point-in-time restore and its drill, key escrow and the
  upload copy.
- [Secrets and certificates](secrets-and-certificates.md): what expires, what may be rotated and how, and what must
  never be regenerated.
- [Upgrade guide](upgrade-guide.md): the upgrade procedure every release uses, image pins, superuser steps and
  rolling back, then what each release adds.
- [Updates without downtime](zero-downtime-updates.md): two instances of the API and the admin behind a proxy,
  replaced one at a time.

## Admin and compliance

- [The admin assistant](admin-assistant.md): what the admin UI's chat assistant can do, what it sends to the model,
  switching it on and operating it.
- [Tools](tools.md): hosted MCP servers and the platform's own `/mcp`: deploying, registering, approving, granting
  and operating them.
- [Costs](costs.md): Källa's cost figures beside the gateway's, why they differ, and gateway keys and budgets.
- [Public-records requests](public-records.md): how a request for a conversation is handled today.
- [Security events](security-events.md): the events the services log for a SIEM, with stable ids and what to do
  about each.
- [Accessibility statement](accessibility-statement.md): the admin UI's accessibility statement, its automated
  evidence and the manual checks still open (on the website, not in Help).

## Develop

Developer pages are in `develop/`, out of Help and the release bundle.

- [Local development](develop/local-development.md): the full stack with Aspire, the fake gateway and the test
  users, the start scripts, and running the tests.
- [CI runner](develop/ci-runner.md): the machine that runs the CI workflows, and working with the workflows.

## Reading paths

- **Operator:** [introduction](introduction.md), then an install page for the target: on Compose the
  [quick start](compose-quick-start.md) and the [production setup](production-setup.md) for its options, or
  [Portainer](portainer.md) or [Kubernetes](kubernetes.md), with [sign-in](keycloak.md),
  [optional components](optional-components.md) and [network and ports](network-and-ports.md) beside it. Then the
  [runbook](runbook.md), [backup and restore](backup-and-restore.md),
  [secrets and certificates](secrets-and-certificates.md) and the [upgrade guide](upgrade-guide.md).
- **Platform admin, data protection officer, auditor:** [how it fits together](how-it-works.md), then
  [the admin assistant](admin-assistant.md), [tools](tools.md), [costs](costs.md),
  [public-records requests](public-records.md), [security events](security-events.md) and the
  [accessibility statement](accessibility-statement.md).
- **Developer:** the repository's [README](../README.md), then [local development](develop/local-development.md)
  and the [CI runner](develop/ci-runner.md).
- **Stakeholder:** the [introduction](introduction.md) and its *Where the project stands*, then the
  [changelog](../CHANGELOG.md) and the [roadmap](../plans/roadmap.md).

## Writing a page

A page has one task or one reference, for one reader. It keeps its name while its reader stays, since Help, the
website, the release bundle and the deploy files name it; a split adds pages beside it. A new page goes into this
index under its reader, and into the website's groups (`site/content.mjs`); an operator page also into the release
bundle (`deploy/build-release-bundle.sh`).

Every page starts the same way, and a task page goes on the same way. Nothing is written to fill a heading: a part the
page has nothing true for is left out.

1. `# Title`, then one sentence: what the page is for.
2. **For:** who reads it. **Before you start:** what must be in place, with links.
3. A task page: numbered steps, one action each, with what the reader should see; then *Check it worked*; then *When
   something fails* (symptom, cause, fix).
4. A reference page (ports, events, options): its tables, each row readable alone.
5. Terms explained where first used (stanza, escrow set, pepper, slot, the read-back), or linked to where they are.

On every operator page: no project phase names, work item IDs, issue numbers or design-section citations; a link only
to a page the bundle and Help carry (another page in this folder, not one in `develop/`; the changelog through the
website); prose paragraphs of eight lines at most; lines of 120 characters at most, tables aside.
<!-- K-3 scratch part: not to be merged. -->
