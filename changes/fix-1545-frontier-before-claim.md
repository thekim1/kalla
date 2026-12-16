- **A crawl's commit no longer deadlocks with a redirect or an admission of the same URL** (#1545): every transaction
  that writes a URL's claim and its shared frontier row locks the frontier row first, as admission and a redirect
  target's record already did. A page's commit and a redirect to that page recorded at the same moment could each hold
  the row the other waited for, and Postgres aborted one of them (a retried job or a failed admission, and an error
  line).
