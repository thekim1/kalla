#!/usr/bin/env bash
# Writes the deployment's env file for Docker Compose: the variables of deploy/compose.rag.yaml (the Portainer stack's
# names) and COMPOSE_FILE with the overlays in use. It lives in the state directory, KALLA_STATE_DIR (default
# /etc/kalla, so run it as root), outside every bundle (Decisions "Compose host layout and upgrades"): a new bundle is
# pointed at it by running its own init-deployment.sh, which writes COMPOSE_FILE with its own directory. A deploy/.env
# from before is moved there on the first run; a deploy/.env beside the state directory's, or a second state directory,
# is refused. Run by sudo, it gives the file to the user who ran sudo (that user's `dc` reads it). In
# a clone, KALLA_STATE_DIR=deploy keeps the file in deploy/. It generates no certificate or secret: kalla-bootstrap does, in the volumes, at
# the first `up`, and ends its log with what is still missing and the setup wizard's address. Sign-in is set in the
# setup wizard (https://<admin host>:9543/setup without a proxy, the setup code in kalla-admin's log); only with
# --hardened is the provider's address asked for, since the host firewall lets kalla-admin reach that provider alone. A
# re-run changes what its options name and keeps every other line. A secret it is given (a key file, S3 credentials)
# is kept in the env file, mode 600, as Portainer keeps it in the stack's variables.
#
#   sudo deploy/init-deployment.sh                  # asks for the domain and the gateway's address
#   sudo deploy/init-deployment.sh --domain example.se --gateway-url https://llm.example.se --backup-target /mnt/backup --yes
#   docker compose --env-file /etc/kalla/.env up -d --wait
#
# Options (each sets the variable it names):
#   --domain DOMAIN          FORS_DOMAIN: kalla-api, kalla-admin and Open WebUI are rag., rag-admin. and chat.DOMAIN
#   --api-host HOST, --admin-host HOST
#                            KALLA_API_HOST, KALLA_ADMIN_HOST: a name of its own instead
#   --gateway-url URL        KALLA_GATEWAY_URL: the gateway's https URL (required)
#   --gateway-ca-file FILE   the gateway's CA certificate (a gateway on this host: deploy/certs/ca.pem of its
#                            directory), copied to gateway-ca/ca.pem in the state directory, which
#                            KALLA_GATEWAY_CA_DIR then names;
#                            give it again when the gateway gets a new CA. Not needed for a gateway with a public
#                            certificate. (Only the certificate is copied: the gateway's directory also holds its keys.)
#   --gateway-secrets-dir DIR  KALLA_GATEWAY_SECRETS_DIR: the credential keys a gateway on this host wrote from
#                            Källa's manifest (deploy/portainer/integration-manifest.json): DIR/Kalla/rag-api,
#                            kalla-admin and kalla-worker
#   --gateway-credential-key-file SERVICE=FILE
#                            KALLA_<SERVICE>_GATEWAY_KEY: a key issued by hand for api, admin or worker; wins
#   --profiles LIST          COMPOSE_PROFILES [clamav]: clamav, render, openwebui, proxy, mcp and mcp-evenemang (the hosted
#                            MCP servers kalla-mcp-kommun and kalla-mcp-evenemang, which need --oidc-authority),
#                            comma-separated
#   --backup-target TARGET   KALLA_BACKUP_TARGET, with compose.backup.yaml: a directory on the backup share
#                            (DIR/pgbackrest and DIR/uploads), s3://ENDPOINT/BUCKET[/PATH], or local (two volumes: test
#                            hosts only)
#   --backup-s3-credentials-file FILE  the access key and the secret key on two lines; --backup-s3-region REGION
#   --host-memory 16|24      KALLA_HOST_MEMORY; 24 adds compose.host-24g.yaml and compose.clamav-conf.yaml
#   --freshclam-proxy HOST:PORT  KALLA_FRESHCLAM_PROXY, with compose.clamav-conf.yaml
#   --hardened               compose.hardened.yaml: the host firewall, the ingestion slice (deploy/host/install.sh)
#   --oidc-authority URL     KALLA_OIDC_AUTHORITY: the sign-in provider (asked for with --hardened)
#   --proxy-address LIST     KALLA_PROXY_SOURCES: your reverse proxy's IPv4 addresses or CIDRs, which the host firewall
#                            alone admits to the published ports
#   --rolling                compose.rolling.yaml: a second kalla-api and kalla-admin (deploy/rolling-update.sh)
#   --data-root DIR          KALLA_DATA_ROOT, with compose.host-paths.yaml: the database, the blobs and (with
#                            --backup-target local) the backups on a host disk, in DIR/postgres, DIR/blobs,
#                            DIR/pgbackrest and DIR/upload-copy, created with their owners (as root). DIR is new, empty
#                            or Källa's (DIR/.kalla-data-root); for a new deployment, not to move one
#   --overlays LIST          the overlays exactly: backup, hardened, host-24g, clamav-conf, rolling, host-paths (empty:
#                            none)
#   --set NAME=VALUE         any other variable (deploy/portainer/stack.env.example lists them); empty removes it,
#                            except KALLA_INGESTION_SLICE, whose empty value is kept (a host without the slice)
#   --set-file NAME=FILE     the same with FILE's first line as the value, for a secret (KALLA_OIDC_CLIENT_SECRET)
#   --yes                    no questions: a missing required value stops the run
set -euo pipefail
umask 077
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
yes=0; overlays_given=""; add=(); sets=()
usage() { awk 'NR > 1 && !/^#/ { exit } NR > 1 { sub(/^# ?/, ""); print }' "${BASH_SOURCE[0]}"; exit "${1:-0}"; }
die() { echo "error: $*" >&2; exit 1; }
readable() { [ -r "$1" ] && [ -f "$1" ] || die "cannot read $1"; }
# dir_of DIR: a directory this user can enter (#874: a gateway's integration-secrets is the services' uid's, mode 700).
dir_of() {
  [ -d "$1" ] || die "no directory $1"
  [ -x "$1" ] || die "cannot enter $1 as $(id -un): run deploy/init-deployment.sh as root (sudo) or as the directory's owner"
}

