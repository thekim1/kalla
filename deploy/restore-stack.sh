#!/usr/bin/env bash
# Restore of a Portainer stack from backup-stack.sh's backup and the escrow set (repo-and-deployment §7.4), in this order:
#   1. the escrow set into the stack's new volumes                                       (--keys)
#   2. the stack deployed at the backup's release (by the operator, in Portainer: the release's stack file, the stack's
#      variables, the same stack name), until it runs
#   3. the application services stopped (every container of the stack but the two Postgres)  (--confirm)
#   4. gatewaydb, then ragdb, by pg_restore --clean --if-exists as the superuser (ragdb with --create: dropped and
#      created again)
#   5. the gateway's credential key files of Källa (integration-secrets/Kalla/*) deleted, and the one-shots run again:
#      the gateway's migrations (which write those files anew from the restored database), kalla-roles,
#      kalla-migrate and kalla-bootstrap (which copies them to Källa's services)
#   6. the uploads restored into kalla-blobs, and the services started again
#   7. one job per active source: a forced reprocess of each upload source, a forced sync of every other one,
#      since the derived blobs (fetched pages, parse outputs) are not in the backup
# Open WebUI's data is not in the backup: its chats and its users' settings are lost.
#
#   deploy/restore-stack.sh --project NAME --from BACKUP --keys SET    step 1, before the stack's first deploy
#   deploy/restore-stack.sh --project NAME --from BACKUP               steps 3-7 preview: says what it would do
#   deploy/restore-stack.sh --project NAME --from BACKUP --confirm     steps 3-7
#
#   --project NAME     the stack's name (its Compose project)
#   --from BACKUP      one backup directory (kalla-backup-<project>-<time>), or the directory that holds them: then the
#                      stack's newest one
#   --keys SET         the escrow set (escrow-keys.sh): one set, or the media with the stack's newest set
#   --timeout SECONDS  for each one-shot and for the services' health [900]
#
# Run it as a user who may run docker, from the release bundle's deploy/ (it calls escrow-keys.sh beside it). Exit
# status 0 when every step succeeded.
set -euo pipefail
umask 077

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project=""; from=""; keys=""; confirm=0; timeout=900
usage() { sed -n '2,28p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit "${1:-0}"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --project) project="${2:-}"; shift 2;;
    --from) from="${2:-}"; shift 2;;
    --keys) keys="${2:-}"; shift 2;;
    --confirm) confirm=1; shift;;
    --timeout) timeout="${2:-}"; shift 2;;
    -h|--help) usage 0;;
    *) echo "unknown argument: $1" >&2; usage 1;;
  esac
done
[ -n "$project" ] && [ -n "$from" ] || usage 1
die() { echo "restore-stack: $*" >&2; exit 1; }
step() { echo "== $*"; }

# The backup: one directory, or the stack's newest below FROM.
[ -d "$from" ] || die "$from is not a directory"
if [ ! -f "$from/MANIFEST" ]; then
  newest="$(find "$from" -mindepth 1 -maxdepth 1 -type d -name "kalla-backup-$project-????????T??????Z" | LC_ALL=C sort | tail -n 1)"
  [ -n "$newest" ] || die "no backup kalla-backup-$project-* in $from"
  from="$newest"
fi
from="$(realpath "$from")"
(cd "$from" && sha256sum --quiet -c SHA256SUMS) || die "the checksums of $from do not match"
manifest_value() { sed -n "s/^$1: *//p" "$from/MANIFEST" | head -n 1; }
release="$(manifest_value release)"; joined="$(manifest_value gateway)"
image_of() { awk -v s="$1" '$1 == "image" && $2 == s { print $3 }' "$from/MANIFEST"; }
echo "backup:  $from (release $release, taken $(manifest_value created) from the stack $(manifest_value project))"

containers() { docker ps -a -q --filter "label=com.docker.compose.project=$project" "$@"; }
service_of() { docker inspect -f '{{index .Config.Labels "com.docker.compose.service"}}' "$1"; }
container() { containers --filter "label=com.docker.compose.service=$1" | head -n 1; }

