# Big items: a primary pull request with parts

> **Status:** **adopted 2026-12-04: Adoption step 1 done (#1369); step 2 (the ownership check) in K-2 (#1388); the CI
> changes C1, C2, C4, C5 and C8 in K-3 (#1395); C6 in K-4 (#1397).** `AGENTS.md` (*Big items*) and Decisions "Work is divided
> by item" carry the rule. Direction agreed by the user, 2026-12-03 ("sounds like a good workflow plan").
> Written by the main session, 2026-12-03, at `main` 3a3398d2, from a read of the workflows, the
> ownership check, the ruleset *Protect main* and the last 40 `verify.yml` runs. The CI changes are untested on a real
> pull request until the pilot. Revised 2026-12-04 from the review on #1357 (C3 dropped; C1, C2, C4 to C6 and steps 1, 6
> and 8 corrected), every point checked against the workflows at `main` 33bdee56.
> **Scope:** how agents build a change too big for one pull request: one primary pull request to `main`, parts that
> target the primary's branch, and full CI once. With it, the changes to the workflows that make this cheap.
> Companion: [`items-instead-of-streams.md`](items-instead-of-streams.md), which replaces the streams; this proposal
> works with or without it.

## The problem

A big item is built today as sibling pull requests to `main`, each with full CI (`a/A-48-email-parser` #1318 and
`a/A-48-email-children` #1321), or as one large pull request that nobody can review in parts. The first costs a
`backend` run of about 7 minutes per push per part on runners that already queue, and leaves `main` half-done between
the parts. The second has no review unit.

## What is true today

- **A sub-PR would run full CI today.** `verify.yml` and `parser.yml` trigger on every `pull_request` with no base
  filter, so targeting another branch changes nothing by itself.
- **A draft PR already costs nothing.** The first job has `if: … || !github.event.pull_request.draft`, every other job
  needs it, and `ready_for_review` is a trigger. So a draft primary PR runs CI once, when it is marked ready.
- **The ownership check reads the head branch's prefix**, so a sub-PR `a/…` is checked on its own diff whatever its
  base.
- **Path filters use the PR's whole diff**, so the final primary PR gets every job its parts need.
- **Only `main` is protected** (one approval, six required checks, stale approvals dismissed on push). Other branches
  have no rules.
- **Fragments** are validated by file suffix and form only, so several per primary work.
- Lessons already in `plans/work/main-handbook.md`: `gh pr merge --delete-branch` on a base closed the stacked PR; force
  pushes are stopped; a PR built on a branch that is then squash-merged conflicts.

## Recommended shape

1. **Primary:** `a/<id>-<slug>`, opened as a **draft** PR to `main` from the first push. `gh pr create` refuses a branch
   with no commits ahead of its base, so the first commit is `git commit --allow-empty -m "Claim <id>: <slug>"`; the
   ownership check passes on an empty diff, and the squash into `main` drops the commit.
2. **Parts:** `a/<id>-<slug>-p<n>-<part>`, each a PR with the primary as base. The name is flat because Git refuses
   `a/X/p1` while `a/X` exists.
3. **CI on a part:** only the guard job (ownership, doc references, fragment form), about 30 seconds. The heavy jobs are
   switched off when the base is not `main`.
4. **Review happens once, on the primary → `main`, part by part** (user, 2026-12-04). Only `main` is protected, so a
   part's review would be a habit, not a gate. A part merges into the primary on the guard job and its local tests
   (step 5), squash-merged. It is reviewed while open only when it touches security, a schema or a contract, where a
   fault the next parts build on costs most.
5. **Local tests replace CI for parts:** each part's body names the test projects that ran.
6. **Keeping up with `main`:** the primary's owner merges `origin/main` in (no rebase) daily and before marking ready.
   A part starts from the primary's current tip. Parts cut from the tip don't conflict with each other's squash; a part
   cut from another open part does, once that one is squashed (the case in `main-handbook.md`). So a part that depends
   on another waits until it is merged into the primary; where that costs too much, merge the first part into the
   primary with a merge commit instead of a squash (the primary is squashed into `main` anyway). Not a rebase: force
   pushes are stopped here.
7. **Finish:** on the primary's tip, build the solution and run the touched test projects (and the browser tests for
   UI changes); list every part in the body with its link, its squash commit on the primary and its tests; mark ready.
   That is the one full CI run. **The review goes part by part:** each part's squash commit is one review unit, read by
   another session or by a fresh-context subagent per part, run in parallel (a brief of its own: the commit, the design
   sections, what to look for, not the author's conclusions; each finding checked in the files before it is acted on).
   The body records "reviewed at `<sha>`" per part and by whom. Ask for approval once it is green and reviewed, since
   any later push dismisses it. Squash into `main`.
8. **Bookkeeping:** one `changes/` fragment per item, not per part (five parts would otherwise be five changelog
   bullets): `changes/<the primary's branch>.md`, written in the last part or on the primary before it is marked ready
   (`unreleased.py check` reads the form only). The last part ticks the queue item. Delete the primary only when
   no PR still has it as base.
9. **Cross-stream item,** while the streams exist: the main session opens `int/<id>-<slug>`; stream b pushes
   `b/…-p<n>-…` against it from the other machine. The final PR is then not ownership-checked, so the per-part check
   is what enforces ownership. With [`items-instead-of-streams.md`](items-instead-of-streams.md) this case disappears:
   an item is vertical and has one primary.

**When to use it** (suggested thresholds): three or more parts, more than about 40 files or 2,000 lines, parts that
would leave `main` half-done, or two agents on one item. Otherwise a plain PR. Cap a primary at 3 working days and
about 6 parts: `main` took roughly 40 PRs in two days, so drift is the main cost.

## CI changes

Measured on the last 40 finished `verify.yml` runs: the guard job takes under a minute, `backend` 7 minutes on average
(11 at most) and failed 5 times of 21, `admin-ui` 1 minute, `deploy-checks` 1.5. Several runs took one to two hours
from creation to result, which is queueing and re-runs rather than job time (not broken down further). So the cost of
CI is less the minutes of one run than the number of runs waiting on the runners, and a flaky `backend` run costs a
whole extra round. That is what the changes aim at.

| # | Change | Why | Where |
|---|---|---|---|
| C1 | **One rule for the heavy jobs: they run only on a non-draft PR to `main`.** In the filter step, for a pull request that is a draft or whose base is not `main`, emit `false` for every output and exit | Parts run only the guard job. No required check is left pending, because a job skipped by `if` reports success | `verify.yml` filter step (pass `BASE_REF: ${{ github.base_ref }}` and the draft flag). `parser.yml` takes C4 instead |
| C2 | **The guard job also runs on drafts.** Drop the draft condition from `verify.yml`'s `changes` job, now that C1 keeps the heavy jobs off | A draft primary gets ownership, doc-reference, fragment and handbook feedback at each sub-merge for 30 seconds, instead of all of it at the end. Not in `pages.yml` (its job is the website build itself: `npm ci`, the audit, the build) nor `parser.yml` (its `changes` job has no guard steps, only a checkout and a diff): both keep their draft condition | `verify.yml:45` |
| C3 | *Dropped* (review on #1357): `edited` as a trigger. `verify.yml:28-30` groups runs by `verify-<event>-<ref>` with `cancel-in-progress`, so any edit of a PR's title or body would cancel a `backend` run in progress before any job's `if` is read, and the new run's skipped jobs would report success on the same head, replacing a failed required check | A part retargeted to `main` (rare) gets its run from a merge of `origin/main` (needed before merging anyway) or by closing and reopening it (`reopened` is a trigger) | – |
| C4 | `branches: [main]` under `pull_request` | None is a required check on a base other than `main` (nothing is), and none is useful on a part; a draft to `main` still skips as today | `pages.yml:17`, `entra.yml:7`, `parser.yml` |
| C5 | **One mid-way full run on a primary is allowed**, by dispatch with an optional input `base`: empty runs everything as now; `main` applies the path filter to `origin/main...HEAD` | Buys back the early warning on a risky item without leaving draft. Without the input a dispatch runs every job (`verify.yml:71-73` sets all outputs for anything that is not a pull request or push), so an admin-UI primary would also build the Postgres, ClamAV and renderer images | `verify.yml` filter step (a few lines); the exception to "don't dispatch workflows by hand" in AGENTS.md |
| C6 | **`scripts/ci/verify-local.sh`**: computes the same path filters from the diff against the base, runs the matching local steps (build, `backend-tests.sh` for the touched test projects, the admin UI's unit tests and lint) and prints the line for the PR body. The test projects come from the project graph: the `<ProjectReference>` edges from each changed `src/<Project>/` to the `tests/*.Tests` projects that reach it, so the choice stays right as projects are split; every project when the diff touches what the graph doesn't show (`Directory.Packages.props`, `Directory.Build.*`, `global.json`, `contracts/`, `tests/fixtures/`, `deploy/postgres/`, `Kalla.TestKit`) | Local verification replaces CI on parts, so it should be one command with one output, not each agent's own choice. `verify.yml` has one coarse `code` flag and `backend-tests.sh` runs every project | new script; extend `backend-tests.sh` to take a project list |
| C7 | **Re-run only the failed job** on the final run (`gh run rerun --failed`), and keep moving flaky tests to the `Flaky` trait | With one full run per item, a flake is the most likely reason the final run fails; eight flaky-test issues are open | practice; the trait exists |
| C8 | Correct the header comment that says GitHub "cannot enforce required checks (private repo on the free plan)" | The repository is public and the ruleset requires six checks | `verify.yml:4-5` |

Not proposed: a merge queue. GitHub offers it only for repositories owned by an organisation (unconfirmed), and with
`strict` off and a daily merge of `main` into the primary it adds little here.

Pitfalls to write down with the change:

- A PR with a merge conflict gets no run at all; resolve the conflict first.
- Editing a PR's title or body starts no run (C3 dropped); a retargeted part gets its run from a merge of `main` or a
  close and reopen.
- Skipped jobs show green on a part and on a draft; that is not verification.
- The final run tests the merge with `main` as it was when the run started. Merge `main` into the primary right before
  marking it ready.
- None of this is tested on a real sub-PR yet. The pilot below is the test.

Do #1324's changes first (sorted registries, generated handbook files not committed, per-file results). They remove
most of the conflicts a long-lived primary would otherwise collect: 45 of December's 85 branch merges conflicted.

## The shapes considered

| Option | CI per part | Per-part review | Parallel agents | Weakness |
|---|---|---|---|---|
| **A. Draft primary, parts target it, guard job only on parts (chosen)** | 30 s | At the final PR, per part commit | Yes | Late CI surprise; drift; a fault found late |
| B. As A but zero CI on parts (`branches: [main]` everywhere) | None | Yes | Yes | Loses the per-part ownership and doc-reference guards |
| C. One draft PR, one commit per part, no sub-PRs | None | No | No | No review unit; two agents share a branch. Needs no CI change |
| D. Stacked PRs to `main` in sequence (today's practice for big items) | Full | Yes | Partly | Full CI per part; the squash-conflict pain already recorded |

**Chosen: A** (user, 2026-12-03). It keeps the cheap guards where mistakes are cheapest to fix and costs one full run
per item. C is a good fallback for a single agent with a medium change and works today.

One consequence to keep in view: **the user's approval moves from per PR to per item.** The final PR is larger;
reviewing it per part commit, with the part list in the primary's body, is what keeps that review tractable.

## Text for AGENTS.md (after "PRs.")

> - **Big items.** When an item needs three or more parts, or two agents: open `a/<id>-<slug>` as a **draft** PR to
>   `main` (the primary; an empty first commit `Claim <id>: <slug>` lets it open) and target each part's PR
>   (`a/<id>-<slug>-p<n>-<part>`) at it. A part runs only the guard job in CI: run its test projects locally and name
>   them in its body; it is squash-merged without an approval, and reviewed while open only when it touches security, a
>   schema or a contract. The final PR is reviewed part by part (each part's squash commit, a fresh-context reviewer
>   each). One `changes/` file per item, named after the primary's branch; the last part ticks the item. A part that
>   needs another part waits until that one is merged into the primary. Merge `main` into the primary daily (no rebase).
>   Before marking it ready: the touched test projects and, for UI changes, the browser tests on its tip, with every
>   part listed in its body. Three days at most. A cross-stream primary is `int/<id>-<slug>`, opened by the main
>   session.

Decisions "CI on the self-hosted runner" would then read "run on every non-draft PR **to `main`**; a PR to another
branch runs only the guard job", with the same wording in `README.md` and `repo-and-deployment.md`.

## Adoption

In this order:

1. **Done: #1324's changes first** (#1328, merged 2026-12-04 as `ff664f86`: sorted registries, the handbook manifest not
   committed, per-file results, `scripts/inflight.py`): they remove most of the conflicts a long-lived primary would
   collect. #1328 also adds steps to `verify.yml`'s guard job, so the CI changes below are written on top of it. #1328
   is itself shape C: one draft, one commit per point, full CI once.
2. **The CI changes C1, C2, C4, C5's input and C8** in one pull request to `.github/workflows/`;
   `scripts/ci/verify-local.sh` (C6) in another.
3. **The rule:** the main session adds the text above to `AGENTS.md`, with C5's exception to "don't dispatch workflows
   by hand", and amends Decisions "CI on the self-hosted runner" to "run on every non-draft PR **to `main`**; a PR to
   another branch, and a draft, runs only the guard job". The same wording goes into `README.md` and
   `platform/repo-and-deployment.md` §8.
4. **A pilot** on one item of three parts that moves files more than it changes behaviour, for example sorting
   `Kalla.AdminApi`'s 101 root files into feature folders, splitting its three largest endpoint files (the split of
   `AssistantEndpoints.cs` that #1328's hand-offs propose), and the same folders in `Kalla.AdminApi.Tests`. The pilot
   checks C1, C2 and C4 on real pull requests, the ownership check on a part, and what the final review looks like.
5. **After the pilot:** correct this document's thresholds (parts, files, days) from what it showed, and move the
   lessons to `plans/work/main-handbook.md`.

## Open after adoption

- **`scripts/inflight.py` and parts** (#1328). It lists every open pull request, drafts and parts included, so it
  serves as the register of what is taken. For a part it needs `--base <the primary's branch>`, and it leaves out only
  the branch's own pull request: the primary, which holds every merged part's files, then shows as an overlap. Either
  it learns to leave out the base branch's pull request too, or the rule says to read past that line.

- Whether the primary should merge into `main` as a merge commit, so the parts stay bisectable. Squash is proposed
  because every other pull request is squashed.
- A merge queue, if the repository moves to an organisation.
