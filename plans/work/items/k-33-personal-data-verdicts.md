---
id: K-33
status: done
order: 670
waits-on: []
area: admin
wave: "Triage proposals (user, 2026-12-13)"
---

# K-33 Personal-data review: approve and false positive, the decision on the report and Home (#1376 step 2) (#1615)

- **Do:** step 2 of [`../../proposals/pii-review.md`](../../proposals/pii-review.md) as Decisions "Personal data" and
  processing §9.5 state it (user, 2026-12-13):
  - **The columns.** `Documents.PiiDecision`, `PiiDecidedAt`, `PiiDecidedBy` and `PiiFalsePositiveTypes`, in a
    migration of their own (data-model §2.2).
  - **The command.** `clear-pii-flag` takes a `verdict` and the false-positive types (its contract schemas), and the
    endpoint takes them (admin §4.5).
  - **The audit action** is `pii.clear`, as the design says (the code logs `pii-clear`), with the verdict.
  - **A re-flag reopens the review**, wherever a set is marked flagged: the swap, `PiiLifecycle.SwapAsync` and the
    pending sweep.
  - **The report.** It covers every source in a public collection, held sets that are not flagged included, and gains
    a decision column and `notReviewed`.
  - **Home.** *Needs attention* counts a flagged set with no current decision.
  - **The UI.** The document page's decision dialog gets approve and false positive with the types; the report gets
    its *Decision* column and *Not reviewed* filter (texts in `labels.ts` and `messages.ts`); the handbook pages
    follow.
- **Paths:** `src/Kalla.Domain/**`, `src/Kalla.Infrastructure/Persistence/**`, `src/Kalla.Pipelines/Jobs/**`,
  `contracts/jobs/v1/command.clear-pii-flag.*`, `contracts/admin/v1/**`, `src/Kalla.AdminApi/Documents/**`,
  `src/Kalla.AdminApi/Home/**`, `src/Kalla.AdminApi/Common/CommandJobs.cs`, `src/Kalla.Pipelines/Schemas/**`,
  `src/Kalla.Worker.Engine/**` (the command, the swap), `src/Kalla.Worker.Processing/Processing/Persistence/**`,
  `src/Kalla.Worker.Processing/Processing/Pii/**`, `src/admin-ui/src/**`, `handbook/**`, `tests/**`, `tests/e2e/**`.
- **Done when:** tests show:
  - a clear with each verdict and its stored decision;
  - a false positive refused without types, or with a type that did not fire;
  - a re-flag above the decided counts reopening an approve, both held and, in a `report` source, live;
  - the report of a `hold` source with the decision and *Not reviewed*;
  - Home's count by the one rule.

  The changed classes pass 10 repeats. The pages are shown in a real browser and the browser tests run locally.
- **Waits on:** nothing.
- **Read:** #1376; the proposal, *Steps 2 to 4*; Decisions "Personal data"; processing §9.5; admin §4.5, §5.5.1, V26;
  data-model `Documents`; B-63's pull request #963.
