#!/usr/bin/env bash
# Runs the backend test projects of a built tree (dotnet build Kalla.slnx -c <configuration>), every project as a
# process of its own and all of them at once (unless --jobs), as `dotnet test --solution` does, with one difference:
# Kalla.AdminApi.Tests runs as five processes (shards).
#
# Why: that project set the backend job's time (5 min 56 s of 7 min 40 s, 2026-11-15). Its test collections wait for one
# another inside one process: the same tests took 234-259 s in one process with four or with eight database collections,
# and 148 s as two processes side by side (measured locally; a larger thread pool, Postgres without fsync and the server
# garbage collector changed nothing). What they wait for is not found yet; processes don't share it.
#
# The shards: the classes of the database collections admin-db-N (tests/Kalla.AdminApi.Tests, AdminDatabaseGroupN) go
# to shard (N-1) mod 4, read from the sources, so a new class or collection is placed without a change here; every
# other class runs in a fifth process that excludes those. Each class therefore runs in exactly one shard.
#
# Usage: scripts/ci/backend-tests.sh [configuration] [project ...] [--jobs N] [--class <name>]...
#          [--beside <project>]... [--logs <dir>]   (default Release; run from anywhere in the repository)
# With project names (tests/<name>, e.g. Kalla.Api.Tests), only those run (scripts/ci/verify-local.sh picks them from
# the project graph); without, every test project.
#   --jobs N          at most N test processes alive at a time (the five of Kalla.AdminApi.Tests count as five); the
#                     rest wait for a free place. Default: all at once.
#   --class <name>    only that test class (xUnit's -class: a full name, or '*' at its start or end), repeatable; needs
#                     project names (the ones that hold the classes), and each named project runs with every --class.
#                     Kalla.AdminApi.Tests then runs as one process, not as its shards: xUnit ORs filters of one kind,
#                     so a -class beside a shard's own -class list would run the whole shard. A process that runs no
#                     test is still a failure: a filter that matches nothing is a mistake.
#   --beside <project> that project runs as load beside the others, repeatable: unfiltered, as one process (the admin
#                     project unsharded), named <project>.beside. Its result is printed apart and left out of the exit
#                     code. The load runs in lanes started first, one project at a time each: a lane per project
#                     without --jobs, at most N-1 with --jobs N (so --jobs 1 is refused), and a lane starts no new
#                     project once the selected processes have ended.
#   --logs <dir>      the directory for the processes' output (default: a new one under $RUNNER_TEMP or the temporary
#                     directory).
# Tests with the traits Category=Flaky and Category=EvaluationSmoke are left out, as in verify.yml before this script.
# Each process's output goes to a file under $RUNNER_TEMP (or a new temporary directory) and is printed when it ends
# badly; the summary line of every process and the sum are always printed. Exit code 1 when any process failed, 2 on a
# usage error.
set -euo pipefail
# bash's `time` and awk below use the locale's decimal separator; under sv_SE.UTF-8 `12,3` reads as 12 (#1108).
unset LC_ALL; export LC_NUMERIC=C   # LC_ALL would override it

usage() { echo "error: $1 (--jobs N, --class <name>, --beside <project>, --logs <dir>; see the script's head)" >&2; exit 2; }
configuration=""; only=(); classes=(); beside=(); max_jobs=0; logs=""   # only empty: every project; 0: all at once
# value <option> <value>: a value is there and isn't the next option (`--class --plan`).
value() { [ -n "$2" ] && [[ "$2" != --* ]] || usage "$1 needs a value"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --jobs) [[ "${2:-}" =~ ^[1-9][0-9]*$ ]] || usage "--jobs needs a number of 1 or more"; max_jobs="$2"; shift 2 ;;
    --class) value "$1" "${2:-}"; classes+=("$2"); shift 2 ;;
    --beside) value "$1" "${2:-}"; [[ " ${beside[*]} " == *" $2 "* ]] || beside+=("$2"); shift 2 ;;  # once each: one log name
    --logs) value "$1" "${2:-}"; logs="$2"; shift 2 ;;
    -*) usage "unknown option $1" ;;
    *) if [ -z "$configuration" ]; then configuration="$1"; else only+=("$1"); fi; shift ;;
  esac
