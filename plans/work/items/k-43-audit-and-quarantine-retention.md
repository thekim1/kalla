---
id: K-43
status: done
order: 770
waits-on: []
area: admin
wave: "Issue triage (user, 2026-12-20)"
---

# K-43 The audit log and quarantined files are kept as their settings say; the preview budget leaves the page (#1601) (#1635)

- **Do:** three settings are saved but nothing reads them (#1601). The user chose on 2026-12-20 to apply two and take
  the third off the page.
  - **The audit log's retention** (data-model §8, `audit.*`): `audit.rag_retention_audit_step(batch)`, a
    `SECURITY DEFINER` step function in a new migration, as `config.rag_retention_config_step` is
    (`20261030170604_AdminSessions.cs`): owner the migrator, `SET search_path = pg_catalog, pg_temp`, `EXECUTE` for
    `kalla_admin` only. It deletes rows of `audit."AuditLog"`, `"ToolCallEvents"` and `"ToolDefinitionObservations"`
    older than `Settings.AuditRetentionDays` in batches, does nothing while the value is null (kept for ever), and
    enforces the minimum of 90 days inside the function. Each run that deleted rows writes one `audit."AuditLog"` entry
    as actor `system:retention`. `RetentionService` runs it after the chat step, under an advisory lock of its own,
    `0x5241_4730_0016` (0x14 and 0x15 are taken; the list in `RetentionService`'s remarks is brought up to date).
    `ToolDefinitions.ObservationId` (no foreign key) may then name a purged observation; the drift check reads only the
    last 24 hours (`DefinitionDriftMonitor`). The `EXECUTE` grant goes into the three role scripts beside the config
    step's.
  - **Quarantined files' retention** (data-model §8, `content."QuarantinedFiles"`): `DocumentIngest` passes
    `Settings.QuarantineRetentionDays` to `QuarantineRecord.For`, read through `EngineSettings` (which gains it), so a
    new row's `PurgeAfter` follows the setting. Rows already written keep theirs.
  - **The preview budget:** `Settings.PreviewMaxUsd` stays a column (engine design §11), but the Settings page no longer
    shows it, and the handbook no longer names it, until a preview runs an LLM stage. Its field, label and hint go from
    `labels.ts` and the page's schema. The API keeps reading and writing it, so a later item only shows it again.
  - The two applied settings' hints and the handbook drop "saved but not applied yet"
    (`python3 -I scripts/handbook/generate.py`).
- **Paths:** `src/Kalla.Infrastructure/Persistence/Migrations/` (one new migration);
  `src/Kalla.AdminApi/Settings/RetentionService.cs`; `src/Kalla.Worker.Engine/Engine/DocumentIngest.cs`,
  `src/Kalla.Worker.Engine/Engine/EngineSettings.cs`,
  `src/Kalla.Worker.Connectors/Connectors/Malware/QuarantineRecord.cs`; `src/admin-ui/src/utils/labels.ts`,
  `src/admin-ui/src/platform/SettingsView.vue` (and the Settings schema, with their specs); `handbook/` (regenerated,
  and `handbook/pages/audit.md`, `handbook/pages/platform-settings.md`); `deploy/postgres/app-roles.sql`,
  `deploy/kubernetes/base/app-roles.sql`, `deploy/portainer/compose.portainer.yaml` (the `EXECUTE` grant);
  `handbook/reference/settings.md` (regenerated); the tests of each, `tests/Kalla.IntegrationTests/DatabaseRoleTests.cs`
  included.
- **Done when:**
  - **The audit step:** a test against the migrated database deletes an audit row older than the setting, keeps a newer
    one, and keeps both while the setting is null. The run writes one `system:retention` entry. `kalla_admin` can
    execute the function and cannot delete from `audit.*` directly.
  - **The quarantine setting:** a worker test shows a quarantined upload's `PurgeAfter` following
    `Settings.QuarantineRetentionDays`.
  - **The page:** Vitest shows the Settings page without the preview budget, and the handbook check passes.
  - The changed test classes pass 10 repeats. The admin UI change runs the browser tests locally, as AGENTS.md asks.
- **Waits on:** nothing.
- **Read:** #1601; data-model §1 (the roles), §8; engine design §11 (the preview); `RetentionService` and the config
  step's migration.