# The state directory and its env file; the deploy/.env of a host from before, which is moved there.
state_dir="${KALLA_STATE_DIR:-/etc/kalla}"; [ "$state_dir" = / ] || state_dir="${state_dir%/}"
[[ "$state_dir" == /* ]] || state_dir="$(pwd)/$state_dir"
env_file="$state_dir/.env"; old_env="$here/.env"; moved=""; read_env="$env_file"
same() { [ "$(cd "$1" 2>/dev/null && pwd -P)" = "$(cd "$2" 2>/dev/null && pwd -P)" ]; }
if [ "$state_dir" != /etc/kalla ] && [ -e /etc/kalla/.env ] && ! same "$state_dir" /etc/kalla; then
  die "a state directory exists already, /etc/kalla, and KALLA_STATE_DIR names $state_dir: keep one (Decisions \"Compose host layout and upgrades\")"
fi
if [ -e "$old_env" ] && ! same "$here" "$state_dir"; then
  [ ! -e "$env_file" ] || die "two env files, $old_env and $env_file: the state directory's is the one in use, so remove $old_env"
  moved="$old_env"; read_env="$old_env"
fi
(umask 022; mkdir -p "$state_dir") 2>/dev/null || die "cannot create $state_dir as $(id -un): run deploy/init-deployment.sh as root (sudo), or set KALLA_STATE_DIR"
# The user who ran sudo keeps reading the file, as deploy/.env was theirs.
owner=""; [ "$(id -u)" != 0 ] || [ -z "${SUDO_UID:-}" ] || owner="$SUDO_UID:${SUDO_GID:-$SUDO_UID}"

declare -A val=(); order=()
put() { [ -n "${val[$1]+x}" ] || order+=("$1"); val[$1]="$2"; }
get() { echo "${val[$1]:-}"; }
# The current env file, read (never sourced: it is Compose's file, not a shell script), quotes removed.
if [ -f "$read_env" ]; then
  while IFS= read -r line; do
    [[ "$line" =~ ^([A-Z_][A-Z0-9_]*)=(.*)$ ]] || continue
    n="${BASH_REMATCH[1]}"; v="${BASH_REMATCH[2]}"
    if [[ "$v" =~ ^\'(.*)\'$ || "$v" =~ ^\"(.*)\"$ ]]; then v="${BASH_REMATCH[1]}"; fi
    put "$n" "$v"
  done < "$read_env"
fi
# The overlays the env file uses already.
# The overlays the env file uses already, and any other file in COMPOSE_FILE: a site overlay of the operator's own
# (outside deploy/, docs/upgrade-guide.md, *Your host differs from the bundle*), which every run keeps, after the
# bundle's files. The bundle's own files are written with this bundle's directory, so a new bundle takes over.
known="rag backup hardened host-24g clamav-conf rolling host-paths"
overlays=" "; site_files=()
while IFS= read -r f; do
  [ -n "$f" ] || continue
  o="$(sed -n 's#^\(.*/\)\{0,1\}compose\.\(.*\)\.yaml$#\2#p' <<< "$f")"
  if [ -n "$o" ] && [[ " $known " == *" $o "* ]]; then [ "$o" = rag ] || overlays="$overlays$o "
  else site_files+=("$f"); fi
done < <(get COMPOSE_FILE | tr ':' '\n')

while [ $# -gt 0 ]; do
  case "$1" in
    --hardened|--rolling) add+=("${1#--}"); shift; continue;;
    --yes|-y) yes=1; shift; continue;;
    -h|--help) usage 0;;
    -*) [ $# -ge 2 ] || die "$1 needs a value";;
  esac
  case "$1" in
    --domain) sets+=("FORS_DOMAIN=$2");; --api-host) sets+=("KALLA_API_HOST=$2");;
    --admin-host) sets+=("KALLA_ADMIN_HOST=$2");; --gateway-url) sets+=("KALLA_GATEWAY_URL=${2%/}");;
    --gateway-ca-file)
      readable "$2"; grep -q 'BEGIN CERTIFICATE' "$2" || die "$2 is not a PEM certificate"
      ! grep -q 'PRIVATE KEY' "$2" || die "$2 holds a private key: give the CA's certificate only"
      mkdir -p "$state_dir/gateway-ca"; (umask 022; cat "$2" > "$state_dir/gateway-ca/ca.pem"); chmod 755 "$state_dir/gateway-ca"
      sets+=("KALLA_GATEWAY_CA_DIR=$state_dir/gateway-ca");;
    --gateway-secrets-dir) dir_of "$2"; sets+=("KALLA_GATEWAY_SECRETS_DIR=$(cd "$2" && pwd)");;
    --gateway-credential-key-file)
      svc="${2%%=*}"; case "$svc" in api|admin|worker) ;; *) die "$1 SERVICE=FILE: SERVICE is api, admin or worker";; esac
      readable "${2#*=}"; sets+=("KALLA_${svc^^}_GATEWAY_KEY=$(sed -n 1p "${2#*=}" | tr -d '\r')");;
    --profiles) sets+=("COMPOSE_PROFILES=$2");;
    --backup-target) sets+=("KALLA_BACKUP_TARGET=${2%/}"); add+=(backup);;
    --backup-s3-credentials-file)
      readable "$2"
      sets+=("KALLA_BACKUP_S3_KEY=$(sed -n 1p "$2" | tr -d '\r')" "KALLA_BACKUP_S3_KEY_SECRET=$(sed -n 2p "$2" | tr -d '\r')");;
    --backup-s3-region) sets+=("KALLA_BACKUP_S3_REGION=$2");;
    --host-memory) sets+=("KALLA_HOST_MEMORY=$2");;
    --freshclam-proxy) sets+=("KALLA_FRESHCLAM_PROXY=$2"); add+=(clamav-conf);;
    --data-root) sets+=("KALLA_DATA_ROOT=${2%/}"); add+=(host-paths);;
    --oidc-authority) sets+=("KALLA_OIDC_AUTHORITY=$2");; --proxy-address) sets+=("KALLA_PROXY_SOURCES=$2");;
    --overlays) overlays_given=1; overlays=" ${2//,/ } ";;
    --set) sets+=("$2");;
    --set-file) readable "${2#*=}"; sets+=("${2%%=*}=$(sed -n 1p "${2#*=}" | tr -d '\r')");;
    *) echo "unknown option: $1" >&2; usage 1;;
  esac
  shift 2
done

# Retired variables (Decisions "Deployment values across releases"): the names in compose.rag.yaml's KALLA_RETIRED_SET.
retired=" $(grep -oE '\$\{[A-Z0-9_]+:\+[A-Z0-9_]+\}' "$here/compose.rag.yaml" | sed -nE 's/^\$\{([A-Z0-9_]+):\+\1\}$/\1/p' | tr '\n' ' ') "
for s in ${sets[@]+"${sets[@]}"}; do
  name="${s%%=*}"; v="${s#*=}"
  [[ "$s" == *=* && "$name" =~ ^[A-Z][A-Z0-9_]*$ ]] || die "--set takes NAME=VALUE, not $s"
  [ "$name" != COMPOSE_FILE ] || die "COMPOSE_FILE follows the overlays: use --overlays"
  [[ "$retired" != *" $name "* ]] || die "$name is no longer read (docs/upgrade-guide.md says what replaced it)"
  case "$v" in *"'"*|*$'\n'*) die "the value of $name contains ' or a line break";; esac
  put "$name" "$v"
