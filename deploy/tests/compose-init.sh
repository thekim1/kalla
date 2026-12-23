#!/usr/bin/env bash
# deploy/init-deployment.sh, the writer of deploy/.env (verify.yml deploy-checks; Decisions "One deployment bootstrap",
# "Setup wizard"), offline in a copy of deploy/ with `docker compose config`:
#
#   - a first run writes deploy/.env, mode 600, with the malware scan's profile, renders, and sets no sign-in value: no
#     Oidc__* of kalla-admin has a value and nothing is prompted for
#   - a re-run without options keeps every line, and the deployer's KALLA_SETUP_REOPEN reaches kalla-admin
#   - the options: --profiles (the renderer and ClamAV only with theirs), --host-memory 24 and 16 (its overlays on and
#     off), --backup-target (a share's directories, s3:// with its credentials and endpoint), --set-file (a secret that
#     reaches kalla-bootstrap), --hardened with --oidc-authority and --proxy-address (the host firewall's rules)
#   - telemetry: KALLA_OTEL_ENDPOINT and the sampler reach kalla-api, kalla-admin, kalla-worker, kalla-mcp-kommun and
#     kalla-mcp-evenemang and the firewall; the gateway's FORS_OTEL_* reach nothing here, are listed as retired when set, and --set refuses them
#   - refusals with one line: a retired variable, a service that has no credential key, a bad domain, a host name as a
#     proxy address, s3:// without credentials, --yes without the gateway's address
#   - the profile mcp-evenemang: refused in one line while the image is a placeholder; the firewall opens three
#     destinations for its network and nothing without the profile (the calendar's host is never looked up); a page whose
#     host no longer resolves is left out with a warning, and every other rule is written
#   - a space in COMPOSE_PROFILES, which Compose trims: the env file has none, and the firewall reads one set by hand
#   - the host firewall's subnets are compose.hardened.yaml's
#   - a site overlay in COMPOSE_FILE survives a re-run, after the bundle's own files
#   - the state directory: a deploy/.env from before is moved there with its values, a re-run keeps it, the gateway's CA
#     is written there, and a deploy/.env beside it is refused
#   - --data-root: compose.host-paths.yaml, the four directories and the marker, the volumes bound to them; a re-run keeps
#     it; a non-empty directory that isn't Källa's, a relative path and the overlay without a root are refused
#
#   deploy/tests/compose-init.sh
#
# Needs Docker with Compose v2.33.1 or later and jq.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
cp -R "$repo/deploy" "$work/"; rm -f "$work/deploy/.env"
d="$work/deploy"; env="$d/.env"
# deploy/.env is under test: an inherited variable would override it.
while IFS= read -r var; do unset "$var"; done < <(compgen -e | grep -E '^(UME_|RAG_|FORS_|KALLA_|COMPOSE_)' || true)
# The env file in the copy's deploy/, as in a clone; "the state directory" below moves it out.
export KALLA_STATE_DIR="$d"
fail() { echo "FAIL: $*" >&2; exit 1; }
ok() { echo "ok: $*"; }
init() { bash "$d/init-deployment.sh" "$@" < /dev/null > "$work/init.log" 2>&1 || { cat "$work/init.log"; fail "init-deployment.sh $* failed"; }; }
refused() { # refused MESSAGE OPTION...: the run fails, saying MESSAGE
  if bash "$d/init-deployment.sh" "${@:2}" --yes < /dev/null > "$work/refused.log" 2>&1; then fail "accepted: ${*:2}"; fi
  grep -q -- "$1" "$work/refused.log" || fail "${*:2}: $(cat "$work/refused.log")"
}
json() { (cd / && docker compose --env-file "$env" config --format json); }
has() { grep -qx "$1" "$env" || fail "deploy/.env has no line $1"; }

echo "== a first run"
init --domain example.se --gateway-url https://llm.example.se --yes
[ "$(stat -c %a "$env")" = 600 ] || fail "deploy/.env is not mode 600"
has "COMPOSE_PROFILES='clamav'"; has "FORS_DOMAIN='example.se'"; has "COMPOSE_FILE='$d/compose.rag.yaml'"
json > "$work/c.json"
jq -e '.services["kalla-admin"].environment | [to_entries[] | select((.key | startswith("Oidc__")) and (.value // "") != "")] | length == 0' \
  "$work/c.json" >/dev/null || fail "kalla-admin has a sign-in value without one given"
