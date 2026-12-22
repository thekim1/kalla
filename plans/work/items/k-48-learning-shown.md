---
id: K-48
status: done
order: 820
waits-on: [K-45]
area: admin
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-48 What learning did, shown: the run page's site-profile card, the profile's history, one-click rollback (#1663)

- **Do:** admin design §4.5 (site profiles), §5.5.3 (the run page's cards) and §5.8 (site profiles) as changed on
  2026-12-20 (`proposals/self-learning-crawl.md`, finding 5).
  - **The run page:** a *Site profile* card in `RunView.vue` from `Runs.Report.siteProfiles` (the admin API's run DTO
    carries the section): per compared host, the three measures (baseline → run), the drop's reasons in plain English,
    and what the re-learning did (none, queued, scheduled for a date, and K-45's outcome) with a link to the version
    under Settings → Site profiles. Shown only when the section has an entry.
  - **The profile's history:** `GET /api/site-profiles/{id}/versions` returns, per version, origin, state, who created
    and applied it and when, the check's summary, a proposal's reasons (K-45) and `LearnedFromRunId`; the detail on
    Settings → Site profiles lists them, newest first, the run linked to its page.
  - **One-click rollback:** a migration adds `SiteProfiles.PreviousVersionId` (data-model), set wherever a version is
    applied (`SiteProfileRows.ApplyAsync`) to the one it replaces; `POST /api/site-profiles/{id}/rollback` without
    `toVersion` goes to it (409 when there is none; `SiteProfileRollbackRequest.ToVersion`, a required `[Range]` int
    today, `SiteProfileEndpoints.cs:365-366`, becomes optional). The detail gets **Restore the previous version** (one
    click with a confirmation naming the version) beside **Restore to version …**. Times are not used to order versions.
  - The handbook's run and site-profile pages say what the card and the history show
    (`python3 -I scripts/handbook/generate.py`). Texts in `labels.ts` and `messages.ts`.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (one migration),
  `src/Kalla.Domain/Entities/IngestionEntities.cs`, `src/Kalla.Worker.Engine/Commands/SiteProfileCommands.cs` (and where
  `ApplyAsync` lives), `src/Kalla.AdminApi/Sources/SiteProfileEndpoints.cs`,
  `src/Kalla.AdminApi/Sources/RunEndpoints.cs`, `src/admin-ui/src/views/RunView.vue`, `src/admin-ui/src/platform/**`,
  `src/admin-ui/src/api/**`, `src/admin-ui/src/utils/labels.ts`, `messages.ts`, `handbook/`, the tests of each.
- **Done when:**
  - admin API tests: the versions list with origin, who, reasons and the run; a run's detail with `siteProfiles`;
    rollback without `toVersion` after learn → edit → rollback → rollback goes back and forth between the last two
    applied versions, and answers 409 on a profile with one version;
  - a worker test shows `PreviousVersionId` set by a learning, an approval, an edit and a rollback;
  - Vitest covers the card shown and hidden, the history and the one-click restore; the pages are shown in a browser on
    the FakeGateway stack with the demo seed (light and dark, 390 px), and the browser tests run locally.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing any more: K-45 is merged (#1649; the outcome in the report and the proposal's reasons).
- **Read:** admin design §4.5, §5.5.3, §5.8; connectors §5.5 (the report table) and §5.6; data-model `SiteProfiles`.
