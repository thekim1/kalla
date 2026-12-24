---
id: K-61
status: done
order: 814
waits-on: [K-60]
area: admin
wave: "Sources that need a sign-in (user, 2026-12-22)"
---

# K-61 The connection is approved for a year, and its hosts are reserved (#1658) (#1722)

- **Do:** the proposal's *Choice 3*: the source's admin (`Manage`) states account, consent and readers; a platform admin
  approves hosts, method, account and consent for 12 months. A new host, account, method or wider readers need a new
  approval. Home reminds 30 days before the end; then the crawl stops, and after 90 more days the closed content leaves the
  index until somebody renews. An approved closed host is reserved: no other source, preflight or preview fetches it, and
  previews of it are for `Manage` in the owning department, audited. Hosts closed before this item are approved again.
- **Paths:** as K-60, with `src/Kalla.Worker.Engine/**` (the stop, the 90 days) and `src/Kalla.Worker.Evaluation/Preview/**`.
- **Done when:** tests for each step with a fake clock, for the reservation from every path that can fetch, and for the
  renewal bringing the content back without a crawl; the browser tests locally; the handbook. 10 repeats.
- **Waits on:** K-60.
- **Read:** the proposal, *Choice 3*; admin design §5.5, §8 (Home).
