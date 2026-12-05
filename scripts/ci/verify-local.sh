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
# Usage: scripts/ci/verify-local.sh [--base <ref>] [--plan]
#   --base  the branch the pull request targets (default origin/main; a part: origin/<primary branch>). The change is
#           everything since the merge base with it.
#   --plan  print what would run and the selection, run nothing.
# Exit code: 0 when every step that ran passed, 1 when one failed, 2 on a usage or setup error.
set -uo pipefail
unset LC_ALL; export LC_NUMERIC=C

base=origin/main; plan=false
while [ $# -gt 0 ]; do
  case "$1" in
    --base) [ $# -ge 2 ] || { echo "error: --base needs a ref" >&2; exit 2; }; base="$2"; shift 2 ;;
    --plan) plan=true; shift ;;
    -h|--help) sed -n '2,/^set -uo/p' "$0" | sed '$d; s/^# \{0,1\}//'; exit 0 ;;
    *) echo "error: unknown argument $1 (--base <ref>, --plan)" >&2; exit 2 ;;
  esac
done

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root" || exit 2
mergebase="$(git merge-base "$base" HEAD 2>/dev/null)" || { echo "error: no merge base with $base (git fetch?)" >&2; exit 2; }
# --no-renames as the guard job's ownership step: a moved file counts at its old path too. Unquoted non-ASCII paths, so
# the patterns below see them as they are.
changed="$( { git -c core.quotePath=false diff --name-only --no-renames "$mergebase"
              git -c core.quotePath=false ls-files --others --exclude-standard; } | sort -u)"
[ -n "$changed" ] || { echo "Nothing changed since $base ($(git rev-parse --short "$mergebase"))."; exit 0; }
logs="$(mktemp -d "${TMPDIR:-/tmp}/verify-local.XXXXXX")"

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
outputs="$(filter "$changed")" || exit 2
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
if [ "$code" = true ]; then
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

# The browser tests are needed for a change to the admin UI, its API or tests/e2e (AGENTS.md, "Tests").
browser=no
grep -qE '^(src/admin-ui/|src/Kalla\.AdminApi/|contracts/admin/|tests/e2e/)' <<< "$changed" && browser=yes

branch="$(git rev-parse --abbrev-ref HEAD)"
echo "verify-local: $branch, $(wc -l <<< "$changed") paths changed since $base ($(git rev-parse --short "$mergebase"))"
echo "  jobs: code=$code adminui=$adminui smoke=$smoke grading=$grading; CI only: images=$images renderer=$renderer deploy=$deploy"
[ "$code" = true ] && echo "  backend test projects: $tests_line"
echo "  browser tests needed: $browser"
if [ "$plan" = true ]; then exit 0; fi

results=(); failed=0
step() { # step <name> <command ...>: runs it with its output in a log, printed when it fails
  local name="$1" log="$logs/${1//[^A-Za-z0-9.-]/_}.log" status=0; shift
  echo "== $name"
  "$@" > "$log" 2>&1 || status=$?
  if [ "$status" -eq 0 ]; then results+=("$name ok"); else
    failed=1; results+=("$name FAILED"); echo "---- $name failed (exit $status), log $log:"; tail -n 80 "$log"; echo "----"
  fi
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

if [ "$code" = true ]; then
  step build dotnet build Kalla.slnx -c Release --nologo
  built=false; [ "${results[-1]}" = "build ok" ] && built=true
  if [ "$tests_line" = "every project" ] || [ "${#tests_list[@]}" -gt 0 ]; then
    if [ "$built" = true ]; then
      step "backend tests" scripts/ci/backend-tests.sh Release "${tests_list[@]}"
      grep -E '^(passed|FAILED|total)' "$logs/backend_tests.log" | sed 's/^/  /'
    else results+=("backend tests not run (the build failed)"); fi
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
[ "$code" = true ] && line="$line; test projects: $tests_line"
[ "${#ci_only[@]}" -gt 0 ] && line="$line; left to CI: ${ci_only[*]}"
line="$line; browser tests needed: $browser"
echo "$line"
exit "$failed"
