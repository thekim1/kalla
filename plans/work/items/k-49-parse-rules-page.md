---
id: K-49
status: ready
order: 830
waits-on: []
area: admin
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-49 Parse rules on their own page, with a preview of an unsaved rule

- **Do:** admin design §4.5 (*Parse rules*), §5.8 and processing §3.5 as changed on 2026-12-20
  (`proposals/self-learning-crawl.md`, finding 9). Today the rules can only be queued as raw `Jobs` rows.
  - **The API** (a new `ParseRuleEndpoints.cs` beside the site profiles'): the four endpoints of the table, platform
    admins only. The list reads `content."ParseProfiles"` and the built-in rules; their definitions move from
    `ParseRules.cs` (`:59-75`) to `Kalla.Pipelines`, so the admin API lists them without the worker's library and the
    worker matches the same data. Edit and disable queue the `command` jobs `edit-parse-rule` and `disable-parse-rule`
    (`CommandJobs.cs` gains them) with `decidedBy`, checked against their contracts
    (`contracts/jobs/v1/command.edit-parse-rule.payload.schema.json`), audited as the site profiles' are.
  - **The preview of an unsaved rule:** `StagePreviewPayload` gains `CandidateRule` (the `edit-parse-rule` rule shape).
    The worker's preview matches it first among the admin rules as `candidate@{hash}`, so its parse key is its own, runs
    up to `clean` on at most 5 documents of the rule's level, and returns per document the text and the score
    (processing §8) with the live rules and with the candidate, and whether the candidate matched. Nothing but the
    preview's blobs is stored; the live chunk sets are untouched.
  - **The page:** Settings → *Parse rules*, a generic resource (`resources.ts`): the list (built-ins read-only), the
    drawer the generic form of the rule, **Preview** with up to 5 documents picked by search, **Save** and **Disable**.
    Texts in `labels.ts` and `messages.ts`; a handbook page for parse rules.
- **Paths:** `src/Kalla.AdminApi/**` (`ParseRuleEndpoints.cs`, `Common/CommandJobs.cs`), `src/Kalla.Pipelines/**` (the
  built-in rules' data, `Jobs/PreviewPayloads.cs`), `src/Kalla.Worker.Processing/Processing/Parse/**`,
  `src/Kalla.Worker.Evaluation/Preview/**`, `contracts/jobs/v1/` (the preview payload), `src/admin-ui/src/platform/**`,
  `src/admin-ui/src/api/**`, `src/admin-ui/src/utils/labels.ts`, `messages.ts`, `handbook/`, the tests of each.
- **Done when:**
  - admin API tests: the list with the three built-ins and an admin rule; an edit queues the job with its payload, 400
    on an invalid one; a disable; a preview queues a `stage-preview` with the candidate; 403 for anyone but a platform
    admin; the permission matrix updated;
  - worker tests (beside `PreviewParseRuleTests`): a candidate that matches one of two PDFs changes that one's strategy
    and score and not the other's, writes no chunk set and no `ParseProfiles` row, and its preview key differs from the
    live one; the built-in rules match as before after the move;
  - Vitest covers the list, the drawer and the preview; the page is shown in a browser on the FakeGateway stack with the
    demo seed (light and dark, 390 px), and the browser tests run locally; the handbook check passes.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** processing §3.5, §8; admin design §4.5, §5.8, §6.3 (form controls); engine design §11 (the preview).
