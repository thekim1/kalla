# 07. The assistant knows the platform: the handbook as a knowledge base in Källa itself

> **Status:** **adopted 2026-12-02** (user; five answers to §10, the proposed option each time: the thirteenth read
> tool with the handbook first; bundled in the release; the pages and the generated reference before the search is
> switched on; nobody else uses the knowledge base at first; counts only of missed searches). This file no longer
> binds and is kept as the record of why. What binds: Decisions "Handbook", `admin/design.md` §19 and §18.4,
> `platform/data-model.md` §2.1. Queued as A-60 to A-62, B-116 to B-118, M-24 and M-25. **Where the design left this
> text:** no *Local additions* source and no website crawl in this build (both later); results carry `policy`, not
> `source`; how the row says "no department" is B-116's to settle; step 0 was run (admin §19.2 has what it showed).

**The request:** the admin assistant should know the platform itself, its documentation and every admin page and
feature, so that staff can use it as a knowledge base ("How do I share a knowledge base with another department?",
"What does *Fallback* mean?", "Why is Publish greyed out?"). Could Källa be the source for this, for example by
crawling its own documentation? And how are the documents written so that they serve both people and ingestion?

**What exists today.** `docs/` holds 17 pages, about 66,000 words, written for operators (setup, runbook, upgrade,
security events) and published on the website (`site/`, `pages.yml`). There is no page-by-page description of the
admin UI: that knowledge is in `labels.ts`, `messages.ts`, the design and the code. The assistant's twelve tools read
*this deployment's objects*; none reads *how the product works*. Asked "what does Fallback mean", a model today
answers from general knowledge, which is exactly the answer we do not want.

## 1. The idea in one paragraph

Write one **handbook**: Markdown, in the repository, one file per admin page plus tasks, concepts and generated
reference. Ship it **inside the release** (a versioned bundle in the admin image). On install and on every upgrade the
platform **ingests its own handbook through its own pipeline** into a built-in, platform-owned, `public` knowledge
base, *Källa handbook*, with the deployment's own embedding profile. The admin assistant gets one new read tool,
`search_handbook`, which searches that knowledge base with the platform's own retrieval. The admin UI gets a **Help**
area that renders the same files, so an answer links to `/help/<page>#<section>`, an admin route like every other
link, and every page gets a *Help* link to its own handbook page. People read it there and on the website; the
assistant retrieves from it; a municipality can add its own routines as an ordinary second source. One text, three
readers, and Källa is its own first customer.

## 2. Why bundled, and not a crawl of the website

"Crawl its own docs" has three possible meanings. Compared:

| | A. Bundle in the release, ingested as files | B. Crawl the public website | C. Crawl the admin UI's own Help pages |
|---|---|---|---|
| Matches the version that runs | **Yes, exactly** | No: the site is `main`, a deployment may be three releases behind | Yes |
| Works without internet egress | **Yes** | No (a hardened host allows only the gateway and the provider) | Yes |
| Uses the real pipeline (dogfood) | Yes: parse, clean, chunk, topics, embed, evaluate | Yes, the crawler too | Yes, the crawler too |
| Needs new machinery | A small sync step and a system-owned knowledge base | Nothing new | A crawler that signs in to its own admin: no |
| Removal of old pages | By manifest: exact | By the crawler's deletion rules | – |
| The municipality's own additions | A second source in the same knowledge base | The same | – |

**Proposed: A as the product, B as the demonstration.** The built-in handbook is A, because an answer about *this*
version must come from *this* version's text and must work on a host with no route out. B costs nothing extra and is
worth doing once, on the development and test stacks: a `crawl` source on the published site is the best standing
test of the crawler, the Markdown-to-HTML path and the evaluation (§8), and it is the honest answer to "does the
platform eat its own docs". C is not proposed: a crawler with an admin session is a new privilege for no gain, since
the Help pages are rendered from the very files A ingests.

## 3. Design

### 3.1 The knowledge base

