## Item

The item's ID and file (`plans/work/items/<id>-<slug>.md`), or the issue this fixes.

## Done when

The item's done-when criterion and the evidence it is met (test names, command output, screenshots, links).

## Design deviations

Where the code differs from the design, and why. "None" if none.

## Handbook

The files of `handbook/` changed here, or "no user-visible change". After a change to a generated source (a label, a
message, an error code, a setting, a metric, a `docs/` page): `python3 -I scripts/handbook/generate.py` was run.

## To-verify results

Rows of `plans/to-verify.md` checked here (also recorded in `plans/work/results/<id>-<row>-<slug>.md`). "None" if
none.

## Hand-offs

What other items can now use, or the issue this unblocks. "None" if none.
