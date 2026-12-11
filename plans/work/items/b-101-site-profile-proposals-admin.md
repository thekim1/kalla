---
id: B-101
status: done
order: 320
waits-on: [A-46]
area: admin
wave: "P2 wave 3: ingestion breadth"
---

# B-101 Site-profile proposals in the admin (for A-46) (#1457)

- **Do:** admin §4.5's `POST /api/site-profiles/{id}/versions/{v}/approve` and `/reject` (`Admin`, the commands
  `approve-site-profile` and `reject-site-profile` with `decidedBy`, audited); the site-profile list and detail showing a
  proposal with its check result (words lost per sample page, empty pages, boilerplate share) and the before/after
  texts; Home's *Needs attention* row for site-profile proposals (platform admins); the source page's profile line with
  `learned` versions.
- **Paths:** `src/Kalla.AdminApi/**`, `contracts/admin/**`, `src/admin-ui/**` (not `src/platform/**`; the platform
  pages' part through an `area:admin` issue), `labels.ts`, `messages.ts`, `tests/**` (b's).
- **Done when:** API tests for approve and reject (roles, a version not `proposed` refused, the command enqueued); the
  attention item; Vitest for the proposal view; shown in a browser with a seeded proposal.
- **Waits on:** A-46 (the command contracts).
- **Read:** connectors §5.6; admin §4.5 (*Site profiles*), §4.7, §5.5.1, §5.8.
