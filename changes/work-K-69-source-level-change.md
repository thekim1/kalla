- **A source's new information class reaches the documents it has** (#1708): when the class of a website, an address
  list or a source with files is raised or lowered, all its documents are fetched or processed again and stored with
  the new class, within a minute and without anybody asking for it. Until now they kept the class they were first
  fetched with, so new text of a source raised from `public` to `internal` was still stored as `public`, without
  encryption. Answers use a document's old copy until the new one is ready, and what was stored with the old class is
  then removed. The *Edit source* drawer says what it takes before it is saved, and the source's page how many
  documents are left with the old class. Files that were refused or quarantined are stored with the new class too,
  without a new virus scan of a file whose scan is done, and a file that fails on the way to the new class is tried
  again once a night. The admin API asks for the impact token for such a change, as for a change of the addresses.
- **A website fetched as `public` can be marked as not open to everyone** (#1708) without deleting it first: raise its
  information class, and mark it when no page is left with the old one.
- **Text in the store that nothing uses any more is removed** (#1708): the processed copies of a page's earlier
  versions and of deleted documents, which stayed until now, go with the nightly maintenance and the delay for deleted
  content.
- **An uploaded file is removed only when an administrator deletes it** (#1708). Until now a file that could not be read
  or scanned in four runs in a row was removed as a page that no longer answers is, if it was more than 14 days old.
