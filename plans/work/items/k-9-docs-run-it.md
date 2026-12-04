---
id: K-9
status: done
order: 62
waits-on: [K-8]
area: docs
wave: "Docs structure (user, 2026-12-04; #1378)"
---

# K-9 Running it: the runbook split by task

- **Do:** as `plans/archive/proposals/docs-structure.md` §3 says for `runbook.md`: new `backup-and-restore.md` (with
  `test-host.md`'s restore-drill details), `secrets-and-certificates.md` (with `upgrade-guide.md`'s *Certificate and
  secret rotation* and the renewal steps of `production-setup.md`'s *Internal TLS*), `costs.md`, `public-records.md`;
  *Portainer and other hosts without shell access* into `portainer.md`, *Host firewall* into
  `network-and-ports.md`. `runbook.md` keeps ownership, everyday commands, daily checks (with `doctor.sh`), updates
  and restarts, crawl politeness, adding a department and incidents, with a contents line. Fix the stale statements
  of §2 (tool servers page, the firewall override's env file, the firewall table, the restart timer only with
  `--hardened`, backup retention, the escrow list), each checked again against `deploy/` and `src/`. Template (§4);
  vocabulary and design citations out. Bundle, website and evaluation questions as in K-8.
- **Paths:** `docs/runbook.md`, `docs/backup-and-restore.md`, `docs/secrets-and-certificates.md`, `docs/costs.md`,
  `docs/public-records.md`, `docs/portainer.md`, `docs/network-and-ports.md`, `docs/upgrade-guide.md` (the rotation
  section only), `docs/production-setup.md` (*Internal TLS* only), `handbook/**` links,
  `deploy/build-release-bundle.sh`,
  `site/content.mjs`, `scripts/evaluation/handbook/questions.jsonl`, files that link to moved sections (grep),
  `plans/**` links only.
- **Done when:** each task an operator does has one page and one place; checks:
  `python3 -I scripts/check-doc-refs.py` (0 misses), `python3 -I scripts/handbook/generate.py` then `--check`,
  `python3 -I scripts/handbook/check.py --release`, `scripts/unreleased.py check`, `scripts/plan-entries.py check`;
  Markdown lines of 120 characters at most; the changed pages looked at as rendered (GitHub, and Help on a local stack
  when a handbook path changes); `changes/<branch>.md` (and `.upgrade.md` when a page an operator uses moved); the PR
  says whether recall@5 needs a re-run.
- **Waits on:** K-8.
- **Read:** `plans/archive/proposals/docs-structure.md`; `deploy/host/`, `deploy/escrow-keys.sh`, `deploy/restore-pitr.sh`.
