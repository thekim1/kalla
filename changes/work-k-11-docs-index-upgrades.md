- **The documentation index, the introduction and the upgrade pages** (K-11): `docs/README.md` (new) lists every page
  by reader (overview, install, run it, admin and compliance, develop) with the reading paths and the page template
  for writers; Help leaves it out. `docs/introduction.md` describes the platform as of 0.13.0 (skills and tools,
  `/mcp`, the admin assistant, Help, e-mail ingestion, site-profile learning, the renderer), every service of
  `deploy/compose.rag.yaml` with its profile, and where the project stands. `docs/upgrade-guide.md` starts with the
  procedure every upgrade uses (*Upgrade procedure (Compose host)*, *Image pins* with `KALLA_MCP_KOMMUN_IMAGE`,
  *Superuser steps*, *Change types*, *Rolling back*), then the release sections, unchanged; the doctor's
  `--env-file` sentence says what `deploy/doctor.sh` reads. `docs/zero-downtime-updates.md` follows the upgrade
  procedure, runs `docker compose up -d` after `rolling-update.sh` for the profile services, and points to the upgrade
  guide for the releases that can't roll. The root README's docs list follows the index; the website lists the
  quick start under *Deploy* and the CI runner under *Develop*, and no longer the test host.
