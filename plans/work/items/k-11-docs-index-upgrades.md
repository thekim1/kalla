---
id: K-11
status: done
order: 64
waits-on: [K-10]
area: docs
wave: "Docs structure (user, 2026-12-04; #1378)"
---

# K-11 The index, the introduction and the upgrade pages

- **Do:** `docs/README.md`, the index by reader (§3's groups and reading paths, with the page template of §4 for
  writers); `OPERATIONS_EXCLUDED` gains `README.md`. `introduction.md`: features and services as of the release,
  *Where the project stands* (the changelog, the roadmap) for stakeholders, links that work in Help.
  `upgrade-guide.md`: a contents line, then *Upgrade procedure (Compose host)*, *Image pins* (with
  `KALLA_MCP_KOMMUN_IMAGE`), *Superuser steps*, *Change types* and a rollback section, then the release notes,
  unchanged; the doctor's `--env-file` sentence as `deploy/doctor.sh` does it; vocabulary out of the current text
  only. `zero-downtime-updates.md`: the releases that cannot roll as the upgrade guide says, *Update* in step with
  the upgrade procedure, the profile services after the script (#1380). The root `README.md`'s docs list follows the
  index and drops the archived pages' links; `site/content.mjs` groups match the index.
- **Branch:** `design/k-11-docs-index-upgrades` (the root `README.md` and `plans/**` links are protected paths, K-2).
- **Paths:** `docs/README.md`, `docs/introduction.md`, `docs/upgrade-guide.md`, `docs/zero-downtime-updates.md`,
  `README.md` (its docs list), `scripts/handbook/generate.py`, `site/content.mjs`,
  `scripts/evaluation/handbook/questions.jsonl`, files that link to moved sections (grep), `plans/**` links only.
- **Done when:** every `docs/` page is in the index under its reader, and the website's groups match it; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-10.
- **Read:** `plans/archive/proposals/docs-structure.md`; `plans/platform/repo-and-deployment.md` §7.5.
