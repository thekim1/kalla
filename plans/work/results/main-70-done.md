| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 70 | **Done.** RTF and DOC with `INCLUDETEXT`, and an XLS with an external reference and a DDE link, each pointing at a planted file and at `/etc/passwd`, convert without either text in the output; a control (a Writer section, updates switched on) shows the planted text. Not covered: OLE links and `INCLUDEPICTURE` | `test_no_linked_local_file_reaches_the_output[rtf, doc, xls]`, `test_a_planted_file_reaches_the_output_only_when_links_update`; #791 | 2026-11-16 |