done
# The gateway's CA that --gateway-ca-file wrote into a bundle's deploy/ before the state directory: copied there, so a
# new bundle beside the old one, or the old one removed, still finds it.
ca="$(get KALLA_GATEWAY_CA_DIR)"
if [[ "$ca" == */deploy/gateway-ca ]] && [ "$ca" != "$state_dir/gateway-ca" ] && [ -f "$ca/ca.pem" ] && ! same "$ca" "$state_dir/gateway-ca"; then
  mkdir -p "$state_dir/gateway-ca"; (umask 022; cat "$ca/ca.pem" > "$state_dir/gateway-ca/ca.pem"); chmod 755 "$state_dir/gateway-ca"
  put KALLA_GATEWAY_CA_DIR "$state_dir/gateway-ca"; echo "Copied the gateway's CA from $ca to $state_dir/gateway-ca."
fi
# A first run's profiles: the malware scan. Set and empty (--profiles ''), none.
[ -n "${val[COMPOSE_PROFILES]+x}" ] || put COMPOSE_PROFILES clamav
# Compose trims a space after a comma; written without, every check of the list sees the same profiles.
put COMPOSE_PROFILES "$(get COMPOSE_PROFILES | tr -d ' ')"

ask() { # ask NAME PROMPT: NAME from the terminal unless it has a value; required with --yes
  [ -z "$(get "$1")" ] || return 0
  [ "$yes" = 0 ] && [ -t 0 ] || die "$2 is required (see --help)"
  local reply; read -r -p "$2: " reply; put "$1" "${reply%/}"
}
if [ -z "$(get FORS_DOMAIN)" ] && [ -z "$(get KALLA_API_HOST)" ]; then ask FORS_DOMAIN "The domain (rag.<domain> is kalla-api's name)"; fi
ask KALLA_GATEWAY_URL "The gateway's URL (https://...)"

