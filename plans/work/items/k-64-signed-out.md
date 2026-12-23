---
id: K-64
status: waiting
order: 817
waits-on: [K-63]
area: connectors
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-64 A closed source notices that it is signed out (#1658)

- **Do:** the proposal's *Knowing that it is signed out*: a check page (an address and a text only shown when signed in),
  picked from the preview; asked at the start, at intervals and before anything is deleted. When it fails the run stops as
  *signed out*, stores and deletes nothing, puts back documents changed since the last good check, and tries one new sign-in
  where the method can. Home shows it at once; known expiry dates warn 30 days ahead.
- **Paths:** `src/Kalla.Worker.Connectors/**`, `src/Kalla.Worker.Engine/**`, `src/Kalla.AdminApi/**`, `src/admin-ui/src/**`,
  `handbook/**`, `docs/runbook.md`, tests.
- **Done when:** tests of a session that ends before, during and at the end of a run, with content kept and put back; no
  repeated sign-in; the Home item appears and clears. The browser tests locally. 10 repeats.
- **Waits on:** K-63.
- **Read:** the proposal; connectors §13.