jq -e '.services | has("kalla-clamav") and (has("kalla-renderer") | not) and (has("kalla-openwebui") | not)' "$work/c.json" >/dev/null \
  || fail "the first run's services are not the default profile's"
jq -e '.services["kalla-api"].environment.Gateway__BaseUrl == "https://llm.example.se"' "$work/c.json" >/dev/null || fail "Gateway__BaseUrl"
grep -q "https://rag-admin.example.se:9543/setup" "$work/init.log" || fail "the closing lines do not name the setup wizard"
ok "deploy/.env, mode 600, renders with the clamav profile and no sign-in value; the next steps end at the wizard"

echo "== a re-run keeps every line"
echo "KALLA_SETUP_REOPEN=2026-11-16" >> "$env"; cp "$env" "$work/before"
init --yes
grep -v '^#' "$work/before" | sed "s/^KALLA_SETUP_REOPEN=2026-11-16$/KALLA_SETUP_REOPEN='2026-11-16'/" | sort > "$work/a"
grep -v '^#' "$env" | sort > "$work/b"
diff -u "$work/a" "$work/b" || fail "a re-run changed deploy/.env"
json | jq -e '.services["kalla-admin"].environment.Setup__Reopen == "2026-11-16"' >/dev/null || fail "Setup__Reopen"
ok "a re-run without options keeps deploy/.env; KALLA_SETUP_REOPEN reaches kalla-admin"

echo "== options"
init --profiles clamav,render,openwebui --yes
json | jq -e '.services | has("kalla-renderer") and has("kalla-openwebui") and has("kalla-openwebui-setup")' >/dev/null || fail "--profiles"
json | jq -e '.services["kalla-worker"].environment.KALLA_PROFILES == "clamav,render,openwebui"' >/dev/null || fail "KALLA_PROFILES"
init --profiles '' --yes; has "COMPOSE_PROFILES=''"
json | jq -e '.services | (has("kalla-clamav") | not) and (has("kalla-renderer") | not)' >/dev/null || fail "--profiles ''"
init --profiles clamav --host-memory 24 --yes
grep -q "compose.host-24g.yaml:$d/compose.clamav-conf.yaml'$" "$env" || fail "--host-memory 24 lists no 24 GB overlays"
json | jq -e '.services["kalla-bootstrap"].environment.KALLA_HOST_MEMORY == "24" and .services["kalla-clamav"].mem_limit == "3221225472"' \
  >/dev/null || fail "the 24 GB overlays do not render"
init --host-memory 16 --yes; has "COMPOSE_FILE='$d/compose.rag.yaml'"
init --backup-target /mnt/backup/kalla/ --yes
has "KALLA_BACKUP_DIR='/mnt/backup/kalla/pgbackrest'"; has "KALLA_UPLOAD_BACKUP_DIR='/mnt/backup/kalla/uploads'"
json | jq -e '.services["kalla-postgres"].volumes | map(.target) | index("/var/lib/pgbackrest")' >/dev/null || fail "the backup overlay"
printf 'ACCESS\nSECRET\n' > "$work/s3"
init --backup-target s3://s3.example.se/bucket/rag --backup-s3-credentials-file "$work/s3" --yes
has "KALLA_BACKUP_ENDPOINT='s3.example.se'"; has "KALLA_BACKUP_S3_KEY_SECRET='SECRET'"
! grep -q '^KALLA_BACKUP_DIR=' "$env" || fail "an S3 target kept the share's directory"
printf 'client-secret\n' > "$work/secret"
init --set-file KALLA_OIDC_CLIENT_SECRET="$work/secret" --set KALLA_OIDC_CLIENT_ID=kalla-admin --yes
json | jq -e '.services["kalla-bootstrap"].environment.KALLA_OIDC_CLIENT_SECRET == "client-secret"
  and .services["kalla-admin"].environment.Oidc__ClientId == "kalla-admin"' >/dev/null || fail "--set-file and --set"
init --set KALLA_OIDC_CLIENT_ID= --yes; ! grep -q '^KALLA_OIDC_CLIENT_ID=' "$env" || fail "--set NAME= keeps the line"
init --hardened --oidc-authority https://192.0.2.10/realms/fors --proxy-address 10.1.2.3 --profiles clamav,openwebui \
  --gateway-url https://192.0.2.20 --backup-target local --yes
