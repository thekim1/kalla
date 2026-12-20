#!/usr/bin/env bash
# Backup and restore test of the Portainer stack (release.yml, after the boot test; repo-and-deployment §7.4): starts a
# compose.portainer.yaml the way portainer-boot.sh does (the profile openwebui), then
#
#   1. escrows the keys (escrow-keys.sh --project: Källa's set and the gateway's two);
#   2. changes a value in the seeded Settings row and adds a marker row (an audit entry) by SQL in kalla-postgres;
#   3. writes a known file into kalla-blobs' rag/uploads/;
#   4. backs up (backup-stack.sh), removes the stack and every volume, restores the escrow set (restore-stack.sh
#      --keys), deploys the stack again from the same file, and restores (restore-stack.sh --confirm);
#
# and checks that:
#   - the Settings value and the marker row are back, and the file is byte-identical;
#   - Källa's credential keys are the ones the backed-up gatewaydb issued (integration-secrets/Kalla/* written again
#     from it, with the escrowed Data Protection certificate), and the gateway accepts each of them;
#   - Open WebUI's escrowed key opens kalla-api's /v1/models (the escrowed pepper and the restored client);
#   - kalla-admin's organisation sync succeeds after the restore: its log line "Organisation sync wrote …" and no
#     failure since the services were started again, and its health check (/health/ready) answers Healthy;
#   - the escrow set verifies against the restored stack.
#
#   deploy/tests/portainer-restore.sh STACK.yaml [options]
#
# Options:
#   --env-example FILE      the variables file [../portainer/stack.env.example]
#   --port-offset N         added to every default port [20000]
#   --compose-file FILE     an extra Compose file after the stack (repeatable)
#   --project NAME          the Compose project, which is the stack's name [kalla-portainer-restore]
#   --wait-timeout SECONDS  for each start and wait [900]
#   --keep                  leave the restored stack running
#
# Needs Docker with Compose v2 (Engine 26 or later), curl and jq, and pull access to the stack's images. An earlier
# run's stack of the same project is removed first, volumes included. Exit 0 when every check passed.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
deploy="$(cd "$here/.." && pwd)"
stack=""; example="$here/../portainer/stack.env.example"; offset=20000; project=kalla-portainer-restore
wait_timeout=900; keep=0; files=()
usage() { awk 'NR > 1 && !/^#/ { exit } NR > 1 { sub(/^# ?/, ""); print }' "${BASH_SOURCE[0]}"; exit "${1:-0}"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --env-example) example="$2"; shift 2;;
    --port-offset) offset="$2"; shift 2;;
    --compose-file) files+=(-f "$2"); shift 2;;
    --project) project="$2"; shift 2;;
    --wait-timeout) wait_timeout="$2"; shift 2;;
    --keep) keep=1; shift;;
    -h|--help) usage 0;;
    -*) echo "unknown option: $1" >&2; usage 1;;
    *) [ -z "$stack" ] || usage 1; stack="$1"; shift;;
  esac
done
if [ -z "$stack" ] || [ ! -r "$stack" ]; then usage 1; fi
[ -r "$example" ] || { echo "error: no variables file at $example" >&2; exit 1; }
for tool in docker curl jq; do command -v "$tool" >/dev/null || { echo "error: $tool is required" >&2; exit 1; }; done

# The stack's pins and the variables file are under test: an inherited variable would override them.
while IFS= read -r var; do unset "$var"; done < <(compgen -e | grep -E '_IMAGE$|^(UME|FORS|KALLA)_|^COMPOSE_PROFILES$' || true)

work="$(mktemp -d)"
gateway_port=$((8443 + offset)); gateway_admin_port=$((9443 + offset)); gateway_data_port=$((10443 + offset))
api_port=$((8543 + offset)); admin_port=$((9543 + offset)); openwebui_port=$((3000 + offset))
# The mcp network's fixed subnet differs from the boot test's and the smoke test's, which may run on the same host.
cat > "$work/test.env" <<EOF
COMPOSE_PROFILES=openwebui
FORS_DOMAIN=restore.test
FORS_GATEWAY_PORT=$gateway_port
FORS_ADMIN_PORT=$gateway_admin_port
FORS_DATA_PORT=$gateway_data_port
KALLA_API_PORT=$api_port
KALLA_ADMIN_PORT=$admin_port
KALLA_OPENWEBUI_PORT=$openwebui_port
FORS_GATEWAY_BIND=127.0.0.1
FORS_ADMIN_BIND=127.0.0.1
FORS_DATA_BIND=127.0.0.1
KALLA_API_BIND=127.0.0.1
KALLA_ADMIN_BIND=127.0.0.1
KALLA_OPENWEBUI_BIND=127.0.0.1
KALLA_MCP_SUBNET=${KALLA_MCP_SUBNET:-10.215.17.0/24}
EOF

