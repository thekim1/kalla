---
id: K-10
status: done
order: 63
waits-on: [K-9]
area: docs
wave: "Docs structure (user, 2026-12-04; #1378)"
---

# K-10 Admin and compliance: the admin assistant, tools, how it works, security events

- **Do:** new `admin-assistant.md` (what it sends, switching it on, limits, operating it: from `how-it-works.md`,
  `production-setup.md` and `runbook.md`) and `tools.md` (hosted MCP servers and `/mcp`: setup per target and
  operation, from `production-setup.md`, `runbook.md`, `portainer.md`, `kubernetes.md`). `how-it-works.md`: *MCP*
  as built (`/mcp` and `search_knowledge`), the handbook search off by default, skills and tools added, the admin
  assistant cut to what it is with a link. `security-events.md`: 5014's `SourceKind`, the reason `skill_audience`,
  6005's label, "once tools are built", the design citations (the test gap is #1381).
  `accessibility-statement.md`: the tested scope from `tests/e2e/specs/accessibility.spec.ts`, plain words for the
  plans and section references. Each claim checked again against `src/`. Template (§4); bundle, website and
  evaluation questions as in K-8.
- **Paths:** `docs/admin-assistant.md`, `docs/tools.md`, `docs/how-it-works.md`, `docs/security-events.md`,
  `docs/accessibility-statement.md`, `docs/production-setup.md`, `docs/runbook.md`, `docs/portainer.md`,
  `docs/kubernetes.md` (the moved sections only), `handbook/**` links, `deploy/build-release-bundle.sh`,
  `site/content.mjs`, `scripts/evaluation/handbook/questions.jsonl`, files that link to moved sections (grep),
  `plans/**` links only.
- **Done when:** the admin assistant and tools each have one page; no statement on these pages contradicts `src/`;
  `SecurityEventsDocTests` passes; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-9.
- **Read:** `plans/archive/proposals/docs-structure.md`; admin design §18, §19; tools design.
