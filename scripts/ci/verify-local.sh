#!/usr/bin/env bash
# The checks a change needs, run locally, and one line for the pull request body (plans/proposals/big-item-prs.md C6;
# AGENTS.md, "Tests"). A part of a big item gets no CI but the guard job, so this is its verification; any other branch
# uses it before a push.
#
# What it runs, from the paths changed since the base (committed, staged, unstaged and untracked):
# - verify.yml's own filter step decides which jobs the change needs: the step is read from the workflow and run with
#   the changed paths, so the two never disagree.
# - The guard job's script checks, always (ownership when the branch has a kind, the doc references, the change notes,
#   the plan entries, the sorted registries, the handbook).
# - backend: `dotnet build Kalla.slnx -c Release` and scripts/ci/backend-tests.sh for the test projects the change
#   reaches in the project graph (each changed src/<Project>/ to the tests/ projects whose <ProjectReference> closure
#   holds it, and a changed tests/<Project>/ itself). Every project when the change touches what the graph doesn't
#   show: Directory.Packages.props, Directory.Build.*, global.json, contracts/, tests/fixtures/, deploy/postgres/,
#   Kalla.TestKit, or any other path the backend job reads. The evaluation smoke when verify.yml would run it.
# - admin-ui: `npm ci` when node_modules is missing or older than the lock, then lint, typecheck (vue-tsc -b --noEmit)
#   and Vitest.
# - grading: the grading script's unit tests.
# Left to CI, and named in the line: images, renderer, deploy-checks, the dependency audits, the admin UI's build and
# size budget. The browser tests never run here; the line says when the change needs them (AGENTS.md, "Tests").
#
# Usage: scripts/ci/verify-local.sh [--base <ref>] [--plan] [test selection and repeats, below]
#   --base  the branch the pull request targets (default origin/main; a part: origin/<primary branch>). The change is
#           everything since the merge base with it.
#   --plan  print what would run and the selection, run nothing.
# Test selection and repeats (with --projects, --all or --class an unchanged tree runs too):
#   --projects <name,...>  these test projects instead of the ones the change reaches; --all: every test project.
#   --class <name>         a test class, repeatable: its full name (Kalla.Worker.Tests.Preview.SiteProfileLearningTests)
#                          or an xUnit wildcard ('*.SiteProfileLearningTests'; '*' at the start or end only). Its
#                          project is the tests/*/ source that declares the class; a name no project or two projects
#                          declare is refused. Only those projects run, with the filter.
#   --repeat N             build and run the other checks once, then the selected tests N times.
#   --beside <name,...>    whole test projects run as load beside every run (unfiltered, within --jobs); their failures
#                          are printed apart and leave the exit code alone. --beside-all: every test project. With
#                          --jobs N the load takes at most N-1 places (--jobs 1 is refused), one project after another,
#                          so the selected tests always run while it does; none starts once they have ended.
#   --jobs N               at most N test processes at a time (scripts/ci/backend-tests.sh --jobs).
#   --out <dir>            every repeat's logs in <dir>/repeat-<k>/. A later call with the same --out adds its repeats
#                          after the last finished one there, so a long run can go in batches; the summary covers every
#                          finished repeat in the directory.
# With --repeat or --out, a line per test that failed at least once (<full name>  <failures>/<repeats>, from the
# runner's "<name> [FAIL]" lines), the load's failures apart, then one summary line: repeats, --jobs, tests per repeat,
# tests that failed at least once, wall time.
# Exit code: 0 when every step that ran passed, 1 when one failed (with repeats: any repeat of the selected tests), 2 on
# a usage or setup error.
set -uo pipefail
unset LC_ALL; export LC_NUMERIC=C

