#!/usr/bin/env bash
# The hosted MCP server in a running Compose stack (A-56; tools design §2.2, §8.3): deploy/.env from init-deployment.sh
# with the profile mcp, kalla-bootstrap, then kalla-mcp-kommun alone on throwaway volumes and networks, and checks:
#
#   - kalla-mcp-kommun starts and becomes healthy in its hardened container, with the certificate kalla-bootstrap issued
#   - it is reachable over TLS, verified as kalla-mcp-kommun against the internal CA, from the networks kalla-api and
#     kalla-admin are on, and refuses a call without a token (401)
#   - it is not reachable from the networks kalla-worker is on (its name does not even resolve there)
#
# A probe container stands in for each service: it joins exactly the networks `docker compose config` gives that service
# (kalla-api's, kalla-admin's and kalla-worker's images have no client to probe with), and a network no started service
# created yet is created as the configuration has it (internal, subnet). Nothing else of the stack starts.
#
#   deploy/tests/compose-mcp.sh IMAGE     IMAGE: a kalla-mcp-kommun image, e.g. from
#     dotnet publish src/Kalla.Mcp.Kommun -c Release -t:PublishContainer --os linux --arch x64 \
#       -p:ContainerRepository=kalla/mcp-kommun -p:ContainerImageTag=dev
#
# Needs Docker with Compose v2.33.1 or later, jq and the image. Not in verify.yml (it needs the image built); run it
# before a change to the mcp network, kalla-mcp-kommun's service or its certificate.
set -euo pipefail
image="${1:?usage: compose-mcp.sh IMAGE}"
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

# The authority is never reached: kalla-mcp-kommun reads its keys on the first call with a token, and this test sends none.
bash "$d/init-deployment.sh" --domain mcp.test --gateway-url https://llm.mcp.test --profiles mcp \
  --oidc-authority https://idp.mcp.test/realms/fors --set "KALLA_MCP_KOMMUN_IMAGE=$image" --set KALLA_TOOLS_CLIENT_SECRET=tools-secret \
  --overlays '' --yes > "$work/init.log" || { cat "$work/init.log"; fail "init-deployment.sh failed"; }
dc run --rm --no-deps kalla-bootstrap > "$work/bootstrap.log" 2>&1 || { cat "$work/bootstrap.log"; fail "kalla-bootstrap failed"; }

echo "== kalla-mcp-kommun starts"
dc up -d --no-deps --wait --wait-timeout 120 kalla-mcp-kommun > "$work/up.log" 2>&1 \
  || { cat "$work/up.log"; dc logs kalla-mcp-kommun | tail -40; fail "kalla-mcp-kommun did not become healthy"; }
ok "kalla-mcp-kommun is healthy"

config="$(dc config --format json)"
helper="$(jq -r '.services["kalla-bootstrap"].image' <<< "$config")"
# probe SERVICE: a container on exactly SERVICE's networks (and no other), with the internal CA, that sends one request to
# kalla-mcp-kommun over TLS and prints the status line, or the error.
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
probe() {
  local nets first c
  mapfile -t nets < <(jq -r --arg s "$1" '.services[$s].networks | keys[]' <<< "$config")
  first="$(network "${nets[0]}")"
  c="$(docker create --label "kalla-mcp-test=$project" --network "$first" -v "${project}_kalla-certs:/certs:ro" \
    --entrypoint /bin/sh "$helper" -c '
      printf "POST /mcp HTTP/1.1\r\nHost: kalla-mcp-kommun\r\nContent-Type: application/json\r\nAccept: application/json, text/event-stream\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}" \
        | timeout 10 openssl s_client -quiet -connect kalla-mcp-kommun:8443 -servername kalla-mcp-kommun \
          -verify_hostname kalla-mcp-kommun -verify_return_error -CAfile /certs/ca.pem 2>&1 \
          | grep -v -e "^Connecting to" -e "^depth=" -e "^verify return" | head -n 1')"
  for n in "${nets[@]:1}"; do docker network connect "$(network "$n")" "$c"; done
  docker start -a "$c" | tr -d '\r'
}

echo "== from kalla-api's and kalla-admin's networks"
for svc in kalla-api kalla-admin; do
  got="$(probe "$svc")"
  [[ "$got" == "HTTP/1.1 401"* ]] || fail "$svc's networks: expected a TLS-verified 401 from kalla-mcp-kommun, got '$got'"
  ok "$svc's networks ($(jq -r --arg s "$svc" '.services[$s].networks | keys | join(", ")' <<< "$config")): $got"
done

echo "== not from kalla-worker's networks"
got="$(probe kalla-worker)"
[[ "$got" != HTTP/* ]] || fail "kalla-worker's networks reach kalla-mcp-kommun: '$got'"
ok "kalla-worker's networks ($(jq -r '.services["kalla-worker"].networks | keys | join(", ")' <<< "$config")): $got"
echo PASS
