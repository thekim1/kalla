# Results of the to-verify checks up to v0.15.1

The files of `plans/work/results/`, folded here unchanged when `v0.15.1` was released. History: it does not
bind; the register is [`../../to-verify.md`](../../to-verify.md).

## No item

| Row | Result | Evidence (command, output, PR) | Date |
|---|---|---|---|
| 193 | **The release check for 0.15.0: recall@5 82.5%** (104 of 126; **Swedish 79.4%**, **English 85.7%**; how-to 75.9%, operator 73.7%, troubleshoot 89.5%, what-is 83.3%, who-can 100%, why 66.7%; step 0's twenty 90%), threshold 80% passed, on the release branch over `main` at `552616eb`. As for 0.14.0: real BGE-M3 embeddings from a local Ollama behind the FakeGateway, a fresh throwaway database, 65 handbook pages, 0 failed jobs | `python3 -I scripts/evaluation/handbook/run.py --container <postgres> --out <dir> --threshold 0.80`, run `01a29fb4-b9b5-7b24-b294-66844b35fb71`; #1686 | 2026-12-22 |
