- **A restored Portainer stack fetches every source again** (#1668): when the backup held a sync job of a source, or
  the worker had queued one, `restore-stack.sh` skipped its forced sync without saying so, and an unchanged page could
  stay without its stored original. A waiting sync is made the forced one now; a run that had begun ends first, and the
  script says so.
