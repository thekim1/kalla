---
id: K-1
status: ready
order: 600
waits-on: []
area: admin
wave: "Health page (user, 2026-12-04; #1366)"
---

# K-1 Platform → Health: every deployed part, its state and its version (#1366)

- **Do:** build [`../../proposals/health-page.md`](../../proposals/health-page.md), *The design* 1 to 5. A big item
  ([`../../proposals/big-item-prs.md`](../../proposals/big-item-prs.md)); until its CI changes are in, one draft pull
  request with one commit per part (shape C), reviewed per part commit at the end:
  - **p1 Heartbeats:** the `ServiceInstances` table (migration, grants: each role writes only its own rows), a writer
    in `Kalla.ServiceDefaults` that every .NET service runs every 30 s (role, slot, instance, `BuildVersion`,
    `StartedAt`, `LastHeartbeatAt`, readiness check results: name, status, a short description, no secrets or
    exception text), the worker's checks for the parser, the renderer and ClamAV, and the nightly purge of rows silent
    for 24 hours.
  - **p2 The page:** the admin API read (platform admins only; the gateway's version and last context read, Postgres's
    schema version and last migration, `kalla-mcp-kommun`'s last connection test or drift poll joined in), the page
    *Platform → Health* (rows, states *healthy*/*degraded*/*unhealthy*/*silent* at 2 minutes, the version-mismatch
    flag, the line about Open WebUI and the proxy), Home's attention item, the handbook page.
- **Paths:** `src/Kalla.ServiceDefaults/**`, `src/Kalla.Infrastructure/Persistence/**` (migration, model),
  `deploy/postgres/app-roles.sql` and the regenerated `deploy/portainer/compose.portainer.yaml`, the worker's health
  checks, `src/Kalla.AdminApi/**` (endpoint, `AdminEndpoints.cs`), `src/admin-ui/src/**` (page, route, Platform menu,
  `labels.ts`, Home), `handbook/**`, `contracts/admin/v1/`, the design lines in `plans/platform/data-model.md` and
  `plans/admin/design.md` (written by a design branch first, or listed as design deviations).
- **Done when:** on the FakeGateway stack every service's row appears within a minute with its version and checks;
  stopping the worker turns it *silent* after 2 minutes and Home shows the attention item; two kalla-api slots on
  different builds show the mismatch flag; a department admin gets 403 from the API and no menu entry; a row silent
  for more than 24 hours is gone after the purge; the page shown in a real browser at desktop and mobile widths; the
  browser tests, the handbook checks and the AdminApi contract and permission tests green.
- **Waits on:** nothing.
- **Read:** the proposal; data-model §1.1, §2.2 (`WorkerInstances`); admin §5.10 (Platform menu); engine §5.2 (worker
  registration); Fors's admin UI `OpsHealth` for the layout (adapt, don't copy).
