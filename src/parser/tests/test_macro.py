""".docm, .xlsm and .pptm through their macro-free copy (parser design §3.1, §15.3; to-verify #188).

No models and no Tesseract, so these run everywhere. The fixtures carry a VBA project, a signature, Word's `vbaData.xml`
and an Excel 4.0 macro sheet, each holding a marker text that no output may hold.
"""

import gzip
import io
import json
import posixpath
import re
import time
import zipfile

import pytest

from helpers import fixture_bytes
from scripts.make_fixtures import VBA_MARKER, XLM_MARKER
from ume_parser import convert, macro
from ume_parser.errors import ParserError
from ume_parser.models import ConvertRequest
from ume_parser.sniff import classify_zip

VBA_REL = "http://schemas.microsoft.com/office/2006/relationships/vbaProject"
TYPES_NS = "http://schemas.openxmlformats.org/package/2006/content-types"

# The code parts each fixture carries, written out here rather than computed by the code under test.
CODE_PARTS = {
    "macro.docm": {
        "word/vbaProject.bin",
        "word/vbaProjectSignature.bin",
        "word/vbaData.xml",
        "word/_rels/vbaProject.bin.rels",
    },
    "macro.xlsm": {
        "xl/vbaProject.bin",
        "xl/vbaProjectSignature.bin",
        "xl/_rels/vbaProject.bin.rels",
        "xl/macrosheets/sheet1.xml",
    },
    "macro.pptm": {"ppt/vbaProject.bin", "ppt/vbaProjectSignature.bin", "ppt/_rels/vbaProject.bin.rels"},
}
CASES = [
    ("macro.docm", "docm", "application/vnd.ms-word.document.macroEnabled.12", "Riktlinjer för bygglov i Umeå kommun"),
    ("macro.xlsm", "xlsm", "application/vnd.ms-excel.sheet.macroEnabled.12", "Bygglov"),
    ("macro.pptm", "pptm", "application/vnd.ms-powerpoint.presentation.macroEnabled.12", "Så går ansökan till"),
]


@pytest.fixture(scope="module")
def pipelines(tmp_path_factory):
    return convert.Pipelines(tmp_path_factory.mktemp("no-models"), 1)


def _job(tmp_path, data: bytes, ext: str, **options) -> dict:
    path = tmp_path / "input"
    path.write_bytes(data)
    request = ConvertRequest.model_validate({"request_id": "m-1", "file_ext": ext, **options})
    return {
        "request_id": "m-1",
        "input": str(path),
        "dir": str(tmp_path),
        "format": None,
        "options": request.model_dump(mode="json", by_alias=True),
    }


def _package(data: bytes) -> dict[str, bytes]:
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        return {name: archive.read(name) for name in archive.namelist()}


def _zip(entries: dict[str, bytes]) -> bytes:
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as archive:
        for name, body in entries.items():
            archive.writestr(name, body)
    return out.getvalue()


@pytest.mark.parametrize(("name", "fmt", "media_type", "text"), CASES)
def test_macro_enabled_files_are_read_as_their_plain_format_without_the_code(
    tmp_path, pipelines, monkeypatch, name, fmt, media_type, text
):
    job = _job(tmp_path, fixture_bytes(name), "." + fmt, outputs={"markdown": True, "docling_json": True})
    opened: list[str] = []
    real_open = zipfile.ZipFile.open

    def recording_open(self, member, *args, **kwargs):
        opened.append(member.filename if isinstance(member, zipfile.ZipInfo) else member)
        return real_open(self, member, *args, **kwargs)

    monkeypatch.setattr(zipfile.ZipFile, "open", recording_open)
    out = convert.run_job(job, pipelines)

    assert (out["status"], out["format"], out["media_type_sniffed"]) == ("success", fmt, media_type)
    assert out["warnings"][0] == {"code": "macros_removed", "page": None}
    assert text in out["markdown"]
    # The code parts were never opened, by the copy or by anything after it (§3.1, §15.3); their relationship parts are
    # index entries, read to find the parts they name.
    assert opened and not {p for p in CODE_PARTS[name] if not p.endswith(".rels")} & set(opened)
    # No output holds anything of them: not the result, not Docling's JSON, not the copy in the job directory.
    result = json.dumps(out, ensure_ascii=False)
    docling = gzip.decompress((tmp_path / convert.DOCLING_JSON).read_bytes()).decode("utf-8")
    copy = b"".join(_package(next((tmp_path / "macro-free").iterdir()).read_bytes()).values()).decode(
        "utf-8", "replace"
    )
    for marker in (VBA_MARKER, XLM_MARKER):
        assert marker not in result and marker not in docling and marker not in copy