- **Built in and platform-owned.** A `Collections` row with a fixed id, name *Källa handbook*, slug `kalla-handbook`,
  classification `public` (it is the published documentation; nothing in it is about the deployment), owned by no
  department. It is listed on *Knowledge bases* for platform admins, read-only: its bundled source cannot be edited,
  paused or deleted, and the knowledge base cannot be shared, published to an app or linked to an assistant by
  default (§10 asks whether a department may link it to its own assistant, for example a support assistant for
  editors).
- **Two sources.**
  1. *Bundled handbook* (`upload` type, system-managed): the release's files. On start, `kalla-admin` compares the
     bundle's manifest (`handbook/manifest.json`: version, and per file its path and SHA-256) with what is stored and
     enqueues an ordinary upload batch for the changed files; files no longer in the manifest are removed (replace by
     name, B-83's path). Unchanged files cost nothing. The worker does the rest as for any upload: parse (Markdown is
     a native type), clean, chunk on headings, topics from front matter, embed, live.
  2. *Local additions* (optional, any type): the municipality's own routines ("who approves a new knowledge base
     here", the intranet's AI guidelines), added by a platform admin as a normal source. This is where "crawl your
     own intranet page about how we use Källa" belongs.
- **Embedding.** With the deployment's default embedding profile, at its residency. About 100,000 words at the
  handbook's full size is roughly 150,000 tokens: a few cents, once per release for the changed files. A deployment
  without an embedding profile yet (before setup step 2) has no handbook search; the tool is then not listed and the
  Help pages still work.
- **Upgrade.** The sync is the upgrade path: a new release's bundle replaces the old text. No deployment variable. A
  setting `Settings.AdminAssistant.Handbook` (`on` by default once the assistant is on) lets a platform admin switch
  the search off.

### 3.2 The tool

| Tool | Mirrors | Policy | Returns |
|---|---|---|---|
| `search_handbook` | the retrieval core of `POST /api/collections/{id}/test-retrieval` (`AdminRetrieval`), fixed to the handbook | `Read` | the best sections for a query: `{ title, page, section, route, text, version, source }`, at most `limit` (5 by default, 10 at most), each text cut at 2,000 characters |

- **Policy.** The mirrored route is `EditOrEditPipelines` because it can search any knowledge base, also unpublished
  ones. The tool is fixed to one `public` knowledge base, so `Read` is right; the design would say so in §18.4 and
  the policy test would carry the exception by name. This is the one place where the tool's policy is not its
  route's, and the reason is in the row.
- **Cost.** One embedding call for the query (and the reranker when the profile has one), counted against the turn's
  cost limit as §18.4 already says of tools that spend a model call. No chat model call.
- **Role filtering.** Each handbook page declares the policy it is about (`policy: manage` in its front matter,
  §5.2). The tool returns every page (it is documentation, not data), but each result says which role the page needs,
  so the assistant can answer "that is done by a department admin" instead of describing a button the user cannot
  see. The frame already names the user's policies.
- **Trust.** Handbook text is the platform's own, but it goes through `ResultNormaliser` like every result and is
  wrapped as `trust="untrusted"`: the *Local additions* source is anyone's text, and one rule is simpler than two.
- **Links.** `route` is `/help/<page>#<section>`, an admin route; with the link guard (§18.9) it is clickable because
  the tool result gave it.
- **The frame** gains: for how the platform works, what a setting or a word means, or how to do something, search
  the handbook before answering and say so when it has nothing; for what is true of *this* deployment, the other
  tools; never general knowledge about other products presented as Källa's.

### 3.3 Help in the admin UI

