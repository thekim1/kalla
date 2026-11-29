- **The worker's engine becomes the library `Kalla.Worker.Engine`** (#511, step 4): the pipeline engine (sync, fetch,
  parse and embed handlers, runs, the index writer, the scheduler, the reconciler, the drift sweep, HNSW index health)
  and the command kinds move out of `Kalla.Worker` into a class library that references only `Kalla.Worker.Core`,
  `.Processing` and `.Connectors` among the worker's projects, checked by the architecture test. The preview and
  evaluation are registered by the host, no longer by the engine. Same process, image and `Kalla.Worker.dll`; nothing to
  do for operators.
