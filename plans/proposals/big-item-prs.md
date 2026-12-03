# Big items: a primary pull request with parts

> **Status:** **proposal, direction agreed** (user, 2026-12-03: "sounds like a good workflow plan"). Not binding until
> its steps under *Adoption* are done: the rule is in force when `AGENTS.md` and Decisions "CI on the self-hosted
> runner" say so. Written by the main session, 2026-12-03, at `main` 3a3398d2, from a read of the workflows, the
> ownership check, the ruleset *Protect main* and the last 40 `verify.yml` runs. The CI changes are untested on a real
> pull request until the pilot.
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

1. **Primary:** `a/<id>-<slug>`, opened as a **draft** PR to `main` from the first push.
2. **Parts:** `a/<id>-<slug>-p<n>-<part>`, each a PR with the primary as base. The name is flat because Git refuses
   `a/X/p1` while `a/X` exists.
3. **CI on a part:** only the guard job (ownership, doc references, fragment form), about 30 seconds. The heavy jobs are
   switched off when the base is not `main`.
4. **Review of a part:** while it is open, by the main session or a fresh-context reviewer, recorded as a comment
   "reviewed at `<sha>`". No GitHub approval, since the primary is unprotected. Squash-merge into the primary.
5. **Local tests replace CI for parts:** each part's body names the test projects that ran.
6. **Keeping up with `main`:** the primary's owner merges `origin/main` in (no rebase) daily and before marking ready.
   A part starts from the primary's current tip.
7. **Finish:** on the primary's tip, build the solution and run the touched test projects (and the browser tests for
   UI changes); list every part in the body with link, reviewed sha and tests; mark ready. That is the one full CI run.
   Ask for approval once it is green, since any later push dismisses it. Squash into `main`.