for o in ${add[@]+"${add[@]}"}; do [[ "$overlays" == *" $o "* ]] || overlays="$overlays $o "; done
case "$(get KALLA_HOST_MEMORY)" in
  ""|16) overlays="${overlays// host-24g / }"; [ -n "$(get KALLA_FRESHCLAM_PROXY)" ] || [ -n "$overlays_given" ] || overlays="${overlays// clamav-conf / }";;
  24) for o in host-24g clamav-conf; do [[ "$overlays" == *" $o "* ]] || overlays="$overlays $o "; done;;
  *) die "--host-memory is 16 or 24";;
esac
if [[ "$overlays" == *" hardened "* ]] && [ -z "$(get KALLA_OIDC_AUTHORITY)" ] && [ "$yes" = 0 ] && [ -t 0 ]; then
  echo "With the host firewall kalla-admin reaches only the sign-in provider named here, and the setup wizard's test sign-in"
  echo "needs it. Keycloak: https://<host>/realms/<realm>; Entra ID: https://login.microsoftonline.com/<tenant>/v2.0."
  read -r -p "The sign-in provider's address (empty: none for now): " reply; put KALLA_OIDC_AUTHORITY "$reply"
fi

# Checks, then what follows from the values.
[ -n "$(get FORS_DOMAIN)$(get KALLA_API_HOST)" ] || die "--domain or --api-host is required"
for n in FORS_DOMAIN KALLA_API_HOST KALLA_ADMIN_HOST KALLA_OPENWEBUI_HOST; do
  v="$(get "$n")"; [ -z "$v" ] || [[ "$v" =~ ^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$ ]] || die "$n takes a host or domain name, not $v"