@pytest.mark.parametrize(("name", "fmt", "media_type", "text"), CASES)
def test_the_copy_has_no_code_parts_and_the_plain_main_type(tmp_path, name, fmt, media_type, text):
    source = tmp_path / name
    source.write_bytes(fixture_bytes(name))
    original = _package(source.read_bytes())
    assert CODE_PARTS[name] <= set(original), "the fixture carries its code parts"
    copy = _package(macro.strip(source, fmt, tmp_path / "copy").read_bytes())

    assert not [n for n in copy if "vba" in n.lower() or "macrosheet" in n.lower()]
    assert set(copy) == set(original) - CODE_PARTS[name]
    plain = macro.MACRO[fmt]
    with zipfile.ZipFile(tmp_path / "copy") as archive:
        assert macro.main_content_type(archive, macro.MAIN_PARTS[plain]) == macro.PLAIN_MAIN_TYPES[plain]
        assert classify_zip(archive).format == plain
    types = copy["[Content_Types].xml"].decode()
    assert "macroEnabled" not in types and "vbaProjectSignature" not in types and "macrosheet" not in types
    rels = b"".join(body for n, body in copy.items() if n.endswith(".rels")).decode()
    assert "relationships/vbaProject" not in rels and "wordVbaData" not in rels
    # Every other part is the original's, byte for byte.
    assert all(copy[n] == original[n] for n in copy if n != "[Content_Types].xml" and not n.endswith(".rels"))


def test_a_workbook_keeps_its_macro_sheet_relationship_and_the_reader_skips_the_sheet(tmp_path):
    source = tmp_path / "macro.xlsm"
    source.write_bytes(fixture_bytes("macro.xlsm"))
    copy = _package(macro.strip(source, "xlsm", tmp_path / "copy.xlsx").read_bytes())
    assert b"xlMacrosheet" in copy["xl/_rels/workbook.xml.rels"] and "xl/macrosheets/sheet1.xml" not in copy

    import openpyxl

    assert openpyxl.load_workbook(tmp_path / "copy.xlsx", data_only=True).sheetnames == ["Avgifter", "Intern"]


@pytest.mark.parametrize(
    ("entries", "fmt"),
    [
        # A plain content type with a VBA project is still a macro-enabled file: the code part decides.
        ({"[Content_Types].xml": b"<Types/>", "word/document.xml": b"", "word/vbaProject.bin": b""}, "docm"),
        ({"[Content_Types].xml": b"<Types/>", "ppt/presentation.xml": b"", "ppt/vbaProjectSignature.bin": b""}, "pptm"),
        ({"[Content_Types].xml": b"<Types/>", "xl/workbook.xml": b"", "xl/macrosheets/sheet1.xml": b""}, "xlsm"),
        # A macro-enabled main type without a code part (Word keeps it when the macros are deleted).
        (
            {
                "[Content_Types].xml": b'<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                b'<Override PartName="/word/document.xml" '
                b'ContentType="application/vnd.ms-word.document.macroEnabled.main+xml"/></Types>',
                "word/document.xml": b"",
            },
            "docm",
        ),
        ({"[Content_Types].xml": b"<Types/>", "word/document.xml": b""}, "docx"),
    ],
)
def test_macro_enabled_packages_are_named_by_their_parts_or_main_type(entries, fmt):
    assert classify_zip(zipfile.ZipFile(io.BytesIO(_zip(entries)))).format == fmt


def test_a_content_types_part_with_a_dtd_is_refused(tmp_path):
    body = (
        b'<?xml version="1.0"?><!DOCTYPE Types [<!ENTITY x SYSTEM "file:///etc/passwd">]>'
        b'<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">&x;</Types>'
    )
    archive = zipfile.ZipFile(io.BytesIO(_zip({"[Content_Types].xml": body, "word/document.xml": b""})))
    with pytest.raises(ParserError) as raised:
        classify_zip(archive)
    assert raised.value.code == "corrupt"


def test_the_copy_is_made_under_the_zip_limits(tmp_path, pipelines):
    entries = _package(fixture_bytes("macro.docm"))
    entries["word/media/padding.bin"] = bytes(4 * 1024 * 1024)  # ratio over 1000:1, as bomb.docx
    with pytest.raises(ParserError) as raised:
        convert.run_job(_job(tmp_path, _zip(entries), ".docm"), pipelines)
    assert (raised.value.code, raised.value.limit) == ("limit_exceeded", "zip_ratio")


def test_an_archive_is_still_refused(tmp_path, pipelines):
    with pytest.raises(ParserError) as raised:
        convert.run_job(_job(tmp_path, fixture_bytes("archive.zip"), ".zip"), pipelines)
    assert (raised.value.code, raised.value.reason) == ("unsupported_format", "archive")


