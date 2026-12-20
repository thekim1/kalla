- **Monitoring over OTLP: Källa's own telemetry variables, queue and backup gauges, and an alert list** (#1374).
  Källa's services read `KALLA_OTEL_ENDPOINT` and `KALLA_OTEL_TRACES_SAMPLER`/`_ARG` (default
  `parentbased_traceidratio`, 0.1); in the Portainer stack the endpoint falls back to the gateway's
  `FORS_OTEL_ENDPOINT`, and the sampler never does, so each product's rate is its own. On a Compose host the
  gateway's `FORS_OTEL_*` are no longer read and are listed as retired. kalla-admin emits `rag.jobs.queued` and
  `rag.jobs.age` by class (the ready jobs and the longest wait since one became ready) and, where the backup overlay
  sets `Backup:StatusFile`, `rag.backup.age`, `rag.backup.wal_archive_age` and `rag.backup.status_age` by Home's
  rules. `deploy/otel/collector-kalla.example.yaml` is an example pipeline for both products' metrics and logs, and
  the runbook has an *Alerting* section.
