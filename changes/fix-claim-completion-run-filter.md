- **A crawl claim's completion ends only the claim of its own run**: when the frontier releaser gave up a URL of a run
  that ended in between, and the source's next run had admitted the URL again, the give-up marked the new run's claim
  done, and that run never fetched the page. The store now completes a claim only for the run that holds it, as the
  engine's commit already did.
