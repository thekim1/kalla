# Backup and restore

How a Compose host backs up its database and uploads, how to restore the database to a moment you choose, how to
drill that, and how to keep the keys a restore needs. How a Portainer stack is backed up and restored is in
*The Portainer stack*, below.

**For:** the operator of a Compose host with a backup target, or of a Portainer stack.
**Before you start:** a host installed as in the [production setup](production-setup.md), with a
[backup target](production-setup.md#backup-target) (`init-deployment.sh --backup-target`) and the host units
(`deploy/host/install.sh`); root on the host, in the directory that holds `deploy/`. `dc` below stands for
`docker compose --env-file /etc/kalla/.env`.

**A Portainer stack** has no WAL archiving and no backup timer: `backup-stack.sh` dumps its databases and copies its
uploads on the schedule you give it, and `restore-stack.sh` restores them into a new stack (*The Portainer stack*,
below). **Kubernetes has no restore procedure yet:** `components/datastores` archives WAL but schedules no backup
([Kubernetes](kubernetes.md#your-own-postgres)). Every form keeps the escrow set (*Key escrow*, below).

Contents: *Backups* (what runs, `backup-postgres.sh`, metrics and alerts) · *Restore (point in time)* (and onto another
host) · *Restore drill* · *Key escrow* · *Upload copy* (and restoring a missing upload) · *The Portainer stack* (backup,
schedule, restore) · *When something fails*.

The targets: a restore loses at most 5 minutes of changes (the recovery point objective, RPO) and takes at most 4 hours
(the recovery time objective, RTO); an upload is copied off the host within 15 minutes.

## Backups

The database is backed up by pgBackRest, which runs inside the `kalla-postgres` container and keeps its backups in a
**repository** on the backup target, encrypted. Its configuration for this database in the repository is the
**stanza** `ragdb`, created once per new database or repository (production setup, *5. Start*). Between backups,
Postgres hands every segment of its write-ahead log (WAL, the record of every change) to pgBackRest, so any moment
since the oldest kept backup can be restored.

### What runs

| Unit | Runs | When |
|---|---|---|
| `rag-backup.timer` | `backup-postgres.sh --type auto`: a pgBackRest backup inside the kalla-postgres container; full on Sundays or when the newest full is 7 days old (or there is none), else differential; expiry follows each backup | daily at 01:30 (up to 15 minutes later), caught up after downtime |
| `rag-backup-status.timer` | `backup-postgres.sh --status-only`: the metrics below, from `pgbackrest info` and `pg_stat_archiver` | every 2 minutes |
| `rag-upload-backup.timer` | `backup-uploads.sh`: new files below `uploads/` of the blob store to the upload copy, never overwriting | every 10 minutes (not with an S3 target) |
| `archive_command` in kalla-postgres | `pgbackrest archive-push`: every WAL segment, synchronously | at least every 60 s (`archive_timeout`) when anything was written |

Backups are kept at least 35 days: a full backup expires once a newer one is at least 35 days old
(`repo1-retention-full=35` in `deploy/pgbackrest/pgbackrest.conf`).

Derived blobs (fetched pages, parse outputs) are not backed up: a restore fetches and parses them again. What no backup
holds and a restore needs is in the escrow set (*Key escrow*). The other files in `kalla-secrets` and `kalla-certs`
are generated again by `kalla-bootstrap` when they are missing, and a new one breaks nothing a backup restores. Open
WebUI's data (the volume `kalla-openwebui-data`) is **not backed up by any script yet**
([public-records requests](public-records.md)).

```bash
systemctl list-timers 'rag-*'
journalctl -u rag-backup.service --since yesterday
dc exec -T kalla-postgres pgbackrest --stanza=ragdb info  # backup sets and the archived WAL range
```

### `backup-postgres.sh`

```bash
sudo deploy/backup-postgres.sh --type full               # by hand: full, diff or auto
sudo deploy/backup-postgres.sh --type full --start-fast  # an immediate checkpoint instead of a spread one (drills)
sudo deploy/backup-postgres.sh --status-only             # refresh the metrics only
sudo systemctl start rag-backup.service                  # the scheduled run (--type auto), now
```

`--env-file FILE` (default `/etc/kalla/.env`) picks the deployment, and `--state-dir DIR` (default `$STATE_DIRECTORY`,
else `/var/lib/kalla`) where `backup.prom` and `backup-last-run` go. A diff without a full becomes a full. A failed
run is recorded (`rag_backup_last_run_success 0`) and the metrics are refreshed if the database still answers.

### Metrics and alerts

The scripts write Prometheus text files to `/var/lib/kalla/` (`backup.prom`, `upload-backup.prom`), atomically and
world-readable. Point node_exporter's textfile collector, or the collector that reads them, at that directory; how
they reach your monitoring is yours to set up. Every value is read from the repository and `pg_stat_archiver` at run
time, so a backup taken by any means is reported.

| Metric | Meaning |
|---|---|
| `rag_backup_age_seconds` | since the end of the newest backup of any type |
| `rag_backup_last_timestamp_seconds{type}` | end of the newest `full`, `diff` and `incr` backup (0: none) |
| `rag_backup_repo_status` | pgBackRest's stanza status code: 0 ok, 2 no valid backup, 99 the repository could not be read |
| `rag_backup_wal_archive_age_seconds` | since the newest archived WAL while unarchived WAL exists; 0 when everything written is archived |
| `rag_backup_wal_ready_segments` | WAL segments waiting to be archived (`pg_wal/archive_status/*.ready`, as `doctor.sh` counts them) |
| `rag_backup_wal_last_archived_timestamp_seconds`, `rag_backup_wal_archive_failed_total`, `rag_backup_wal_last_failed_timestamp_seconds` | from `pg_stat_archiver` |
| `rag_backup_last_run_success`, `rag_backup_last_run_timestamp_seconds` | the outcome of the last scheduled backup |
| `rag_backup_status_timestamp_seconds` | when these values were read |
| `rag_upload_backup_last_success_timestamp_seconds`, `rag_upload_backup_copied`, `rag_upload_backup_files` | the upload copy: last success, files copied by the last run, files in the copy |

Alerts to set up:

- `rag_backup_age_seconds > 93600`: no backup for 26 hours;
- `rag-backup.service` failed, or `rag_backup_last_run_success == 0`;
- `rag_backup_wal_archive_age_seconds > 300` for 2 minutes: the newest archived WAL is older than the 5-minute RPO.
  With `archive_timeout` 60 s a busy server reads at most about 60 s; the 2 minutes absorb the first write after an
  idle spell;
- `rag_backup_repo_status != 0`, or `rag_backup_status_timestamp_seconds` older than 10 minutes (the status timer
  stopped);
- `rag_upload_backup_last_success_timestamp_seconds` older than 30 minutes.

Home's *Needs attention* shows platform admins the same checks as `doctor.sh`: no stanza, the WAL archive behind (over
5 minutes, or more than 2 segments waiting), no full backup or none in 26 hours, and a `backup.prom` that can't be read
or is 10 minutes old. `compose.backup.yaml` mounts `/var/lib/kalla` read-only into kalla-admin for it
(`Backup:StatusFile`); without that overlay Home raises no backup item.

With a telemetry endpoint (`KALLA_OTEL_ENDPOINT`), kalla-admin also sends the backup's ages from the same file to your
collector once a minute, by the same rules: `rag.backup.age` and `rag.backup.wal_archive_age` (the latter not while
it reads -1), and `rag.backup.status_age`, how old `backup.prom` is. From 10 minutes on, the status is not trusted and
only its own age is sent. The three age alerts above can then be set on these metrics instead of the text file; the
[runbook](runbook.md#alerting) lists them. The stanza status (`rag_backup_repo_status`), the WAL segments waiting,
`rag_backup_last_run_success` and the upload copy's file are not sent: alert on them through the text files, or
watch the units (`systemctl list-units --failed 'rag-*'`) and Home's *Needs attention*.

### Check it worked

1. `dc exec -T kalla-postgres pgbackrest --stanza=ragdb info` lists a full backup and an archived WAL range that ends
   within the last few minutes.
2. In `/var/lib/kalla/backup.prom`, `rag_backup_repo_status 0` and `rag_backup_last_run_success 1`, and no alert above
   applies.

## Restore (point in time)

`deploy/restore-pitr.sh` restores ragdb **in place** to a moment you choose. It replaces the current database:
everything archived before it starts stays restorable, nothing written after its first step is.

**Before you start,** remove the setup wizard's re-open value, `KALLA_SETUP_REOPEN`, from `/etc/kalla/.env`
(`./deploy/init-deployment.sh --set KALLA_SETUP_REOPEN=`, then `dc up -d`). The restored database may have consumed an
older value, and kalla-admin would open the wizard again for an hour. The client secrets the wizard stored can be read
only with the same `kalla-certs/data-protection.pfx` ([sign-in](keycloak.md#opening-the-setup-wizard-again)).

1. **Choose the time.** Find the last good moment (an incident report, the audit log). Check that it lies inside the
   archived range with `dc exec -T kalla-postgres pgbackrest --stanza=ragdb info`. Write it with a UTC offset; without
   one the host's time zone applies. Transactions committed up to and including that time are kept.
2. **Preview.** Without `--confirm` the script prints what it would do and stops:

   ```bash
   sudo deploy/restore-pitr.sh --target-time '2026-10-30 21:15:00+01:00'
   ```

   It names the Compose project, the target time, the backup set (`--set LABEL` picks one instead of the newest that
   ended before the target) and the services it will stop.
3. **Restore**, in an announced maintenance window:

   ```bash
   sudo deploy/restore-pitr.sh --target-time '2026-10-30 21:15:00+01:00' --confirm
   ```

   It then:
   1. closes the current WAL segment and waits up to 60 s until it is archived, so the restore can reach the newest
      commits;
   2. stops `kalla-api`, `kalla-admin` and `kalla-worker` (those that run, the second slots of `--rolling` included),
      then `kalla-postgres`;
   3. runs `pgbackrest restore --type=time --delta` in a one-off container of the `kalla-postgres` service (same image,
      user, volumes and repository settings) on the `kalla-postgres-data` volume;
   4. starts `kalla-postgres`, which recovers to the target and pauses there, and prints the last transaction it
      replayed;
   5. promotes it to a new timeline (the old one stays in the repository) and runs `pgbackrest check`;
   6. starts the services it stopped, waits until they are healthy, and prints the time of each step and the total
      (the achieved RTO).

   `--timeout SECONDS` (default 10800) bounds the recovery. `--env-file FILE` picks another deployment.
4. **Check the data** (*Check it worked*, below), then **take a full backup** at once, so the new timeline has its own
   base:

   ```bash
   sudo deploy/backup-postgres.sh --type full
   ```

5. **Blobs.** Blobs are written once and purged only after the backup retention, so the restored database finds every
   blob it references. The restored database does not know the files uploaded after the moment you restored to: upload
   them again. What is stored of them is removed after five to six weeks; only the files of a source that was created
   after that moment stay, because no row names the source. Nothing yet reports blobs that no row references (they are
   left to the purge) or documents whose derived blob is missing. A missing **upload** is restored from the upload copy (*Restoring a missing upload*).

**Timings.** A drill on a local stack (a 30 MB database, local repository) took **23.0 s** end to end: archive and
stop 2.1 s, restore 0.9 s, recovery to the target 2.9 s, promote 1.6 s, check 0.3 s, services healthy 15.2 s. A
second restore on the new timeline took 22.7 s. Restore and recovery grow with the database size and the WAL since the
chosen backup, and a share or S3 target is slower than a local volume: a drill at your own size (*Restore drill*)
gives your numbers.

### Check it worked

- The newest change you expected to survive is there, and nothing after the target is.
- `pgbackrest check` passed (the script runs it) and every service is healthy in `dc ps`.
- A search query returns results with citations, and an `internal` document's preview opens (this reads a blob with
  the blob key).

### Restoring onto another host

Not drilled yet. The order matters, because `kalla-bootstrap` never overwrites an existing secret but creates a new one
where none is, at the first `up`:

1. Run `init-deployment.sh` on the new host with the same `--backup-target`, then the install steps of the
   [production setup](production-setup.md) up to, not including, the first `up`.
2. Put the escrow set back into the project's new volumes, before anything starts (`--restore` creates the volumes,
   and refuses to replace a file that differs from the set):

   ```bash
   sudo deploy/escrow-keys.sh --restore /media/escrow-a/<set>
   ```

3. `dc up -d --wait` (no `stanza-create`: the stanza exists; `kalla-bootstrap` derives the rest from the restored
   files), then `sudo deploy/escrow-keys.sh --verify /media/escrow-a/<set>`: it prints `PASS`.
4. Run `restore-pitr.sh --target-time … --confirm`, then take a full backup.

For a drill (not a real loss of the production host), give the drill host a **copy** of the repository, not the
production repository itself: after the restore it archives WAL and its backup timer takes backups, which must not
land in production's repository.

## Restore drill

A drill proves that a restore works and that the escrowed keys can be read back. Run one after the first deployment,
then **every quarter**, on a host of its own.

1. **A realistic size.** Run the drill once the knowledge bases you serve are crawled and parsed, so the database, its
   WAL and the blob volume have their real size. Note the size before the drill:

   ```bash
   dc exec -T kalla-postgres psql -U postgres -d ragdb -c "SELECT pg_size_pretty(pg_database_size('ragdb'))"
   ```

2. **An isolated drill host** (a second VM is enough) with its own **copy** of the pgBackRest repository (never
   production's) and of the upload copy or the blob volume, set up as in *Restoring onto another host*, with the keys
   from the escrow media. On the drill host, `sudo deploy/escrow-keys.sh --verify /media/<escrow>` must print `PASS`.
3. **Choose a target time** that tests the RPO: a moment a few minutes before the drill. Note the newest change you
   expect to survive.
4. **Restore** with `sudo deploy/restore-pitr.sh --target-time '<time with offset>' --confirm`, and keep its timing
   output (the RTO).
5. **Check** as *Check it worked* under *Restore (point in time)* says. A chat history read shows metadata only while
   assistants run history mode `none`.
6. **Record** in the operations log: the date, the database size, the target time, the newest change that survived, the
   RPO (the target time minus that change, against 5 minutes), the RTO from the script's total (against 4 hours), the
   escrow check's `PASS`, and anything that went wrong.
7. **Remove** the drill host and its copy, or take a full backup on it if it stays in use.

## Key escrow

The **escrow set** is one copy, kept off the host, of everything a restored deployment needs that no backup holds.
`deploy/escrow-keys.sh` writes it, reads it back, and restores it, the same in every form. `kalla-bootstrap` generates
each of these files once and never again; every other file it generates or derives on each start:

- `kalla-secrets/.pepper`: the key pepper, the secret mixed into every stored API key's hash. Without it no API key or
  client key verifies.
- `kalla-secrets/keys/rag-blob-*`: the blob master keys (`rag-blob-internal`). Without them the `internal` blobs
  cannot be decrypted. Chat master keys (`rag-chat-<level>`) join only once stored chat content is allowed.
- `kalla-secrets/pgbackrest/cipher-pass`, with a backup target: the repository passphrase. Without it no backup can be
  read.
- `kalla-secrets/postgres/*_password`: the passwords of the database roles `bootstrap` (the superuser), `migrator`,
  `api`, `admin` and `worker`. A restored cluster keeps the roles it had, with these passwords: with new ones the
  services can't log in after `restore-pitr.sh`. Restored before the first start, they are also the ones the new
  cluster is created with.
- `kalla-secrets/api/Security__ConversationIdKeys__*`: the keys that sign the conversation ids clients hold. Without
  them every conversation id a client kept is refused (`conversation_not_found`), though the conversations are
  restored.
- `kalla-certs/data-protection.pfx`: the Data Protection certificate. Without it the stored client secrets (the
  sign-in settings) can't be read.
- `kalla-certs/ca.pem` and `ca.key`: the internal CA. With them the services' certificates and the trust in them stay
  as they were. Where `ca.key` is kept offline (Kubernetes), keep that copy with the set.
- `kalla-secrets/api/Security__CacheKeyPepper` and `kalla-secrets/worker/Security__CrawlKeyPepper`: the peppers of
  the answer cache's and the crawl's keys.
- `kalla-secrets/.tool-audit-key`: the key of the tool-call audit's argument hashes. With it, the restored audit
  entries can still be matched with new ones.
- `kalla-secrets/.openwebui-rag-api-key`, with Open WebUI: its key for kalla-api. Without it, a restored stack
  generates a new key and the restored client is replaced.
- In a Portainer stack, which holds the gateway too, the gateway's `fors-secrets/.pepper` (without it no gateway key
  verifies) and `fors-certs/data-protection.pfx` (without it the gateway cannot read its stored secrets, among them
  the credential keys it gives Källa).

The set holds no other file. `pgbackrest/repo.conf` is not in it: `--verify` only reads the deployment's copy to compare
the passphrase.

1. **Write the set** after the first start (Kubernetes: after `create-secrets.sh`), from the release bundle's
   `deploy/`, for your form of deployment:

   ```bash
   sudo deploy/escrow-keys.sh /media/escrow-a                       # Compose: /etc/kalla/.env's project
   sudo deploy/escrow-keys.sh --project <stack> /media/escrow-a     # a Portainer stack, on its Docker host
   deploy/escrow-keys.sh --secrets-dir deploy/secrets --certs-dir deploy/certs /media/escrow-a   # Kubernetes
   ```

   It writes `/media/escrow-a/kalla-keys-<project>-<UTC time>/` with the files, a `SHA256SUMS` and a `MANIFEST`,
   read-only for the owner, reading the volumes read-only. `--env-file FILE` names another Compose installation. For
   a Portainer stack the image comes from the stack's `kalla-bootstrap` container; a `--restore` before the stack's
   first deploy passes `--image` with the stack file's `kalla-bootstrap` image.
2. **Read it back:** the same command with `--verify` before the destination (the newest set there, or name one set).
   It checks the checksums and the formats, that every file equals the deployment's, that the deployment has no key the
   set lacks, and that the passphrase equals `repo1-cipher-pass` in `repo.conf`.
3. **Seal the media in two places** (or use the key service's own backup). The files are in the clear: whoever holds
   the media can read every `internal` blob and every backup. Where the escrow lives is agreed with IT.
4. **Keep each set as long as the data and backups it protects.**
5. **Escrow again after every rotation** of a file above, and verify: `--verify` prints `FAIL <file>: differs from the
   deployment's (rotated since this escrow? escrow again)` until the new key is escrowed. The upgrade guide verifies the
   escrow before each upgrade.

A restore reads the set back: `--restore` before the first start (*Restoring onto another host*), then `--verify`
against the set. Every drill does this.

### Check it worked

`--verify` prints `PASS` and exits 0. Otherwise it names each `FAIL`.

## Upload copy

`rag-upload-backup.timer` runs `deploy/backup-uploads.sh` every 10 minutes, so an upload is off the host within 15. It
runs the profiled Compose service `rag-upload-backup` of `compose.backup.yaml` (a shell in `kalla-bootstrap`'s image
as uid 1654, the blob volume read-only, no network) with `KALLA_UPLOAD_BACKUP_DIR` (or, with a `local` target, the
volume `kalla-upload-copy`) mounted as the target. Each new file is written under a temporary name and renamed; a file
already in the copy is skipped. With an S3 target there is no upload copy yet.

Deletions are not propagated: a file that Källa has removed for good (a deleted or replaced upload, about seven weeks
later) stays in the copy until you remove it there. Prune the copy with the backup retention (35 days): remove the
files that have not been in the blob store for that long. Nothing does it for you.

```bash
sudo deploy/backup-uploads.sh          # by hand; --env-file FILE, --state-dir DIR
sudo systemctl start rag-upload-backup.service
journalctl -u rag-upload-backup.service --since today
```

### Restoring a missing upload

The upload copy holds every file below `uploads/` of the blob store, under the same key
(`<backup target>/uploads/uploads/`, or `uploads/` in the volume `kalla-upload-copy` with a `local` target). Keys are
written once, so copying back only what is missing is always safe. It also brings back files that were removed for good
and are still in the copy; the nightly maintenance finds within a week that nothing uses them and removes them again
35 days later. With the stack running:

```bash
dir="$(sed -n "s/^KALLA_UPLOAD_BACKUP_DIR='\(.*\)'$/\1/p" /etc/kalla/.env)"
docker run --rm --network none --user 1654:1654 --read-only \
  -v kalla_kalla-blobs:/data/blobs -v "${dir:-kalla_kalla-upload-copy}:/backup:ro" \
  --entrypoint sh "$(docker compose --env-file /etc/kalla/.env config --images kalla-bootstrap)" -c '
    cd /backup/uploads && find . -type f ! -name "*.partial" | while IFS= read -r f; do
      [ -e "/data/blobs/rag/uploads/$f" ] && continue
      mkdir -p "/data/blobs/rag/uploads/$(dirname "$f")" && cp -p "$f" "/data/blobs/rag/uploads/$f"
    done'
```

Any image with a POSIX shell works; `kalla-bootstrap`'s is the one `rag-upload-backup` uses. This step has not been
drilled yet.

## The Portainer stack

A Portainer stack runs the gateway and Källa together, with no WAL archiving and no timers of its own.
`deploy/backup-stack.sh` (in the release bundle) backs it up while it runs; `deploy/restore-stack.sh` restores the
backup into a new stack. Both run on the stack's Docker host, as a user who may run docker, and find the stack's
containers and volumes by its name.

A backup holds:

- `ragdb.dump` and `gatewaydb.dump`: Källa's and the gateway's databases (`pg_dump`, custom format);
- `uploads.tar`: the uploaded files, as stored (encrypted with the blob master keys);
- `MANIFEST`: the stack's name, the time, the release, and each service's image;
- `SHA256SUMS`.

It does **not** hold:

- **the keys**: they are in the escrow set (*Key escrow*), written with
  `escrow-keys.sh --project <stack>`, which also takes the gateway's pepper and Data Protection certificate. Keep the
  backups and the escrow set apart: together they open everything.
- **fetched pages and parse outputs**: a restore processes every active source again (below).
- **Open WebUI's data**: its chats and its users' settings. A restore loses them.
- **files held in quarantine** for review: review them before a planned restore.

The databases are dumped before the uploads are copied, so every upload a restored row names is there. The files are
readable by the user who ran the script only.

### Back up

```bash
sudo deploy/backup-stack.sh --project <stack> --to /srv/backups/kalla
```

It writes `/srv/backups/kalla/kalla-backup-<stack>-<UTC time>/` and lists the files. When anything fails, it removes
what it wrote, prints one line that starts with `backup-stack: FAILED` on standard error and exits non-zero: let your
scheduler alert on the exit status. It writes no metrics.

**Schedule it** on the Docker host, for example with cron (`/etc/cron.d/kalla-backup`), daily at 01:30, keeping 35
days of backups:

```cron
30 1 * * * root /opt/kalla/deploy/backup-stack.sh --project <stack> --to /srv/backups/kalla >> /var/log/kalla-backup.log 2>&1 || logger -p user.err -t kalla-backup "backup failed"
30 3 * * * root find /srv/backups/kalla -mindepth 1 -maxdepth 1 -name 'kalla-backup-*' -mtime +35 -exec rm -rf {} +
```

Copy the backups off the host (your backup software, or a mounted share as `--to`). The time between backups is what a
restore can lose.

### Restore

A restore puts the backup into a **new** stack: new volumes, the escrowed keys, the backup's release. It takes the
stack's services down for its duration.

**Before you start:**

- the backup directory, the escrow set of the same stack, and the release bundle of the backup's release (its
  `MANIFEST` says `release:`), whose `deploy/` holds the scripts;
- the backup's release's `compose.portainer.yaml` (the release's asset) and the stack's variables;
- `KALLA_SETUP_REOPEN` and `FORS_SETUP_REOPEN` removed from the stack's variables: the restored databases may have
  used an older value, and the setup wizards would open again
  ([opening the setup wizard again](portainer.md#opening-the-setup-wizard-again)).

1. **Remove the old stack and its volumes**, if it is still there (Portainer: *Stacks*, the stack, *Delete this
   stack*, then *Volumes*: every `<stack>_*` volume). Keep its name.
2. **Put the escrow set into new volumes**, before the stack's first deploy:

   ```bash
   sudo deploy/restore-stack.sh --project <stack> --from /srv/backups/kalla --keys /media/<escrow>
   ```

   `--from` is one backup directory, or the directory that holds them (then the stack's newest). `--keys` is one escrow
   set, or the media (then the stack's newest set there). It refuses when the stack has containers.
3. **Deploy the stack at the backup's release:** in Portainer, *Add stack* with the same name, that release's
   `compose.portainer.yaml` and the stack's variables. Wait until every service runs.
4. **Preview, then restore:**

   ```bash
   sudo deploy/restore-stack.sh --project <stack> --from /srv/backups/kalla
   sudo deploy/restore-stack.sh --project <stack> --from /srv/backups/kalla --confirm
   ```

   It checks that every service runs the image the backup names (a newer release's tables would stay beside the
   restored ones), then:
   1. stops every service but the two databases;
   2. restores `gatewaydb`, then `ragdb` (`pg_restore --clean --if-exists` as the superuser; `ragdb` is dropped and
      created again);
   3. deletes the gateway's credential key files for Källa (`integration-secrets/Kalla/*`) and runs the gateway's
      `migrations`, `kalla-roles`, `kalla-migrate` and `kalla-bootstrap` again: the gateway writes the keys of the
      restored database again, with its escrowed Data Protection certificate, and `kalla-bootstrap` gives them to
      Källa's services;
   4. restores the uploads, starts the services and waits until they are healthy;
   5. queues a job for every active source: uploads are processed again from the uploaded files, every other source
      is fetched again (paused sources stay paused: fetch them once you resume them). A run of a fetched
      source that has begun is cancelled, since the new one fetches all its pages. The sources' runs in Källa's admin
      show them; with many sources this takes hours.
5. **Check it worked** (below), then upgrade the stack to the current release as any upgrade
   ([Portainer](portainer.md#upgrade)) if the backup's release is older.

### Check it worked

- `sudo deploy/escrow-keys.sh --project <stack> --verify /media/<escrow>` prints `PASS`.
- In Källa's admin, *Models* shows a recent organisation sync without a *degraded* reason, and you can sign in.
- Your applications' keys and Open WebUI answer again; a search returns results once the sources' runs are done.
- Open WebUI starts empty: its users sign in again, and their earlier chats are gone.

## When something fails

| Symptom | Cause and fix |
|---|---|
| Postgres log: archive command failed, pgBackRest error `[103]`; `rag_backup_wal_archive_failed_total` rising | The stanza does not exist yet: `dc exec -T kalla-postgres pgbackrest --stanza=ragdb stanza-create` (once per new database or repository) |
| `rag_backup_repo_status` 99 | pgBackRest cannot read the repository: is the share mounted (`KALLA_BACKUP_DIR`), are the S3 endpoint and credentials right, does the firewall's `backup` rule have the endpoint? `dc exec -T kalla-postgres pgbackrest --stanza=ragdb info` shows the error |
| `rag_backup_wal_archive_age_seconds` above 300 | WAL is not being archived: `dc logs --since 30m kalla-postgres`, and `SELECT * FROM pg_stat_archiver` through `dc exec -T kalla-postgres psql -U postgres -d ragdb` |
| `rag-backup.service` failed | `journalctl -u rag-backup.service`; a failed run leaves the previous backups intact. Run it again by hand once the cause is fixed |
| Upload copy: "the upload copy's directory … does not exist (is the backup share mounted?)" | Mount the share; the next run catches up |
| `restore-pitr.sh` stops with "the repository has no WAL up to …" | The target is after the newest archived WAL: pick an earlier time |
| `escrow-keys.sh --verify`: "FAIL <file>: differs from the deployment's" | A key was rotated after that escrow: escrow again and verify |
| `escrow-keys.sh`: "no kalla-bootstrap container in the project …" | A Portainer stack before its first deploy: pass `--image` with the stack file's `kalla-bootstrap` image |
| `escrow-keys.sh` warns that `kalla-certs/ca.key` is not in the deployment | The CA key is kept offline: keep that copy with the set |
| `escrow-keys.sh --verify` on a Portainer stack: `FAIL fors-secrets/.pepper: not in the escrow set` | The set was written before it took the gateway's keys: escrow again |
| `backup-stack: FAILED … no running kalla-postgres` | The stack is down, or `--project` is not the stack's name (`docker ps --filter label=com.docker.compose.project=<stack>`) |
| `restore-stack.sh`: "the stack does not run the backup's release" | Deploy the backup's release's `compose.portainer.yaml` first (step 3), then upgrade after the restore |
| `restore-stack.sh`: "restoring ragdb failed" or "restoring gatewaydb failed" | The services stay stopped. Its `pg_restore` error says why; fix it and run the same command again: it stops, restores and starts everything again |
| After a restore, *Models* shows the organisation sync failing, or the gateway answers `401` to Källa | The gateway's Data Protection certificate in the set is not the backed-up stack's: the gateway can't write Källa's keys again. Restore with that stack's escrow set |
