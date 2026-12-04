- **The guard checks protected paths on every branch** (K-2, #1388): `.github/stream-ownership.txt` is now the
  protected-paths list, and `scripts/check-ownership.py` checks each pull request by its branch's kind (`work/`,
  `design/`, `fix/`, `release/`, `dependabot/`; any other prefix fails, `a/`, `b/` and `main-session/` until the
  branches open at the switch are merged). Design documents and the root files change only on `design/…`, a
  `work/<id>-…` branch may tick its own item and results, and `release/…` may write what a release folds. The guard
  runs the base's copies of the script and the map. The release's pinning pull request opens on
  `release/<version>-pin-portainer`.