grep -q "compose.hardened.yaml" "$env" || fail "--hardened"
grep -q "deploy/host/install.sh" "$work/init.log" || fail "--hardened does not name install.sh"
rules="$(bash "$d/host/docker-user-firewall.sh" --dry-run --env-file "$env" --dns 192.0.2.53 2>&1)" \
  || { echo "$rules"; fail "the firewall's dry run"; }
for rule in '-A UME-RAG-EGRESS -s 10.1.2.3 -p tcp -m conntrack --ctstate DNAT --ctorigdstport 8543 -j RETURN' \
            '-A UME-RAG-EGRESS -p tcp -m conntrack --ctstate DNAT --ctorigdstport 3000 -j REJECT' \
            '-A UME-RAG-EGRESS -s 172.30.1.0/24 -d 192.0.2.10 -p tcp --dport 443 -j RETURN' \
            '-A UME-RAG-EGRESS -s 172.30.3.0/24 -d 192.0.2.10 -p tcp --dport 443 -j RETURN'; do
  grep -qF -- "$rule" <<< "$rules" || fail "the firewall lacks: $rule"
done
ok "profiles, the 24 GB overlays on and off, the backup targets, --set and --set-file, --hardened and the firewall's rules"

echo "== the gateway's CA certificate, and a host without the slice"
openssl req -x509 -newkey rsa:2048 -nodes -keyout "$work/gw-ca.key" -out "$work/gw-ca.pem" -days 1 -subj /CN=gw-ca 2>/dev/null
init --gateway-ca-file "$work/gw-ca.pem" --set KALLA_INGESTION_SLICE= --yes
cmp -s "$work/gw-ca.pem" "$d/gateway-ca/ca.pem" || fail "--gateway-ca-file did not copy the certificate to deploy/gateway-ca/ca.pem"
[ "$(ls "$d/gateway-ca")" = ca.pem ] || fail "deploy/gateway-ca holds more than the certificate"
grep -qxF "KALLA_GATEWAY_CA_DIR='$d/gateway-ca'" "$env" || fail "KALLA_GATEWAY_CA_DIR does not name deploy/gateway-ca"
grep -qxF "KALLA_INGESTION_SLICE=''" "$env" || fail "an empty KALLA_INGESTION_SLICE was not written"
init --yes
grep -qxF "KALLA_INGESTION_SLICE=''" "$env" || fail "a re-run dropped the empty KALLA_INGESTION_SLICE"
if bash "$d/init-deployment.sh" --gateway-ca-file "$work/gw-ca.key" --yes < /dev/null > "$work/init.log" 2>&1; then
  fail "a private key was accepted as the gateway's CA certificate"
fi
ok "--gateway-ca-file copies the certificate alone and refuses a key; an empty KALLA_INGESTION_SLICE survives a re-run"

echo "== refusals"
refused 'KALLA_CLAMAV_MODE is no longer read' --set KALLA_CLAMAV_MODE=on
# Retired in this file only: the name is on a line of KALLA_RETIRED_SET that ends in #@alone.
refused 'FORS_OTEL_ENDPOINT is no longer read' --set FORS_OTEL_ENDPOINT=https://192.0.2.40:4317
refused 'FORS_OTEL_TRACES_SAMPLER_ARG is no longer read' --set FORS_OTEL_TRACES_SAMPLER_ARG=1.0
refused 'SERVICE is api, admin or worker' --gateway-credential-key-file parser="$work/secret"
refused 'FORS_DOMAIN takes a host or domain name' --domain .example.se
refused 'takes IPv4 addresses or CIDRs' --proxy-address proxy.example.se
refused 'needs --backup-s3-credentials-file' --set KALLA_BACKUP_S3_KEY= --backup-target s3://s3.example.se/b
refused 'unknown profile' --profiles clamav,chat
rm "$env"; refused "The gateway's URL (https://...) is required" --domain example.se
ok "a retired variable, a parser key, a bad domain, a proxy's host name, s3:// without credentials, an unknown profile and a missing gateway"

