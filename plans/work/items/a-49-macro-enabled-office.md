---
id: A-49
status: done
order: 120
waits-on: [A-44]
area: parser
wave: "P2 wave 3: ingestion breadth"
---

# A-49 Macro-enabled Office files read as text (parser §3.1; Z1 decided 2026-11-29) (#1406)

- **Do:** `.docm`, `.xlsm` and `.pptm`, uploaded and crawled, go the way of `.docx`, `.xlsx` and `.pptx`: the parser
  writes a **macro-free copy** into the job directory (the package without `vbaProject.bin`, `vbaData.xml`, their
  signature parts and the relationships that name them, the main part's content type set to the plain format's), under
  the OOXML zip limits of §11, and converts the copy; nothing reads, decompiles or runs the removed parts. The result
  keeps `input.format` `docm`/`xlsm`/`pptm` with the warning `macros_removed`; the stored original is the file as
  received, ClamAV-scanned. `upload.macro_enabled` and the parser's `macro_enabled` reason go. **Archives stay
  refused** (`upload.archive`, `unsupported_format` `archive`), for uploads and crawls; nothing changes for them. The
  knowledge API never serves the original (no `download_url`, `content` 404 `content_not_served`): B-103.
- **Paths:** `src/parser/**`, `contracts/parser/**`, `src/Kalla.Worker*/**`, `tests/**` (a's), `tests/fixtures/**`.
- **Done when:** an uploaded and a crawled fixture of each of the three formats is indexed with the plain format's
  text and its macro-enabled media type; the malicious corpus's `.docm` is converted with a test that the VBA part's
  bytes are in no output and the part was never opened (parser §15.3); a zip upload still ends `unsupported`
  `upload.archive`; to-verify #188 recorded.
- **Waits on:** A-44.
- **Read:** parser §3, §3.1, §11, §15.3; connectors §9.2, §11; knowledge §3.5; to-verify #188.
