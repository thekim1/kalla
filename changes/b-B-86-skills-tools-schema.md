- **The skills and tools schema** (B-86, #1135): one migration adds `config."Skills"`, `SkillVersions`,
  `SkillVersionFiles`, `SkillVersionLinks`, `SkillShares`, `ToolServers` (with `CK_ToolServers_Clearance`: a
  `sensitive` server runs on-prem, an `internal` one on-prem or in the EU, an external one is `public`), `Tools`,
  `ToolDefinitions`, `ToolApprovals` and `ToolDepartmentGrants`, each with the config outbox trigger (draft skill
  versions skipped); `audit."ToolCallEvents"` and `audit."ToolDefinitionObservations"`; and `AssistantVersions.Skills`
  (at most 20 links), also in the view `PublishedAssistantVersions`. kalla-admin manages the tables, kalla-api reads
  them and appends the tool audit, the worker reads none. Nothing uses them yet (B-87 onwards).
