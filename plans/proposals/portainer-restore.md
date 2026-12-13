# A tested backup and restore for the Portainer stack

> **Status:** **decided** (user, 2026-12-13: the recommended option of each question; Decisions "Postgres hosting",
> repo-and-deployment §7.4; item K-32). Filed by a design session from #1379. The user decided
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
- **Open WebUI's data** is SQLite under `/data` in `kalla-openwebui-data`. Its backup is "not built; decide with W2/G1"
  (repo-and-deployment §7.4).

## Decided (user, 2026-12-13, on #1379)

**One item: a scripted `pg_dump` backup and a restore for the Portainer stack, run in the release's Portainer boot
test**, with the commands in `docs/portainer.md` and `docs/backup-and-restore.md`. pgBackRest in this stack was not
chosen (a backup volume and host timers a stack cannot set up). Kubernetes stays the platform's own until there is a
cluster to test a restore on. The design session reads that as:

- `deploy/backup-stack.sh --project <stack> --to <dir>` and `deploy/restore-stack.sh --project <stack> --from <dir>` in
  the release bundle. They reach the stack's containers and volumes by its project label, as `escrow-keys.sh` does
  (`:74-75`, `:208-212`). The backup writes a manifest with the release and the image digests. `pg_dump` and
  `pg_restore` are in the `kalla/postgres` image.
- When the backup runs is the operator's choice: a host cron line in the docs, or the platform's scheduler.
- **The restore order** follows Fors's `Restore-Database.ps1`, because `pg_restore` needs a running Postgres, and the
  first start creates the roles, the databases and the schema:
  1. Restore the escrow set into new volumes.
  2. Deploy the stack **at the backup's release** (from its manifest), so the databases, the roles and the schema
     exist as the dump expects. `pg_restore --clean` drops only what the dump holds, so a newer release's tables would
     stay beside a restored migration history.
  3. Stop the application services by project and service label. The one-shot services (`migrations`, `kalla-roles`,
     `kalla-migrate`, `kalla-bootstrap`) are `restart: "no"` and are started again with `docker start`.
  4. Restore each database with `pg_restore --clean --if-exists` as the superuser, as Fors does, for the owners and
     the extension.
  5. Run the migrations again, which also brings back `app-roles.sql`.
  6. Restore the uploads, then start the services. An upgrade to the current release follows, as any upgrade does.
  7. Reprocess the uploaded sources and re-crawl the others.

## Questions

### Q1. The gateway's database and its keys

The gateway's first start provisions **new** credential keys for Källa into `integration-secrets`, and `kalla-bootstrap`
copies them into Källa's services (`compose.portainer.yaml:1715-1728`). Once `gatewaydb` is restored, its database
holds the old keys, while the gateway never touches an existing secret file. So Källa's calls to the gateway fail
unless the restore deals with those files.

- **A (recommended).** The scripts cover both:
  - `backup-stack.sh` dumps `gatewaydb` the way Fors's own script does: `pg_dump` in the stack's `postgres`
    container.
  - The escrow set gains the gateway's `.pepper` and `data-protection.pfx` when `--project` names a joined stack. The
    gateway's bootstrap keeps an existing pepper and pfx.
  - `restore-stack.sh` restores `gatewaydb` first and deletes `integration-secrets/Kalla/*`. It then runs the gateway's
    migrations again, which write the files anew from the stored secrets (that needs the escrowed pfx), and then runs
    `kalla-bootstrap`.
  - thekim1 is asked on the pull request whether Fors's runbook should point at it.
  - Why: one set restores the stack, and no secret is copied into a backup in the clear.
- **B.** As A, but `backup-stack.sh` also copies the `integration-secrets` volume and restores it as it was. There is
  nothing to provision again, but the backup then holds the credential keys in the clear, beside the dumps.
- **C.** Källa's scripts cover Källa only, and the docs send the operator to Fors's PowerShell scripts and its
  by-hand keys. That is two procedures, and the integration secrets still need A's step.
