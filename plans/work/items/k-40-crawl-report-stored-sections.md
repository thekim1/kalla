---
id: K-40
status: done
order: 740
waits-on: []
area: worker
wave: "Crawl run report (user, 2026-12-14)"
---

# K-40 The crawl report's failures, traps and deletions, from what is stored (#1530)

- **Do:** connectors §5.5 (user, 2026-12-14): the report sections whose data is already stored, written by the
  worker into `Runs.Report` and shown on the run page (admin §5.5.3). Nothing new is counted during the traversal.
  - **The count basis** is the run's counters' own: each document's or identity's latest item in the run,
    `superseded` items left out (`RunStore.LatestOutcomesCte`, `Runs.cs:53`), read before the reconcile commit. A page
    that failed in the run and is removed as `persistent-failure` in the same reconcile
    (`DeletionCandidates.FromTraversal`, `DeletionProposals.cs:69`) gets a later `deleted` item, so it counts in
    `failures` and not in the *Failed* tile; the totals need not add up to it.
  - **`failures`**, written in `CrawlSourceRunner.PrepareReconcileAsync` (`:429`, beside `completeness` and `verdict`):
    the latest items whose outcome is `failed`, `blocked`, `too-large`, `unsupported`, `encrypted` or `malware`,
    counted per outcome and `Reason`, each with up to 10 example identities (lowest `Id` first). **Broken links** are
    counted on their own: `failed` items with reason `http.404` and no `DocumentId` (a URL that never had a document,
    `DocumentIngest.cs:117`), with up to 10 examples. The counts are exact; only the examples are capped. A
    `retry-failed` or `reprocess` run ends without a reconcile (`CrawlSourceRunner.cs:315-318`) and gets none of the
    four sections.
  - **`traps`**: `CrawlRuns.TrapStats` (kind → `{ count, example }`, written by `PostgresCrawlStore.RecordTrapsAsync`),
    copied as it stands; absent when the run met no trap.
  - **`summary`**, a new section: `lastmodSkipped`, the latest items `unchanged` with reason `crawl.lastmod_skip`
    (`CrawlSourceRunner.cs:391`, `DocumentIngest.cs:167-169`). A skipped page whose live set is not current (after a
    pipeline change) is processed again and counts under that outcome instead; a 304 on a live document leaves an
    `unchanged` item with no reason and is not counted here. The rest of §5.5's *Summary* row stays later.
  - **`deletions`**, for every source type's `sync` or `continue` run: per reason, the count of proposals per
    `ProposalDecisions` value (`pending`, `applied`, `confirmed`, `rejected`, `dropped`, `superseded`), from the
    proposals `DeletionProposalLifecycle.Reconcile` returns in `SyncJobHandler` (`:239`), merged in the reconcile commit
    as the crawl report is (`RunStore.AddReportAsync`). It is written again wherever a run's proposals change decision:
    `ConfirmDeletionHandler` and `RejectDeletionHandler` (`Commands/DeletionCommands.cs`) in their commit, and the older
    run's section where a newer run supersedes its waiting proposal (`SyncJobHandler.cs:231-237`). A URL-list or upload
    run's report then holds `deletions` only; `crawls.RecordIncompleteRunsAsync` (`SyncJobHandler.cs:269-272`) stays
    crawl-only (it runs today whenever `report` is not null).
  - **The run page** (`RunView.vue`) gets three cards after the report card: *Failures by reason* (the reason in plain
    English through `jobMessage`, the count, the examples behind a disclosure, and a link that filters the run's items
    to that reason), *Traps* and *Deletions*. The API takes `reason` already (`GET /api/runs/{id}/items`); the client's
    `runs.items` (`api/index.ts:268`) and the table get a reason filter beside *Only failed*. The list shows every item
    with that reason, earlier attempts included, so it can hold more rows than the card counts; the link says "items",
    not "documents". Each card shows only when its section has an entry; the report card adds `summary.lastmodSkipped`
    as a line. Texts go in `labels.ts` and `messages.ts`.
  - **The admin assistant's `get_run`** cuts the report at `AdminToolRegistry.MaxText` (8,000 characters,
    `AdminTools.Runs.cs:35`). It leaves the `failures` examples out (the counts stay), which keeps the report short
    but does not guarantee it fits; a longer report is cut as today, with its marker. Its description
    (`AdminTools.cs:115`), which already names "failures by reason", names traps and deletions too.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`CrawlSourceRunner`, `SyncJobHandler`, `Runs.cs`),
  `src/Kalla.Worker.Engine/Commands/DeletionCommands.cs`, `src/Kalla.Worker.Connectors/Connectors/Crawl/**` (only
  if a report helper belongs there), `src/Kalla.AdminApi/**` (the `Run` report DTO, `get_run`),
  `src/admin-ui/src/**` (`RunView.vue`, `api/index.ts`, `api/types.ts`, `labels.ts`, `messages.ts`, specs),
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.AdminApi.Tests/**`, `docs/` (the operator's page on the run page, if
  one describes it).
- **Done when:** worker tests show:
  - on a crawl run with failed, blocked and 404 items (one URL failing, then succeeding, in the same run), a trap, a
    `lastmod` skip, a 304 and a held deletion: each count exact on the latest-item basis, the examples capped at 10,
    broken links apart from the other `http.404`, `traps` equal to `TrapStats`, `lastmodSkipped` counting the skip and
    not the 304;
  - `deletions` on three runs: one confirmed, one rejected, one superseded by a newer run, each section rewritten;
  - a URL-list run and an upload run with a deletion get `deletions` and no crawl sections, and no incomplete-runs
    record.

  `get_run`'s test shows the report without the examples and with the counts. The run page's Vitest specs cover each
  card shown and hidden and the reason filter; the page is shown in a browser on the FakeGateway stack with the demo
  seed (light and dark, 390 px), and the browser tests run locally. The changed classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** connectors §5.5 (the table) and §13 (the deletion guard and the proposals); admin §5.5.3 (the run page);
  engine §10.2 (run items); the report code in `CrawlSourceRunner.PrepareReconcileAsync`.
