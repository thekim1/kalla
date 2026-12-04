# Results of the to-verify checks

Checks from [`../../to-verify.md`](../../to-verify.md), one file per result, so that two pull requests that each record
one never write the same lines. The main session folds them into the register at each sync point, and
`scripts/plan-entries.py fold` moves them to `plans/archive/work/` at each release.

- **Name:** `<item-id>-<row>-<slug>.md`: the item that did the check, its ID in lower case (`a-46`, `b-101`, `a-l1`,
  `m-4`, `k-1`; the item's pull request may write `<id>-…` here), the row as the table's *Row* cell names it (`159`),
  and a few words of the result: `a-46-159-thresholds-met.md`. A check that belongs to no item is
  `row-<row>-<slug>.md`. A second result for the same row gets other words. The files named by the stream (`a-…`,
  `b-…`, `main-…`, from before items) stay valid until the next release folds them.
- **Content:** the table's two header lines, then the result's one row:

  ```
  | Row | Result | Evidence (command, output, PR) | Date |
  |---|---|---|---|
  | 49 | **Confirmed.** ... | ... | 2026-12-03 |
  ```

- **Read them together:** `python3 -I scripts/plan-entries.py results` (or `results k`) prints one table per group,
  the file name's first part (`a`, `b`, `main`, `m`, `k`, `row`).
  `python3 -I scripts/plan-entries.py check` runs in `verify.yml`'s guard job.
