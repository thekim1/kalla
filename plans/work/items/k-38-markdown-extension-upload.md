---
id: K-38
status: ready
order: 720
waits-on: []
area: admin
wave: "Triage proposals (user, 2026-12-13)"
---

# K-38 Uploads take the `.markdown` extension (SA-13)

- **Do:** gap SA-13 (`plans/cases/support-assistant/06-gaps.md`; user, 2026-12-13): `UploadEndpoints.Allowed`
  (`src/Kalla.AdminApi/Sources/UploadEndpoints.cs`) gains `.markdown`. The worker's `FileTypeSniffer` already maps it
  to `text/markdown` (`:278`); its extension table (`:310`) gains it too. The admin UI's upload picker takes it from
  the allowed list. The handbook's upload page and the case page's SA-13 follow, and SA-13 is marked done.
- **Paths:** `src/Kalla.AdminApi/Sources/**`, `src/Kalla.Worker.Connectors/Connectors/Uploads/**`, `src/admin-ui/src/**`
  (if it lists extensions), `handbook/**`, `tests/**`; the case page's SA-13 line
  (`plans/cases/support-assistant/06-gaps.md`, as this item's result).
- **Done when:** a test uploads a `.markdown` file, which is accepted and read as Markdown like `.md`. The changed
  classes pass 10 repeats.
- **Waits on:** nothing.
- **Read:** `06-gaps.md` SA-13; connectors §9.2.