def _renamed(name: str, old: str, new: str, keep_override: bool = True) -> dict[str, bytes]:
    """A fixture's package with one code part moved to an innocent name, every reference to it moved with it, and its
    content-type override dropped unless `keep_override` (then only its relationship says what it is)."""
    entries = _package(fixture_bytes(name))
    entries[new] = entries.pop(old)
    folder = posixpath.dirname(old)
    for part, body in list(entries.items()):
        if part == "[Content_Types].xml":
            entries[part] = body.replace(f"/{old}".encode(), f"/{new}".encode())
        elif part.endswith(".rels"):
            # A target relative to the relationship part's source folder (`a/_rels/b.rels` names from `a/`).
            source_folder = posixpath.dirname(posixpath.dirname(part))
            relative = posixpath.relpath(old, source_folder or ".")
            entries[part] = body.replace(f'Target="{relative}"'.encode(), f'Target="/{new}"'.encode())
    if not keep_override:
        types = entries["[Content_Types].xml"]
        entries["[Content_Types].xml"] = re.sub(
            rb'<Override PartName="/' + re.escape(new.encode()) + rb'"[^>]*/>', b"", types
        )
    old_rels = posixpath.join(folder, "_rels", posixpath.basename(old) + ".rels")
    if old_rels in entries:
        entries[posixpath.join(posixpath.dirname(new), "_rels", posixpath.basename(new) + ".rels")] = entries.pop(
            old_rels
        )
    return entries


@pytest.mark.parametrize(
    ("name", "fmt", "old", "new", "keep_override"),
    [
        # Found whatever its name: by its content type, and by its relationship type alone (a macro sheet among the
        # worksheets, a VBA project as data with an extension no default names).
        ("macro.xlsm", "xlsm", "xl/macrosheets/sheet1.xml", "xl/worksheets/sheet9.xml", True),
        ("macro.xlsm", "xlsm", "xl/macrosheets/sheet1.xml", "xl/worksheets/sheet9.xml", False),
        ("macro.docm", "docm", "word/vbaProject.bin", "word/media/data.dat", False),
        ("macro.pptm", "pptm", "ppt/vbaProject.bin", "ppt/media/data.dat", False),
        ("macro.pptm", "pptm", "ppt/vbaProject.bin", "ppt/media/data.bin", True),
    ],
)
def test_a_renamed_code_part_is_found_and_never_reaches_the_output(
    tmp_path, pipelines, name, fmt, old, new, keep_override
):
    entries = _renamed(name, old, new, keep_override)
    if not keep_override:
        assert new.encode() not in entries["[Content_Types].xml"]
    job = _job(tmp_path, _zip(entries), "." + fmt, outputs={"markdown": True})
    out = convert.run_job(job, pipelines)

    assert out["format"] == fmt
    copy = _package(next((tmp_path / "macro-free").iterdir()).read_bytes())
    assert new not in copy and old not in copy
    text = json.dumps(out, ensure_ascii=False) + b"".join(copy.values()).decode("utf-8", "replace")
    assert VBA_MARKER not in text and XLM_MARKER not in text


def test_a_part_of_a_code_content_type_is_removed_by_its_type(tmp_path):
    entries = _package(fixture_bytes("macro.docm"))
    # No relationship names it and its name is innocent; the content-type override says what it is.
    entries["word/media/extra.bin"] = b"Attribute VB_Name"
    entries["[Content_Types].xml"] = entries["[Content_Types].xml"].replace(
        b"</Types>",
        b'<Override PartName="/word/media/extra.bin" ContentType="application/vnd.ms-office.vbaProject"/></Types>',
    )
    source = tmp_path / "in.docm"
    source.write_bytes(_zip(entries))
    assert "word/media/extra.bin" not in _package(macro.strip(source, "docm", tmp_path / "copy").read_bytes())


def _plain_docx_with(types: bytes, *extra: tuple[str, bytes]) -> bytes:
    entries = _package(fixture_bytes("text.docx"))
    entries["[Content_Types].xml"] = types
    entries.update(extra)
    return _zip(entries)


def test_a_macro_enabled_main_type_from_a_default_or_another_case_is_seen():
    main = b"application/vnd.ms-word.document.macroEnabled.main+xml"
    by_default = _plain_docx_with(
        f'<Types xmlns="{TYPES_NS}"><Default Extension="rels" '
        f'ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'.encode()
        + b'<Default Extension="xml" ContentType="'
        + main
        + b'"/></Types>'
    )
    by_case = _plain_docx_with(
        f'<Types xmlns="{TYPES_NS}"><Default Extension="xml" ContentType="application/xml"/>'.encode()
        + b'<Override PartName="/WORD/Document.xml" ContentType="'
        + main
        + b'"/></Types>'
    )
    for data in (by_default, by_case):
        assert classify_zip(zipfile.ZipFile(io.BytesIO(data))).format == "docm"


