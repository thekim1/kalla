---
id: K-5
status: done
order: 40
waits-on: []
area: ci
wave: "Work by item: the rest of the adoption (user, 2026-12-04; #1357, #1371)"
---

# K-5 `scripts/plan-entries.py queue`: the next items, and who has claimed what (#1400)

- **Do:** a subcommand that reads the item files' front matter and prints the items with `status: ready` by `order`,
  each with whether an open pull request claims it (a `work/<id>-…` or `design/<id>-…` branch, or the ID at the start
  of a pull request's title), using `gh` as `scripts/inflight.py` does when it is there and saying so when it isn't;
  `--all` lists every status. `check` also validates the front matter (the fields, a known `status` and `area`, a
  unique `id` and `order`, `waits-on` IDs that exist here or in `plans/archive/work/`). Then `items/README.md`'s
  one-liner becomes `python3 -I scripts/plan-entries.py queue`.
- **Branch:** `design/k-5-plan-entries-queue` (`plans/work/items/README.md` is a protected path, K-2).
- **Paths:** `scripts/plan-entries.py`, `plans/work/items/README.md` (its own item file and README line only).
- **Done when:** `queue` on `main` lists the ready items in order with their claims (shown with a draft open);
  `check` refuses a file with a missing field, an unknown status and a duplicate `order` (scratch copies).
- **Waits on:** nothing.
- **Read:** `items-instead-of-streams.md` point 2; `plans/work/items/README.md`; `scripts/inflight.py`.
