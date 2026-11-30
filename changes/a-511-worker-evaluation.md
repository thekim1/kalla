- **The worker's evaluation and preview become the library `Kalla.Worker.Evaluation`** (#511, step 5): the retrieval
  evaluation (handler, runner, scoring, nightly schedule, set generation) and the preview (handler, stages, preflight,
  publish plan, blob sweep) move out of `Kalla.Worker` into a class library that references only `Kalla.Worker.Core`,
  `.Processing`, `.Connectors` and `.Engine` among the worker's projects, checked by the architecture test. Same
  process, image and `Kalla.Worker.dll`; nothing to do for operators.
