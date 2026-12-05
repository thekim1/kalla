"""Format sniffing (parser design §3): the parser trusts its own result, not the declared type.

Two steps. `sniff` runs in the API process on the first `HEAD_BYTES` and parses nothing: it names PDF, JPEG, PNG,
TIFF, RTF and an RFC 5322 message (`eml`), refuses archives, executables and unknown inputs, and leaves an OLE compound
file or a zip for the next step. `sniff_ole` (API process) names an OLE file: the root entry's CLSID names legacy Word,
Excel or PowerPoint, or an Outlook message; else an Outlook message's property streams name `.msg`; else
`EncryptedPackage` among its stream names is a password-protected OOXML package (`encrypted`); else the main stream's
name (`WordDocument`, `PowerPoint Document`, `Workbook`/`Book`) names legacy Word, PowerPoint or Excel; anything else is
`unsupported_format`. The `.msg` names come before the others because names are searched in the whole file, and an
attached document by value carries its own. It parses nothing beyond the header and the root entry. `classify_zip`
reads a zip's central directory and runs in a slot or the inspect process, never in the API process (a hostile
directory can be large): it names DOCX, PPTX, XLSX, ODT, ODS and ODP, the macro-enabled DOCM, XLSM and PPTM, and
refuses every other zip. A package is macro-enabled when it holds a code part (`ume_parser.macro`) or its main part's
content type is a macro-enabled one, whatever its extension says.

Legacy Word, Excel, PowerPoint and RTF are converted to their OOXML counterpart by LibreOffice in the slot (`LEGACY`,
`ume_parser.legacy`); `.eml` and `.msg` go to Docling's e-mail backend with our attachment splitter (`ume_parser.mail`,
§5). Macro-enabled packages are converted from their macro-free copy (`MACRO`, `ume_parser.macro`, §3.1).
"""

import mmap
import re
import struct
import uuid
import zipfile
from dataclasses import dataclass
from pathlib import Path

from ume_parser import limits, macro
from ume_parser.errors import ParserError
from ume_parser.models import Format

HEAD_BYTES = 1024

_OLE = bytes.fromhex("d0cf11e0a1b11ae1")
_ARCHIVES = (b"7z\xbc\xaf\x27\x1c", b"Rar!\x1a\x07", b"\x1f\x8b", b"BZh", b"\xfd7zXZ\x00")
_EXECUTABLES = (b"MZ", b"\x7fELF", b"\xfe\xed\xfa", b"\xcf\xfa\xed\xfe", b"\xca\xfe\xba\xbe", b"#!")
_ZIP = b"PK\x03\x04"
_JPEG = b"\xff\xd8\xff"
_PNG = b"\x89PNG\r\n\x1a\n"
_TIFF = (b"II*\x00", b"MM\x00*")
# An RFC 5322 message starts with header fields; these are the ones mail clients and servers write first.
_EMAIL_HEADERS = re.compile(
    rb"^(Return-Path|Received|From|To|Subject|Date|Message-ID|MIME-Version|Delivered-To|X-[A-Za-z-]+):[ \t]",
    re.IGNORECASE,
)
# The OLE directory stores stream names in UTF-16LE.
_ENCRYPTED_PACKAGE = "EncryptedPackage".encode("utf-16-le")
# The root entry's CLSID names the application that wrote the file (the worker's FileTypeSniffer reads the same).
_OLE_ROOTS: dict[uuid.UUID, "Format"] = {
    uuid.UUID("00020906-0000-0000-C000-000000000046"): "doc",
    uuid.UUID("00020820-0000-0000-C000-000000000046"): "xls",
    uuid.UUID("64818D10-4F9B-11CF-86EA-00AA00B929E8"): "ppt",
    uuid.UUID("00020D0B-0000-0000-C000-000000000046"): "msg",
}
# An Outlook message without a root CLSID: its property stream and a property value stream (MS-OXMSG 2.1).
_MSG_STREAMS = ("__properties_version1.0".encode("utf-16-le"), "__substg1.0_".encode("utf-16-le"))
# Without a root CLSID, the main stream's name (an embedded object is a storage of its own, so a file may hold
# several of these names; the first in this order wins).
_OLE_STREAMS: tuple[tuple[bytes, "Format"], ...] = (
    ("WordDocument".encode("utf-16-le"), "doc"),
    ("PowerPoint Document".encode("utf-16-le"), "ppt"),
    ("Workbook".encode("utf-16-le"), "xls"),
    ("Book\x00".encode("utf-16-le"), "xls"),
)

