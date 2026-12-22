---
id: K-53
status: done
order: 784
waits-on: []
area: admin
wave: "User decisions (user, 2026-12-21)"
---

# K-53 *Reject* on a document already approved or marked a false positive (#1639) (#1644)

- **Do:** admin design §5.5 (*Documents*) and processing §9.5 (user, 2026-12-21): a wrong approval is corrected directly.
  The API and the worker accept a reject on any document (K-34), so this is the admin UI.
  - A document whose decision is `approved` or `false_positive` offers **Show highlights** and **Reject**, on the
    knowledge base's *Documents* tab and in the source page's personal-data report, to the same users as today. It does
    not offer *Approve* or *False positive* again. When a later set is flagged anew, the document needs a decision and
    offers all three, as today.
  - A rejected document still offers the two undo decisions, and an unflagged document with no decision offers nothing.
  - The rule is one function that both pages use (`piiActionable` is written twice today).
- **Paths:** `src/admin-ui/src/components/documents/PiiActions.vue`, `src/admin-ui/src/views/CollectionView.vue`,
  `src/admin-ui/src/views/SourceView.vue`, `src/admin-ui/src/utils/**`, their specs, `handbook/pages/**`.
- **Done when:**
  - Vitest shows, on both pages, which actions each state offers: needing a decision, approved, false positive, rejected,
    approved but flagged anew, and no decision and no flag;
  - an approved document is rejected in a real browser on the FakeGateway stack, and the row then says *Rejected*;
  - the browser tests (`pilot`, `accessibility`) pass locally, and the handbook says it.
- **Waits on:** nothing.
- **Read:** #1639; admin design §5.5; processing §9.5; K-34's pull request (#1632).