done
configuration="${configuration:-Release}"
[ "${#classes[@]}" -eq 0 ] || [ "${#only[@]}" -gt 0 ] || usage "--class needs the project names that hold the classes"
# The load runs beside the selected processes, so it never takes every place.
[ "${#beside[@]}" -eq 0 ] || [ "$max_jobs" -ne 1 ] || usage "--jobs 1 leaves no place beside the load: --jobs 2 or more with --beside"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"
if [ -n "$logs" ]; then mkdir -p "$logs"; else logs="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/backend-tests.XXXXXX")"; fi
shards=4
admin=Kalla.AdminApi.Tests
skip=(-trait- "Category=Flaky" -trait- "Category=EvaluationSmoke")

exe() { echo "tests/$1/bin/$configuration/net10.0/$1"; }
# Whether the run includes a project: every one without a list, else only the ones named.
wanted() { [ "${#only[@]}" -eq 0 ] && return 0; local p; for p in "${only[@]}"; do [ "$p" = "$1" ] && return 0; done; return 1; }
for p in "${only[@]}" "${beside[@]}"; do
  case "$p" in Kalla.TestKit|Kalla.Benchmarks) echo "error: $p is not a test project to run" >&2; exit 1 ;; esac
  [ -d "tests/$p" ] || { echo "error: no test project tests/$p" >&2; exit 1; }
  [ -x "$(exe "$p")" ] || { echo "error: $(exe "$p") is not built (dotnet build Kalla.slnx -c $configuration)" >&2; exit 1; }
done
filter=(); for c in "${classes[@]}"; do filter+=(-class "$c"); done

names=(); pids=()
# Stopped (INT, TERM): every process started here goes too, the test executables and not only their subshells, so no
# test process and its containers outlive the run or write into a directory a later run reuses.
# end <pid ...>: TERM, and KILL for what is still there after 10 s (a test executable may finish its running tests first).
end() {
  local i pid alive
  kill -TERM "$@" 2>/dev/null || true
  for ((i = 0; i < 20; i++)); do
    alive=(); for pid in "$@"; do kill -0 "$pid" 2>/dev/null && alive+=("$pid"); done
    [ "${#alive[@]}" -gt 0 ] || return 0
    sleep 0.5
  done
  kill -KILL "${alive[@]}" 2>/dev/null || true
}
tree() { local child; for child in $(pgrep -P "$1"); do tree "$child"; done; echo "$1"; }
stop() {
  # A second INT or TERM doesn't cut the cleanup short (the KILL after 10 s still runs).
  trap '' INT TERM
  # Only children not yet reaped (`jobs -p`): a pid collected earlier may belong to another process by now.
  local all=() pid
  for pid in $(jobs -p); do mapfile -t -O "${#all[@]}" all < <(tree "$pid"); done
  [ "${#all[@]}" -eq 0 ] || end "${all[@]}"
  echo "stopped: ended ${#all[@]} processes; logs in $logs" >&2
  exit 130
}
trap stop INT TERM
# run <name> <executable> [arguments]: the process, in the foreground.
run() {
  local name="$1"; shift
  # bash's own `time` (no /usr/bin/time on the runner): wall, user and system seconds of the process, into a file of its own
  # (#1084 P3: how much of the test phase is CPU, per process). The exit status goes to a file too: with --jobs,
  # `wait -n` may have collected the process before the loop below asks for it.
  local TIMEFORMAT='%R %U %S' status=0
  { time "$@" > "$logs/$name.log" 2>&1; } 2> "$logs/$name.time" || status=$?
  echo "$status" > "$logs/$name.status"
}
start() { # start <name> <executable> [arguments]
  # --jobs: wait until fewer than N started processes are still running. Each ends only after its test process.
  if [ "$max_jobs" -gt 0 ]; then
    while [ "$(jobs -pr | wc -l)" -ge "$max_jobs" ]; do wait -n || true; done
  fi
  run "$@" &
  names+=("$1"); pids+=("$!")
}