base=origin/main; plan=false
projects=""; all=false; classes=(); repeat=""; beside=""; beside_all=false; jobs=""; out=""
usage() { echo "error: $1 (--help for the options)" >&2; exit 2; }
number() { [[ "$2" =~ ^[1-9][0-9]*$ ]] || usage "$1 needs a number of 1 or more"; }
# value <option> <value>: a value is there and isn't the next option (`--class --plan`).
value() { [ -n "$2" ] && [[ "$2" != --* ]] || usage "$1 needs a value"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --base) [ $# -ge 2 ] || { echo "error: --base needs a ref" >&2; exit 2; }; base="$2"; shift 2 ;;
    --plan) plan=true; shift ;;
    --projects) value "$1" "${2:-}"; projects="${projects:+$projects,}$2"; shift 2 ;;
    --all) all=true; shift ;;
    --class) value "$1" "${2:-}"; classes+=("$2"); shift 2 ;;
    --repeat) number "$1" "${2:-}"; repeat="$2"; shift 2 ;;
    --beside) value "$1" "${2:-}"; beside="${beside:+$beside,}$2"; shift 2 ;;
    --beside-all) beside_all=true; shift ;;
    --jobs) number "$1" "${2:-}"; jobs="$2"; shift 2 ;;
    --out) value "$1" "${2:-}"; out="$(realpath -m "$2")"; shift 2 ;;
    -h|--help) sed -n '2,/^set -uo/p' "$0" | sed '$d; s/^# \{0,1\}//'; exit 0 ;;
    *) echo "error: unknown argument $1 (--base <ref>, --plan, --projects, --all, --class, --repeat, --beside, --beside-all, --jobs, --out)" >&2; exit 2 ;;
  esac
done
{ [ -n "$projects" ] && [ "$all" = true ]; } && usage "--projects and --all exclude each other"
{ [ "${#classes[@]}" -gt 0 ] && { [ -n "$projects" ] || [ "$all" = true ]; }; } && usage "--class picks its projects itself: no --projects or --all with it"
{ [ -n "$beside" ] && [ "$beside_all" = true ]; } && usage "--beside and --beside-all exclude each other"
{ { [ -n "$beside" ] || [ "$beside_all" = true ]; } && [ "$jobs" = 1 ]; } && usage "--jobs 1 leaves no place beside the load: --jobs 2 or more with --beside"
# An explicit selection runs on an unchanged tree too.
explicit=false; { [ -n "$projects" ] || [ "$all" = true ] || [ "${#classes[@]}" -gt 0 ]; } && explicit=true
# Options that only shape the test run: without a selection they need tests the change reaches.
test_opts=false; { [ -n "$repeat" ] || [ -n "$out" ] || [ -n "$beside" ] || [ "$beside_all" = true ] || [ -n "$jobs" ]; } && test_opts=true
nothing_selected() { usage "--repeat, --beside, --jobs and --out need tests to run: no test project reaches the change (name --class, --projects or --all)"; }

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root" || exit 2
mergebase="$(git merge-base "$base" HEAD 2>/dev/null)" || { echo "error: no merge base with $base (git fetch?)" >&2; exit 2; }
# --no-renames as the guard job's ownership step: a moved file counts at its old path too. Unquoted non-ASCII paths, so
# the patterns below see them as they are.
changed="$( { git -c core.quotePath=false diff --name-only --no-renames "$mergebase"
              git -c core.quotePath=false ls-files --others --exclude-standard; } | sort -u)"
[ -n "$changed" ] || [ "$explicit" = true ] || [ "$test_opts" = false ] || nothing_selected
[ -n "$changed" ] || [ "$explicit" = true ] || { echo "Nothing changed since $base ($(git rev-parse --short "$mergebase"))."; exit 0; }
logs="$(mktemp -d "${TMPDIR:-/tmp}/verify-local.XXXXXX")"

# The test projects that can run: every tests/<P>/<P>.csproj but the shared kit and the benchmarks.
test_projects="$(for f in tests/*/*.csproj; do p="$(basename "$f" .csproj)"; [ "$f" = "tests/$p/$p.csproj" ] && echo "$p"; done | grep -vxE 'Kalla\.TestKit|Kalla\.Benchmarks')"
# names <option> <name,...>: the names, one a line, each a test project, or a usage error.
names() {
  local p
  tr ',' '\n' <<< "$2" | sed '/^$/d' | while read -r p; do
    grep -qxF "$p" <<< "$test_projects" || { echo "error: $1: no test project $p" >&2; exit 2; }
    echo "$p"
  done
}
explicit_list=(); explicit_line=""
if [ -n "$projects" ]; then
  picked_names="$(names --projects "$projects")" || exit 2
  mapfile -t explicit_list <<< "$picked_names"; explicit_line="${explicit_list[*]}"
elif [ "$all" = true ]; then
  explicit_line="every project"