8. **Bookkeeping:** one `changes/` fragment per part; the last part ticks the queue item. Delete the primary only when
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
| C1 | **One rule for the heavy jobs: they run only on a non-draft PR to `main`.** In the filter step, for a pull request that is a draft or whose base is not `main`, emit `false` for every output and exit | Parts run only the guard job. No required check is left pending, because a job skipped by `if` reports success | `verify.yml` filter step (pass `BASE_REF: ${{ github.base_ref }}` and the draft flag); the same in `parser.yml` |
| C2 | **The guard job also runs on drafts.** Drop the draft condition from the `changes` job, now that C1 keeps the heavy jobs off | A draft primary gets ownership, doc-reference, fragment and handbook feedback at each sub-merge for 30 seconds, instead of all of it at the end | `verify.yml:45`, `parser.yml:29`, `pages.yml:34` |
| C3 | **Retargeting starts a run.** Add `edited` to the trigger types, and let the guard job run on it only when the base changed (`github.event.changes.base`) | Without it a part retargeted to `main` shows no checks until its next push and cannot merge | `verify.yml:18`, `parser.yml` |
| C4 | `branches: [main]` under `pull_request` | Neither is a required check, and neither is useful on a part | `pages.yml:17`, `entra.yml:7` |
| C5 | **One mid-way full run on a primary is allowed**, by dispatch from the Actions tab (`workflow_dispatch` exists and runs every job) | Buys back the early warning on a risky item without leaving draft. Needs no YAML, only an exception to "don't dispatch workflows by hand" | AGENTS.md |
| C6 | **`scripts/ci/verify-local.sh`**: computes the same path filters from the diff against the base, runs the matching local steps (build, `backend-tests.sh` for the touched test projects, the admin UI's unit tests and lint) and prints the line for the PR body | Local verification replaces CI on parts, so it should be one command with one output, not each agent's own choice | new script; extend `backend-tests.sh` if it cannot take a project list |
| C7 | **Re-run only the failed job** on the final run (`gh run rerun --failed`), and keep moving flaky tests to the `Flaky` trait | With one full run per item, a flake is the most likely reason the final run fails; eight flaky-test issues are open | practice; the trait exists |
| C8 | Correct the header comment that says GitHub "cannot enforce required checks (private repo on the free plan)" | The repository is public and the ruleset requires six checks | `verify.yml:4-5` |

Not proposed: a merge queue. GitHub offers it only for repositories owned by an organisation (unconfirmed), and with
`strict` off and a daily merge of `main` into the primary it adds little here.

Pitfalls to write down with the change:

- A PR with a merge conflict gets no run at all; resolve the conflict first.
- Skipped jobs show green on a part and on a draft; that is not verification.
- The final run tests the merge with `main` as it was when the run started. Merge `main` into the primary right before
  marking it ready.
- None of this is tested on a real sub-PR yet. The pilot below is the test.

Do #1324's changes first (sorted registries, generated handbook files not committed, per-file results). They remove
most of the conflicts a long-lived primary would otherwise collect: 45 of December's 85 branch merges conflicted.

## The shapes considered

| Option | CI per part | Per-part review | Parallel agents | Weakness |
|---|---|---|---|---|
| **A. Draft primary, parts target it, guard job only on parts (chosen)** | 30 s | Yes | Yes | Late CI surprise; drift |
| B. As A but zero CI on parts (`branches: [main]` everywhere) | None | Yes | Yes | Loses the per-part ownership and doc-reference guards |
| C. One draft PR, one commit per part, no sub-PRs | None | No | No | No review unit; two agents share a branch. Needs no CI change |
| D. Stacked PRs to `main` in sequence (today's practice for big items) | Full | Yes | Partly | Full CI per part; the squash-conflict pain already recorded |

**Chosen: A** (user, 2026-12-03). It keeps the cheap guards where mistakes are cheapest to fix and costs one full run
per item. C is a good fallback for a single agent with a medium change and works today.

One consequence to keep in view: **the user's approval moves from per PR to per item.** The parts are reviewed by agents
only, and the final PR is larger. The part list in the primary's body is what keeps that review tractable.

## Text for AGENTS.md (after "PRs.")

> - **Big items.** When an item needs three or more parts, or two agents: open `a/<id>-<slug>` as a **draft** PR to
>   `main` (the primary) and target each part's PR (`a/<id>-<slug>-p<n>-<part>`) at it. A part runs only the guard job
>   in CI: run its test projects locally and name them in its body; it is reviewed while open and squash-merged without
>   an approval. Each part adds its own `changes/` file; the last one ticks the item. Merge `main` into the primary
>   daily (no rebase). Before marking it ready: the touched test projects and, for UI changes, the browser tests on its
>   tip, with every part listed in its body. Three days at most. A cross-stream primary is `int/<id>-<slug>`, opened by
>   the main session.

Decisions "CI on the self-hosted runner" would then read "run on every non-draft PR **to `main`**; a PR to another
branch runs only the guard job", with the same wording in `README.md` and `repo-and-deployment.md`.

## Adoption

In this order:

1. **#1324's changes first** (#1328: sorted registries, the handbook manifest not committed, per-file results,
   `scripts/inflight.py`): they remove most of the conflicts a long-lived primary would collect. #1328 also adds steps
   to `verify.yml`'s guard job, so the CI changes below are written on top of it. #1328 is itself shape C: one draft,
   one commit per point, full CI once.
2. **The CI changes C1 to C4 and C8** in one pull request to `.github/workflows/`; `scripts/ci/verify-local.sh` (C6) in
   another.
3. **The rule:** the main session adds the text above to `AGENTS.md`, with C5's exception to "don't dispatch workflows
   by hand", and amends Decisions "CI on the self-hosted runner" to "run on every non-draft PR **to `main`**; a PR to
   another branch, and a draft, runs only the guard job". The same wording goes into `README.md` and
   `platform/repo-and-deployment.md` §8.
4. **A pilot** on one item of three parts that moves files more than it changes behaviour, for example sorting
   `Kalla.AdminApi`'s 101 root files into feature folders, splitting its three largest endpoint files (the split of
   `AssistantEndpoints.cs` that #1328's hand-offs propose), and the same folders in `Kalla.AdminApi.Tests`. The pilot
   checks C1 to C3 on real pull requests, the ownership check on a part, and what the final review looks like.
5. **After the pilot:** correct this document's thresholds (parts, files, days) from what it showed, and move the
   lessons to `plans/work/main-handbook.md`.

## Open after adoption

- **`scripts/inflight.py` and parts** (#1328). It lists every open pull request, drafts and parts included, so it
  serves as the register of what is taken. For a part it needs `--base <the primary's branch>`, and it leaves out only
  the branch's own pull request: the primary, which holds every merged part's files, then shows as an overlap. Either
  it learns to leave out the base branch's pull request too, or the rule says to read past that line.

- Whether a part needs a second agent's review at all when it is a pure move.
- Whether the primary should merge into `main` as a merge commit, so the parts stay bisectable. Squash is proposed
  because every other pull request is squashed.
- A merge queue, if the repository moves to an organisation.
