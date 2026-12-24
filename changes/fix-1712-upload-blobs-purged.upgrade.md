- **Files that were deleted or replaced before the upgrade are removed** (#1712). Within a week of the upgrade the
  nightly maintenance lists the files of each upload source once and marks those that nothing uses; they are removed from the
  store after *Deleted files kept (days)* (35 unless changed). A file deleted in the last 14 days can still be restored.
  Nothing needs to be done, and the store gets smaller five to six weeks after the upgrade. The upload copy of the
  backup is not changed: files that are gone from the store stay there until you prune it (*Upload copy* in the
  backup guide).
