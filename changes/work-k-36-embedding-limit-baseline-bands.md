- **The adaptive embedding limit compares like with like** (#1421): the worker now keeps its embedding calls'
  per-minute p95 and its 24-hour baseline in three bands by the call's input count (1–8, 9–32, 33–64), and a minute is
  slow only when a band with calls that minute is above twice its own baseline. A minute of small calls no longer makes
  full batches read as overload, so the limit (`rag.embed.concurrency_limit`) no longer sits near 1 under normal load.