done
case "$(get KALLA_GATEWAY_URL)" in https://*) ;; *) die "the gateway's URL is an https:// URL";; esac
case "$(get KALLA_OIDC_AUTHORITY)" in ""|https://*) ;; *) die "the sign-in provider's address is an https:// URL";; esac
for p in $(get COMPOSE_PROFILES | tr ',' ' '); do
  case "$p" in clamav|render|openwebui|proxy|mcp|mcp-evenemang) ;; *) die "unknown profile $p: clamav, render, openwebui, proxy, mcp or mcp-evenemang";; esac
done
case "$(get KALLA_EVENTS_URL)" in ""|https://*) ;; *) die "KALLA_EVENTS_URL is an https:// URL";; esac
# Before the release that first has its image, the server's default image is a placeholder: said here, since Docker's own
# error is only that it cannot pull it.
if [[ ",$(get COMPOSE_PROFILES)," == *,mcp-evenemang,* ]] && [ -z "$(get KALLA_MCP_EVENEMANG_IMAGE)" ] \
    && grep -q 'KALLA_MCP_EVENEMANG_IMAGE:-[^}]*:unreleased@' "$here/compose.rag.yaml"; then
  die "the profile mcp-evenemang: these files are from before the first release with kalla-mcp-evenemang's image. Use a release that has it, or --set KALLA_MCP_EVENEMANG_IMAGE=IMAGE with one you built (docs/tools.md)"
fi
for o in $overlays; do
  case "$o" in backup|hardened|host-24g|clamav-conf|rolling|host-paths) ;; *) die "unknown overlay $o";; esac
done
for a in $(get KALLA_PROXY_SOURCES | tr ',' ' '); do
  [[ "$a" =~ ^[0-9]+(\.[0-9]+){3}(/[0-9]+)?$ ]] || die "--proxy-address takes IPv4 addresses or CIDRs, comma-separated: $a"
