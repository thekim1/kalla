#!/usr/bin/env python3
"""The plans' append-only records as one file per entry, folded into the archive at a release.

Every result of a to-verify check and every dated decision line used to be appended at the end of one file
(plans/work/results-a.md, results-b.md, results-main.md, plans/archive/decisions-log.md), so two pull requests that each
recorded one conflicted there. Now each entry is a file of its own:

  plans/work/results/<stream>-<row>-<slug>.md   one result: the results table's header and the result's one row, as
                                                 it would stand in the table (stream a, b or main; the row as the
                                                 table's Row cell says it, then a few words of the result)
  plans/decisions-log/<YYYY-MM-DD>-<slug>.md    one decision: its dated bullet ("- 2026-12-03, user ...") as it would
                                                 stand under *Later decisions* in plans/archive/decisions-log.md

At the release preparation the main session runs `fold X.Y.Z`: the results go into
plans/archive/work/results-to-vX.Y.Z.md (one table per stream) and the decisions to the end of
plans/archive/decisions-log.md, in file-name order, and the files are deleted (git rm when tracked).

Usage:
  python3 -I scripts/plan-entries.py check            fail on an entry file whose name or shape is not the above
  python3 -I scripts/plan-entries.py results [STREAM] print the results as one table per stream (a, b, main)
  python3 -I scripts/plan-entries.py decisions        print the decision lines that are not folded yet
  python3 -I scripts/plan-entries.py fold X.Y.Z       fold both into the archive and delete the files
"""

import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RESULTS = ROOT / "plans" / "work" / "results"
DECISIONS = ROOT / "plans" / "decisions-log"
DECISIONS_LOG = ROOT / "plans" / "archive" / "decisions-log.md"
ARCHIVE = ROOT / "plans" / "archive" / "work"
STREAMS = {"a": "Stream A", "b": "Stream B", "main": "Main session"}
HEADER = ["| Row | Result | Evidence (command, output, PR) | Date |", "|---|---|---|---|"]
RESULT_NAME = re.compile(r"^(a|b|main)-[a-z0-9]+(?:-[a-z0-9]+)*\.md$")
DECISION_NAME = re.compile(r"^\d{4}-\d{2}-\d{2}-[a-z0-9]+(?:-[a-z0-9]+)*\.md$")


def natural(path: Path) -> list:
    """File-name order with numbers by value, so a-29 comes before a-102."""
    return [int(part) if part.isdigit() else part for part in re.split(r"(\d+)", path.name)]


def entries(folder: Path) -> list[Path]:
    return sorted((p for p in folder.glob("*.md") if p.name != "README.md"), key=natural) if folder.is_dir() else []


def row_of(path: Path) -> str:
    return path.read_text(encoding="utf-8").strip("\n").split("\n")[2]


def problems() -> list[str]:
    found = []
    for p in entries(RESULTS):
        rel = p.relative_to(ROOT)
        lines = p.read_text(encoding="utf-8").strip("\n").split("\n")
        if not RESULT_NAME.match(p.name):
            found.append(f"{rel}: a result is <a|b|main>-<row>-<slug>.md, lower case")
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


def results_by_stream() -> dict[str, list[Path]]:
    grouped: dict[str, list[Path]] = {s: [] for s in STREAMS}
    for p in entries(RESULTS):
        grouped[p.name.split("-", 1)[0]].append(p)
    return grouped


def results_text(grouped: dict[str, list[Path]], level: str) -> str:
    out = []
    for stream, files in grouped.items():
        if files:
            out += [f"{level} {STREAMS[stream]}", "", *HEADER, *(row_of(f) for f in files), ""]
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
    grouped = results_by_stream()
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


def main(argv: list[str]) -> int:
    command = argv[1] if len(argv) > 1 else "check"
    found = problems()
    if found:
        print("\n".join(found))
        return 1
    if command == "check" and len(argv) <= 2:
        print(f"{len(entries(RESULTS))} results and {len(entries(DECISIONS))} decisions not folded yet, all well-formed")
        return 0
    if command == "results" and (len(argv) == 2 or argv[2] in STREAMS):
        grouped = results_by_stream()
        print(results_text({s: f for s, f in grouped.items() if len(argv) == 2 or s == argv[2]}, "##"))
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
