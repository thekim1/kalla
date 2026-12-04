"""Checks a pull request's changed paths against the protected paths in .github/stream-ownership.txt.

Usage: python3 scripts/check-ownership.py <branch> [<path> ...]
       git diff --name-only origin/main...HEAD | python3 scripts/check-ownership.py <branch>
       python3 scripts/check-ownership.py --self-test

The branch's prefix is its kind (AGENTS.md, "Working on an item"): work/<id>-<slug>, design/<slug>, fix/<slug>,
release/<version>, dependabot/<...>. A branch with any other prefix fails, except a/, b/ and main-session/ until the
branches open at the switch to items are merged. The first rule of the map that matches a path decides which kinds
may change it; a path no rule matches is free. Every pattern is anchored at the repository root: * stays inside one
path segment, ** crosses segments, and <id> is the item ID of a work/ branch.

verify.yml's guard runs the base's copies of this script and the map, so a pull request that edits either is checked
by the rules it started from.
"""

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
MAP = ROOT / ".github" / "stream-ownership.txt"
KINDS = {"design", "work", "fix", "release", "dependabot"}
# The branches open at the switch to items (2026-12-04) finish under their names; this goes once they are merged,
# with the a-/b- lines of the map.
LEGACY = {"a": {"a", "work"}, "b": {"b", "work"}, "main-session": {"design", "release"}}
WORK_ID = re.compile(r"work/([a-z]+-[a-z]?\d+)-", re.IGNORECASE)
HELP = "AGENTS.md, 'Working on an item'"


def to_regex(glob: str) -> re.Pattern[str]:
    out, i = [], 0
    while i < len(glob):
        if glob.startswith("**/", i):
            out.append("(?:.*/)?")
            i += 3
        elif glob.startswith("**", i):
            out.append(".*")
            i += 2
        elif glob[i] == "*":
            out.append("[^/]*")
            i += 1
        elif glob[i] == "?":
            out.append("[^/]")
            i += 1
        else:
            out.append(re.escape(glob[i]))
            i += 1
    return re.compile("".join(out) + r"\Z")


def load_rules(text: str) -> list[tuple[str, set[str]]]:
    known = KINDS | {"a", "b"}
    rules = []
    for number, line in enumerate(text.splitlines(), 1):
        line = line.split("#", 1)[0].strip()
        if not line:
            continue
        glob, *kinds = line.split()
        if not kinds or not set(kinds) <= known:
            sys.exit(f"{MAP.name}:{number}: expected '<glob> <kind> [<kind> ...]' with kinds from "
                     f"{sorted(known)}, got '{line}'")
        rules.append((glob.lstrip("/"), set(kinds)))
    return rules


def branch_kinds(branch: str) -> tuple[set[str], str | None]:
    """The kinds a branch counts as, and its item ID (lower case) when it is a work/<id>-<slug> branch."""
    prefix = branch.split("/", 1)[0] if "/" in branch else ""
    if prefix in KINDS:
        match = WORK_ID.match(branch) if prefix == "work" else None
        return {prefix}, match.group(1).lower() if match else None
    return LEGACY.get(prefix, set()), None


def check(branch: str, paths: list[str], rules: list[tuple[str, set[str]]]) -> list[str]:
    kinds, item = branch_kinds(branch)
    if not kinds:
        return [f"branch '{branch}': the prefix is not one of work/, design/, fix/, release/, dependabot/ ({HELP})"]
    compiled = []
    for glob, allowed in rules:
        if "<id>" in glob:
            if item is None:
                continue
            glob = glob.replace("<id>", item)
        compiled.append((glob, to_regex(glob), allowed))
    failures = []
    for path in paths:
        rule = next(((glob, allowed) for glob, pattern, allowed in compiled if pattern.match(path)), None)
        if rule is not None and not kinds & rule[1]:
            failures.append(f"{path}: rule '{rule[0]}' lets only {'/'.join(sorted(rule[1]))} branches change it, "
                            f"not '{branch}'")
    return failures


