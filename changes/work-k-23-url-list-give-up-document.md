- **A URL list's page whose fetch failed for good is a failed item of its document** (#1482): the item links to the
  page's document and carries its canonical identity, as a crawl's does, and the document's persistent-failure count
  goes up one, as after any other failed fetch.
