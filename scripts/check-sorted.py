#!/usr/bin/env python3
"""Keeps the registries every feature adds to in sorted order, so that two pull requests that each add an entry insert
it at different places instead of both at the end, where they conflict (the merge-conflict measurement, 2026-12-03).

Checked, each by its key in ordinal (code point) order, as Python's sorted() and C#'s StringComparer.Ordinal:

  src/Kalla.Domain/Admin/AdminErrorCodes.cs  the AdminErrorCode members and the All list, by code; All names every member
  contracts/admin/v1/error-codes.json        the codes, by code (AdminContractTests writes it from All)
  src/admin-ui/src/utils/messages.ts         the keys of ERROR_MESSAGES and JOB_MESSAGES
  src/admin-ui/src/utils/labels.ts           the top-level keys of each multi-line group (`export const X = {` ... `}`)
                                             but those of LABELS_KEEP_ORDER (below); the groups themselves and the keys
                                             of nested objects keep their order
  src/Kalla.AdminApi/AdminEndpoints.cs       the calls of MapAdminEndpoints (`api.MapX();`)
  src/Kalla.AdminApi/AdminServices.cs        the calls of AddAdminServices (`builder.AddX();`)

A member keeps the comment lines right above it. A multi-line TypeScript member ends with a comma, so that it can move.

Usage:
  python3 -I scripts/check-sorted.py          exit 1 naming each registry that is out of order
  python3 -I scripts/check-sorted.py --fix    sort them in place; only the order changes (and, in AdminErrorCodes.cs, one
                                              blank line between members and one name per line in All)
"""

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ERROR_CODES_CS = "src/Kalla.Domain/Admin/AdminErrorCodes.cs"
ERROR_CODES_JSON = "contracts/admin/v1/error-codes.json"
MESSAGES = "src/admin-ui/src/utils/messages.ts"
LABELS = "src/admin-ui/src/utils/labels.ts"
# A method whose body is one call per line, sorted: (file, the method's declaration, the pattern of each line of its body).
CALL_LISTS = [
    ("src/Kalla.AdminApi/AdminEndpoints.cs", "    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)",
     re.compile(r"^        api\.(Map\w+)\(\);$"), "        return api;"),
    ("src/Kalla.AdminApi/AdminServices.cs", "    public static void AddAdminServices(this WebApplicationBuilder builder)",
     re.compile(r"^        builder\.(Add\w+)\(\);$"), None),
]
MESSAGE_TABLES = ("ERROR_MESSAGES", "JOB_MESSAGES")
# The groups of labels.ts that keep their order: each lists the values of one enumeration in that enumeration's order (the
# roles from the platform admin down, the levels upwards, the run states as a run goes through them, the pages and the menu
# groups as the side menu shows them), and the handbook's generated reference (scripts/handbook/generate.py: the glossary,
# the roles table, Needs attention) lists them in the same order.
LABELS_KEEP_ORDER = {
    "ATTENTION_KEY_REASONS", "ATTENTION_SETTINGS", "DEPARTMENT_SOURCE_LABEL", "LEVEL_HELP", "NAV_GROUP", "PAGE",
    "RESIDENCY_LABEL", "ROLE_LABEL", "RUN_OUTCOME_LABEL", "RUN_STATE_LABEL", "SHARING_LABEL", "THEME_LABEL",
}


class Unsortable(Exception):
    """A registry whose shape this script does not know: fix the file by hand, or teach the script."""


def read(rel: str) -> list[str]:
    return (ROOT / rel).read_text(encoding="utf-8").split("\n")


def write(rel: str, lines: list[str]) -> None:
    with open(ROOT / rel, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))


# ---------- TypeScript object literals ----------

TS_GROUP = re.compile(r"^export const ([A-Z][A-Z0-9_]*)\b[^=]*= \{$")
TS_GROUP_END = re.compile(r"^\}( as [^=]+)?$")
TS_KEY = re.compile(r"^  (?:'([^']+)'|\"([^\"]+)\"|([A-Za-z_$][\w$]*))\??:")
TS_COMMENT = re.compile(r"^  (/\*\*|/\*|//)")


