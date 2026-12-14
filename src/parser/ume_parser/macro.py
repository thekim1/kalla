"""The macro-free copy of a macro-enabled Office file (parser design §3.1).

A `.docm`, `.xlsm` or `.pptm` is an OOXML package with code parts and another content type on its main part. Before any
backend sees it, `strip` writes a copy into the job directory without the code parts and with the main part's content
type set to the plain format's; the declarative backend converts the copy. The code parts (`code_parts`) are found three
ways, so that renaming a part hides nothing:

- by name: a VBA project's parts (`vbaProject.bin`, `vbaData.xml` and the signatures `vbaProjectSignature.bin`,
  `…Agile.bin`, `…V3.bin`) in whatever folder, and Excel 4.0 macro sheets (`xl/macrosheets/`), whose formulas are
  code an `.xlsm` can carry without a VBA project;
- by relationship: any part a relationship of a code type names (`vbaProject`, its signatures, `wordVbaData`,
  `xlMacrosheet`, `xlIntlMacrosheet`), and any part a code part's own relationships name;
- by content type: any part whose type, from its `Override` or else the `Default` for its extension, is a VBA
  project's, its data's, a signature's or a macro sheet's;

and with them the relationship parts of all these (`_rels/<part>.rels`). Part names compare without case, as OPC
names do; a package with two entries of one name is refused (`corrupt`), since readers disagree on which one counts.

Nothing here opens a code part: the names come from the zip's central directory, and only `[Content_Types].xml` and
the `.rels` parts (a code part's own among them, which are index entries, not code) are read to find them. The
relationship parts that stay lose the relationships whose target was removed, except the workbook's sheet
relationships: a workbook names its sheets by relationship id, so those stay, pointing at nothing, and the spreadsheet
reader skips a sheet whose part is missing. `[Content_Types].xml` loses the overrides of
the removed parts and keeps its defaults (a `Default` for `bin` may name the VBA project's type, but other `.bin` parts,
such as printer settings, rely on it). These index parts are flat lists, at most 32 MB each and 64 MB in all
(`_INDEX_MAX_BYTES`, `_INDEX_MAX_BYTES_IN_ALL`), parsed with `defusedxml`
(no DTD, no entity) and written again from what they held; every other part is copied byte for byte.

The package passed the bomb pre-check (`limits.check_zip`) before any of this reads it; the copy holds a subset of its
entries, and is checked again all the same, as LibreOffice's output is (`ume_parser.legacy`).
"""

import posixpath
import re
import zipfile
import zlib
from pathlib import Path
from xml.sax.saxutils import quoteattr

from ume_parser import limits
from ume_parser.errors import ParserError
from ume_parser.models import Format

# The formats and their plain counterpart, whose backend reads the copy.
MACRO: dict[Format, Format] = {"docm": "docx", "xlsm": "xlsx", "pptm": "pptx"}

# The main part of each plain format, and the content type the copy gives it.
MAIN_PARTS: dict[Format, str] = {"docx": "word/document.xml", "xlsx": "xl/workbook.xml", "pptx": "ppt/presentation.xml"}
PLAIN_MAIN_TYPES: dict[Format, str] = {
    "docx": "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
    "xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
    "pptx": "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml",
}

# A VBA project's parts (MS-OFFMACRO2: the project, its data and its three signature parts).
VBA_PART = re.compile(
    r"(^|/)vba(Project|ProjectSignature|ProjectSignatureAgile|ProjectSignatureV3)\.bin$|(^|/)vbaData\.xml$", re.I
)
_MACRO_SHEET = re.compile(r"^xl/macrosheets/", re.I)
# Relationship types that name a code part (MS-OFFMACRO2, MS-XLSX `xlMacrosheet`, `xlIntlMacrosheet`).
_CODE_REL = re.compile(
    r"/(vbaProject|vbaProjectSignature|vbaProjectSignatureAgile|vbaProjectSignatureV3|wordVbaData|xlMacrosheet|"
    r"xlIntlMacrosheet)$",
    re.I,
)
# The content types of the code parts: a part of one is removed, and an override naming one goes even without its part.
_REMOVED_TYPE = re.compile(r"vbaProject|vbaData|vbaProjectSignature|macrosheet", re.I)

CONTENT_TYPES = "[Content_Types].xml"
# The index parts are read whole. A real one is a few kilobytes, but a sheet with many hyperlinks has a large `.rels`
# part, so the caps are wide: one part, and all of a package's index parts together (the worker's OoxmlMacro has the
# same two).
_INDEX_MAX_BYTES = 32 * 1024 * 1024
_INDEX_MAX_BYTES_IN_ALL = 64 * 1024 * 1024
# The workbook names its sheets by relationship id: its sheet relationships to removed parts stay.
_WORKBOOK_RELS = "xl/_rels/workbook.xml.rels"
_SHEET_REL = re.compile(r"/(worksheet|chartsheet|dialogsheet|xlMacrosheet|xlIntlMacrosheet)$", re.I)

