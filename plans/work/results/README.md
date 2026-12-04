# Results of the to-verify checks

Checks from [`../../to-verify.md`](../../to-verify.md), one file per result, so that two pull requests that each record
one never write the same lines. The main session folds them into the register at each sync point, and
`scripts/plan-entries.py fold` moves them to `plans/archive/work/` at each release.

- **Name:** `<stream>-<row>-<slug>.md`: the stream that did the check (`a`, `b` or `main`; a stream owns its own files,
  `.github/stream-ownership.txt`), the row as the table's *Row* cell names it (`49`, `item-a-13`), and a few words of
  the result. A second result for the same row gets other words.
- **Content:** the table's two header lines, then the result's one row:

  ```
  | Row | Result | Evidence (command, output, PR) | Date |
  |---|---|---|---|
  | 49 | **Confirmed.** ... | ... | 2026-12-03 |
  ```

- **Read them together:** `python3 -I scripts/plan-entries.py results` (or `results a`) prints one table per stream.
  `python3 -I scripts/plan-entries.py check` runs in `verify.yml`'s guard job.
