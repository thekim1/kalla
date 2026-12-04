#!/usr/bin/env python3
"""The plans' append-only records as one file per entry, folded into the archive at a release.

Every result of a to-verify check and every dated decision line used to be appended at the end of one file
(plans/work/results-a.md, results-b.md, results-main.md, plans/archive/decisions-log.md), so two pull requests that each
recorded one conflicted there. Now each entry is a file of its own:

  plans/work/results/<item-id>-<row>-<slug>.md  one result: the results table's header and the result's one row, as
                                                 it would stand in the table (the item that did the check, lower case:
                                                 a-46, b-101, a-l1, m-4, k-1; the row as the table's Row cell says it,
                                                 then a few words of the result)
  plans/work/results/row-<row>-<slug>.md        the same for a check that belongs to no item
  plans/work/results/<a|b|main>-<row>-<slug>.md the older form, named by the stream; accepted until a release folds it
  plans/decisions-log/<YYYY-MM-DD>-<slug>.md    one decision: its dated bullet ("- 2026-12-03, user ...") as it would
                                                 stand under *Later decisions* in plans/archive/decisions-log.md

The work items (plans/work/items/<id>-<slug>.md, plans/work/items/README.md) start with a header this script reads:
`check` also refuses an item whose header lacks a field, names an unknown status or area, repeats another item's id or
order, or waits on an ID that is neither an item here nor one in plans/archive/work/; `queue` lists the ready items by
order with the open pull request that claims each (a work/<id>-… or design/<id>-… branch, or the ID at the start of
its title), read from GitHub as scripts/inflight.py reads it.

At the release preparation the main session runs `fold X.Y.Z`: the results go into
plans/archive/work/results-to-vX.Y.Z.md (one table per group: the file name's first part, GROUPS below) and the
decisions to the end of plans/archive/decisions-log.md, in file-name order, and the files are deleted (git rm when
tracked).

Usage:
  python3 -I scripts/plan-entries.py check            fail on an entry file whose name or shape is not the above, or an
                                                     item whose header is not right
  python3 -I scripts/plan-entries.py queue [--all]    the ready items by order and their claims (--all: every item)
  python3 -I scripts/plan-entries.py results [GROUP]  print the results as one table per group (a, b, main, m, k, row)
  python3 -I scripts/plan-entries.py decisions        print the decision lines that are not folded yet
  python3 -I scripts/plan-entries.py fold X.Y.Z       fold both into the archive and delete the files
Every command stops first on what `check` refuses.
"""

import importlib.util
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RESULTS = ROOT / "plans" / "work" / "results"
DECISIONS = ROOT / "plans" / "decisions-log"
DECISIONS_LOG = ROOT / "plans" / "archive" / "decisions-log.md"
ARCHIVE = ROOT / "plans" / "archive" / "work"
# A result's group is its file name's first part: a- and b- hold the older stream files and the A- and B- items' ones.
GROUPS = {"a": "Stream A and A- items", "b": "Stream B and B- items", "main": "Main session", "m": "M- items",
          "k": "K- items", "row": "No item"}
ITEMS = ROOT / "plans" / "work" / "items"
ITEM_FIELDS = ["id", "status", "order", "waits-on", "area", "wave"]
STATUSES = ["ready", "waiting", "held", "live", "built-live-check-open", "done"]
AREAS = ["worker", "parser", "connectors", "deploy", "ci", "admin", "api", "chat", "knowledge", "tools", "docs", "live"]
ITEM_ID = re.compile(r"^[A-Z]-(?:L)?\d+$")
HEADER = ["| Row | Result | Evidence (command, output, PR) | Date |", "|---|---|---|---|"]
RESULT_NAME = re.compile(r"^(?:(?:a|b|main|row)-|[km]-\d+-)[a-z0-9]+(?:-[a-z0-9]+)*\.md$")
DECISION_NAME = re.compile(r"^\d{4}-\d{2}-\d{2}-[a-z0-9]+(?:-[a-z0-9]+)*\.md$")


def natural(path: Path) -> list:
    """File-name order with numbers by value, so a-29 comes before a-102."""
    return [int(part) if part.isdigit() else part for part in re.split(r"(\d+)", path.name)]


def entries(folder: Path) -> list[Path]:
    return sorted((p for p in folder.glob("*.md") if p.name != "README.md"), key=natural) if folder.is_dir() else []


def row_of(path: Path) -> str:
    return path.read_text(encoding="utf-8").strip("\n").split("\n")[2]


