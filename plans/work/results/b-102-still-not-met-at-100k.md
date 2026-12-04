| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 102 | **Still not met at 100k chunks in one scope (from row 5).** The frequent-term part is fixed: K for queries whose other terms are rare is now 61–65 ms p95, down from 424–614 ms. A topic term in 10–30 % of the chunks keeps K at 60–95 ms, so K + V + H+D is over 100 ms at this size. Pilot collections of a few thousand chunks stay within budget. | Row 5; #248 | 2026-11-01 |
