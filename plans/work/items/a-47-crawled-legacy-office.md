---
id: A-47
status: done
order: 110
waits-on: [A-44]
area: parser
wave: "P2 wave 3: ingestion breadth"
---

# A-47 Crawled legacy Office and RTF (Decisions "Parser"; postponed Z1) (#1405)

- **Do:** crawled and URL-list `.doc`, `.xls`, `.ppt` and `.rtf` no longer end `http.format_deferred`: they are
  downloaded and sent to the parser's LibreOffice route as uploads are (parser §4), with the same limits and error
  codes; the detect stage lets them through. `.eml` and `.msg` stay deferred until A-48.
- **Paths:** `src/Kalla.Worker*/**`, `src/parser/**` and `contracts/parser/**` only if the parser refuses them by
  origin, `tests/Kalla.Worker.Tests/**`, `tests/fixtures/**`.
- **Done when:** a crawl of a fixture host serving one file of each type indexes all four with their converted text and
  the legacy media type; an `.eml` still ends `http.format_deferred`; the parser's legacy tests unchanged.
- **Waits on:** A-44.
- **Read:** Decisions "Parser"; parser §3, §4; connectors §9.2; postponed Z1.