SELF_TEST = [
    # (branch, path, passes)
    ("work/k-1-health-page", "plans/work/items/k-1-health-page.md", True),
    ("work/k-1-health-page", "plans/work/results/k-1-142-health.md", True),
    ("work/k-1-health-page-p2-api", "plans/work/items/k-1-health-page.md", True),
    ("work/K-1-health-page", "plans/work/items/k-1-health-page.md", True),
    ("work/k-1-health-page", "plans/work/items/k-12-handbook-search-default.md", False),
    ("work/a-l1-umea-se-inventory", "plans/work/items/a-l1-umea-se-inventory.md", True),
    ("work/a-l1-umea-se-inventory", "plans/work/results/a-l1-171-umea-se.md", True),
    ("work/a-l1-umea-se-inventory", "plans/work/items/a-l10-banner-public-records-route.md", False),
    ("work/k-1-health-page", "plans/work/items/README.md", False),
    ("work/k-1-health-page", "plans/roadmap.md", False),
    ("work/k-1-health-page", "platforms/openwebui.md", False),
    ("work/k-1-health-page", "AGENTS.md", False),
    ("work/k-1-health-page", "Directory.Build.props", False),
    ("work/k-1-health-page", ".github/stream-ownership.txt", False),
    ("work/k-1-health-page", "scripts/check-ownership.py", False),
    ("work/k-1-health-page", "src/Kalla.AdminApi/Program.cs", True),
    ("work/k-1-health-page", "Directory.Packages.props", True),
    ("work/k-1-health-page", "changes/work-k-1-health-page.md", True),
    ("work/k-1-health-page", "docs/upgrade-guide.md", True),
    ("design/x", "AGENTS.md", True),
    ("design/x", "plans/roadmap.md", True),
    ("design/x", "plans/work/items/k-12-handbook-search-default.md", True),
    ("design/x", ".github/stream-ownership.txt", True),
    ("fix/1355-mcp-subnet", "deploy/compose.rag.yaml", True),
    ("fix/1355-mcp-subnet", "plans/work/items/k-1-health-page.md", False),
    ("fix/1355-mcp-subnet", "CLAUDE.md", False),
    ("release/0.14.0", "CHANGELOG.md", True),
    ("release/0.14.0", "README.md", True),
    ("release/0.14.0", "plans/work/results/k-1-142-health.md", True),
    ("release/0.14.0", "plans/archive/work/k-1-health-page.md", True),
    ("release/0.14.0", "plans/decisions-log/2026-12-04-x.md", True),
    ("release/0.14.0", "changes/work-k-1-health-page.md", True),
    ("release/0.14.0", "plans/roadmap.md", False),
    ("release/0.14.0", "AGENTS.md", False),
    ("release/0.14.0-pin-portainer", "deploy/portainer/compose.portainer.yaml", True),
    ("dependabot/nuget/xunit-3.2.0", "Directory.Packages.props", True),
    ("dependabot/npm_and_yarn/src/admin-ui/vite-8.0.1", "src/admin-ui/package-lock.json", True),
    ("dependabot/github_actions/actions/checkout-7.0.2", ".github/workflows/verify.yml", True),
    ("dependabot/nuget/x", "global.json", False),
    ("dependabot/nuget/dotnet-ef-10.0.15", "dotnet-tools.json", True),
    ("work/k-1-health-page", "dotnet-tools.json", False),
    ("foo/x", "src/Kalla.AdminApi/Program.cs", False),
    ("no-slash", "src/Kalla.AdminApi/Program.cs", False),
    ("b/x", "src/Kalla.AdminApi/Program.cs", True),
    ("b/x", "plans/work/items/b-95-something.md", True),
    ("b/x", "plans/work/items/a-46-site-profile-relearning.md", False),
    ("b/x", "plans/roadmap.md", False),
    ("a/x", "plans/work/results/a-46-159-x.md", True),
    ("main-session/x", "plans/roadmap.md", True),
    ("main-session/x", "CHANGELOG.md", True),
]


def self_test(rules: list[tuple[str, set[str]]]) -> int:
    wrong = 0
    for branch, path, passes in SELF_TEST:
        got = not check(branch, [path], rules)
        wrong += got != passes
        print(f"{'ok ' if got == passes else 'BAD'} {'passes' if got else 'fails '}  {branch:50} {path}")
    print(f"{len(SELF_TEST) - wrong} of {len(SELF_TEST)} cases as expected.")
    return 1 if wrong else 0


def main() -> int:
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    rules = load_rules(MAP.read_text(encoding="utf-8"))
    if sys.argv[1] == "--self-test":
        return self_test(rules)
    branch = sys.argv[1]
    paths = sys.argv[2:] or [line.strip() for line in sys.stdin if line.strip()]
    failures = check(branch, paths, rules)
    for failure in failures:
        print(f"::error::{failure}")
    if failures:
        print(f"{len(failures)} protected path(s) or the branch name refused for '{branch}'. Design documents and the "
              f"root files change on a design/ branch; to get work queued or a design changed, open an issue ({HELP}).")
        return 1
    print(f"All {len(paths)} changed paths may change on '{branch}'.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
