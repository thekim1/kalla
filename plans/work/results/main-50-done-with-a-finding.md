| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 50 | **Done, with a finding.** For two completions and a regeneration every Open WebUI answer id equals an `ExternalMessageId` in kalla-api, and the regeneration does not duplicate its user message (`main.py:1835-1847`, `utils/headers.py:141`). **Finding:** `ParentMessageId` is never written (no code sets it; every row NULL), against chat design §11.4 (#792) | `openwebui.spec.ts`; #791 | 2026-11-16 |
