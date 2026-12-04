#!/usr/bin/env python3
"""Which open pull requests change the same files as yours: run it when starting an item, before a hot file conflicts.

Reads GitHub only (the open pull requests and the files each changes); it never posts. With `gh` it reads as the
signed-in account; without `gh` (the CI runners have none) it reads the REST API with GH_TOKEN or GITHUB_TOKEN and
GITHUB_REPOSITORY.

Usage:
  python3 -I scripts/inflight.py                  every open pull request and the files it changes
  python3 -I scripts/inflight.py --branch [REF]   the open pull requests that change a file REF changes against the base
                                                  (git diff BASE...REF; REF defaults to HEAD, and then the working
                                                  tree's uncommitted and untracked files count too); REF's own pull
                                                  request is left out
  python3 -I scripts/inflight.py PATH ...         the open pull requests that change one of these paths (a directory
                                                  matches every file below it)
Options:
  --base BRANCH   what --branch compares with (origin/main)
  --warn          for CI: print each overlap as a ::notice:: line and exit 0, also when GitHub cannot be read
"""

import json
import os
import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


class Unreadable(Exception):
    """GitHub or git could not be read."""


def run(args: list[str]) -> str:
    done = subprocess.run(args, cwd=ROOT, capture_output=True, text=True)
    if done.returncode != 0:
        raise Unreadable(f"{' '.join(args[:3])} …: {done.stderr.strip() or done.returncode}")
    return done.stdout


def rest(path: str) -> list:
    """Every page of a REST list."""
    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
    repo = os.environ.get("GITHUB_REPOSITORY")
    if not token or not repo:
        raise Unreadable("no gh, and no GH_TOKEN or GITHUB_TOKEN with GITHUB_REPOSITORY")
    items, page = [], 1
    while True:
        request = urllib.request.Request(
            f"https://api.github.com/repos/{repo}/{path}{'&' if '?' in path else '?'}per_page=100&page={page}",
            headers={"Authorization": f"Bearer {token}", "Accept": "application/vnd.github+json"})
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                batch = json.load(response)
        except OSError as e:
            raise Unreadable(f"GitHub's API: {e}") from e
        items += batch
        if len(batch) < 100:
            return items
        page += 1


def open_pulls() -> list[dict]:
    """[{number, branch, title, files}] of every open pull request."""
    if shutil.which("gh"):
        pulls = json.loads(run(["gh", "pr", "list", "--state", "open", "--limit", "500",
                                "--json", "number,headRefName,title,isDraft,changedFiles,files"]))
        out = []
        for p in pulls:
            files = [f["path"] for f in p["files"]]
            if p["changedFiles"] > len(files):
                # The list gives at most 100 files per pull request; the REST route pages through all of them.
                files = run(["gh", "api", "--paginate", f"repos/{{owner}}/{{repo}}/pulls/{p['number']}/files",
                             "--jq", ".[].filename"]).split()
            out.append({"number": p["number"], "branch": p["headRefName"], "title": p["title"],
                        "draft": p["isDraft"], "files": files})
        return out
    return [{"number": p["number"], "branch": p["head"]["ref"], "title": p["title"], "draft": p["draft"],
             "files": [f["filename"] for f in rest(f"pulls/{p['number']}/files")]}
            for p in rest("pulls?state=open")]


def branch_paths(ref: str, base: str) -> tuple[set[str], str]:
    """The files `ref` changes against `base`, and its branch name (for leaving its own pull request out)."""
    paths = set(run(["git", "diff", "--name-only", f"{base}...{ref}"]).split())
    if ref == "HEAD":
        paths |= set(run(["git", "diff", "--name-only", "HEAD"]).split())
        paths |= set(run(["git", "ls-files", "--others", "--exclude-standard"]).split())
    name = run(["git", "rev-parse", "--abbrev-ref", ref]).strip()
    return paths, name


def touches(path: str, mine: set[str]) -> bool:
    return any(path == m or path.startswith(m.rstrip("/") + "/") for m in mine)


def main(argv: list[str]) -> int:
    warn = "--warn" in argv
    args = [a for a in argv if a != "--warn"]
    base = "origin/main"
    if "--base" in args:
        i = args.index("--base")
        if i + 1 >= len(args):
            print(__doc__)
            return 2
        base = args[i + 1]
        del args[i:i + 2]
    ref = None
    if args[:1] == ["--branch"]:
        ref = args[1] if len(args) == 2 else "HEAD"
    if (ref is not None and len(args) > 2) or (ref is None and any(a.startswith("-") for a in args)):
        print(__doc__)
        return 2
    try:
        own = None
        if ref is not None:
            mine, own = branch_paths(ref, base)
        else:
            mine = set(args)
        pulls = open_pulls()
    except Unreadable as e:
        if warn:
            print(f"::notice title=In-flight overlap::not checked: {e}")
            return 0
        print(f"error: {e}", file=sys.stderr)
        return 1

    if not args:
        for p in sorted(pulls, key=lambda p: p["number"]):
            print(f"#{p['number']} {p['branch']}{' (draft)' if p['draft'] else ''}: {p['title']} ({len(p['files'])} files)")
            for f in sorted(p["files"]):
                print(f"  {f}")
        print(f"{len(pulls)} open pull requests")
        return 0

    overlaps = []
    for p in sorted(pulls, key=lambda p: p["number"]):
        shared = sorted(f for f in p["files"] if touches(f, mine))
        if shared and p["branch"] != own:
            overlaps.append((p, shared))
    for p, shared in overlaps:
        if warn:
            print(f"::notice title=In-flight overlap::#{p['number']} ({p['branch']}) also changes {', '.join(shared)}")
        else:
            print(f"#{p['number']} {p['branch']}{' (draft)' if p['draft'] else ''}: {p['title']}")
            for f in shared:
                print(f"  {f}")
    print(f"{len(overlaps)} of {len(pulls)} open pull requests change the same files ({len(mine)} paths compared)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
