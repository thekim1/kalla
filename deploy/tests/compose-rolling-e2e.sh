#!/usr/bin/env bash
# End-to-end test of updates without downtime on Docker Compose (docs/zero-downtime-updates.md), adapted from the
# gateway's: boots compose.rag.yaml + compose.rolling.yaml with the profiles mcp, mcp-evenemang, openwebui and proxy from a copy of
# deploy/, puts nginx in front with deploy/proxy/nginx.conf.example (both slots of each service), pins new images (the
# ones it started from with a label added, so each has a new image id) and runs rolling-update.sh while clients send
# POST and GET requests to kalla-api and load the admin UI. Fails if a single request is lost, if a slot,
# kalla-mcp-kommun, kalla-mcp-evenemang or kalla-openwebui is not on its new image afterwards, if kalla-openwebui-setup did not run with
# exit 0, or if kalla-proxy was replaced or is not named, with the command, in the script's last lines.
#
#   deploy/tests/compose-rolling-e2e.sh      # compose.rag.yaml's pinned images, or set KALLA_API_IMAGE, KALLA_ADMIN_IMAGE,
#                                            # KALLA_MIGRATIONS_IMAGE, KALLA_POSTGRES_IMAGE and KALLA_MCP_EVENEMANG_IMAGE
#                                            # (local builds, for example)
#
# kalla-mcp-evenemang fetches its page the moment it starts: here its egress network is internal, so it has no way out, and
# the page is a name that does not exist. It is left out while its image in compose.rag.yaml is a placeholder and none is
# given.
#
# Only kalla-api, kalla-admin, their second slots, the hosted MCP servers, kalla-openwebui, kalla-proxy and what they need
# start (kalla-bootstrap, kalla-postgres, kalla-migrate): rolling-update.sh then has no worker, parser, ClamAV or
# renderer running to update, and the test needs no gateway, ClamAV signatures or cgroup slice. Needs Docker (Linux
# host), python3 and openssl; no sudo.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"; project=kalla-rolling-e2e; edge=kalla-rolling-e2e-edge; port=18543
# The new images this test builds (a label on the old ones); removed at the end.
newtag="kalla-rolling-e2e/new"
# The proxy is an nginx container on the stack's kalla-edge network with the example's configuration, its upstreams
# pointed at the slots' containers (re-resolved, as each slot gets a new address when it is replaced). Not through the
# published ports: Docker Desktop's port forwarder accepts a connection to a port whose container is restarting and
# then resets it, which a Linux host's DNAT never does, so the test would measure the forwarder instead of the update.
upstream=docker-host
cp -R "$repo/deploy" "$work/"; rm -f "$work/deploy/.env"
cd "$work"
# The state directory (deploy/.env) in the copy, for init-deployment.sh and rolling-update.sh, instead of /etc/kalla.
export KALLA_STATE_DIR="$work/deploy"
compose=(docker compose -p "$project" --env-file deploy/.env)
cleanup() {
  docker rm -f "$edge" >/dev/null 2>&1 || true
  "${compose[@]}" down -v >/dev/null 2>&1 || true
  docker image ls -q "$newtag" | sort -u | xargs -r docker image rm -f >/dev/null 2>&1 || true
  cd / && rm -r -f "$work"
}
trap cleanup EXIT

images=()
profiles=mcp,openwebui,proxy; profiled=(kalla-mcp-kommun kalla-openwebui)
if [ -n "${KALLA_MCP_EVENEMANG_IMAGE:-}" ] || ! grep -q 'mcp-evenemang:unreleased@' deploy/compose.rag.yaml; then
  profiles="$profiles,mcp-evenemang"; profiled+=(kalla-mcp-evenemang)
fi
for v in KALLA_API_IMAGE KALLA_ADMIN_IMAGE KALLA_MIGRATIONS_IMAGE KALLA_POSTGRES_IMAGE KALLA_MCP_EVENEMANG_IMAGE; do
  [ -z "${!v:-}" ] || images+=(--set "$v=${!v}")
done
# From here on deploy/.env is the only source: Compose would prefer these over the pins the test sets below.
unset KALLA_API_IMAGE KALLA_ADMIN_IMAGE KALLA_MIGRATIONS_IMAGE KALLA_POSTGRES_IMAGE KALLA_MCP_EVENEMANG_IMAGE
# The stack's TLS proxy (profile proxy) reads its certificate from a host directory, as its user (101).
mkdir -p edge proxy-certs
openssl req -x509 -newkey rsa:2048 -nodes -keyout proxy-certs/tls.key -out proxy-certs/tls.crt -days 1 -subj "/CN=rag.test" \
  -addext "subjectAltName=DNS:rag.test,DNS:rag-admin.test" >/dev/null 2>&1