elif [ "${#classes[@]}" -gt 0 ]; then
  # The project of each class: the tests/*/ source that declares it, by its namespace and class name.
  holders="$(python3 -I - "$test_projects" "${classes[@]}" <<'EOF'
import pathlib, re, sys
projects, names = sys.argv[1].split(), sys.argv[2:]
declared = {}  # full class name -> projects
code = re.compile(r'\$*"""[\s\S]*?"""|(?:\$@|@\$|@)"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\\n])*"|'
                  r"'(?:\\.|[^'\\\n])+'|//[^\n]*|/\*[\s\S]*?\*/")
for project in projects:
    for path in pathlib.Path('tests', project).rglob('*.cs'):
        if {'bin', 'obj'} & set(path.parts):
            continue
        text = path.read_text(encoding='utf-8-sig')  # -sig: a byte order mark before line 1
        # Strings, characters and comments blanked (same length, newlines kept), so their braces and words don't count.
        text = code.sub(lambda m: re.sub(r'[^\n]', ' ', m.group(0)), text)
        # Top-level classes only (a nested one runs under its outer class, Outer+Inner), each under the last namespace
        # declared before it: depth 0 under a file-scoped namespace or none, 1 inside a block-scoped one.
        for m in re.finditer(r'^\s*(?:(?:public|internal|sealed|abstract|static|partial|file)\s+)*class\s+(\w+)', text, re.M):
            before = text[:m.start()]
            namespaces = re.findall(r'^\s*namespace\s+([\w.]+)\s*(;|\{|$)', before, re.M)
            namespace, kind = namespaces[-1] if namespaces else (None, ';')
            if before.count('{') - before.count('}') != (0 if kind == ';' else 1):
                continue
            declared.setdefault(f'{namespace}.{m.group(1)}' if namespace else m.group(1), set()).add(project)
def matches(pattern, full):
    # xUnit's -class: '*' at the start, the end or both; a nested class (Outer+Inner) is found by its outer class.
    full_pattern = pattern.split('+')[0]
    core = full_pattern.strip('*')
    if full_pattern.startswith('*') and full_pattern.endswith('*') and len(full_pattern) > 1:
        return core in full
    if full_pattern.startswith('*'):
        return full.endswith(core)
    if full_pattern.endswith('*'):
        return full.startswith(core)
    return full == full_pattern
failed = False
for pattern in names:
    holders = sorted({p for full, ps in declared.items() if matches(pattern, full) for p in ps})
    if len(holders) == 1:
        print(holders[0])
    else:
        failed = True
        print(f"error: --class {pattern}: " + ('no test project declares it' if not holders
              else f"declared in more than one project ({', '.join(holders)}); name it in full"), file=sys.stderr)
sys.exit(2 if failed else 0)
EOF
)" || exit 2
  mapfile -t explicit_list < <(sort -u <<< "$holders"); explicit_line="${explicit_list[*]} (class $(IFS=,; echo "${classes[*]}" | sed 's/,/, /g'))"
fi
beside_list=()
if [ "$beside_all" = true ]; then mapfile -t beside_list <<< "$test_projects"
elif [ -n "$beside" ]; then beside_names="$(names --beside "$beside")" || exit 2; mapfile -t beside_list <<< "$beside_names"; fi
# backend-tests.sh's options beyond the project names; none without the options above, as before them.
test_args=()
[ -n "$jobs" ] && test_args+=(--jobs "$jobs")
for c in "${classes[@]}"; do test_args+=(--class "$c"); done
for p in "${beside_list[@]}"; do test_args+=(--beside "$p"); done
repeats=false; { [ -n "$repeat" ] || [ -n "$out" ]; } && repeats=true

# verify.yml's filter step as it is on this branch: the lines of its `run: |` block, without their indentation.
filter_script="$logs/filter.sh"
awk '
  /^      - id: filter$/ { found = 1; next }
  found && !inrun && /^        run: \|$/ { inrun = 1; next }
  inrun { if ($0 != "" && $0 !~ /^          /) exit; print substr($0, 11) }
' .github/workflows/verify.yml > "$filter_script"
grep -q 'code=' "$filter_script" || { echo "error: verify.yml's filter step not found" >&2; exit 2; }

