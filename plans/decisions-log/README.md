# Decisions not folded yet

A decision is recorded by changing or adding its entry in [`../decisions.md`](../decisions.md) and adding its dated
line here, one file per decision, so that two pull requests that each record one never write the same lines. At each
release `scripts/plan-entries.py fold` appends the lines to *Later decisions* in
[`../archive/decisions-log.md`](../archive/decisions-log.md), in file-name order, and deletes the files.

- **Name:** `<YYYY-MM-DD>-<slug>.md`, the date of the decision and a few words of it.
- **Content:** the line as it will stand in the log, a bullet that starts with the same date and who decided:
  `- 2026-12-03, user (main session, one question with four alternatives): ...`. No headings.
- **Read them:** `python3 -I scripts/plan-entries.py decisions`; `check` runs in `verify.yml`'s guard job.
