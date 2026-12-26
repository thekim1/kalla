#!/usr/bin/env bash
# Backup and restore test of the Portainer stack (release.yml, after the boot test; repo-and-deployment §7.4): starts a
# compose.portainer.yaml the way portainer-boot.sh does (the profile openwebui), then
#
#   1. escrows the keys (escrow-keys.sh --project: Källa's set and the gateway's two);
#   2. changes a value in the seeded Settings row and adds a marker row (an audit entry) by SQL in kalla-postgres;
#   3. writes a known file into kalla-blobs' rag/uploads/;
#   3b. adds a default embedding profile, so kalla-admin builds the handbook's knowledge base (an active upload source
#      with its files, uploaded the way an editor's are), and a collection with an active and a paused URL-list source,
#      and waits until the handbook's first run has finished and no sync job or run is open; then adds four more active
#      URL-list sources whose sync key is taken (#1668): by a scheduled sync that waits, by one after a settings change, by a
#      later job of a run that has begun, and by the first job of another;
#   4. backs up (backup-stack.sh), removes the stack and every volume, restores the escrow set (restore-stack.sh
#      --keys), deploys the stack again from the same file, and restores (restore-stack.sh --confirm);
#
# and checks that:
#   - the Settings value and the marker row are back, and the file is byte-identical;
#   - step 7 queued a reprocess of the upload source and a sync of the active URL-list source, and nothing for the
#     paused one; the worker runs both jobs to the end and each run reaches a final state. The test gateway has no
#     embedding model, so the reprocess fails each document at the gateway (after reading the restored upload, not on
#     a missing or damaged blob); the URL-list's address does not resolve, so its run skips it and succeeds;
#   - step 7 made the two waiting syncs the forced ones, the first with its place in the schedule, and had the two begun
#     runs cancelled before their sources' forced syncs; every one of these runs asks for its pages without validators;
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

echo "== 3b. sources: the handbook's upload source, an active and a paused URL-list source"
active_list=00000000-0000-0000-0000-00000000a002
paused_list=00000000-0000-0000-0000-00000000a003
waiting_list=00000000-0000-0000-0000-00000000a004; waiting_job=00000000-0000-0000-0000-00000000b004
changed_list=00000000-0000-0000-0000-00000000a006; changed_job=00000000-0000-0000-0000-00000000b006
begun_list=00000000-0000-0000-0000-00000000a005; begun_job=00000000-0000-0000-0000-00000000b005; begun_run=00000000-0000-0000-0000-00000000c005
first_list=00000000-0000-0000-0000-00000000a007; first_job=00000000-0000-0000-0000-00000000b007   # a first job's id is its run's
psql_kalla >/dev/null <<SQL || fail "could not add the embedding profile, the collection and the sources"
INSERT INTO config."EmbeddingProfiles" ("Id", "Name", "GatewayModel", "Dimensions", "Distance", "MaxInputTokens", "IsDefault",
                                        "State", "MaxResidency", "UpdatedAt")
VALUES ('00000000-0000-0000-0000-0000000e0001', 'restore-test', 'restore-test-embedding', 8, 'cosine', 512, true, 'active', 'OnPrem', now());
INSERT INTO config."Collections" ("Id", "Slug", "Name", "Classification", "EmbeddingProfileId", "RetrievalSettings", "UpdatedAt", "DepartmentId")
SELECT '00000000-0000-0000-0000-0000000c0001', 'restore-test', 'Restore test', 'internal', '00000000-0000-0000-0000-0000000e0001', '{}', now(), "Id"
FROM config."Departments" ORDER BY "Id" LIMIT 1;
INSERT INTO config."Sources" ("Id", "CollectionId", "Type", "Name", "Classification", "Settings", "PipelineId", "State", "UpdatedAt")
SELECT v.id::uuid, '00000000-0000-0000-0000-0000000c0001', 'url-list', v.name, 'internal', v.settings::jsonb, p."Id", v.state, now()
FROM (VALUES ('$active_list', 'Pages', '{"urls":["https://restore-test.invalid/page"]}', 'active'),
             ('$paused_list', 'Paused pages', '{"urls":["https://restore-test.invalid/paused"]}', 'paused')) v(id, name, settings, state)
