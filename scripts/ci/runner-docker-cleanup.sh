#!/usr/bin/env bash
# Removes what CI jobs left behind on the runner host's Docker daemon (#1140). Both runners share one daemon, and a
# cancelled or hard-killed job skips its scripts' `trap ... down -v`; a Testcontainers fixture whose process dies leaves
# its network. Docker's default address pools hold about 31 networks, and once they are used up a new network fails with
# "all predefined address pools have been fully subnetted" (docs/develop/ci-runner.md).
#
#   scripts/ci/runner-docker-cleanup.sh                 the host's timer: only what is old (below)
#   scripts/ci/runner-docker-cleanup.sh --networks      a job's start: unused networks older than 2 hours
#   scripts/ci/runner-docker-cleanup.sh --down P...     a job's end: `down -v` of these Compose projects, whatever their
#                                                       age; a project that doesn't exist is fine
#
# Without arguments (installed as /usr/local/sbin/runner-docker-cleanup.sh, on runner-docker-cleanup.timer):
#   - unused networks created more than RUNNER_CLEANUP_NETWORK_AGE ago (2h);
#   - stopped containers created more than RUNNER_CLEANUP_CONTAINER_AGE ago (6h);
#   - Testcontainers' containers (label org.testcontainers), running or not, created more than 6h ago;
#   - the test stacks' Compose projects (RUNNER_CLEANUP_PROJECTS, globs: kalla-* and fors-*, which covers kalla-smoke,
#     kalla-portainer-boot, kalla-portainer-upgrade, kalla-odd, kalla-rolling-e2e, kalla-init-test and
#     kalla-bootstrap-<pid>) whose newest container, volume or network is more than 6h old: `down -v`, running or not.
# The ages keep it away from a job running on the other runner: no CI job here takes an hour, and a network that job has
# just created but not yet attached to is younger than 2 hours. The runner host runs no deployment of its own, so every
# kalla-* or fors-* project on it is a test's.
set -euo pipefail

network_age="${RUNNER_CLEANUP_NETWORK_AGE:-2h}"
container_age="${RUNNER_CLEANUP_CONTAINER_AGE:-6h}"
project_age_hours="${RUNNER_CLEANUP_PROJECT_AGE_HOURS:-6}"
read -r -a patterns <<< "${RUNNER_CLEANUP_PROJECTS:-kalla-* fors-*}"

# Compose looks for a compose file in the working directory and its parents; an empty one keeps `down` on the labels.
empty="$(mktemp -d)"; trap 'rmdir "$empty" 2>/dev/null || true' EXIT

# down PROJECT: the project's containers, networks and volumes, found by Compose's labels.
down() {
  local p="$1"
  (cd "$empty" && docker compose -p "$p" down -v --remove-orphans --timeout 10) >/dev/null 2>&1 || true
  # Whatever Compose left without its file (volumes it can't name from the labels alone, a container in "created"), and
  # a test's own containers on the project's networks (portainer-boot.sh's placeholder, compose-rolling-e2e.sh's edge).
  docker ps -aq --filter "label=com.docker.compose.project=$p" | xargs -r docker rm -f >/dev/null 2>&1 || true
  docker network ls -q --filter "label=com.docker.compose.project=$p" \
    | xargs -r docker network inspect -f '{{range .Containers}}{{.Name}} {{end}}' | xargs -r docker rm -f >/dev/null 2>&1 || true
  docker network ls -q --filter "label=com.docker.compose.project=$p" | xargs -r docker network rm >/dev/null 2>&1 || true
  docker volume ls -q --filter "label=com.docker.compose.project=$p" | xargs -r docker volume rm -f >/dev/null 2>&1 || true
}

prune_networks() {
  docker network prune -f --filter "until=$network_age"
}

case "${1:-}" in
  --networks)
    prune_networks
    exit 0;;
  --down)
    shift
    for p in "$@"; do
      if [ -n "$(docker ps -aq --filter "label=com.docker.compose.project=$p")$(docker volume ls -q --filter "label=com.docker.compose.project=$p")$(docker network ls -q --filter "label=com.docker.compose.project=$p")" ]; then
        echo "down -v: $p"; down "$p"
      fi
    done
    exit 0;;
  "") ;;
  *) echo "usage: $0 [--networks | --down PROJECT...]" >&2; exit 2;;
esac

now="$(date +%s)"
limit=$((project_age_hours * 3600))

# Compose projects of the test stacks, old enough.
projects="$(
  { docker ps -a --format '{{.Label "com.docker.compose.project"}}'
    docker volume ls --format '{{.Label "com.docker.compose.project"}}'
    docker network ls --format '{{.Label "com.docker.compose.project"}}'; } | sort -u
)"
for p in $projects; do
  match=0
  for pattern in "${patterns[@]}"; do
    # shellcheck disable=SC2053 # a glob on purpose
    if [[ "$p" == $pattern ]]; then match=1; break; fi
  done
  [ "$match" = 1 ] || continue
  newest=0
  while read -r created; do
    [ -n "$created" ] || continue
    t="$(date -d "$created" +%s 2>/dev/null)" || continue
    if [ "$t" -gt "$newest" ]; then newest="$t"; fi
  done < <(
    docker ps -aq --filter "label=com.docker.compose.project=$p" | xargs -r docker inspect -f '{{.Created}}'
    docker volume ls -q --filter "label=com.docker.compose.project=$p" | xargs -r docker volume inspect -f '{{.CreatedAt}}'
    docker network ls -q --filter "label=com.docker.compose.project=$p" | xargs -r docker network inspect -f '{{.Created}}'
  )
  if [ "$newest" -gt 0 ] && [ $((now - newest)) -gt "$limit" ]; then
    echo "down -v: $p (newest part $(( (now - newest) / 3600 )) h old)"; down "$p"
  fi
done

# Testcontainers' containers of a test process that died; Ryuk normally removes them.
while read -r id created; do
  [ -n "$id" ] || continue
  t="$(date -d "$created" +%s 2>/dev/null)" || continue
  if [ $((now - t)) -gt "$limit" ]; then echo "rm -f: Testcontainers container $id"; docker rm -f "$id" >/dev/null 2>&1 || true; fi
done < <(docker ps -aq --filter label=org.testcontainers | xargs -r docker inspect -f '{{.Id}} {{.Created}}')

docker container prune -f --filter "until=$container_age"
prune_networks
echo "$(docker network ls -q | wc -l) networks left"