def item_header(path: Path) -> dict:
    """The item's header as {field: value}; waits-on as a list. Empty when the file doesn't start with one."""
    lines = path.read_text(encoding="utf-8").split("\n")
    if not lines or lines[0] != "---" or "---" not in lines[1:]:
        return {}
    header = {}
    for line in lines[1:lines.index("---", 1)]:
        key, sep, value = line.partition(":")
        if not sep:
            continue
        value = value.strip()
        if key == "waits-on":
            inner = value[1:-1] if value.startswith("[") and value.endswith("]") else None
            header[key] = None if inner is None else [
                t.strip('"') for t in re.findall(r'\s*("[^"]*"|[^,]*[^,\s])\s*(?:,|$)', inner)]
        else:
            header[key] = value.strip('"')
    return header


def items() -> list[tuple[Path, dict]]:
    return [(p, item_header(p)) for p in entries(ITEMS)]


def archived_ids() -> set[str]:
    """The IDs of the items folded into plans/archive/work/ (their headings, "### [x] A-44 ...")."""
    found = set()
    for p in sorted(ARCHIVE.glob("*.md")) if ARCHIVE.is_dir() else []:
        found |= set(re.findall(r"^#+ (?:\[[x ]\] )?([A-Z]-(?:L)?\d+)(?= |$)", p.read_text(encoding="utf-8"), re.M))
    return found


def item_problems() -> list[str]:
    found, ids, orders = [], {}, {}
    listed = items()
    known = {h.get("id") for _, h in listed} | archived_ids()
    for p, h in listed:
        rel = p.relative_to(ROOT)
        missing = [f for f in ITEM_FIELDS if f not in h]
        if missing:
            found.append(f"{rel}: the header lacks {', '.join(missing)} (fields: {', '.join(ITEM_FIELDS)})")
        if "id" in h:
            if not ITEM_ID.match(h["id"]) or not p.name.startswith(h["id"].lower() + "-"):
                found.append(f"{rel}: id {h['id']!r} is not an item ID that the file name starts with, in lower case")
            if h["id"] in ids:
                found.append(f"{rel}: id {h['id']} is also {ids[h['id']]}")
            ids.setdefault(h["id"], rel)
        if "status" in h and h["status"] not in STATUSES:
            found.append(f"{rel}: status {h['status']!r} is not one of {', '.join(STATUSES)}")
        if "area" in h and h["area"] not in AREAS:
            found.append(f"{rel}: area {h['area']!r} is not one of {', '.join(AREAS)}")
        if "order" in h:
            if not h["order"].isdigit():
                found.append(f"{rel}: order {h['order']!r} is not a whole number")
            elif h["order"] in orders:
                found.append(f"{rel}: order {h['order']} is also {orders[h['order']]}'s")
            orders.setdefault(h["order"], rel)
        if "waits-on" in h:
            if h["waits-on"] is None:
                found.append(f"{rel}: waits-on is a list, [] when none")
            else:
                for w in h["waits-on"]:
                    if ITEM_ID.match(w) and w not in known:
                        found.append(f"{rel}: waits on {w}, which is neither an item here nor one in plans/archive/work/")
    return found


def problems() -> list[str]:
    found = item_problems()
    for p in entries(RESULTS):
        rel = p.relative_to(ROOT)
        lines = p.read_text(encoding="utf-8").strip("\n").split("\n")
        if not RESULT_NAME.match(p.name):
            found.append(f"{rel}: a result is <item-id>-<row>-<slug>.md or row-<row>-<slug>.md, lower case")
        if lines[:2] != HEADER or len(lines) != 3 or not (lines[2].startswith("| ") and lines[2].endswith(" |")):
            found.append(f"{rel}: the table's two header lines, then the result's one row (\"| <row> | ... | <date> |\")")
    for p in entries(DECISIONS):
        rel = p.relative_to(ROOT)
        text = p.read_text(encoding="utf-8").strip("\n")
        if not DECISION_NAME.match(p.name):
            found.append(f"{rel}: a decision is <YYYY-MM-DD>-<slug>.md, lower case")
        if not text.startswith(f"- {p.name[:10]}, "):
            found.append(f"{rel}: starts with its dated bullet, \"- {p.name[:10]}, <who> ...\"")
        if any(line.startswith("#") for line in text.split("\n")):
            found.append(f"{rel}: no headings; the log has its own")
    return found


def results_by_group() -> dict[str, list[Path]]:
    grouped: dict[str, list[Path]] = {g: [] for g in GROUPS}
    for p in entries(RESULTS):
        grouped[p.name.split("-", 1)[0]].append(p)
    return grouped


def results_text(grouped: dict[str, list[Path]], level: str) -> str:
    out = []
    for group, files in grouped.items():
        if files:
            out += [f"{level} {GROUPS[group]}", "", *HEADER, *(row_of(f) for f in files), ""]
    return "\n".join(out)