MEDIA_TYPES: dict[Format, str] = {
    "pdf": "application/pdf",
    "docx": "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    "pptx": "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    "xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    "odt": "application/vnd.oasis.opendocument.text",
    "ods": "application/vnd.oasis.opendocument.spreadsheet",
    "odp": "application/vnd.oasis.opendocument.presentation",
    "jpeg": "image/jpeg",
    "png": "image/png",
    "tiff": "image/tiff",
    "doc": "application/msword",
    "xls": "application/vnd.ms-excel",
    "ppt": "application/vnd.ms-powerpoint",
    "rtf": "application/rtf",
    "eml": "message/rfc822",
    "msg": "application/vnd.ms-outlook",
    "docm": "application/vnd.ms-word.document.macroEnabled.12",
    "xlsm": "application/vnd.ms-excel.sheet.macroEnabled.12",
    "pptm": "application/vnd.ms-powerpoint.presentation.macroEnabled.12",
}
EXTENSIONS: dict[Format, set[str]] = {f: {f} for f in MEDIA_TYPES} | {"jpeg": {"jpeg", "jpg"}, "tiff": {"tiff", "tif"}}
# Formats whose pages can be requested as ranges (§8): PDF pages and TIFF frames.
RANGEABLE: frozenset[Format] = frozenset({"pdf", "tiff"})
DECLARATIVE: frozenset[Format] = frozenset({"docx", "pptx", "xlsx", "odt", "ods", "odp"})
# Legacy formats and the OOXML format LibreOffice converts each to before the declarative backend reads it.
LEGACY: dict[Format, Format] = {"doc": "docx", "xls": "xlsx", "ppt": "pptx", "rtf": "docx"}
# Macro-enabled formats and the plain format whose backend reads their macro-free copy (§3.1).
MACRO: dict[Format, Format] = macro.MACRO
_MACRO_OF: dict[Format, Format] = {plain: fmt for fmt, plain in MACRO.items()}
IMAGES: frozenset[Format] = frozenset({"jpeg", "png", "tiff"})
EMAIL: frozenset[Format] = frozenset({"eml", "msg"})

_OOXML_MAIN: dict[str, Format] = {part: fmt for fmt, part in macro.MAIN_PARTS.items()}
_ODF_MIMETYPES: dict[str, Format] = {MEDIA_TYPES[f]: f for f in ("odt", "ods", "odp")}
_MIMETYPE_MAX_BYTES = 128


@dataclass(frozen=True)
class Sniffed:
    """`format` is None for a zip: `classify_zip` names it once a slot has the file."""

    format: Format | None
    media_type: str | None


ZIP = Sniffed(None, None)


def of(fmt: Format) -> Sniffed:
    return Sniffed(fmt, MEDIA_TYPES[fmt])


def sniff(head: bytes) -> Sniffed:
    """The format of a file from its first bytes, or `ParserError` when they alone refuse it."""
    if b"%PDF-" in head[:HEAD_BYTES]:
        return of("pdf")
    if head.startswith(_JPEG):
        return of("jpeg")
    if head.startswith(_PNG):
        return of("png")
    if head.startswith(_TIFF):
        return of("tiff")
    if head.startswith(b"{\\rtf"):
        return of("rtf")
    if _EMAIL_HEADERS.match(head):
        return of("eml")
    if head.startswith(_OLE):
        raise ParserError("unsupported_format", reason="unknown")  # named by sniff_ole, which needs the whole file
    if head.startswith(_ZIP):
        return ZIP
    if head.startswith(_ARCHIVES) or head[257:262] == b"ustar":
        raise ParserError("unsupported_format", reason="archive")
    if head.startswith(_EXECUTABLES):
        raise ParserError("unsupported_format", reason="executable")
    raise ParserError("unsupported_format", reason="unknown")