chmod 755 proxy-certs; chmod 644 proxy-certs/tls.key proxy-certs/tls.crt
./deploy/init-deployment.sh --rolling --profiles "$profiles" --domain test --api-host rag.test \
  --admin-host rag-admin.test --gateway-url https://llm.test --oidc-authority https://login.microsoftonline.com/common/v2.0 \
  --set "KALLA_PROXY_CERTS_DIR=$work/proxy-certs" --set KALLA_PROXY_BIND=127.0.0.1 --set KALLA_PROXY_PORT=18443 \
  --set KALLA_OPENWEBUI_PORT=18300 --set KALLA_EVENTS_URL=https://lov.invalid/lov.html ${images[@]+"${images[@]}"} --yes >/dev/null
printf 'networks:\n  mcp-evenemang-egress: {internal: true}\n' > no-way-out.yaml
sed -i "s#^COMPOSE_FILE='\(.*\)'\$#COMPOSE_FILE='\1:$work/no-way-out.yaml'#" deploy/.env
"${compose[@]}" config --format json | python3 -I -c '
import json, sys
c = json.load(sys.stdin); s = c["services"].get("kalla-mcp-evenemang")
if s and (s["environment"]["Events__SourceUrl"] != "https://lov.invalid/lov.html" or not all(c["networks"][n].get("internal") for n in s["networks"])):
    sys.exit("error: kalla-mcp-evenemang would start with a way out of this host")'
for h in rag.test rag-admin.test; do
  openssl req -x509 -newkey rsa:2048 -nodes -keyout "edge/$h.key" -out "edge/$h.crt" -days 1 -subj "/CN=$h" \
    -addext "subjectAltName=DNS:$h" >/dev/null 2>&1
done
sed -e "s/@API_HOST@/rag.test/g" -e "s/@ADMIN_HOST@/rag-admin.test/g" -e "s/@UPSTREAM@/$upstream/g" \
  -e "s/@API_PORT@/8543/g" -e "s/@ADMIN_PORT@/9543/g" -e "s/@API_B_PORT@/8544/g" -e "s/@ADMIN_B_PORT@/9544/g" \
  -e 's/#rolling //' -e '/^#owui/d' deploy/proxy/nginx.conf.example > edge/example.conf
grep -q "server $upstream:8544;" edge/example.conf || { echo "error: the example does not list the second kalla-api slot" >&2; exit 1; }
grep -q "server $upstream:9544;" edge/example.conf || { echo "error: the example does not list the second admin slot" >&2; exit 1; }
{ echo "resolver 127.0.0.11 valid=1s ipv6=off;"
  sed -e 's/# ssl_certificate/ssl_certificate/' -e "s/listen 443 ssl;/listen $port ssl;/" \
    -e "s/server $upstream:8543;/zone kalla_api 64k; server kalla-api:8443 resolve;/" \
    -e "s/server $upstream:8544;/server kalla-api-b:8443 resolve;/" \
    -e "s/server $upstream:9543;/zone kalla_admin 64k; server kalla-admin:8443 resolve;/" \
    -e "s/server $upstream:9544;/server kalla-admin-b:8443 resolve;/" edge/example.conf; } > edge/nginx.conf

"${compose[@]}" up -d --wait --wait-timeout 600 kalla-api kalla-api-b kalla-admin kalla-admin-b "${profiled[@]}" kalla-proxy
docker run -d --name "$edge" -p "127.0.0.1:$port:$port" --network "${project}_kalla-edge" \
  -v "$work/edge/nginx.conf:/etc/nginx/conf.d/default.conf:ro" -v "$work/edge:/etc/ssl:ro" \
  docker.io/library/nginx:1.29-alpine >/dev/null