compose=(docker compose -p "$project" -f "$stack" ${files[@]+"${files[@]}"} --env-file "$example" --env-file "$work/test.env")
dc() { "${compose[@]}" "$@"; }
ok() { echo "ok: $*"; }
fail() {
  echo "error: $*" >&2
  dc ps -a >&2 || true
  # The setup codes are cut, as in portainer-boot.sh.
  dc logs --no-color --tail 40 2>&1 | sed -E 's/(Setup code: )[0-9A-Za-z-]+/\1(hidden)/' >&2 || true
  exit 1
}
cleanup() {
  if [ "$keep" = 1 ]; then
    echo "Kept: docker compose -p $project -f $stack --env-file $example --env-file $work/test.env ..."
    return
  fi
  dc down -v --remove-orphans >/dev/null 2>&1 || true
  docker volume ls -q --filter "label=com.docker.compose.project=$project" | xargs -r docker volume rm >/dev/null 2>&1 || true
  chmod -R u+w "$work" 2>/dev/null || true; rm -rf "$work"
}
trap cleanup EXIT
wait_for() {
  local deadline=$((SECONDS + $1)); shift
  until "$@" >/dev/null 2>&1; do
    [ "$SECONDS" -lt "$deadline" ] || return 1
    sleep 2
  done
}

# up: the stack started as portainer-boot.sh starts it (plain `up -d`, then --wait on the long-running services only).
up() {
  timeout "$wait_timeout" "${compose[@]}" up -d || fail "the stack did not start within ${wait_timeout}s"
  local long_running
  mapfile -t long_running < <(dc config --format json | jq -r '.services | to_entries[] | select((.value.restart // "no") != "no") | .key')
  dc up -d --no-deps --no-recreate --wait --wait-timeout "$wait_timeout" "${long_running[@]}" \
    || fail "the long-running services did not become healthy within ${wait_timeout}s"
}
psql_kalla() { dc exec -T kalla-postgres psql -X -q -t -A -v ON_ERROR_STOP=1 -h /var/run/postgresql -U postgres -d ragdb "$@"; }
# shellcheck disable=SC2016 # expanded by the container's shell
psql_gateway() { dc exec -T postgres sh -c 'PGPASSWORD="$(cat /run/postgres-secrets/bootstrap_password)" exec psql -X -q -t -A -v ON_ERROR_STOP=1 -U postgres -d gatewaydb "$@"' psql "$@"; }
helper="$(grep -m1 '/alpine/openssl@' <<< "$(dc config --images)")"
in_volume() { docker run --rm -i --network none --entrypoint /bin/sh "$@"; }

dc down -v --remove-orphans >/dev/null 2>&1 || true

echo "== the stack (profile openwebui)"
dc pull --quiet || fail "could not pull the stack's images"
start=$SECONDS
up
ok "the stack runs ($((SECONDS - start)) s)"

echo "== 1. the escrow set"
mkdir -p "$work/escrow" "$work/backups"
bash "$deploy/escrow-keys.sh" --project "$project" "$work/escrow" > "$work/escrow.log" || { cat "$work/escrow.log"; fail "escrow-keys.sh failed"; }
sed 's/^/  /' "$work/escrow.log"
for f in fors-secrets/.pepper fors-certs/data-protection.pfx kalla-secrets/api/Security__CacheKeyPepper \
  kalla-secrets/worker/Security__CrawlKeyPepper kalla-secrets/.tool-audit-key kalla-secrets/.openwebui-rag-api-key; do
  grep -q " $f\$" "$work/escrow.log" || fail "the escrow set has no $f"
done
ok "the escrow set holds the gateway's pepper and Data Protection certificate, the two key peppers, the tool audit key and Open WebUI's key"