def sniff_file(path: Path, head: bytes) -> Sniffed:
    """`sniff`, with an OLE file told apart by `sniff_ole` first."""
    if head.startswith(_OLE):
        return sniff_ole(path)
    return sniff(head)


def sniff_ole(path: Path) -> Sniffed:
    """Legacy Word, Excel or PowerPoint, or an Outlook message; `encrypted` for a password-protected OOXML package, else
    `unsupported_format` (another compound file)."""
    with path.open("rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as data:
        root = _ole_root(data)
        if root is not None:
            return of(root)
        if all(data.find(name) >= 0 for name in _MSG_STREAMS):
            return of("msg")
        if data.find(_ENCRYPTED_PACKAGE) >= 0:
            raise ParserError("encrypted")
        for name, fmt in _OLE_STREAMS:
            if data.find(name) >= 0:
                return of(fmt)
    raise ParserError("unsupported_format", reason="unknown")


def _ole_root(data: mmap.mmap) -> "Format | None":
    """The format named by the root directory entry's CLSID (header: sector shift at 30, first directory sector at 48;
    the CLSID at byte 80 of the entry), or None when unset or out of range."""
    if len(data) < 512:
        return None
    shift = struct.unpack_from("<H", data, 30)[0]
    directory = struct.unpack_from("<I", data, 48)[0]
    if shift not in (9, 12) or directory >= 0xFFFFFFFA:
        return None
    offset = (directory + 1) << shift
    if offset + 96 > len(data):
        return None
    return _OLE_ROOTS.get(uuid.UUID(bytes_le=bytes(data[offset + 80 : offset + 96])))


def ooxml_format(names: list[str]) -> Format | None:
    """The plain OOXML format a package's entry names give (its main part), before anything in it is read."""
    present = set(names)
    if macro.CONTENT_TYPES not in present:
        return None
    return next((fmt for main, fmt in _OOXML_MAIN.items() if main in present), None)


def classify_zip(archive: zipfile.ZipFile) -> Sniffed:
    """The document format of an open zip from its entry names (and an ODF file's `mimetype`), or a refusal."""
    names = archive.namelist()
    present = set(names)
    if macro.CONTENT_TYPES in present:
        for main, fmt in _OOXML_MAIN.items():
            if main in present:
                # The index parts are read only after the bomb pre-check, and only with unique entry names.
                macro.unique_names(archive)
                limits.check_zip(archive.infolist())
                main_type = (macro.main_content_type(archive, main) or "").lower()
                if "macroenabled" in main_type or macro.code_parts(archive):
                    return of(_MACRO_OF[fmt])
                return of(fmt)
        raise ParserError("unsupported_format", reason="unknown")
    if "mimetype" in present:
        info = archive.getinfo("mimetype")
        if info.file_size <= _MIMETYPE_MAX_BYTES:
            mimetype = archive.read(info).decode("ascii", errors="replace").strip()
            if mimetype in _ODF_MIMETYPES:
                return of(_ODF_MIMETYPES[mimetype])
        raise ParserError("unsupported_format", reason="unknown")
    raise ParserError("unsupported_format", reason="archive")


def declared_mismatch(sniffed: Format, file_ext: str | None, media_type: str | None) -> bool:
    """True when the worker's declared extension or media type differs from the sniffed format (a warning only)."""
    if file_ext is not None and file_ext.removeprefix(".") not in EXTENSIONS[sniffed]:
        return True
    return media_type is not None and media_type.lower() != MEDIA_TYPES[sniffed].lower()  # media types ignore case
