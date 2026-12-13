- **Crawling: a page whose fetch failed for good is given up, not fetched again** (A-51): when a page's fetch job ended
  failed or was given up by the job reaper, the run's fetch phase could queue it again as an ordinary fetch before the
  frontier releaser gave it up, so the page was fetched again (and a page that kept killing its job could cycle) instead
  of ending as failed with its document kept. The fetch phase now leaves such a page to the releaser.
