- 2026-12-11, user (main session, on #1374; Fors's answer by thekim1 the same day): Källa's metrics and logs reach the
  municipal monitoring by OTLP push to a collector, not by a scrape of each service, a host agent or the health page
  alone. Källa gets variables of its own (`KALLA_OTEL_ENDPOINT`, `KALLA_OTEL_TRACES_SAMPLER*`; `FORS_OTEL_*` only as
  the joined stack's fallback), sampling stays with the caller, and Källa ships its own example collector pipeline.
  New Decisions entry "Monitoring"; item K-30.