_TYPES_NS = "http://schemas.openxmlformats.org/package/2006/content-types"
_RELS_NS = "http://schemas.openxmlformats.org/package/2006/relationships"


def _rels_source(name: str) -> str | None:
    """The source part of a relationship part (`a/_rels/b.xml.rels` → `a/b.xml`, `_rels/.rels` → ``), else None."""
    folder, base = posixpath.split(name)
    if posixpath.basename(folder) != "_rels" or not base.lower().endswith(".rels"):
        return None
    return posixpath.join(posixpath.dirname(folder), base[: -len(".rels")])


def _resolve(source: str, target: str) -> str:
    """A relationship's target as a part name: absolute from the package root, else relative to the source's folder."""
    if target.startswith("/"):
        return posixpath.normpath(target.lstrip("/"))
    return posixpath.normpath(posixpath.join(posixpath.dirname(source), target))


def _rels_part(name: str) -> str:
    folder, base = posixpath.split(name)
    return posixpath.join(folder, "_rels", base + ".rels")


def unique_names(archive: zipfile.ZipFile) -> None:
    """Refuses a package with two entries of one name (OPC part names compare without case): `corrupt`."""
    names = archive.namelist()
    if len({n.lower() for n in names}) != len(names):
        raise ParserError("corrupt")


def code_parts(archive: zipfile.ZipFile) -> set[str]:
    """The entry names of the package's code parts and their relationship parts (see the module's docstring)."""
    names = [n for n in archive.namelist() if not n.endswith("/")]
    by_lower = {n.lower(): n for n in names}
    index = [n for n in names if n == CONTENT_TYPES or _rels_source(n) is not None]
    if sum(archive.getinfo(n).file_size for n in index) > _INDEX_MAX_BYTES_IN_ALL:
        raise ParserError("limit_exceeded", limit="index_part_bytes")
    found = {n for n in names if VBA_PART.search(n) or _MACRO_SHEET.match(n)}

    overrides: dict[str, str] = {}
    defaults: dict[str, str] = {}
    for kind, attrs in _read_flat(archive, CONTENT_TYPES, _TYPES_NS):
        if kind == "Override":
            overrides[attrs.get("PartName", "").lstrip("/").lower()] = attrs.get("ContentType", "")
        elif kind == "Default":
            defaults[attrs.get("Extension", "").lower()] = attrs.get("ContentType", "")
    for name in names:
        extension = posixpath.splitext(name)[1].lstrip(".").lower()
        content_type = overrides.get(name.lower(), defaults.get(extension, ""))
        if _REMOVED_TYPE.search(content_type):
            found.add(name)

    # Relationships: every relationship part is read once; a code type's target, and every target of a code part's own
    # relationships, is a code part. Repeat until nothing new is found (a code part's relationships may name another).
    rels: dict[str, list[tuple[str, str]]] = {}
    for name in names:
        source = _rels_source(name)
        if source is None:
            continue
        rels[source.lower()] = [
            (attrs.get("Type", ""), by_lower.get(_resolve(source, attrs.get("Target", "")).lower(), ""))
            for kind, attrs in _read_flat(archive, name, _RELS_NS)
            if kind == "Relationship" and attrs.get("TargetMode") != "External"
        ]
    for targets in rels.values():
        found.update(target for rel_type, target in targets if target and _CODE_REL.search(rel_type))
    # A worklist: each part's relationships are followed once, so a long chain costs its length, not its square.
    pending = list(found)
    while pending:
        for _, target in rels.get(pending.pop().lower(), []):
            if target and target not in found:
                found.add(target)
                pending.append(target)
    return found | {by_lower[_rels_part(p).lower()] for p in found if _rels_part(p).lower() in by_lower}


def main_content_type(archive: zipfile.ZipFile, main_part: str) -> str | None:
    """The content type `[Content_Types].xml` gives the main part (its `Override`, else the `Default` for `xml`)."""
    default = None
    for kind, attrs in _read_flat(archive, CONTENT_TYPES, _TYPES_NS):
        if kind == "Override" and attrs.get("PartName", "").lstrip("/").lower() == main_part.lower():
            return attrs.get("ContentType")
        if kind == "Default" and attrs.get("Extension", "").lower() == posixpath.splitext(main_part)[1].lstrip("."):
            default = attrs.get("ContentType")
    return default


