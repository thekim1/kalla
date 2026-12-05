---
id: K-6
status: done
order: 50
waits-on: []
area: ci
wave: "Work by item: the rest of the adoption (user, 2026-12-04; #1357, #1371)"
---

# K-6 Area labels instead of `stream-a` and `stream-b` (items-instead-of-streams Adoption step 3) (#1401)

- **Do:** create `area:worker`, `area:admin`, `area:deploy`, `area:ci` (and `area:docs` if issues need it) on
  GitHub; relabel the open issues that carry `stream-a` or `stream-b` by what they are about (`gh issue edit
  --add-label … --remove-label …`), then delete the two old labels. Every place that names them follows on a
  `design/…` branch: `AGENTS.md` *Labels*, `plans/work/nvda-pass.md`, the handbook's *How we work*, issue templates if
  any, and any workflow or script that filters on them (grep).
- **Paths:** GitHub labels; `AGENTS.md`, `plans/work/nvda-pass.md`, `plans/work/main-handbook.md`, `.github/` (grep).
- **Done when:** `gh label list` has the area labels and neither stream label; `gh issue list --label stream-a` and
  `--label stream-b` fail or are empty; no file outside `plans/archive/`, `CHANGELOG.md` and dated history names them.
  Say on #1371 that it is done.
- **Waits on:** nothing; tell the other machine on #1371 a day before.
- **Read:** `items-instead-of-streams.md` point 7, *Adoption* 3.
