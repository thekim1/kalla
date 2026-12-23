#!/usr/bin/env bash
# kalla-bootstrap in its Compose form (verify.yml deploy-checks; Decisions "One deployment bootstrap"): deploy/.env from
# init-deployment.sh, then kalla-bootstrap alone, twice, on throwaway volumes, as `up` runs it, and checks:
#
#   - the second run keeps every secret, owner and mode, and issues no certificate again
#   - the gateway's inputs from host directories (a fake gateway on this host): its CA is in the trust store of kalla-api,
#     kalla-admin, kalla-worker and kalla-mcp-kommun, the manifest's keys reach each service, and a key set by hand wins
#   - without the gateway in the stack the TLS proxy (profile proxy) has no gateway blocks and the checklist names none;
#     the log ends at the setup wizard, https://rag-admin.<domain>/setup
#   - the gateway's FORS_OTEL_*, retired in this file only (a line of KALLA_RETIRED_SET marked #@alone), are named on the
#     checklist and in kalla-admin's retired names when set, and the mark is not
#   - kalla-mcp-evenemang's certificate comes with its profile only: without it an upgrade needs nothing of ca.key, which may
#     be kept offline, and the checklist is silent; with it the certificate is the service user's, trusts the gateway's CA and
#     the checklist names a missing provider and credential
#   - the overlays' inputs: the backup target's repo.conf and passphrase (compose.backup.yaml), the repository and the
#     upload copy owned by Postgres and the services' uid, the 24 GB Postgres settings (compose.host-24g.yaml), and
#     ClamAV's 24 GB confs with freshclam's proxy (compose.clamav-conf.yaml)
#   - the blob directories, which kalla-blobs-init made before: 1654:1654, 0750
#   - the host scripts that read the volumes: escrow-keys.sh exports the escrow set and verifies it (by --env-file, and
#     by --project as for a Portainer stack), with the key peppers, the tool audit key and Open WebUI's key, and with
#     the gateway's pepper and Data Protection certificate once the project has the gateway's volumes; cert-expiry.sh
#     reads the certificates
#   - escrow-keys.sh --restore into a new project's volumes before its first start: kalla-bootstrap there keeps the
#     escrowed pepper, keys, role passwords, conversation id key, Data Protection certificate and CA, the gateway's two
#     go into its volumes, and the set verifies against the new project
#   - --verify on media with another deployment's set too takes the project's own set, and a restore from media with
#     several other deployments' sets is refused
#
# Nothing but kalla-bootstrap's image (alpine/openssl) is pulled and nothing else starts; no network is created.
#
#   deploy/tests/compose-bootstrap.sh
#
# Needs Docker with Compose v2.33.1 or later (Engine 26 or later) and openssl.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"; project="kalla-bootstrap-$$"
mkdir -p "$work/images"; cp -R "$repo/deploy" "$work/"; cp -R "$repo/images/clamav" "$work/images/"; rm -f "$work/deploy/.env"
d="$work/deploy"
# The env file in the copy's deploy/, so the run leaves nothing in /etc/kalla.
export KALLA_STATE_DIR="$d"
dc() { docker compose -p "$project" --env-file "$d/.env" "$@"; }
fail() { echo "FAIL: $*" >&2; exit 1; }
ok() { echo "ok: $*"; }
cleanup() {
  dc down -v --remove-orphans >/dev/null 2>&1 || true
  for p in "$project" "$project-restored"; do
    docker ps -aq --filter "label=com.docker.compose.project=$p" | xargs -r docker rm -f >/dev/null 2>&1 || true
    docker volume ls -q --filter "label=com.docker.compose.project=$p" | xargs -r docker volume rm >/dev/null 2>&1 || true
  done
  chmod -R u+w "$work" 2>/dev/null || true; rm -rf "$work"
}
trap cleanup EXIT

# A gateway on this host as its Compose installation leaves it: its CA, and the manifest's keys of kalla-api and kalla-admin.
mkdir -p "$work/gw-certs" "$work/gw-secrets/Kalla" "$work/escrow"
openssl req -x509 -newkey rsa:2048 -nodes -keyout "$work/gw-certs/ca.key" -out "$work/gw-certs/ca.pem" -days 1 \
  -subj /CN=fake-gateway-ca 2>/dev/null
