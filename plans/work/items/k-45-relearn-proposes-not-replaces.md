---
id: K-45
status: done
order: 790
waits-on: []
area: connectors
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-45 Re-learning proposes instead of replacing a hand-checked profile; a sample floor; the outcome reported (#1649)

- **Do:** connectors §5.6 as changed on 2026-12-20 (`proposals/self-learning-crawl.md`, findings 2 to 4 and 13). Worker,
  and the admin API's create; no migration (`SiteProfiles.AppliedVersionId` is nullable already).
  - **Proposed, not applied**, in the re-learning's commit (`LearnedSiteProfiles.cs:165-195`): a version whose check
    passes is still stored `proposed` when the applied version's origin is `manual`, or when
    `SiteProfileFollowUp.ChangesCrawl(applied, learned)` is true (with `excludedTypes` kept, only an identity change can
    make it so). The reasons (`check`, `manual`, `identity`) are written into the version's `Sample` beside the check
    (`src/Kalla.Pipelines/SiteProfiles/SiteProfileSample.cs` and its contract). A first learning (no applied version) is
    applied as today.
  - **Kept from the applied version**, before the check and the `unchanged` comparison: `excludedTypes`,
    `lastmodReliable`, the union of the applied and the learned `ignoreQueryParams`, and the applied `identityRule` when
    the identity check got fewer than two answers (`SiteProfileLearning.VerifyIdentityAsync`, `:189-224`, which today
    returns no rule then). With umea.se's manual profile (`contracts/site-profiles/v1/www.umea.se.profile.json`) a
    re-learning then differs only where learning saw something.
  - **A floor on the sample:** fewer than 10 HTML pages fails `site_profile.small_sample` beside `no_sample`
    (`SiteProfileLearning.cs:100-110`); the host keeps its preset or its applied version, and the learning is deferred
    as `no_sample` is.
  - **A failed first learning waits a week:** it inserts a `SiteProfiles` row (today's `DeferSql` only updates one,
    `LearnedSiteProfiles.cs:74-76`) with no applied version and `NextLearnAfter` a week on. The first-sync trigger
    (`CrawlSourceRunner.cs:142-144`, `:251-289`) learns when the host has no row, or a row with no applied version whose
    `NextLearnAfter` has passed. Every reader of `SiteProfiles` copes with such a row: `PostgresSiteProfileReader`, the
    re-learn trigger's join, the edit command (a first manual edit on such a row applies it), the admin list (it shows
    the host with no version), and `POST /api/site-profiles`, which refuses an existing row today
    (`SiteProfileEndpoints.cs:98`) and must take a row with no applied version as the host's first manual version, so a
    platform admin can still set what learning missed.
  - **The outcome in the report:** when a re-learning queued by a run finishes, it merges `outcome` (`applied`,
    `proposed`, `unchanged`, `failed`) and `version` into that host's entry of the queuing run's `siteProfiles` (the
    payload's `RunId`, stored as `LearnedFromRunId`): in the version's commit, or for `failed` (`no_sample`,
    `small_sample`, which return without a commit today, `SiteProfileLearning.cs:100-110`) in a write of its own. The
    comparisons keep `>=`; §5.6 says "by at least".
  - New SQL statements regenerate `tests/Kalla.Worker.Tests/sql-shapes.json` (`KALLA_UPDATE_CONTRACTS=1`).
- **Paths:** `src/Kalla.Worker.Engine/Commands/LearnedSiteProfiles.cs`,
  `src/Kalla.Worker.Engine/Commands/SiteProfileCommands.cs`, `src/Kalla.Worker.Engine/Engine/CrawlSourceRunner.cs`,
  `src/Kalla.Worker.Engine/Engine/SiteProfileRelearnTriggers.cs`,
  `src/Kalla.Worker.Evaluation/Preview/SiteProfileLearning.cs`,
  `src/Kalla.Worker.Processing/Processing/Html/SiteProfileLearner.cs`,
  `src/Kalla.Worker.Connectors/Connectors/Persistence/PostgresSiteProfileReader.cs`,
  `src/Kalla.Pipelines/SiteProfiles/**`, `contracts/` (the sample's schema, if it has one),
  `tests/Kalla.Worker.Tests/**`, `src/Kalla.AdminApi/Sources/SiteProfileEndpoints.cs` (the list and the create on a row
  with no version), `tests/Kalla.AdminApi.Tests/**`.
- **Done when:** worker tests show:
  - umea.se's manual profile re-learned on the fixture site after the `article` redesign
    (`SiteProfileRelearnCheckTests.Redesign`): stored `proposed` with the reason `manual`, the applied version and its
    five hand-set `ignoreQueryParams` unchanged, no follow-up sync;
  - a learned profile re-learned while only one id-only URL answers: the applied rule kept, the version applied when the
    text check passes, no full `sync`;
  - a re-learning that finds a new noise parameter: `proposed` with the reason `identity`;
  - a host whose sample has 9 HTML pages: `small_sample`, no version, a row with `NextLearnAfter` a week on; a sync a
    day later enqueues no learning, one eight days later does;
  - the run report's `siteProfiles` entry carries `outcome` and `version` after the re-learning it queued, and `failed`
    after one whose sample was too small;
  - an admin API test creates a manual profile on a host whose first learning failed.

  The changed test classes pass 10 repeats (`SiteProfileLearningTests` was flaky once, #1417).
- **Waits on:** nothing.
- **Read:** connectors §5.6, §12.3 and §13 (the deletion guard); `proposals/self-learning-crawl.md` (findings 2, 3, 4
  and 13); the A-46 result rows for #137 and #159 in `plans/archive/work/results-to-v0.14.0.md`.