echo "== telemetry: Källa's own variables, the gateway's retired here"
otel_services=(kalla-api kalla-admin kalla-worker kalla-mcp-kommun kalla-mcp-evenemang)
# otel ENDPOINT SAMPLER ARG: every Källa service's OTLP endpoint and sampler as rendered.
otel() {
  local c; c="$(json)"
  for s in "${otel_services[@]}"; do
    jq -e --arg s "$s" --arg e "$1" --arg t "$2" --arg a "$3" '.services[$s].environment
      | .OTEL_EXPORTER_OTLP_ENDPOINT == $e and .OTEL_TRACES_SAMPLER == $t and .OTEL_TRACES_SAMPLER_ARG == $a' <<< "$c" >/dev/null \
      || fail "$s's telemetry is not '$1' '$2' '$3': $(jq -c --arg s "$s" '.services[$s].environment | with_entries(select(.key | startswith("OTEL_")))' <<< "$c")"
  done
}
retired_set() { json | jq -r '.services["kalla-bootstrap"].environment.KALLA_RETIRED_SET' | tr ' ' '\n' | grep -E '^[A-Z]' | sort | tr '\n' ' '; }
init --domain example.se --gateway-url https://192.0.2.20 --profiles clamav,mcp,mcp-evenemang --oidc-authority https://192.0.2.10/realms/fors \
  --set KALLA_MCP_EVENEMANG_IMAGE=kalla/mcp-evenemang:test --set KALLA_EVENTS_URL=https://192.0.2.60/lov.html \
  --hardened --set KALLA_OTEL_ENDPOINT=https://192.0.2.30:4317 --set KALLA_OTEL_TRACES_SAMPLER_ARG=0.5 --yes
otel https://192.0.2.30:4317 parentbased_traceidratio 0.5
[ "$(retired_set)" = "" ] || fail "retired variables listed without one set: $(retired_set)"
rules="$(bash "$d/host/docker-user-firewall.sh" --dry-run --env-file "$env" --dns 192.0.2.53 2>&1)" || { echo "$rules"; fail "the firewall's dry run"; }
grep -qF -- '-A UME-RAG-EGRESS -s 172.30.3.0/24 -d 192.0.2.30 -p tcp --dport 4317 -j RETURN' <<< "$rules" \
  || fail "the firewall does not open KALLA_OTEL_ENDPOINT to the network llm"
# A host from before: the gateway's names in its env file, which nothing in this file reads any more.
printf "FORS_OTEL_ENDPOINT='https://192.0.2.40:4317'\nFORS_OTEL_TRACES_SAMPLER='always_on'\n" >> "$env"
init --set KALLA_OTEL_ENDPOINT= --set KALLA_OTEL_TRACES_SAMPLER_ARG= --yes
otel "" parentbased_traceidratio 0.1
[ "$(retired_set)" = "FORS_OTEL_ENDPOINT FORS_OTEL_TRACES_SAMPLER " ] || fail "the retired variables listed are '$(retired_set)'"
rules="$(bash "$d/host/docker-user-firewall.sh" --dry-run --env-file "$env" --dns 192.0.2.53 2>&1)" || { echo "$rules"; fail "the firewall's dry run"; }
! grep -qF -- '192.0.2.40' <<< "$rules" || fail "the firewall opens the retired FORS_OTEL_ENDPOINT"
rm "$env"
ok "KALLA_OTEL_* set every service's telemetry and the firewall; FORS_OTEL_* set nothing and are listed as retired"