# filter <paths>: runs the step for those paths as a pull request to main that is not a draft, and prints its outputs.
# The step lists the change with `git diff --name-only <range>`; that one command answers with the given paths.
filter() {
  local out="$logs/filter.out"; : > "$out"
  FILTER_PATHS="$1" EVENT=pull_request BASE_REF=main DRAFT=false BEFORE="$mergebase" REF_TYPE=branch DISPATCH_BASE= \
    GITHUB_OUTPUT="$out" bash -c '
      git() { if [ "$1" = diff ] && [ "$2" = --name-only ]; then printf "%s\n" "$FILTER_PATHS"; else command git "$@"; fi; }
      export -f git
      bash -e "$0"' "$filter_script" > /dev/null || { echo "error: verify.yml's filter step failed" >&2; exit 2; }
  cat "$out"
}
if [ -n "$changed" ]; then outputs="$(filter "$changed")" || exit 2
else outputs="$(printf '%s=false\n' code adminui smoke grading images renderer deploy)"; fi
flag() { sed -n "s/^$1=//p" <<< "$outputs"; }
code="$(flag code)"; adminui="$(flag adminui)"; smoke="$(flag smoke)"; grading="$(flag grading)"
images="$(flag images)"; renderer="$(flag renderer)"; deploy="$(flag deploy)"

# The test projects the change reaches. Prints "all" or the names, one a line; "none" when none.
select_tests() {
  python3 -I - "$1" <<'EOF'
import os, re, sys
changed = [p for p in sys.argv[1].split('\n') if p]
root = os.getcwd()

def refs(csproj):
    text = open(csproj, encoding='utf-8').read()
    out = []
    for inc in re.findall(r'<ProjectReference\s+Include="([^"]+)"', text):
        path = os.path.normpath(os.path.join(os.path.dirname(csproj), inc.replace('\\', '/')))
        out.append(os.path.splitext(os.path.basename(path))[0])
    return out

def links(csproj):
    """Files a project takes from outside its own folder by an item other than a ProjectReference (a <Compile>, an
    <EmbeddedResource>, a <None> ... Include="../..."): each as a path from the repository root, wildcards kept."""
    text = open(csproj, encoding='utf-8').read()
    out = []
    for tag, inc in re.findall(r'<(\w+)\s+Include="([^"]+)"', text):
        if tag == 'ProjectReference' or '..' not in inc:
            continue
        path = os.path.normpath(os.path.join(os.path.dirname(csproj), inc.replace('\\', '/')))
        out.append(os.path.relpath(path, root))
    return out

projects = {}  # name -> csproj path, src/ and tests/
for top in ('src', 'tests'):
    for name in sorted(os.listdir(top)):
        csproj = os.path.join(top, name, name + '.csproj')
        if os.path.isfile(csproj):
            projects[name] = csproj
graph = {name: refs(path) for name, path in projects.items()}
linked = [(name, l) for name, path in projects.items() for l in links(path)]

def linked_by(path):
    """The projects that take this file through a link: an exact match, or below the link's folder up to its first
    wildcard (src/Kalla.MigrationService/Templates/*.json takes every file of that folder; a little more is fine)."""
    out = set()
    for name, l in linked:
        star = l.find('*')
        if path == l or (star >= 0 and path.startswith(l[:star].rsplit('/', 1)[0] + '/')):
            out.add(name)
    return out

def reach(name):
    """The test projects that test project or library `name`."""
    if name in tests:
        return {name}
    if name == 'Kalla.Benchmarks':
        return set()  # run by hand, never by the test runner
    return {t for t in tests if name in closure(t)}

def closure(name, seen=None):
    seen = set() if seen is None else seen
    for ref in graph.get(name, []):
        if ref not in seen:
            seen.add(ref); closure(ref, seen)
    return seen

tests = [n for n in projects if projects[n].startswith('tests/') and n not in ('Kalla.TestKit', 'Kalla.Benchmarks')]
# What the graph doesn't show: every project.
everything = re.compile(r'^(Directory\.Packages\.props|Directory\.Build\.[^/]+|global\.json|tests/Directory\.Build\.[^/]+'
                        r'|contracts/|tests/fixtures/|deploy/postgres/|tests/Kalla\.TestKit/)')
hit, unmapped = set(), []
for path in changed:
    if everything.match(path):
        print('all'); sys.exit()
    parts = path.split('/')
    owners = linked_by(path)
    if len(parts) > 2 and parts[0] in ('src', 'tests') and parts[1] in projects:
        owners.add(parts[1])
    elif not owners:
        unmapped.append(path)
    for name in owners:
        hit.update(reach(name))
print('\n'.join(sorted(hit)) if hit else 'none')
print('--unmapped--')
print('\n'.join(unmapped))
EOF
}