# --- 1. The escrow set ----------------------------------------------------------------------------------------------
if [ -n "$keys" ]; then
  step "1. the escrow set into the stack's new volumes"
  [ -z "$(containers)" ] || die "the stack $project has containers: restore the escrow set before its first deploy, into new volumes (remove the stack and its volumes first)"
  bootstrap_image="$(image_of kalla-bootstrap)"
  [ -n "$bootstrap_image" ] || die "the manifest names no kalla-bootstrap image"
  bash "$here/escrow-keys.sh" --project "$project" --image "$bootstrap_image" --restore "$keys"
  # Without the gateway's Data Protection certificate it can't write Källa's keys again from the restored gatewaydb.
  if [ "$joined" = yes ] && ! docker volume inspect "${project}_fors-secrets" >/dev/null 2>&1; then
    die "the escrow set holds none of the gateway's keys, which this backup needs: use the set written with the gateway's (escrow-keys.sh --project on the backed-up stack), after removing the volumes made just now"
  fi
  echo
  echo "Next (2.): deploy the stack $project at release $release: that release's compose.portainer.yaml, the stack's"
  echo "variables, the same stack name. Once it runs: $0 --project $project --from $from --confirm"
  exit 0
fi

# --- 2. The stack at the backup's release ---------------------------------------------------------------------------
step "2. the stack runs at the backup's release"
kalla_pg="$(container kalla-postgres)"; gateway_pg="$(container postgres)"
[ -n "$kalla_pg" ] && [ "$(docker inspect -f '{{.State.Status}}' "$kalla_pg")" = running ] \
  || die "no running kalla-postgres in the stack $project: deploy the stack at release $release first"
if [ "$joined" = yes ]; then
  [ -n "$gateway_pg" ] && [ "$(docker inspect -f '{{.State.Status}}' "$gateway_pg")" = running ] \
    || die "the backup holds gatewaydb, but the stack $project has no running postgres"
fi
mismatch=""
for c in $(containers); do
  service="$(service_of "$c")"; want="$(image_of "$service")"
  [ -n "$want" ] || continue
  have="$(docker inspect -f '{{.Config.Image}}' "$c")"
  [ "$have" = "$want" ] || mismatch="$mismatch
  $service: $have, the backup's $want"
done
[ -z "$mismatch" ] || die "the stack does not run the backup's release $release:$mismatch
Deploy that release's stack file first: pg_restore --clean drops only what the dump holds, so a newer release's tables would stay"
echo "every service runs the image the backup names"

# The one-shots that run again (5.), in this order.
oneshots="migrations kalla-roles kalla-migrate kalla-bootstrap"
for s in $oneshots; do
  case "$s" in migrations) [ "$joined" = yes ] || continue;; esac
  [ -n "$(container "$s")" ] || die "the stack has no $s container"
done
# Every long-running service (a restart policy) but the two Postgres, running or not: a restore run again after one that
# stopped half-way starts them too.
stop=()
for c in $(containers); do
  case "$(service_of "$c")" in postgres|kalla-postgres) continue;; esac
  case "$(docker inspect -f '{{.HostConfig.RestartPolicy.Name}}' "$c")" in ""|no) ;; *) stop+=("$c");; esac
done
stop_names="$(for c in "${stop[@]}"; do service_of "$c"; done | LC_ALL=C sort | tr '\n' ' ')"

if [ "$confirm" = 0 ]; then
  echo
  echo "Preview, nothing changed. With --confirm this replaces the stack's databases and then:"
  echo "  stops ${stop_names:-nothing}"
  echo "  restores $([ "$joined" = yes ] && echo "gatewaydb, then ")ragdb (pg_restore --clean --if-exists)"
  echo "  deletes integration-secrets/Kalla/* and runs $oneshots again"
  echo "  restores the uploads, starts what it stopped and queues a reprocess or a sync of every source"
  exit 0
fi

# --- 3. Stop the application services -------------------------------------------------------------------------------
step "3. stopping the application services: $stop_names"
[ "${#stop[@]}" = 0 ] || docker stop "${stop[@]}" >/dev/null

# --- 4. The databases -----------------------------------------------------------------------------------------------
# As the superuser over the container's own socket (with its password file in the gateway's postgres, as its
# Restore-Database.ps1; by peer in kalla-postgres), from standard input. --clean --if-exists drops what the dump holds
# first; the roles are the cluster's and stay.
if [ "$joined" = yes ]; then
  step "4. gatewaydb"
  # shellcheck disable=SC2016 # expanded by the container's shell
  docker exec -i "$gateway_pg" sh -c 'PGPASSWORD="$(cat /run/postgres-secrets/bootstrap_password)" exec pg_restore -U postgres \
    -d gatewaydb --clean --if-exists --exit-on-error --single-transaction' < "$from/gatewaydb.dump" \
    || die "restoring gatewaydb failed; the services stay stopped"
