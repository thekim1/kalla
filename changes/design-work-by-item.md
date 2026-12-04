- **Plans: work divided by item** (#1357): the two stream queues become one queue, `plans/work/items/`, one file per
  item with a header a script can read (status, order, waits on, area, wave); the draft pull request is the claim, and
  branches are named by kind (`work/<id>-<slug>`, `design/<slug>`, `fix/…`, `release/<version>`). `AGENTS.md`,
  `CLAUDE.md`, the start prompt (`plans/work/prompts/item.md`), the pull-request template and Decisions "Work is
  divided by item" follow; results are named by item, which `scripts/plan-entries.py` accepts beside the older names.
  The ownership check still reads the old stream map until a code pull request changes it.
