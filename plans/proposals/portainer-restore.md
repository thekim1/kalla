# A tested backup and restore for the Portainer stack

> **Status:** **open, four questions for the user** (below). Filed by a design session from #1379. The user decided
> on 2026-12-13 to do the Portainer stack first and to test it. An item drafted in #1491 was withdrawn after its
> review, because it named `pg_dump` alone and left out the keys, the uploads and the gateway's database. Every premise
> below was checked on `main` `8a25ed0d`; file and line references are to that commit.

## The problem

The Portainer stack, which is the gateway and Källa as one stack, has no backup and no restore. The docs tell the
operator to "back up `kalla-postgres` with `pg_dump` or volume snapshots" and say "there is no restore procedure for a
Portainer stack yet" (`docs/portainer.md:342-348`, `docs/backup-and-restore.md:12-15`). No commands are given, and no
test restores anything. A restore that has never been run is a guess.

## What is there today

- **No WAL archiving and no backup service.**
  - `kalla-postgres` runs with `archive_mode=off` (`deploy/portainer/compose.portainer.yaml:578-579`).
  - Without `KALLA_BACKUP_TARGET`, `kalla-bootstrap` writes no pgBackRest settings (`:1486-1490`).
  - `deploy/compose.backup.yaml`, the timers and `backup-uploads.sh` are Compose-only.
  - The stack runs no scheduler of its own, and Portainer offers none.
- **State, by volume** (`compose.portainer.yaml:2937-2966`):
  - Källa: `kalla-postgres-data`, `kalla-blobs`, `kalla-secrets`, `kalla-certs`, `kalla-config` and
    `kalla-openwebui-data`.
  - The gateway: `postgres-data` (database `gatewaydb`), `fors-secrets`, `fors-certs`, `fors-config` and
    `integration-secrets`.
  - Redis keeps nothing on disk. There is no Keycloak in the stack.
- **The keys.** `deploy/escrow-keys.sh` saves the 12 files a restored database needs and that no backup holds: the
  key pepper, the blob master keys, the role passwords, the conversation-id keys, `data-protection.pfx` and the CA
  (`:3-11`).
  - Without them the restored data is unusable: no key verifies, no blob decrypts, and the Data Protection ring (in the
    database, `src/Kalla.Infrastructure/InfrastructureExtensions.cs:212,226`) cannot be read.
  - `--project <stack>` works on a Portainer stack's volumes, and `--restore` with `--image` creates them before the
    first start (`:23-24`, `:72-82`, `:208-223`).
  - CI tests it on a Compose project only (`deploy/tests/compose-bootstrap.sh:128-152`).
  - It does **not** save the gateway's two keys (`fors-secrets/.pepper` and `fors-certs/data-protection.pfx`); the
    docs ask the operator to keep them by hand (`docs/portainer.md:259-260`). It also does not save
    `Security__CacheKeyPepper`, `Security__CrawlKeyPepper` or `.tool-audit-key`, which are generated once
    (`compose.portainer.yaml:1648-1700`).
- **Uploads.** Uploaded files are in `kalla-blobs` under `uploads/{sourceId}/{slot}/{sha256}`, encrypted as stored
  (`src/Kalla.Infrastructure/Blobs/EnvelopeBlobStore.cs:28`). Every other blob is derived and is made again by a
  reprocess (repo-and-deployment §7.4, "Derived blobs"). No upload copy runs in this stack.
- **The gateway's database.** Källa depends on it:
  - the gateway's migrations create the "Kalla" integration and its three credential keys, and `kalla-bootstrap`
    copies their secrets (`:242`, `:1715-1728`);
  - kalla-admin mirrors the gateway's departments, teams, keys and models, and a department missing from the gateway
    becomes inactive (`src/Kalla.AdminApi/Organisation/OrganisationSync.cs:46-55`).

  Fors documents its own backup: `pg_dump` in its `postgres` container, found by the Compose project label. Its
  scripts are PowerShell (`~/git/llmgateway/deploy/Backup-Database.ps1`, `Restore-Database.ps1`; its runbook,
  lines 547-575).
- **Tests.** `deploy/tests/portainer-boot.sh` (in `release.yml`) boots an empty stack. It completes neither setup
  wizard, writes no data and has no model; no FakeGateway image exists. `portainer-upgrade-boot.sh` only reads the
  database. No test calls `pg_dump`, `pg_restore` or `restore-pitr.sh`.
- **Decisions "Postgres hosting" and repo-and-deployment §7.4** name pgBackRest only. A `pg_dump` form for this
  stack needs a line in both.

## Questions

### Q1. The form of the backup

- **A (recommended).** Two scripts in the release bundle, run against the stack by its project name, as
  `escrow-keys.sh` is:
  - `deploy/backup-stack.sh --project <stack> --to <dir>` writes:
    - a `pg_dump -Fc` of `ragdb`;
    - a `pg_dump -Fc` of `gatewaydb` (Q2);
    - a copy of `kalla-blobs`'s `uploads/` (Q3);
    - a manifest with the release and the image digests.
  - `deploy/restore-stack.sh --project <stack> --from <dir>` restores them into a stack whose volumes were restored
    from the escrow set and which has not started yet.
  - When the backup runs is the operator's choice: a host cron line in the docs, or their platform's scheduler.
  - Why: it needs no new container, it works wherever `docker` reaches the stack, and the same scripts are what the
    test runs.
