- **A deleted or replaced uploaded file is removed from the store** (#1712). Until now only deleting the whole source
  removed its files: a file that was deleted on its own, and the earlier version of a replaced one, stayed in the store
  for good. Now a deleted file can be restored for 14 days as before, and the stored file is removed after the delay for
  deleted content, about seven weeks after the delete. The earlier version of a replaced file is kept while it still
  answers and for 14 days more, and goes after the same delay. Refused and infected files, a file uploaded twice and the
  copies made by a change of the information class go too, and so do the lists of the uploads of a deleted source.
- **A deleted file can always be restored within its 14 days** (#1712), also when *Deleted files
  kept (days)* is shorter, and an earlier version that is uploaded again is not lost if the nightly clean-up runs at the
  same moment.
- **The handbook says when a removed or replaced file is gone for good** (#1712), on the page about a knowledge base's
  content.