def ts_members(rel: str, name: str, body: list[str], first: int) -> list[tuple[str, list[str]]]:
    """The top-level members of an object literal's body lines: (key, lines with the comment above it)."""
    members: list[tuple[str, list[str]]] = []
    pending: list[str] = []
    in_comment = False
    for offset, line in enumerate(body):
        key = None if in_comment else TS_KEY.match(line)
        if key:
            members.append((next(g for g in key.groups() if g is not None), pending + [line]))
            pending = []
        elif in_comment or TS_COMMENT.match(line):
            pending.append(line)
            opened = in_comment or line.lstrip().startswith("/*")
            in_comment = opened and "*/" not in (line if in_comment else line.lstrip()[2:])
        elif members and not pending:
            members[-1][1].append(line)
        else:
            raise Unsortable(f"{rel}:{first + offset + 1}: {name}: a line that is not a member, its comment or its "
                             f"continuation: {line.strip()[:60]}")
    if pending:
        raise Unsortable(f"{rel}:{first + len(body)}: {name}: a comment after the last member")
    for key, lines in members:
        if not lines[-1].rstrip().endswith(","):
            raise Unsortable(f"{rel}: {name}.{key}: the member does not end with a comma")
    return members


def ts_groups(rel: str, lines: list[str], names: tuple[str, ...] | None) -> list[tuple[str, int, int]]:
    """(name, first body line, end line) of each multi-line exported object literal, or of the named ones."""
    groups, i = [], 0
    while i < len(lines):
        m = TS_GROUP.match(lines[i])
        if m and (names is None or m.group(1) in names):
            end = next((j for j in range(i + 1, len(lines)) if TS_GROUP_END.match(lines[j])), None)
            if end is None:
                raise Unsortable(f"{rel}:{i + 1}: {m.group(1)} has no closing line")
            groups.append((m.group(1), i + 1, end))
            i = end
        i += 1
    if names is not None and {g[0] for g in groups} != set(names):
        raise Unsortable(f"{rel}: expected the tables {', '.join(names)}")
    return groups


def sort_ts(rel: str, names: tuple[str, ...] | None, fix: bool, keep: set[str] = frozenset()) -> list[str]:
    lines = read(rel)
    problems = []
    groups = ts_groups(rel, lines, names)
    if keep - {g[0] for g in groups}:
        raise Unsortable(f"{rel}: no multi-line group {', '.join(sorted(keep - {g[0] for g in groups}))} (LABELS_KEEP_ORDER)")
    for name, start, end in reversed([g for g in groups if g[0] not in keep]):
        members = ts_members(rel, name, lines[start:end], start)
        keys = [k for k, _ in members]
        if len(set(keys)) != len(keys):
            raise Unsortable(f"{rel}: {name} has a key twice")
        ordered = sorted(members, key=lambda m: m[0])
        if keys != [k for k, _ in ordered]:
            first = next(a for a, b in zip(keys, [k for k, _ in ordered]) if a != b)
            problems.append(f"{rel}: {name}: keys out of order (first: {first})")
            lines[start:end] = [line for _, member in ordered for line in member]
    if fix and problems:
        write(rel, lines)
    return problems


# ---------- AdminErrorCodes.cs ----------

CS_MEMBER = re.compile(r'^    public static AdminErrorCode (\w+) \{ get; \} = new\("([a-z0-9_]+)"')
CS_ALL = "    public static IReadOnlyList<AdminErrorCode> All { get; } ="


def sort_cs(fix: bool) -> list[str]:
    rel = ERROR_CODES_CS
    lines = read(rel)
    start = next((i + 2 for i, line in enumerate(lines) if line == "public static class AdminErrorCodes"), None)
    all_at = next((i for i, line in enumerate(lines) if line == CS_ALL), None)
    if start is None or lines[start - 1] != "{" or all_at is None:
        raise Unsortable(f"{rel}: expected 'public static class AdminErrorCodes', '{{' and '{CS_ALL.strip()}'")
    members: list[tuple[str, str, list[str]]] = []
    pending: list[str] = []
    open_member = False
    for i in range(start, all_at):
        line = lines[i]
        m = CS_MEMBER.match(line)
        if open_member:
            members[-1][2].append(line)
        elif m:
            members.append((m.group(2), m.group(1), pending + [line]))
            pending = []
        elif line.startswith("    ///"):
            pending.append(line)
        elif line.strip():
            raise Unsortable(f"{rel}:{i + 1}: not an AdminErrorCode member or its doc comment: {line.strip()[:60]}")
        if open_member or m:
            open_member = not line.rstrip().endswith(";")
    if pending or open_member:
        raise Unsortable(f"{rel}: a doc comment or a member that does not end before All")
    end = next((i for i in range(all_at, len(lines)) if lines[i].rstrip().endswith("];")), None)
    if end is None:
        raise Unsortable(f"{rel}: All does not end with '];'")
    listed = re.findall(r"\b([A-Z]\w*)\b", " ".join(lines[all_at + 1:end + 1]))
    by_name = {name: code for code, name, _ in members}
    problems = []
    if sorted(listed) != sorted(by_name) or len(set(listed)) != len(listed):
        problems.append(f"{rel}: All does not name each member once "
                        f"(missing: {sorted(set(by_name) - set(listed))}, unknown: {sorted(set(listed) - set(by_name))})")
    codes = [code for code, _, _ in members]
    if len(set(codes)) != len(codes):
        raise Unsortable(f"{rel}: a code is declared twice")
    ordered = sorted(members, key=lambda m: m[0])
    if codes != [m[0] for m in ordered]:
        problems.append(f"{rel}: members out of order by code (first: {next(a for a, b in zip(codes, ordered) if a != b[0])})")
    if [by_name.get(n) for n in listed] != [m[0] for m in ordered]:
        problems.append(f"{rel}: All is not in the members' order by code")
    if fix and problems:
        if sorted(listed) != sorted(by_name):
            raise Unsortable(problems[0])
        body = []
        for _, _, member in ordered:
            body += member + [""]
        names = [f"        {name}," for _, name, _ in ordered]
        lines[start:end + 1] = body + [CS_ALL, "    [", *names, "    ];"]
        write(rel, lines)
    return problems


