# Källa

RAG, crawling and chat platform for Swedish municipalities and other organisations, built as small .NET 10 services on
top of Fors, the LLM gateway.
This repo holds the design (`plans/`, with the goal and principles in `01-general-idea.md`; background research on
other platforms, not binding, in `platforms/`) and, from P0, the code in the layout of
`plans/platform/repo-and-deployment.md` §1.

## Where the truth is

Two layers, read in this order:

1. `plans/decisions.md`, the **decisions** in force: one entry per topic, in the present tense, and every entry binds.
   A decision is cited by its entry's name (`Decisions "Cost attribution"`); an older name is in the entry's *Also*
   line. The dated history is `plans/archive/decisions-log.md` (its newest lines in `plans/decisions-log/` until a
   release folds them) and doesn't bind.
2. The detail document for your area (`plans/*/design*.md`, `plans/platform/data-model.md`,
   `plans/platform/repo-and-deployment.md`). `plans/README.md` maps areas to documents. It states every rule that
   applies, in the present tense; where it and a decision differ, the decision wins and the document is a bug to
   report.

The cross-cutting passes and the finished phase plans are in `plans/archive/` and no longer bind (each pass ends with a
ledger of where its rules went), except the performance pass's capacity model, scaling triggers and scale tests, which
remain binding as reference (`plans/roadmap.md` names the sections).

**Your assignment** is an item in `plans/work/items/`, one file per item: take the ready one with the lowest
`order` that no open pull request claims, claim it with a draft pull request, and tick it in the pull request that does
the work ([`plans/work/items/README.md`](plans/work/items/README.md)). Each item names its paths, done-when, what it
waits on and the design sections to read. Where the project stands: `plans/roadmap.md`. Start prompt:
`plans/work/prompts/item.md`. Design sessions start from `HANDOVER.md`.

The gateway (`~/git/llmgateway`, github.com/thekim1/fors) is the reference implementation. When a design says
**copy**, take the gateway file unchanged. When it says **adapt**, change only what the design lists. Keep the
gateway's conventions for names, config keys, claims, key format and security events.

## Working on an item

- **Roles by activity.** A *design session* changes `plans/`, writes items and settles design deviations. An
  *implementer* takes an item. A *reviewer* is any fresh-context session that did not write the change, on either
  machine, or a subagent the author starts with a fresh context and a brief of its own: the diff, the item and the
  design sections it implements, and what to look for, never the author's conclusions. The author checks each finding
  in the files before acting on it. The approval on `main` stays with the other account or the user.
- **Where items come from.** A request for work, from the user, another session or an implementer, is a GitHub issue.
  A design session takes it on a `design/<slug>` branch: a proposal in `plans/proposals/` when there is something to
  choose (open questions to the user as four alternatives with one recommendation), the answers recorded (a Decisions
  entry or the proposal's *Decided*), then the item files, vertical and new IDs from `K-1`
  ([`plans/work/items/README.md`](plans/work/items/README.md)). The issue gets a comment naming the items. Implementers
  never write `plans/**` to get work queued: they open the issue.
- **Claim first, then look for overlap.** Open the item's draft pull request before any code (an empty first commit
  `git commit --allow-empty -m "Claim <id>: <slug>"`). Then run `python3 -I scripts/inflight.py <the paths it names>`
  (or `--branch` once you have changes): it lists the open pull requests that change the same files. Where one does,
  say on it what you are about to change, build on its branch or wait for it, rather than meet it in a conflict.
- **Branches by kind:** `work/<id>-<slug>` for an item (a part of a big item `work/<id>-<slug>-p<n>-<part>`),
  `design/<slug>` for plans, `fix/<issue>-<slug>` (or `fix/<slug>` for a small change with no item and no issue),
  `release/<version>`; `dependabot/…` stays. Any other prefix fails the guard's check. Open `a/…`, `b/…` and
  `main-session/…` branches finish under their names.
- **Design documents are read-only for implementers:** `plans/**` and `platforms/**`, except the item being ticked and
  its results. If the code has to differ from the design, take the smallest sound option and list it under "Design
  deviations" in the PR; a design session settles it in the design.
