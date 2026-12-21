---
id: K-34
status: done
order: 680
waits-on: [K-33]
area: admin
wave: "Triage proposals (user, 2026-12-13)"
---

# K-34 Personal-data review: reject a document, in every collection (#1376 step 3) (#1632)

- **Do:** step 3 of [`../../proposals/pii-review.md`](../../proposals/pii-review.md) as processing §9.5 and engine §14
  state it:
  - **The command.** `reject-pii-document` (dedup `pii-reject:{documentId}`, contract schemas) and
    `POST /api/documents/{id}/pii-reject` (Manage, reason ≥ 10, audit `pii.reject`).
  - **The worker** sets `PiiDecision = rejected` and `PiiCleared*` to NULL, and moves the live set to `held` in every
    collection.
  - **The swap rule.** `StateFor` and its callers (the swap, `SwapAsync`, the pending sweep, the preview) hold every
    set of a rejected document before the public-only return.
  - **Undoing it.** A clear undoes a reject even when the current set is not flagged (the `PiiNotFlagged` guard lets
    it through).
  - **The dialog** spells out the consequence, and for a crawled page offers an `exclude` pattern for its URL.
- **Paths:** as K-33, plus `contracts/jobs/v1/command.reject-pii-document.*` and
  `src/Kalla.Worker.Evaluation/Preview/**`.
- **Done when:** tests show:
  - a reject in a public and in an internal collection, held at once, and still held after the collection is made
    non-public;
  - a new version of the document staying held;
  - the drift sweep and a rollback swap-back not releasing it;
  - a rejected document that was cleared before reads as not cleared (no *Cleared for public*, not in `pii=cleared`);
  - a clear undoing it.

  The changed classes pass 10 repeats. The dialog is shown in a real browser and the browser tests run locally.
- **Waits on:** K-33 (the decision columns and the command's verdict).
- **Read:** as K-33; engine §14 rule 3; connectors §5.2.
