- **A document's details show how well it was read** (#1651): the panel a document's name opens on a knowledge base's
  *Documents* tab has a *Parse quality* section with the latest reading (method and share of the pages, rule, score,
  OCR confidence, tables, empty pages) and up to four earlier ones, and `GET /api/documents/{id}` returns them as
  `parseObservations`. Each reading now records the applied parse rule, the parser's build, the number of tables, and
  the full file type and method, which were cut to 30 characters; processing one web page or text file again records a
  reading too. Readings from before the update stay as they were until the retention removes them.
