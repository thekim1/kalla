---
id: K-3
status: done
order: 20
waits-on: []
area: ci
wave: "Work by item: the rest of the adoption (user, 2026-12-04; #1357, #1371)"
---

# K-3 CI for big items: heavy jobs only on a non-draft PR to main, the guard on drafts (big-item-prs C1, C2, C4, C5, C8) (#1395)

- **Do:** the workflow changes of [`big-item-prs.md`](../../proposals/big-item-prs.md), *CI changes*: **C1** in
  `verify.yml`'s filter step, a draft or a pull request whose base is not `main` emits `false` for every output;
  **C2** the guard job (`changes, ownership, doc-refs`) runs on drafts too (`verify.yml:45` only; `pages.yml` and
  `parser.yml` keep their draft condition); **C4** `branches: [main]` under `pull_request` in `pages.yml`,
  `entra.yml` and `parser.yml`; **C5** `workflow_dispatch` gets an optional input `base` (empty: everything as now;
  `main`: the path filter on `origin/main...HEAD`); **C8** the header comment of `verify.yml` corrected (the repository
  is public and the ruleset requires six checks). Not C3 (dropped). Then `AGENTS.md`'s *Big items* loses "Not yet in
  force", the exception to "don't dispatch workflows by hand" for C5's one mid-way run goes in, and Decisions "CI on the
  self-hosted runner" reads "run on every non-draft PR to `main`; a PR to another branch, and a draft, runs only the
  guard job" (with `README.md` and `repo-and-deployment.md` §8).
- **Branch:** `work/k-3-ci-big-items` for the workflows; the `AGENTS.md`, Decisions and design lines on a
  `design/…` branch after it (protected paths), or one `design/k-3-…` branch for both.
- **Paths:** `.github/workflows/verify.yml`, `pages.yml`, `entra.yml`, `parser.yml`; `AGENTS.md`;
  `plans/decisions.md`; `README.md`; `plans/platform/repo-and-deployment.md` §8.
- **Done when:** on real pull requests (the pilot of `big-item-prs.md` *Adoption* 4, or scratch branches closed
  afterwards): a draft to `main` runs only the guard job; a part targeting a primary runs only the guard job and its
  skipped jobs report success; the primary marked ready runs every job its diff needs; a dispatch with `base=main` on an
  admin-UI-only branch runs `admin-ui` and not `images`; `pages.yml` and `parser.yml` don't run on a part.
  `actionlint -shellcheck= -pyflakes=` clean. The runs' links in the pull request.
- **Waits on:** nothing. Its pilot is the first big item (K-1 is one).
- **Read:** `big-item-prs.md` *CI changes* and *Pitfalls*; the handbook's *CI and releases*.
