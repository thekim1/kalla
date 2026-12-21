---
id: K-35
status: done
order: 690
waits-on: [K-33]
area: admin
wave: "Triage proposals (user, 2026-12-13)"
---

# K-35 Personal-data review: the false positives per type for platform admins (#1376 step 4) (#1634)

- **Do:** step 4 of [`../../proposals/pii-review.md`](../../proposals/pii-review.md) as processing §9.5 states it: on
  *Settings* → *Personal data*, beside `Settings.PiiFlagRules`, platform admins see, per fired type, the documents whose
  decision is `false_positive` with `PiiDecidedAt` in the last 90 days, read from `Documents` (each document's
  latest decision), with links. It is a report only.
- **Paths:** `src/Kalla.AdminApi/**` (`GET /api/pii/false-positives`, admin §4.5), `contracts/admin/v1/**`,
  `src/admin-ui/src/**`, `handbook/**`, `tests/**`.
- **Done when:**
  - a test counts the types over the window and leaves out other decisions and older ones;
  - the endpoint is platform-admin only;
  - the section is shown in a real browser;
  - the changed classes pass 10 repeats.

  The last of K-33 to K-35 closes #1376.
- **Waits on:** K-33.
- **Read:** as K-33; admin §5.10.