- **Protected paths** change only on `design/…` branches: the root build files, `AGENTS.md`, `CLAUDE.md` and the other
  root `*.md`, `.claude/**`, `.agents/**`, `.github/pull_request_template.md`, `.github/stream-ownership.txt` and
  `scripts/check-ownership.py`, `LICENSE`; `release/…` may also write what a release folds and archives. The guard job checks every pull request against the list in `.github/stream-ownership.txt`
  (`scripts/check-ownership.py`, the base's copies of both), so a change there is checked by the rules it started from.
- **Shared files** (`Kalla.slnx`, `Directory.Packages.props`, `.gitignore`) are append-only. Add your lines in a small
  PR of their own, and leave the ordering and formatting of existing lines as they are. The registries every feature
  adds to are kept sorted instead (`python3 -I scripts/check-sorted.py --fix`; the guard job checks them).
- **Release notes.** Don't edit `CHANGELOG.md` or the upgrade guide's *Unreleased*: add `changes/<branch>.md` (and
  `changes/<branch>.upgrade.md` when an operator has something to do) in the same PR, one per item
  ([`changes/`](changes/README.md)).
- **Tests.** Run locally the test projects your change touches, and say which in the PR:
  `scripts/ci/verify-local.sh` (`--base origin/<primary>` for a part) picks them from the project graph, runs them with
  the guard job's checks and the admin UI's lint, typecheck and Vitest, and prints the line for the PR. CI runs the full
  backend suite; the image tests and the evaluation smoke run when their paths change or before a release. **CI never runs
  the browser tests** (Decisions "E2E runs locally"): before you push a change to the admin UI, its API or `tests/e2e`,
  run them locally (`scripts/Start-E2E.ps1`, then the projects in `tests/e2e/README.md`) and say in the PR which ran and
  passed. Don't dispatch workflows by hand unless an item's done-when asks for it, or for a big item's one mid-way
  full run (below). **The .NET test classes a pull request adds or changes pass 10 runs each before it is marked
  ready** (`scripts/ci/verify-local.sh --repeat 10 --class <full class name>`; `--beside <project> --jobs 2` adds load
  beside them when the item asks for it; `docs/develop/local-development.md`), named in its body. A flaky failure, one
  in a test the pull request did not touch that passes when run again, is re-run by hand
  (`gh run rerun <run> --failed`) and the run added to the test's issue (a new `area:ci` issue when there is none); no
  CI retry.
- **Results.** Record each check from `plans/to-verify.md` as a file of its own in `plans/work/results/`, named
  `<item-id>-<row>-<slug>.md` (`a-46-159-…`, `k-1-142-…`), or `row-<row>-<slug>.md` for a check tied to no item:
  row number, result, evidence (command, output, link), date
  ([`plans/work/results/README.md`](plans/work/results/README.md)).
- **Roadmap and diagrams stay current** (user, 2026-12-04). `plans/roadmap.md` is the plan ahead,
  `plans/roadmap.html` its picture (the stages and every file in `plans/work/items/`, in its `DATA` object), and
  `plans/architecture.md` the Mermaid views of the platform as built. A design session that adds or changes items or
  roadmap steps updates `roadmap.md` and `roadmap.html` in the same pull request, and brings `roadmap.html`'s items up
  to date with the ticks merged since; one that changes a service, network, profile or request path updates
  `architecture.md`. `plans/**` stays read-only for implementers: one whose change adds or changes a container,
  network, profile, role or flow opens an issue for the diagram (`area:deploy`) and names it
  under *Hand-offs*. The main session's release preparation, a design-session task, brings `roadmap.html` to the
  release and checks `architecture.md` against `deploy/compose.rag.yaml` and those issues before the tag.
- **PRs.** One PR per item or smaller, on its `work/<id>-<slug>` branch, rebased on `main`, `verify.yml` green, reviewed
  as above, one approving review (`main` is protected), squash-merged. The PR body follows the template and shows the
  done-when evidence.
- **Big items.** When an item needs three or more parts, or two agents, it becomes a primary pull request with parts
  ([`plans/proposals/big-item-prs.md`](plans/proposals/big-item-prs.md)): `work/<id>-<slug>` as a **draft** PR to
  `main` (an empty first commit `Claim <id>: <slug>` lets it open), each part's PR (`work/<id>-<slug>-p<n>-<part>`)
  targeting it. A part runs only the guard job in CI: run its test projects locally and name them in its body; it is
  squash-merged without an approval, and reviewed while open only when it touches security, a schema or a contract.
  The final PR is reviewed once, on the primary to `main`, part by part (each part's squash commit, a fresh-context
  reviewer each). One `changes/` file per item, named after the primary's branch; the last part ticks the item. A part
  that needs another part waits until that one is merged into the primary. Merge `main` into the primary daily (no
  rebase). Before marking it ready: the touched test projects and, for UI changes, the browser tests on its tip, with
  every part listed in its body. Three days at most. CI: the heavy jobs run only on a pull request to `main` that is
  not a draft; a draft, and a part, run only the guard job, and their skipped jobs show green without verifying
  anything. A risky primary may have **one mid-way full run** while still a draft:
  `gh workflow run verify.yml --ref <primary branch> -f base=main` (only the jobs its changes since `main` need).
  Never retarget a part to `main` without a new push or a close and reopen: its skipped checks stay green on its head.
- **Labels.** Issues carry an area label: `area:worker`, `area:admin`, `area:deploy`, `area:ci` or `area:docs`. It
  says what the issue is about, not who must take it.

## Conventions the code won't tell you

- **Settings rule:** deployment knobs are `Section:Key` (configuration, environment). Run-time values are
  `Settings.<Section>.<Key>` (database, changed in the admin UI).
- **Deployment variables across releases** (Decisions "Deployment values across releases"): a new one has a default,
  is generated by the bootstrap, or is a setting; one that is required without a default needs the user's approval. A
  variable you stop reading goes on the retired list in `deploy/portainer/bootstrap.sh` (and its name into
  `KALLA_RETIRED_SET` in `deploy/compose.rag.yaml`) in the same change, and into the upgrade guide.
- **7-day package rule:** pin exact versions released at least 7 days ago (NuGet, npm, PyPI). Pin images by digest.
  **Suspended during development** (user, 2026-10-31): until the first production deployment, newer releases may be
  pinned; exact versions and digests are still required, and the rule applies again before go-live.
  Match the gateway's pin when it has one.
- **No backward compatibility before production** (user, 2026-11-01): until the user says explicitly that the platform
  runs in production, any change is allowed. Schemas, migrations, contracts, job payloads, APIs and configuration keys
  may change in one step: no expand/contract steps, no fallbacks for old rows or payloads, no compatibility shims
  (existing ones may go). Rebuild or re-crawl development data instead. The gateway's real API still binds, and the PR
  still lists the change and its hand-offs.
- **Upgrade paths for deployments** (user, 2026-11-16; Decisions "One deployment bootstrap"): a deploy change may
  break an existing deployment, but it comes with an upgrade path wherever one is feasible: a step in
  `docs/upgrade-guide.md` or a migration in the bootstrap. *Install again* is the answer only when no reasonable path
  exists, and the release says so. The Portainer stack's service, volume and variable names stay.
- **Verify before relying:** check a library, API or site claim against the real source. Download packages into a
  scratch directory and read them there without executing them.
- **Operator pages without project vocabulary** (M-22 S8; user, 2026-11-20): whoever edits a page under `docs/`
  that an operator reads takes the phase names, item IDs and issue numbers out of what they touch.
- **Language:** code, comments, docs and commits are in English. Admin UI text is English and lives only in
  `labels.ts` and `messages.ts`, so a Swedish translation can be added later (Decisions, "Admin UI in English").
- **Every model call goes through the gateway** with an explicit residency ceiling. Locally and in tests that means
  `Kalla.FakeGateway`.

Build, test and run commands are in `README.md`; operating the platform is in `docs/`.
