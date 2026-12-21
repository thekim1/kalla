# Self-learning crawl (2026-12-20)

The question (user, 2026-12-20): **how should the self-learning crawl pipeline grow?** What is built, what is missing or
weak, and the options for expanding it, each with its cost, its risk and what it needs from people. Checked against the
code on `main` at `0fe5dc15`; line numbers are from that commit. It is a proposal, not a binding design: what it
proposes binds only through a Decisions entry and the designs for its areas.

Costs: **S** is one small pull request, **M** one item of a few days, **L** a big item in three or more parts.

## What exists

### Learning a host's profile (A-45, #1316)

- **Trigger:** a crawl source's first `sync` (not resumed) on a (level, host) with no `SiteProfiles` row, while
  `Crawl:LearnSiteProfiles` is on (default `true`): a `preview` job of kind `site-profile`, dedup
  `site-profile-learn:{level}:{host}` (`CrawlSourceRunner.cs:191`, `:251-289`; `CrawlOptions.cs:27`). The sync does not
  wait; the pages it stores first are re-processed by the learning's follow-up.
- **Sample:** the start URL and the sitemaps (at most 5,000 listed), spread round-robin over the first path segment,
  fetched live through the host budget: at most 50 fetches for 40 HTML pages, stopping 15 s before the 2-minute preview
  deadline (`SiteProfileLearning.cs:48-54`, `:127-183`; `SiteProfileLearner.cs:49-67`, `:83-104`).
- **Derivation**, deterministic, no LLM (`SiteProfileLearner.cs`): the Sitevision fingerprint (two of three markers, on
  ≥ 60 % of the pages; `SitevisionPreset.cs:51-59`); `mainRoot` (the preset's root where it matches ≥ 60 %, else the
  landmarks by frequency, else the densest `div` or `section`); `boilerplate` (blocks of ≤ 300 characters repeated on ≥
  60 %); `linkBlocks`; `breadcrumb`; `datePattern` (ISO dates matched against `lastmod`); `identityRule` (the preset's,
  verified by fetching id-only URLs); `ignoreQueryParams` (the preset's plus the parameters that differ between two
  fetches of a page).
- **Applied at once** as origin `learned`, `NextLearnAfter` a week on, audited, with a follow-up `reprocess`
  (`LearnedSiteProfiles.cs:214-262`).
