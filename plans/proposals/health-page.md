# A health page: every deployed part, its state and its version

> **Status:** **decided, done** (K-1, #1586; design lines in data-model and admin §5.10) (user, 2026-12-04, four answers
> under *Decided*). Filed by the main session from #1366 (`thekim1`, 2026-12-03, at the user's request after the
> versions under *Your access*). The work is item [`K-1`](../work/items/k-1-health-page.md). The facts under *What
> exists* were checked against `main` 1b2e3362.
> **Scope:** a platform-admin page in the admin UI that shows each deployed part of Källa, whether it is healthy and
> which version it runs, as Fors's *Operations* page does (`OpsHealth`: components and `versions: { adminApi, gateway,
> schema }`).

## What exists

- **Health endpoints.** Every .NET service maps `/health/live`, `/health/ready` and `/version`
  (`Kalla.ServiceDefaults`, `HealthEndpoints.cs`). The ready checks: `config` (every service), `shutdown` (every
  service), `organisation-sync` (kalla-admin), `clamav` and `embedding-canary` (the worker), and the tool credential's
  check where the tool hub runs.
- **Worker heartbeats.** Workers register in `content."WorkerInstances"` (data-model §2.2: `InstanceId`,
  `BuildVersion`, `StartedAt`, `LastHeartbeatAt`, `Classes`), every 10 s; job leases point at it (`LeaseOwner`). The
  Pipelines page reads the live instances.
- **Admission.** Each role's admitted build is in `public.kalla_service_fences` (`ServiceAdmission.cs`), which the
  services cannot read.
- **The gateway's version** comes from Fors's context and is stored in `GatewayFeatures.Version` (#1367).
- **Home's Health section** shows runs per department, the job queue and the organisation and model syncs; no
  per-part state and no versions.
- **Reachability.** kalla-admin cannot reach the parser, the renderer, ClamAV or the worker (internal networks it is
  not on); only the worker reaches the first three.

## The design

1. **Each service reports in; nobody polls across networks.** Every .NET service (kalla-api and its b slot,
   kalla-admin, each worker) writes one row of a new table `ServiceInstances` every 30 s: role, slot, instance id,
   `BuildVersion`, `StartedAt`, `LastHeartbeatAt`, and its readiness checks' results (name, status, a short
   description; no secrets, no exception text). The worker adds the parser, the renderer and ClamAV as checks of its
   own, since it alone reaches them. A role writes only its own rows (the grant and a row rule on the role).
   `WorkerInstances` stays the worker's lease table and is not merged into it.
2. **Platform → Health**, a platform-admin page. One row per part: kalla-api (per slot), kalla-admin, each worker
   instance, the parser, the renderer and ClamAV (as the worker reports them), `kalla-mcp-kommun` when registered (the
   tool hub's last connection test or drift poll), Postgres (schema version, the last migration) and the AI gateway
   (version, the last context read). Each row: instances, version, state (*healthy*, *degraded*, *unhealthy*,
   *silent*) and when it was last seen. *Silent:* no heartbeat for 2 minutes. *Version mismatch:* the instances of one
   role report different versions (during or after a rolling update), flagged on the row. A line under the table says
   that Open WebUI and the proxy are not on it and are watched by the host's monitoring.
3. **Home:** an attention item for platform admins when a part is *unhealthy* or *silent*, linking to the page.
4. **Retention:** rows of instances that are gone stay 24 hours (shown *silent*), then the nightly purge removes
   them.
5. **No new monitoring API:** `/health/ready` already serves an external monitor.

## Decided

The user, 2026-12-04 (the question tool, the recommended option each time):

- **A new `ServiceInstances` table** that every service writes, each role only its own rows; `WorkerInstances` stays
  as the worker's lease table, so the job path is untouched. (Not chosen: growing `WorkerInstances`, a table per
  service, kalla-admin polling each part.)
- **Platform admins only** see the page, as Fors's *Operations* page. (Not chosen: department admins read-only, a
  summary on Home for everyone, a summary API.)
- **Gone instances are kept 24 hours.** (Not chosen: 7 days, until the next release, the latest per role only.)
- **Open WebUI and the proxy are left out**, with a line on the page. (Not chosen: a probe from kalla-api, static rows
  without state, a reporter sidecar.)

## Left to the item

- The table's schema and grants, by data-model §1.1's owner rules (three roles write one table).
- The page's place in the Platform menu (admin §5.10) and its labels, in `labels.ts`; the handbook page with it.
