- **Platform → Health** (#1366): a page for platform admins that lists every deployed part with its state, version and
  last heartbeat: kalla-api per slot, kalla-admin, each worker, the parser, the renderer and ClamAV as the workers
  report them, `kalla-mcp-kommun` when it is registered, Postgres (the last migration applied) and the AI gateway. Each
  .NET service writes its own row of `config."ServiceInstances"` every 30 seconds; a part without one for 2 minutes is
  *silent*, and instances of one service on different builds are flagged *Version mismatch*. Home shows an attention
  item when a part is unhealthy, or silent without a newer instance replacing it. Rows of gone instances are purged
  after 24 hours. Open WebUI and the proxy stay with the host's monitoring.
