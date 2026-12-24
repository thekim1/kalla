- **Sources whose information class was changed earlier are fetched again** (#1708), once, within a minute of the
  worker's start (a website with a night window at night, a paused source when it is resumed). It takes about as long
  as the source's first fetch and uses the embedding model as much. Nothing is fetched for a source whose documents
  have its class. The nightly maintenance removes the processed copies of old page versions and deleted documents that
  were left in the store, so its first run can take longer; the files go after the usual delay for deleted content (35
  days unless changed).
- **The database migration rebuilds three indexes** on the documents, the chunk sets and the output cache, and adds
  three. It takes some seconds: about three with half a million documents, a million chunk sets and 2.5 million cached
  outputs. Questions are answered meanwhile; what the worker stores waits.
