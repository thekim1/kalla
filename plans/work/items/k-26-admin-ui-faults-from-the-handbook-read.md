---
id: K-26
status: done
order: 610
waits-on: []
area: admin
wave: "Issue triage (user, 2026-12-12)"
---

# K-26 The admin pages' faults found while the handbook was written (#1260, #1271) (#1592)

- **Do:** fix the faults the two issues list, each checked against `main` on 2026-12-12 (the status tables in the
  issues' last comments name the file and line of each). A big item
  ([`../../proposals/big-item-prs.md`](../../proposals/big-item-prs.md)), one part per page group:
  - **p1 Assistant pages** (#1260): a read-only role is not offered what it cannot do (the draft's fields and *Test*
    disabled for a viewer, 1 and 2); the `gateway_key_required` text names *Edit name and contact* (4); a draft badge
    before the first publish (5); *Shared with us* lists only knowledge bases shared with the assistant's department
    (8); `admin-console` is not listed as an app (9); the *Usage* card for roles without the feedback policy; "this
    platform's key" where the list is the assistant's key's. And the three points the user settled on 2026-12-13
    ([`../../proposals/admin-pages-design-points.md`](../../proposals/admin-pages-design-points.md)): *Access* stays
    visible and read-only for the pipeline and skill editors (3; admin §3.3, no code change); *Keep* goes from the
    assistant test report (6; admin §7.4); the draft's problem list runs publish's key check, so
    `gateway_key_embedding_residency` shows before *Publish*, and `gateway_unavailable` when the gateway does not
    answer (7; V39).
  - **p2 Knowledge base, source, run and publication pages** (#1271: 1 to 5, 10, 11, 13; 11's *Keep* goes from the
    publication page, admin §6.6, §7.2).
  - **p3 Home, Costs, Feedback, Audit log, Apps and keys** (#1271: 6, 8, 9, 12, 15 to 18, 25; and 7: the *Comment*
    filter and column come off the Feedback page until comments are stored, the user, 2026-12-13).
  - **p4 Platform pages and Settings** (#1271: 19 to 24; 23's *Network* half is already fixed).
  #1260 point 10 is not a fault. #1271 point 14 is as designed (the queue's dot has no threshold, admin §5.5.1; the
  queue's alert is K-31's). #1271's design differences are in the design since #1286.
- **Paths:** `src/admin-ui/src/**` (texts only in `labels.ts` and `messages.ts`), `src/Kalla.AdminApi/**` where a fault
  is the API's (`Sources/RunContinuation.cs`, `Sources/RunEndpoints.cs`, `Keys/ClientEndpoints.cs`,
  `Settings/SettingsEndpoints.cs`, `Documents/PiiReportEndpoints.cs`), `src/Kalla.Worker.Evaluation/Preview/**` (the
  publish plan's cost), `docs/costs.md`, `handbook/pages/**` (the sentence that describes each fixed fault),
  `contracts/admin/v1/`, `tests/**`, `tests/e2e/**`.
- **Done when:** every listed point is fixed, or named in the pull request with the reason it is not; each part's pages
  shown in a real browser in the roles the issues name (viewer, department admin, platform admin, reviewer, processing
  editor) at 1,440, 390 and 320 px in the light, dark and Lumen themes, with a keyboard-only pass and a screen-reader
  pass of each changed page (admin §5.12, *How a change is checked*); the handbook follows
  (`scripts/handbook/check.py`), the browser tests run locally and are named in each part; the changed test classes pass
  10 repeats. Closes #1260 and #1271 (the points left for the design get an issue of their own).
- **Waits on:** nothing.
- **Read:** #1260 and #1271 with their status tables; admin §3.3, §5.5, §5.12; the handbook pages of each group.
