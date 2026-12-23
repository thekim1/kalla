#!/usr/bin/env bash
# A hosted MCP server in a running Compose stack (tools design §2.2, §8.3, §8.6): deploy/.env from init-deployment.sh with
# the server's profile, kalla-bootstrap, then the server alone on throwaway volumes and networks, and checks:
#
#   - it starts and becomes healthy in its hardened container, with the certificate kalla-bootstrap issued
#   - it is reachable over TLS, verified by its name against the internal CA, from the networks kalla-api and kalla-admin are
#     on, and refuses a call without a token (401)
#   - it is not reachable from the networks kalla-worker is on (its name does not even resolve there)
#   - kalla-mcp-evenemang has read the calendar from its page over https
#
# A probe container stands in for each service: it joins exactly the networks `docker compose config` gives that service
# (kalla-api's, kalla-admin's and kalla-worker's images have no client to probe with), and a network no started service
# created yet is created as the configuration has it (internal, subnet). Nothing else of the stack starts.
#
# Nothing here can reach a real site: an overlay of the test makes the server's egress network internal, so it has no way
# out of the host, and the test refuses to start it on a network that is not. kalla-mcp-evenemang fetches its page the
# moment it starts, so its page is a container on that network, with the invented calendar of
# tests/Kalla.Mcp.Evenemang.Tests/Fixtures and a certificate of the stack's CA, and the test refuses any other address.
#
#   deploy/tests/compose-mcp.sh IMAGE [SERVER]     SERVER: kommun (the default) or evenemang; IMAGE: its image, e.g. from
#     dotnet publish src/Kalla.Mcp.Kommun -c Release -t:PublishContainer --os linux --arch x64 \
#       -p:ContainerRepository=kalla/mcp-kommun -p:ContainerImageTag=dev
#   KALLA_MCP_SUBNET                                [10.216.20.0/24] the test's mcp network
#
# Needs Docker with Compose v2.33.1 or later, jq and the image. Not in verify.yml (it needs the image built); run it
# before a change to the mcp network, a hosted server's service or its certificate.
set -euo pipefail
image="${1:?usage: compose-mcp.sh IMAGE [kommun|evenemang]}"
case "${2:-kommun}" in
  kommun) server=kalla-mcp-kommun profile=mcp;;
  evenemang) server=kalla-mcp-evenemang profile=mcp-evenemang;;
  *) echo "unknown server: $2 (kommun or evenemang)" >&2; exit 1;;
