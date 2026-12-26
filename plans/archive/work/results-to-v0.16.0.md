# Results of the to-verify checks up to v0.16.0

The files of `plans/work/results/`, folded here unchanged when `v0.16.0` was released. History: it does not
bind; the register is [`../../to-verify.md`](../../to-verify.md).

## No item

| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 193 | **The release check for 0.15.1: recall@5 82.5%** (104 of 126; **Swedish 79.4%**, **English 85.7%**; how-to 72.4%, operator 78.9%, troubleshoot 89.5%, what-is 83.3%, who-can 100%, why 66.7%; step 0's twenty 95%), threshold 80% passed, on the release branch over `main` at `145f25d5`. As for 0.15.0: real BGE-M3 embeddings from a local Ollama behind the FakeGateway, a fresh throwaway database, 65 handbook pages, 0 failed jobs | `python3 -I scripts/evaluation/handbook/run.py --container <postgres> --out <dir> --threshold 0.80`, run `01a2a1e3-e4f5-787e-8f98-a884f643d39f` | 2026-12-23 |
