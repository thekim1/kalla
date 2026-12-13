# Finished queue items up to v0.14.1


The finished items of `plans/work/items/`, moved here unchanged (but for the heading, as `### [x]`) when `v0.14.1` was
released (2026-12-13). History: it does not bind. An item is found by its ID (`K-20`); `plans/work/items/` holds only
open and waiting items.

### [x] A-51 The frontier releaser (connectors §6.3) (#1470)

- **Do:** `FrontierReleaser` (`PeriodicTimer` 1 s, one leader by `pg_try_advisory_xact_lock`, no in-memory state the
  next tick needs): per host with `pending` entries whose `NextAllowedAt` is within 2 s, not paused or blocked, release
  `max(0, ⌈rate × 2 s⌉ − released-but-unfinished)` as `fetch` jobs spaced by the host interval, entries with a
  removal-check claim of an open run first (§6.2), then manual runs, then depth, then `ClaimedAt`; the night window
  per run (§6.5); `rag.crawl.releaser.duration`. It replaces §6.0's per-source top-up (`Crawl:FetchBatchPerHost`
  retired: on the retired list and in the upgrade guide if a deployment sets it). **Since A-50** (#1416, its design
  deviations 1 and 2): the releaser releases frontier rows (`CrawlFrontier.State`, the URL's request), and one `fetch`
  job per URL serves every open claim of it, as §6.2 step 4 says; A-50's interim of one job per claim that waits on the
  URL's request lease (`fetch.shared_wait`) goes, and so does `CrawlClaims.State` if nothing but the per-source top-up
  reads it; the finalizer reads it too (`IdleRunsSql` in `Runs.cs`: a run with a claim out of `idle` is not idle), and
  so does the admin's run progress (`RunProgress.cs`), so either they move to another signal or the state stays (say
  which). The order reads the claims (removal check, manual run, `Depth`, `ClaimedAt`). **To settle with one job per
  URL** (or take as a listed design deviation): the run accounting, since `IdleRunsSql` counts a run busy only by jobs
  with its `RunId`, so a run whose claims another run's job serves looks idle while that job runs; the job's identity,
  since §6.2 step 3's `DedupKey` is per source (`fetch:{sourceId}:{urlHash}`, `JobDedupKeys.FetchUrl`) and
  `FetchPayload` carries one `SourceId` and `RunId`; and the night window per run (§6.5) when one URL's open claims
  belong to runs with different windows or triggers.
- **Paths:** as A-50, plus `deploy/**` and `docs/**` for a retired key.
- **Done when:** a 10,000-URL fixture crawl never holds more than ⌈rate × 2 s⌉ released fetches per host; the slot
  statement still sends one request per interval with two sources and a preview on the host; removal checks go
  first, then a manual run's URLs; two sources' open claims of one URL are served by one `fetch` job; a traversal
  outside its window releases nothing and shows "waiting for crawl window".
- **Waits on:** A-50.
- **Read:** connectors §6.3–§6.6; engine §9.6.

### [x] K-20 A release reuses the previous `kalla/postgres` image when nothing it is built from changed (#1469)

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
