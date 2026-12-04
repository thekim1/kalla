- 2026-12-04, user (main session, the question tool): **Work is divided by item** replaces "Two streams" (#1357,
  `proposals/items-instead-of-streams.md`, `proposals/big-item-prs.md`). (1) Items instead of streams: one queue of
  vertical items, one file each in `work/items/`, the draft pull request as the claim, branch prefixes by kind
  (`work/`, `design/`, `fix/`, `release/`), protected paths in place of the stream map. (2) IDs: `A-`, `B-` and `M-`
  stay for existing items; new items start at `K-1`, created only on `design/…` branches. (3) Review: code review by
  any fresh-context session that did not write the change, or by a subagent the author starts with a fresh context and
  a brief of its own; the approval on `main` stays with the other account or the user. (4) Results are named by item,
  `<item-id>-<row>-<slug>.md`, or `row-<row>-<slug>.md` for a check tied to no item. (5) A big item is reviewed once,
  on the primary to `main`, per part commit (parts touching security, a schema or a contract also while open).
