---
id: K-29
status: done
order: 640
waits-on: []
area: parser
wave: "Issue triage (user, 2026-12-12)"
---

# K-29 Docling after 2.151.1: evaluate the table headers and the OCR text, then bump or pin (#1373) (#1536)

- **Do:** Dependabot's bump of docling-slim past 2.151.1 changed what the parser produces (#1373): the licence fixture's
  table lost its row headers as header cells, and the scanned goldens' OCR text fell below the 0.98 bar. The user's
  decision (2026-12-11): evaluate first. Read docling's release notes from 2.152 on; convert the licence fixture and the
  scanned pages under 2.151.1 and under the newest release and compare the tables' header cells and the OCR text block
  by block. If the new output is an improvement, take the bump with the test and the goldens updated, and say what
  dropped row headers mean for how a table is chunked. If it is a regression, keep 2.151.1 and tell Dependabot to ignore
  docling's minor releases until a fixed one, with the reason in `dependabot.yml`. transformers' patch release comes
  with the next group bump. Dependabot's #1432 stays held until this is done.
- **Paths:** `src/parser/**` (`pyproject.toml`, `uv.lock`, tests, goldens), `tests/fixtures/**` and the contract
  goldens, `.github/dependabot.yml`, `plans/work/results/k-29-197-<slug>.md` (to-verify row 197).
- **Done when:** the comparison is recorded (the two versions' header cells and OCR text for each fixture, with the
  verdict); `docker build --target test src/parser` and the parser contract tests pass on the version kept; with a bump,
  `2.152.0`'s skip line in `dependabot.yml` goes; #1432 is closed or merged accordingly. Closes #1373.
- **Waits on:** nothing.
- **Read:** #1373, #1346, #1268; parser design §3 (format routing) and §7.3 (the response, its tables); the processing
  design on chunking tables; `HANDOVER.md`, *This machine* (parser work with the local uv).