- **B.** As A, plus a `kalla-backup` service in the stack that runs `backup-stack.sh`'s steps daily in a loop and
  writes to a volume or an S3 target. This is automatic, but it adds a container, a schedule and a target
  configuration to the stack, and the copy stays on the same host unless S3 is set.
- **C.** Turn on pgBackRest in the Portainer stack: WAL archiving to `KALLA_BACKUP_TARGET`, which the bootstrap
  already writes for S3, and a backup service as in B. Restore is `restore-pitr.sh`, with a 5-minute RPO. This is the
  largest change, and the uploads and the gateway's database still need A's steps.
- **D.** Documentation only: stop the stack, take volume snapshots of the five volumes holding state, and restore them
  together. The boot test can check it, but the result depends on the operator's platform, and a running stack cannot
  be backed up this way.

### Q2. The gateway's database and keys

- **A (recommended).** `backup-stack.sh` dumps `gatewaydb` the way Fors's own script does, `pg_dump` in the stack's
  `postgres` container, so one set restores both.
  - The escrow set gains the gateway's `.pepper` and `data-protection.pfx` when `--project` names a joined stack.
  - `restore-stack.sh` restores `gatewaydb` first.
  - thekim1 is asked on the pull request whether Fors's runbook should point at it.
- **B.** Källa's scripts cover Källa only, and the docs send the operator to Fors's PowerShell scripts and its
  by-hand keys for the gateway. Each repository keeps its own side, but there are two procedures, and a restore
  without the matching gateway leaves Källa's departments inactive.
- **C.** Ask thekim1 for a bash backup and an escrow of the gateway's keys in Fors first, then call them from
  Källa's scripts. This is the cleanest split, but it waits on the other repository.
- **D.** Restore Källa only, against a gateway that keeps running or is set up anew. The departments and keys would
  then have to be created again by hand, so this works only where the gateway was never lost.

### Q3. Uploads and the other volumes

- **A (recommended).**
  - Copy `kalla-blobs`'s `uploads/` as it is. The files are already encrypted, and the escrowed master keys read them.
  - Leave the derived blobs out: the restore guide ends with a reprocess of the uploaded sources and a re-crawl.
  - `kalla-openwebui-data` is copied too: it holds the chat users' settings and chats, and nothing else holds them.
  - `kalla-config`, the certificates and the other generated files are made again by `kalla-bootstrap`.
  - The three generated values the escrow set lacks (`Security__CacheKeyPepper`, `Security__CrawlKeyPepper` and
    `.tool-audit-key`) join it.
- **B.** As A, but copy all of `kalla-blobs`, derived blobs included. Nothing needs reprocessing, but the copy is
  larger by every parse and render output.
- **C.** As A without Open WebUI's volume. Its backup is still "decide with W2/G1" (repo-and-deployment §7.4), and
  chats are lost on a restore.
- **D.** No upload copy. A restore asks the departments to upload again, which is not acceptable once uploads are the
  only copy of a document.

### Q4. How the test gets data in

The boot test's stack has no model, and a knowledge base needs an embedding profile
(`src/Kalla.AdminApi/Collections/CollectionEndpoints.cs:55-56`), so the test cannot upload and process a document as
it stands.

- **A (recommended).** A `portainer-restore.sh` beside the boot test (`release.yml`). It writes the data that needs no
  model, backs up, removes every volume, restores the escrow set and the backup, boots again, and checks that
  everything came back:
  - it completes kalla-admin's setup wizard, which stores a sign-in secret protected by `data-protection.pfx`;
  - it changes a setting;
  - it creates an API client, whose key is hashed with the pepper;
  - it writes a known file into `kalla-blobs`'s `uploads/`.

  After the restore it checks that the setting is back, that the key signs in, that the wizard's secret reads, and
  that the file is byte-identical. Decryption of a real upload stays covered by the existing blob tests.
- **B.** As A, plus a model: a stub provider in the gateway, or a FakeGateway image, so a knowledge base, an upload and
  a search exist and are checked after the restore. This is complete, but it needs a new image and a provider stub.
- **C.** A committed dump fixture and escrow set, restored into a fresh stack. This tests the restore and the
  migrations on old data, but not the backup, and the fixture has to be renewed as the schema grows.
- **D.** A restore drill by hand before each release, recorded in `plans/work/results/`. No CI time, but it is not
  repeated automatically.

## The item, once answered

The item is in area `deploy`:

- the scripts (Q1, Q2, Q3);
- the escrow set's new files;
- the restore guide in `docs/portainer.md` and `docs/backup-and-restore.md`, with the order: escrow, volumes, the
  gateway's database, Källa's database, uploads, start, reprocess;
- the test (Q4) in `release.yml`;
- a line in Decisions "Postgres hosting" and repo-and-deployment §7.4 for the Portainer form.

Kubernetes, which has WAL archiving but no restore procedure (`docs/kubernetes.md:208-212`), stays on #1379 for later.
