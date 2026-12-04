# Items instead of streams

> **Status:** **adopted 2026-12-04: Adoption step 1 done (this PR); step 2 (the ownership check) and the CI changes
> follow.** The rules are in Decisions "Work is divided by item" and `AGENTS.md` (*Working on an item*). Direction
> agreed by the user, 2026-12-03 (the streams were "mostly something we used at the start of the project"; "sounds
> like a good workflow plan"). Written by the
> main session, 2026-12-03, at `main` 3a3398d2, from the pull requests and issues since 2026-10-01 and a read of the
> ownership check. Revised 2026-12-04 from the review on #1357 (the protected list, the branches it lets through, the
> item's own files, the queue command) and the user's answers to *Open*, now under *Decided*.
> **Scope:** how work is divided between agents: the two streams, their queues, the ownership map and its check, the
> branch prefixes and the `stream-a`/`stream-b` labels. Companion: [`big-item-prs.md`](big-item-prs.md).

## What the numbers say

- **Most PRs are outside the stream model.** Of about 1,000 PRs, 363 come from `main-session/…` branches. In December
  so far it is 70 of 128, against 37 from `b/…` and 14 from `a/…`.
- **The ownership check doesn't see them.** `scripts/check-ownership.py:92-95` checks only `a/*` and `b/*`; any other
  prefix passes. So the map constrains under half of the changes, and not the design documents it lists as `main`
  when the branch is `main-session/…`, `ci/…`, `ui/…` or `docs/…`.
- **Streams are not machines or people any more.** One account authors both `a/…` and `b/…` PRs; the other authors the
  `main-session/…` ones, which regularly carry stream work announced on an issue ("Main session takes B-113 to B-115",
  #1249; #1234; #1207; #1170).
- **The boundary costs hand-offs.** A feature that crosses it is cut into an item per stream plus an issue: A-48's
  email parser needed #1319 for the upload pre-check in b's path, B-95 needed #1189 for a Compose variable in a's,
  B-98 needed #1311 for handbook text. The map itself carries exceptions for b's files inside a's tree
  (`Processing/Pii/**`, `HnswIndexHealth.cs`) and for a generated file (#1191).
- **The labels have become area tags.** `stream-a`/`stream-b` issues number 183 in November and 32 in the first three
  days of December, and most recent ones are fault lists and flaky tests filed by area, not requests to a path owner.
- **What does prevent collisions** is the item's *Paths* line and, from #1324, `scripts/inflight.py`. The conflicts
  that remain (53 % of December's merges) are in shared registries, which the streams never separated.

The streams did their job at the start: two agents building two halves against agreed contracts. Now the halves exist,
work is vertical, and the rule is mostly worked around.

## The proposal

1. **One queue of vertical items.** An item is a slice a user would recognise (worker, migration, API, page, handbook
   text, Compose variable together). It keeps today's form: do, paths, done-when, waits on, read.
2. **One file per item:** `plans/work/items/<id>-<slug>.md`, moved to the archive at release. Ticking an item then
   never conflicts with another item's tick, in the same way #1324 makes the results files per result. Existing IDs
   stay; new items take the next free number of the series `K-` (*Decided*). Each file starts with a short header a
   script can read (status, order, waits on), and `scripts/plan-entries.py queue` lists the items that are ready and
   not claimed by an open draft pull request. The claim lookup needs `gh` (as `inflight.py` uses it when present), so
   `queue` is a local command, not a guard step. It saves reading 20 to 40 files to find the next item.
3. **The draft PR is the claim.** Whoever starts an item opens its draft PR first (for a big item, the primary of
   [`big-item-prs.md`](big-item-prs.md)).
   `scripts/inflight.py` and `gh pr list --draft` show what is taken, on either machine. No second register.
4. **Branch prefixes say what kind of change it is, not who owns the path:** `work/<id>-<slug>` (and
   `work/<id>-<slug>-p<n>-<part>`), `design/<slug>`, `fix/<issue>-<slug>` (or `fix/<slug>` for a small change with no
   item and no issue), `release/<version>`. `dependabot/…` stays. **Any other prefix fails** the check, except `a/`,
   `b/` and `main-session/`, let through until the pull requests open at the switch are merged. (The last 400 PRs:
   `main-session` 165, `b` 134, `a` 63, `dependabot` 17, `ci` 7, `ui` 5, `docs` 4.)
5. **The ownership map shrinks to protected paths, checked on every branch:**
   - design documents (`plans/**` except the item being ticked and its results, `platforms/**`) change only on
     `design/…` branches, so "design documents are read-only for implementers" is enforced for everyone, which it
     isn't today. The exception is checked: `<id>` comes from `work/<id>-<slug>` (a part's branch starts the same way),
     and the branch may write `plans/work/items/<id>-*.md` and `plans/work/results/<id>-*.md`, matched with the hyphen
     so `K-1` does not open `K-12`'s files;
   - the root build files, the map and its enforcer `scripts/check-ownership.py` likewise, and what
     `.github/stream-ownership.txt` protects today so nothing drops out in the rewrite: `AGENTS.md`, `CLAUDE.md` and the
     other root `*.md`, `.claude/**`, `.agents/**`, `.github/pull_request_template.md`, `LICENSE`,
     `docs/stakeholder-report.html`. The guard runs the base's copies of the script and the map (`git show
     "$BASE_SHA:scripts/check-ownership.py"`, the map likewise), since today it runs the pull request's own
     (`verify.yml:113`) and a branch that edits either is checked by its own edit. `verify.yml` itself still comes from
     the pull request, so this stops mistakes, and the review stops the rest;
   - `release/…` branches may write what a release folds and archives: `changes/`, `CHANGELOG.md`,
     `docs/upgrade-guide.md`, `plans/work/results/`, `plans/decisions-log/` and `plans/work/items/` (the three release
     branches so far were `release-0.9.x`, without the slash);
   - `dependabot/…` (docker, github-actions, nuget, npm, uv) may change `Directory.Packages.props`, lock files and
     `.github/workflows/`, which the root-build-file rule would otherwise refuse it;
   - shared registries stay append-only, and #1324's sorted check replaces the rule for those it covers;
   - a path that matches no rule is free. About 15 lines instead of 80 rules.
6. **Roles by activity:** the *design session* changes `plans/` and settles deviations; an *implementer* takes an item;
   a *reviewer* is any fresh-context session that didn't write the change, on either machine, or a subagent the author
   starts for it with a fresh context and a brief of its own (*Decided*); the approval on `main` stays with the other
   account or the user, as GitHub enforces. The main session keeps the merge duty and the roadmap.
7. **Labels:** `stream-a`/`stream-b` become area labels (`area:worker`, `area:admin`, `area:deploy`, `area:ci`), which
   is how they are used. An issue is a fault or a question, no longer a request for permission.

What this changes for [`big-item-prs.md`](big-item-prs.md): the `int/` case goes, a part is cut where review is easiest
rather than where the stream boundary runs, and the hand-off issue becomes a part of the same primary.

**What is lost, and what covers it:**

| Lost | Covered by |
|---|---|
| A hard stop when an agent edits outside its half | The item's *Paths*, `inflight.py` at start, the reviewer; C2's guard on drafts for the protected paths |
| Two queues that two agents can drain without talking | The draft PR as claim; items marked *waits on* as today |
| A named owner for each path | Area labels; the last item that touched the path (Git) |

## The options considered

| Option | Effect |
|---|---|
| **Items instead of streams: one queue, protected paths only, prefixes by kind (chosen)** | Removes the hand-off issues and the `int/` case, and makes the design-document rule apply to every branch. Costs one migration: AGENTS.md, the prompts, the map and its script, the queue files, the PR template, the labels |
| Keep the streams as queues and labels, make the ownership check advisory (a warning in the guard job) | Smallest change; ends the workarounds but keeps two queues and items cut along the old boundary |
| Keep the streams, and make `main-session/…` branches subject to the map too | Restores the rule as written; more hand-offs, and the main session could no longer take stream items |
| Leave as is | No work; the rule keeps applying to under half of the changes |

## Adoption

At a wave boundary, when few stream pull requests are open:

1. **One design pull request** (main session):
   - `AGENTS.md`: *Working in a stream* becomes *Working on an item* (the queue, the claim, the prefixes, the protected
     paths); `CLAUDE.md`'s worktree line names `work/<id>-<slug>`.
   - `plans/work/stream-a.md` and `stream-b.md` become `plans/work/items/`, one file per open item with its ID kept;
     `plans/work/prompts/` gets one start prompt.
   - A decision "Work is divided by item" in `decisions.md`, and the roadmap and `plans/README.md` follow.
   - The pull-request template loses its stream line.
2. **One code pull request**, after #1328 (merged 2026-12-04; it changed the same map, `AGENTS.md` and the prompts):
   `.github/stream-ownership.txt` becomes the protected-paths list and `scripts/check-ownership.py` checks it on every
   branch. Open `a/…`, `b/…` and `main-session/…` pull requests finish under their names (point 4 lets those prefixes
   through until they are merged); then the exception goes.
3. **Labels:** `stream-a` and `stream-b` are renamed to area labels on GitHub, open issues included.
4. **The other machine:** its agent gets the new start prompt before its next item (an issue, as for the Källa
   rename).

The text for `AGENTS.md` in [`big-item-prs.md`](big-item-prs.md) then reads `work/<id>-<slug>` where it says
`a/<id>-<slug>`, and its last sentence about the cross-stream primary goes.

## Decided

The user, 2026-12-04 (the question tool, the recommended option each time):

- **The ID series:** `A-`, `B-` and `M-` stay for existing items, so references in Git, pull requests and the roadmap
  stay valid; new items start at `K-1` (`I-1` reads as `1-1` or `l-1`). Only `design/…` branches create item files, so
  two sessions cannot take the same number.
- **Who reviews:** two things. *Code review* of an item (for a big item, per part at the final pull request,
  `big-item-prs.md` step 7): any fresh-context session that did not write it, on either machine. The author may also
  review its own change through a **subagent with a fresh context** (user, 2026-12-04): the brief gives the diff, the
  item and the design sections it implements, and what to look for (the threat model, producer and consumer on both
  sides), never the author's own conclusions; the author checks each finding in the files before acting on it, and the
  comment says "reviewed at `<sha>` by a fresh-context subagent". *Approval on `main`:* the other account or the user,
  which GitHub already enforces (no self-approval).
- **The results files** (#1328 makes them `plans/work/results/<stream>-<row>-<slug>.md`): new files are
  `<item-id>-<row>-<slug>.md` (`k-1-142-…`), or `row-<row>-<slug>.md` for a check that belongs to no item, so a result
  stays traceable to its item and point 5's rule covers it. The two stream rules go, and `scripts/plan-entries.py check`
  accepts both forms until the next release folds the old ones.
