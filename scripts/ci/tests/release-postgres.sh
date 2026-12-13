#!/usr/bin/env bash
# Tests scripts/ci/release-postgres.sh offline (#1469): a throwaway repository with release tags as its origin, a
# stand-in for the release asset download and one for the registry check.
#
#   bash scripts/ci/tests/release-postgres.sh
#
# Cases: unchanged since the previous tag reuses its image (a tag run and a dry run); the previous tag is the newest one
# below the tag being released; a change to the Dockerfile or to pgbackrest.conf builds; the forced rebuild builds; an
# image the registry no longer has, an asset with no pinned reference and no earlier tag all build.
set -euo pipefail
# The release step's own settings (release.yml) must not reach the cases.
unset CURRENT_TAG FORCE_REBUILD GITHUB_OUTPUT RELEASE_ASSET IMAGE_INSPECT

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/../release-postgres.sh"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
failures=0

git_() { git -c user.name=test -c user.email=test@example.invalid -c init.defaultBranch=main -c advice.detachedHead=false "$@"; }

# The stand-ins.
cat > "$work/asset" <<'EOF'
#!/usr/bin/env bash
# release-asset.sh TAG NAME OUT: the tag's Portainer stack, its postgres image pinned (or not, for v0.0.9).
v="${1#v}"; d="$(printf '%s' "$v" | sha256sum | cut -c1-64)"
case "$1" in
  v0.0.9) echo "    image: \${KALLA_POSTGRES_IMAGE:-ghcr.io/example/kalla/postgres:$v}" > "$3";;
  v0.0.8) echo "    image: \${KALLA_POSTGRES_IMAGE:?set it}" > "$3";;
  *) echo "    image: \${KALLA_POSTGRES_IMAGE:-ghcr.io/example/kalla/postgres:$v@sha256:$d}" > "$3";;
esac
EOF
chmod +x "$work/asset"
digest() { printf '%s' "$1" | sha256sum | cut -c1-64; }

# origin: v0.1.0, then a Dockerfile change tagged v0.2.0, then a change elsewhere (main's tip).
origin="$work/origin"; mkdir -p "$origin"
(
  cd "$origin"; git_ init -q
  mkdir -p images/postgres deploy/pgbackrest scripts/ci src
  echo "FROM postgres" > images/postgres/Dockerfile; echo "[global]" > deploy/pgbackrest/pgbackrest.conf; echo a > src/a
  cp "$script" scripts/ci/release-postgres.sh
  git_ add -A; git_ commit -qm one; git_ tag v0.1.0
  echo "RUN true" >> images/postgres/Dockerfile; git_ commit -qam two; git_ tag v0.2.0
  echo b > src/a; git_ commit -qam three
)

# run NAME [VAR=value...] -> the script's output in $work/NAME.out, from a fresh shallow clone of origin at REF (main).
run() {
  local name="$1"; shift
  local ref=main clone="$work/clone-$name"
  for a in "$@"; do case "$a" in REF=*) ref="${a#REF=}";; esac; done
  git_ clone -q --no-tags --depth 1 --branch "$ref" "file://$origin" "$clone" 2>/dev/null ||
    { git_ clone -q --no-tags "file://$origin" "$clone"; git_ -C "$clone" checkout -q "$ref"; }
  (
    cd "$clone"
    for a in "$@"; do case "$a" in REF=*) ;; *) export "${a?}";; esac; done
    GITHUB_OUTPUT="$work/$name.out" RELEASE_ASSET="${RELEASE_ASSET:-$work/asset}" IMAGE_INSPECT="${IMAGE_INSPECT:-true}" \
      bash scripts/ci/release-postgres.sh
  ) 2> "$work/$name.err" || { echo "FAIL $name: the script failed"; cat "$work/$name.err"; failures=$((failures + 1)); return 0; }
}
expect() {
  local name="$1" line="$2"
  if grep -qxF -- "$line" "$work/$name.out"; then echo "ok   $name: $line"
  else echo "FAIL $name: no '$line' in:"; sed 's/^/       /' "$work/$name.out"; failures=$((failures + 1)); fi
}
change() { (cd "$origin" && eval "$1" && git_ commit -qam "$2"); }

image020="ghcr.io/example/kalla/postgres:0.2.0@sha256:$(digest 0.2.0)"

run tag-unchanged CURRENT_TAG=v0.3.0
expect tag-unchanged reuse=true
expect tag-unchanged "image=$image020"
expect tag-unchanged from=v0.2.0

run dry-run-unchanged
expect dry-run-unchanged reuse=true
expect dry-run-unchanged "image=$image020"

run forced FORCE_REBUILD=true
expect forced reuse=false
expect forced "reason=a rebuild was asked for"

# Releasing v0.2.0 itself (its tag exists): compared with v0.1.0, and the Dockerfile changed since.
run tag-below REF=v0.2.0 CURRENT_TAG=v0.2.0
expect tag-below reuse=false
expect tag-below "reason=changed since v0.1.0: images/postgres/Dockerfile"

run gone IMAGE_INSPECT=false
expect gone reuse=false
expect gone "reason=$image020 is not in its registry"

(cd "$origin" && git_ tag v0.0.9 v0.1.0)
run first-tag REF=v0.1.0 CURRENT_TAG=v0.1.0
expect first-tag reuse=false
expect first-tag "reason=v0.0.9's stack names no kalla/postgres image pinned by digest ('ghcr.io/example/kalla/postgres:0.0.9')"
(cd "$origin" && git_ tag -d v0.0.9 > /dev/null && git_ tag v0.0.8 v0.1.0)
run no-default REF=v0.1.0 CURRENT_TAG=v0.1.0
expect no-default reuse=false
expect no-default "reason=v0.0.8's stack names no kalla/postgres image pinned by digest ('')"
(cd "$origin" && git_ tag -d v0.0.8 > /dev/null)
run no-tag REF=v0.1.0 CURRENT_TAG=v0.1.0
expect no-tag reuse=false
expect no-tag "reason=no earlier release tag"

change 'echo "repo1-path=/x" >> deploy/pgbackrest/pgbackrest.conf' four
run conf-changed CURRENT_TAG=v0.3.0
expect conf-changed reuse=false
expect conf-changed "reason=changed since v0.2.0: deploy/pgbackrest/pgbackrest.conf"

# A pre-release comes before its release: v0.3.0-rc1 (on the Dockerfile change of v0.2.0) is below v0.3.0 and is not
# what v0.3.1 or a dry run compares with once v0.3.0 exists.
(cd "$origin" && git_ tag v0.3.0-rc1 v0.2.0 && git_ tag v0.3.0)
run after-rc CURRENT_TAG=v0.3.1
expect after-rc reuse=true
expect after-rc from=v0.3.0
run rc-below REF=v0.3.0 CURRENT_TAG=v0.3.0
expect rc-below reuse=false
expect rc-below "reason=changed since v0.3.0-rc1: deploy/pgbackrest/pgbackrest.conf"
change 'echo "RUN false" >> images/postgres/Dockerfile' five
run dockerfile-changed
expect dockerfile-changed reuse=false
expect dockerfile-changed "reason=changed since v0.3.0: images/postgres/Dockerfile"

[ "$failures" = 0 ] || { echo "$failures failed"; exit 1; }
echo "all passed"