JOIN config."Pipelines" p ON p."Name" = 'url-list';
SQL
handbook_source() { psql_kalla -c "SELECT s.\"Id\" FROM config.\"Sources\" s JOIN config.\"Collections\" c ON c.\"Id\" = s.\"CollectionId\"
  WHERE c.\"Kind\" = 'handbook' AND s.\"Type\" = 'upload' AND s.\"State\" = 'active' AND s.\"DeletedAt\" IS NULL"; }
# Quiet: the handbook's files are documents, its first run has finished, and no sync job or run is open.
quiet() {
  local id; id="$(handbook_source)"; [ -n "$id" ] || return 1
  [ "$(psql_kalla -c "SELECT (SELECT count(*) FROM content.\"Documents\" WHERE \"SourceId\" = '$id' AND \"DeletedAt\" IS NULL) > 0
    AND EXISTS (SELECT 1 FROM content.\"Runs\" WHERE \"SourceId\" = '$id' AND \"State\" <> 'running')
    AND NOT EXISTS (SELECT 1 FROM content.\"Runs\" WHERE \"State\" = 'running')
    AND NOT EXISTS (SELECT 1 FROM content.\"Jobs\" WHERE \"Class\" = 'sync' AND \"State\" IN ('queued', 'running'))")" = t ]
}
wait_for "$wait_timeout" quiet || fail "kalla-admin built no handbook upload source, or its first run did not finish"
upload_source="$(handbook_source)"
documents="$(psql_kalla -c "SELECT count(*) FROM content.\"Documents\" WHERE \"SourceId\" = '$upload_source' AND \"DeletedAt\" IS NULL")"
[ "$(psql_kalla -c "SELECT count(*) FROM content.\"Jobs\" WHERE \"DedupKey\" LIKE ANY (ARRAY['sync:$upload_source', 'sync:$active_list%', 'sync:$paused_list%'])")" = 0 ] \
  || fail "a sync or reprocess of the test's sources is queued before the backup"
ok "the handbook's upload source $upload_source holds $documents documents; URL-list sources $active_list (active) and $paused_list (paused)"
# Four sources whose key sync:<source> is taken in the backup. The jobs are ready tomorrow, so the worker leaves them alone.
psql_kalla >/dev/null <<SQL || fail "could not add the sources with a sync job of their own"
BEGIN;
INSERT INTO config."Sources" ("Id", "CollectionId", "Type", "Name", "Classification", "Settings", "PipelineId", "State", "UpdatedAt")
SELECT v.id::uuid, s."CollectionId", s."Type", v.name, s."Classification", s."Settings", s."PipelineId", 'active', now()
FROM config."Sources" s, (VALUES ('$waiting_list', 'Waiting sync'), ('$changed_list', 'Changed settings'), ('$begun_list', 'Begun run'),
  ('$first_list', 'Begun run, first job')) v(id, name) WHERE s."Id" = '$active_list';
INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "PipelineVersionId", "Phase", "State",
                            "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd")
SELECT v.id::uuid, s."Id", s."Classification", 'sync', 'schedule', p."PublishedVersionId", v.phase, 'running', 0, 0, 0, 0, 0, 0, 0
FROM (VALUES ('$begun_run', '$begun_list', 'fetch'), ('$first_job', '$first_list', 'list')) v(id, source, phase)
JOIN config."Sources" s ON s."Id" = v.source::uuid JOIN config."Pipelines" p ON p."Id" = s."PipelineId";
INSERT INTO content."Jobs" ("Id", "Class", "Priority", "DepartmentId", "Classification", "DedupKey", "Payload", "AvailableAt", "MaxAttempts", "RunId")
SELECT v.id::uuid, 'sync', 0, c."DepartmentId", s."Classification", 'sync:' || s."Id", v.payload::jsonb, now() + interval '1 day', 3, v.run::uuid
FROM (VALUES
  ('$waiting_job', '$waiting_list', NULL, '{"sourceId":"$waiting_list","kind":"sync","trigger":"schedule","scheduledFor":"2026-01-01T02:00:00Z","incremental":true}'),
  ('$changed_job', '$changed_list', NULL, '{"sourceId":"$changed_list","kind":"sync","trigger":"config-change"}'),
  ('$begun_job', '$begun_list', '$begun_run', '{"sourceId":"$begun_list","runId":"$begun_run","kind":"sync","trigger":"schedule","phase":"fetch"}'),
  ('$first_job', '$first_list', NULL, '{"sourceId":"$first_list","kind":"sync","trigger":"schedule"}')
) v(id, source, run, payload)
JOIN config."Sources" s ON s."Id" = v.source::uuid JOIN config."Collections" c ON c."Id" = s."CollectionId";
COMMIT;
SQL
ok "URL-list sources $waiting_list and $changed_list with a sync that waits, $begun_list and $first_list with the job of a run that has begun"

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
bash "$deploy/restore-stack.sh" --project "$project" --from "$work/backups" --confirm | tee "$work/restore.log" \
  || fail "restore-stack.sh --confirm failed"
grep -qx 'queued 1 reprocess and 5 sync jobs.*' "$work/restore.log" || fail "step 7 did not report one reprocess and five syncs"
grep -qx 'runs cancelled because the forced syncs replace them: 2' "$work/restore.log" || fail "step 7 did not report the two runs that had begun"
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

echo "== the reprocess and the sync step 7 queued"
# One job per active source, by the key step 7 gives it; none for the paused source.
job_of() { psql_kalla -c "SELECT \"Id\" || ' ' || (\"Payload\"->>'kind') FROM content.\"Jobs\" WHERE \"DedupKey\" = 'sync:$1'"; }
reprocess="$(job_of "$upload_source")"; sync="$(job_of "$active_list")"
[ "${reprocess#* }" = reprocess ] || fail "step 7 queued '$reprocess' for the upload source, expected one reprocess"
[ "${sync#* }" = sync ] || fail "step 7 queued '$sync' for the active URL-list source, expected one sync"
[ "$(psql_kalla -c "SELECT count(*) FROM content.\"Jobs\" WHERE \"DedupKey\" LIKE 'sync:$paused_list%'")" = 0 ] \
  || fail "step 7 queued a job for the paused source"
reprocess="${reprocess% *}"; sync="${sync% *}"
# The sync that waited is the forced one now: the same job, still for its place in the schedule, no longer incremental.
[ "$(psql_kalla -c "SELECT \"Id\" || ' ' || (\"Payload\"->>'force') || ' ' || (\"Payload\"->>'scheduledFor') || ' ' || (\"Payload\" ? 'incremental')
  FROM content.\"Jobs\" WHERE \"DedupKey\" = 'sync:$waiting_list'")" = "$waiting_job true 2026-01-01T02:00:00Z false" ] \
  || fail "step 7 did not turn the waiting sync into the forced one"
[ "$(psql_kalla -c "SELECT \"Id\" || ' ' || (\"Payload\"->>'force') || ' ' || (\"Payload\"->>'trigger') FROM content.\"Jobs\" WHERE \"DedupKey\" = 'sync:$changed_list'")" \
  = "$changed_job true manual" ] || fail "step 7 did not turn the sync after a settings change into a forced one"
forced_behind() { psql_kalla -c "SELECT \"Id\" FROM content.\"Jobs\" WHERE \"DedupKey\" = 'sync:$1' AND \"Payload\"->>'force' = 'true'"; }
behind="$(forced_behind "$begun_list")"; behind_first="$(forced_behind "$first_list")"
[ -n "$behind" ] && [ "$behind" != "$begun_job" ] && [ -n "$behind_first" ] && [ "$behind_first" != "$first_job" ] \
  || fail "step 7 queued no forced sync behind a run that had begun"
# A job's first run has the job's id. Done: both jobs left the queue and both runs are final.
finished() {
  [ "$(psql_kalla -c "SELECT count(*) FROM content.\"Jobs\" j JOIN content.\"Runs\" r ON r.\"Id\" = j.\"Id\"
    WHERE j.\"Id\" IN ('$reprocess', '$sync', '$waiting_job', '$changed_job', '$behind', '$behind_first') AND j.\"State\" NOT IN ('queued', 'running') AND r.\"State\" <> 'running'")" = 6 ]
}
wait_for "$wait_timeout" finished || fail "the worker did not finish the reprocess and the syncs: $(psql_kalla -c "SELECT string_agg(\"Id\" || ' ' || \"State\" || ' ' || coalesce(\"LastError\", ''), '; ') FROM content.\"Jobs\" WHERE \"Id\" IN ('$reprocess', '$sync', '$waiting_job', '$changed_job', '$begun_job', '$behind', '$first_job', '$behind_first')")"
run_line() { psql_kalla -c "SELECT r.\"Kind\" || ' ' || r.\"State\" || ', job ' || j.\"State\" || ', items: ' ||
  coalesce((SELECT string_agg(\"Outcome\" || coalesce(' ' || \"Reason\", '') || ' x' || n, ', ' ORDER BY \"Outcome\", \"Reason\")
            FROM (SELECT \"Outcome\", \"Reason\", count(*) n FROM content.\"RunItems\" WHERE \"RunId\" = r.\"Id\" GROUP BY 1, 2) i), 'none')
  FROM content.\"Runs\" r JOIN content.\"Jobs\" j ON j.\"Id\" = r.\"Id\" WHERE r.\"Id\" = '$1'"; }
echo "  the upload source's reprocess: $(run_line "$reprocess")"
echo "  the URL-list source's sync: $(run_line "$sync")"
echo "  the scheduled sync that waited: $(run_line "$waiting_job")"
echo "  the sync after a settings change: $(run_line "$changed_job")"
echo "  the forced syncs behind the begun runs: $(run_line "$behind"); $(run_line "$behind_first")"
for job in "$reprocess" "$sync" "$waiting_job" "$changed_job" "$behind" "$behind_first"; do
  [ "$(psql_kalla -c "SELECT \"State\" FROM content.\"Jobs\" WHERE \"Id\" = '$job'")" = succeeded ] \
    || fail "the worker gave up on job $job: $(run_line "$job")"
done
# Each sync's run is a revalidating one (no validators), and the begun runs ended cancelled, with their jobs, before the forced ones.
[ "$(psql_kalla -c "SELECT count(*) FROM content.\"Runs\" WHERE \"Id\" IN ('$sync', '$waiting_job', '$changed_job', '$behind', '$behind_first') AND \"Report\"->'mode'->>'revalidate' = 'true'")" = 5 ] \
  || fail "a forced sync's run does not revalidate"
ended_before() { psql_kalla -c "SELECT b.\"State\" || ' ' || j.\"State\" || ' ' || (b.\"FinishedAt\" <= f.\"StartedAt\") FROM content.\"Runs\" b, content.\"Runs\" f, content.\"Jobs\" j
  WHERE b.\"Id\" = '$1' AND j.\"Id\" = '$2' AND f.\"Id\" = '$3'"; }
[ "$(ended_before "$begun_run" "$begun_job" "$behind")" = "cancelled cancelled true" ] \
  || fail "the run that had begun was not cancelled, with its job, before its source's forced sync"
[ "$(ended_before "$first_job" "$first_job" "$behind_first")" = "cancelled cancelled true" ] \
  || fail "the run whose first job was open was not cancelled, with that job, before its source's forced sync"
# The reprocess went through every restored document, and none failed for want of its upload.
[ "$(psql_kalla -c "SELECT count(DISTINCT \"Identity\") FROM content.\"RunItems\" WHERE \"RunId\" = '$reprocess'")" = "$documents" ] \
  || fail "the reprocess did not go through all $documents documents: $(run_line "$reprocess")"
[ "$(psql_kalla -c "SELECT count(*) FROM content.\"RunItems\" WHERE \"RunId\" = '$reprocess' AND (\"Reason\" LIKE 'raw.%' OR \"Reason\" LIKE 'blob%')")" = 0 ] \
  || fail "the reprocess could not read restored uploads: $(run_line "$reprocess")"
ok "step 7 queued a reprocess of the upload source and a forced sync of each active URL-list source, none for the paused one; the worker finished them, each run is final"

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