fi
# ragdb with --create as well: --clean alone fails on its partitioned tables (a partition's primary key can't be dropped
# before its table's), so the database is dropped and created again from the dump, with its grants and settings.
step "4. ragdb"
docker exec -i "$kalla_pg" pg_restore -h /var/run/postgresql -U postgres -d postgres --clean --if-exists --create \
  --exit-on-error < "$from/ragdb.dump" || die "restoring ragdb failed; the services stay stopped"

# --- 5. The credential keys' files, and the one-shots ---------------------------------------------------------------
helper="$(image_of kalla-bootstrap)"
if [ "$joined" = yes ]; then
  step "5. integration-secrets/Kalla/* deleted: the gateway's migrations write them again from the restored database"
  docker run --rm --network none -v "${project}_integration-secrets:/i" --entrypoint /bin/sh "$helper" -c 'rm -f /i/Kalla/*'
fi
# run_once SERVICE: starts the one-shot's container and waits for it to exit 0.
run_once() {
  local c; c="$(container "$1")"
  docker start "$c" >/dev/null
  local code; code="$(timeout "$timeout" docker wait "$c")" || die "$1 did not finish within ${timeout}s"
  [ "$code" = 0 ] || { docker logs --tail 30 "$c" >&2 || true; die "$1 exited $code"; }
  echo "ok: $1"
}
for s in $oneshots; do
  case "$s" in migrations) [ "$joined" = yes ] || continue;; esac
  run_once "$s"
done

# --- 6. The uploads, then the services ------------------------------------------------------------------------------
step "6. the uploads into kalla-blobs"
docker run --rm -i --network none -v "${project}_kalla-blobs:/blobs" --entrypoint /bin/sh "$helper" \
  -c 'mkdir -p /blobs/rag && cd /blobs/rag && tar -xpf -' < "$from/uploads.tar" || die "restoring the uploads failed"
echo "restored $(tar -tf "$from/uploads.tar" | grep -cv '/$' || true) files below rag/uploads/"
step "6. starting the services"
# The gateway's first (redis, gateway, adminapi), then Källa's: kalla-admin's first organisation sync reads the gateway
# right after its start, and would otherwise wait out its interval.
# healthy CONTAINER...: each runs, and is healthy where it has a health check.
healthy() {
  local c
  for c in "$@"; do
    case "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$c")" in
      healthy|running) ;;
      *) return 1;;
    esac
  done
}
gateway_side=(); kalla_side=()
for c in "${stop[@]}"; do
  case "$(service_of "$c")" in kalla-*) kalla_side+=("$c");; *) gateway_side+=("$c");; esac
done
deadline=$((SECONDS + timeout))
for wave in gateway kalla; do
  if [ "$wave" = gateway ]; then group=(${gateway_side[@]+"${gateway_side[@]}"}); else group=(${kalla_side[@]+"${kalla_side[@]}"}); fi
  [ "${#group[@]}" = 0 ] && continue
  docker start "${group[@]}" >/dev/null
  until healthy "${group[@]}"; do
    [ "$SECONDS" -lt "$deadline" ] || die "the services were not healthy within ${timeout}s: docker ps -a --filter label=com.docker.compose.project=$project"
    sleep 2
  done
done
echo "every service runs, and each with a health check is healthy"

# --- 7. Reprocess and re-crawl --------------------------------------------------------------------------------------
# The jobs Källa's admin queues for "Fetch now" and for a published pipeline (class sync, priority 10, one per source
# by its dedup key), by SQL: an upload's raw content is the upload itself, so a forced reprocess from detect makes its
# derived blobs again; every other source's raw content was a derived blob, so it is fetched again by a sync, forced so a
# crawl sends no stored validators (a 304 would point at a raw blob the backup doesn't hold). Paused sources are left
# as they are.
# The key may be held already (#1668), by a job the backup brought or one the worker queued since step 6. A sync that waits
# and has no run yet becomes the forced one, and a scheduled one keeps its place in the schedule; one after a settings change
# becomes a manual one, since it would fetch a URL list's new addresses only. Any other job there gets a key of its own.
# A run of a fetched source that has begun is cancelled by the worker's own command, as the admin does it: the forced sync
# fetches all its pages, and waits until it has ended. An upload source's run goes on. The lock keeps the worker from
# queueing in between.
step "7. a reprocess of each upload source, a sync of every other source"
queued="$(docker exec -i "$kalla_pg" psql -X -q -t -A -v ON_ERROR_STOP=1 -h /var/run/postgresql -U postgres -d ragdb <<'SQL'
BEGIN;
SET LOCAL lock_timeout = '60s';
LOCK TABLE content."Jobs" IN SHARE ROW EXCLUSIVE MODE;
CREATE TEMP TABLE active ON COMMIT DROP AS
  SELECT s."Id", s."Type", s."Classification", c."DepartmentId", c."OwnerTeamId", 'sync:' || s."Id" AS key
  FROM config."Sources" s JOIN config."Collections" c ON c."Id" = s."CollectionId"
  WHERE s."DeletedAt" IS NULL AND c."DeletedAt" IS NULL AND s."State" = 'active';
