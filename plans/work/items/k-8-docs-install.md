---
id: K-8
status: done
order: 61
waits-on: [K-7]
area: docs
wave: "Docs structure (user, 2026-12-04; #1378)"
---

# K-8 The install pages: one path per target, shared steps once

- **Do:** as `plans/archive/proposals/docs-structure.md` §3 *Where each page's text comes from* says for the install pages:
  `production-setup.md` stays the Compose reference and gives its optional components to a new
  `optional-components.md` and its sign-in step to `keycloak.md` (every provider: Keycloak, Entra ID, AD FS, the
  `/mcp` client); its *Portainer* and *Kubernetes* sections become one line each; its tools and admin-assistant
  sections stay until K-10. `portainer.md`: the upgrade from before the rename becomes a link to the page at
  `v0.12.0`. Fix the stale statements the proposal's §2 lists for `compose-quick-start.md`, `production-setup.md`,
  `portainer.md`, `kubernetes.md`, `keycloak.md` and `network-and-ports.md`, each checked again against
  `deploy/` and `src/`; add `deploy/doctor.sh` where an install ends; say where a restore is missing (#1379). Each
  page gets the template (§4); design citations, phase names, item IDs and issue numbers out. New pages go into
  `deploy/build-release-bundle.sh` and `site/content.mjs`; questions of the evaluation whose section moved get the
  new page.
- **Paths:** `docs/compose-quick-start.md`, `docs/production-setup.md`, `docs/optional-components.md`,
  `docs/portainer.md`, `docs/kubernetes.md`, `docs/keycloak.md`, `docs/network-and-ports.md`,
  `deploy/build-release-bundle.sh`, `site/content.mjs`, `scripts/evaluation/handbook/questions.jsonl`, files that
  link to moved sections (grep), `plans/**` links only.
- **Done when:** each install target has one numbered path and every shared step is written once; no statement on
  these pages contradicts `deploy/` or `src/`; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-7.
- **Read:** `plans/archive/proposals/docs-structure.md`; `deploy/init-deployment.sh`, `deploy/portainer/`,
  `deploy/kubernetes/`.
