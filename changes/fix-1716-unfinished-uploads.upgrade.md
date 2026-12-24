- **What unfinished uploads and unused attachments left in the store before the upgrade is removed** (#1716).
  Unfinished uploads go in the second night after the upgrade. Pages and attachments that nothing uses are marked
  within a week, when the nightly maintenance lists the stored files of each information class once, and are removed
  after *Deleted files kept (days)* (35 unless changed). Nothing needs to be done.
- **The database migration adds an index** on the chunk sets (#1716). It takes a few seconds with a million of them;
  questions are answered meanwhile, and what the worker stores waits.
