- **A URL list's pages are fetched in full after a restore** (#1610): the sync that a Portainer stack's restore queues
  for a source of listed addresses no longer asks the site whether a page changed, as a crawl's already did not. A "not
  modified" answer pointed at a stored page that the backup does not hold, so the page could not be processed again when
  it needed to be.