tests_line=""; tests_list=(); unreached=""
if [ "$explicit" = true ]; then
  tests_line="$explicit_line"; tests_list=("${explicit_list[@]}")
elif [ "$code" = true ]; then
  selection="$(select_tests "$changed")" || exit 2
  if [ "$selection" = all ]; then
    tests_line="every project"
  else
    picked="$(sed '/^--unmapped--$/,$d' <<< "$selection")"
    unmapped="$(sed '1,/^--unmapped--$/d' <<< "$selection")"
    # A path outside src/<Project>/ and tests/<Project>/ that the backend job reads (docs/openapi/, deploy/keycloak/,
    # the test runner, verify.yml, ...): the graph doesn't say which tests read it, so every project.
    unmapped_code=false
    if [ -n "$unmapped" ]; then unmapped_outputs="$(filter "$unmapped")" || exit 2; unmapped_code="$(sed -n 's/^code=//p' <<< "$unmapped_outputs")"; fi
    if [ "$unmapped_code" = true ]; then
      tests_line="every project"
    elif [ "$picked" = none ]; then
      tests_line="none (no test project reaches the change)"
    else
      mapfile -t tests_list <<< "$picked"
      tests_line="${tests_list[*]}"
    fi
  fi
fi
[ "$tests_line" = "every project" ] && tests_list=()
# The build and the backend tests run for a change the backend job reads, or for an explicit selection.
backend="$code"; [ "$explicit" = true ] && backend=true
if [ "$test_opts" = true ] && { [ "$backend" != true ] || { [ "$tests_line" != "every project" ] && [ "${#tests_list[@]}" -eq 0 ]; }; }; then
  nothing_selected
fi

# The browser tests are needed for a change to the admin UI, its API or tests/e2e (AGENTS.md, "Tests").
browser=no
grep -qE '^(src/admin-ui/|src/Kalla\.AdminApi/|contracts/admin/|tests/e2e/)' <<< "$changed" && browser=yes

branch="$(git rev-parse --abbrev-ref HEAD)"
echo "verify-local: $branch, $(grep -c . <<< "$changed") paths changed since $base ($(git rev-parse --short "$mergebase"))"
echo "  jobs: code=$code adminui=$adminui smoke=$smoke grading=$grading; CI only: images=$images renderer=$renderer deploy=$deploy"
[ "$backend" = true ] && echo "  backend test projects: $tests_line"
[ "${#beside_list[@]}" -gt 0 ] && echo "  beside them, as load: ${beside_list[*]}"
[ "$repeats" = true ] && echo "  repeats: ${repeat:-1}, --jobs ${jobs:-all}, logs in ${out:-a new directory}"
echo "  browser tests needed: $browser"
if [ "$plan" = true ]; then exit 0; fi

results=(); failed=0
# Stopped (INT, TERM): the running step goes too, with every process under it (the test executables of
# backend-tests.sh among them), so none outlives the run or writes into a repeat directory a later call reuses. Each
# step runs in the background and is waited for, as bash runs a trap only once its foreground command has ended.
child=""; exec 3>&2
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
tree() { local c; for c in $(pgrep -P "$1"); do tree "$c"; done; echo "$1"; }
stop() {
  trap - INT TERM
  if [ -n "$child" ]; then mapfile -t all < <(tree "$child"); end "${all[@]}"; fi
  echo "verify-local: stopped" >&3   # the script's own stderr, not the running step's log
  exit 130
}
trap stop INT TERM
# in_child <command ...>: runs it as a child the trap can end, and returns its exit status.
in_child() { "$@" & child=$!; local status=0; wait "$child" || status=$?; child=""; return "$status"; }