echo "== 2. data by SQL, 3. a file in uploads/"
marker="restore-marker-$RANDOM$RANDOM"
psql_kalla -c "UPDATE config.\"Settings\" SET \"QuarantineRetentionDays\" = 123" >/dev/null || fail "could not change the Settings row"
psql_kalla -c "INSERT INTO audit.\"AuditLog\" (\"Timestamp\", \"Actor\", \"Action\", \"EntityType\", \"EntityId\")
  VALUES (now(), 'test:restore', '$marker', 'test', 'restore')" >/dev/null || fail "could not add the marker row"
settings_before="$(psql_kalla -c 'SELECT "QuarantineRetentionDays" FROM config."Settings"')"
[ "$settings_before" = 123 ] || fail "the Settings row reads '$settings_before' after the change"
upload="uploads/00000000-0000-0000-0000-00000000c0de/00000000-0000-0000-0000-00000000beef/restore-test"
head -c 65536 /dev/urandom > "$work/upload"
in_volume --user 1654:1654 -v "${project}_kalla-blobs:/blobs" "$helper" \
  -c "mkdir -p \"/blobs/rag/$(dirname "$upload")\" && cat > \"/blobs/rag/$upload\"" < "$work/upload" || fail "could not write the upload"
# The keys the backed-up gatewaydb issued for Källa, by id: a new stack's migrations would create others.
gateway_keys() { psql_gateway -c "SELECT k.\"Id\" FROM \"VirtualKeys\" k JOIN \"Integrations\" i ON i.\"Id\" = k.\"IntegrationId\" WHERE i.\"Name\" = 'Kalla' ORDER BY k.\"Id\""; }
keys_before="$(gateway_keys)" || fail "could not read the gateway's credential keys"
[ -n "$keys_before" ] || fail "the gateway has no credential key of the integration Kalla"
ok "Settings changed, marker row $marker added, a 64 KiB file in rag/$upload; the gateway's keys for Källa noted"

echo "== 4. backup"
bash "$deploy/backup-stack.sh" --project "$project" --to "$work/backups" || fail "backup-stack.sh failed"
backup="$(find "$work/backups" -mindepth 1 -maxdepth 1 -type d -name "kalla-backup-$project-*")"
for f in MANIFEST SHA256SUMS ragdb.dump gatewaydb.dump uploads.tar; do [ -s "$backup/$f" ] || fail "the backup has no $f"; done
grep -q "^image kalla-api .*@sha256:" "$backup/MANIFEST" || fail "the manifest names no pinned kalla-api image"
grep -qx "$upload" <<< "$(tar -tf "$backup/uploads.tar")" || fail "uploads.tar does not hold the file"
ok "the backup holds both dumps, the uploads and a manifest ($(sed -n 's/^release: *//p' "$backup/MANIFEST"))"

echo "== the stack and every volume removed"
dc down -v --remove-orphans >/dev/null 2>&1 || fail "could not remove the stack"
left="$(docker volume ls -q --filter "label=com.docker.compose.project=$project")"
[ -z "$left" ] || fail "volumes left: $left"
ok "no container and no volume of $project left"

echo "== restore: 1. the escrow set"
bash "$deploy/restore-stack.sh" --project "$project" --from "$work/backups" --keys "$work/escrow" || fail "restore-stack.sh --keys failed"
echo "== restore: 2. the stack deployed again"
up
ok "the new stack runs on the escrowed keys"
echo "== restore: preview, then 3.-7."
bash "$deploy/restore-stack.sh" --project "$project" --from "$work/backups" > "$work/preview.log" || { cat "$work/preview.log"; fail "the preview failed"; }
grep -q '^Preview, nothing changed' "$work/preview.log" || fail "the preview did not say it changed nothing"
[ "$(psql_kalla -c 'SELECT "QuarantineRetentionDays" FROM config."Settings"')" != 123 ] || fail "the preview changed the database"
bash "$deploy/restore-stack.sh" --project "$project" --from "$work/backups" --confirm || fail "restore-stack.sh --confirm failed"
# kalla-admin's log since the restore started it again, not before.
restarted="$(docker inspect -f '{{.State.StartedAt}}' "$(dc ps -q kalla-admin)")"

echo "== the data"
[ "$(psql_kalla -c 'SELECT "QuarantineRetentionDays" FROM config."Settings"')" = 123 ] || fail "the Settings value is not back"
[ "$(psql_kalla -c "SELECT count(*) FROM audit.\"AuditLog\" WHERE \"Action\" = '$marker'")" = 1 ] || fail "the marker row is not back"
in_volume -v "${project}_kalla-blobs:/blobs:ro" "$helper" -c "cat \"/blobs/rag/$upload\"" > "$work/upload.restored" \
  || fail "the upload is not back"