ready=0
for _ in $(seq 60); do
  [ "$(curl -sk --resolve "rag.test:$port:127.0.0.1" -o /dev/null -w '%{http_code}' "https://rag.test:$port/v1/models")" = 401 ] && { ready=1; break; }
  sleep 1
done
[ "$ready" = 1 ] || { echo "error: kalla-api does not answer through nginx" >&2; docker logs "$edge" 2>&1 | tail -20 >&2; exit 1; }

# The new release: every service's image with a label added, so each has a new image id, pinned in deploy/.env as an
# operator pins a release's images.
image_id() { docker image inspect -f '{{.Id}}' "$1"; }
running_image() { docker inspect -f '{{.Image}}' "$("${compose[@]}" ps -q "$1")"; }
proxy_before="$(running_image kalla-proxy)"
sets=()
for pair in KALLA_API_IMAGE:kalla-api KALLA_ADMIN_IMAGE:kalla-admin KALLA_MCP_KOMMUN_IMAGE:kalla-mcp-kommun \
            KALLA_MCP_EVENEMANG_IMAGE:kalla-mcp-evenemang OPENWEBUI_IMAGE:kalla-openwebui KALLA_PROXY_IMAGE:kalla-proxy; do
  var="${pair%%:*}"; svc="${pair##*:}"; tag="$newtag:$svc"
  [ -n "$("${compose[@]}" ps -q "$svc" 2>/dev/null)" ] || continue
  printf 'FROM %s\nLABEL kalla.rolling-e2e=new\n' "$(docker inspect -f '{{.Config.Image}}' "$("${compose[@]}" ps -q "$svc")")" \
    | docker build -q -t "$tag" - >/dev/null
  sets+=(--set "$var=$tag")
done
./deploy/init-deployment.sh "${sets[@]}" --yes >/dev/null

load="$repo/deploy/tests/rolling-load.py"; stop="$work/stop"; pids=()
# kalla-api refuses the missing key (401), or throttles an address that sent too many refused credentials (429).
python3 "$load" rag.test "$port" /v1/chat/completions 401,429 16 "$stop" POST 127.0.0.1 > "$work/post.txt" 2>&1 & pids+=($!)
python3 "$load" rag.test "$port" /v1/models 401,429 8 "$stop" GET 127.0.0.1 > "$work/get.txt" 2>&1 & pids+=($!)
python3 "$load" rag-admin.test "$port" / 200 4 "$stop" GET 127.0.0.1 > "$work/admin.txt" 2>&1 & pids+=($!)
sleep 5
COMPOSE_PROJECT_NAME="$project" ./deploy/rolling-update.sh | tee "$work/update.txt"
sleep 5
touch "$stop"
failed=0
for pid in "${pids[@]}"; do wait "$pid" || failed=1; done
cat "$work/post.txt" "$work/get.txt" "$work/admin.txt"
if [ "$failed" = 1 ]; then
  echo "error: requests were lost during the rolling update" >&2
  docker logs "$edge" 2>&1 | grep -E '\[(error|warn)\]' | tail -20 >&2 || true
  exit 1
fi
echo "No request lost while every slot was replaced."

# Every slot and profile service on its new image; kalla-proxy left running on the old one and named with the command.
wrong=0
for svc in kalla-api kalla-api-b kalla-admin kalla-admin-b "${profiled[@]}"; do
  want="$(image_id "$newtag:${svc%-b}")"
  if [ "$(running_image "$svc")" = "$want" ] && grep -Eq "^  $svc +replaced$" "$work/update.txt"; then
    echo "$svc: on the new image, and the script says it was replaced"
  else
    echo "error: $svc is not on its new image, or the script's last lines do not say it was replaced" >&2; wrong=1
  fi
done
if [ "$("${compose[@]}" ps --services --status running | grep -cx kalla-proxy)" = 1 ] \
  && [ "$(running_image kalla-proxy)" = "$proxy_before" ]; then
  echo "kalla-proxy: still running on the old image"
else
  echo "error: kalla-proxy was replaced or stopped" >&2; wrong=1
fi
if grep -Eq "^  kalla-proxy +left for you: still on the old image" "$work/update.txt" \
  && grep -q "up -d --no-deps --wait kalla-proxy$" <<<"$(tail -n 2 "$work/update.txt")"; then
  echo "kalla-proxy: the script's last lines name it with the command"
else
  echo "error: the script's last lines do not name kalla-proxy with the command" >&2; wrong=1
fi
# Open WebUI's one-shot ran after Open WebUI was replaced, and succeeded (the feedback import's key).
if grep -Eq "^  kalla-openwebui-setup +run \(one-shot\): exit 0$" "$work/update.txt"; then
  echo "kalla-openwebui-setup: run after kalla-openwebui, exit 0"
else
  echo "error: the script's last lines do not say kalla-openwebui-setup ran with exit 0" >&2; wrong=1
fi
[ "$wrong" = 0 ] || exit 1
echo "Every slot and profile service is on its new image; kalla-proxy is left for the operator."
