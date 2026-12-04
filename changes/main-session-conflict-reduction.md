- **Fewer merge conflicts: sorted registries.** The admin error codes (`AdminErrorCodes.cs`, `error-codes.json`), their
  texts and the worker's failure texts in `messages.ts`, the groups of `labels.ts` (but those that list an enumeration
  in its order) and kalla-admin's lists of route groups and services are kept sorted by key, so two pull requests that
  each add an entry no longer both write at the end. `scripts/check-sorted.py` checks it in `verify.yml`'s guard job,
  and `--fix` sorts. The handbook's error-code and failure-reason references follow the new order.
- **The handbook's manifest is no longer committed:** `scripts/handbook/generate.py` writes `manifest.json` only into a
  bundle (`--bundle`: the release, the AppHost) and builds it in memory for `--check` and `check.py`. A change to a page
  file or a `docs/` page needs no regeneration any more.
- **kalla-admin's registrations moved out of `Program.cs`:** the `/api` route groups are mapped in `AdminEndpoints.cs`
  and the services registered in `AdminServices.cs` (one method per feature; the hosted services in the order they
  start). Program.cs keeps the host, the database, authentication and the pipeline. No behaviour changes.
- **Results and decision lines are one file each:** to-verify results go in `plans/work/results/`
  (`<stream>-<row>-<slug>.md`) and new dated decision lines in `plans/decisions-log/`; `scripts/plan-entries.py`
  prints them together, checks them in the guard job and folds them into `plans/archive/` at a release.
- **`scripts/inflight.py`** lists the open pull requests that change the same files as a branch or a list of paths
  (read-only; `--warn` prints notices for CI and always exits 0). Run it when starting an item.