CREATE TEMP TABLE forced ON COMMIT DROP AS
  SELECT j."Id" FROM content."Jobs" j JOIN active a ON a.key = j."DedupKey"
  WHERE j."State" = 'queued' AND a."Type" <> 'upload' AND j."Payload"->>'kind' = 'sync' AND j."Payload"->>'runId' IS NULL
    AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = j."Id");
UPDATE content."Jobs"
SET "Payload" = ("Payload" - 'incremental') || '{"force": true}'
                || CASE WHEN "Payload"->>'trigger' = 'config-change' THEN '{"trigger": "manual"}'::jsonb ELSE '{}'::jsonb END,
    "Priority" = 10, "AvailableAt" = now(), "Attempts" = 0
WHERE "Id" IN (SELECT "Id" FROM forced);
UPDATE content."Jobs" j SET "DedupKey" = j."DedupKey" || ':restored:' || j."Id"
FROM active a
WHERE a.key = j."DedupKey" AND j."State" IN ('queued','running') AND j."Id" NOT IN (SELECT "Id" FROM forced);
CREATE TEMP TABLE begun ON COMMIT DROP AS
  SELECT r."Id", r."Classification", a."DepartmentId" FROM content."Runs" r JOIN active a ON a."Id" = r."SourceId"
  WHERE r."State" = 'running' AND a."Type" <> 'upload';
-- A run's first job has the run's id and no "RunId", by which the command finds the jobs to stop.
UPDATE content."Jobs" j SET "RunId" = b."Id" FROM begun b WHERE j."Id" = b."Id" AND j."State" IN ('queued','running');
INSERT INTO content."Jobs" ("Id", "Class", "Priority", "DepartmentId", "Classification", "DedupKey", "Payload", "AvailableAt",
                            "MaxAttempts", "RunId")
SELECT gen_random_uuid(), 'command', 10, b."DepartmentId", b."Classification", 'cancel:' || b."Id",
       jsonb_build_object('kind', 'cancel-run', 'runId', b."Id"), now(), 3, b."Id"
FROM begun b
WHERE NOT EXISTS (SELECT 1 FROM content."Jobs" j WHERE j."DedupKey" = 'cancel:' || b."Id" AND j."State" IN ('queued','running'));
INSERT INTO content."Jobs" ("Id", "Class", "Priority", "DepartmentId", "TeamId", "Classification", "DedupKey", "Payload",
                            "AvailableAt", "MaxAttempts")
SELECT gen_random_uuid(), 'sync', 10, a."DepartmentId", a."OwnerTeamId", a."Classification", a.key,
       CASE WHEN a."Type" = 'upload'
            THEN jsonb_build_object('sourceId', a."Id", 'kind', 'reprocess', 'trigger', 'manual', 'force', true, 'fromStage', 'detect')
            ELSE jsonb_build_object('sourceId', a."Id", 'kind', 'sync', 'trigger', 'manual', 'force', true) END,
       now(), 3
FROM active a
WHERE NOT EXISTS (SELECT 1 FROM content."Jobs" j WHERE j."DedupKey" = a.key AND j."State" IN ('queued','running'));
SELECT count(*) FILTER (WHERE "Type" = 'upload') || ' ' || count(*) FILTER (WHERE "Type" <> 'upload') || ' ' || (SELECT count(*) FROM begun)
FROM active;
COMMIT;
SQL
)" || die "queueing the reprocess and the syncs failed: the data is restored; start them in Källa's admin"
read -r reprocesses syncs begun <<<"$queued"
echo "queued $reprocesses reprocess and $syncs sync jobs; the worker runs them (Källa's admin, the sources' runs)"
[ "$begun" = 0 ] || echo "runs cancelled because the forced syncs replace them: $begun"

echo
echo "The stack $project is restored from $from (release $release)."
echo "Next: deploy/escrow-keys.sh --project $project --verify <escrow set> (PASS); then, if the stack should run a newer"
echo "release, upgrade it as any upgrade. Open WebUI's chats are not restored."
