- **Agent runs are measured and the injection fixtures run in CI** (B-94, part 4): `rag.agent.runs` counts runs by
  outcome (`answered`, `limit_calls`, `limit_time`, `limit_cost`, `error`, `cancelled`), level and client kind, with
  per-run steps, calls, duration and estimated cost, held-back text that was discarded, repeated calls and
  `rag.skills.mode`; the deterministic prompt-injection fixtures of tools design §11.3 run with the backend tests.