# ---------- C# call lists ----------

def sort_calls(rel: str, declaration: str, call: re.Pattern[str], last: str | None, fix: bool) -> list[str]:
    """The body of `declaration` (between its "    {" and "    }"): one call per line, sorted; `last` stays last."""
    lines = read(rel)
    at = next((i for i, line in enumerate(lines) if line == declaration), None)
    if at is None or lines[at + 1] != "    {":
        raise Unsortable(f"{rel}: expected '{declaration.strip()}' followed by '    {{'")
    end = next((i for i in range(at + 2, len(lines)) if lines[i] == "    }"), None)
    stop = end - 1 if last is not None else end
    if end is None or (last is not None and lines[stop] != last):
        raise Unsortable(f"{rel}: the body of '{declaration.strip()}' does not end as expected")
    body = lines[at + 2:stop]
    names = []
    for n, line in enumerate(body, at + 3):
        m = call.match(line)
        if not m:
            raise Unsortable(f"{rel}:{n}: one call per line in this list: {line.strip()[:60]}")
        names.append(m.group(1))
    if names == sorted(names):
        return []
    if fix:
        lines[at + 2:stop] = sorted(body, key=lambda line: call.match(line).group(1))
        write(rel, lines)
    return [f"{rel}: calls out of order (first: {next(a for a, b in zip(names, sorted(names)) if a != b)})"]


# ---------- error-codes.json ----------

def sort_json(fix: bool) -> list[str]:
    """The `codes` array as text blocks ("    {" ... "    }"), so the file keeps the bytes the C# serializer wrote."""
    rel = ERROR_CODES_JSON
    lines = read(rel)
    start = next((i + 1 for i, line in enumerate(lines) if line == '  "codes": ['), None)
    end = next((i for i, line in enumerate(lines) if line == "  ]"), None)
    if start is None or end is None:
        raise Unsortable(f'{rel}: expected \'  "codes": [\' and \'  ]\'')
    blocks: list[list[str]] = []
    for line in lines[start:end]:
        if line == "    {":
            blocks.append([])
        if not blocks:
            raise Unsortable(f"{rel}: expected '    {{' to open each code")
        blocks[-1].append(line)
    for block in blocks:
        block[-1] = block[-1].rstrip(",")
    keyed = []
    for block in blocks:
        m = re.match(r'^      "code": "([^"]+)",$', block[1] if len(block) > 1 else "")
        if not m:
            raise Unsortable(f'{rel}: expected "code" first in each code')
        keyed.append((m.group(1), block))
    if [k for k, _ in keyed] == sorted(k for k, _ in keyed):
        return []
    if fix:
        ordered = sorted(keyed, key=lambda b: b[0])
        out = []
        for n, (_, block) in enumerate(ordered):
            out += block[:-1] + [block[-1] + ("," if n < len(ordered) - 1 else "")]
        lines[start:end] = out
        write(rel, lines)
    return [f"{rel}: codes out of order by code"]


def main(argv: list[str]) -> int:
    if argv not in ([], ["--fix"]):
        print(__doc__)
        return 2
    fix = argv == ["--fix"]
    try:
        problems = sort_cs(fix) + sort_json(fix) + sort_ts(MESSAGES, MESSAGE_TABLES, fix) + sort_ts(LABELS, None, fix, LABELS_KEEP_ORDER)
        for rel, declaration, call, last in CALL_LISTS:
            problems += sort_calls(rel, declaration, call, last, fix)
    except Unsortable as e:
        print(f"error: {e}", file=sys.stderr)
        return 1
    for p in problems:
        print(f"{p}: {'sorted' if fix else 'run python3 -I scripts/check-sorted.py --fix'}")
    print(f"{len(problems)} registries {'sorted' if fix else 'out of order'}")
    return 1 if problems and not fix else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
