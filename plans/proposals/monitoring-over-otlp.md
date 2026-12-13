# Monitoring over OTLP: how Källa's metrics and alerts reach the municipal monitoring

> **Status:** **decided** (user, 2026-12-13: the recommended option of each question; Decisions "Monitoring",
> repo-and-deployment §9; item K-31). Filed by a design session from #1374 (from #995 item 7)
> and thekim1's answer on it. An item drafted in #1491 was withdrawn after its review, because it rested on a metric
> that is not emitted and changed a variable without an upgrade path. Every premise below was checked on `main`
> `8a25ed0d`. File and line references are to that commit.

## The problem

The runbook still says the backup metrics have not reached monitoring yet (`docs/runbook.md:60`, *Daily checks*), and
no document says which of Källa's metrics an operator should alert on. #1374 put forward OTLP push to the collector
that Fors already sends to. thekim1 agreed for Fors, with three conditions:

1. Källa gets its own variable: `KALLA_OTEL_ENDPOINT` and `KALLA_OTEL_TRACES_SAMPLER*`, with a fallback to
   `FORS_OTEL_ENDPOINT` only in the joined stack.
2. Sampling stays with the caller.
3. Källa ships its own example collector pipeline and does not edit Fors's.

Fors's side is merged (thekim1/fors#158: an *Alerting* section in Fors's runbook, and the gateway samples a tenth of
the traces that start there). What DoIT runs (a collector, Prometheus or an agent) is still unconfirmed. Only the
collector's exporter depends on it, so that is left to the adopter.

## What is there today

- **Export.** Every .NET service exports over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set
  (`src/Kalla.ServiceDefaults/Extensions.cs:85`, `src/Kalla.Mcp.Hosting/ServerDefaults.cs:62`).
- **One source file, two stacks.** `deploy/compose.rag.yaml` is both the standalone Compose file (its `#@alone` lines)
  and the source of the Portainer stack (`deploy/portainer/build-stack.sh` takes the `#@joined` lines). It fills each
  service's endpoint from `${FORS_OTEL_ENDPOINT:-}` and the sampler from
  `${FORS_OTEL_TRACES_SAMPLER:-parentbased_traceidratio}` and `${FORS_OTEL_TRACES_SAMPLER_ARG:-0.1}`:
  `kalla-api` at :256-259, `kalla-admin` at :353-356, `kalla-worker` at :426-429 and `kalla-mcp-kommun` at :705-707.
  In both stacks they are Fors's names.
- **Docs that name the variable.** `FORS_OTEL_ENDPOINT` is the documented switch for a standalone host in:
  - `docs/optional-components.md:17,176` (`init-deployment.sh --set FORS_OTEL_ENDPOINT=…`);
  - `docs/production-setup.md`, `docs/network-and-ports.md`, `docs/security-events.md` and `docs/how-it-works.md`;
  - the upgrade guide, which already tells 0.14 users that the `FORS_OTEL_TRACES_SAMPLER*` variables set Källa's
    sampling as well as the gateway's (`docs/upgrade-guide.md:267-269`).
- **The host firewall** opens egress to that variable's host (`deploy/host/docker-user-firewall.sh:151`).
- **A precedent for falling back to Fors's name.** `KALLA_OIDC_AUTHORITY:
${KALLA_OIDC_AUTHORITY:-${FORS_OIDC_AUTHORITY:-}}`
  (`deploy/compose.rag.yaml:87`) does it in both stacks.
- **The retired list.** A variable that stops being read goes into `KALLA_RETIRED_SET` (`deploy/compose.rag.yaml:98`)
  and into `retired_hint` in `deploy/portainer/bootstrap.sh:303`. A line can be `#@alone`, so a name is retired in
  the standalone file only.
- **Metrics emitted.** These are the alert candidates that exist, checked by grep over `src/`:
  - jobs: `rag.jobs.dead`, `rag.jobs.reclaimed`, `rag.jobs.lease_lost`, `rag.jobs.requeued` and `rag.jobs.duration`
    (`src/Kalla.Worker.Core/Jobs/JobMetrics.cs:30-34`);
  - embeddings: `rag.embed.tokens` and `rag.embed.canary_similarity`;
  - crawling: `rag.crawl.incomplete_runs`;
  - storage: `rag.partitions.default_rows`;
  - virus scanning: `rag.clamav.signature_age_hours`;
  - retrieval: `rag.retrieval.search_unavailable`;
  - tools: `rag.tools.circuit.open`;
  - `rag.egress.blocked`;
  - the gauges `rag.embed.concurrency_limit` and `rag.retrieval.hnsw_recall`, and the counter `rag.reconcile.drift`.
