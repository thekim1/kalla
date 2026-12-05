#!/usr/bin/env python3
"""Checks the handbook against the rules of admin design §19.2 (handbook/README.md says them for writers).

Errors (exit 1): a page file's `route` that is not a router route, or lacks the `?tab=` its view's tabs need; a router
route or tab without a page file (generate.py's ROUTES_WITHOUT_PAGE lists the routes that need none); a marked label
(single-asterisk italics) that is not a text of labels.ts; a relative link that does not resolve, or leaves the
bundle; a link whose text spans a line break, here and in the docs/ pages the bundle holds (Help shows it as raw text);
a section above 600 words; more than one `#` heading, or a heading level skipped; a section that starts with
"above", "below" or "this page"; front matter that is missing, malformed, lacks a required field or has a `kind` its
folder does not hold; a page file without its fixed sections; a stale generated reference file, or a bundle the generator
cannot build. Warnings: a
section above 350 words.

Usage:
  python3 -I scripts/handbook/check.py              the pull request check (verify.yml's guard job)
  python3 -I scripts/handbook/check.py --release    also fails on a TODO left in a page file (the release check)
  python3 -I scripts/handbook/check.py --every-route
                                                    also requires a page file for every router route and tab (on by
                                                    default while EVERY_ROUTE_HAS_A_PAGE is True)
"""

