#!/usr/bin/env bash
# Whether a release builds kalla/postgres or reuses the previous release's image (Decisions "Postgres hosting";
# repo-and-deployment §5.2, §7.3; #1469). The image's labels carry the version and the commit, so a rebuild gives a new
# digest and updating the stack restarts the database. When nothing the image is built from changed since the previous
# release's tag, the release names that release's image instead, and kalla-postgres keeps running through the update.
#
# What the image is built from: images/postgres/ (its Dockerfile and .dockerignore) and deploy/pgbackrest/pgbackrest.conf,
# the only file it copies. init.sql and the configuration are mounted, not built in.
#
#   scripts/ci/release-postgres.sh
#
# Environment:
#   CURRENT_TAG     the tag being released (vX.Y.Z[-pre]); empty for a dry run, which compares with the newest tag
#   FORCE_REBUILD   true: build whatever changed (the dry run's rebuild_postgres input)
#   GH_TOKEN, GITHUB_REPOSITORY   for the previous release's compose.portainer.yaml (scripts/ci/release-asset.sh)
#   RELEASE_ASSET   the command that downloads a release asset [scripts/ci/release-asset.sh] (a stand-in in the tests)
#   IMAGE_INSPECT   the command that checks an image reference exists [docker buildx imagetools inspect]
#
# Writes to $GITHUB_OUTPUT (stdout without it):
#   reuse=true|false
#   image=<the previous release's KALLA_POSTGRES_IMAGE>   (reuse only)
#   from=vX.Y.Z                                           (reuse only: the release whose image it is)
#   reason=<one line for the log and the release notes>
# Any doubt (no earlier tag, a missing asset or reference, an image the registry no longer has) builds: a build is
# always correct, a reuse only saves the restart.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"
inputs=(images/postgres deploy/pgbackrest/pgbackrest.conf)
release_asset="${RELEASE_ASSET:-bash $root/scripts/ci/release-asset.sh}"
image_inspect="${IMAGE_INSPECT:-docker buildx imagetools inspect}"
out="${GITHUB_OUTPUT:-/dev/stdout}"

build() { printf 'reuse=false\nreason=%s\n' "$1" >> "$out"; echo "kalla/postgres is built: $1" >&2; exit 0; }

[ "${FORCE_REBUILD:-false}" != true ] || build "a rebuild was asked for"

# The newest v* tag below the one being released (all of them in a dry run), in version order. sort -V puts v1.0.0-rc1
# after v1.0.0; with its first "-" as "~" it comes before, as in SemVer.
current="${CURRENT_TAG:-}"
tags="$(git ls-remote --tags --refs origin 'v*' | sed 's|.*refs/tags/||' | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$' || true)"
semver_sort() { grep . | sed 's/-/~/' | sort -uV | sed 's/~/-/'; }
if [ -n "$current" ]; then
  previous="$( { echo "$tags"; echo "$current"; } | semver_sort | grep -xF -B1 -- "$current" | grep -vxF -- "$current" || true)"
else
  previous="$(echo "$tags" | semver_sort | tail -1 || true)"
fi
[ -n "$previous" ] || build "no earlier release tag"

git fetch -q --no-tags --depth=1 origin "refs/tags/$previous" || build "$previous could not be fetched"
base="$(git rev-parse "FETCH_HEAD^{commit}")"
if ! git diff --quiet "$base" HEAD -- "${inputs[@]}"; then
  build "changed since $previous: $(git diff --name-only "$base" HEAD -- "${inputs[@]}" | paste -sd, -)"
fi

# The previous release's image, as its Portainer stack asset pins it (by digest).
stack="$(mktemp)"; trap 'rm -f "$stack"' EXIT
$release_asset "$previous" compose.portainer.yaml "$stack" || build "$previous has no compose.portainer.yaml asset"
image="$( { grep -oE 'KALLA_POSTGRES_IMAGE:-[^}]+' "$stack" || true; } | sed -n '1s/^KALLA_POSTGRES_IMAGE:-//p')"
[[ "$image" =~ ^[a-z0-9][a-z0-9.:-]*(/[a-z0-9._-]+)+:[A-Za-z0-9._-]+@sha256:[0-9a-f]{64}$ ]] ||
  build "$previous's stack names no kalla/postgres image pinned by digest ('$image')"
$image_inspect "$image" > /dev/null 2>&1 || build "$image is not in its registry"

printf 'reuse=true\nimage=%s\nfrom=%s\nreason=%s\n' "$image" "$previous" "unchanged since $previous" >> "$out"
echo "kalla/postgres is reused: $image, unchanged since $previous" >&2
