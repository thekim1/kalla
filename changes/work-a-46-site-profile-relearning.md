- **Site profiles re-learn after a redesign** (A-46): when a crawl's run shows a quality drop on a host (more pages
  whose profile root matched nothing, a higher boilerplate share, or a large change in text per page, against the
  host's parses before the run), the run report says so and the host's profile is learned again, at most weekly. A
  re-learned version that keeps every page's main text, leaves no page empty and doesn't raise the boilerplate share
  is applied at once; any other is stored as a proposal with its check, for a platform admin to approve or reject
  (the worker commands `approve-site-profile` and `reject-site-profile`; the admin screens follow).
- Every parse now writes its quality observation (`content."ParseObservations"`, kept 180 days), which the trigger
  reads.
