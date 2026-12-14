- **The parser stays on docling 2.151.1** (#1373): every newer docling, up to 2.159.0, needs a docling-parse that
  makes the OCR of scanned PDF pages worse (stray punctuation glues words) and stops marking a table's first column as
  row headers. Dependabot skips docling's and docling-parse's minor releases until docling-parse gives the old OCR text
  back.
