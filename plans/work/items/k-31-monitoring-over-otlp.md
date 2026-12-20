---
id: K-31
status: done
order: 650
waits-on: []
area: deploy
wave: "Triage proposals (user, 2026-12-13)"
---

# K-31 Monitoring over OTLP: Källa's own variables, the queue and backup gauges, an alert list (#1374) (#1606)

- **Do:** build Decisions "Monitoring" (user, 2026-12-13;
  [`../../proposals/monitoring-over-otlp.md`](../../proposals/monitoring-over-otlp.md)):
  - **The variables.** `KALLA_OTEL_ENDPOINT` fills every Källa service's `OTEL_EXPORTER_OTLP_ENDPOINT` in
    `deploy/compose.rag.yaml`. In the Portainer stack (`#@joined`) it falls back to `FORS_OTEL_ENDPOINT`.
  - **The sampler.** `KALLA_OTEL_TRACES_SAMPLER` and `_ARG` (default `parentbased_traceidratio`, 0.1) never fall
    back.
  - **The standalone file** reads no `FORS_OTEL_*`. The three names go onto its retired list: an `#@alone` line in
    `KALLA_RETIRED_SET` and a `retired_hint` in `deploy/portainer/bootstrap.sh`. The marker sits inside a block
    scalar, which no existing line does: test it in both stacks.
  - **What follows the variables:**
    - the firewall script (`deploy/host/docker-user-firewall.sh:151`) and `init-deployment.sh`;
    - `deploy/portainer/stack.env.example` and the stack's header comment;
    - `deploy/otel/collector-siem.example.yaml:5` (Källa's copy);
    - the docs that name the variable;
    - an upgrade-guide step (rename the variable; a joined stack that raised Källa's rate through Fors's sampler sets
      Källa's own).
  - **The gauges.** kalla-admin emits them once per export interval:
    - `rag.jobs.queued` and `rag.jobs.age` by class: the jobs ready now, and the longest wait since one became ready,
      read from `IX_Jobs_Ready`;
    - where `Backup:StatusFile` is set, `rag.backup.age`, `rag.backup.wal_archive_age` (not emitted at -1) and the
      status's own age from `rag_backup_status_timestamp_seconds`, by Home's ten-minute rule.

    These are the first observable gauges in `src/`.
  - **The collector and the runbook.**
    - `deploy/otel/collector-kalla.example.yaml`, an operational pipeline (metrics and logs, both products by
      `service.name`), with the exporter left to the adopter. Fors's file is not edited.
    - An *Alerting* section in `docs/runbook.md`: the metrics to alert on, the gateway's own (Fors's runbook), and
      alert on the maximum across a rolling update's two admins.
    - The *Daily checks* caveat goes where the backup gauges reach monitoring.
- **Paths:** `deploy/compose.rag.yaml`, `deploy/portainer/**`, `deploy/host/**`, `deploy/init-deployment.sh`,
  `deploy/otel/**`, `deploy/tests/**`, `src/Kalla.AdminApi/**` (the gauges), `docs/**`, `tests/Kalla.AdminApi.Tests/**`,
  `plans/work/results/k-31-<row>-<slug>.md`.
- **Done when:**
  - `docker compose config` of the standalone file and of the built Portainer stack shows the variables as decided:
    the joined fallback, no sampler fallback, and the retired names listed when set.
  - The queue query is measured on a backlog of about 2.4 M jobs: to-verify row 198, its result file
    (`plans/work/results/k-31-198-…`), and `EXPLAIN (ANALYZE, BUFFERS)` in the pull request.
  - Tests of the gauges' values (queue by class, backup from a status file, a stale status, WAL -1) pass 10 repeats.
  - The upgrade guide and the runbook are written.
  - It closes #1374. The Portainer stack has no backup gauge; K-32's backup exits non-zero on failure.
- **Waits on:** nothing.
- **Read:** #1374 with thekim1's answer; the proposal; Decisions "Monitoring"; repo-and-deployment §9; data-model §4.1;
  `src/Kalla.AdminApi/Home/BackupStatus.cs`.