- **Designed but not emitted.** `rag.jobs.queued` and `rag.jobs.age` (repo-and-deployment §9, line 1130; engine design
  §17, line 1029; admin design line 2540 uses `rag.jobs.age{class=preview}` as a measure). `rag.backup.age` and
  `rag.backup.wal_archive_age` are also in that list (line 1132) and are not emitted either.
- **Health is a probe, not a metric.** The health checks (`config`, `embedding-canary`, `organisation-sync`) answer
  `/health/ready`. They are not metrics, and thekim1 keeps `/health/ready` as the load balancer's check, not a pager.
- **The backup's age** is written by `deploy/backup-postgres.sh` as Prometheus text to
  `/var/lib/kalla/backup.prom`, for node_exporter's textfile collector (`docs/backup-and-restore.md:68-80`).
  - kalla-admin already reads that file for Home's backup items, where `deploy/compose.backup.yaml` mounts it
    (`Backup:StatusFile`, `src/Kalla.AdminApi/Home/BackupStatus.cs:17`).
  - **The Portainer stack has no pgBackRest and no `backup.prom`**: "back up kalla-postgres with pg_dump or volume
    snapshots" (`deploy/portainer/compose.portainer.yaml:173-174`). There, no backup age exists to alert on.

## Questions

### Q1. The user's final word, and the endpoint's variable

OTLP push is agreed on both sides. The open part is the variable, and what happens to a standalone host that sets
`FORS_OTEL_ENDPOINT` today.

- **A (recommended).** Källa's services read `KALLA_OTEL_ENDPOINT`.
  - In the joined (Portainer) stack it falls back to `FORS_OTEL_ENDPOINT`
    (`${KALLA_OTEL_ENDPOINT:-${FORS_OTEL_ENDPOINT:-}}`), so a stack that sets only Fors's name keeps sending.
  - In the standalone file it reads only `KALLA_OTEL_ENDPOINT`. `FORS_OTEL_ENDPOINT` goes on the retired list there
    (an `#@alone` `KALLA_RETIRED_SET` line, with a `retired_hint`).
  - The upgrade guide's step is: rename the variable in `/etc/kalla/.env` and update the stack.
  - The firewall script reads `KALLA_OTEL_ENDPOINT`. These change with it:
    - `deploy/portainer/stack.env.example:44`, the stack's header comment (`compose.portainer.yaml:46-47`) and Källa's
      copy of the security-events example (`deploy/otel/collector-siem.example.yaml:5`);
    - the docs that name the variable (`network-and-ports.md`, `optional-components.md`, `production-setup.md`,
      `security-events.md` and `how-it-works.md`);
    - repo-and-deployment §9, line 1108.
  - No existing retired-list line is `#@alone`. Inside the `KALLA_RETIRED_SET: >-` block the marker is part of the
    value: `bootstrap.sh:320` drops it and `init-deployment.sh:149` reads the name. The item tests that in both stacks.
  - Why: this is thekim1's condition 1 exactly, and the upgrade path is one rename that Home's retired-variables notice
    points at.
- **B.** As A, but the standalone file falls back to `FORS_OTEL_ENDPOINT` too, as `KALLA_OIDC_AUTHORITY` does.
  - No upgrade step, and no host loses telemetry.
  - Against thekim1's "Källa standalone should not borrow Fors's names", and the fallback stays for good.
- **C.** Keep `FORS_OTEL_ENDPOINT` as the one switch and only document it. No variable change, but it refuses Fors's
  condition 1.
- **D.** Decide nothing until DoIT says what they run. Their answer changes only the collector's exporter, so waiting
  holds up the docs and the example pipeline for no gain.

### Q2. The sampler in the joined stack

Today `FORS_OTEL_TRACES_SAMPLER*` set Källa's sampling as well as the gateway's (upgrade guide line 268). thekim1's
condition 2 says that Källa's rate is Källa's, and that raising it for more gateway spans is wrong.

- **A (recommended).** Källa's services read `KALLA_OTEL_TRACES_SAMPLER` and `KALLA_OTEL_TRACES_SAMPLER_ARG`, default
  `parentbased_traceidratio` and `0.1`, with **no** fallback to Fors's names in either stack.
  - `FORS_OTEL_TRACES_SAMPLER*` then set the gateway alone.
  - The upgrade guide says that a stack which raised Källa's rate through Fors's variables sets Källa's own.
  - In the standalone file nothing reads `FORS_OTEL_TRACES_SAMPLER*` any more, so they join the `#@alone` retired
    list with the endpoint, and `init-deployment.sh --set` refuses them there.
  - Why: each service's rate is set in one place, and a change to the gateway's rate no longer changes Källa's.