def test_two_entries_of_one_name_are_refused():
    entries = _package(fixture_bytes("text.docx"))
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w") as archive:
        for part, body in entries.items():
            archive.writestr(part, body)
        archive.writestr("word/vbaproject.bin", b"x")
        archive.writestr("word/vbaProject.bin", b"y")
    with pytest.raises(ParserError) as raised:
        classify_zip(zipfile.ZipFile(io.BytesIO(out.getvalue())))
    assert raised.value.code == "corrupt"


def test_a_damaged_entry_in_the_package_is_corrupt(tmp_path):
    data = bytearray(fixture_bytes("macro.docm"))
    with zipfile.ZipFile(io.BytesIO(bytes(data))) as archive:
        info = archive.getinfo("word/styles.xml")
    # Flip a byte inside the entry's compressed data: its CRC no longer matches.
    offset = info.header_offset + 30 + len(info.filename.encode()) + len(info.extra) + 5
    data[offset] ^= 0xFF
    source = tmp_path / "in.docm"
    source.write_bytes(bytes(data))
    with pytest.raises(ParserError) as raised:
        macro.strip(source, "docm", tmp_path / "copy")
    assert raised.value.code == "corrupt"


_X = 'xmlns:x="http://example.org/x"'


@pytest.mark.parametrize(
    ("rels", "types"),
    [
        # A namespaced attribute or element is not the one a reader takes: it hides nothing (the worker reads the same).
        (f'<Relationship {_X} Id="rV" Type="{VBA_REL}" Target="code.dat" x:TargetMode="External"/>', ""),
        (f'<Relationship {_X} Id="rV" Type="{VBA_REL}" x:Type="http://x/image" Target="code.dat"/>', ""),
        (
            "",
            f'<Override {_X} PartName="/word/code.dat" ContentType="application/vnd.ms-office.vbaProject" '
            'x:ContentType="application/octet-stream"/>',
        ),
    ],
)
def test_namespaced_attributes_hide_no_code_part(tmp_path, rels, types):
    entries = _package(fixture_bytes("text.docx"))
    entries["word/code.dat"] = b"Attribute VB_Name"
    entries["word/_rels/document.xml.rels"] = entries["word/_rels/document.xml.rels"].replace(
        b"</Relationships>", rels.encode() + b"</Relationships>"
    )
    entries["[Content_Types].xml"] = entries["[Content_Types].xml"].replace(
        b"</Types>", b'<Default Extension="dat" ContentType="application/octet-stream"/>' + types.encode() + b"</Types>"
    )
    data = _zip(entries)
    assert classify_zip(zipfile.ZipFile(io.BytesIO(data))).format == "docm"
    source = tmp_path / "in.docm"
    source.write_bytes(data)
    assert "word/code.dat" not in _package(macro.strip(source, "docm", tmp_path / "copy").read_bytes())


def test_a_long_relationship_chain_costs_its_length(tmp_path):
    entries = _package(fixture_bytes("macro.docm"))
    # Internal relationships to parts that don't exist: each pass of a naive loop would walk them again.
    many = "".join(f'<Relationship Id="x{i}" Type="http://x/other" Target="missing{i}.xml"/>' for i in range(15000))
    rels = '<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{}</Relationships>'
    previous = "vbaProject.bin"
    for i in range(2000):
        part = f"chain{i}.dat"  # not .bin: the docm default for .bin is the VBA project type
        entries[f"word/{part}"] = b"x"
        extra = many if i % 100 == 0 else ""  # 20 parts of the chain with 15,000 relationships each
        entries[f"word/_rels/{previous}.rels"] = rels.format(
            f'<Relationship Id="c" Type="http://x/next" Target="{part}"/>{extra}'
        ).encode()
        previous = part
    archive = zipfile.ZipFile(io.BytesIO(_zip(entries)))
    # The thread's CPU time, not the wall clock: a runner busy with other jobs stretched 2 s of wall time
    # to 49 s (#1472), while the work itself, and the naive loop's 15 s of it, do not change with the load.
    started = time.thread_time()
    found = macro.code_parts(archive)
    assert "word/chain1999.dat" in found
    assert time.thread_time() - started < 8  # about 2 s here; the naive loop took 15 s


def test_a_plain_workbook_with_a_large_relationship_part_is_still_read():
    entries = _package(fixture_bytes("sheets.xlsx"))
    links = "".join(
        f'<Relationship Id="h{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink" '
        f'Target="https://www.umea.se/kommun-och-politik/sida-{i}" TargetMode="External"/>'
        for i in range(12000)
    )
    entries["xl/worksheets/_rels/sheet1.xml.rels"] = (
        '<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
        + links
        + "</Relationships>"
    ).encode()
    assert len(entries["xl/worksheets/_rels/sheet1.xml.rels"]) > 1024 * 1024
    assert classify_zip(zipfile.ZipFile(io.BytesIO(_zip(entries)))).format == "xlsx"
