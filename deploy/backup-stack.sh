#!/usr/bin/env bash
# Backup of a Portainer stack (repo-and-deployment §7.4, Decisions "Postgres hosting"): the stack has no pgBackRest, so
# this writes, while the stack runs:
#   ragdb.dump       a pg_dump -Fc of Källa's database, in kalla-postgres
#   gatewaydb.dump   a pg_dump -Fc of the gateway's database, in its postgres (a stack that holds the gateway)
#   uploads.tar      kalla-blobs' rag/uploads/ as stored (encrypted with the blob master keys of the escrow set)
#   MANIFEST         the project, the time, the release and each service's image, which restore-stack.sh deploys first
#   SHA256SUMS
# into DIR/kalla-backup-<project>-<UTC time>/. The databases are dumped before the uploads are copied, so every upload a
# dumped row names is in the copy (uploads are written once). Derived blobs are left out: the restore processes the
# sources again. Open WebUI's data (chats, its users' settings) is not in it. No key is in it either: the escrow set
# (escrow-keys.sh) holds them, and is kept apart from the backups.
#
#   deploy/backup-stack.sh --project NAME --to DIR
#
#   --project NAME   the stack's name (its Compose project): its containers are found by their labels
#   --to DIR         an existing directory; each run adds one backup directory to it
#
# Run it as a user who may run docker, from the operator's scheduler (cron, a systemd timer). Exit status 0 when the
# backup is complete; otherwise non-zero and one line "backup-stack: FAILED ..." on standard error, and no partial
# backup is left. It writes no metrics file.
set -euo pipefail
umask 077

project=""; dest=""
usage() { sed -n '2,22p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit "${1:-0}"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --project) project="${2:-}"; shift 2;;
    --to) dest="${2:-}"; shift 2;;
    -h|--help) usage 0;;
    *) echo "unknown argument: $1" >&2; usage 1;;
  esac
done
[ -n "$project" ] && [ -n "$dest" ] || usage 1

set_dir=""
fail() {
  [ -z "$set_dir" ] || rm -rf "$set_dir"
  echo "backup-stack: FAILED for the stack $project: $*" >&2
  exit 1
}
trap 'fail "a command failed (line $LINENO)"' ERR
trap 'fail "stopped by a signal"' INT TERM

[ -d "$dest" ] || fail "$dest is not a directory"
dest="$(realpath "$dest")"

# container SERVICE: the stack's running container of SERVICE (empty when there is none).
container() {
  docker ps -q --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=$1" | head -n 1
}
kalla_pg="$(container kalla-postgres)"; [ -n "$kalla_pg" ] || fail "no running kalla-postgres in the stack $project"
gateway_pg="$(container postgres)"
# A stack that holds the gateway (its postgres service exists) is backed up with gatewaydb or not at all.
if [ -z "$gateway_pg" ] && [ -n "$(docker ps -a -q --filter "label=com.docker.compose.project=$project" \
  --filter label=com.docker.compose.service=postgres)" ]; then
  fail "the gateway's postgres in the stack $project is not running"
fi
# The image whose shell reads the blob volume: kalla-bootstrap's, as escrow-keys.sh uses it.
helper="$(docker ps -a --filter "label=com.docker.compose.project=$project" \
  --filter label=com.docker.compose.service=kalla-bootstrap --format '{{.Image}}' | head -n 1)"
[ -n "$helper" ] || fail "no kalla-bootstrap container in the stack $project"
docker volume inspect "${project}_kalla-blobs" >/dev/null 2>&1 || fail "no volume ${project}_kalla-blobs"

started="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
set_dir="$dest/kalla-backup-$project-$(date -u +%Y%m%dT%H%M%SZ)"
[ ! -e "$set_dir" ] || { d="$set_dir"; set_dir=""; fail "$d already exists"; }
mkdir -m 0700 "$set_dir"

# The superuser over the container's own socket: by peer in kalla-postgres, with its password file in the gateway's
# (as the gateway's Backup-Database.ps1 does). The dump goes to standard output: nothing is written in the container.
docker exec "$kalla_pg" pg_dump -h /var/run/postgresql -U postgres -d ragdb -Fc > "$set_dir/ragdb.dump" \
  || fail "pg_dump of ragdb failed"
if [ -n "$gateway_pg" ]; then
  # shellcheck disable=SC2016 # expanded by the container's shell
  docker exec "$gateway_pg" sh -c 'PGPASSWORD="$(cat /run/postgres-secrets/bootstrap_password)" exec pg_dump -U postgres -d gatewaydb -Fc' \
    > "$set_dir/gatewaydb.dump" || fail "pg_dump of gatewaydb failed"
fi
# The uploads as stored, owners and modes kept.
docker run --rm --network none -v "${project}_kalla-blobs:/blobs:ro" --entrypoint /bin/sh "$helper" -c '
  cd /blobs/rag && if [ -d uploads ]; then tar -cf - uploads; else mkdir -p /tmp/e/uploads && tar -cf - -C /tmp/e uploads; fi' \
  > "$set_dir/uploads.tar" || fail "copying kalla-blobs' uploads failed"

# What restore-stack.sh deploys before it restores: each service's image as the stack names it (pinned by digest), and
# the release, from kalla-api's image tag.
images="$(docker ps -a -q --filter "label=com.docker.compose.project=$project" \
  | xargs docker inspect -f '{{index .Config.Labels "com.docker.compose.service"}} {{.Config.Image}}' | LC_ALL=C sort -u)"
release="$(awk '$1 == "kalla-api" { print $2 }' <<< "$images" | sed -E 's/@sha256:.*$//; s/^.*:([^:/]+)$/\1/')"
{
  echo "Källa stack backup (repo-and-deployment §7.4)"
  echo "project:  $project"
  echo "host:     $(hostname -f 2>/dev/null || hostname)"
  echo "created:  $started"
  echo "release:  ${release:-unknown}"
  echo "gateway:  $([ -n "$gateway_pg" ] && echo yes || echo no)"
  echo
  echo "Restore: deploy/restore-stack.sh --project <stack> --from <this directory> --keys <escrow set>, then deploy the"
  echo "stack at the release above with the images below, then deploy/restore-stack.sh --project <stack> --from <this"
  echo "directory> --confirm."
  echo
  while read -r service image; do [ -z "$service" ] || echo "image $service $image"; done <<< "$images"
} > "$set_dir/MANIFEST"
files=(MANIFEST ragdb.dump uploads.tar); [ -z "$gateway_pg" ] || files+=(gatewaydb.dump)
(cd "$set_dir" && sha256sum "${files[@]}" > SHA256SUMS)
# A dump that pg_restore cannot list is no backup.
docker exec -i "$kalla_pg" pg_restore --list < "$set_dir/ragdb.dump" > /dev/null || fail "ragdb.dump does not read back"
if [ -n "$gateway_pg" ]; then
  docker exec -i "$gateway_pg" pg_restore --list < "$set_dir/gatewaydb.dump" > /dev/null || fail "gatewaydb.dump does not read back"
fi
find "$set_dir" -type f -exec chmod 0400 {} +
chmod 0500 "$set_dir"
sync -f "$set_dir/SHA256SUMS" 2>/dev/null || sync
trap - ERR INT TERM
echo "backed up the stack $project (release ${release:-unknown}) to $set_dir:"
(cd "$set_dir" && du -h "${files[@]}") | sed 's/^/  /'