def decisions_text() -> str:
    return "\n".join(p.read_text(encoding="utf-8").strip("\n") for p in entries(DECISIONS))


def remove(paths: list[Path]) -> None:
    for f in paths:
        tracked = subprocess.run(["git", "ls-files", "--error-unmatch", str(f)], cwd=ROOT, capture_output=True)
        if tracked.returncode == 0:
            subprocess.run(["git", "rm", "-q", str(f)], cwd=ROOT, check=True)
        else:
            f.unlink()


def fold(version: str) -> None:
    grouped = results_by_group()
    if any(grouped.values()):
        target = ARCHIVE / f"results-to-v{version}.md"
        if target.exists():
            sys.exit(f"{target.relative_to(ROOT)} exists already")
        target.write_text(
            f"# Results of the to-verify checks up to v{version}\n\n"
            f"The files of `plans/work/results/`, folded here unchanged when `v{version}` was released. History: it does not\n"
            "bind; the register is [`../../to-verify.md`](../../to-verify.md).\n\n" + results_text(grouped, "##"),
            encoding="utf-8")
    decisions = decisions_text()
    if decisions:
        log = DECISIONS_LOG.read_text(encoding="utf-8").rstrip("\n")
        DECISIONS_LOG.write_text(log + "\n" + decisions + "\n", encoding="utf-8")
    remove([f for files in grouped.values() for f in files] + entries(DECISIONS))


def claims() -> tuple[dict[str, list[str]], str]:
    """{item ID: ["#123 (draft) work/k-1-health-page", ...]} from the open pull requests, and a note when GitHub could not
    be read. scripts/inflight.py's reader: gh as the signed-in account, else the REST API with a token."""
    spec = importlib.util.spec_from_file_location("inflight", ROOT / "scripts" / "inflight.py")
    inflight = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(inflight)
    try:
        pulls = inflight.open_pulls()
    except inflight.Unreadable as e:
        return {}, f"claims not checked: {e}"
    found: dict[str, list[str]] = {}
    for _, h in items():
        ident = h.get("id", "")
        if not ident:
            continue
        branch = re.compile(rf"^(?:work|design)/{re.escape(ident.lower())}(?:-|$)")
        title = re.compile(rf"^(?:Claim )?{re.escape(ident)}(?![0-9A-Za-z-])")
        for pr in pulls:
            if branch.match(pr["branch"]) or title.match(pr["title"]):
                found.setdefault(ident, []).append(
                    f"#{pr['number']}{' (draft)' if pr['draft'] else ''} {pr['branch']}")
    return found, ""


def queue(every: bool) -> str:
    listed = [h for _, h in items() if every or h.get("status") == "ready"]
    listed.sort(key=lambda h: (int(h["order"]) if h.get("order", "").isdigit() else 1 << 30, h.get("id", "")))
    claimed, note = claims()
    out = []
    for h in listed:
        by = claimed.get(h.get("id", ""), [])
        waits = ", ".join(h.get("waits-on") or [])
        out.append(f"{h.get('order', '?'):>4}  {h.get('id', '?'):<6} {h.get('status', '?'):<22} {h.get('area', '?'):<10} "
                   + (f"claimed by {'; '.join(by)}" if by else "claims unknown" if note else "free")
                   + (f"  (waits on {waits})" if every and waits else ""))
    if not every:
        free = [h for h in listed if h.get("id") not in claimed]
        out.append(f"next: {free[0]['id']}" if free and not note else "next: none free" if not note else "")
    if note:
        out.append(note)
    return "\n".join(line for line in out if line)


def main(argv: list[str]) -> int:
    command = argv[1] if len(argv) > 1 else "check"
    found = problems()
    if found:
        print("\n".join(found))
        return 1
    if command == "check" and len(argv) <= 2:
        print(f"{len(entries(RESULTS))} results and {len(entries(DECISIONS))} decisions not folded yet, "
              f"{len(entries(ITEMS))} items, all well-formed")
        return 0
    if command == "results" and (len(argv) == 2 or argv[2] in GROUPS):
        grouped = results_by_group()
        print(results_text({g: f for g, f in grouped.items() if len(argv) == 2 or g == argv[2]}, "##"))
        return 0
    if command == "queue" and argv[2:] in ([], ["--all"]):
        print(queue(argv[2:] == ["--all"]))
        return 0
    if command == "decisions" and len(argv) == 2:
        print(decisions_text())
        return 0
    if command == "fold" and len(argv) == 3 and re.fullmatch(r"\d+\.\d+\.\d+", argv[2]):
        fold(argv[2])
        print("folded; review plans/archive/work/ and plans/archive/decisions-log.md")
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