def strip(source: Path, fmt: Format, target: Path) -> Path:
    """Writes the macro-free copy of the macro-enabled package `source` (format `fmt`) to `target` and returns it."""
    plain = MACRO[fmt]
    with limits.open_zip(source) as archive:
        entries = archive.infolist()
        removed = code_parts(archive)
        lowered = {n.lower() for n in removed}
        target.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as out:
            for entry in entries:
                name = entry.filename
                if name in removed:
                    continue
                if name == CONTENT_TYPES:
                    body = _content_types(archive, lowered, MAIN_PARTS[plain], PLAIN_MAIN_TYPES[plain])
                elif _rels_source(name) is not None:
                    body = _relationships(archive, name, lowered)
                else:
                    body = _read(archive, entry)
                info = zipfile.ZipInfo(name, date_time=entry.date_time)
                info.compress_type = zipfile.ZIP_DEFLATED
                out.writestr(info, body)
    with limits.open_zip(target) as copy:
        limits.check_zip(copy.infolist())
    return target


def _read_flat(archive: zipfile.ZipFile, name: str, namespace: str) -> list[tuple[str, dict[str, str]]]:
    """The child elements of a flat index part (`[Content_Types].xml`, a `.rels` part): local name and attributes."""
    from defusedxml.ElementTree import fromstring

    try:
        info = archive.getinfo(name)
    except KeyError:
        return []
    if info.file_size > _INDEX_MAX_BYTES:
        raise ParserError("limit_exceeded", limit="index_part_bytes")
    try:
        root = fromstring(_read(archive, info))
    except (ValueError, SyntaxError):  # defusedxml's refusals (a DTD, an entity) and ParseError: a broken package
        raise ParserError("corrupt") from None
    # Only the elements and attributes of the part's own schema: an element of another namespace, or an attribute with
    # a namespace (`x:TargetMode`), is not the one a reader takes (the worker's OoxmlMacro reads them the same way).
    prefix = f"{{{namespace}}}"
    return [
        (child.tag.removeprefix(prefix), {k: v for k, v in child.attrib.items() if not k.startswith("{")})
        for child in root
        if isinstance(child.tag, str) and child.tag.startswith(prefix)
    ]


def _read(archive: zipfile.ZipFile, entry: zipfile.ZipInfo) -> bytes:
    """An entry's bytes; a damaged entry (CRC, deflate stream) is a broken package: `corrupt`."""
    try:
        return archive.read(entry)
    except (zipfile.BadZipFile, zlib.error, OSError, EOFError, ValueError):
        raise ParserError("corrupt") from None


def _content_types(archive: zipfile.ZipFile, removed: set[str], main_part: str, main_type: str) -> bytes:
    lines = [f'<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n<Types xmlns="{_TYPES_NS}">']
    for kind, attrs in _read_flat(archive, CONTENT_TYPES, _TYPES_NS):
        content_type = attrs.get("ContentType", "")
        if kind == "Default":
            lines.append(
                f"<Default Extension={quoteattr(attrs.get('Extension', ''))} ContentType={quoteattr(content_type)}/>"
            )
        elif kind == "Override":
            part = attrs.get("PartName", "")
            if part.lstrip("/").lower() in removed or _REMOVED_TYPE.search(content_type):
                continue
            if part.lstrip("/").lower() == main_part.lower():
                content_type = main_type
            lines.append(f"<Override PartName={quoteattr(part)} ContentType={quoteattr(content_type)}/>")
    lines.append("</Types>")
    return "".join(lines).encode("utf-8")


def _relationships(archive: zipfile.ZipFile, name: str, removed: set[str]) -> bytes:
    source = _rels_source(name) or ""
    workbook = name.lower() == _WORKBOOK_RELS
    lines = [f'<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n<Relationships xmlns="{_RELS_NS}">']
    for kind, attrs in _read_flat(archive, name, _RELS_NS):
        if kind != "Relationship":
            continue
        rel_type, target = attrs.get("Type", ""), attrs.get("Target", "")
        external = attrs.get("TargetMode") == "External"
        dangling_sheet = workbook and _SHEET_REL.search(rel_type)
        if not external and not dangling_sheet and _resolve(source, target).lower() in removed:
            continue
        mode = f" TargetMode={quoteattr(attrs['TargetMode'])}" if "TargetMode" in attrs else ""
        rel_id = quoteattr(attrs.get("Id", ""))
        lines.append(f"<Relationship Id={rel_id} Type={quoteattr(rel_type)} Target={quoteattr(target)}{mode}/>")
    lines.append("</Relationships>")
    return "".join(lines).encode("utf-8")
