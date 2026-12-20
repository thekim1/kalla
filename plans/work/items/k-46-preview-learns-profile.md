---
id: K-46
status: ready
order: 800
waits-on: [K-45]
area: connectors
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-46 The source preview learns a new host's profile and shows it, storing nothing (#160)

- **Do:** connectors §5.6 *Learning* and admin design §6.4 as changed on 2026-12-20. Today the preview shows the
  detected preset for a host without a profile (`PreviewSegment.BeforeAfterAsync`, `PreviewSegment.cs:356-380`;
  `CrawlOptions.cs:25`).
  - In a `stage-preview` of crawl URLs or documents (the add drawer's unsaved source too), for each host the preview
    samples that has no applied profile at the level, the preview runs the learning (the sampling of
    `SiteProfileLearning` and `SiteProfileLearner.Learn`, the identity check included) without its store, and extracts
    the *After* text with the learned profile: origin `learned`, no version id, and a flag that it is not stored.
    Nothing is written to `SiteProfiles` or `SiteProfileVersions`; the crawl's first `sync` learns again.
  - The fetches go through the host budget with purpose `Preview`, as the learning job's do. The preview's own pages are
    fetched first; the learning uses what is left of the 2-minute deadline less its 15 s margin. When it cannot reach
    K-45's 10 pages in time, the *After* is the preset's, with the reason.
  - The preview panel (`src/admin-ui/src/components/sources/PreviewResult.vue`) says "Learned from N sampled pages;
    saved when the source first fetches" or why it fell back to the preset (texts in `labels.ts` and `messages.ts`).
- **Paths:** `src/Kalla.Worker.Evaluation/Preview/**`, `src/Kalla.Pipelines/Jobs/PreviewPayloads.cs` and the preview's
  result contract in `contracts/jobs/v1/`, `src/Kalla.AdminApi/**` (only if the preview result's DTO needs the new
  fields), `src/admin-ui/src/components/sources/**`, `src/admin-ui/src/utils/labels.ts`, `messages.ts`,
  `handbook/pages/source.md` (regenerated), `tests/Kalla.Worker.Tests/**`, `plans/work/results/k-46-160-*.md`.
- **Done when:**
  - a worker test on the umea fixture site with no profile: the preview's *After* equals the learned profile's
    extraction, no `SiteProfiles` row is written, and at the external 1 request a second the preview finishes inside 2
    minutes, its time printed (#160 on the fixtures);
  - a test where the deadline leaves too little time: the *After* is the preset's, with the reason;
  - Vitest covers both texts of the panel; the panel is shown in a browser on the FakeGateway stack with the demo seed
    (light and dark, 390 px), and the browser tests run locally;
  - **live:** one preview of www.umea.se on a level with no profile, from a developer machine, within the user's
    go-ahead of 2026-12-20 (a local crawl of at most 300 umea.se pages at the municipal rate; this preview fetches about
    60), its time and the learned fields recorded as `plans/work/results/k-46-160-…`.

  The changed test classes pass 10 repeats.
- **Waits on:** K-45 (both change `SiteProfileLearning.cs`, and the 10-page floor is K-45's).
- **Read:** connectors §5.6, §6.3; admin design §6.4; engine design §11 (the preview's deadline and isolation).
