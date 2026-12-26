- **The text of a deleted website that isn't open to everyone goes when the website goes** (#1724): the parsed copy of a
  page could stay in the store, encrypted and read by nothing, as long as another source had a page that differed from it
  only in what the source's settings leave out. It is removed with the page's document now, after the blob purge delay
  (35 days).
