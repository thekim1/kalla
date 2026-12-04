---
id: K-7
status: done
order: 60
waits-on: []
area: docs
wave: "Docs structure (user, 2026-12-04; #1378)"
---

# K-7 Developer pages in `docs/develop/`, current and without project vocabulary

- **Do:** `git mv` `docs/local-development.md` and `docs/ci-runner.md` to `docs/develop/` and repoint every link and
  citation (docs, the root `README.md`, `plans/` links only, `src/`, `tests/`, `scripts/`, `.github/`, the
  handbook). In `local-development.md`: add the `mcp-kommun` AppHost resource and the realm's `kalla-tools` and
  `kalla-mcp-kommun` clients, drop the "src/admin-ui does not exist yet" leftover, take in `p1a-local-run.md` §4.4–4.5
  (the dev seed script, the SQL checks, the `/v1/retrieve` call), and take the project vocabulary out (issue numbers,
  item IDs, phase names, "stream"). In `ci-runner.md`: add release's `portainer_upgrade_from` input; issue numbers
  out. `scripts/handbook/generate.py`'s `OPERATIONS_EXCLUDED` drops the two; `site/content.mjs` points its
  *Local development* entry at the new path under a *Develop* group (slug unchanged).
- **Paths:** `docs/develop/**`, `docs/local-development.md`, `docs/ci-runner.md`, `README.md` (links),
  `scripts/handbook/generate.py`, `site/content.mjs`, files that link to the two pages (grep), `plans/**` links only.
- **Done when:** the two pages are in `docs/develop/`, current against `src/Kalla.AppHost/`, `dev/keycloak/` and
  `.github/workflows/`, with no item ID, issue number or phase name; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** nothing.
- **Read:** `plans/archive/proposals/docs-structure.md` §2, §3, §4, §5.
