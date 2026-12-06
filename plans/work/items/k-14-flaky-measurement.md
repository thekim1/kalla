---
id: K-14
status: done
order: 67
waits-on: [K-13]
area: ci
wave: "Flaky tests (user, 2026-12-06)"
---

# K-14 The flaky-test measurement: 20 repeats of every backend project at `--jobs 2` (to-verify row 195) (#1429)

- **Do:** as [`flaky-tests.md`](../../proposals/flaky-tests.md) *Decided* says: 20 repeats of every backend test project with `verify-local.sh --all --repeat 20
  --jobs 2 --out <dir>` (K-13), in batches if need be. **Time:** #1416's body lists test counts, not times; the only
  timing in the repository is `backend-tests.sh`'s header (the backend job 7 min 40 s with every project at once,
  2026-11-15), and a review estimated 5–7 h for 20 repeats at `--jobs 2`. Time one repeat first, and record it. Then:
  - the result in `plans/work/results/k-14-195-<words>.md`: the header `| Row | Result | Evidence (command, output, PR)
    | Date |`, its separator line and one row: `195`; the result (tests that failed at least once, with
    `<failures>/20`, or none); the evidence (the command, the commit, the machine, `--jobs 2`, wall time per repeat
    and in all, the summary line); the date;
  - a comment on each of the twelve issues (#1200, #1201, #1226, #1273, #1288, #1297, #1323, #1340, #1398, #1399, #1409,
    #1417) with what the repeats showed for its test (#1409 is not measured here: the proposal says why);
  - for #1200, #1201 and #1340, whose cause is not placed: when one fails, its failure and full output go into its
    issue, with a request for a design session to write the item; placing the cause (e.g. logging #1200's robots
    fetch) is that item's work, not this one's;
  - a test that fails with no issue gets one (`area:ci`), named in the pull request.
- **Paths:** `plans/work/results/k-14-*.md`, and the item file.
- **Done when:** the result file is there (`plan-entries.py check` passes) and names every test that failed at least
  once in 20 repeats of every backend project at `--jobs 2`, or says none did; the twelve issues have their comments.
  Closes no issue by itself.
- **Waits on:** K-13.
- **Read:** [`flaky-tests.md`](../../proposals/flaky-tests.md); `plans/work/results/README.md`; `plans/to-verify.md` row 195; `HANDOVER.md` (memory on this machine).
