#!/usr/bin/env bash
# Updates a stack started with compose.rolling.yaml one slot at a time, so kalla-api and the admin UI stay up
# (docs/zero-downtime-updates.md, repo-and-deployment §7.3). Run it after setting the new image pins in deploy/.env
# or unpacking a new release bundle over deploy/ (keep deploy/.env; the certificates and secrets are in the volumes).
#
#   ./deploy/rolling-update.sh                  # kalla-bootstrap and the migration, then kalla-api, kalla-api-b, kalla-admin,
#                                               # kalla-admin-b, the rest, the profile services last
#   ./deploy/rolling-update.sh --pull           # pull the images first
#   ./deploy/rolling-update.sh --force          # recreate every service it updates even if unchanged (new certificates)
#   ./deploy/rolling-update.sh --with-postgres  # also a new KALLA_POSTGRES_IMAGE: restarts the database (an announced
#                                               # outage) and runs ALTER EXTENSION vector UPDATE before migrating
#
# Only for releases the upgrade guide marks "Rolling update: yes": the old version keeps running against the new
# schema until its slot is replaced. The worker is stopped before its replacement starts (two would exceed its role's
# connection limit; its job leases make the pause harmless); the parser, ClamAV and the renderer are recreated only if
# they run and their image changed (the worker retries what was in flight). Then kalla-mcp-kommun, kalla-mcp-evenemang and
# Open WebUI (with its one-shot kalla-openwebui-setup after it), one at a time, where they run: one instance each, so each
# is briefly down. The stack's TLS proxy (profile proxy) is never replaced: it knows one slot of each, so a rolling deployment
# has a proxy of its own; where it runs anyway, the last lines give the command.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
pull=0; force=(); with_postgres=0
settle="${KALLA_ROLLING_SETTLE_SECONDS:-15}"
while [ $# -gt 0 ]; do
  case "$1" in
    --pull) pull=1; shift;;
    --force) force=(--force-recreate); shift;;
    --with-postgres) with_postgres=1; shift;;
    -h|--help) sed -n '2,19p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0;;
    *) echo "unknown option: $1" >&2; exit 1;;
  esac
done

# deploy/.env names the files (COMPOSE_FILE, init-deployment.sh --rolling adds compose.rolling.yaml).
env_file="${KALLA_STATE_DIR:-/etc/kalla}/.env"; [ -e "$env_file" ] || [ ! -e "$here/.env" ] || env_file="$here/.env"
compose=(docker compose --env-file "$env_file")
services="$("${compose[@]}" config --services)"
grep -qx kalla-api-b <<<"$services" || {
  echo "error: no kalla-api-b: COMPOSE_FILE in $env_file does not list compose.rolling.yaml." >&2
  echo "  Re-run ./deploy/init-deployment.sh with --rolling, then: ${compose[*]} up -d --wait" >&2
  exit 1
}
pairs=(kalla-api:kalla-api-b kalla-admin:kalla-admin-b)
singles=()
running="$("${compose[@]}" ps --services --status running)"
# The ones that run: a single left stopped stays so. The enabled profiles' single-instance services come last.
for s in kalla-worker kalla-parser kalla-clamav kalla-renderer; do grep -qx "$s" <<<"$running" && singles+=("$s"); done
profile_singles=()
for s in kalla-mcp-kommun kalla-mcp-evenemang kalla-openwebui; do grep -qx "$s" <<<"$running" && profile_singles+=("$s"); done
# What the last lines say about each service, in the order handled.
declare -A outcome=(); order=()
note() { [ -n "${outcome[$1]+x}" ] || order+=("$1"); outcome[$1]="$2"; }
cid() { "${compose[@]}" ps -q "$1" 2>/dev/null || true; }

health() { # health SERVICE: the container's health status, or "missing"
  local id; id="$("${compose[@]}" ps -q "$1" 2>/dev/null || true)"
  [ -n "$id" ] || { echo missing; return; }
  docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$id"
}
service_image() { # service_image SERVICE: its configured image (config --images SERVICE adds its dependencies' images)
  "${compose[@]}" config 2>/dev/null | awk -v s="  $1:" '
    /^[^ ]/ { in_services = ($0 == "services:") }
    in_services && /^  [^ ]/ { current = $0 }
    in_services && current == s && /^    image: / { sub(/^    image: /, ""); print; exit }'
}
image_changed() { # image_changed SERVICE: true when the configured image is not the one the container runs
  local id want
  id="$("${compose[@]}" ps -q "$1" 2>/dev/null || true)"
  [ -n "$id" ] || return 0
  want="$(service_image "$1")"
  # By image id, so a re-pulled tag counts too; an image not on the host yet is a change.
  want="$(docker image inspect -f '{{.Id}}' "$want" 2>/dev/null)" || return 0
  [ "$want" != "$(docker inspect -f '{{.Image}}' "$id")" ]
}

for pair in "${pairs[@]}"; do
  for svc in ${pair/:/ }; do
    status="$(health "$svc")"
    [ "$status" = healthy ] || {
      echo "error: $svc is $status. Start the stack with compose.rolling.yaml first (docs/zero-downtime-updates.md):" >&2
      echo "  ${compose[*]} up -d --wait" >&2
      exit 1
    }
  done
done

