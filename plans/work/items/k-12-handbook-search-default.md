---
id: K-12
status: done
order: 65
waits-on: []
area: admin
wave: "Handbook search on (user, 2026-12-04; #1386)"
---

# K-12 The handbook search on by default, and the frame says why when it is not listed (#1402)

- **Do:** as admin design §19.1 *Setting* and §19.3 *Not listed, the frame says why* say: the default of
  `Settings.AdminAssistant.Handbook` becomes `on` where the group has no value (`AdminAssistantConfig`,
  `AdminAssistantHandbook`, the request default in `AdminAssistantSettings.cs`; a stored `off` stays off), and the
  settings form shows it so; `HandbookSearch.IsAvailableAsync` gives a reason (off, no embedding profile, no live
  content) and the agent loop's frame (`AdminAgentLoop.cs`, `Frame`) adds the off line or the unavailable line while
  `search_handbook` is not listed (English frame text, as the rest of the frame). Tests: the default (an empty group
  is on, a stored `off` is off), the frame line per reason, and the tool still not listed when off. The handbook's
  settings page file (`handbook/pages/platform-settings.md`, the admin assistant part) and the generated settings
  reference follow (`scripts/handbook/generate.py`). A release note, and an upgrade note: a deployment that never
  saved the setting gets the search on after the upgrade.
- **Paths:** `src/Kalla.AdminApi/AdminAssistantSettings.cs`, `src/Kalla.AdminApi/HandbookSearch.cs`,
  `src/Kalla.AdminApi/AdminAgentLoop.cs`, `src/admin-ui/src/platform/AdminAssistantSettingsForm.vue` (and its spec),
  `tests/Kalla.AdminApi.Tests/**`, `handbook/pages/**`, `handbook/reference/**` (generated), `changes/`.
- **Done when:** on the FakeGateway stack with a fresh database, the assistant lists `search_handbook` without the
  setting saved; with the setting off, a question about how the platform works gets an answer that says the search is
  switched off and where to switch it on; the tests above pass (`Kalla.AdminApi.Tests`, the admin UI's vitest).
- **Waits on:** nothing.
- **Read:** admin design §18.5, §19.1, §19.3; Decisions "Handbook"; #1386.