- **B.** As A, but in the joined stack they fall back to `FORS_OTEL_TRACES_SAMPLER*`, as the endpoint does in Q1 A.
  One knob for both stays, which is what condition 2 warns against.
- **C.** No variable: Källa's rate is fixed at `parentbased_traceidratio` 0.1, and a deployment that needs another
  sets `OTEL_TRACES_SAMPLER*` in an overlay.
- **D.** Leave the sampler as it is (Fors's names in both stacks).

### Q3. Queue age, the alert the list most needs

`rag.jobs.queued` and `rag.jobs.age` are designed but not emitted. Without them, a stuck class (a dead parser, the
embedding queue backing up) shows only as user complaints and in the admin UI.

- **A (recommended).** kalla-admin emits them, once per export interval (a minute), from one service rather than
  every worker. Home's queue line already reads the queue there (`src/Kalla.AdminApi/Home/SetupEndpoints.cs:153-154`,
  all classes, by department), but the gauges need a query of their own.
  - Two observable gauges by class: the jobs ready now (`AvailableAt <= now()`), and how long the longest of them has
    waited since it became ready (`now() - min("AvailableAt")`). That is "ready work is not moving", which a job
    waiting out its back-off is not. Both columns are in `IX_Jobs_Ready`.
  - A rolling update's second admin reports the same value, so the docs say to alert on the maximum.
  - This is new ground: no observable gauge exists in `src/` yet (seven `CreateGauge` calls, each written by a loop).
    The capacity model gives no backlog size, only about 2.4 M job rows on a busy night
    (`archive/passes/performance-pass.md:104`). So the item measures the query on such a backlog (a to-verify row)
    before it ships at a minute.
  - Why: it is the one signal for "work is not moving".
- **B.** A separate item later. This one lists only what exists and names queue age as missing.
- **C.** Leave it to the health page (K-1). Nobody is paged outside the admin UI (#1374's rejected alternative).
- **D.** Alert on `rag.jobs.dead` and `rag.jobs.reclaimed` only. They show failures, but not a queue that silently
  does not drain.

### Q4. The backup's age

On a Compose host, `backup.prom` reaches monitoring only through node_exporter's textfile collector, which is a
second path beside OTLP. The Portainer stack has no pgBackRest at all.

- **A (recommended).** kalla-admin, which already reads `backup.prom` for Home's items
  (`BackupStatus.cs:84,97`), also emits it as gauges:
  - `rag.backup.age` and `rag.backup.wal_archive_age`, the designed names (repo-and-deployment §9), plus the status's
    age from the file's own `rag_backup_status_timestamp_seconds`, so that a dead timer shows as a growing status age
    and not as a frozen backup age. A WAL age of -1 (nothing archived yet) is not emitted;
  - the same ten-minute rule as Home (`StaleAfter`): a stale status is reported as stale;
  - only where `Backup:StatusFile` is set, so on a Compose host the textfile collector becomes optional;
  - in the Portainer stack nothing is emitted. Its decided `pg_dump` backup
  ([`portainer-restore.md`](portainer-restore.md))
    gives no age signal until that item writes one; the two items say so.

  Why: one path for every alert, built on a reader that exists.
- **B.** Keep the textfile route and document it beside OTLP. Two paths, and nothing to build.
- **C.** A collector example that scrapes node_exporter (a `prometheus` receiver) and forwards it. One path in the
  monitoring, but every adopter runs node_exporter.
- **D.** Leave backups out of this item. The runbook's daily check by hand stays.

## The item, once answered

The item is in area `deploy`, with `admin` and `worker` code if Q3 A and Q4 A are chosen:

- the variables as decided in Q1 and Q2, across `deploy/compose.rag.yaml` (both stacks), the firewall script, the
  retired list, the upgrade guide and the docs listed above;
- `deploy/otel/collector-kalla.example.yaml`, an operational pipeline (metrics and logs, by `service.name`, both
  services) beside Fors's security-events file, which stays untouched;
- an *Alerting* section in `docs/runbook.md`. It lists the metrics above with what to alert on, refers to Fors's
  runbook for the gateway's own metrics, and drops the *Daily checks* caveat where Q4 makes it obsolete;
- the gauges from Q3 and Q4, if chosen, with tests.

Done when it includes a dry check that both stacks render the variables as decided (`docker compose config` on the
standalone file and the built Portainer stack).
