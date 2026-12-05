- **Macro-enabled Office files are read as text**: `.docm`, `.xlsm` and `.pptm`, uploaded and crawled, are indexed
  like `.docx`, `.xlsx` and `.pptx`. The parser converts a copy without the macros (the VBA project, its signatures
  and Excel 4.0 macro sheets, found by name, relationship and content type) and never opens them. The result carries
  the warning `macros_removed`, and the original file is never offered for download. A plain `.docx`, `.xlsx` or `.pptx`
  that carries macro code is handled the same way. The upload dialog and the admin API take the three types; archives
  are still refused. The failure reason `upload.macro_enabled` is gone.
