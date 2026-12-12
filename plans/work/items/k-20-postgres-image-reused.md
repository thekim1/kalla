---
id: K-20
status: ready
order: 610
waits-on: []
area: ci
wave: "Postgres image reused (user, 2026-12-12; #1469)"
---

# K-20 A release reuses the previous `kalla/postgres` image when nothing it is built from changed (#1469)

- **Do:** in `release.yml` (and `scripts/ci/release-images.sh`, which builds the four images), decide before the build
  whether `images/postgres/**` or `deploy/pgbackrest/pgbackrest.conf` changed between the previous release's tag (the
  newest `v*` tag below the one being released; a dry run compares with the newest tag) and the release commit. When
  nothing changed, skip the `kalla/postgres` build and write the previous release's `KALLA_POSTGRES_IMAGE` (its tag and
  digest, read from that release's `images.env` asset or the `deploy/portainer/compose.portainer.yaml` default at the
  tag) into the new `images.env`, so the stack file, the bundle and the Portainer template keep it; the image tests, the
  Portainer boot and the upgrade boot run against that reference as they do against a new one, and its SBOM is taken
  again from it. When something changed, build as today. A `workflow_dispatch` input `rebuild_postgres` forces a build.
  The release notes' image section says *unchanged from vX.Y.Z* or *new* for the database image, and only *new* tells
  the operator that updating the stack restarts the database (`docs/upgrade-guide.md`, `docs/zero-downtime-updates.md`,
  the release-notes template). Design: `plans/platform/repo-and-deployment.md` §5.2, §7.3; Decisions "Postgres hosting".
- **Paths:** `.github/workflows/release.yml`, `scripts/ci/release-images.sh` and their tests (`scripts/ci/tests/**` if
  the step's logic moves into a script, which is the testable form), `docs/zero-downtime-updates.md`,
  `docs/upgrade-guide.md`'s instructions (not its *Unreleased*: a `changes/` note), the release-notes template.
- **Done when:** a release dry run with no change under the two paths writes the previous release's
  `KALLA_POSTGRES_IMAGE` unchanged, builds no Postgres image, and its upgrade boot from the previous release leaves the
  `kalla-postgres` container's start time unchanged; a dry run with a change to `images/postgres/Dockerfile` (a branch
  made for the test) builds a new one; a script test covers both cases and the forced rebuild; the release notes of
  each case say which.
- **Waits on:** nothing.
- **Read:** repo-and-deployment §5.2, §7.2, §7.3, §8.1; #1469.
