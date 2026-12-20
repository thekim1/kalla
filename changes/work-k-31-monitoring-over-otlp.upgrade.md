- **Telemetry has Källa's own variables** (#1374). On a Compose host, rename `FORS_OTEL_ENDPOINT` to
  `KALLA_OTEL_ENDPOINT` in `/etc/kalla/.env` (`sudo ./deploy/init-deployment.sh --set KALLA_OTEL_ENDPOINT=<collector>`,
  then delete the `FORS_OTEL_ENDPOINT` line), and the same for `FORS_OTEL_TRACES_SAMPLER` and
  `FORS_OTEL_TRACES_SAMPLER_ARG` if you set them (`KALLA_OTEL_TRACES_SAMPLER`, `KALLA_OTEL_TRACES_SAMPLER_ARG`); then
  `docker compose --env-file /etc/kalla/.env up -d --wait`, and with `--hardened`
  `sudo systemctl start rag-firewall.service`. Until then the services send no telemetry, the host firewall no longer
  opens the collector's port, and kalla-bootstrap's checklist and Home name the old variables as no longer read. In a
  Portainer stack nothing has to change for the endpoint: Källa's services still use `FORS_OTEL_ENDPOINT` while
  `KALLA_OTEL_ENDPOINT` is unset. A stack that raised Källa's trace rate through `FORS_OTEL_TRACES_SAMPLER` or
  `FORS_OTEL_TRACES_SAMPLER_ARG` sets `KALLA_OTEL_TRACES_SAMPLER` or `KALLA_OTEL_TRACES_SAMPLER_ARG` instead: the
  gateway's variables now set the gateway's rate alone. Then set up the alerts the runbook lists under *Alerting*.