import importlib.util
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def _load(name: str):
    spec = importlib.util.spec_from_file_location(name, HERE / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


G = _load("generate")
S = G.S
ROOT = S.ROOT
HANDBOOK = G.HANDBOOK

# admin design §19.2: every router route and tab has a page file (the routes without one: G.ROUTES_WITHOUT_PAGE).
EVERY_ROUTE_HAS_A_PAGE = True
KINDS = {"pages": "page", "reference": "reference", "tasks": "task", "concepts": "concept",
         "troubleshooting": "troubleshooting"}
FIELDS = {"title", "kind", "route", "policy", "topics", "also", "since", "generated", "sources"}
REQUIRED = ["title", "kind", "policy", "topics", "also", "since", "generated"]
PAGE_SECTIONS = ["What it is for", "Who sees it", "What is on it", "What you can do here",
                 "When something looks wrong", "Related"]
WORDS_ERROR, WORDS_WARNING = 600, 350
TOPIC = re.compile(r"[a-z0-9]+(?:-[a-z0-9]+)*")
LABEL = re.compile(r"(?<![*\w\\])\*(?![*\s])(.+?)(?<![*\s\\])\*(?![*\w])")
LINK = re.compile(r"!?\[((?:[^\[\]]|\[[^\]]*\])*)\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
# A link or image whose text holds a line break: Help's renderer reads a link within one line only (#1394).
SPLIT_LINK = re.compile(r"(?<!\\)!?\[([^\[\]]*\n[^\[\]]*)\]\([^)\s]+(?:\s+\"[^\"]*\")?\)")
# Help's renderer's fence and list item (src/admin-ui/src/components/assistant/markdown.ts: FENCE, LIST_ITEM).
FENCE = re.compile(r"^\s*(```|~~~)")
LIST_ITEM = re.compile(r"^( *)([-*+]|\d{1,9}[.)])\s+(.*)$")
HEADING = re.compile(r"^(#{1,6})\s+(.*?)\s*#*\s*$")
STRIP = " \t:(,·—–-"


class Report:
    def __init__(self):
        self.errors, self.warnings = [], []

    def error(self, path: str, line: int, message: str) -> None:
        self.errors.append(f"{path}:{line}: error: {message}")

    def warning(self, path: str, line: int, message: str) -> None:
        self.warnings.append(f"{path}:{line}: warning: {message}")


def scalar(text: str):
    if text in ("true", "false"):
        return text == "true"
    if len(text) >= 2 and text[0] == text[-1] == '"':
        return text[1:-1].replace('\\"', '"')
    if text[:1] in "[]{}&*!|>'%@`#" or ": " in text or " #" in text:
        raise ValueError(f"quote the value {text!r} (it would not read as plain YAML)")
    return text


def front_matter(lines: list[str]) -> tuple[dict, int]:
    """The front matter (the YAML subset of handbook/README.md) and the index of its closing line."""
    if not lines or lines[0] != "---":
        raise ValueError("no front matter: the file must start with a '---' line")
    out = {}
    for i, line in enumerate(lines[1:], 1):
        if line == "---":
            return out, i
        m = re.fullmatch(r"([a-z]+): (.*)", line)
        if not m:
            raise ValueError(f"line {i + 1}: expected 'key: value', got {line!r}")
        key, value = m.group(1), m.group(2).strip()
        if key in out:
            raise ValueError(f"line {i + 1}: '{key}' twice")
        if value.startswith("["):
            if not value.endswith("]"):
                raise ValueError(f"line {i + 1}: a list is written [a, b] on one line")
            inner = value[1:-1].strip()
            out[key] = [scalar(v.strip()) for v in inner.split(",")] if inner else []
        else:
            out[key] = scalar(value)
    raise ValueError("the front matter has no closing '---' line")


def labels() -> set[str]:
    texts = S.ts_strings(S.ts_tokens(S.read(G.LABELS), G.LABELS))
    return {t.strip(STRIP) for t in texts if t.strip(STRIP)}


def policies() -> set[str]:
    return set(json.loads(S.read(G.PERMISSIONS)).get("policies", {}))


def routes() -> tuple[set[str], dict[str, list[str]], set[str]]:
    """The router's route names, the tabs of each route that has them, and the front matter routes page files must
    cover (generate.py's page_specs: a route, or each of its tabs, less ROUTES_WITHOUT_PAGE)."""
    ts = G.Ts()
    names = {r.name for r in G.router_routes(ts)}
    specs = G.page_specs(ts)
    tabs = {}
    for spec in specs:
        if spec.tab and spec.part is None:
            tabs.setdefault(spec.route.split("?")[0], []).append(spec.tab.id)
    return names, tabs, {spec.route for spec in specs}


def bundle_sources() -> set[str]:
    """The repository paths of the bundle's files: links from a handbook file must land on one of them."""
    generated = {f"reference/{r.name}.md": "" for r in G.REFS}
    return {source for _, source, _ in G.bundle_files(generated)}


def strip_inline(line: str) -> str:
    """The line without code spans and HTML comments, links reduced to their text."""
    line = re.sub(r"`[^`]*`", "", line)
    line = re.sub(r"<!--.*?-->", "", line)
    return LINK.sub(lambda m: m.group(1), line)


def check_split_links(rel: str, lines: list[str], first: int, report: Report) -> None:
    """Refuses a link whose text spans a line break, which Help shows as raw text. `lines` start at line `first`; a
    blank line or a code fence (``` or ~~~, as Help's renderer reads them) ends the text a link can span, and code spans
    and fenced code are left out. From a list item to the end of its block Help joins the lines into the item's text
    (`markdown.ts`, `parseBlocks`), so a link that starts there renders and is not refused."""
    fence: str | None = None
    block: list[tuple[int, str]] = []

    def flush() -> None:
        text = "\n".join(line for _, line in block)
        listed = next((k for k, (_, line) in enumerate(block) if LIST_ITEM.match(line)), len(block))
        for m in SPLIT_LINK.finditer(text):
            index = text.count("\n", 0, m.start())
            if index >= listed:
                continue
            no = block[index][0]
            label = " ".join(m.group(1).split())
            report.error(rel, no, f"link [{label}]: its text spans a line break, so Help shows it as raw text; put the "
                         "text on one line")
        block.clear()

    for no, line in enumerate(lines, first):
        opener = FENCE.match(line)
        if fence is None and opener:
            fence = opener.group(1)
            flush()
        elif fence is not None:
            if line.strip().startswith(fence):
                fence = None
        elif not line.strip():
            flush()
        else:
            block.append((no, re.sub(r"`[^`]*`", "", line)))
    flush()


def anchors(rel: str, cache: dict) -> set[str]:
    if rel not in cache:
        seen, out, fence = {}, set(), False
        for line in (ROOT / rel).read_text(encoding="utf-8").splitlines():
            if line.lstrip().startswith("```"):
                fence = not fence
            m = None if fence else HEADING.match(line)
            if m:
                s = S.slug(m.group(2))
                n = seen.get(s, 0)
                seen[s] = n + 1
                out.add(s if n == 0 else f"{s}-{n}")
        cache[rel] = out
    return cache[rel]


def check_file(path: Path, report: Report, ctx: dict, release: bool) -> None:
    rel = path.relative_to(ROOT).as_posix()
    inner = path.relative_to(HANDBOOK).as_posix()
    lines = path.read_text(encoding="utf-8").replace("\r\n", "\n").split("\n")
    readme = inner == "README.md"
    start = 0
    meta = {}
    folder = inner.split("/")[0] if "/" in inner else ""

    if not readme:
        if folder not in KINDS:
            report.error(rel, 1, f"a handbook file lives in one of {', '.join(sorted(KINDS))}/")
        try:
            meta, end = front_matter(lines)
            start = end + 1
        except ValueError as e:
            report.error(rel, 1, str(e))
            return
        for key in meta:
            if key not in FIELDS:
                report.error(rel, 1, f"unknown front matter field '{key}' (known: {', '.join(sorted(FIELDS))})")
        for key in REQUIRED + (["route"] if meta.get("kind") == "page" else []):
            if key not in meta or meta[key] in ("", None):
                report.error(rel, 1, f"front matter lacks '{key}'")
        kind = meta.get("kind")
        if folder in KINDS and kind != KINDS[folder]:
            report.error(rel, 1, f"kind '{kind}' in {folder}/: files there are kind '{KINDS[folder]}'")
        if "policy" in meta and meta["policy"] not in ctx["policies"]:
            report.error(rel, 1, f"policy '{meta['policy']}' is not a policy of {G.PERMISSIONS}")
        for key in ("topics", "also"):
            if key in meta and not isinstance(meta[key], list):
                report.error(rel, 1, f"'{key}' is a list: [a, b]")
        for topic in meta.get("topics", []) if isinstance(meta.get("topics"), list) else []:
            if not isinstance(topic, str) or not TOPIC.fullmatch(topic):
                report.error(rel, 1, f"topic '{topic}': lower case letters, digits and hyphens")
        if "generated" in meta and not isinstance(meta["generated"], bool):
            report.error(rel, 1, "'generated' is true or false")
        if (meta.get("generated") is True) != (folder == "reference"):
            report.error(rel, 1, "only the files of reference/ are generated: true, and all of them")
        if "route" in meta:
            check_route(rel, str(meta["route"]), kind, report, ctx)

    check_split_links(rel, lines[start:], start + 1, report)
    h1, last_level, fence = 0, 1, False
    sections = []  # [heading, line, level, words, first text line]
    todo = []
    for no, line in enumerate(lines[start:], start + 1):
        if line.lstrip().startswith("```"):
            fence = not fence
            if sections:
                sections[-1][4] = sections[-1][4] or "```"
            continue
        if fence:
            if sections:
                sections[-1][3] += len(line.split())
            continue
        if "TODO" in line:
            todo.append(no)
        m = HEADING.match(line)
        if m:
            level = len(m.group(1))
            if level == 1:
                h1 += 1
                if h1 > 1:
                    report.error(rel, no, "a second '#' heading: a file has one")
            elif level > last_level + 1:
                report.error(rel, no, f"heading level {level} after level {last_level}: a level is skipped")
            if h1 == 0 and level > 1:
                report.error(rel, no, "a heading before the file's '#' heading")
            last_level = level
            sections.append([m.group(2), no, level, 0, ""])
            continue
        text = strip_inline(line)
        if sections and line.strip():
            if not sections[-1][4]:
                sections[-1][4] = text.strip()
            if not re.fullmatch(r"\s*\|?[\s:|-]*\|?\s*", line):
                sections[-1][3] += len(re.findall(r"[^\s|]+", re.sub(r"[#>*_]+", " ", text)))
        for lm in LABEL.finditer(re.sub(r"\*\*", "", text)):
            label = lm.group(1).strip(STRIP)
            if label not in ctx["labels"]:
                report.error(rel, no, f"marked label *{lm.group(1)}* is not a text of {G.LABELS}")
        for lk in LINK.finditer(re.sub(r"`[^`]*`", "", line)):
            check_link(rel, no, lk.group(2), readme, report, ctx)
    if h1 == 0:
        report.error(rel, start + 1, "no '#' heading")

    for heading, no, level, words, first in sections:
        if words > WORDS_ERROR:
            report.error(rel, no, f"section '{heading}' has {words} words (more than {WORDS_ERROR}): split it")
        elif words > WORDS_WARNING:
            report.warning(rel, no, f"section '{heading}' has {words} words (more than {WORDS_WARNING})")
        opening = re.sub(r"^[\s>*_\-\d.]+", "", first).lower()
        if re.match(r"(above|below|this page)\b", opening):
            report.error(rel, no, f"section '{heading}' starts with '{opening.split()[0]}{' page' if opening.startswith('this page') else ''}': name its subject instead")

    if meta.get("kind") == "page":
        h2 = [s[0] for s in sections if s[2] == 2]
        it = iter(h2)
        if not all(any(h == want for h in it) for want in PAGE_SECTIONS) or (h2 and h2[-1] != "Related"):
            report.error(rel, 1, "a page file has the sections " + " · ".join(PAGE_SECTIONS) + ", in this order, and "
                         "ends with Related")
        for no in todo:
            if release:
                report.error(rel, no, "TODO left in a page file (the release check)")
        ctx["todos"] += len(todo)


def check_route(rel: str, route: str, kind: str, report: Report, ctx: dict) -> None:
    """A page file's front matter route: a route name of the router, with `?tab=<tab>` when its view has tabs."""
    name, _, query = route.partition("?")
    tab = query[len("tab="):] if query.startswith("tab=") else None
    tabs = ctx["tabs"].get(name)
    if kind != "page":
        report.error(rel, 1, "only a page file has a 'route'")
    elif name not in ctx["routes"]:
        report.error(rel, 1, f"route '{route}' is not a route name of the admin UI's router")
    elif query and tab is None:
        report.error(rel, 1, f"route '{route}': a route's only query is ?tab=<tab>")
    elif tabs and tab not in tabs:
        report.error(rel, 1, f"route '{route}': {name} has the tabs {', '.join(tabs)}; name one as ?tab=<tab>")
    elif not tabs and tab is not None:
        report.error(rel, 1, f"route '{route}': {name} has no tabs")
    else:
        ctx["covered"].add(route)


def check_link(rel: str, no: int, href: str, readme: bool, report: Report, ctx: dict) -> None:
    if re.match(r"^[a-z][a-z0-9+.-]*:", href, re.I) or href.startswith(("<", "//")):
        return
    path, _, frag = href.partition("#")
    target = (Path(rel).parent / path).as_posix() if path else rel
    parts = []
    for p in target.split("/"):
        if p == "..":
            if not parts:
                report.error(rel, no, f"link {href} leaves the repository")
                return
            parts.pop()
        elif p not in ("", "."):
            parts.append(p)
    target = "/".join(parts)
    full = ROOT / target
    if not full.exists():
        report.error(rel, no, f"link {href}: {target} does not exist")
        return
    if not readme and full.is_file() and target not in ctx["bundle"]:
        report.error(rel, no, f"link {href}: {target} is not in the handbook bundle, so Help cannot open it")
        return
    if frag and target.endswith(".md") and full.is_file() and frag.lower() not in anchors(target, ctx["anchors"]):
        report.error(rel, no, f"link {href}: no heading #{frag} in {target}")


def main(argv: list[str]) -> int:
    release = "--release" in argv
    every_route = EVERY_ROUTE_HAS_A_PAGE or "--every-route" in argv
    unknown = [a for a in argv if a not in ("--release", "--every-route")]
    if unknown:
        print(__doc__)
        return 2
    report = Report()
    try:
        names, tabs, pages = routes()
        ctx = {"labels": labels(), "policies": policies(), "routes": names, "tabs": tabs, "pages": pages,
               "bundle": bundle_sources(), "anchors": {}, "covered": set(), "todos": 0}
        files = sorted(p for p in HANDBOOK.rglob("*.md")
                       if not any(part.startswith(".") for part in p.relative_to(HANDBOOK).parts))
        for path in files:
            check_file(path, report, ctx, release)
        for rel in sorted(s for s in ctx["bundle"] if s.startswith("docs/")):
            text = (ROOT / rel).read_text(encoding="utf-8").replace("\r\n", "\n")
            check_split_links(rel, text.split("\n"), 1, report)
        for stale in G.stale():
            report.error(stale.split(" ")[0], 1, "stale generated file: run python3 -I scripts/handbook/generate.py")
    except S.SourceError as e:
        print(f"error: {e}", file=sys.stderr)
        return 1
    if every_route:
        for route in sorted(ctx["pages"] - ctx["covered"]):
            report.error("handbook/pages", 1, f"route '{route}' has no page file: "
                         "python3 -I scripts/handbook/generate.py --pages writes its skeleton")
    for line in report.warnings + report.errors:
        print(line)
    exempt = sorted(ctx["routes"] & set(G.ROUTES_WITHOUT_PAGE))
    print(f"{len(ctx['routes'])} routes ({len(exempt)} without a page file: {', '.join(exempt)}), {len(ctx['pages'])} "
          f"routes and tabs to cover, {len(ctx['covered'] & ctx['pages'])} covered")
    note = f", {ctx['todos']} TODO in page files (fail with --release)" if ctx["todos"] and not release else ""
    print(f"{len(files)} files: {len(report.errors)} errors, {len(report.warnings)} warnings{note}")
    return 1 if report.errors else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