- **D.** Ask thekim1 first for a bash backup, an escrow of the gateway's keys and a re-provisioning step in Fors, and
  then call them. This is the cleanest split, but it waits on the other repository.

### Q2. Uploads, and what else the backup holds

- **A (recommended).** Copy `kalla-blobs`'s `uploads/` as they are:
  - the files are encrypted at rest, and the escrowed master keys read them;
  - the derived blobs are left out and made again by the reprocess (the restore order's last step);
  - the generated values the escrow set lacks (`Security__CacheKeyPepper`, `Security__CrawlKeyPepper` and
    `.tool-audit-key`) join it, and so does Open WebUI's client key `.openwebui-rag-api-key`. Without it, the fresh
    stack's key replaces the restored one when the migrations run again (`OpenWebUiClientSeeder.cs:50-111`).

  Open WebUI's data (`kalla-openwebui-data`, the chat users' settings and chats in SQLite) is **not** in it. Its
  backup waits for W2/G1 and the DPIA (repo-and-deployment §7.4: "decide with W2/G1"), so a restore loses the chats,
  and the guide says so.
- **B.** As A, plus Open WebUI's volume, copied while Open WebUI is stopped (a running SQLite copy can be
  inconsistent), and its `webui_secret_key` in the escrow set. The chats come back, but this settles now the question
  that was put off to the DPIA.
- **C.** Copy all of `kalla-blobs`, derived blobs included. Nothing needs reprocessing, but the copy grows with every
  parse and render output.
- **D.** No upload copy: a restore asks the departments to upload again. That is not acceptable once uploads are the
  only copy of a document.

### Q3. How the test gets data in

The boot test's stack has no sign-in provider and no model. Completing kalla-admin's setup wizard needs a test sign-in
against a real OIDC authority (`SetupTestSignIn.cs:131-137`, `SetupModeEndpoints.cs:116-121`;
`portainer-boot.sh:28-34`). Creating a client or changing a setting needs a signed-in admin
(`ClientEndpoints.cs:92`), and a knowledge base needs an embedding model (`CollectionEndpoints.cs:55-56`). What the
fresh stack does have:

- Open WebUI's client key, which `kalla-migrate` registers with the key pepper;
- the gateway's credential keys;
- the Data Protection ring in the database, protected by `data-protection.pfx`.

The options:

- **A (recommended).** `deploy/tests/portainer-restore.sh` runs in `release.yml` after the boot test. Before the
  backup it changes, by SQL in `kalla-postgres`, a value in the seeded `Settings` row, adds a marker row, and puts a
  known file into
  `kalla-blobs`'s `uploads/`. It then backs up, removes the stack and every volume, restores the escrow set and the
  backup in the order above, and boots again. Then it checks that:
  - the rows are back and the file is byte-identical;
  - Open WebUI's escrowed key still opens `/v1/models`: the pepper and the restored client rows (Q2);
  - kalla-admin's organisation sync succeeds: its log line and its health check, which exercise the integration
    secrets and the gateway's pfx (Q1).

  Without sign-in nothing in Källa unprotects a Data Protection value, so the pfx and the ring are checked only by B.
  Decryption of a real upload stays covered by the blob tests.
- **B.** As A, plus a sign-in provider: the Keycloak of the rolling and pilot test stacks. The test then completes the
  wizard and creates a client and a setting through the API, as a person would. That is closer to real use, and it
  adds Keycloak to the boot test's stack.
- **C.** B plus a model, through a stub provider in the gateway, so a knowledge base, an upload and a search are
  checked after the restore. This is complete, but there is no FakeGateway image and no stub provider today.
- **D.** A committed dump fixture with its escrow set, restored into a fresh stack. This tests the restore and the
  migrations on old data, but not the backup, and the fixture has to be renewed as the schema grows.

## The item, once answered

The item is in area `deploy`:

- the two scripts;
- the escrow set's new files;
- the restore guide in `docs/portainer.md` and `docs/backup-and-restore.md`;
- the test in `release.yml`;
- a line for the Portainer form in Decisions "Postgres hosting" and repo-and-deployment §7.4.

Kubernetes stays on #1379.