if [ "$pull" = 1 ]; then
  "${compose[@]}" pull kalla-bootstrap kalla-postgres kalla-migrate kalla-api kalla-api-b kalla-admin kalla-admin-b "${singles[@]}" \
    ${profile_singles[@]+"${profile_singles[@]}"}
fi

# The release's bootstrap first: it writes what the new version reads (secrets, certificates, kalla-config) and touches
# nothing that runs.
echo "==> kalla-bootstrap"
"${compose[@]}" run --rm --no-deps kalla-bootstrap
note kalla-bootstrap "run (one-shot)"

# A new Postgres image restarts the database: never rolling (§7.3), so only on request.
if image_changed kalla-postgres; then
  [ "$with_postgres" = 1 ] || {
    echo "error: KALLA_POSTGRES_IMAGE changed. Replacing kalla-postgres restarts the database, a short outage of every service." >&2
    echo "  Announce it and run again with --with-postgres (upgrade guide, Superuser steps)." >&2
    exit 1
  }
  echo "==> Replacing kalla-postgres (the database restarts)"
  "${compose[@]}" up -d --no-deps --wait --wait-timeout 600 kalla-postgres
  echo "==> Updating the vector extension"
  "${compose[@]}" exec -T kalla-postgres psql -X -v ON_ERROR_STOP=1 -U postgres -d ragdb -c 'ALTER EXTENSION vector UPDATE;'
  note kalla-postgres "replaced (the database restarted)"
else
  note kalla-postgres "left as it was (its image did not change)"
fi

echo "==> Migrating the database"
"${compose[@]}" run --rm --no-deps kalla-migrate
note kalla-migrate "run (one-shot)"

update() { # update SERVICE: recreate SERVICE if it changed (always with --force) and note which
  local before; before="$(cid "$1")"
  "${compose[@]}" up -d --no-deps --wait --wait-timeout 600 "${force[@]}" "$1"
  if [ "$(cid "$1")" != "$before" ]; then note "$1" replaced; else note "$1" "left as it was (nothing changed)"; fi
}
replace() { # replace SERVICE OTHER: recreate SERVICE while OTHER serves
  local svc="$1" other="$2"
  [ "$(health "$other")" = healthy ] || { echo "error: $other is not healthy; not stopping $svc" >&2; exit 1; }
  echo "==> Replacing $svc ($other is serving)"
  update "$svc"
  # Give the proxy time to take the new slot back into rotation (nginx retries a failed server after fail_timeout).
  sleep "$settle"
}
for pair in "${pairs[@]}"; do
  a="${pair%%:*}"; b="${pair##*:}"
  replace "$a" "$b"
  replace "$b" "$a"
done

# One instance each. Compose stops the old container before starting the new one, which the worker needs.
for svc in "${singles[@]}"; do
  echo "==> Updating $svc (single instance: recreated only if it changed)"
  update "$svc"
done

# The profiles' services, last and one at a time: a single instance each, so a short interruption of that service alone
# (the tools of kalla-mcp-kommun or kalla-mcp-evenemang, or the chat in Open WebUI) while it restarts.
failed=0
for svc in ${profile_singles[@]+"${profile_singles[@]}"}; do
  echo "==> Updating $svc (single instance: recreated only if it changed; $svc alone is down while it restarts)"
  update "$svc"
  # Open WebUI's one-shot checks the feedback service account's key and mints a new one if it no longer works, as
  # every `up` does: it reads Open WebUI's internals, so it runs after each update of Open WebUI.
  if [ "$svc" = kalla-openwebui ]; then
    echo "==> kalla-openwebui-setup (the feedback service account's key)"
    if "${compose[@]}" run --rm --no-deps kalla-openwebui-setup; then
      note kalla-openwebui-setup "run (one-shot): exit 0"
    else
      rc=$?; failed=1
      note kalla-openwebui-setup "FAILED (one-shot): exit $rc, see its output above; the feedback import has no working key"
    fi
  fi
done

"${compose[@]}" ps
# Every service, and what became of it.
proxy_cmd="${compose[*]} up -d --no-deps --wait kalla-proxy"
proxy_left=""
while read -r svc; do
  if [ -z "$svc" ] || [ -n "${outcome[$svc]+x}" ]; then continue; fi
  case "$svc" in
    kalla-proxy)
      if ! grep -qx kalla-proxy <<<"$running"; then note "$svc" "left as it was (not running)"
      elif image_changed kalla-proxy; then
        note "$svc" "left for you: still on the old image (the stack's proxy knows one slot of each)"; proxy_left=image
      else
        note "$svc" "left for you: its image did not change; recreate it if its configuration did"; proxy_left=config
      fi;;
    kalla-roles|kalla-openwebui-setup) note "$svc" "not run: one-shot";;
    *) note "$svc" "left as it was (not running)";;
  esac
done <<<"$services"
echo "==> Done. Every service:"
for svc in "${order[@]}"; do printf '  %-22s %s\n' "$svc" "${outcome[$svc]}"; done
case "$proxy_left" in
  image) echo "kalla-proxy was not replaced. To move it to the new image (a short interruption of everything behind it):";;
  config) echo "kalla-proxy was not replaced. To recreate it with a changed configuration (a short interruption of" \
    "everything behind it):";;
esac
[ -z "$proxy_left" ] || echo "  $proxy_cmd"
if [ "$failed" = 1 ]; then
  echo "error: kalla-openwebui-setup failed (above); every other step finished" >&2
  exit 1
fi
