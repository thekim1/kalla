| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 134 | **Done, without a negative control.** Three turns (a message, a regeneration, a stopped follow-up) gave exactly three `chat-answer` calls in kalla-api's records: no title, tag or follow-up request reached a model. Each generator returns at its `task.*.enable` check before any model call (`routers/tasks.py:147, 220, 287`). Generation switched on was not run for comparison | `openwebui.spec.ts`; #791 | 2026-11-16 |
