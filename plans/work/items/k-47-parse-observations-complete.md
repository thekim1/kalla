---
id: K-47
status: done
order: 810
waits-on: []
area: worker
wave: "Self-learning crawl (user, 2026-12-20)"
---

# K-47 Parse observations record the rule, the build and the full type, and show on the document page (#1651)

- **Do:** processing §3.5 *Observations*, data-model `ParseObservations` and admin design §4.5
  (`GET /api/documents/{id}`) as changed on 2026-12-20 (`proposals/self-learning-crawl.md`, finding 8).
  - **A migration:** `DocumentType` and `Strategy` widen to `varchar(255)` (today cut to 30 characters,
    `ParseObservations.cs:33-34`: every OOXML type reads `application/vnd.openxmlformats`); new
    `ParseRule varchar(200) NULL` and `ParserBuild varchar(100) NULL`; the index on (`Domain`, `PathPattern`,
    `DocumentType`) gains `Classification` in front, and a new one on (`DocumentId`, `ObservedAt`) serves the document
    page.
  - **The writer** (`ParseObservations.Create`, `DocumentIngest.cs:334-338`): the applied rule from
    `ParsedDocument.ParseRule` (`ParserRoute.cs:116`, `:245`; `default@…` included, null for HTML and text), the
    parser's `build` from its result (`src/Kalla.Worker.Processing/Parsing/ParserContract.cs`), and `Metrics.tables`,
    the sum of the pages' `table_count`, which `ParserRoute` carries to the parsed pages (today dropped, `:425-432`).
  - **`reprocess-document`** writes its row where its segment ends in the embed hand-off (the `Embed` case,
    `ReprocessDocumentHandler.cs:163-167`, which sets the facts and enqueues the embed job), as `DocumentIngest` does.
  - **The unused store goes:** `PostgresParseObservationStore` and its registration
    (`PostgresProcessingStores.cs:243-262`, `EngineExtensions.cs:70`).
  - **The document page:** `GET /api/documents/{id}` returns the latest five observations, newest first (observed at,
    strategy, rule, parser build, score, metrics); the document drawer (`DocumentDrawer.vue`) shows a *Parse quality*
    section with the latest one (strategy and page shares, rule, score, OCR confidence, tables, empty pages) and the
    older ones behind a disclosure. Texts in `labels.ts`.
  - A-46's trigger reads `DocumentType IN (html, xhtml)` and keeps working. New SQL regenerates the worker's and the
    admin API's `sql-shapes.json`.
- **Paths:** `src/Kalla.Infrastructure/Persistence/**` (one migration, `IngestionContentModel.cs`),
  `src/Kalla.Domain/Entities/IngestionEntities.cs`, `src/Kalla.Worker.Processing/Processing/Persistence/**`,
  `src/Kalla.Worker.Processing/Processing/Parse/ParserRoute.cs`,
  `src/Kalla.Worker.Processing/Processing/ProcessingModel.cs` (`DocPage` carries the table count, `:88`), the
  public-surface suppressions of the removed store (`src/Kalla.Worker.Processing/PublicSurface.cs:274`, `:290`),
  `src/Kalla.Worker.Processing/Parsing/ParserContract.cs`, `src/Kalla.Worker.Engine/Engine/DocumentIngest.cs`,
  `src/Kalla.Worker.Engine/Engine/EngineStore.cs`, `src/Kalla.Worker.Engine/Engine/EngineExtensions.cs`,
  `src/Kalla.Worker.Engine/Commands/ReprocessDocumentHandler.cs`, `src/Kalla.AdminApi/Documents/DocumentEndpoints.cs`,
  `src/admin-ui/src/components/documents/**`, `src/admin-ui/src/api/**`, `src/admin-ui/src/utils/labels.ts`, the tests
  of each.
- **Done when:**
  - worker tests: a DOCX's row has its full media type; a PDF matched by `protokoll` has `ParseRule` `protokoll@…`, a
    parser build and `tables`; an HTML page's `Strategy` is whole and its `ParseRule` null; a `reprocess-document` of an
    HTML page writes a row;
  - a test against the migrated database shows the columns and both indexes;
  - the admin API's document test shows the observations, newest first; Vitest covers the drawer's section;
  - the drawer is shown in a browser on the FakeGateway stack with the demo seed (light and dark, 390 px), and the
    browser tests run locally.

  The changed test classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** processing §3.5, §8; data-model `ParseObservations`; admin design §4.5 (documents); the parser's result
  contract (`src/parser/ume_parser/models.py`, `PageSignals`).