echo "== the holiday calendar's server (profile mcp-evenemang)"
base=(--domain example.se --gateway-url https://192.0.2.20 --oidc-authority https://192.0.2.10/realms/fors --hardened \
  --set KALLA_OTEL_ENDPOINT=https://192.0.2.30:4317 --yes)
# The image's default before the first release that has it, and after (release.yml's pin).
image_default() { sed -i -E "s#(KALLA_MCP_EVENEMANG_IMAGE:-)[^}]*#\1ghcr.io/example/mcp-evenemang:$1@sha256:$(printf '0%.0s' $(seq 64))#" "$d/compose.rag.yaml"; }
image_default unreleased
refused "before the first release with kalla-mcp-evenemang's image" "${base[@]}" --profiles mcp-evenemang
[ ! -e "$env" ] || fail "a refused run wrote deploy/.env"
init "${base[@]}" --profiles mcp-evenemang --set KALLA_MCP_EVENEMANG_IMAGE=kalla/mcp-evenemang:test
image_default 9.9.9
init "${base[@]}" --profiles mcp-evenemang --set KALLA_MCP_EVENEMANG_IMAGE=
refused 'KALLA_EVENTS_URL is an https:// URL' --set KALLA_EVENTS_URL=http://192.0.2.60/lov.html
init "${base[@]}" --profiles mcp-evenemang --oidc-authority ''
grep -q 'The profile mcp-evenemang needs the sign-in provider' "$work/init.log" || fail "the next steps don't name the missing provider"
# A stand-in for the resolver: the calendar's host is never really looked up here.
events_url="$(json | jq -r '.services["kalla-mcp-evenemang"].environment.Events__SourceUrl')"
events_host="${events_url#https://}"; events_host="${events_host%%/*}"
mkdir -p "$work/bin"
# shellcheck disable=SC2016 # expanded by the stand-in's shell
printf '#!/bin/sh\necho "$2" >> "%s"\ncase "$2" in gone.*) exit 2;; esac\necho "192.0.2.61 STREAM $2"\n' "$work/looked-up" > "$work/bin/getent"; chmod +x "$work/bin/getent"
events_rules() { # events_rules: the firewall's lines about the server's subnet, as "destination port" or the last word
  : > "$work/looked-up"
  PATH="$work/bin:$PATH" bash "$d/host/docker-user-firewall.sh" --dry-run --env-file "$env" --dns 192.0.2.53 > "$work/rules" 2>&1 \
    || { cat "$work/rules"; fail "the firewall's dry run"; }
  grep -F -- '-s 172.30.9.0/24' "$work/rules" || true
}
expect_rules() { # expect_rules PORTS...: DNS, exactly these IP:PORT for the network, everything else rejected
  local net='-A UME-RAG-EGRESS -s 172.30.9.0/24' in='-A UME-RAG-INPUT -s 172.30.9.0/24' reject='-j REJECT --reject-with icmp-admin-prohibited' at
  { echo "$net -d 172.30.9.0/24 -j RETURN"
    if [ $# -gt 0 ]; then for proto in udp tcp; do echo "$net -d 192.0.2.53 -p $proto --dport 53 -j RETURN"; done; fi
    for at in "$@"; do
      echo "$net -d ${at%:*} -p tcp --dport ${at#*:} -j RETURN"
      echo "$net -p tcp -m conntrack --ctorigdst ${at%:*} --ctorigdstport ${at#*:} -j RETURN"
      echo "$in -d ${at%:*} -p tcp --dport ${at#*:} -j RETURN"
    done
    echo "$net $reject"; echo "$in $reject"; } | sort > "$work/want"
  events_rules | sort | diff -u "$work/want" - || fail "the firewall's rules for 172.30.9.0/24 differ"
}
init "${base[@]}" --profiles mcp-evenemang
expect_rules 192.0.2.10:443 192.0.2.30:4317 192.0.2.61:443
looked_up() { grep -vxF database.clamav.net "$work/looked-up" | sort -u; }  # freshclam's mirror, with every profile
[ "$(looked_up)" = "$events_host" ] || fail "the firewall's default page is on $(looked_up), compose.rag.yaml's on $events_host"
init --set KALLA_EVENTS_URL=https://192.0.2.60:8443/lov.html --yes
[ "$(json | jq -r '.services["kalla-mcp-evenemang"].environment.Events__SourceUrl')" = https://192.0.2.60:8443/lov.html ] || fail "KALLA_EVENTS_URL"
expect_rules 192.0.2.10:443 192.0.2.30:4317 192.0.2.60:8443
[ -z "$(looked_up)" ] || fail "the firewall looked up $(looked_up)"
# An address ends at its path, its query or its fragment.
for tail in '?dag=1' '#idag' '/lov.html?a=/b#c'; do
  init --set "KALLA_EVENTS_URL=https://192.0.2.60$tail" --yes
  expect_rules 192.0.2.10:443 192.0.2.30:4317 192.0.2.60:443
done
# The page's host is gone: its opening is left out and named, and the other rules are there.
init --set KALLA_EVENTS_URL=https://gone.example/lov.html --yes
expect_rules 192.0.2.10:443 192.0.2.30:4317
grep -q '^warning: .*gone\.example.*KALLA_EVENTS_URL' "$work/rules" || fail "no warning names the page's host: $(grep -v '^-A' "$work/rules")"
for rule in '-A UME-RAG-EGRESS -s 172.30.3.0/24 -d 192.0.2.20 -p tcp --dport 443 -j RETURN' COMMIT; do
  grep -qxF -- "$rule" "$work/rules" || fail "with the page's host gone the rules lack: $rule"
done
# Any other destination still stops the script, so that nothing runs with half its rules.
init --gateway-url https://gone.example --yes
if PATH="$work/bin:$PATH" bash "$d/host/docker-user-firewall.sh" --dry-run --env-file "$env" --dns 192.0.2.53 > "$work/rules" 2>&1; then
  fail "the firewall goes on without the gateway"
fi
grep -qx 'error: cannot resolve gone.example' "$work/rules" || fail "the gateway that is gone: $(cat "$work/rules")"
# A space after a comma: Compose starts the service, so everything here has to see the profile too.
init --gateway-url https://192.0.2.20 --profiles 'clamav, mcp-evenemang' --set KALLA_EVENTS_URL=https://192.0.2.60/lov.html --yes
has "COMPOSE_PROFILES='clamav,mcp-evenemang'"
sed -i "s/^COMPOSE_PROFILES=.*/COMPOSE_PROFILES=clamav, mcp-evenemang/" "$env"
json | jq -e '.services | has("kalla-mcp-evenemang")' >/dev/null || fail "Compose does not start a profile after a space"
expect_rules 192.0.2.10:443 192.0.2.30:4317 192.0.2.60:443
init --yes; has "COMPOSE_PROFILES='clamav,mcp-evenemang'"
# With the profile mcp alone: no way out for the network, and the calendar's host is not even looked up.
init --profiles clamav,mcp --set KALLA_EVENTS_URL= --yes
expect_rules
[ -z "$(looked_up)" ] || fail "the firewall looks up the calendar's host without the profile"
json | jq -e '(.services | has("kalla-mcp-evenemang") | not) and (.networks | has("mcp-evenemang-egress") | not)' >/dev/null \
  || fail "the server or its network without the profile"
rm "$env"
ok "a placeholder image, an http page and a missing provider are named; the firewall opens the provider, the OTLP endpoint and the page's host, and nothing without the profile; a page that is gone stops no other rule; a space in the profiles changes nothing"

echo "== the host firewall's subnets are compose.hardened.yaml's"
init --domain example.se --gateway-url https://llm.example.se --backup-target local --hardened --profiles clamav,render,mcp,mcp-evenemang \
  --set KALLA_MCP_EVENEMANG_IMAGE=kalla/mcp-evenemang:test --yes
json | jq -r '.networks | to_entries[] | "\(.key) \(.value.ipam.config[0].subnet)"' | sort > "$work/subnets"
bash "$d/host/docker-user-firewall.sh" --print-subnets | sort | diff -u "$work/subnets" - || fail "the subnets differ"
# Without an env file the script still prints its subnets (#1308: env_value must not end it under set -e and pipefail).
[ -n "$(bash "$d/host/docker-user-firewall.sh" --print-subnets --env-file "$work/no-such.env")" ] || fail "no subnets without an env file"
ok "every network of the hardened stack has the firewall's subnet, also without an env file"
echo "== --data-root"
rm -f "$env"; root="$work/data"
# A project of its own: the runners' daemon may hold kalla_kalla-* volumes of other tests, which --data-root refuses.
init --domain example.se --gateway-url https://llm.example.se --backup-target local --data-root "$root/" \
  --set COMPOSE_PROJECT_NAME=kalla-init-test --yes
has "KALLA_DATA_ROOT='$root'"; has "COMPOSE_FILE='$d/compose.rag.yaml:$d/compose.backup.yaml:$d/compose.host-paths.yaml'"
for sub in postgres blobs pgbackrest upload-copy; do [ -d "$root/$sub" ] || fail "no $root/$sub"; done
[ -f "$root/.kalla-data-root" ] || fail "no marker in $root"
if [ "$(id -u)" = 0 ]; then
  [ "$(stat -c '%u %a' "$root/postgres")" = "999 700" ] || fail "postgres/ is $(stat -c '%u %a' "$root/postgres"), not 999 700"
else
  grep -q "sudo chown 999:999 $root/postgres && sudo chmod 700 $root/postgres" "$work/init.log" || fail "no chown step for postgres/: $(cat "$work/init.log")"
fi
json > "$work/c.json"
for v in kalla-postgres-data:postgres kalla-blobs:blobs kalla-pgbackrest-repo:pgbackrest kalla-upload-copy:upload-copy; do
  [ "$(jq -r --arg v "${v%%:*}" '.volumes[$v].driver_opts.device' "$work/c.json")" = "$root/${v#*:}" ] || fail "${v%%:*} is not bound to $root/${v#*:}"
done
touch "$root/postgres/PG_VERSION"; init --yes
has "KALLA_DATA_ROOT='$root'"; grep -q "compose.host-paths.yaml" "$env" || fail "a re-run dropped compose.host-paths.yaml"
mkdir -p "$work/other"; touch "$work/other/file"
refused "is not empty and not Källa's" --data-root "$work/other"
refused "--data-root is an absolute path" --data-root data
rm -f "$env"; refused "the host-paths overlay needs --data-root" --domain example.se --gateway-url https://llm.example.se --overlays host-paths
ok "--data-root: the overlay, the directories and the marker, a re-run, and three refusals"

echo "== a site overlay of the operator's own"
rm -f "$env"; init --domain example.se --gateway-url https://llm.example.se --backup-target local --yes
printf 'services: {}\n' > "$work/site.yaml"
sed -i "s#^COMPOSE_FILE='\(.*\)'\$#COMPOSE_FILE='\1:$work/site.yaml'#" "$env"
init --yes
has "COMPOSE_FILE='$d/compose.rag.yaml:$d/compose.backup.yaml:$work/site.yaml'"
init --overlays backup,rolling --yes
has "COMPOSE_FILE='$d/compose.rag.yaml:$d/compose.backup.yaml:$d/compose.rolling.yaml:$work/site.yaml'"
ok "a re-run keeps a site overlay in COMPOSE_FILE, after the bundle's files"

echo "== the state directory"
state="$work/state"
init --domain example.se --gateway-url https://llm.example.se --gateway-ca-file "$work/gw-ca.pem" --yes
grep -qx "KALLA_GATEWAY_CA_DIR='$d/gateway-ca'" "$env" || fail "the CA isn't in the bundle's deploy/ before the move"
[ -f "$d/.env" ] || fail "no deploy/.env to move"
KALLA_STATE_DIR="$state" init --yes
[ ! -e "$d/.env" ] || fail "deploy/.env is still in the bundle"
grep -qx "FORS_DOMAIN='example.se'" "$state/.env" || fail "the moved env file lost its values: $(cat "$state/.env")"
[ "$(stat -c %a "$state/.env")" = 600 ] || fail "the state directory's env file is not mode 600"
grep -q "Moved $d/.env to $state/.env" "$work/init.log" || fail "the move isn't reported: $(cat "$work/init.log")"
grep -q -- "--env-file $state/.env" "$work/init.log" || fail "the next steps don't name $state/.env"
grep -qx "KALLA_GATEWAY_CA_DIR='$state/gateway-ca'" "$state/.env" || fail "the bundle's gateway CA wasn't carried to the state directory"
cmp -s "$work/gw-ca.pem" "$state/gateway-ca/ca.pem" || fail "the carried CA differs"
KALLA_STATE_DIR="$state" init --gateway-ca-file "$work/gw-ca.pem" --yes
cmp -s "$work/gw-ca.pem" "$state/gateway-ca/ca.pem" || fail "the gateway's CA is not in the state directory"
grep -qx "KALLA_GATEWAY_CA_DIR='$state/gateway-ca'" "$state/.env" || fail "KALLA_GATEWAY_CA_DIR doesn't name the state directory"
echo "COMPOSE_PROFILES=''" > "$d/.env"
KALLA_STATE_DIR="$state" refused "two env files, $d/.env and $state/.env"
rm "$d/.env"
ok "a deploy/.env is moved to the state directory with its values; the gateway's CA goes there; two env files are refused"

grep -q -- '--backup-target TARGET' <<< "$(bash "$d/init-deployment.sh" --help)" || fail "--help does not list the options"
echo PASS
