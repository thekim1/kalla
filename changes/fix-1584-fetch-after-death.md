- **A URL whose fetch failed for good is not fetched again** (#1584): a fetch job enqueued just as the URL's earlier job
  died (a run's fetch phase that read the URL as not failed a moment before) no longer fetches it with five fresh
  attempts. Each URL fetch now checks, as it starts, whether the URL's fetch failed for good, and if so gives its claims
  up with `fetch.abandoned` as the frontier releaser would.
