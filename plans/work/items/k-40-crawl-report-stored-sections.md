---
id: K-40
status: ready
order: 740
waits-on: []
area: worker
wave: "Crawl run report (user, 2026-12-14)"
---

# K-40 The crawl report's failures, traps and deletions, from what is stored

- **Do:** connectors §5.5 (user, 2026-12-14): the report sections whose data is already stored, written by the
  worker into `Runs.Report` and shown on the run page (admin §5.5.3). Nothing new is counted during the traversal.
  - **`failures`**, written in `CrawlSourceRunner.PrepareReconcileAsync` (`:429`, beside `completeness` and `verdict`):
    the run's `RunItems` whose outcome is `failed`, `blocked`, `too-large`, `unsupported`, `encrypted` or `malware`,
    counted per outcome and `Reason`, each with up to 10 example identities (lowest `Id` first). **Broken links** are
    counted on their own: `failed` items with reason `http.404` and no `DocumentId` (a URL that never had a document,
    `DocumentIngest.cs:117`), with up to 10 examples. The counts are exact; only the examples are capped.
  - **`traps`**: `CrawlRuns.TrapStats` (kind → `{ count, example }`, written by `PostgresCrawlStore.RecordTrapsAsync`),
    copied as it stands; absent when the run met no trap.
  - **`summary`**, a new section: `lastmodSkipped`, the `unchanged` items with reason `crawl.lastmod_skip`
    (`CrawlSourceRunner.cs:391`), the pages the run never requested. A 304 leaves an `unchanged` item with no reason,
    so it is not counted apart here; the rest of §5.5's *Summary* row stays later.
  - **`deletions`**, for every source type: per reason, `proposed`, `applied` and `held`, from the proposals
    `DeletionProposalLifecycle.Reconcile` returns in `SyncJobHandler` (`:239`). It is merged in the reconcile commit,
    as the crawl report is (`RunStore.AddReportAsync`). `ConfirmDeletionHandler` and `RejectDeletionHandler`
    (`Commands/DeletionCommands.cs`) write the section again in their own commit, so the run page shows the decision's
    outcome (`applied`, and `rejected` or `dropped` from `ProposalDecisions`).
  - **The run page** (`RunView.vue`) gets three cards after the report card: *Failures by reason* (the reason in plain
    English through `jobMessage`, the count, the examples behind a disclosure, and a link that sets the items table's
    `reason` filter, which `GET /api/runs/{id}/items` already takes), *Traps* and *Deletions*. Each card shows only when
    its section has an entry; the report card adds `summary.lastmodSkipped` as a line. Texts go in `labels.ts` and
    `messages.ts`. The admin assistant's `get_run` returns the report as it is; its description (`AdminTools.cs:115`)
    already names "failures by reason", which the report holds from this item on, and names traps and deletions too.
- **Paths:** `src/Kalla.Worker.Engine/Engine/**` (`CrawlSourceRunner`, `SyncJobHandler`, `RunStore`),
  `src/Kalla.Worker.Engine/Commands/DeletionCommands.cs`, `src/Kalla.Worker.Connectors/Connectors/Crawl/**` (only
  if a report helper belongs there), `src/Kalla.AdminApi/**` (the `Run` report DTO, the `get_run` description),
  `src/admin-ui/src/**` (`RunView.vue`, `api/types.ts`, `labels.ts`, `messages.ts`, specs),
  `tests/Kalla.Worker.Tests/**`, `tests/Kalla.AdminApi.Tests/**`, `docs/` (the operator's page on the run page, if
  one describes it).
- **Done when:** worker tests show, on one crawl run with failed, blocked and 404 items, a trap and a held deletion:
  each count exact, the examples capped at 10, broken links apart from the other `http.404`, `traps` equal to
  `TrapStats`, and `deletions` before and after a confirm and after a reject. A URL-list run gets `deletions` and no
  crawl sections. The run page's Vitest specs cover each card shown and hidden; the page is shown in a browser on the
  FakeGateway stack with the demo seed (light and dark, 390 px), and the browser tests run locally. The changed classes
  pass 10 repeats.
- **Waits on:** nothing.
- **Read:** connectors §5.5 (the table) and §13 (the deletion guard and the proposals); admin §5.5.3 (the run page);
  engine §10.2 (run items); the report code in `CrawlSourceRunner.PrepareReconcileAsync`.