printf api-key-from-manifest > "$work/gw-secrets/Kalla/rag-api"; printf admin-key-from-manifest > "$work/gw-secrets/Kalla/rag-admin"
printf 'worker-key-by-hand\n' > "$work/worker.key"
bash "$d/init-deployment.sh" --domain boot.test --gateway-url https://llm.boot.test --gateway-ca-file "$work/gw-certs/ca.pem" \
  --gateway-secrets-dir "$work/gw-secrets" --gateway-credential-key-file worker="$work/worker.key" \
  --profiles clamav,render,openwebui,proxy --backup-target local --host-memory 24 --freshclam-proxy proxy.boot.test:3128 \
  --yes > "$work/init.log" || { cat "$work/init.log"; fail "init-deployment.sh failed"; }

helper="$(dc config --images kalla-bootstrap)"
in_helper() { docker run --rm --network none --entrypoint /bin/sh "$@"; }
vol() { echo "-v ${project}_$1:/$2:ro"; }
snapshot() {
  # shellcheck disable=SC2046 # one -v option per word
  in_helper $(vol kalla-certs certs) $(vol kalla-secrets secrets) "$helper" -c '
    cd / && sha256sum certs/ca.key certs/ca.pem certs/data-protection.pfx secrets/.pepper secrets/postgres/*_password \
      secrets/api/Security__* secrets/admin/Setup__Secret secrets/worker/Security__CrawlKeyPepper secrets/.render-ws-path \
      secrets/keys/rag-blob-internal secrets/pgbackrest/cipher-pass secrets/.openwebui-rag-api-key
    find certs secrets -exec stat -c "%a %u:%g %n" {} + | sort -k3'
}
run_bootstrap() {
  dc run --rm --no-deps kalla-bootstrap > "$work/bootstrap-$1.log" 2>&1 || { cat "$work/bootstrap-$1.log"; fail "kalla-bootstrap run $1 failed"; }
  grep -q '^kalla-bootstrap: certificates and secrets ready$' "$work/bootstrap-$1.log" \
    || { cat "$work/bootstrap-$1.log"; fail "kalla-bootstrap run $1 did not finish"; }
}

echo "== kalla-bootstrap twice"
run_bootstrap 1; snapshot > "$work/first"
run_bootstrap 2; snapshot > "$work/second"
! grep -q 'issuing certificate' "$work/bootstrap-2.log" || fail "the second run issued certificates again"
diff -u "$work/first" "$work/second" || fail "the second run changed a secret, an owner or a mode"
ok "the second run kept every secret, owner and mode"

echo "== the gateway's inputs from host directories"
cat_in() { in_helper -v "${project}_$1:/v:ro" "$helper" -c "cat /v/$2 2>/dev/null || echo '<none>'"; }
[ "$(cat_in kalla-secrets api/Gateway__Key)" = api-key-from-manifest ] || fail "kalla-api's key is not the manifest's"
[ "$(cat_in kalla-secrets admin/Gateway__Key)" = admin-key-from-manifest ] || fail "kalla-admin's key is not the manifest's"
[ "$(cat_in kalla-secrets worker/Gateway__Key)" = worker-key-by-hand ] || fail "kalla-worker's key is not the one set by hand"
for svc in api admin worker mcp-kommun; do
  cat_in kalla-certs "$svc/ca.pem" | grep -qF "$(sed -n 2p "$work/gw-certs/ca.pem")" || fail "kalla-$svc does not trust the gateway's CA"
done
ok "the gateway's CA is trusted and its manifest's keys reach the services; a key set by hand wins"

echo "== no gateway in the stack"
log="$work/bootstrap-2.log"
conf="$(cat_in kalla-config proxy/nginx.conf)"
for h in rag chat; do grep -q "server_name $h\.boot\.test;" <<< "$conf" || fail "the proxy has no block for $h.boot.test"; done
! grep -q 'server_name llm' <<< "$conf" || fail "the proxy has a gateway block without the gateway"
! grep -qE 'FORS_GATEWAY_HOST|FORS_ADMIN_HOST|gateway.s CA' "$log" || fail "the checklist names the gateway: $(cat "$log")"
grep -q '^kalla-bootstrap: sign-in is set in the setup wizard: https://rag-admin\.boot\.test/setup, ' "$log" \
  || fail "kalla-bootstrap's log does not point at https://rag-admin.boot.test/setup"
ok "no gateway blocks and no gateway note; the log points at https://rag-admin.boot.test/setup"

echo "== the gateway's telemetry variables are retired here"
# A host from before sets FORS_OTEL_*: kalla-bootstrap names them on its checklist and hands kalla-admin the names, without
# the #@alone mark that ends their line of KALLA_RETIRED_SET in this file.
cp "$d/.env" "$work/env-before"
printf "FORS_OTEL_ENDPOINT='https://192.0.2.40:4317'\nFORS_OTEL_TRACES_SAMPLER_ARG='1.0'\n" >> "$d/.env"
run_bootstrap otel
[ "$(cat_in kalla-secrets admin/Deployment__RetiredVariables)" = FORS_OTEL_ENDPOINT,FORS_OTEL_TRACES_SAMPLER_ARG ] \
  || fail "kalla-admin's retired variables are '$(cat_in kalla-secrets admin/Deployment__RetiredVariables)'"
grep -q "FORS_OTEL_ENDPOINT is set and no longer read (Källa's services read KALLA_OTEL_ENDPOINT)" "$work/bootstrap-otel.log" \
  || fail "the checklist does not name FORS_OTEL_ENDPOINT: $(cat "$work/bootstrap-otel.log")"
! grep -q '#@alone' "$work/bootstrap-otel.log" || fail "the checklist names the #@alone mark"
cp "$work/env-before" "$d/.env"
ok "FORS_OTEL_* set on a Compose host are on the checklist and in kalla-admin's retired names, the mark is not"

echo "== the holiday calendar's server has a certificate only with its profile"
owner() { in_helper -v "${project}_$1:/v:ro" "$helper" -c "stat -c '%u:%g %a' /v/$2"; }
cert_files() { in_helper -v "${project}_kalla-certs:/v:ro" "$helper" -c 'cd /v && find . -type f -exec sha256sum {} + | sort -k2'; }
! grep -q 'mcp-evenemang' "$work"/bootstrap-*.log || fail "kalla-bootstrap names the server without its profile"
[ "$(cat_in kalla-certs mcp-evenemang/mcp-evenemang.crt)" = '<none>' ] || fail "a certificate for a server that is not asked for"
# As after an upgrade with ca.key kept offline: every certificate there is valid, so a run needs nothing of it.
in_helper -v "${project}_kalla-certs:/v" -v "$work:/w" "$helper" -c 'cp /v/ca.key /w/ca.key.offline && rm /v/ca.key'
run_bootstrap upgrade
in_helper -v "${project}_kalla-certs:/v" -v "$work:/w" "$helper" -c 'cp /w/ca.key.offline /v/ca.key && chmod 600 /v/ca.key && rm /w/ca.key.offline'
cert_files > "$work/certs-before"
bash "$d/init-deployment.sh" --profiles clamav,render,openwebui,proxy,mcp-evenemang --set KALLA_MCP_EVENEMANG_IMAGE=kalla/mcp-evenemang:test \
  --yes > "$work/init.log" || { cat "$work/init.log"; fail "init-deployment.sh with the profile mcp-evenemang"; }
# Written by hand with a space, which Compose trims: the service starts, so kalla-bootstrap has to see the profile too.
sed -i "s/^COMPOSE_PROFILES=.*/COMPOSE_PROFILES='clamav, render, openwebui, proxy, mcp-evenemang'/" "$d/.env"
grep -qx kalla-mcp-evenemang <<< "$(dc config --services)" || fail "Compose does not start a profile after a space"
run_bootstrap evenemang
grep 'issuing certificate' "$work/bootstrap-evenemang.log" > "$work/issued"
[ "$(cat "$work/issued")" = 'kalla-bootstrap: issuing certificate for mcp-evenemang (DNS:kalla-mcp-evenemang,DNS:localhost)' ] || fail "issued: $(cat "$work/issued")"
for f in crt key; do [ "$(owner kalla-certs "mcp-evenemang/mcp-evenemang.$f" | cut -d' ' -f1)" = 1654:1654 ] || fail "mcp-evenemang.$f is not the service user's"; done
[ "$(owner kalla-certs mcp-evenemang/mcp-evenemang.key)" = "1654:1654 600" ] || fail "the server's key is $(owner kalla-certs mcp-evenemang/mcp-evenemang.key)"
[ "$(cat_in kalla-certs mcp-evenemang/ca.pem)" = "$(cat_in kalla-certs worker/ca.pem)" ] || fail "the server does not trust what kalla-worker trusts"
grep -q 'KALLA_OIDC_AUTHORITY: the profile mcp-evenemang needs the sign-in provider declared; without it kalla-mcp-evenemang does not start' \
  "$work/bootstrap-evenemang.log" || fail "the checklist does not name the missing provider"
grep -q 'KALLA_TOOLS_CLIENT_SECRET: the profile mcp-evenemang runs kalla-mcp-evenemang, but' "$work/bootstrap-evenemang.log" \
  || fail "the checklist does not name the missing credential"
cert_files | grep -v ' \./mcp-evenemang/' | diff "$work/certs-before" - || fail "the profile changed another service's certificate"
[ "$(cat_in kalla-secrets worker/ClamAv__Mode)" = on ] || fail "a space in the profiles turned the malware scan off"
# Off again: the certificate stays as it is, and nothing is said of it.
cert_files > "$work/certs-on"; cp "$work/env-before" "$d/.env"
run_bootstrap evenemang-off; cert_files | diff "$work/certs-on" - || fail "turning the profile off changed a certificate"
! grep -q 'mcp-evenemang' "$work/bootstrap-evenemang-off.log" || fail "kalla-bootstrap names the server after its profile is off"
ok "no certificate, no note and no need of ca.key without the profile; with it the server's own, and the checklist names what is missing"

echo "== the overlays' inputs"
cat_in kalla-secrets pgbackrest/repo.conf | grep -qx 'repo1-type=posix' || fail "no posix repository in repo.conf"
cat_in kalla-secrets pgbackrest/repo.conf | grep -q '^repo1-cipher-pass=.' || fail "no passphrase in repo.conf"
[ "$(owner kalla-pgbackrest-repo .)" = "999:999 755" ] || fail "the repository is $(owner kalla-pgbackrest-repo .), not Postgres's"
[ "$(owner kalla-upload-copy . | cut -d' ' -f1)" = 1654:1654 ] || fail "the upload copy is $(owner kalla-upload-copy .)"
for b in rag spool; do [ "$(owner kalla-blobs "$b")" = "1654:1654 750" ] || fail "blobs/$b is $(owner kalla-blobs "$b")"; done
pg="$(cat_in kalla-config postgres/postgresql.conf)"
for s in 'shared_buffers = 1536MB' 'effective_cache_size = 3500MB' 'maintenance_work_mem = 1GB'; do
  grep -q "^$s" <<< "$pg" || fail "postgresql.conf lacks '$s' for a 24 GB host"
done
cat_in kalla-config clamav/clamd.conf | grep -qx 'ConcurrentDatabaseReload yes' || fail "clamd.conf is not the 24 GB one"
cat_in kalla-config clamav/freshclam.conf | grep -qx 'TestDatabases yes' || fail "freshclam.conf is not the 24 GB one"
cat_in kalla-config clamav/freshclam.conf | grep -qx 'HTTPProxyServer proxy.boot.test' || fail "freshclam.conf has no proxy"
[ "$(owner kalla-config clamav/clamd.conf | cut -d' ' -f2)" = 644 ] || fail "kalla-clamav (uid 1000) cannot read clamd.conf"
ok "repo.conf, the repository's and the upload copy's owners, the blob directories, the 24 GB Postgres and ClamAV settings"

echo "== the host scripts read the volumes"
(cd "$d" && COMPOSE_PROJECT_NAME="$project" bash ./escrow-keys.sh "$work/escrow" > "$work/escrow.log") \
  || { cat "$work/escrow.log"; fail "escrow-keys.sh failed"; }
grep -q '^escrowed 16 files' "$work/escrow.log" || fail "escrow-keys.sh: $(cat "$work/escrow.log")"
for f in api/Security__CacheKeyPepper worker/Security__CrawlKeyPepper .tool-audit-key .openwebui-rag-api-key; do
  grep -q " kalla-secrets/$f\$" "$work/escrow.log" || fail "the escrow set has no kalla-secrets/$f"
done
! grep -q ' fors-' "$work/escrow.log" || fail "the escrow set of a project without the gateway holds the gateway's keys"
(cd "$d" && COMPOSE_PROJECT_NAME="$project" bash ./escrow-keys.sh --verify "$work/escrow" > "$work/verify.log") \
  || { cat "$work/verify.log"; fail "escrow-keys.sh --verify failed"; }
grep -q '^PASS' "$work/verify.log" || fail "escrow-keys.sh --verify did not pass"
# As on a Portainer stack: the project by name, the image from its kalla-bootstrap container.
dc create kalla-bootstrap >/dev/null 2>&1 || fail "docker compose create kalla-bootstrap failed"
bash "$d/escrow-keys.sh" --project "$project" --verify "$work/escrow" > "$work/verify-project.log" \
  || { cat "$work/verify-project.log"; fail "escrow-keys.sh --project --verify failed"; }
COMPOSE_PROJECT_NAME="$project" bash "$d/host/cert-expiry.sh" --env-file "$d/.env" --state-dir "$work/state" > "$work/certs.log" \
  || { cat "$work/certs.log"; fail "cert-expiry.sh failed on fresh certificates"; }
grep -q '^ok: postgres/postgres.crt expires' "$work/certs.log" || fail "cert-expiry.sh did not read postgres.crt"
ok "escrow-keys.sh exports the escrow set and verifies it by --env-file and by --project; cert-expiry.sh reads every certificate"

echo "== a project that holds the gateway too (the Portainer stack)"
# The gateway's two volumes as its bootstrap leaves them: its pepper and its Data Protection certificate join the set.
for v in fors-secrets fors-certs; do
  docker volume create --label "com.docker.compose.project=$project" --label "com.docker.compose.volume=$v" "${project}_$v" >/dev/null
done
in_helper -v "${project}_fors-secrets:/s" -v "${project}_fors-certs:/c" "$helper" -c '
  umask 077 && openssl rand -hex 48 > /s/.pepper && openssl req -x509 -newkey rsa:2048 -nodes -keyout /tmp/k -out /tmp/c \
    -days 1 -subj /CN=fake-gateway-data-protection 2>/dev/null && openssl pkcs12 -export -inkey /tmp/k -in /tmp/c \
    -out /c/data-protection.pfx -passout pass:' || fail "could not write the gateway's keys"
chmod -R u+w "$work/escrow" && rm -rf "$work/escrow" && mkdir "$work/escrow"
bash "$d/escrow-keys.sh" --project "$project" "$work/escrow" > "$work/escrow-joined.log" \
  || { cat "$work/escrow-joined.log"; fail "escrow-keys.sh --project failed with the gateway's volumes"; }
grep -q '^escrowed 18 files' "$work/escrow-joined.log" || fail "escrow-keys.sh with the gateway: $(cat "$work/escrow-joined.log")"
for f in fors-secrets/.pepper fors-certs/data-protection.pfx; do
  grep -q " $f\$" "$work/escrow-joined.log" || fail "the escrow set has no $f"
done
grep -q '^PASS' <<< "$(bash "$d/escrow-keys.sh" --project "$project" --verify "$work/escrow")" || fail "the set with the gateway's keys does not verify"
in_helper -v "${project}_fors-secrets:/s" "$helper" -c 'openssl rand -hex 48 > /s/.pepper'
out="$(bash "$d/escrow-keys.sh" --project "$project" --verify "$work/escrow" 2>&1)" && fail "a rotated gateway pepper verified"
grep -q '^FAIL fors-secrets/.pepper: differs' <<< "$out" || fail "a rotated gateway pepper: $out"
in_helper -i -v "${project}_fors-secrets:/s" "$helper" -c 'cat > /s/.pepper' < "$(find "$work/escrow" -path '*/fors-secrets/.pepper')"
ok "with the gateway's volumes the set holds its pepper and Data Protection certificate, and --verify checks them"

echo "== a restore from the escrow set into a new project"
restored="$project-restored"
bash "$d/escrow-keys.sh" --project "$restored" --image "$helper" --restore "$work/escrow" > "$work/restore.log" \
  || { cat "$work/restore.log"; fail "escrow-keys.sh --restore failed"; }
docker compose -p "$restored" --env-file "$d/.env" run --rm --no-deps kalla-bootstrap > "$work/bootstrap-restored.log" 2>&1 \
  || { cat "$work/bootstrap-restored.log"; fail "kalla-bootstrap failed on the restored volumes"; }
base() { # base PROJECT: the escrowed files and a service certificate's issuer
  in_helper -v "$1_kalla-secrets:/secrets:ro" -v "$1_kalla-certs:/certs:ro" -v "$1_fors-secrets:/fors-secrets:ro" \
    -v "$1_fors-certs:/fors-certs:ro" "$helper" -c '
    cd / && sha256sum secrets/.pepper secrets/keys/rag-blob-internal secrets/pgbackrest/cipher-pass secrets/postgres/*_password \
      secrets/api/Security__ConversationIdKeys__k1 secrets/api/Security__CacheKeyPepper secrets/worker/Security__CrawlKeyPepper \
      secrets/.tool-audit-key secrets/.openwebui-rag-api-key fors-secrets/.pepper fors-certs/data-protection.pfx \
      certs/ca.key certs/ca.pem certs/data-protection.pfx && openssl verify -CAfile certs/ca.pem certs/worker/worker.crt >/dev/null && echo issued-by-ca'
}
diff -u <(base "$project") <(base "$restored") || fail "the restored project's pepper, keys, role passwords or CA are not the escrowed ones"
grep -q '^kalla-bootstrap: certificates and secrets ready$' "$work/bootstrap-restored.log" \
  || fail "kalla-bootstrap did not finish on the restored volumes"
bash "$d/escrow-keys.sh" --project "$restored" --image "$helper" --verify "$work/escrow" | grep -q '^PASS' \
  || fail "the escrow set does not verify against the restored project"
in_helper -v "${restored}_kalla-secrets:/secrets" "$helper" -c 'openssl rand -hex 48 > /secrets/.pepper'
out="$(bash "$d/escrow-keys.sh" --project "$restored" --image "$helper" --restore "$work/escrow" 2>&1)" \
  && fail "a restore over a different pepper was accepted"
grep -q 'kalla-secrets/.pepper .* differs from the set' <<< "$out" || fail "a restore over a different pepper: $out"
ok "a restore keeps the pepper, the keys, the role passwords, the Data Protection certificate and the CA, and the gateway's two in its volumes; a restore over other files is refused"

echo "== escrow media with the sets of several deployments"
# Another deployment's set, newer than this project's: --verify by DEST still takes this project's own set, and a
# restore into a project with no set there is refused, since the media hold two other deployments' sets.
own="$(find "$work/escrow" -mindepth 1 -maxdepth 1 -type d -name "kalla-keys-$project-*")"
cp -r "$own" "$work/escrow/kalla-keys-other-29991231T235959Z"
bash "$d/escrow-keys.sh" --project "$project" --verify "$work/escrow" > "$work/verify-own.log" \
  || { cat "$work/verify-own.log"; fail "--verify did not take the project's own set beside another deployment's"; }
grep -q "^verifying $own\$" "$work/verify-own.log" || fail "--verify took another set: $(head -n 1 "$work/verify-own.log")"
out="$(bash "$d/escrow-keys.sh" --project "$project-third" --image "$helper" --restore "$work/escrow" 2>&1)" \
  && fail "a restore from the sets of two other deployments was accepted"
grep -q 'sets of several deployments .*: name one set' <<< "$out" || fail "a restore from several deployments' sets: $out"
ok "the deployment's own set is taken by DEST; a restore with several other deployments' sets there needs one set"
echo PASS