cmp -s "$work/upload" "$work/upload.restored" || fail "the restored upload differs from the one written"
[ "$(in_volume -v "${project}_kalla-blobs:/blobs:ro" "$helper" -c "stat -c %u:%g \"/blobs/rag/$upload\"")" = 1654:1654 ] \
  || fail "the restored upload is not the services' (1654:1654)"
ok "the Settings value and the marker row are back; the upload is byte-identical and the services'"

echo "== the gateway's credential keys"
[ "$(gateway_keys)" = "$keys_before" ] || fail "the gateway's keys for Källa are not the backed-up ones"
gw_ca="$work/gateway-ca.pem"
in_volume -v "${project}_fors-certs:/c:ro" "$helper" -c 'cat /c/ca.pem' > "$gw_ca" || fail "could not read the gateway's CA"
for svc in api admin worker; do
  key="$(in_volume -v "${project}_kalla-secrets:/s:ro" "$helper" -c "cat /s/$svc/Gateway__Key")" || fail "kalla-secrets/$svc/Gateway__Key is missing"
  file="$(in_volume -v "${project}_integration-secrets:/i:ro" "$helper" -c "cat /i/Kalla/rag-$svc")" \
    || fail "integration-secrets/Kalla/rag-$svc was not written again"
  [ "$key" = "$file" ] || fail "kalla-$svc's Gateway__Key is not the one the gateway wrote again"
  status="$(curl -sS -o /dev/null -w '%{http_code}' --max-time 15 --cacert "$gw_ca" --resolve "gateway:$gateway_port:127.0.0.1" \
    -H "Authorization: Bearer $key" "https://gateway:$gateway_port/v1/fors/context")"
  [ "$status" = 200 ] || fail "the gateway answered $status to kalla-$svc's key"
done
ok "the backed-up gatewaydb's keys for Källa, written again to integration-secrets and copied to each service; the gateway accepts them"

echo "== Open WebUI's escrowed key"
in_volume -v "${project}_kalla-certs:/c:ro" "$helper" -c 'cat /c/ca.pem' > "$work/ca.pem" || fail "could not read Källa's CA"
owui_key="$(in_volume -v "${project}_kalla-secrets:/s:ro" "$helper" -c 'cat /s/.openwebui-rag-api-key')"
cmp -s <(printf '%s' "$owui_key") <(cat "$(find "$work/escrow" -path '*/kalla-secrets/.openwebui-rag-api-key')") \
  || fail "Open WebUI's key is not the escrowed one"
status="$(curl -sS -o /dev/null -w '%{http_code}' --max-time 15 --cacert "$work/ca.pem" -H "Authorization: Bearer $owui_key" \
  "https://localhost:$api_port/v1/models")"
[ "$status" = 200 ] || fail "kalla-api /v1/models answered $status to Open WebUI's escrowed key"
ok "kalla-api /v1/models = 200 with Open WebUI's escrowed key"

echo "== kalla-admin's organisation sync"
admin_log() { docker logs --since "$restarted" "$(dc ps -q kalla-admin)" 2>&1; }
synced() { grep -q 'Organisation sync wrote' <<< "$(admin_log)"; }
wait_for "$wait_timeout" synced || fail "kalla-admin logged no 'Organisation sync wrote' after the restore"
if grep -E 'Organisation sync (failed|degraded)' <<< "$(admin_log)"; then
  fail "kalla-admin's organisation sync failed after the restore"
fi
grep -m1 'Organisation sync wrote' <<< "$(admin_log)" | sed 's/^/  /'
ready="$(curl -sS --max-time 15 --cacert "$work/ca.pem" "https://localhost:$admin_port/health/ready")"
[ "$ready" = Healthy ] || fail "kalla-admin /health/ready answered '$ready', expected Healthy"
ok "kalla-admin's organisation sync wrote the mirror after the restore, and /health/ready is Healthy"

echo "== the escrow set against the restored stack"
bash "$deploy/escrow-keys.sh" --project "$project" --verify "$work/escrow" > "$work/verify.log" || { cat "$work/verify.log"; fail "--verify failed"; }
grep -q '^PASS' "$work/verify.log" || fail "--verify did not pass"
ok "escrow-keys.sh --verify: PASS"

echo
echo "The Portainer stack was backed up, removed and restored: $(basename "$stack")."