step() { # step <name> <command ...>: runs it with its output in a log, printed when it fails
  local name="$1" log="$logs/${1//[^A-Za-z0-9.-]/_}.log" status=0; shift
  echo "== $name"
  in_child "$@" > "$log" 2>&1 || status=$?
  if [ "$status" -eq 0 ]; then results+=("$name ok"); else
    failed=1; results+=("$name FAILED"); echo "---- $name failed (exit $status), log $log:"; tail -n 80 "$log"; echo "----"
  fi
}

# run_repeats: the selected tests --repeat times, each repeat into <out>/repeat-<k>/ after the last finished one there
# (a repeat is finished when its `status` file is written), then the summary of every finished repeat in <out>.
run_repeats() {
  local dir k last=0 n="${repeat:-1}" status t0 total
  out="${out:-$logs/repeats}"; mkdir -p "$out"
  for dir in "$out"/repeat-*/; do
    k="$(basename "$dir")"; k="${k#repeat-}"
    [[ "$k" =~ ^[0-9]+$ ]] && [ -f "$dir/status" ] && [ "$k" -gt "$last" ] && last="$k"
  done
  for ((k = last + 1; k <= last + n; k++)); do
    dir="$out/repeat-$k"; rm -rf "$dir"; mkdir -p "$dir"
    echo "== backend tests, repeat $k ($((k - last)) of $n in this call)"
    t0=$SECONDS; status=0
    in_child scripts/ci/backend-tests.sh Release --logs "$dir" "${test_args[@]}" "${tests_list[@]}" > "$dir/backend-tests.out" \
      2>&1 || status=$?
    echo "$((SECONDS - t0))" > "$dir/wall"; echo "${jobs:-all}" > "$dir/jobs"; echo "$status" > "$dir/status"
    total="$(sed -nE 's/^total: ([0-9]+) tests.*/\1/p' "$dir/backend-tests.out")"
    echo "  $([ "$status" -eq 0 ] && echo passed || echo "FAILED (exit $status)"), ${total:-no} tests, $((SECONDS - t0)) s"
    grep -E '^(FAILED|beside FAILED)' "$dir/backend-tests.out" | sed 's/^/  /'
  done
  echo "== summary of $out"
  status=0
  python3 -I - "$out" <<'EOF' || status=$?
import pathlib, re, sys
out = pathlib.Path(sys.argv[1])
ansi = re.compile(r'\x1b\[[0-9;]*m')
# xUnit v3's console line for a failed test: "    <full test name> [FAIL]" (a theory's name ends in its arguments).
fail = re.compile(r'^\s*(.+?)\s+\[FAIL\]\s*$')
repeats = sorted((d for d in out.glob('repeat-*') if d.name[7:].isdigit() and (d / 'status').is_file()),
                 key=lambda d: int(d.name[7:]))
failures, load, totals, jobs, wall, broken = {}, {}, set(), set(), 0, []
for d in repeats:
    status = int((d / 'status').read_text().strip() or 1)
    wall += int((d / 'wall').read_text().strip() or 0)
    jobs.add((d / 'jobs').read_text().strip())
    summary = (d / 'backend-tests.out').read_text(encoding='utf-8', errors='replace')
    total = re.search(r'^total: (\d+) tests', summary, re.M)
    totals.add(int(total.group(1)) if total else 0)
    failed, beside = set(), set()
    for log in d.glob('*.log'):
        names = {m.group(1) for line in log.read_text(encoding='utf-8', errors='replace').splitlines()
                 if (m := fail.match(ansi.sub('', line)))}
        (beside if log.name.endswith('.beside.log') else failed).update(names)
    for name in failed:
        failures[name] = failures.get(name, 0) + 1
    for name in beside:
        load[name] = load.get(name, 0) + 1
    if status != 0 and not failed:
        broken.append(f'{d.name}: exit {status} with no failed test (a process that ran no test or ended early; '
                      f'{d / "backend-tests.out"})')
n = len(repeats)
for name, count in sorted(failures.items(), key=lambda item: (-item[1], item[0])):
    print(f'{name}  {count}/{n}')
for line in broken:
    print(line)
if load:
    print('beside, as load (not in the exit code):')
    for name, count in sorted(load.items(), key=lambda item: (-item[1], item[0])):
        print(f'  {name}  {count}/{n}')
tests = '-'.join(str(t) for t in sorted({min(totals), max(totals)})) if totals else '0'
print(f'repeats: {n}, --jobs: {",".join(sorted(jobs)) or "all"}, tests per repeat: {tests}, '
      f'failed at least once: {len(failures)}, wall time: {wall // 60} min {wall % 60} s')
sys.exit(1 if failures or broken else 0)
EOF
  if [ "$status" -eq 0 ]; then results+=("backend tests ok (repeats in $out)"); else
    failed=1; results+=("backend tests FAILED (repeats in $out)"); fi
}

