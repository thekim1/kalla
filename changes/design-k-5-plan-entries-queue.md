- **`scripts/plan-entries.py queue`** (K-5): the ready work items by order, each with the open pull request that claims
  it, and the next free one (`--all`: every item). `plan-entries.py check`, run by the guard job, also checks each
  item's header: the fields, a known status and area, a unique id and order, and `waits-on` IDs that exist.