- **Checked on fixtures:** the profile learned from the umea.se corpus equals the hand-checked one except
  `ignoreQueryParams` (to-verify #137, `archive/work/results-to-v0.14.0.md` line 19).

### Re-learning and the guardrail (A-46, #1404)

- **Trigger:** when a crawl `sync` or `continue` run finishes (`Runs.cs:425-447`), each host with an applied profile
  compares the run's HTML `ParseObservations` with the host's parses since the applied version (at most 90 days back),
  each side at least 5 pages. A drop is the empty-root rate up by 0.25, the mean boilerplate share up by 0.15, or the
  median text yield moved by half (`SiteProfileRelearnTriggers.cs:31-43`, `:84-110`). The run report's `siteProfiles`
  lists each compared host: both sides, the reasons and `relearn` (`enqueued`, `scheduled` or `none`).
- **Guardrail**, on a fresh sample extracted under both versions (`SiteProfileLearner.cs:236-280`): no page loses more
  than 10 % of its words (counted only where the applied root matched), none ends up empty, the mean boilerplate share
  does not rise. Passed: applied, with the follow-up. Failed: stored `proposed`. Either way the next learning is a week
  on.
- **Checked on fixtures** (#159): the three thresholds against the corpus and two synthetic redesigns
  (`results-to-v0.14.0.md` line 11).

### The admin side (B-101, #1457)

- `GET /api/site-profiles` with the open proposal, its check and the changed fields; the versions; create, edit,
  rollback (`toVersion`), approve and reject (`SiteProfileEndpoints.cs:37-180`). Home's attention item
  `site_profile_proposal` (`AttentionList.cs:189`, `:689-701`). *Settings → Site profiles* shows the check, the changes
  and the sample pages.
- Each document and its live chunk set record the version that extracted it (`Documents.SiteProfileVersionId`,
  `ChunkSetSwap.cs:82`, `:144`). A newly applied version re-processes the host's HTML from stored raw content without
  fetching; a change to `excludedTypes`, `identityRule` or `ignoreQueryParams` runs a full `sync` instead
  (`SiteProfileCommands.cs:32-97`). The nightly drift sweep is the backstop.

### Parse rules and observations (processing §3.5)

- Built-in rules `default`, `regulations` and `protokoll` in code (`ParseRules.cs:59-75`); admin rules through the
  `command` jobs `edit-parse-rule` and `disable-parse-rule` (`ParseRuleCommands.cs:206-325`), audited, moving the config
  version and enqueuing the reprocess.
- `ParseObservations`: one row per committed parse (`DocumentIngest.cs:332-339`) with `DocumentId`, `Domain`,
  `PathPattern` (`/kommun/protokoll/2024/kf-12.pdf` → `/kommun/protokoll/0/*`), `DocumentType`, `Strategy` (the one most
  pages took), `Score` and `Metrics` (the `quality.*` facts and each strategy's page share); kept 180 days. HTML is
  observed too, and A-46's trigger is the only reader.

### Signals from use

- `content.RetrievalStats`: retrieved and cited counts per day, document and chunk text hash, written by
  `RetrievalCounter` (`src/Kalla.Answering/RetrievalCounter.cs`). Nothing reads it.
- `chat.DocumentDailyFeedback`: up- and downvotes per cited document (Decisions "Downvotes per document"), read by the
  knowledge base's Overview and a Home attention item.

## What is missing or weak

1. **The preview never learns.** §5.6 says learning runs "at its first preview or first sync" and that the source form
   shows the learned profile's before/after; the code learns only at the first sync (`CrawlOptions.cs:25`: "the admin's
   preview path is not affected"). For a host without a profile the preview's *After* is the detected preset
   (`PreviewSegment.cs:356-380`). To-verify #160 cannot pass as written.
2. **A re-learning can replace the hand-checked profile, and the guardrail does not look at identity or scope.** Nothing
   filters re-learning by origin (`SiteProfileRelearnTriggers.cs:60-64`; `LearnedSiteProfiles.cs:61-64`), so umea.se's
   `manual` profile is re-learned after a drop like a learned one. Learning cannot derive five of its seven
   `ignoreQueryParams` (`state`, `profiling`, `contactPage`, `contactUserId`, `addToCart`, taken from robots.txt;
   `contracts/site-profiles/v1/www.umea.se.profile.json`; the canonicaliser drops only `sv.*` and `open.*` of them,
   `UrlCanonicalizer.cs:127`; #137's result records the difference). So a re-learned umea.se version always differs from
   the applied one, passes the text-only check and is applied over the hand-checked one, and `ChangesCrawl` starts a
   full `sync` of every crawl source on the host (`LearnedSiteProfiles.cs:191`; `SiteProfileCommands.cs:66`).
   Separately, an identity check that gets fewer than two answers (time budget, failed fetches) drops the verified
   node-id rule (`SiteProfileLearning.cs:218-221`). The effect is churn rather than silent loss: without the rule, full
   paths become identities of their own beside the node-id ones, and the old documents leave as `not-seen`, through the
   deletion guard; when a later learning restores the rule or the parameters, the identities it no longer produces leave
   as `identity-changed`, exempt from the guard (`SettingsCandidates.cs:14-17`). Nobody sees any of it before it
   happens.
3. **No floor on the sample.** Only an empty sample fails (`SiteProfileLearning.cs:100-110`). A host without a sitemap
   is learned from its start URL alone, where boilerplate and link blocks need two pages (`SiteProfileLearner.cs:433`,
   `:455`). The design's 30–50 is a target, not a floor.
4. **The report says what was queued, not what happened.** `relearn` is `enqueued`, `scheduled` or `none`; §5.5 asks for
   "the re-learning done". The outcome (applied, proposed, unchanged, failed) lives only in the job result and the
   version row. The comparisons use `>=` where §5.6 says "by more than".
5. **Learning is hard to see.** The run page does not render `siteProfiles` (K-40 added failures, traps and deletions).
   *Settings → Site profiles* lists no versions, though `GET …/versions` exists. A proposal does not say which run's
   drop caused it, though `SiteProfileVersions.LearnedFromRunId` holds the run. Rollback asks for a version number; §5.6
   says one click to the previous version.
6. **Every constant is hard-coded** and only `Crawl:LearnSiteProfiles` is configurable: the trigger's five
   (`SiteProfileRelearnTriggers.cs:31-43`), the 10 % loss (`SiteProfileSample.cs:58`), the learner's nine
   (`SiteProfileLearner.cs:49-67`), the sampling's four (`SiteProfileLearning.cs:48-54`), the week
   (`LearnedSiteProfiles.cs:31`). The trigger's comment calls its thresholds "tuned" (`:25-26`); they were checked on
   one host's 17 pages and two synthetic redesigns: one moves the empty-root rate only, the other also the boilerplate
   share (0.4543 to 0.7346) and the yield by 12 % (`results-to-v0.14.0.md` line 11). The tests assert only `emptyRoot`
   (`SiteProfileRelearnCheckTests.cs:54`, `SiteProfileRelearnTriggerTests.cs:55`); none tests a threshold's edge, the
   yield trigger, or a partial redesign.
7. **Not learned:** `lastmodReliable` (by design: set by hand from the 500-URL sample, A-L8; `LastmodSample.Propose` in
   `CrawlFreshness.cs:184-248` is written and not called), an identity rule for a host other than Sitevision, and dates
   not written `YYYY-MM-DD` ("15 januari 2026").
8. **Observations are thin, and some are lost.**
   - Not on the document page, though processing §3.5 says so from P1 (`DocumentEndpoints.cs:88-110`).
   - No applied rule (`ParsedDocument.ParseRule`), no parser build, no table count, no page-plan rule.
   - `DocumentType` and `Strategy` are cut to 30 characters (`ParseObservations.cs:33-34`): every OOXML type reads
     `application/vnd.openxmlformats`, every ODF type `application/vnd.oasis.opendocu`, and an HTML strategy loses its
     profile version.
   - `reprocess-document` writes none for a document it embeds itself, HTML and text
     (`ReprocessDocumentHandler.cs:163-167`; a parser-route file goes through the parse job, which does);
     `PostgresParseObservationStore` is registered and never called.
   - The index on (`Domain`, `PathPattern`, `DocumentType`) has no `Classification`, and rules are per level.
9. **Parse rules have no admin surface.** No admin endpoint or page; the commands can only be queued as raw `Jobs` rows
   (`src/Kalla.AdminApi/Common/CommandJobs.cs:14-20`). The built-in rules are not the seeded rows §3.5 describes. A rule
   cannot be previewed before it is saved: `stage-preview` uses the active catalog (`PreviewSegment.cs:217`).
10. **Design text that no longer reads as current:** Decisions "Site profiles" describes P1 ("In P1 profiles are manual
    … Nothing is learned and applied automatically") and says nothing of the guardrail, the proposals or re-learning,
    though learning is on by default (`CrawlOptions.cs:27`); the same holds for §5.6's opening paragraph and admin
    design §4.5 ("In P1 every profile is `manual`"). Admin design lines 826, 1064 and 2188-2190 and connectors §5.6 have
    the preview learn (finding 1). The support-assistant case (`plans/cases/support-assistant/02-knowledge-base.md`
    lines 71-75) still says learned profiles are P2. `roadmap.md` lines 160-164 list learning and re-learning among the
    later waves' open items.
11. **Test data:** the umea.se corpus is 20 HTML pages and one PDF from one capture (2026-10-31), one template family;
    the other site fixtures are nine synthetic pages. No WordPress or Episerver pages, one real PDF, no PDF with tables.
    No browser test approves, rejects or rolls back a profile.
12. **Only a crawl source's start-URL hosts are learned** (`CrawlSourceRunner.cs:261`): hosts in `extraHosts`, hosts
    reached by links and the hosts of URL lists never get a learned profile, and re-learning runs only after a crawl's
    `sync` or `continue` run (`Runs.cs:425`).
13. **A failed first learning is repeated at every sync.** `no_sample` writes no `SiteProfiles` row
    (`SiteProfileLearning.cs:100-110`), and the trigger asks only whether a row exists (`CrawlSourceRunner.cs:142-144`),
    so each later sync enqueues the learning and its fetches again.

## Outside sources (background, not binding)

- **Boilerplate across a site.** The single-page extractors (Readability, jusText, boilerpipe) use no site-level
  information. Site-level template detection (Yi, Liu and Li, KDD 2003: a style tree built from sampled pages of a site,
  noise being what the pages share) and trafilatura's repeated-text filter (a segment over 100 characters seen more than
  twice, `trafilatura/deduplication.py:206-219`) are what Källa's ≥ 60 % repetition rule already is. Worth borrowing as
  checks on a learned profile, not as new learners: link density (Readability drops a block above 0.2 or 0.5 by its
  weight, `Readability.js:2606-2615`; trafilatura above 0.8 for short blocks, `htmlprocessing.py:229-271`) for
  `linkBlocks`, and jusText's Swedish stop-word density (0.30 and 0.32, `justext/core.py:20-28`) for a root that holds
  prose.
- **Which CMS.** The home pages of 18 large municipalities, fetched 2026-12-20: 12 Sitevision (umea.se among them), 2
  Episerver/Optimizely (Uppsala, Stockholm), 3 WordPress (Helsingborg and Eslöv on the Municipio theme, Gävle), 1 with
  no signal (Göteborg). A 2017 scan of 274 municipalities found Sitevision 122, Episerver 83, WordPress 18 (MKSE,
  2017-12-15). Fingerprints (Wappalyzer's open definitions, github.com/enthec/webappanalyzer, GPL-3.0, so re-derived and
  not copied): WordPress `Link: <…/wp-json/>; rel="https://api.w.org/"` and `/wp-content/`; Episerver the generator
  `EPiServer`, `EPi…` cookies and `/EPiServer.Forms/`; Sitevision its `/sitevision/` resources (its cookie was missing
  on three of twelve). Episerver and Sitevision have no default theme, so a preset can only offer candidate roots;
  WordPress themes put the text in `div.entry-content`, Municipio in `main#main-content`.
- **PDF strategy.** Unstructured picks per document (a text layer → `fast`, tables wanted → `hi_res`, else OCR;
  `unstructured/partition/strategies.py:111-126`); Docling and Marker per page from the text layer's quality. None
  learns per source or path. Källa's planner already decides per page (`ParsePlanner.cs`); a learned rule would override
  it for a (host, path), for which these tools offer no precedent.

## What can be measured now

- **Where:** there is no test host yet (`roadmap.md` lines 73 and 80). A local crawl works: a `crawl` source with
  `MaxPages` 300 on a database with no umea.se profile learns one at its first sync (no seed writes a profile; the pilot
  set-up's manual profile would, so it is skipped). Precedent: A-19 crawled e.umea.se locally (`maxPages` 200, 137 pages
  added), with the user's approval (`results-to-v0.14.0.md` line 25).
- **How fast:** no seed or default puts umea.se in `Settings.Crawl.MunicipalHosts` (a run-time setting,
  `PlatformCrawlSettings.cs:58`), so it gets the external defaults: 1 request a second, one connection, robots.txt
  respected (`HostBudgetPolicy.cs:74-77`). The learning shares that budget with the sync that started it: its 50 fetches
  take about 100 s against the 105 s cut-off, and the identity check comes after them, so at 1 request a second #137 may
  end with the rule unverified (an estimate, not measured). A-19 ran its host as `municipal` (10 requests a second); the
  same here makes 300 pages a minute's work and leaves the check its time.
- **#137** (learning on umea.se gives the Sitevision profile): its live part settles: the learned profile field by field
  against the hand-checked preset, and the count of sampled pages that fell to `body`.
- **#160** (the preview's before/after within 2 minutes): not as written (finding 1). The learning job's own time is a
  first reading.
- **#159** (tuning the thresholds): a first reading only. One crawl gives the spread of the three measures over about
  300 live pages; a second crawl a week later is the no-change control (no drop expected). Tuning needs a real redesign,
  or old captures of the same pages (the Internet Archive's, say) as a stand-in.
- **#170** (the 500-URL `lastmod` sample): no; it is A-L1's and A-L8's, two fetches at least 7 days apart.
- **What it needs from you:** the go-ahead for a crawl of at most 300 umea.se pages from this machine, with umea.se as a
  municipal host. The User-Agent names an about page that does not exist yet (U1, which A-L1 waits on), and A-L4 holds
  the full crawl until your go-ahead; say whether the web editors should hear of it first.

## Options

### 1. Close the learning's own gaps (findings 1 to 4)

- **What:** a re-learning never replaces a `manual` version automatically (it proposes); fields learning cannot derive
  are kept from the applied version; a re-learning that changes `identityRule`, `ignoreQueryParams` or `excludedTypes`
  is never applied automatically, only proposed; an identity check that gets fewer than two answers keeps the applied
  rule instead of dropping it. A floor on the sample (for example 10 HTML pages; below it the learning fails and the
  host keeps the preset or its applied version). The report's `siteProfiles` gets the re-learning's outcome when it
  finishes. A failed first learning leaves a row that waits a week like a re-learning (finding 13). The source preview
  either learns (without storing; the first sync learns and stores) or the design says learning happens at the first
  sync only and #160 is reworded.
- **Cost:** M, worker only, plus lines in §5.6 and §5.5. **Risk:** low; it makes learning more careful. Finding 12
  (hosts other than the start URLs') is left as it is: every planned source names its host in its start URL.
- **Needs:** nothing from people, apart from the choice for the preview.

### 2. Make learning visible (finding 5)

- **What:** a *Site profile* card on the run page (each compared host, the reasons, the outcome, a link to the
  proposal); the profile's history on *Settings → Site profiles* (versions, origin, who, when, the check, the run that
  caused it, through `LearnedFromRunId`); rollback as one click to the previous version, the version picker kept for
  older ones. The handbook's site-profile page follows.
- **Cost:** M, admin API and UI. **Risk:** low. **Needs:** nothing.

### 3. Complete the observations and show them (finding 8)

- **What:** each row records the applied rule, the candidate key and the parser build; the full media type and strategy
  (wider columns or a short code); a table count in `Metrics`; `reprocess-document` writes its row; the index gets
  `Classification`; the dead store goes. The document page shows the document's latest observations, as §3.5 says.
- **Cost:** S to M, one migration, worker and admin. **Risk:** low; no backward compatibility is needed before
  production. **Needs:** nothing. It is what makes option 4's proposals measurable later.

### 4. Parse rules: an admin page, then proposals (finding 9, §3.5)

- **Step a, the page:** list, create, edit and disable rules with the generic form, and preview an unsaved rule on up to
  five documents (`stage-preview` with the rule as a candidate), before/after with the score.
- **Step b, proposals:** a nightly or per-run query over the observations, per (level, host, path pattern, media type)
  with at least N documents: for example most pages OCR-forced after the garble check → `ocr: force`; tables on most
  pages with a low score → `tables: accurate`; low `ocrConfidence` → a higher `imageScale`. Each proposal is previewed
  on its own sample, with a guardrail like the site profiles' (no document's score falls, none ends empty) and approve
  or reject like theirs. Never applied automatically (simplification pass §2).
- **Cost:** a is M; b is L (the query, the proposal rows, the page, the Home item). **Risk:** b is designed on thin
  data: today's corpus has one real PDF, so its rules would be guesses until a real crawl has stored months of
  observations.
- **Needs:** a needs nothing. b needs the pilot crawl's data (A-L4), then someone with Manage to judge the first
  proposals.

### 5. Tuning and measurement

- **What:** a harness that prints each threshold's margin on a fixture set (the helpers exist:
  `SiteProfileLearner.Check`, `SiteProfileRelearnTriggers.HostQuality`, the corpus's manifest); a second capture of the
  same umea.se pages, and captures of one Episerver and one WordPress municipality, to test a real template change and a
  host without a preset; edge tests for each threshold and a partial redesign; the thresholds become settings only if
  the live reading says they must move. The live checks get items of their own: #137 and a first #159 reading on the
  local crawl now; #159 tuned and #160 on the pilot crawl; #170 stays A-L1's and A-L8's.
- **Cost:** M for the harness and tests; S per live item. **Risk:** captured pages hold officials' names as published;
  the umea corpus already does and records it, other municipalities' pages need the same note.
- **Needs:** the crawl's go-ahead for the live part.

### 6. More CMS presets

- **What:** Episerver/Optimizely and WordPress fingerprints and presets: candidate roots, the platform's identity rule
  (WordPress `?p=<id>`, Episerver `/link/<guid>.aspx`, both to be checked) and its noise parameters.
- **Premise:** the hosts the plans crawl are umea.se and e.umea.se (A-L1, the pilot); the support-assistant case adds
  the intranet, `intranat.umea.se` (`chat-api/design.md:256`), on a CMS not yet known (`06-gaps.md` line 114: "if the
  intranet is SharePoint", which would be a connector of its own, not the crawl). The learner already finds a root from
  landmarks without a preset. A preset's real gain would be the identity rule, which today is only ever learned for
  Sitevision.
- **Cost:** M per preset, with fixtures. **Risk:** low, but the work serves hosts no one crawls yet.
- **Needs:** a real source on that CMS to check against; the intranet's CMS is the first to find out.

### 7. Signals from use

- **a. Boilerplate the sample missed:** text repeated on many of a host's documents is boilerplate the profile did not
  catch, found over the whole host rather than 30–50 pages. Premise, half right: `Chunks.TextHash` hashes the chunk with
  its prefix (title and headings, `Chunker.cs:127`, `:139`), so equal text on two pages hashes differently, though
  `Chunks.Text` holds the body and a body hash can be computed in SQL. But a boilerplate block is packed into a chunk
  with page text, so repeats rarely line up at the chunk level; blocks of the stored extraction are the unit to count,
  and where they are kept is to be checked. Used as a fourth re-learning signal and a line in the run report; any change
  still goes through the guardrail. **Cost:** M to L. **Risk:** low; deterministic.
- **b. Retrieval:** `RetrievalStats` shows chunks retrieved often and never cited, and documents never retrieved. This
  says something about content, not extraction; a report for the editors, not a learning signal. **Cost:** S to M.
- **c. Downvotes:** they rate answers, not extraction ("a downvote says the document was cited in a bad answer, not that
  the document is wrong", Decisions "Downvotes per document"); already shown. No learning from them.
- **d. An LLM judge:** against the simplification pass's rule (deterministic, previewed, checked); not proposed.

### 8. A-55, the renderer's asset cache

- **Premise:** held until a measurement shows a run's cold first pages matter. A-54's measurement already brought a
  rendered page's first visit to 1.3–1.75 s (from 18 s), and umea.se is expected to need no renderer (A-L1 confirms).
  Nothing measured supports it. **Recommendation:** stays held.

## Recommendation and order

1. **Option 1** first: before the pilot crawl, so the first drop on umea.se proposes instead of replacing the
   hand-checked profile and re-keying documents unseen.
2. **Option 3**, then **option 2**: cheap, and they make what learning does readable by people and by later proposals.
3. **Option 5's harness and the local live check** (#137, a first #159) once you give the go-ahead.
4. **Option 4a** (the parse-rule page); **4b** after the pilot crawl's observations exist, as a design question then.
5. **Option 7a** after 3, as it uses the same report.
6. **Option 6** waits for a real source on another CMS; **option 8** stays held.
7. The stale text of finding 10 is fixed in this branch with the answers.

## Decided (user, 2026-12-20)

Asked in two rounds with the question tool, four alternatives each; every answer was the recommended option. Recorded in
Decisions "Site profiles", `decisions-log/2026-12-20-self-learning-crawl.md`, connectors §5.6, processing §3.5,
data-model (`SiteProfiles`, `ParseObservations`, `ParseProfiles`), admin design §4.5, §5.5.3, §5.8 and §6.4, and
to-verify #137, #159 and #160.

1. **Scope:** fixes, then visibility. Now options 1, 3 and 2; next 5 and 4a; 4b after the pilot crawl; 6 and 7 wait;
   A-55 stays held.
2. **A re-learning and a hand-checked profile:** a `manual` version is never replaced by itself; what learning cannot
   derive is kept from the applied version (`excludedTypes`, `lastmodReliable`, the applied `ignoreQueryParams`, and the
   applied `identityRule` when the identity check is inconclusive); a change of `identityRule`, `ignoreQueryParams` or
   `excludedTypes` is only proposed.
3. **The preview** learns a new host's profile from its sample and shows it, storing nothing; the first sync learns
   again and stores (#160 as written).
4. **The live crawl:** at most 300 umea.se pages from a developer machine, umea.se as a municipal host (10 requests a
   second, 4 connections, robots.txt respected), during the day, a second run a week later; the web editors are not told
   first.
5. **The parse-rule page** includes a preview of an unsaved rule; the built-in rules stay in code and are listed
   read-only.
6. **Tuning:** a harness and edge tests on the fixtures, a second capture of the umea.se pages and an archived one from
   before a template change if there is one; the thresholds stay constants until the live reading.
7. **The live crawl is an item**, ready now, taken from the queue like any other.

Settled in writing the items, within those answers: the sample's floor is 10 HTML pages (finding 3); a failed first
learning waits a week like a re-learning (finding 13); the one-click rollback goes to a stored `PreviousVersionId`, not
to an order of times; finding 12 (only start-URL hosts are learned) stays as built, since every planned source names its
host in its start URL; the observations' `ParseRule` is null off the parser route.

**Items:** K-45 (option 1), K-46 (option 1, the preview), K-47 (option 3), K-48 (option 2), K-49 (option 4a), K-50
(option 5, the harness), K-51 (option 5, the live crawl).
