---
id: K-30
status: ready
order: 650
waits-on: []
area: deploy
wave: "Issue triage (user, 2026-12-12)"
---

# K-30 Källa's metrics and logs reach the municipal monitoring over OTLP, with variables of its own (#1374)

- **Do:** Decisions "Monitoring" (user, 2026-12-11, with Fors's three conditions):
  - **Variables of Källa's own:** `KALLA_OTEL_ENDPOINT`, `KALLA_OTEL_TRACES_SAMPLER` and
    `KALLA_OTEL_TRACES_SAMPLER_ARG` fill the services' `OTEL_*` values. In the joined Portainer stack they fall back to
    `FORS_OTEL_ENDPOINT` and Fors's sampler values; the standalone file (`#@alone`) names no `FORS_*` variable. Each
    has a default (empty endpoint, `parentbased_traceidratio`, `0.1`), so no deployment has to set one (Decisions
    "Deployment values across releases").
  - **An example collector pipeline of Källa's own**, `deploy/otel/collector-metrics.example.yaml`: operational
    metrics and logs by `service.name`, the exporter left to the adopter (OTLP onward, or the collector's Prometheus
    exporter for a scrape). Fors's `collector-siem.example.yaml` is not edited.
  - **The operator page:** how to turn it on, and what to alert on: the readiness checks, queue age (`rag.jobs.age`),
    crawl errors, `rag.embed.*`, the backup's age, and the gateway's metrics that Fors's runbook lists under
    *Alerting*. The alert rules live in the monitoring system, not in Källa. Sampling stays with the caller: the
    page says not to raise Källa's rate to get more gateway spans.
- **Paths:** `deploy/compose.rag.yaml`, `deploy/portainer/**` (the template, the regenerated stack, the bootstrap's
  variable list), `deploy/kubernetes/**`, `deploy/otel/**` (the release bundle already ships the folder),
  `docs/runbook.md`, `docs/network-and-ports.md`, `docs/production-setup.md`, `docs/upgrade-guide.md` through
  `changes/<branch>.upgrade.md`, `handbook/**` where generated from the docs.
- **Done when:** `deploy-checks` green with the new variables; a stack started with `KALLA_OTEL_ENDPOINT` pointing at
  a collector running the example file shows metrics and logs of every .NET service arriving, and the same stack
  without it exports nothing; the joined stack with only `FORS_OTEL_ENDPOINT` set behaves as today; the docs name the
  variables and the alert list with no project vocabulary. What DoIT runs (a collector, Prometheus or an agent) is
  added to the page when it is known; the item does not wait for it. Closes #1374.
- **Waits on:** nothing.
- **Read:** #1374 (thekim1's answer); Decisions "Monitoring", "Deployment values across releases"; repo-and-deployment
  §9; `docs/security-events.md`; Fors's runbook, *Alerting* (thekim1/fors#158).