esac
egress="${server#kalla-}-egress"; page_host=lov.mcp.test
subnet="${KALLA_MCP_SUBNET:-10.216.20.0/24}"; unset KALLA_MCP_SUBNET KALLA_EVENTS_URL
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"; project="kalla-mcp-$$"
cp -R "$repo/deploy" "$work/"; rm -f "$work/deploy/.env"
d="$work/deploy"
export KALLA_STATE_DIR="$d"
dc() { docker compose -p "$project" --env-file "$d/.env" "$@"; }
fail() { echo "FAIL: $*" >&2; exit 1; }
ok() { echo "ok: $*"; }
cleanup() {
  docker ps -aq --filter "label=kalla-mcp-test=$project" | xargs -r docker rm -f >/dev/null 2>&1 || true
  dc down -v --remove-orphans >/dev/null 2>&1 || true
  docker network ls -q --filter "label=kalla-mcp-test=$project" | xargs -r docker network rm >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

# The authority is never reached: the server reads its keys on the first call with a token, and this test sends none.
bash "$d/init-deployment.sh" --domain mcp.test --gateway-url https://llm.mcp.test --profiles "$profile" \
  --oidc-authority https://idp.mcp.test/realms/fors --set "KALLA_$(tr a-z- A-Z_ <<< "${server#kalla-}")_IMAGE=$image" \
  --set KALLA_TOOLS_CLIENT_SECRET=tools-secret --set "KALLA_MCP_SUBNET=$subnet" --set "KALLA_EVENTS_URL=https://$page_host/lov.html" \
  --overlays '' --yes > "$work/init.log" || { cat "$work/init.log"; fail "init-deployment.sh failed"; }
helper="$(dc config --images kalla-bootstrap)"
cat > "$work/no-way-out.yaml" <<EOF
networks:
  $egress: {internal: true}
services:
  # The calendar's page: one static answer over https, on a certificate of the stack's CA made as it starts.
  lov-page:
    image: $helper
    profiles: [lov-page]
    working_dir: /site
    entrypoint: [/bin/sh, -ec]
    command:
      - |
        openssl req -newkey rsa:2048 -nodes -keyout /tmp/k -out /tmp/r -subj /CN=$page_host 2>/dev/null
        echo subjectAltName=DNS:$page_host > /tmp/ext
        openssl x509 -req -in /tmp/r -CA /certs/ca.pem -CAkey /certs/ca.key -CAserial /tmp/srl -CAcreateserial -out /tmp/c -days 1 -extfile /tmp/ext
        exec openssl s_server -accept 443 -cert /tmp/c -key /tmp/k -HTTP
    volumes: ["kalla-certs:/certs:ro", "$work/lov.html:/site/lov.html:ro"]
    networks: {$egress: {aliases: [$page_host]}}
    healthcheck: {test: [CMD, nc, -z, localhost, "443"], interval: 1s, retries: 30}
EOF
sed -i "s#^COMPOSE_FILE='\(.*\)'\$#COMPOSE_FILE='\1:$work/no-way-out.yaml'#" "$d/.env"
config="$(dc config --format json)"
jq -e --arg s "$server" --arg url "https://$page_host/lov.html" '. as $doc | .services[$s]
  | all(.networks | keys[]; $doc.networks[.].internal == true) and (.environment.Events__SourceUrl // $url) == $url' <<< "$config" >/dev/null \
  || fail "$server would start with a way out of this host, or on another page than the test's own"
dc run --rm --no-deps kalla-bootstrap > "$work/bootstrap.log" 2>&1 || { cat "$work/bootstrap.log"; fail "kalla-bootstrap failed"; }

# probe SERVICE: a container on exactly SERVICE's networks (and no other), with the internal CA, that sends one request to
# the server over TLS and prints the status line, or the error.
network() { # network KEY: its Docker name, created as configured when no started service created it
  local name sub args=()
  name="$(jq -r --arg n "$1" '.networks[$n].name' <<< "$config")"
  if ! docker network inspect "$name" >/dev/null 2>&1; then
    [ "$(jq -r --arg n "$1" '.networks[$n].internal // false' <<< "$config")" = false ] || args+=(--internal)
    sub="$(jq -r --arg n "$1" '.networks[$n].ipam.config[0].subnet // empty' <<< "$config")"
    [ -z "$sub" ] || args+=(--subnet "$sub")
    docker network create --label "kalla-mcp-test=$project" "${args[@]}" "$name" >/dev/null
  fi
  echo "$name"
}

if [ "$server" = kalla-mcp-evenemang ]; then
  echo "== the calendar's page, on a certificate of the stack's CA"
  { printf 'HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\n\r\n'
    cat "$repo/tests/Kalla.Mcp.Evenemang.Tests/Fixtures/events-page.html"; } > "$work/lov.html"
  chmod 755 "$work"; chmod 644 "$work/lov.html"
  dc up -d --no-deps --wait --wait-timeout 60 lov-page > "$work/up.log" 2>&1 || { cat "$work/up.log"; dc logs lov-page; fail "the page's container does not answer"; }
fi

echo "== $server starts"
dc up -d --no-deps --wait --wait-timeout 120 "$server" > "$work/up.log" 2>&1 \
  || { cat "$work/up.log"; dc logs "$server" | tail -40; fail "$server did not become healthy"; }
ok "$server is healthy"

if [ "$server" = kalla-mcp-evenemang ]; then
  for _ in $(seq 30); do log="$(dc logs "$server")"; ! grep -qi "the calendar" <<< "$log" || break; sleep 1; done
  grep -q 'Read the calendar from its page' <<< "$log" || { tail -20 <<< "$log"; dc logs lov-page | tail -5; fail "$server has not read its page"; }
  ok "$server read the calendar from https://$page_host/lov.html ($(dc logs --no-log-prefix lov-page | grep -c '^FILE:lov.html') request)"
fi

probe() {
  local nets first c
  mapfile -t nets < <(jq -r --arg s "$1" '.services[$s].networks | keys[]' <<< "$config")
  first="$(network "${nets[0]}")"
  c="$(docker create --label "kalla-mcp-test=$project" --network "$first" -v "${project}_kalla-certs:/certs:ro" \
    --entrypoint /bin/sh "$helper" -c '
      printf "POST /mcp HTTP/1.1\r\nHost: $1\r\nContent-Type: application/json\r\nAccept: application/json, text/event-stream\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}" \
        | timeout 10 openssl s_client -quiet -connect "$1:8443" -servername "$1" \
          -verify_hostname "$1" -verify_return_error -CAfile /certs/ca.pem 2>&1 \
          | grep -v -e "^Connecting to" -e "^depth=" -e "^verify return" | head -n 1' _ "$server")"
  for n in "${nets[@]:1}"; do docker network connect "$(network "$n")" "$c"; done
  docker start -a "$c" | tr -d '\r'
}

echo "== from kalla-api's and kalla-admin's networks"
for svc in kalla-api kalla-admin; do
  got="$(probe "$svc")"
  [[ "$got" == "HTTP/1.1 401"* ]] || fail "$svc's networks: expected a TLS-verified 401 from $server, got '$got'"
  ok "$svc's networks ($(jq -r --arg s "$svc" '.services[$s].networks | keys | join(", ")' <<< "$config")): $got"
done

echo "== not from kalla-worker's networks"
got="$(probe kalla-worker)"
[[ "$got" != HTTP/* ]] || fail "kalla-worker's networks reach $server: '$got'"
ok "kalla-worker's networks ($(jq -r '.services["kalla-worker"].networks | keys | join(", ")' <<< "$config")): $got"
echo PASS
