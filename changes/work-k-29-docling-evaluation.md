- **The parser stays on docling 2.151.1** (#1373): every newer docling, up to 2.159.0, needs a docling-parse that
  makes the OCR of scanned PDF pages worse (stray punctuation glues words) and marks fewer table cells as headers.
  Dependabot skips docling's minor releases until a docling-parse release gives the old OCR text back; the lock file
  keeps docling-parse at 7.23.0.