# The guard job's script checks.
case "$branch" in
  work/*|design/*|fix/*|release/*|dependabot/*|a/*|b/*|main-session/*)
    # The base's copies of the check and its list, as the guard job runs them: a branch that changes either is checked
    # by the rules it started from.
    mkdir -p "$logs/base/scripts" "$logs/base/.github"
    git show "$mergebase:scripts/check-ownership.py" > "$logs/base/scripts/check-ownership.py"
    git show "$mergebase:.github/stream-ownership.txt" > "$logs/base/.github/stream-ownership.txt"
    step ownership bash -c 'printf "%s\n" "$1" | python3 -I "$3/base/scripts/check-ownership.py" "$2"' _ "$changed" "$branch" "$logs" ;;
  *) results+=("ownership skipped (branch $branch has no kind)") ;;
esac
step ownership-self-test python3 -I scripts/check-ownership.py --self-test
step doc-refs python3 -I scripts/check-doc-refs.py
step change-notes python3 -I scripts/unreleased.py check
step plan-entries python3 -I scripts/plan-entries.py check
step sorted python3 -I scripts/check-sorted.py
step handbook-generated python3 -I scripts/handbook/generate.py --check
step handbook-rules python3 -I scripts/handbook/check.py
step handbook-check-tests python3 -I -m unittest discover -s scripts/handbook
step audit-tests python3 -I -m unittest discover -s scripts/audit

if [ "$backend" = true ]; then
  step build dotnet build Kalla.slnx -c Release --nologo
  built=false; [ "${results[-1]}" = "build ok" ] && built=true
  if [ "$tests_line" = "every project" ] || [ "${#tests_list[@]}" -gt 0 ]; then
    if [ "$built" != true ]; then results+=("backend tests not run (the build failed)")
    elif [ "$repeats" = true ]; then run_repeats
    else
      step "backend tests" scripts/ci/backend-tests.sh Release "${test_args[@]}" "${tests_list[@]}"
      grep -E '^(passed|FAILED|total|beside)' "$logs/backend_tests.log" | sed 's/^/  /'
    fi
  fi
  if [ "$smoke" = true ] && [ "$built" = true ]; then
    step "evaluation smoke" dotnet test --project tests/Kalla.Worker.Tests -c Release --no-build \
      --filter-trait "Category=EvaluationSmoke"
  fi
fi

if [ "$adminui" = true ]; then
  ui() { (cd src/admin-ui && "$@"); }
  if [ ! -d src/admin-ui/node_modules ] || [ src/admin-ui/package-lock.json -nt src/admin-ui/node_modules ]; then
    step "admin-ui npm ci" ui npm ci
  fi
  step "admin-ui lint" ui npm run lint
  step "admin-ui typecheck" ui npx vue-tsc -b --noEmit
  step "admin-ui test" ui npx vitest run
fi

if [ "$grading" = true ]; then
  step grading python3 -I -m unittest discover -s scripts/grading
fi

ci_only=()
[ "$images" = true ] && ci_only+=(images); [ "$renderer" = true ] && ci_only+=(renderer)
[ "$deploy" = true ] && ci_only+=(deploy-checks)

echo
echo "For the pull request body:"
dirty=""; { git diff --quiet HEAD && [ -z "$(git ls-files --others --exclude-standard)" ]; } || dirty=" (+ uncommitted changes)"
line="verify-local.sh at $(git rev-parse --short HEAD)$dirty against $base: $(IFS=';'; echo "${results[*]}" | sed 's/;/; /g')"
[ "$backend" = true ] && line="$line; test projects: $tests_line"
[ "${#ci_only[@]}" -gt 0 ] && line="$line; left to CI: ${ci_only[*]}"
line="$line; browser tests needed: $browser"
echo "$line"
exit "$failed"
