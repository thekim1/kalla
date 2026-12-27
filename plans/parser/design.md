# Parser sidecar: detailed design

Details [`../archive/area-plans/parser.md`](../archive/area-plans/parser.md) (archived: history, not binding; this design states every rule, the plan's answered items in §18) within
the limits set by [`../platform/repo-and-deployment.md`](../platform/repo-and-deployment.md) §2.4, §5.3, §6 and §9,
[`../platform/data-model.md`](../platform/data-model.md) §2.2 and §9, and [`../archive/area-plans/ingestion-worker.md`](../archive/area-plans/ingestion-worker.md)
§4–§8. Built in `src/parser/` (P0 and P1a); items still to come are marked with their phase. Removed and deferred
items are listed in §20 and §21. What this document needs from other documents is listed in §17; where it needed the
user, §18.

Docling API details were **checked in review against the source of `docling-slim` 2.145.0** (the `docling` wheel is a
meta package over it), downloaded for inspection only; citations of the form `docling/…:line` refer to that version.
Details still unchecked are marked *to verify* and collected in §19. Other citations `path:line` are in
`~/git/rag-platforms`.

## 1. Summary of decisions

Moved to [`../archive/design-history/parser.md`](../archive/design-history/parser.md) on 2026-11-13 (M-14): history, not binding. A citation of §1 or a section under it resolves there.

## 2. Responsibilities and boundaries

Unchanged from the plan: one document per request, stateless, no fetch, no storage, no chunking, no strategy
decisions. Additions made here:

- The parser **does** compute quality signals (§6) because they need the PDF internals and the OCR output it holds.
- The parser **does** find person names for *Detect personal data* (`/v1/ner`, §7.8): the Swedish NER model needs
  Python; counting, gating and flagging stay in the worker, which calls it only when the name check can change the
  flag, from its processing job.
- The parser **does not** compute heading paths or infer heading levels from numbering ("Kapitel 3", "§ 4"): those
  depend on joining ranges and on parse rules, which live in the worker (worker plan §6, RAGFlow lesson
  `platforms/ragflow.md` §7.4).

## 3. Format routing

| Format (sniffed) | Handled by | Path | Output shape | Rangeable |
|---|---|---|---|---|
| HTML (crawl, URL list, upload) | worker | AngleSharp + site profile (connectors design §5.6, processing design) | blocks | – |
| Plain text, Markdown | worker | charset detection (BOM, UTF-8, Windows-1252 fallback); Markdown headings via Markdig | blocks | – |
| CSV / TSV | worker | delimiter sniffing, header-row detection; one **table block** | table | – |
| PDF, page with clean text layer (per `/v1/inspect`) | parser | **text-layer fast path**: pypdfium2 text extraction, no models (`pipeline: text_layer`, §7.2) | blocks per page | **yes** |
| PDF, other pages | parser | Docling standard PDF pipeline, OCR per §9 | blocks, tables | **yes** |
| DOCX, PPTX, XLSX | parser | Docling declarative backends (no layout model) | blocks / tables | no |
| .odt, .ods, .odp | parser | Docling's OpenDocument backend (native, no LibreOffice) | as OOXML | no |
| JPG, PNG, TIFF | parser | Docling image input, OCR always | blocks | TIFF frames |
| .doc, .xls, .ppt, .rtf (uploads) | parser | LibreOffice converts to DOCX, XLSX or PPTX (§4), then the declarative backend; the result keeps the legacy format | as OOXML | no |
| .docm, .xlsm, .pptm (**P2 wave 3**) | parser | a **macro-free copy** (§3.1), then the declarative backend of the plain format; the result keeps the macro-enabled format | as OOXML | no |
| .eml, .msg (**P2 wave 3**, §5) | parser | Docling's e-mail backend for the body, our splitter for the attachments | blocks, `email`, `attachments[]` | no |
| zip, 7z, rar, tar, gz; executables; unknown | – | refused: `unsupported_format` with a reason. **Archives stay refused** (user, 2026-11-29; Z1 closed): the upload dialog takes many files at once, and a crawled archive is not a page | – | – |

Reasoning:

- **Text, Markdown, CSV stay in .NET**: trivial to parse, no native code, no reason to spend a parser slot. CSV becomes
  one table block with a detected header row, so the worker's chunker treats it exactly like an XLSX sheet.
- **Spreadsheets are tables, not prose.** XLSX sheets come back as table blocks with cell structure (§7.4). The
  worker's chunker should emit **row-group chunks with the header row repeated** (e.g. 20 rows per chunk, each row
  serialised as `Kolumn: värde; …`), never a flattened pipe table split mid-row.
- **No untrusted binary parsing in the worker**: every PDF goes to the parser, also its clean
  pages, so the worker runs no PDF library. The fast path sits next to Docling inside the sandboxed parser and uses
  pypdfium2, which `/v1/inspect` already loads, so it adds no dependency. PDFs are the larger half of umea.se's
  sitemap (≈ 7,960 PDFs against ≈ 6,160 HTML pages; Decisions "Site profiles"), so this path carries much of the load.
- **The parser re-sniffs every input** (magic bytes, OOXML `[Content_Types].xml`, OLE root entries) and trusts its
  own result; the worker's declared media type is only compared and a mismatch is a warning, not an error. An OLE
  input is named by its root entry's CLSID or its streams (legacy Office, `.msg`); an encrypted OOXML package is
  `encrypted`, any other compound file `unsupported_format`.

**Text-layer fast path** (`pipeline: text_layer`): per page, pypdfium2's text page gives the characters in content
order, with pdfium's generated line breaks; lines whose gap is ≤ 0.5 × the page's median body size join into
paragraphs; a line whose size is ≥ 1.25 × that median, ≤ 2 lines and ≤ 150 characters becomes a `heading`
(`level_source: font_size`, level by size rank, at most 3); lines in the top or bottom 8 % of the page that look like
a page number or repeat across the request are furniture (`page_header`/`page_footer`, as Docling labels them); no
table structure (table-dense pages take Docling per §6.1); no OCR, no rendering. A character's size is the height of
its loose box, not `FPDFText_GetFontSize`, which returns the `Tf` operand without the text matrix. The reading order of two-column pages is *to verify* on the fixture
corpus (§15.3); if column order fails, inspect adds a column signal and such pages go to Docling.

The parser checks the clean-page rule (§6.1) again before it takes the fast path. If any page of a `text_layer`
request fails it, the **whole request** goes to Docling with the request's OCR and table options, with warning
`text_layer_rejected` per failing page; the worker still decides per page when it plans ranges (§8.1).

`/v1/info` lists the supported formats (the parser rows of the table above) and the deferred ones, of which there are
none: `format_deferred` stays in the contract but the parser names no format it applies to. Every input the parser
does not convert gets `unsupported_format`, with reason `archive` or `executable` where the sniffer recognises it and
`unknown` otherwise.

### 3.1 Macro-enabled Office files (P2 wave 3)

