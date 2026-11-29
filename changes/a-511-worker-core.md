- **The worker's first library, `Kalla.Worker.Core`** (#511, step 1): the job contracts (handler, result, context,
  usage, gateway refusals, options, metrics, running jobs, the reaper), the plain-SQL helpers and the media types with
  their parse routes move out of `Kalla.Worker` into a class library at the bottom of the worker. Same process, image
  and `Kalla.Worker.dll`; nothing to do for operators. An architecture test checks which worker assemblies each may
  reference.