done
[ -z "$(get KALLA_FRESHCLAM_PROXY)" ] || [[ "$(get KALLA_FRESHCLAM_PROXY)" =~ ^[A-Za-z0-9.-]+:[0-9]+$ ]] || die "--freshclam-proxy is HOST:PORT"
target="$(get KALLA_BACKUP_TARGET)"
case "$target" in
  "") [[ "$overlays" != *" backup "* ]] || die "the backup overlay needs --backup-target";;
  s3://*/?*) [ -n "$(get KALLA_BACKUP_S3_KEY)" ] && [ -n "$(get KALLA_BACKUP_S3_KEY_SECRET)" ] \
      || die "an s3:// backup target needs --backup-s3-credentials-file"
    t="${target#s3://}"; put KALLA_BACKUP_ENDPOINT "${t%%/*}"; put KALLA_BACKUP_DIR ""; put KALLA_UPLOAD_BACKUP_DIR "";;
  local) put KALLA_BACKUP_ENDPOINT ""; put KALLA_BACKUP_DIR ""; put KALLA_UPLOAD_BACKUP_DIR "";;
  /*) put KALLA_BACKUP_ENDPOINT ""; put KALLA_BACKUP_DIR "$target/pgbackrest"; put KALLA_UPLOAD_BACKUP_DIR "$target/uploads";;
  *) die "--backup-target is an absolute path, s3://ENDPOINT/BUCKET[/PATH] or local";;
esac
compose_file="$here/compose.rag.yaml"
for o in backup hardened host-24g clamav-conf rolling host-paths; do
  [[ "$overlays" != *" $o "* ]] || compose_file="$compose_file:$here/compose.$o.yaml"
done
for f in ${site_files[@]+"${site_files[@]}"}; do compose_file="$compose_file:$f"; done
[[ "$compose_file" != *"'"* ]] || die "the path $here contains '"

# Data on a host disk (compose.host-paths.yaml; Decisions "Compose host layout and upgrades"): the directories with
# their owners. One that holds data already keeps its owner; a chown this user may not do is printed as a next step.
data_todo=()
if [[ "$overlays" == *" host-paths "* ]]; then
  root="$(get KALLA_DATA_ROOT)"
  [ -n "$root" ] || die "the host-paths overlay needs --data-root"
  [[ "$root" == /?* ]] || die "--data-root is an absolute path, not $root"
  marker="$root/.kalla-data-root"
  if [ -d "$root" ] && [ ! -e "$marker" ] && [ -n "$(ls -A "$root" 2>/dev/null)" ]; then
    die "$root is not empty and not Källa's (no .kalla-data-root): give a new or empty directory"
  fi
  # A volume that exists already stays where it is: Compose doesn't move it to the new path.
  project="$(get COMPOSE_PROJECT_NAME)"; project="${project:-kalla}"
  if command -v docker >/dev/null && docker info >/dev/null 2>&1; then
    for v in postgres-data:postgres blobs:blobs pgbackrest-repo:pgbackrest upload-copy:upload-copy; do
      name="${project}_kalla-${v%%:*}"
      docker volume inspect "$name" >/dev/null 2>&1 || continue
      dev="$(docker volume inspect -f '{{index .Options "device"}}' "$name" 2>/dev/null || true)"
      [ "$dev" = "$root/${v#*:}" ] || die "the volume $name exists already (${dev/<no value>/a named volume}), and Compose doesn't move it to $root/${v#*:}: --data-root is for a new deployment (docs/upgrade-guide.md, *Your host differs from the bundle*)"
    done
  fi
  mkdir -p "$root" 2>/dev/null || die "cannot create $root as $(id -un): run deploy/init-deployment.sh as root (sudo)"
  chmod 755 "$root" 2>/dev/null || true
  for d in postgres:999:700 blobs:1654:750 pgbackrest:999:750 upload-copy:1654:750; do
    IFS=: read -r name uid mode <<< "$d"; p="$root/$name"
    mkdir -p "$p" 2>/dev/null || die "cannot create $p as $(id -un): run deploy/init-deployment.sh as root (sudo)"
    [ -z "$(ls -A "$p" 2>/dev/null)" ] || continue
    if { [ "$(stat -c %u "$p")" = "$uid" ] || chown "$uid:$uid" "$p" 2>/dev/null; } && chmod "$mode" "$p" 2>/dev/null; then :
    else data_todo+=("sudo chown $uid:$uid $p && sudo chmod $mode $p"); fi
  done
  [ -e "$marker" ] || (umask 022; echo "# Källa's data root: deploy/init-deployment.sh --data-root, deploy/compose.host-paths.yaml" > "$marker")
fi

tmp="$(mktemp "$env_file.XXXXXX")"
{
  echo "# Written by deploy/init-deployment.sh (its --help lists the options); edit it with a re-run, or by hand."
  printf "COMPOSE_FILE='%s'\n" "$compose_file"
  for n in "${order[@]}"; do
    # An empty value is left out, but an empty COMPOSE_PROFILES stays (none, not a first run's default), and an empty
    # KALLA_INGESTION_SLICE (no slice on this host, where unset means rag-ingestion.slice).
    if [ "$n" != COMPOSE_FILE ] && { [ -n "${val[$n]}" ] || [ "$n" = COMPOSE_PROFILES ] || [ "$n" = KALLA_INGESTION_SLICE ]; }; then printf "%s='%s'\n" "$n" "${val[$n]}"; fi
  done
} > "$tmp"
chmod 600 "$tmp"; [ -z "$owner" ] || chown "$owner" "$tmp"; mv -f "$tmp" "$env_file"
if [ -n "$moved" ]; then rm -f "$moved"; echo "Moved $moved to $env_file (the state directory, outside the bundle)."; fi

admin="$(get KALLA_ADMIN_HOST)"; [ -n "$admin" ] || admin="${val[FORS_DOMAIN]:+rag-admin.$(get FORS_DOMAIN)}"
api="$(get KALLA_API_HOST)"; [ -n "$api" ] || api="${val[FORS_DOMAIN]:+rag.$(get FORS_DOMAIN)}"
# The setup wizard's address, as kalla-bootstrap gives it (#874): through the TLS proxy (profile proxy) when kalla-admin has
# a host name of its own, else on kalla-admin's port.
if [[ ",$(get COMPOSE_PROFILES)," == *,proxy,* ]] && [ -n "$admin" ] && [ "$admin" != "$api" ]; then
  port="$(get KALLA_PROXY_PORT)"; port="${port:-443}"
else
  port="$(get KALLA_ADMIN_PORT)"; port="${port:-9543}"
fi
admin="${admin:-$api}"; [ "$port" = 443 ] || admin="$admin:$port"
dc="docker compose --env-file $env_file"
echo "Wrote $env_file (mode 600). Next:"
for t in ${data_todo[@]+"${data_todo[@]}"}; do echo "  $t    # the data directory's owner: not given as $(id -un)"; done
[[ "$overlays" != *" hardened "* ]] || echo "  sudo $here/host/install.sh    # before the first up: the slice, the firewall, the timers"
echo "  $dc up -d --wait"
echo "  $dc logs kalla-bootstrap    # its last lines: what is still missing, and the setup wizard's address"
echo "  $dc logs kalla-admin | grep 'Setup code'    # for https://$admin/setup"
if [[ "$overlays" == *" backup "* ]]; then
  echo "  $dc exec -T kalla-postgres pgbackrest --stanza=ragdb stanza-create    # once per database or repository"
  [[ "$overlays" == *" hardened "* ]] || echo "  sudo $here/host/install.sh    # the backup and certificate timers"
fi
echo "  $here/escrow-keys.sh /media/<escrow>    # every key a restored database needs: without them it is unusable"
[[ ",$(get COMPOSE_PROFILES)," == *,proxy,* ]] || [ -n "$(get KALLA_PROXY_SOURCES)" ] || [ -n "$(get KALLA_API_PUBLIC_URL)" ] \
  || echo "Without a TLS proxy (the profile proxy, or yours) kalla-api is https://<its name>:8543: --set KALLA_API_PUBLIC_URL=..."
if [[ "$overlays" == *" hardened "* ]] && [ -z "$(get KALLA_OIDC_AUTHORITY)" ]; then
  echo "The host firewall lets kalla-admin reach no sign-in provider yet: run again with --oidc-authority URL."
fi
# The hosted MCP servers (profiles mcp and mcp-evenemang, docs/tools.md): each checks tokens against the declared provider,
# and the tool hub asks for them as kalla-tools.
tool_servers=0
for p in mcp:kalla-mcp-kommun mcp-evenemang:kalla-mcp-evenemang; do
  [[ ",$(get COMPOSE_PROFILES)," == *",${p%%:*},"* ]] || continue
  tool_servers=1
  [ -n "$(get KALLA_OIDC_AUTHORITY)" ] \
    || echo "The profile ${p%%:*} needs the sign-in provider: run again with --oidc-authority URL (${p#*:} checks tokens against it)."
done
if [ "$tool_servers" = 1 ]; then
  [ -n "$(get KALLA_TOOLS_CLIENT_SECRET)" ] || echo "The tool identity kalla-tools has no client secret (Keycloak): --set-file KALLA_TOOLS_CLIENT_SECRET=FILE, the value in the realm's rag-additions.tools.json (on Entra its certificate instead: docs/tools.md)."
fi
