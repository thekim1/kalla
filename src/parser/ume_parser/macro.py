"""The macro-free copy of a macro-enabled Office file (parser design §3.1).

A `.docm`, `.xlsm` or `.pptm` is an OOXML package with code parts and another content type on its main part. Before any
backend sees it, `strip` writes a copy into the job directory without the code parts and with the main part's content
type set to the plain format's; the declarative backend converts the copy. The code parts are:

- the VBA project and everything that belongs to it: `vbaProject.bin`, `vbaData.xml` and the project's signatures
  (`vbaProjectSignature.bin`, `…Agile.bin`, `…V3.bin`), in whatever folder;
- Excel 4.0 macro sheets (`xl/macrosheets/`), whose formulas are code an `.xlsm` can carry without a VBA project;
- the relationship parts of all these (`_rels/<part>.rels`).

Nothing here opens a removed part: the names come from the zip's central directory, and only the parts that stay are
read. The relationship parts that stay lose the relationships whose target was removed, except a workbook's macro-sheet
relationships, which the workbook's `<sheet>` element names by id: they stay, pointing at nothing, and the spreadsheet
reader skips a sheet whose part is missing. `[Content_Types].xml` loses the overrides of the removed parts and keeps its
defaults (a `Default` for `bin` may name the VBA project's type, but other `.bin` parts, such as printer settings, rely
on it). `[Content_Types].xml` and the `.rels` parts are flat lists, parsed with `defusedxml` (no DTD, no entity)
and written again from what they held; every other part is copied byte for byte.

The package passed the bomb pre-check (`limits.check_zip`) before this runs; the copy holds a subset of its entries, and
is checked again all the same, as LibreOffice's output is (`ume_parser.legacy`).
"""

import posixpath
import re
import zipfile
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
_MACRO_SHEET_REL = re.compile(r"/(xlMacrosheet|xlIntlMacrosheet)$")
# The content types of the removed parts: an override naming one goes even when its part is missing.
_REMOVED_TYPE = re.compile(r"vbaProject|vbaData|vbaProjectSignature|macrosheet", re.I)

CONTENT_TYPES = "[Content_Types].xml"
# The index parts are read whole; a real one is a few kilobytes.
_INDEX_MAX_BYTES = 1024 * 1024

_TYPES_NS = "http://schemas.openxmlformats.org/package/2006/content-types"
_RELS_NS = "http://schemas.openxmlformats.org/package/2006/relationships"


def is_code_part(name: str) -> bool:
    """A part the copy leaves out: a VBA project's part, an Excel 4.0 macro sheet, or the relationship part of one."""
    folder, base = posixpath.split(name)
    if posixpath.basename(folder) == "_rels" and base.endswith(".rels"):
        source = posixpath.join(posixpath.dirname(folder), base[: -len(".rels")])
        return bool(VBA_PART.search(source) or _MACRO_SHEET.match(source))
    return bool(VBA_PART.search(name) or _MACRO_SHEET.match(name))


def has_code_parts(names: list[str]) -> bool:
    return any(is_code_part(name) for name in names)


def main_content_type(archive: zipfile.ZipFile, main_part: str) -> str | None:
    """The content type `[Content_Types].xml` gives the main part, or None."""
    for kind, attrs in _read_flat(archive, CONTENT_TYPES, _TYPES_NS):
        if kind == "Override" and attrs.get("PartName", "").lstrip("/") == main_part:
            return attrs.get("ContentType")
    return None


def strip(source: Path, fmt: Format, target: Path) -> Path:
    """Writes the macro-free copy of the macro-enabled package `source` (format `fmt`) to `target` and returns it."""
    plain = MACRO[fmt]
    with limits.open_zip(source) as archive:
        entries = archive.infolist()
        removed = {e.filename for e in entries if is_code_part(e.filename)}
        target.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as out:
            for entry in entries:
                name = entry.filename
                if name in removed:
                    continue
                if name == CONTENT_TYPES:
                    body = _content_types(archive, removed, MAIN_PARTS[plain], PLAIN_MAIN_TYPES[plain])
                elif name.endswith(".rels") and posixpath.basename(posixpath.dirname(name)) == "_rels":
                    body = _relationships(archive, name, removed)
                else:
                    body = archive.read(entry)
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
        root = fromstring(archive.read(info))
    except (ValueError, SyntaxError):  # defusedxml's refusals (a DTD, an entity) and ParseError: a broken package
        raise ParserError("corrupt") from None
    prefix = f"{{{namespace}}}"
    return [(child.tag.removeprefix(prefix), dict(child.attrib)) for child in root if isinstance(child.tag, str)]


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
            if part.lstrip("/") in removed or _REMOVED_TYPE.search(content_type):
                continue
            if part.lstrip("/") == main_part:
                content_type = main_type
            lines.append(f"<Override PartName={quoteattr(part)} ContentType={quoteattr(content_type)}/>")
    lines.append("</Types>")
    return "".join(lines).encode("utf-8")


def _relationships(archive: zipfile.ZipFile, name: str, removed: set[str]) -> bytes:
    # The source part of `a/_rels/b.xml.rels` is `a/b.xml`; a relative target resolves against `a/`.
    base = posixpath.dirname(posixpath.dirname(name))
    lines = [f'<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n<Relationships xmlns="{_RELS_NS}">']
    for kind, attrs in _read_flat(archive, name, _RELS_NS):
        if kind != "Relationship":
            continue
        rel_type, target = attrs.get("Type", ""), attrs.get("Target", "")
        external = attrs.get("TargetMode") == "External"
        resolved = target.lstrip("/") if target.startswith("/") else posixpath.normpath(posixpath.join(base, target))
        if not external and resolved in removed and not _MACRO_SHEET_REL.search(rel_type):
            continue
        mode = f" TargetMode={quoteattr(attrs['TargetMode'])}" if "TargetMode" in attrs else ""
        rel_id = quoteattr(attrs.get("Id", ""))
        lines.append(f"<Relationship Id={rel_id} Type={quoteattr(rel_type)} Target={quoteattr(target)}{mode}/>")
    lines.append("</Relationships>")
    return "".join(lines).encode("utf-8")
