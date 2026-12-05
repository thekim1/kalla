""".docm, .xlsm and .pptm through their macro-free copy (parser design §3.1, §15.3; to-verify #188).

No models and no Tesseract, so these run everywhere. The fixtures carry a VBA project, a signature, Word's `vbaData.xml`
and an Excel 4.0 macro sheet, each holding a marker text that no output may hold.
"""

import gzip
import io
import json
import zipfile

import pytest

from helpers import fixture_bytes
from scripts.make_fixtures import VBA_MARKER, XLM_MARKER
from ume_parser import convert, macro
from ume_parser.errors import ParserError
from ume_parser.models import ConvertRequest
from ume_parser.sniff import classify_zip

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
    # The code parts were never opened, by the copy or by anything after it (§3.1, §15.3).
    assert opened and not [n for n in opened if macro.is_code_part(n)]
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
    assert [n for n in original if macro.is_code_part(n)], "the fixture carries code parts"
    copy = _package(macro.strip(source, fmt, tmp_path / "copy").read_bytes())

    assert not [n for n in copy if macro.is_code_part(n) or "vba" in n.lower()]
    assert set(copy) == {n for n in original if not macro.is_code_part(n)}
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
