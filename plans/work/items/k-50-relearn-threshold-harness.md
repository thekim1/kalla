---
id: K-50
status: ready
order: 840
waits-on: []
area: connectors
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-50 The re-learn thresholds' margins: a harness, edge tests and a second capture of the umea.se pages (#159)

- **Do:** to-verify #159's fixture part, deepened (`proposals/self-learning-crawl.md`, option 5; finding 6). The
  thresholds stay constants; the harness reports, it does not tune.
  - **A harness:** a test class that runs only with `KALLA_MEASURE_SITE_PROFILES=1` and prints, per fixture set and
    change, the three measures for the baseline and the run, each threshold's margin, and the guardrail's figures
    (largest loss, empty pages, boilerplate share before and after). It reuses `SiteProfileRelearnTriggers.HostQuality`,
    `SiteProfileLearner.Learn` and `.Check`, `UmeaCorpusTests.Manifest`, and the private `Side` of
    `SiteProfileRelearnCheckTests`, moved to a shared helper.
  - **Edge tests:** each threshold just below and at its value, the yield moving both ways, a partial redesign (one of
    the five path sections changed), the 10 % loss rule alone (boilerplate share unchanged) and the empty-page rule
    alone.
  - **A second capture** of the corpus's 17 sitemap pages from www.umea.se, at one request a second with the crawler's
    User-Agent, in a dated folder beside `tests/fixtures/umea/` with a manifest like its `MANIFEST.csv` (URL,
    `fetched_at`, SHA-256, `lastmod`, kind; officials' names as published, as the corpus notes). And, if the Internet
    Archive holds captures of the same pages from before a template change (their markup differs from the corpus's),
    those too; if none differs, the result says so.
  - The result: `plans/work/results/k-50-159-…`: the noise between the two captures (no drop expected) and the margins
    on each change, with the harness's command and output.
- **Paths:** `tests/Kalla.Worker.Tests/**`, `tests/fixtures/` (the new capture folders),
  `plans/work/results/k-50-159-*.md`.
- **Done when:** the harness prints its table for the corpus against the second capture, the two synthetic redesigns,
  the partial redesign and any archived capture; the edge tests pass and pass 10 repeats; the result file records the
  margins and whether any threshold sits inside the noise (if one does, the result says so and the constants stay for
  the pilot crawl's tuning).
- **Waits on:** nothing.
- **Read:** connectors §5.6 (*Re-learning*); the #159 row in `plans/archive/work/results-to-v0.14.0.md`;
  `tests/fixtures/umea/MANIFEST.csv`.