# The host's CPU over the test phase, from /proc/stat: busy and total jiffies across all CPUs. Testcontainers' Postgres
# runs in Docker, outside the processes' own times, so only this says whether the host was saturated.
cpu() { awk '/^cpu / { idle = $5 + $6; total = 0; for (i = 2; i <= NF; i++) total += $i; print total - idle, total }' /proc/stat; }
read -r busy0 total0 < <(cpu)
phase_start=$SECONDS

# The load: --beside projects in lanes, each lane one process at a time, one after another. Without --jobs a lane per
# project (all at once); with --jobs N at most N-1 lanes, so the selected processes always keep a place and run while
# the load does. A lane starts no new project once the selected processes have ended ($logs/.selected-ended).
lanes=${#beside[@]}; [ "$max_jobs" -gt 0 ] && [ "$lanes" -gt $((max_jobs - 1)) ] && lanes=$((max_jobs - 1))
rm -f "$logs/.selected-ended"
for ((lane = 0; lane < lanes; lane++)); do
  mine=(); for ((b = lane; b < ${#beside[@]}; b += lanes)); do mine+=("${beside[$b]}"); done
  ( for project in "${mine[@]}"; do
      [ -e "$logs/.selected-ended" ] && break
      run "$project.beside" "$(exe "$project")" "${skip[@]}"
    done ) &
  for project in "${mine[@]}"; do names+=("$project.beside"); pids+=("$!"); done
done

# Every test project but the shared kit (a library) and the benchmarks (a console app run by hand).
for dir in tests/Kalla.*/; do
  project="$(basename "$dir")"
  case "$project" in Kalla.TestKit|Kalla.Benchmarks|"$admin") continue ;; esac
  wanted "$project" || continue
  [ -x "$(exe "$project")" ] || { echo "error: $(exe "$project") is not built (dotnet build Kalla.slnx -c $configuration)" >&2; exit 1; }
  start "$project" "$(exe "$project")" "${skip[@]}" "${filter[@]}"
done

if wanted "$admin" && [ "${#classes[@]}" -gt 0 ]; then
  start "$admin" "$(exe "$admin")" "${skip[@]}" "${filter[@]}"
elif wanted "$admin"; then
[ -x "$(exe "$admin")" ] || { echo "error: $(exe "$admin") is not built" >&2; exit 1; }
# "<N> <class>" for every class in a database collection: the attribute, other attributes and comments, then the class.
grouped="$(python3 -I - "tests/$admin" <<'EOF'
import pathlib, re, sys
pattern = re.compile(r'\[Collection\(AdminDatabaseGroup(\d+)\.Name\)\]\s*(?:(?:\[[^\n]*\]|//[^\n]*)\s*)*public\s+(?:sealed\s+|abstract\s+|partial\s+)*class\s+(\w+)')
for path in sorted(pathlib.Path(sys.argv[1]).rglob('*.cs')):
    if {'bin', 'obj'} & set(path.parts):
        continue
    text = path.read_text(encoding='utf-8')
    found = pattern.findall(text)
    if len(found) != text.count('[Collection(AdminDatabaseGroup'):
        sys.exit(f'{path}: a [Collection(AdminDatabaseGroupN.Name)] attribute is not followed by its class')
    namespace = re.search(r'^namespace\s+([\w.]+)', text, re.M)
    for group, name in found:
        print(group, f'{namespace.group(1)}.{name}' if namespace else name)
EOF
)"
[ -n "$grouped" ] || { echo "error: no class of a database collection found in tests/$admin" >&2; exit 1; }
all_grouped=()
while read -r group class; do all_grouped+=(-class- "$class"); done <<< "$grouped"
for ((shard = 0; shard < shards; shard++)); do
  include=()
  while read -r group class; do
    if (( (group - 1) % shards == shard )); then include+=(-class "$class"); fi
  done <<< "$grouped"
  [ "${#include[@]}" -gt 0 ] || continue
  start "$admin.shard$((shard + 1))" "$(exe "$admin")" "${skip[@]}" "${include[@]}"
done
start "$admin.rest" "$(exe "$admin")" "${skip[@]}" "${all_grouped[@]}"
fi

# With a load: the selected processes first; then the lanes take no new project.
if [ "${#beside[@]}" -gt 0 ]; then
  for i in "${!pids[@]}"; do [[ "${names[$i]}" == *.beside ]] || wait "${pids[$i]}" 2>/dev/null || true; done
  : > "$logs/.selected-ended"
fi

failed=0; total=0; counted=0; beside_total=0; beside_failed=0; beside_skipped=0
for i in "${!pids[@]}"; do
  name="${names[$i]}"; status=1
  wait "${pids[$i]}" 2>/dev/null || true
  if [[ "$name" == *.beside ]] && [ ! -e "$logs/$name.log" ]; then
    beside_skipped=$((beside_skipped + 1)); echo "beside not run  $name (the selected processes had ended)"; continue
  fi
  if [ -s "$logs/$name.status" ]; then read -r status < "$logs/$name.status"; fi
  # No summary line (a process killed before it ended) is reported as a failure below, not an exit of this script that
  # would leave the other processes running (pipefail).
  summary="$(grep -a -E 'Total: [0-9]+, Errors: ' "$logs/$name.log" | tail -1 | sed -E 's/\x1b\[[0-9;]*m//g; s/^ *//' || true)"
  count="$(sed -nE 's/.*Total: ([0-9]+),.*/\1/p' <<< "$summary")"
  # A filter that matches nothing: the runner prints "Total: 0" alone and exits 0.
  if [ -z "$summary" ] && grep -a -q -E 'Total: 0$' "$logs/$name.log"; then summary="ran no test (Total: 0)"; fi
  ok=true; { [ "$status" -ne 0 ] || [ -z "$summary" ] || [ "${count:-0}" -eq 0 ]; } && ok=false
  if [[ "$name" == *.beside ]]; then
    # Load, not a result: printed apart, with its failed tests rather than the whole log, and out of the exit code.
    beside_total=$((beside_total + ${count:-0}))
    if [ "$ok" = true ]; then echo "beside passed  $name: $summary"; else
      beside_failed=$((beside_failed + 1))
      echo "beside FAILED  $name (exit $status, not in the exit code): ${summary:-no summary line}; log $logs/$name.log"
      grep -a -F '[FAIL]' "$logs/$name.log" | sed -E 's/\x1b\[[0-9;]*m//g; s/^ */  /' || true
    fi
  else
    counted=$((counted + 1)); total=$((total + ${count:-0}))
    if [ "$ok" = true ]; then echo "passed  $name: $summary"; else
      failed=1
      echo "::group::FAILED $name (exit $status)"; cat "$logs/$name.log"; echo "::endgroup::"
      echo "FAILED  $name (exit $status): ${summary:-no summary line}"
    fi
  fi
  # The test first: `read … < missing 2>/dev/null` prints the redirection's error anyway, as the redirections apply in order.
  if [ -s "$logs/$name.time" ] && read -r real user sys < "$logs/$name.time"; then
    awk -v n="$name" -v r="$real" -v u="$user" -v s="$sys" 'BEGIN { printf "  %-26s wall %6.1f s, cpu %6.1f s (%.1f cores)\n", n, r, u + s, (r > 0 ? (u + s) / r : 0) }' || true
  fi
done
read -r busy1 total1 < <(cpu)
awk -v b=$((busy1 - busy0)) -v t=$((total1 - total0)) -v w=$((SECONDS - phase_start)) -v c="$(nproc)" \
  'BEGIN { printf "host cpu over the test phase: %.0f %% busy on %d CPUs for %d s\n", (t > 0 ? 100 * b / t : 0), c, w }' || true
[ "${#beside[@]}" -eq 0 ] || echo "beside: $beside_total tests in $((${#beside[@]} - beside_skipped)) processes, $beside_failed failed (not in the exit code)"
echo "total: $total tests in $counted processes; logs in $logs"
exit "$failed"
