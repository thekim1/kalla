- **Macro-enabled Office files are read as text**: `.docm`, `.xlsm` and `.pptm`, uploaded and crawled, are indexed
  like `.docx`, `.xlsx` and `.pptx`. The parser converts a copy without the macros (the VBA project, its signatures
  and Excel 4.0 macro sheets), never opening them; the result carries the warning `macros_removed`, and the original
  file is never offered for download. A plain `.docx`, `.xlsx` or `.pptx` that carries a VBA project is handled the
  same way. Archives are still refused. The failure reason `upload.macro_enabled` is no longer given.