- **`/help` and `/help/:page`**: the handbook rendered from the same bundle (served by `kalla-admin` as static
  files; rendered with the panel's Markdown subset extended with headings, code blocks and images from the bundle).
  A table of contents, a search box (the same retrieval, without a model), the version in the footer.
- **A *Help* link on every page** (the page header's ⋯ menu or a `?` beside the title) to that page's handbook page,
  by route name. A route without a handbook page fails CI (§6).
- **The panel's context.** With the page context the assistant already knows which page the user is on; the frame
  adds the handbook page's slug for that route, so "what does this page do?" retrieves the right page first.
- The website keeps publishing `docs/` as today and adds the handbook; both are the same files.

## 4. What the handbook holds

Organised by what a reader is trying to do (the four kinds are kept apart, because mixing them is what makes
documentation hard to retrieve from):

| Part | One file per | Example | Written by |
|---|---|---|---|
| **Pages** (reference) | admin route and tab | `pages/assistant-build.md`: what the Build tab shows, every field, button and state, who sees it | a person, from a generated skeleton |
| **Tasks** (how-to) | thing a person wants done | `tasks/share-a-knowledge-base.md`: steps, what each role can do, what can go wrong | a person |
| **Concepts** (explanation) | idea | `concepts/information-classes.md`, `…/general-knowledge-modes.md`, `…/residency.md` | a person (much exists in `docs/how-it-works.md`) |
| **Reference** (generated) | code table | error codes and their messages, validation rules V1–V39, *Needs attention* kinds, settings with defaults and limits, roles × policies, run states and failure reasons, security events, metrics, the glossary | **a script**, from the code |
| **Troubleshooting** | symptom | `troubleshooting/publish-is-greyed-out.md`: the conditions, in the order to check them | a person, seeded from the V-rules and deny codes |
| **Operations** | the existing `docs/` pages | setup, runbook, upgrade guide | as today |

**Size:** about 45 page files (the router has about 30 routes, the detail pages have tabs), 40 tasks, 15 concepts, 12
generated reference files, 25 troubleshooting entries, the 17 operations pages.

## 5. How a file is written: for a person and for retrieval at once

The two readers want the same things more often than not. A person skims headings and lands in the middle from a
search; a chunk is a section read with no memory of the rest. So every rule below serves both.

### 5.1 Structure

1. **One topic per file, one question per `##` section.** A section is the unit of retrieval: 100 to 350 words. A
   longer section is two questions.
2. **Every section stands alone.** It names its subject in its first sentence ("On an assistant's *Access* tab, …"),
   never "as above", "this page", "the setting mentioned earlier". The chunker keeps the heading path with the chunk
   (`Assistant › Access › Check access`), but the body must still make sense without it.
3. **Headings are questions or tasks in the user's words**: *Why is Publish greyed out?*, *Share with another
   department*, not *Miscellaneous* or *Notes*. Headings are what both a skimming person and the keyword half of the
   hybrid search match on.
4. **The UI's own words, exactly, in italics**: *Limit to topics*, *Fallback*. A lint checks every italic phrase that
   is marked as a label against `labels.ts` (§6), so the handbook cannot drift from the screen, and a user who types
   a label they see finds it.
5. **Steps are numbered lists, one action each**, with the result the user should see. Conditions come before the
   step they guard ("With *Manage*: …").
6. **Tables for reference, never for prose.** A table row must be readable alone: the chunker repeats the header row
   with every part of a split table.
7. **Synonyms once, in a `Also called` line** under the title (*knowledge base — also: collection, kunskapsbas,
   source set*), including the Swedish terms staff use. This is what makes a Swedish question find an English page
   before the Swedish translation exists (§9).
8. **No screenshots as content.** An image may illustrate; every fact in it is also in text, and its alt text says
   what it shows. (Screenshots go stale silently; text is linted.)
9. **Each page file ends with *Related***: links to the tasks that use it and the concepts behind it. Links are
   relative Markdown links, resolved to `/help/…` in the admin and to the site's URLs on the website.

### 5.2 Front matter

```yaml
---
title: The assistant's Access tab
kind: page                 # page | task | concept | reference | troubleshooting | operations
route: /assistants/:id?tab=access
policy: manage             # the least policy that sees or can do what the file describes
topics: [assistants, access, apps]
also: [audience, målgrupp, vem får använda]
since: 0.13.0
generated: false
---
```

The pipeline maps `topics` to the knowledge base's topics, `kind`, `policy` and `route` to chunk metadata that
`search_handbook` returns, and `title` plus the heading path to the chunk's context line. `route` is what the *Help*
link and the page context use. `since` lets a section say "from 0.13.0" without prose.

### 5.3 A page file's fixed sections

*What it is for* (two sentences) · *Who sees it* · *What is on it* (one `###` per field, button or state: what it
means, its default, its limits, the validation code it can raise) · *What you can do here* (links to tasks) · *When
something looks wrong* (links to troubleshooting) · *Related*.

A fixed shape means a person always knows where to look and the generator (§6) can fill half of it.

## 6. How the handbook is produced and kept true

The hard part of documentation is not writing it once but keeping it right. The plan leans on generation and checks
so that a wrong handbook fails CI, like a wrong contract does today.

1. **Generated reference** (`scripts/handbook/generate.py`, run with `--check` in `verify.yml`, as
   `KALLA_UPDATE_CONTRACTS` works for contracts):
   - error codes and messages from `contracts/admin/v1/error-codes.json` and `messages.ts`;
   - validation rules from `ValidationCode` and `ConfigRules` (code, the sentence, the page that raises it);
   - *Needs attention* kinds from `AttentionKinds` with the sentence the assistant already has (`AttentionMeaning`,
     added 2026-12 for the real-model runs: the same text now serves both);
   - settings from the settings records (section, key, default, range, who may change it);
   - roles × policies from `PermissionMatrix`;
   - run states, failure reasons, deny codes, security events, metrics;
   - the glossary from `labels.ts` (each label with the page it is on).
2. **Generated skeletons for page files:** for each router route and tab, a file with the front matter, the fixed
   sections, and under *What is on it* one `###` per form field and action found in the view's labels, each marked
   `TODO`. A person (or an agent, reviewed by a person) writes the meaning. A `TODO` left in a file fails the release
   check, not the pull request.
3. **Checks in CI** (`scripts/handbook/check.py`, in the guard job):
   - every router route has a page file and every page file's `route` exists;
   - every phrase marked as a label exists in `labels.ts` with that exact text;
   - every internal link resolves (`check-doc-refs.py` already does this for `docs/`);
   - section length (a warning above 350 words, an error above 600), one `#` per file, no heading skipped;
   - no "above", "below", "this page" at the start of a section;
   - the manifest is current.
4. **A pull request that changes a page changes its handbook page.** The pull request template gets a line
   *Handbook:* (the files changed, or "no user-visible change"). When a label in `labels.ts` changes, the label lint
   fails until the handbook follows: the screen and the handbook cannot disagree for longer than one pull request.
5. **First writing, by agents under review.** One implementor per area (assistants, knowledge bases and sources,
   runs, costs and feedback, organisation and apps, platform settings), each given the view's code, the design
   section and the running page, each producing page files and the tasks for its area; the main session reads every
   file against the page in a browser, as it does for UI changes. The existing `docs/how-it-works.md` is split into
   concept files rather than rewritten.
6. **Evaluation, with the platform's own feature** (§8): a question set for the handbook, run nightly and before a
   release.

## 7. What it costs to run

- **Ingestion:** a few cents of embedding per release, minutes of worker time, about 1,500 chunks.
- **A question:** one more tool call when the question is about the product: one embedding call and a search
  (milliseconds, a fraction of a cent), 2,000 to 6,000 more characters in the prompt. Within the $0.05 limit by a
  wide margin at the prices measured on 2026-12-01.
- **A thirteenth schema** in every request: about 400 more characters on top of today's 12,900.
- **Residency and data protection:** the handbook is public text; a question about it sends no deployment data
  beyond what the frame already holds. It gives the assistant a useful mode that touches no staff names at all, which
  is worth saying to the data protection officer.

## 8. Dogfooding, on purpose

- **The handbook's evaluation set:** about 120 questions with the section that answers each ("How do I let another
  department use my knowledge base?" → `tasks/share-a-knowledge-base.md#share`), in Swedish and English, written
  with the tasks. Run with the platform's own evaluation: recall@5 is a release check, like the smoke evaluation
  today. A handbook change that makes a question unanswerable fails before it ships.
- **The website crawl (B of §2)** on the development and test stacks: a `crawl` source on the published handbook,
  compared with the bundled source's chunks. It exercises sitemap discovery, HTML cleaning of our own pages,
  incremental runs and removals on content we control and can change at will: the crawler's best regression test.
- **Content gaps.** The admin assistant stores no transcript (§18.8), so the handbook cannot learn from questions the
  way an assistant's *Content gaps* does. Proposed: `search_handbook` counts, per day, queries whose best hit is
  below the not-found threshold (a counter metric and a daily row with the count only, no text). Whether to keep the
  *query text* of such misses for the platform admin, opt-in, is a question for §10: it is the one thing that would
  tell us what to write next, and it is also a stored question.

## 9. Language

The admin UI is English (Decisions "Admin UI in English"); so is the handbook, first. Staff will ask in Swedish. With
a multilingual embedding model, the `also:` synonyms and the hybrid search's keyword half, a Swedish question finds an
English section, and the assistant answers in Swedish (it already follows the question's language). The evaluation set
measures exactly this. A Swedish handbook is a later translation of the same files (`handbook/sv/…`, same slugs and
anchors), ingested as a second source with a language tag; it follows the Swedish UI translation and uses its
glossary.

## 10. What the user decides (asked as four alternatives each)

1. **A thirteenth read tool.** `search_handbook` is the "later read named with its route" that §18.4 allows, and the
   constraint of 2026-12-01 was to ask before adding one.
2. **The source:** bundled (proposed); the website crawl; both, with the crawl on test stacks only (proposed as the
   second step); or bundled plus a crawl of the municipality's own pages from the start.
3. **Who may use the handbook knowledge base beyond the admin assistant:** nobody (proposed first); departments may
   link it to their own assistants; or it is offered as a ready "Källa support" assistant for editors.
4. **Keeping missed queries:** counts only (proposed); the text, opt-in, for platform admins; or nothing.
5. **How much handbook before it is switched on:** the pages and the generated reference (about 60 files, proposed
   as the first release); everything in §4; or the existing `docs/` only, as a first experiment this week.

## 11. Steps and queue items (drafts; ids not reserved)

**Step 0, an experiment before any decision (a day):** on the development stack, upload today's `docs/*.md` into a
throwaway knowledge base and ask twenty product questions through the retrieval test. It shows how well operator
prose retrieves as it is, which is the baseline every writing rule in §5 has to beat, and costs nothing to throw away.

| Item | What | Owner | Waits on |
|---|---|---|---|
| **M** | Decisions and design: §18.4's thirteenth tool with its policy exception, the built-in knowledge base (data-model: the fixed id, system-managed source), Help in admin §5, the handbook's rules as `handbook/README.md` | main | §10 |
| **H-1** | `handbook/` layout, front matter, `generate.py` with the reference files, `check.py` in the guard job, the manifest; `site/content.mjs` publishes it | a | M |
| **H-2** | Page skeletons from the router and labels; the first area written and reviewed (assistants), as the pattern | a (agents per area, main reviews in the browser) | H-1 |
| **H-3** | The remaining areas' pages and tasks; `docs/how-it-works.md` split into concepts; troubleshooting from V-rules and deny codes | a | H-2 |
| **B-116** | The built-in knowledge base and the bundle sync in `kalla-admin` (manifest diff, upload batch, removals), front matter to chunk metadata and topics, read-only in the UI | b | M |
| **B-117** | `search_handbook` (registry, policy test's named exception, result cut, cost counted), the frame's rule, the page context's handbook slug, `Settings.AdminAssistant.Handbook` | b | B-116 |
| **B-118** | `/help` in the admin UI and the *Help* link per page; the route check | b | H-1 |
| **E-1** | The handbook's evaluation set and its release check; the website-crawl comparison on the test stack | main, a | H-3, B-116 |
| **R** | With real models: twenty product questions in Swedish and English, with and without page context; what it retrieved, whether the answer follows the handbook, links, cost | main | B-117, H-2 |

**Done when** (the whole): a platform admin on a fresh install asks "How do I share a knowledge base with another
department?" in Swedish and gets the handbook's steps, in Swedish, with a link that opens the Help page at that
section; the same on a host with no internet; after an upgrade the answer follows the new release's text; a renamed
button fails CI until the handbook says the new name; recall@5 on the evaluation set is a number in the release notes.

## 12. Not proposed

Fine-tuning a model on the docs; putting the handbook in the system prompt (66,000 words today, and every question
would pay for all of it); a crawler that signs in to the admin; a separate documentation search service; vectors
built at release time and shipped (they depend on each deployment's embedding model); generating the prose of page
files unreviewed.
