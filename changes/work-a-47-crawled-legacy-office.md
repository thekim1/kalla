- **Websites and URL lists take legacy Office and RTF files** (A-47): `.doc`, `.xls`, `.ppt` and `.rtf` found by a crawl
  or listed in a URL list are fetched and converted by the parser as uploads of those types are, with the same limits
  and failure reasons, instead of ending as "This file format is not supported yet." (`http.format_deferred`).
