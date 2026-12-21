---
id: K-44
status: done
order: 780
waits-on: []
area: admin
wave: "Issue triage (user, 2026-12-20)"
---

# K-44 Admin follow-ups from K-26's reviews: model lists, prices, data protection, target sizes (#1605, #1602, #1597) (#1637)

- **Do:** the small admin faults thekim1 found during K-26 and its reviews, one pull request. Check each against the
  code first; a point that turns out not to hold is said so in the pull request, not built.
  - **#1605.1, whose model list:** the models response says whose list it is, the assistant's key's or the platform's.
    `GatewayModelAvailability.ListedAsync` lists the key's models only while `features.ActAsKey` is on.
    `AssistantView.vue`'s *not available* text and `handbook/pages/assistant-build.md` then name the right one.
  - **#1605.2, the draft preview as the key:** `AssistantDrafts.ProposeDraftAsync` calls `WarningsAsync` with `asKey`,
    as the Build tab does. The admin assistant's `save_assistant_draft` preview then warns as the Build tab does for the
    same draft.
  - **#1605.3, `admin-console` in an audience:** the audience route refuses `admin-console` (it is not an app the Access
    tab lists), with the route's validation error. An assistant that holds it in development data is rebuilt (no
    backward compatibility before production).
  - **#1605.4, an unpriced model:** the publish plan marks the estimate unknown when a model in it has no input price
    (`PublishPlan`, `prices.GetValueOrDefault`). The dialog then says that the price is unknown, as the test-question
    dialog does, instead of showing 0.
  - **#1605.5, the plan's token count:** `PublishPlan.PlanSql` sums `TokenCount` only over the chunk kinds the embed
    stage sends. Check this against the embed stage before changing it.
  - **#1602:** the `policy_rule` text at `DataProtectionEndpoints.cs:97` says what the operator can do today without the
    phase name, for example "only the history mode 'none' is available: chat content is not stored yet". Find what
    `GET /api/data-protection`'s first load of about 32 s waits on, and fix it when it is in the admin API. If it is
    elsewhere, open an issue naming the cause.
  - **#1597, target sizes:** the start-time links in a source page's *Runs* card and *Edit on the Topics tab* in the
    *Processing* card (`PipelineCard.vue`) are at least 24 px high, or spaced as WCAG 2.2 SC 2.5.8 allows, at 390 and
    320 px. `specs/accessibility.spec.ts` checks the source page at those widths too.
- **Paths:** `src/Kalla.AdminApi/` (`Gateway/GatewayEndpoints.cs`, where `GatewayModelAvailability` is,
  `Assistants/AssistantDrafts.cs`, `Assistants/AssistantAudiences.cs`, `Settings/DataProtectionEndpoints.cs`);
  `src/Kalla.Worker.Evaluation/Preview/PublishPlan.cs` and `src/Kalla.Pipelines/Jobs/PreviewPayloads.cs` (the
  unknown-price flag); `src/admin-ui/src/` (`views/AssistantView.vue`, `components/sources/PipelineCard.vue`,
  `views/SourceView.vue` (the Runs card), `components/sources/PublishPlanTable.vue`, `utils/labels.ts`,
  `utils/messages.ts`, `api/types.ts`); `handbook/pages/assistant-build.md`; `tests/e2e/specs/accessibility.spec.ts`;
  the tests of each.
- **Done when:** for each point, a test that fails before the change and passes after it (backend or Vitest; #1597's in
  the browser test below), or the pull request's note why the point did not hold. The first-load cause is named, with
  its fix or its issue. The browser tests (`pilot`, `accessibility`) pass locally, the source page at 390 and 320 px
  included. The changed test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** #1605, #1602, #1597; admin design §5 (the pages named) and §10.1 (accessibility); K-26's pull request
  (#1592) for the context.
