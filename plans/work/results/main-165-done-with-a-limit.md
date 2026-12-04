| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 165 | **Done, with a limit.** Open WebUI's `/api/models` keeps our `info.meta.description`, the picker shows it (`ModelItem.svelte:62, 261-268`), and capabilities stay the default (`{"builtin_tools":false}`); the merge only fills missing keys (`utils/models.py:371-388`). A workspace override with the same id replaces `info` whole (`utils/models.py:203-212`): the description is then the override's | `openwebui.spec.ts`; #791 | 2026-11-16 |
