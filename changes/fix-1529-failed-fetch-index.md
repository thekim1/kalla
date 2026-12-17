- **The crawl's lookup of a URL's failed fetch reads an index** (#1529): `IX_Jobs_DedupKey_Failed` holds the fetch jobs
  that ended failed or dead by their key, so the frontier releaser's orphan pass and a run's fetch phase no longer read
  the whole `Jobs` table once per orphan or released claim. A migration adds the index.