Decided by the user, 2026-11-29 (#1135, Z1): `.docm`, `.xlsm` and `.pptm` are read as text. A macro-enabled file is an
OOXML package that holds a code part or whose main part's content type is a macro-enabled one, whatever its extension
says; its text is where a `.docx`'s is. A `.dotm`, `.xlam`, `.potm` or `.ppsm` is read as `docm`, `xlsm` or `pptm` by
its main part.

- **The code parts are never opened.** Before any backend sees the file, the parser writes a macro-free copy into the
  job directory: the same package without the code parts and their relationship parts, and with the main part's
  content type set to the plain format's. The code parts are found by name (a VBA project's parts, `vbaProject.bin`,
  `vbaData.xml` and the signature parts, in any folder, and Excel 4.0 macro sheets under `xl/macrosheets/`), by the
  type of a relationship that names them (and any part a code part's own relationships name), and by content type, so
  renaming a part hides nothing. Only `[Content_Types].xml` and the `.rels` parts are read to find them. A package
  with two entries of one name (compared without case) is `corrupt`. The backend converts the copy. Nothing in the
  parser reads, decompiles or runs the removed parts.
- The copy is made with the zip limits the parser already applies to OOXML (entry count, uncompressed size, ratio;
  §11), and a package that fails them is refused as any OOXML file is.
- The result's `input.format` is the macro-enabled format (`docm`, `xlsm`, `pptm`) and it carries the warning
  `macros_removed`. The stored original is the file as received, scanned by ClamAV like every file (connectors §11).
- **The original is not handed out.** A citation of such a document has no `download_url`, and
  `GET /v1/documents/{id}/content` answers 404 `content_not_served` for it (knowledge §3.5, §10.1): the platform never
  serves a file that carries code.
- *To verify* when built (to-verify #188): which parts the three formats' packages hold beyond `vbaProject.bin`
  (ActiveX controls, embedded OLE objects), and that the pinned Docling's backends read the copy as they read the
  plain format. Docling's own extension map lists `docm`, `xlsm` and `pptm` under the plain formats' backends
  (`docling/datamodel/base_models.py`), but the copy is made all the same: the rule is ours, not the backend's.

Known P1 gap: scanned pages pasted as pictures into DOCX/PPTX are not OCR'd (Docling's declarative backends do not
OCR pictures, *to verify*). The parser reports `picture_area_ratio` per page so the quality facts can flag such
documents; an OCR-forced route (DOCX → PDF → OCR) needs LibreOffice and is P2.

## 4. LibreOffice conversion

Uploaded legacy `.doc`/`.xls`/`.ppt` and RTF are converted in the slot by `ume_parser/legacy.py` (Decisions "Legacy
Office and RTF uploads"): `sniff_ole` names the format by the OLE root CLSID, else the main stream's name; RTF by its
signature. LibreOffice from the image (`libreoffice-{writer,calc,impress}-nogui`) runs headless with the import filter
forced, a fresh profile in the job directory, stdout and stderr discarded, in its own process group, killed at min(120
s, 60 % of the deadline) (`timeout`), under `prlimit` with an address space of 3 GiB and a file-size limit equal to the
zip pre-check's uncompressed total (512 MiB; #702: Calc reserves about 1.8 GB before it reads a cell, a 64 MB XLS peaks
at 2.9 GB; LibreOffice 26.8 slightly more, to-verify 71 re-measured). No output, a breach of either limit included,
gives `conversion_failed`. The DOCX, XLSX or PPTX it writes passes the same zip pre-check as an upload (`limit_exceeded`
with the `zip_*` name), then goes through the declarative backend, and the result keeps the sniffed format.
`/v1/inspect` does not open these files. With its defaults, LibreOffice reads no linked local file (linked Writer
sections, RTF `INCLUDETEXT`, Calc external references; tested on 25.2 in #526, and by `tests/test_legacy.py` on 26.8.3
from trixie-security). The image sets no registry key of its own: the defaults are what protects, and
`tests/test_legacy.py` pins them in the built image (macro security 2, High, with no trusted location; link update on
request for Writer and Calc; no update checker in Debian's build) and that a planted file and `/etc/passwd` reach no
output through RTF, DOC or XLS links, with a control where updates are switched on (to-verify 69, 70). **If these keys
are ever set, go by the code and not the schema text:** for Writer's `Office.Writer/Content/Update/Link` the schema
labels 0 "Always" and 2 "Never", while LibreOffice treats 0 as never and 2 as always (`sw/inc/linkenum.hxx`; seen in the
image: 2 updated a linked section); for Calc never is 1. **Before go-live:** keep LibreOffice in the parser or move it
to a separate converter container, decided together with the parser's sandbox question.

## 5. Email

**P2 wave 3** (user, 2026-11-29, #1135; postponed Z1, decided): `.eml` and `.msg` are converted, and each attachment
becomes a **child document** of the e-mail in the worker (connectors §10).

### 5.1 Parsing

| Part | How |
|---|---|
| Body and headers | Docling's e-mail backend: `.eml` with the stdlib `email` package, `.msg` projected onto RFC 822 with `python-oxmsg` (MIT, built on `olefile`); HTML bodies go through Docling's HTML backend. `extract-msg` is GPL and stays unused, so the image has one `.msg` reader |
| Attachments | Docling never returns attachment contents. Our splitter reads the same input (`.eml`: stdlib `email` with `policy.default`; `.msg`: `python-oxmsg`'s `Message.attachments`) and returns every leaf part that is an attachment or has a file name and is not the body. Inline images referenced from the HTML body and smaller than 50 KB are dropped (logos, signatures). An attached message is returned as `message/rfc822` bytes. A reference attachment (a link to a file elsewhere) is listed with `skipped: "reference"` and no bytes (`python-oxmsg`'s support for embedded messages *to verify*, to-verify #189) |

The parser splits; it does not convert the attachments. Each one comes back to the parser later as a document of its
own, under the limits every document has.

### 5.2 Response

The convert response (§7.3) gains parts, and `result.json` two fields:

- `blocks`: an `email_header` block (subject and date, as text) followed by the body's blocks.
- `email`: `{ subject, date, from, to[], cc[], message_id, in_reply_to }`, metadata. The worker decides what enters
  chunk text and runs *Detect personal data* on all of it (processing §9).
- `attachments[]`: `{ index, name, media_type_declared, media_type_sniffed, bytes, sha256, kind: "file" | "message",
  part, skipped? }`, in the message's order, `index` from 1. `part` is the `Content-ID` of the attachment's bytes in
  the multipart response, `att-<index>`; a skipped attachment has no part.
- One response part per attachment that isn't skipped, after `result` (and `docling`): `Content-Type:
  application/octet-stream`, `Content-ID: att-<index>`, the bytes as they were in the message after transfer decoding.
- **Names are data only**: Unicode NFC, path components and control characters stripped, `..` removed, 200 characters
  at most, empty → `attachment-<index>`. The parser writes attachment bytes to `/tmp/jobs/<id>/att/<index>` and never
  uses a name as a path; names are never logged.

### 5.3 Limits

| Limit | Value | On breach |
|---|---|---|
| Attachments per message | 100 | `limit_exceeded` (`limit: "attachments"`) |
| Sum of attachment bytes | 1.5 × the input's size, at most 90 MB | `limit_exceeded` (`limit: "attachment_bytes"`) |
| MIME nesting depth inside one message | 10 | `limit_exceeded` (`limit: "mime_depth"`) |
| Embedded messages rebuilt per `.msg` | 20 | the rest listed with `skipped: "limit"` |

How deep attached e-mails are followed is the worker's rule, not the parser's (connectors §10: the e-mail, an e-mail
attached to it, and that one's attachments; no deeper). The parser sees one message per request.

## 6. Quality signals and `/v1/inspect`

### 6.1 What the worker's heuristics need (processing design §3.1)

| Decision | Signal | Source |
|---|---|---|
| Clean text layer → text-layer fast path | `text_chars`, `garbled_score`, `image_coverage` | inspect |
| Empty or scanned → OCR `auto` | `text_chars` ≈ 0, `image_coverage` high | inspect |
| Garbled layer → OCR `force` | `garbled_score` high, `bad_chars` | inspect |
| Nothing found → re-render | after convert: `chars` ≈ 0 while `image_coverage` high | convert |
| Table-dense → Docling tables `accurate` | `path_objects` (ruling lines), later `table_area_ratio` | inspect, convert |
| Quality facts (processing design §8) | `chars`, `garbled_score`, `ocr_confidence`, `empty`, `table_area_ratio`, `picture_area_ratio` | convert |

Proposed starting thresholds, for the worker to tune on the fixture corpus: clean = `text_chars ≥ 200` (or `≥ 50`
with `image_coverage < 0.3`) and `garbled_score < 0.2`; force OCR at `garbled_score ≥ 0.4`; re-render once at
`image_scale` 3.0 when a converted page has `chars < 20` and `image_coverage ≥ 0.5`; table-dense at
`path_objects ≥ 40` per page.

### 6.2 `POST /v1/inspect`

Same request shape as convert (file + small options), no models, served by a separate inspect process (§10) so it
never waits behind a conversion. Deadline 10 s, ≤ 2 000 pages.

| Field | PDF | TIFF | Image | OOXML / ODF |
|---|---|---|---|---|
| `format`, `media_type_sniffed` | ✓ | ✓ | ✓ | ✓ |
| `page_count` | pages | frames | 1 | slides (PPTX), sheets (XLSX), null (DOCX, ODT) |
| `rangeable` | true | true | false | false |
| `encrypted` | `none` / `owner_only` (opens, accepted) / `user_password` (refused) | – | – | OOXML encryption package → `user_password` |
| `has_javascript`, `has_embedded_files`, `has_xfa` | ✓ (reported, never executed or extracted) | – | – | – |
| `pages[]` | per page below | per frame: size, DPI | size | – |
| `refusal` | the error code convert would give, if any | | | |

An input whose format **can be named** but would be refused gets
`refusal` (200); an OOXML package refused before it could be told plain or macro-enabled (`limit_exceeded`,
`corrupt`) is named by its plain format, from its main part. An input whose format **cannot be named** for inspection
(archive, unknown) answers the error convert would give (415 `unsupported_format`), not 200 with `refusal`.
The request has its own schema (`inspect-request.schema.json`); the result adds `pages[].dpi`, `warnings` and
`timings`.

Per PDF page (pypdfium2, no rendering, typically < 20 ms/page): `width`, `height`, `rotation`, `text_chars`,
`bad_chars` (U+FFFD, private-use area, C0 controls, literal `(cid:N)`), `garbled_score`, `image_coverage` (union
area of image objects ÷ page area, clipped to 1), `path_objects`.

### 6.3 Garble detector (one implementation, in the parser)

Ported in spirit from RAGFlow (`ragflow/internal/deepdoc/parser/pdf/util/garbled.go:59-339`: `IsGarbledChar`,
`IsGarbledText`, `IsGarbledByFontEncoding`, `IsScanNoise`), adapted to Swedish. Score in [0, 1], max of:

1. bad-character ratio (above);
2. share of letters **and digits** among non-space characters below 0.5 (digits count, so fee tables do not score as
   garbled);
3. **Swedish/English plausibility**: share of tokens of length ≥ 3 that are implausible under a character-bigram model
   trained on Swedish and English public text (a ≈ 50 KB table in the image), so "kommunfullmäktige" scores clean and
   "ÃÂ¤kfm" does not; mojibake pairs (`Ã¤`, `Ã¶`, `Ã¥`) count double;
4. scan noise: average token length < 2 or > 25, or > 30 % single-character tokens.

The same function scores text-layer text (inspect, fast path) and converted page text (convert), so the worker
compares like with like. Test vectors in `tests/fixtures/parser/garbled/*.json` (text, expected range).

### 6.4 Per-page signals in a convert response

`page`, `label` (slide number, sheet name, or null), `width`, `height`, `chars` (body text), `furniture_chars`
(headers/footers), `garbled_score`, `text_layer_chars` (PDF), `image_coverage`, `ocr_applied` (none / bitmap /
full-page), `ocr_confidence` (mean and p10 of word confidences; Docling keeps them in the layout clusters' cells
of the conversion result, `from_ocr` with Tesseract's value ÷ 100, so the parser reads them there; to-verify #61), `table_count`, `table_area_ratio`, `picture_area_ratio` (on the fast path: the page's image coverage),
`empty` (`chars == 0`), `ms` (time spent on the page, where reported).

## 7. Contract (`contracts/parser/v1/`)

### 7.1 Endpoints

| Method | Path | Body | Purpose |
|---|---|---|---|
| `POST` | `/v1/convert` | `multipart/form-data`: `file` (bytes), `options` (JSON) | Convert one document or page range |
| `POST` | `/v1/inspect` | same, `options` optional | Cheap facts and per-page signals (§6.2) |
| `POST` | `/v1/ner` | `application/json` (text units, no file) | Person names with code-point spans (§7.8) |
| `GET` | `/v1/info` | – | Versions, build hash, capacity, limits, formats (§13) |
| `GET` | `/health/live`, `/health/ready` | – | Probes (§13) |

Multipart, not a raw stream with options in headers: options are a nested JSON object validated by one schema, and
`python-multipart` spools the file to the job directory without holding it in memory. The worker sends the
**extension only** (`file_ext`), never the file name.

### 7.2 Request options (`convert-request.schema.json`)

```json
{
  "request_id": "0193…-r3",              // job id + range ordinal: log correlation and duplicate detection
  "file_ext": ".pdf",
  "media_type": "application/pdf",       // declared; compared with the sniffed type
  "pages": { "from": 41, "to": 60 },     // 1-based, inclusive; null = whole document
  "deadline_ms": 110000,                 // ≤ 120000
  "pipeline": "docling",                 // PDF only: text_layer | docling
  "ocr": { "mode": "auto", "languages": ["swe"] },
  "tables": { "mode": "accurate" },      // fast | accurate | off
  "image_scale": 2.0,                    // 1.0–4.0, page render scale for layout/OCR
  "outputs": { "docling_json": true, "markdown": false }
}
```

`pipeline: text_layer` ignores `ocr`, `tables` and `image_scale` and returns no `docling.json.gz`, unless a page fails
the clean-page check and the request falls back to Docling (§3). Unknown properties
are rejected (400), so drift shows at once; new options are added as optional fields (§7.7).

### 7.3 Response

`200 OK`, `Content-Type: multipart/mixed; boundary=…`, parts in this order:

| Part | `Content-Type` | `Content-ID` | Present |
|---|---|---|---|
| 1 | `application/json` (`convert-result.schema.json`) | `result` | always |
| 2 | `application/vnd.docling.document+json`, `Content-Encoding: gzip` | `docling` | `outputs.docling_json`, Docling path only |

The binary part avoids base64 (33 % larger, held in memory twice) and is streamed straight into a blob. The .NET
client reads it with `MultipartReader` (`Microsoft.AspNetCore.WebUtilities`).

`result.json` (abridged):

```json
{
  "contract": "parser/v1",
  "request_id": "0193…-r3",
  "status": "success",                        // success | partial (deadline hit, see pages_completed)
  "input": { "format": "pdf", "media_type_sniffed": "application/pdf", "sha256": "…", "bytes": 4183022,
             "page_count": 112, "pages_requested": { "from": 41, "to": 60 },
             "pages_completed": { "from": 41, "to": 60 }, "pipeline": "docling" },
  "pages": [ { "page": 41, "label": null, "width": 595.3, "height": 841.9, "signals": { … } } ],
  "blocks": [
    { "id": "b0", "kind": "heading", "level": 2, "level_source": "layout", "page": 41, "page_end": 41,
      "bbox": [56.7, 88.1, 410.2, 104.0], "layer": "body", "md": "## 4 Avgifter", "ref": "#/texts/12" },
    { "id": "b1", "kind": "table", "page": 41, "page_end": 41, "bbox": [ … ], "layer": "body",
      "md": "| Avgift | Belopp |\n|---|---|\n| … |", "table": "t0", "ref": "#/tables/0" }
  ],
  "tables": [ { "id": "t0", "rows": 12, "cols": 2, "header_rows": 1, "caption": "Tabell 3",
                "cells": [ { "r": 0, "c": 0, "rs": 1, "cs": 1, "header": true, "text": "Avgift" } ] } ],
  "pictures": [ { "id": "p0", "block": "b7", "page": 43, "bbox": [ … ], "caption": "Karta över …",
                  "ocr_chars": 0 } ],
  "warnings": [ { "code": "ocr_low_confidence", "page": 47 } ],
  "timings": { "total_ms": 38110, "wait_ms": 4, "docling_ms": 37200, "text_layer_ms": 0, "signals_ms": 310 },
  "build": { "parser": "1.0.0", "docling": "2.x.y", "build_hash": "sha256:…" }
}
```

- **Block kinds**: `title`, `heading`, `paragraph`, `list_item`, `table`, `picture`, `caption`, `code`, `formula`,
  `footnote`, `page_header`, `page_footer`. `layer` is `body` or `furniture` (headers, footers, page numbers:
  Docling's content layer, whose other values `background`, `invisible` and `notes` the parser does not emit;
  to-verify #62); the worker drops furniture from chunks by default.
- **`level_source`**: `style` (DOCX/ODF via styles), `layout` (PDF: the layout model detects section headers but not
  their levels: Heron gives level 1 to every heading, the document title included; to-verify #62),
  `font_size` (text-layer fast path), `html`, `markdown`. The worker **re-levels** `layout` headings by numbering or a
  parse rule, and may re-level `font_size` headings the same way.
- **No character offsets**: each block carries its own Markdown (`md`), so there is no UTF-16 versus code-point
  question. The document Markdown is defined as the blocks' `md` joined by blank lines, with a line
  `<!-- page: N -->` before the first block of each page; the parser builds it from its blocks (not with Docling's
  `export_to_markdown`) and includes it as `markdown` in `result.json` only when `outputs.markdown` is set (preview,
  debugging). Pages without blocks still get a marker, unlike Docling's own page-break placeholder (Open
  WebUI notes that blank pages leave no break: `open-webui/backend/open_webui/retrieval/loaders/main.py:312-325`).
- **`ref`** is the JSON pointer into the `DoclingDocument` (`#/texts/12`; null on the fast path), so a later consumer
  of the lossless JSON can join it to our blocks. Docling's JSON keys `texts`, `tables`, `pictures`,
  `key_value_items`, `form_items`, `pages`, `prov[].page_no` and `content_layer` are used by both Open WebUI
  (`main.py:312-325`) and RAGFlow (`ragflow/internal/parser/parser/pdf_parser_docling.go:273-300`), so they are stable
  across recent versions.
- **Pages**: absolute page numbers of the original file in every case (Docling keeps original numbering under a page
  range, so the parser does not offset; to-verify #58). DOCX has `page` null; PPTX uses the slide number; XLSX
  uses the sheet index with `label` = sheet name. `input.pages_requested` is the effective range (the whole document
  when `pages` is null).
- `tables[].cells` is the source of truth; `md` of a table block is a convenience rendering (pipe tables lose spans).
  A cell's `header` is true for a column **or** a row header (TableFormer marks the first column as row headers).
- `pictures[]` carries captions and OCR'd character counts only; picture crops are not part of P1 (§20).
- Every field of the result is always present, `null` where it does not apply.

### 7.4 Spreadsheets

Hidden sheets are skipped; cell values are the cached results of formulas (openpyxl `data_only`, *to verify* what
Docling's Excel backend does; post-filter if needed); empty rows and columns at the edges are trimmed; several tables
on one sheet are separate table blocks when Docling detects them. Limit 200 000 non-empty cells per workbook: beyond
it the parser returns the first 200 000 with warning `truncated_cells` (a 300 000-row export is data, not knowledge).

### 7.5 Errors

Error responses are `application/json` (`error.schema.json`): `{ "error": { "code", "detail", "retry", "limit",
"reason", "pages_completed" }, "request_id", "build" }`, every field present and `null` where it does not apply;
`reason` carries the `unsupported_format` reason.
`detail` is a fixed sentence per code, never a library message (those can quote document content).

| HTTP | `code` | Meaning | `retry` | Worker maps to |
|---|---|---|---|---|
| 400 | `invalid_request` | options fail the schema, or the page range ends past the document's last page | `none` | Fatal (bug) |
| 409 | `duplicate_in_flight` | same `request_id` already converting | `later` | requeue, no attempt counted |
| 413 | `too_large` | body > 60 MB | `none` | Fatal, outcome `too-large` |
| 415 | `format_deferred` | a format a later wave builds; none now (the worker's detect stage gives the reason to a compound file that is no format it routes, connectors §9.2) | `none` | Fatal, outcome `unsupported`, reason `format_deferred` |
| 415 | `unsupported_format` | `reason`: `archive`, `executable`, `unknown` | `none` | Fatal, outcome `unsupported` |
| 422 | `encrypted` | user password required (PDF or OOXML) | `none` | Fatal, outcome `encrypted` |
| 422 | `corrupt` | cannot be opened by the format's library | `none` | Fatal |
| 422 | `too_many_pages` | document > 2 000 pages, or range > 20 | `none` / `smaller_range` | Fatal / re-plan |
| 422 | `limit_exceeded` | bomb limits (§11), `limit` names which | `none` | Fatal, security event `5104` |
| 422 | `ocr_failed` | OCR engine error (a Docling error from an OCR module) | `same` (once) | Transient once, then Fatal |
| 422 | `conversion_failed` | Docling or the fast path raised | `same` (once) | Transient once, then Fatal |
| 422 | `timeout` | deadline hit with nothing usable | `smaller_range` | re-plan with half the range; single page → Fatal |
| 200 | `status: partial` | deadline hit after some pages | – | keep completed pages, request the rest |
| 500 | `worker_crashed` | conversion process died (signal) | `smaller_range` | as `timeout` |
| 507 | `resource_limit` | RSS watchdog killed the conversion | `smaller_range` | as `timeout` |
| 503 | `busy` / `not_ready` | no warm slot (`Retry-After`); `/v1/ner` with `NER_ENABLED=false` answers `not_ready` (§7.8) | `later` | requeue after `Retry-After`, no attempt counted |
| 501 | `not_implemented` | endpoint not in this build | `none` | Fatal |

`status: partial` is the deadline case only, never a range past the end (proved in `test_ranges.py`). The
`limit` names of `limit_exceeded`: `zip_entries`, `zip_entry_name`, `zip_nested`,
`zip_uncompressed_bytes`, `zip_ratio`, `image_pixels`, `tiff_frames`, `index_part_bytes`, and from P2 wave 3
`attachments`, `attachment_bytes`, `mime_depth` (§5.3); convert warnings added:
`ocr_off_ignored`, `render_scale_reduced`, `truncated_cells`, and from P2 wave 3 `macros_removed` (§3.1). These are additive contract fields (as are
`Info.ner` and the extra `Limits` in `/v1/info`), so the contract stays `v1`.

`5104 rag.parser.limit_exceeded` is a security event in the worker's range (identity design §10 numbering), logged
by the worker with document id and limit name only.

### 7.6 What the worker stores

The parse output is cached by **(content hash, parser settings hash, parser build)**: the
settings hash covers the per-range plan (pipeline, OCR mode, table mode, scale per page range); the build is
`build_hash` (§13.1). The output is a set of write-once blobs under the cache key (blob layout in data-model §9):

| Blob | Content | Why |
|---|---|---|
| `result.json` | joined `result.json` of all ranges (§8.2) | input of chunking; **re-chunking never calls the parser** |
| `docling/{from}-{to}.json.gz` | one `DoclingDocument` per Docling range (not merged) | lossless form for future chunkers or a P2 re-read; no re-parse after a chunker change |
| `ranges/{from}-{to}.{strategy}.result.json` | per-range results, intermediate (kept with the output) | a failed range retries alone; the strategy is in the name because a post-conversion check asks for the same pages with another strategy |

Size: a `DoclingDocument` is several times the Markdown (bounding boxes per item); gzip brings it near the Markdown
size. Acceptable at pilot scale; if not, drop it for `public` web PDFs first.

Because the key is content-addressed, two sources with the same file share one parse. **Parser upgrades do not
re-parse by themselves**: an unchanged document keeps its stored output; only a parse that is needed anyway (new
content, re-processing) runs on the new build, and its `build_hash` is recorded per run item.

### 7.7 Idempotency and versioning

Conversion is a pure function of (bytes, options, build): retries are always safe. `request_id` only correlates logs
and rejects a concurrent duplicate (a worker whose lease expired while the first is still converting). `/v1` changes
are additive only (new optional fields, new enum values the worker treats as unknown-safe); a breaking change is
`/v2`, served alongside `/v1` for one release.

### 7.8 `POST /v1/ner`

Names for *Detect personal data*, specified in
[`../ingestion-worker/design-processing.md`](../ingestion-worker/design-processing.md) §10: JSON request with text
blocks, JSON response with code-point spans and labels; schemas `ner-request.schema.json`, `ner-result.schema.json`.
Model `KBLab/bert-base-swedish-cased-ner` (MIT), pinned revision `f3c83af8196b812028fc08e1971a2d289d0a3f1d`. Its
`config.json` labels (checked in review): `PER` for persons, plus mixed labels `ORG/PRS`, `PRS/WRK`, `LOC/PRS` and
others; `NER_PERSON_LABELS` defaults to `PER,PRS`; mixed labels are returned only on request and not counted in P1.

The worker calls it **only when gated** (the document is in a source of a `public` collection, is not already flagged
by another rule, and has ≥ 5 contact values) and from its processing job, not from a job class of its own
Served by one process **`ner-0`**, started on demand and stopped when idle (§10.1; `/v1/ner` answers 503 `not_ready`
while it is cold or warming), never behind conversions (`NER_THREADS` 2,
`NER_QUANTIZE`, at most `NER_QUEUE` (4) waiting requests else `503 busy`, recycled after 5 000 requests); `/v1/info`
adds `ner_ready` and the model block inside `build_hash`; readiness does not depend on NER. `NER_ENABLED=false`
starts no `ner-0`: `/v1/ner` answers 503 `not_ready` and `/v1/info` has `ner: null` and `ner_ready: false`, so the worker's gated call fails
closed (processing design §9.6). The fixture check of the labels,
tokenizer loading and fp32 vs int8 is to-verify #79.

## 8. Page ranges and joining

### 8.1 Planning

1. Worker calls `/v1/inspect` (cheap) → page count, `rangeable`, per-page signals.
2. Auto-parse assigns a strategy per page (§6.1): text-layer fast path, Docling with an OCR and table mode, or blank.
3. Consecutive pages with the **same** strategy (pipeline, OCR mode, table mode, scale) form runs; each run is cut
   into ranges of at most 20 pages. In P1 the sizes are fixed per strategy in the worker's configuration (20 for the
   fast path or no OCR, 8 with OCR), set from fixture measurements so that a range stays within 50 % of the deadline;
   a failing range is halved. **Later (P2):** the size adapts after each range so that `measured ms/page × size ≤ 50 %
   of the deadline`.
4. Ranges of one document run sequentially in its `parse` job (the lease heartbeat covers it); different documents
   use the parallel slots. One parse job per document keeps run records and caching simple.

Non-rangeable formats (DOCX, PPTX, XLSX, ODF, single images) are one request; the declarative backends are fast enough
(§14) that 120 s is ample for the pilot's documents. A DOCX that times out is a `timeout` with `retry: none` (cannot be
split) and is recorded as a failure.

### 8.2 Joining ranges (worker)

All pages now come from the parser in one shape, so joining is concatenation, not stitching of two parsers:

| Problem | Rule |
|---|---|
| Order | blocks sorted by (page, reading order within the range) |
| Heading paths | computed after joining from the ordered heading blocks and their levels, never per range, so a range that starts mid-chapter gets the right path |
| Furniture | repeated `page_header`/`page_footer` text dropped |
| Partial ranges | `pages_completed` merged; missing pages requested again; still missing after the retry → outcome `degraded` with the page list |

Merging tables across page breaks and joining hyphenation at page ends are not done in P1 (§20).

## 9. OCR

### 9.1 Modes

| Mode | Docling setting (names checked in 2.145) | Use |
|---|---|---|
| `off` | `do_ocr=False` | clean text layer that still needs layout or tables |
| `auto` | `do_ocr=True`, `force_full_page_ocr=False`: OCR only bitmap regions (Docling's area threshold option, name *to verify*) | scanned or mixed pages |
| `force` | `do_ocr=True`, `force_full_page_ocr=True`: ignore the text layer | garbled text layer |

Images (JPG/PNG/TIFF) are always OCR'd (`off` is treated as `auto`, with a warning). Language: `swe`. Strategy per
page is achieved through ranges (§8.1), because Docling's OCR options apply to a whole conversion.

### 9.2 Engine

| Engine | Docling options class (exists in 2.145) | Models | Notes |
|---|---|---|---|
| Tesseract 5 (CLI) | `TesseractCliOcrOptions(lang=["swe"], tesseract_cmd="tesseract")` | Debian `tesseract-ocr-swe` (`tessdata_fast` or `best`, *to verify*); ≈ 10–30 MB | CLI avoids building `tesserocr` (uv `no-build = true`) |

Docling 2.145's default is `OcrAutoOptions` (`docling/datamodel/pipeline_options.py:332-345`, `:2204-2212`): it
picks the first available engine in the order OcrMac, Nemotron (CUDA), RapidOCR (onnxruntime), EasyOCR, RapidOCR
(torch), and **never Tesseract**. The parser therefore **always sets the engine explicitly** and never uses the auto
option, so the engine cannot change silently with what happens to be installed.

### 9.3 Acceptance check (P1; postponed item P1 closed)

| Item | Design |
|---|---|
| Sample | 20 scanned Umeå pages: public or synthetic pages in the repo (§15.3) plus real internal pages kept on the test host (forms, protokoll, older typewritten documents, tables, stamps); ground truth typed once and checked by a second person |
| Measure | **å/ä/ö recall** (share of ground-truth å, ä, ö recognised as the same letter); CER and ms/page reported alongside; script `src/parser/scripts/ocr_check.py`, output a Markdown report |
| Pass | å/ä/ö recall ≥ 95 % |
| Fail | EasyOCR (or another engine) is reconsidered only then, as a P1 change with its own image and licence review |

## 10. Runtime

### 10.1 Process model

```
tini (PID 1)
└─ python -m ume_parser            supervisor + uvicorn (1 process, asyncio, TLS); no Docling import
   ├─ convert-slot-0 … N-1         spawned processes: Docling pipelines warm, PARSER_THREADS torch/OMP threads
   ├─ inspect-0                    spawned process: pypdfium2 only, RLIMIT_AS 1 GB
   └─ ner-0                        spawned process: KB BERT NER warm, NER_THREADS threads (§7.8)
```

- **Why not `uvicorn --workers N`** (repo-and-deployment §5.3): each uvicorn worker would run Docling in the
  request process, a native hang cannot be cancelled from Python, and a crash kills the request handler. **Why not
  `--limit-concurrency N`**: it counts every connection, so `/health/ready` would be refused while all slots are busy
  and the probe would mark a working container unhealthy. Both removed (§17).
- **Why own supervisor** (≈ 300 lines, `multiprocessing` spawn + pipes): `ProcessPoolExecutor` breaks the whole pool
  when one worker is killed; `pebble` is LGPL. The supervisor owns slot state, deadlines, kills and respawns.
- Admission: a request takes a free warm slot or gets `503 busy` with `Retry-After` at once. The parser has **no
  queue**: the worker's `parse` concurrency equals the capacity, which it reads from `/v1/info` `capacity.convert_slots`
  at start and every minute (so a change of `PARSER_WORKERS` needs no worker config). The text-layer fast path runs in
  a conversion slot like any other request (it is fast, so it frees the slot quickly).
- Slots: `PARSER_WORKERS` × `PARSER_THREADS` = the container's `cpus` (development 1 × 2 at `cpus` 2, Decisions "Low
  CPU during development"; 16 GB host 1 × 4; 24 GB host 2 × 2, repo-and-deployment §6.2; dedicated parser hosts in
  the multi-host topologies, P2, 2 × 2 or 4 × 2). Inspect lane: one process, recycled after 200 jobs. NER: one process `ner-0` with a
  self-test on a fixed Swedish sentence at start, recycled after 5 000 requests or RSS growth > 40 %.
- **Later (P2)**, scale-out ([`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §3.8): a parser host runs its own
  `parse` worker on the host's internal `parser` network, so the parser keeps no other network; the ingestion-zone
  host keeps a small parser for `preview` and `/v1/inspect`. Only the optional multi-endpoint mode (`Parser:Endpoints`,
  for Kubernetes or a shared parser pool) adds cross-host parser traffic: the client polls each endpoint's `/v1/info`
  every 15 s, tracks its own in-flight requests per endpoint, picks the one with the most free slots and marks an
  endpoint full for 2 s after a `busy`; the parser then verifies client certificates (`PARSER_TLS_CLIENT_CA`, uvicorn,
  *to verify*). Not used in the 3- and 5-host topologies.

**Idle stop** (resource review, user 2026-11-06; A-6, A-7): a convert slot idle for `PARSER_IDLE_STOP_S` (900) and
`ner-0` idle for `NER_IDLE_STOP_S` (900) stop and stay **cold**; the monitor doesn't respawn a cold process. The next
request for that lane wakes one through the normal spawn and answers `not_ready` with `Retry-After: 5` (or `busy`
when another process of the lane is warm) until it is warm. `ner-0` starts cold; convert slots start warm, so the
start-up self-test is unchanged; inspect never goes cold. `0` keeps a lane always warm; `NER_ENABLED=false` still
starts no NER. Measured: idle 1.81 GiB → about 0.1 GiB with both lanes cold; a cold convert answers in about 12.5 s,
a cold NER in about 5 s (#419).

### 10.2 Warm-up and readiness

1. Supervisor starts the API (live = true), wipes `/tmp/jobs`, spawns slots.
2. Each slot builds a `DocumentConverter` for the default option set (OCR `auto` with Tesseract `swe`, tables
   `accurate`, scale 2.0) from `/opt/models`, then converts an embedded 1-page self-test PDF (text, a scanned strip,
   a small table) through Docling and through the fast path, and checks the expected text.
3. Ready when **all** slots passed at start; afterwards ready while **at least one** slot is warm (a recycling slot
   reduces `slots_ready` in `/v1/info`; requests meanwhile may see `busy`).

Other option sets (OCR `force`, tables `fast`) are built lazily and kept in an LRU of three pipelines per slot.
Docling's `DocumentConverter` caches one pipeline per options hash and never evicts, so each option set gets its own
converter and the per-request document timeout is set on the pipeline's own copy of its options. Each cached set
costs about 0.5 GiB (an LRU of three peaked at 2.30 GiB per slot), so three sets do not fit under
`PARSER_SLOT_MAX_RSS_MB` 2 800 next to `ner-0`: the cache size is set with the P1 RSS watchdog; three until then
(decided by the user 2026-10-30, to-verify #65). **Open:** the RSS growth recycle (§10.3, idle RSS > warm × 1.4) recycles a slot about 8 s after a second option set is built (+0.5 GB),
so the LRU of three holds one or two sets in practice. The design values are kept until the P1 watchdog sizing
measurement decides both (to-verify #65).

### 10.3 Limits per conversion, recycling, cleanup

| Mechanism | Value (16 GB host, 1 × 4) | Effect |
|---|---|---|
| Deadline | `min(deadline_ms, 120 s)`; Docling's own `document_timeout` set to max(deadline − 10 s, deadline ÷ 2) for a graceful `partial` | then `SIGKILL` at deadline + 10 s → `timeout` |
| RSS watchdog | supervisor samples each slot with its children (Tesseract included) every 500 ms (`psutil`); kill above `PARSER_SLOT_MAX_RSS_MB` (2 800; 2 × 2: 2 600). Only children that have exec'd count, because a forked child that has not exec'd yet shares the slot's pages and would report its RSS twice. The development Compose sets 2 200 (1 × 2 threads in a 3.5g container next to `ner-0` ≈ 1 GB, so the watchdog fires before the container limit), `compose.host-24g.yaml` 2 600 | `resource_limit`, respawn |
| `RLIMIT_AS` | not used for slots (torch and ONNX reserve large virtual ranges); used for inspect, and for LibreOffice through `prlimit` (3 GiB, §4) | – |
| OOM | slots `oom_score_adj=1000`, so the kernel picks them before the supervisor | supervisor survives, respawns |
| Recycle | after 50 conversions, or when idle RSS exceeds warm RSS + 40 % | respawn between jobs; reason in metrics |
| Job directory | `/tmp/jobs/<request_id>-<8 hex>/` (input and output) | removed after the response is sent or the slot is killed; wiped at start |
| tmpfs | `/tmp` 1 GB (was 2 GB): tmpfs pages count against the container's memory limit | – |

### 10.4 Cancellation

The worker gives up by closing the connection (its HTTP timeout = deadline + 15 s, or a newer execution cancels the
job, worker §4). The API awaits the slot result while checking `request.is_disconnected()` every second; on
disconnect the supervisor kills the slot and respawns it, and the API logs it and answers 499 (no client is left to
read it; to-verify #73: the slot was killed 0.1 s after the client left and warm again 7 s later).
Killing costs a re-warm (≈ 10–30 s, *to measure*) but is
the only reliable stop for native code. No cancel endpoint is needed: worker and parser talk directly, without a
proxy that could hide a disconnect.

## 11. Security

Inputs arrive after ClamAV but are untrusted. The container is the outer sandbox: no network (`parser` network is
`internal`, the parser has no other), non-root 10001, read-only root, `cap_drop: [ALL]`, `no-new-privileges`,
`pids_limit` 256, memory and CPU limits (repo-and-deployment §6). Inside it:

| Threat | Control |
|---|---|
| Decompression bomb, OOXML/ODF zip | pre-check before any library opens it: entries ≤ 10 000, total uncompressed ≤ 512 MB, per-entry ratio ≤ 200, no absolute or `..` entry names, no nested zip except known embeddings (`embeddings/*.xlsx` etc., not opened in P1) → `limit_exceeded`; the OOXML index parts (`[Content_Types].xml`, `.rels`) are read only up to 32 MB each and 64 MB a package (`limit` `index_part_bytes`) |
| Decompression bomb, images | Pillow `Image.MAX_IMAGE_PIXELS` = 100 MP as a hard error (`DecompressionBombError`, not a warning); TIFF ≤ 2 000 frames (more → 422 `limit_exceeded`, `limit` `tiff_frames`); render size per PDF page ≤ 60 MP (scale reduced, warning) |
| PDF JavaScript, XFA, launch actions | never executed: pdfium in pypdfium2 is built without V8/XFA (*to verify*); reported by inspect only |
| PDF embedded files | not extracted in P1, reported (`has_embedded_files`) |
| Pathological PDF (deep object trees, huge content streams, endless xref loops) | deadline + kill, RSS watchdog, page cap 2 000; inspect lane has `RLIMIT_AS` and its own 10 s deadline; the fast path runs in a killable slot like Docling |
| XXE in OOXML/ODF | lxml ≥ 5 resolves internal entities only by default (*to verify*); `defusedxml` installed so openpyxl uses it (*to verify*); no network for external DTDs; XXE fixtures (§15.3) |
| Path traversal | zip entry names never used as paths; job directory per request |
| Resource exhaustion | slot count = capacity, no queue, per-request deadline, body limit 60 MB enforced while streaming by a counting reader (a declared `Content-Length` above the limit is refused before reading; `h11_max_incomplete_event_size` bounds only the request head; to-verify #73), multipart part count ≤ 2 |
| Runtime downloads | `HF_HUB_OFFLINE=1`, `TRANSFORMERS_OFFLINE=1`, `HF_DATASETS_OFFLINE=1`, Docling `artifacts_path=/opt/models`, `TESSDATA_PREFIX` fixed, `TORCH_HOME`/`XDG_CACHE_HOME` under `/tmp/cache`; `test_offline.py` runs a conversion of every format in a container with `--network none` **and** with `socket.socket.connect` patched to raise, so a silent fallback download fails the test instead of passing on a cached file |
| Content in errors and logs | §7.5 fixed `detail`; §13 log rules |
| Parser compromise | blast radius: its own TLS key and the documents in flight. No database, blob or key access; the worker treats every response as untrusted data (schema validation, size caps per part: `result.json` ≤ 50 MB, the binary part ≤ 60 MB, total ≤ 150 MB) |

### 11.1 Limits (reconciled with repo-and-deployment §5.3)

| Limit | §5.3 | Here | Change |
|---|---|---|---|
| Request body | 60 MB | 60 MB (uploads ≤ 50 MB; crawler max fetch also 50 MB) | none |
| Pages per request | 20 | 20 (hard); the worker's fixed sizes per strategy in P1 (20, 8 with OCR), adaptive in P2 | none |
| Request deadline | 120 s | 120 s max, from `deadline_ms`; hard kill +10 s | none |
| Pages per document | – | 2 000, counted with pypdfium2 in the slot (Docling's `max_num_pages` and `max_file_size` refuse the whole document instead of truncating, so they are not used; to-verify #58) | new |
| Inspect deadline | – | 10 s | new |
| `/tmp` tmpfs | 2 GB | 1 GB | changed |
| Per format | – | §7.4 cells, §11 zip/pixels | new |

## 12. Image

| Topic | Decision |
|---|---|
| Base | `python:3.12-slim-trixie`, digest-pinned (Debian 13: newer Tesseract; bookworm is oldstable during the pilot). Python 3.12 (Docling supports 3.10–3.13, *to verify*) |
| Stages | 1: uv (pinned `ghcr.io/astral-sh/uv` digest) `uv sync --frozen --no-dev --no-install-project`; `scripts/download_models.py` with pinned Hugging Face revisions and SHA-256 per file into `/opt/models` (the only networked step). 2: runtime packages, copy venv and models; `USER 10001` |
| apt | from `snapshot.debian.org/archive/debian/<date>` and `…/debian-security/<date>` with the date ≥ 7 days before the build (same intent as `exclude-newer`; reproducible); bumping the date is the security update. Packages: `tini`, `tesseract-ocr`, `tesseract-ocr-swe` (`libglib2.0-0` comes with Tesseract; `libgl1` is not needed because `opencv-python-headless` is a direct dependency). **No LibreOffice, no fonts for it** |
| Python | uv lock with hashes, `no-build = true`, `exclude-newer = "7 days"`, relative to each lock (repo-and-deployment §2.4). `docling-slim` with only the extras needed (standard formats, Tesseract CLI), not the `docling` meta package's full set; **no EasyOCR, no `python-oxmsg`**. Adds: `pypdfium2` (also a Docling dependency), `defusedxml`, `psutil`, `pillow`. CPU wheels for `torch` and `torchvision` from the PyTorch CPU index |
| OpenCV | the locked wheel without the FFmpeg it bundles for video, which the parser never reads (Docling's table model uses cv2 on pictures). cv2's module links to FFmpeg's libraries, so `scripts/remove_ffmpeg.py` puts an empty library with the same name in the place of each and deletes the codecs only they used, in the build stage, before the venv is copied. `OPENCV_VIDEOIO_PRIORITY_FFMPEG=0`: cv2 answers that it cannot open a video. The step fails the build when a new wheel is put together in another way |
| Docling extras | layout and TableFormer models only; picture classification, code/formula enrichment and picture description **off and not baked** |
| Entry | `ENTRYPOINT ["tini","--"]`, `CMD ["python","-m","ume_parser"]` (supervisor starts uvicorn programmatically on **8000**, TLS when `PARSER_TLS_CERT_FILE`/`PARSER_TLS_KEY_FILE` are set: off in dev, on in production Compose; decided 2026-10-30) |
| Env | `PARSER_WORKERS`, `PARSER_THREADS`, `OMP_NUM_THREADS`, `PARSER_SLOT_MAX_RSS_MB` (2 200 dev, 2 600 24 GB host, §10.3), `NER_ENABLED` (true; §7.8), `NER_THREADS` (2), `NER_QUANTIZE` (1), `NER_QUEUE` (4), `NER_PERSON_LABELS` (`PER,PRS`), offline variables (§11) |
| Size target | ≤ 3.5 GB with the NER model baked (well inside the ≤ 4.0 GB deployment budget): base ≈ 150 MB, torch CPU + torchvision ≈ 800 MB, other Python ≈ 500 MB, Docling models ≈ 400 MB, NER model ≈ 500 MB, Tesseract ≈ 50 MB. Measured: 2.88 GB (to-verify #78) |
| GPU | none: OCR and Docling layout run on CPU. A CUDA parser image (Docling models, NER on GPU) is a capacity trigger of [`../archive/passes/performance-pass.md`](../archive/passes/performance-pass.md) §6, not a P1 or P2 item (image size, driver coupling) |

Models baked (sizes approximate, *to verify* at P0):

| Model | Source | Size | Licence (postponed P2) |
|---|---|---|---|
| Docling layout model (current default, e.g. "heron") | Hugging Face `docling-project/…`, pinned revision | ≈ 150–200 MB | *to verify* (model card) |
| TableFormer fast + accurate | same repository family | ≈ 200 MB | *to verify* |
| KB BERT NER (`KBLab/bert-base-swedish-cased-ner`, rev `f3c83af`) | Hugging Face, pinned revision + SHA-256 | ≈ 499 MB fp32 | MIT (SUC 3.0 training data: the MIT licence is taken as covering the weights, user 2026-11-21, to-verify 110); uses `transformers`, `tokenizers`, `safetensors` (Apache-2.0, already present) |
| Tesseract `swe` | Debian package | ≈ 10–30 MB | Apache-2.0 |
| Garble bigram table | built in-repo from public Swedish/English text | ≈ 50 KB | own |

**Licence inventory**: `src/parser/LICENSES.md` replaces `MODELS.md` and ships in the image at
`/usr/share/doc/kalla-parser/LICENSES.md`. `scripts/licences.py` writes it inside the image's `test-env` stage (the
runtime venv plus the dev group; the `test` stage runs pytest on top of it) from the installed `dist-info` metadata of
the runtime packages (nothing imported; the SPDX `License-Expression` where a package gives one, else its trove
classifiers), the Debian `copyright` files of installed packages, and the model table above. The file is checked in;
`tests/test_licences.py` fails the image's test build when it no longer matches what is installed.
Known so far: Docling and its parsers MIT (`docling-parse` *to verify*), `docling-slim` and `docling-core` MIT (PyPI
metadata, checked in review), PyTorch BSD-3, pdfium BSD-3/Apache-2.0, Tesseract Apache-2.0, psutil BSD-3, tini MIT.

## 13. Health, info, observability

### 13.1 Endpoints

| Endpoint | Content |
|---|---|
| `/health/live` | 200 while the supervisor loop runs (no slot check) |
| `/health/ready` | 200 when the self-tests of §10.2 passed and ≥ 1 convert slot is warm **or cold and startable** (idle stop, §10.1); 503 otherwise, including a wake whose warm-up failed. The body adds `slots_cold`. Never blocked by conversions |
| `/v1/info` | `parser` version and git revision; Python; `docling`, `docling-core`, `docling-parse`, `docling-ibm-models`, `torch`, `pypdfium2` (+ pdfium build), Tesseract version and tessdata languages; each model with repository, revision and SHA-256; the NER model block (repository, revision, SHA-256, labels, quantised); `capacity` (`convert_slots`, `slots_ready`, `inspect_slots`, `ner_ready`); `limits` (§11.1); supported and deferred formats; `build_hash` = SHA-256 of the canonical JSON of everything except capacity |

The worker records `build_hash` on every run item and stores the full info JSON once per hash (§17). The release smoke
test already calls `/v1/info` from the worker container (repo-and-deployment §8.1).

### 13.2 Traces, metrics, logs

**P1: logs only** (Decisions "Parser telemetry is logs only in P1", #453): structured JSON logs to stdout, no
OpenTelemetry, no OTLP endpoint and no egress for it; the worker's spans around the parse call carry the timing. The
traces and metrics below are **P2**.

- **Traces** (P2): `opentelemetry-instrumentation-fastapi`, OTLP to `OTEL_EXPORTER_OTLP_ENDPOINT` (same collector as the
  .NET services); the worker sends `traceparent`, so fetch → scan → inspect → parse → embed is one trace. Slots report
  timings back over the pipe and the supervisor records child spans (`parser.docling`, `parser.text_layer`,
  `parser.signals`) with explicit start and end times, so slot processes need no exporter. Span attributes: format,
  page count, range, pipeline, OCR mode, table mode, slot, outcome code, bytes. **Never** file names, titles or text.
- **Metrics** (P2; meter `Kalla.Parser`, names in the platform's `rag.` style):

| Metric | Type | Dimensions |
|---|---|---|
| `rag.parser.duration` | histogram (s) | endpoint, format, pipeline, ocr mode, outcome |
| `rag.parser.duration_per_page` | histogram (s) | format, pipeline, ocr mode, table mode |
| `rag.parser.pages` | counter | format, pipeline, ocr applied |
| `rag.parser.failures` | counter | code |
| `rag.parser.inflight`, `rag.parser.slots_ready` | gauge | – |
| `rag.parser.busy_rejections` | counter | – |
| `rag.parser.recycles` | counter | reason (`max_jobs`, `rss_growth`, `rss_limit`, `deadline`, `disconnect`, `crash`) |
| `rag.parser.slot_rss` | gauge (bytes) | slot |

  The worker's existing `rag.parse.duration_per_page` (repo-and-deployment §9) stays as the end-to-end view. The
  *Ingestion* dashboard gets slot readiness, recycles by reason and failures by code.
- **Logs**: JSON to stdout, one line per request: `request_id`, trace id, endpoint, format, bytes, page count, range,
  options summary, timings, outcome code, slot, recycle reason. Docling receives the stream as
  `DocumentStream(name="<request_id><ext>")`, so its own log lines carry no real names. Library exception messages
  only at DEBUG (off in production); at INFO the exception type and our code. Docling and Tesseract stdout/stderr
  captured and reduced to line counts unless DEBUG.

## 14. Performance targets

Pilot host parser share: 4 CPUs (`cpus: 4.0`), 1 slot × 4 threads. Targets are p50 per page, upper bound p95; all
*to measure* in P1 (the numbers are planning estimates, not Docling benchmarks).

| Input | p50 | p95 | Notes |
|---|---|---|---|
| `/v1/inspect`, PDF | 0.02 s | 0.1 s | ≤ 2 s for 100 pages |
| PDF, text-layer fast path | 0.05 s | 0.2 s | most pages of native PDFs; *to measure* |
| PDF, text layer, layout + tables `fast` | 1.0 s | 2.5 s | pages the fast path cannot take |
| PDF, text layer, tables `accurate` | 1.5 s | 4 s | table-dense pages |
| PDF/image, OCR `auto`, Tesseract, scale 2.0 | 4 s | 8 s | scanned page |
| DOCX / PPTX / XLSX / ODF (declarative) | ≤ 5 s per document of 100 pages | 15 s | no models |
| Slot re-warm after a kill | ≤ 30 s | 60 s | |
| `/v1/ner`, per 512-token window (fp32 / int8) | *to measure* | – | only for gated documents (§7.8) |

**Throughput estimate**: the pilot's < 500 scanned documents at ≈ 6 pages each ≈ 3 000 pages × 4 s ≈ 3.3 h of parser
time: one night. Native PDFs now reach the parser too; their clean pages take the fast path. The initial load of
umea.se's ≈ 7,960 PDFs is the largest single parser job of the pilot: at an assumed 10 pages per PDF and 0.05 s per
fast-path page it is ≈ 1.1 h of slot time plus the Docling pages; the page count and the fast-path share come from
the pilot inventory (*to measure*).

**How P1 measures it**: `src/parser/scripts/bench.py` runs the fixture corpus plus a public sample of umea.se
documents against the image on the test host (8 vCPU / 16 GB, parser at `cpus: 4`), for 1 × 4 and 2 × 2 slot
layouts, and writes s/page by format, pipeline and OCR mode, peak RSS per slot, and documents per hour. The R1 release
test's OCR batch of 50 scanned PDFs (repo-and-deployment §8.3) adds the "while chat runs" number. Expectation to
confirm: 2 × 2 gives more pages per hour, 1 × 4 lower latency per document; the pilot default stays 1 × 4 on 16 GB.

## 15. Tests

### 15.1 Parser (pytest, `src/parser/tests/`)

| Kind | Content |
|---|---|
| Unit | options → Docling options mapping (engine always Tesseract, never `OcrAutoOptions`); sniffing (every format, mismatches); garble detector vectors; signals from synthetic page data; fast path (paragraph grouping, font-size headings, page markers); zip pre-check; limit enforcement; error mapping (each code once); Markdown join with page markers |
| Supervisor | with a fake converter: deadline kill, disconnect kill, crash (`os.abort`), RSS limit (allocating converter), recycle after N, `busy` when full, readiness during recycle, job directory always removed |
| Integration (`slow`) | real Docling and the fast path on `tests/fixtures/parser/*`: expected block kinds, heading levels, table shapes, page numbers, å/ä/ö preserved; fast path and Docling agree on the text of clean pages (similarity ≥ 0.98) |
| Offline | `test_offline.py` (§11) |
| NER | label mapping, limits, `busy`, code-point offsets with emoji and combining characters, windows over 512 tokens, quantised vs fp32 agreement (processing design §17) |
| Schema | `export_schema.py` writes `convert-request`, `convert-result`, `inspect-result`, `ner-request`, `ner-result`, `info`, `error` schemas from the pydantic models; CI fails on `git diff` in `contracts/` (repo-and-deployment §8.2) |

### 15.2 Contract tests (.NET, `tests/Kalla.ContractTests`)

- Start the parser image (Testcontainers), convert every fixture with the worker's real client, read the multipart
  response, validate `result.json` against `contracts/parser/v1/convert-result.schema.json` (in P0 a small test-only
  validator, because `JsonSchema.Net` 9.x binaries ship under an *Open Source Maintenance Fee Agreement* and are not
  used; P1 picks a permissively licensed 2020-12 validator; decided by the user 2026-10-30, to-verify #17) and
  deserialise into the client's records with `JsonUnmappedMemberHandling.Disallow` in tests (production tolerates
  unknown fields), so drift in either direction fails.
- Compare with golden files `tests/fixtures/parser/golden/*.json`, normalised: timings, versions and `build` removed;
  block kinds, levels, page numbers and table shapes exact; text by similarity ≥ 0.98 per block (Docling upgrades
  shift whitespace). Goldens are updated only by `scripts/update_goldens.py` in a PR that bumps Docling, with the diff
  reviewed.
- Error contract: one fixture per error code (encrypted, corrupt, zip, too many pages via a 2 001-page
  generated PDF, bomb), asserting HTTP status, `code` and `retry`.

### 15.3 Fixture corpus (`tests/fixtures/parser/`)

Every file is **public or synthetic**, listed in `MANIFEST.csv` (path, origin URL or generator, licence, contains
personal data: must be `no`). Synthetic fixtures are generated by `src/parser/scripts/make_fixtures.py` (same bytes
on every run) and licensed CC0-1.0. The pre-commit hook and CI reject a fixture missing from the
manifest and scan fixture text for personnummer patterns other than Skatteverket's published test numbers.

| Group | Content |
|---|---|
| Municipal PDFs | published umea.se documents: kallelse, protokoll with § numbering, taxa with fee tables, detaljplan text pages, a two-column newsletter, a report with footnotes and a TOC; the PDFs of the ≈ 20-page umea.se regression corpus (connectors design §5.6) |
| Scanned | synthetic forms rendered with fake data, then "print-scanned" (noise, 1–3° skew, 200 dpi, JPEG artefacts); a typewriter-style page; a rotated page; a mixed PDF (text pages + scanned annex); the public part of the OCR acceptance sample (§9.3) |
| Swedish text | å/ä/ö/é in headings and tables; hyphenation across lines; a garbled-encoding PDF (font without ToUnicode); mojibake text |
| Tables | merged cells, multi-row headers, a table across a page break, an XLSX with two sheets (one hidden), formulas, a 250 000-cell sheet (truncation), CSV in Windows-1252 with `;` |
| Office | DOCX with heading styles, lists, tables; PPTX with notes; `.odt`/`.ods`/`.odp` from the same synthetic sources; one `.doc`, `.rtf` and `.msg` each |
| Malicious | zip bomb inside a DOCX; nested-zip "42"-style; PNG with 60 000 × 60 000 dimensions; PDF with `/OpenAction` JavaScript; PDF with an embedded file; PDF with a cyclic xref and deep object nesting; DOCX and ODT with an XXE entity to `file:///etc/passwd` (assert no `root:` in any output); macro-enabled `.docm` (converted from its macro-free copy, with a test that the VBA part is in no output and was never opened, §3.1) |

Real internal documents used for the OCR acceptance check and benchmarks stay on the test host in an access-limited,
encrypted directory (`/srv/kalla-bench/`), are never committed, and are reported as aggregate metrics only.

### 15.4 Robustness and fuzzing

**Later (P2):** Atheris harnesses for our own parsers (zip pre-check, sniffing, fast path) and a mutation
run against the whole container (each fixture mutated, sent through `/v1/inspect` and `/v1/convert`; every response
valid or a defined error, no request beyond deadline + 15 s, supervisor never restarts), in a `parser-robustness.yml`.
In P1 the malicious fixtures (§15.3) cover the known attack shapes; crash findings become fixtures.

## 16. Milestones

Moved to [`../archive/design-history/parser.md`](../archive/design-history/parser.md) on 2026-11-13 (M-14): history, not binding. A citation of §16 or a section under it resolves there.

## 17. Changes to other documents

Moved to [`../archive/design-history/parser.md`](../archive/design-history/parser.md) on 2026-11-13 (M-14): history, not binding. A citation of §17 or a section under it resolves there.

## 18. Answered questions (2026-10-29)

Moved to [`../archive/design-history/parser.md`](../archive/design-history/parser.md) on 2026-11-13 (M-14): history, not binding. A citation of §18 or a section under it resolves there.

## 19. To verify

Docling (checked in review against `docling-slim` 2.145.0: `InputFormat` incl. ODF; `PdfPipelineOptions` fields
`do_ocr`, `do_table_structure`, `images_scale`, `artifacts_path`, `document_timeout`, `force_full_page_ocr`;
`TableFormerMode`; `TesseractCliOcrOptions`; `OcrAutoOptions` as default; `convert(page_range=…)`). Still to verify
at P0 against the pinned version:

- Whether page numbers stay absolute under `page_range`; `max_num_pages`, `max_file_size`.
- The name of the bitmap-area threshold option (`bitmap_area_threshold` does not exist in 2.145); `do_cell_matching`.
- Whether Docling keeps OCR word confidence on converted pages, and how to read it after conversion.
- `DoclingDocument`: `content_layer` values (`body`, `furniture`), `SectionHeaderItem.level` reliability on PDFs,
  `export_to_markdown(page_no=…)` and `page_break_placeholder`, JSON pointer `self_ref`, table cell fields
  (`row_span`, `col_span`, `column_header`).
- Excel backend: `data_only` values, hidden sheets, several tables per sheet; PPTX slide = page; DOCX `page_no`.
  **Resolved (2026-11-15, to-verify #63):** `tests/test_declarative.py` reads cached formula values, skips hidden
  sheets, gives a slide per page and DOCX no pages.
- How Docling handles `.docm` and OLE inputs (must not reach a backend: our sniffing refuses them first).
  **Resolved (2026-11-15, to-verify #60):** `.docm` is refused as `macro_enabled` before any backend; legacy OLE files
  go to LibreOffice as its own process with a timeout (`legacy.py`), not through Docling.
- Pipeline caching per options in `DocumentConverter` and the memory cost of several cached pipelines.
- Current layout model name, Hugging Face repositories, revisions, sizes and **model licences**; TableFormer sizes.
- Supported Python versions of the pinned release.

Text-layer fast path (pypdfium2):

- Per-character font size through the raw pdfium API (`FPDFText_GetFontSize`) from pypdfium2; line and paragraph
  grouping from character boxes.
- Reading order of pdfium's text on two-column pages (the newsletter fixture); whether a column signal in inspect is
  needed.
- Fast path vs Docling text agreement on clean pages; p50/p95 per page (§14).

OCR and image:

- Debian `tesseract-ocr-swe` data variant (`fast` or `best`); whether `tesseract-ocr` pulls `tesseract-ocr-eng` as a
  dependency (installed but not used).
- The 20-page OCR acceptance sample: å/ä/ö recall ≥ 95 % with Tesseract `swe` (§9.3).
- Image size ≤ 3.5 GB without LibreOffice and EasyOCR (§12).

Libraries and licences:

- pypdfium2's pdfium build without V8/XFA; licence of the bundled pdfium.
- lxml ≥ 5 default `resolve_entities`; whether openpyxl, python-docx and python-pptx (used by Docling) resolve
  external entities; openpyxl's use of `defusedxml`. **Resolved (2026-11-15, to-verify #72):** the `xxe.docx` and
  `xxe.odt` fixtures never resolve the entity; `defusedxml` is in the lock.
- uvicorn: detection of client disconnect during a long await; `h11_max_incomplete_event_size` behaviour for bodies.
- `snapshot.debian.org` usability for `debian-security` in CI builds (rate limits).

Numbers:

- All performance targets in §14, warm-up and re-warm times, slot RSS at idle and peak; page count and fast-path share
  of umea.se's PDFs (pilot inventory).

## 20. Deferred or removed (simplification pass)

Moved to [`../archive/design-history/parser.md`](../archive/design-history/parser.md) on 2026-11-13 (M-14): history, not binding. A citation of §20 or a section under it resolves there.

## 21. Deferred or removed (weakness review)

Moved to [`../archive/design-history/parser.md`](../archive/design-history/parser.md) on 2026-11-13 (M-14): history, not binding. A citation of §21 or a section under it resolves there.

