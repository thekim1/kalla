"""Write the synthetic parser fixtures of tests/fixtures/parser/ (parser design §15.3).

Every fixture is generated here from fixed text, so it holds no personal data, and every run writes the same bytes:
pdfium's creation date and random document id are replaced by fixed values, the JPEG encoder is deterministic, the
noise is seeded, and every Office and OpenDocument package is re-zipped with fixed entry dates and fixed document
dates. The text is invented Swedish municipal prose; listed in tests/fixtures/parser/MANIFEST.csv.

`ocr_sample` writes the synthetic part of the OCR acceptance sample (§9.3) to a directory: page images with their
ground truth. It is generated where it is used (`scripts/ocr_check.py`, the OCR acceptance test), not committed.

    uv run python -m scripts.make_fixtures            # writes ../../tests/fixtures/parser/
    uv run python -m scripts.make_fixtures --out DIR
"""

import argparse
import hashlib
import io
import math
import os
import random
import re
import struct
import sys
import textwrap
import time
import uuid
import zipfile
import zlib
from datetime import UTC, datetime
from email import message_from_bytes
from email import policy as email_policy
from email.message import EmailMessage
from pathlib import Path

import pypdfium2 as pdfium
from PIL import Image, ImageFilter

from ume_parser.selftest import draw_line, draw_text

OUT = Path(__file__).resolve().parent.parent.parent.parent / "tests" / "fixtures" / "parser"
A4 = (595, 842)
LEFT = 64
BODY_SIZE, BODY_LEADING = 11, 15
PARAGRAPH_GAP = 10

# (kind, lines): "title" 20 pt, "heading" 14 pt, "body" 11 pt. Lines are pre-wrapped to fit A4 at 11 pt Helvetica.
TEXT_PAGES = (
    (
        ("title", ["Riktlinjer för bygglov i Umeå kommun"]),
        (
            "body",
            [
                "De här riktlinjerna beskriver hur Umeå kommun handlägger ansökningar om bygglov,",
                "marklov och rivningslov. De gäller för alla som vill bygga nytt, bygga till eller",
                "ändra användningen av en byggnad inom kommunens gränser.",
            ],
        ),
        ("heading", ["1 Ansökan"]),
        (
            "body",
            [
                "En ansökan om bygglov lämnas digitalt via kommunens e-tjänst. Till ansökan ska",
                "situationsplan, fasadritningar och planritningar bifogas. Handläggningen börjar",
                "först när ansökan är komplett, och beslut fattas normalt inom tio veckor.",
            ],
        ),
        (
            "body",
            [
                "Byggnadsnämnden kan begära kompletteringar. Om kompletteringen inte kommer in",
                "inom den tid som anges i föreläggandet kan ansökan avvisas eller avslås.",
            ],
        ),
        ("heading", ["2 Avgifter"]),
        (
            "body",
            [
                "Avgiften för bygglov beräknas enligt kommunens taxa och tas ut även om ansökan",
                "avslås. Kostnaden för ett enbostadshus är för närvarande cirka 25 000 kronor.",
            ],
        ),
    ),
    (
        ("heading", ["3 Startbesked och slutbesked"]),
        (
            "body",
            [
                "Innan arbetet får påbörjas krävs ett startbesked. Det tekniska samrådet hålls när",
                "byggnadsnämnden bedömer att det behövs, och kontrollplanen fastställs där.",
            ],
        ),
        (
            "body",
            [
                "När åtgärden är genomförd ska byggherren begära slutbesked. Byggnaden får inte",
                "tas i bruk förrän slutbesked har lämnats, om inte nämnden beslutar något annat.",
            ],
        ),
        ("heading", ["4 Överklagande"]),
        (
            "body",
            [
                "Den som berörs av ett beslut kan överklaga det till Länsstyrelsen i Västerbotten.",
                "Överklagandet ska ha kommit in till kommunen inom tre veckor från den dag då",
                "beslutet kungjordes i Post- och Inrikes Tidningar.",
            ],
        ),
    ),
    (
        ("heading", ["Bilaga: Avgifter och handläggningstider"]),
        ("body", ["Tabellen visar avgifter enligt taxan för år 2027 och normala handläggningstider."]),
        ("table", []),
    ),
)
FEE_TABLE = (
    ("Åtgärd", "Avgift", "Handläggningstid"),
    ("Bygglov för enbostadshus", "25 000 kr", "10 veckor"),
    ("Marklov", "8 000 kr", "10 veckor"),
    ("Rivningslov", "4 500 kr", "4 veckor"),
)
TABLE_COLUMNS = (200, 110, 140)
TABLE_ROW_HEIGHT = 24
SIZES = {"title": 20, "heading": 14, "body": BODY_SIZE}

SCANNED_LINES = (
    ("heading", "Kallelse till samråd"),
    ("body", "Samhällsbyggnadsnämnden i Umeå kommun bjuder in till samråd om"),
    ("body", "förslaget till ny detaljplan för kvarteret Älgen på Öst på stan."),
    ("body", ""),
    ("body", "Planförslaget finns att läsa på kommunens webbplats och i Väven."),
    ("body", "Synpunkter lämnas skriftligen senast den 15 december till"),
    ("body", "samhällsbyggnadsnämnden. Välkommen med dina synpunkter!"),
)
SCAN_DPI = 200


_TRAILER_ID = re.compile(rb"/ID\[<([0-9A-F]{32})><([0-9A-F]{32})>\]")
_CREATION_DATE = re.compile(rb"/CreationDate\(D:\d{14}\+00'00'\)")
FIXED_DATE = b"/CreationDate(D:20261030000000+00'00')"
# pdfium writes the creation date in local time with its offset; in UTC the offset is `+00'00'` and the fixed date
# has the same length.
os.environ["TZ"] = "UTC"
time.tzset()


def _save(pdf: pdfium.PdfDocument) -> bytes:
    """The saved PDF with pdfium's creation date fixed and its random trailer `/ID` replaced by a hash of the file.

    Both replacements have the original length, so the cross-reference offsets stay valid.
    """
    buffer = io.BytesIO()
    pdf.save(buffer)
    pdf.close()
    data = _CREATION_DATE.sub(FIXED_DATE, buffer.getvalue())
    blank = _TRAILER_ID.sub(b"/ID[<" + b"0" * 32 + b"><" + b"0" * 32 + b">]", data)
    file_id = hashlib.md5(blank, usedforsecurity=False).hexdigest().upper().encode("ascii")
    return _TRAILER_ID.sub(b"/ID[<" + file_id + b"><" + file_id + b">]", data)


def _fee_table(pdf: pdfium.PdfDocument, page: pdfium.PdfPage, top: float) -> float:
    """`FEE_TABLE` as a ruled table with its top edge at `top`; returns the bottom edge."""
    width = sum(TABLE_COLUMNS)
    bottom = top - len(FEE_TABLE) * TABLE_ROW_HEIGHT
    for r in range(len(FEE_TABLE) + 1):
        draw_line(pdf, page, LEFT, top - r * TABLE_ROW_HEIGHT, LEFT + width, top - r * TABLE_ROW_HEIGHT)
    x = LEFT
    for column in (0, *TABLE_COLUMNS):
        x += column
        draw_line(pdf, page, x, top, x, bottom)
    for r, row in enumerate(FEE_TABLE):
        x = LEFT
        for column, cell in zip(TABLE_COLUMNS, row, strict=True):
            draw_text(pdf, page, cell, x + 6, top - (r + 1) * TABLE_ROW_HEIGHT + 8, BODY_SIZE)
            x += column
    return bottom


def text_layer_pdf() -> bytes:
    """Three pages with a text layer: a title, numbered headings, body paragraphs, page footers and, on the last
    page, a ruled table (the fast path reads it as text, Docling as a table)."""
    pdf = pdfium.PdfDocument.new()
    for number, blocks in enumerate(TEXT_PAGES, start=1):
        page = pdf.new_page(*A4)
        y = A4[1] - 90
        for kind, lines in blocks:
            if kind == "table":
                y = _fee_table(pdf, page, y) - PARAGRAPH_GAP
                continue
            size = SIZES[kind]
            if kind != "body":
                y -= 8
            for line in lines:
                draw_text(pdf, page, line, LEFT, y, size)
                y -= max(BODY_LEADING, size * 1.35)
            y -= PARAGRAPH_GAP
        draw_text(pdf, page, f"Sida {number} av {len(TEXT_PAGES)}", A4[0] / 2 - 25, 40, 9)
        page.gen_content()
    return _save(pdf)


def _scan_image() -> bytes:
    """A whole A4 page of text rendered to a grey 200 dpi JPEG with seeded noise: a scan with no text layer."""
    pdf = pdfium.PdfDocument.new()
    page = pdf.new_page(*A4)
    y = A4[1] - 110
    for kind, line in SCANNED_LINES:
        size = 18 if kind == "heading" else 12
        if line:
            draw_text(pdf, page, line, LEFT, y, size)
        y -= size * 1.6 if kind == "heading" else 18
    page.gen_content()
    image = page.render(scale=SCAN_DPI / 72, grayscale=True).to_pil()
    pdf.close()

    rng = random.Random(4711)  # noqa: S311 (fixture noise, not security)
    pixels = image.load()
    for _ in range(image.width * image.height // 150):
        x, y = rng.randrange(image.width), rng.randrange(image.height)
        pixels[x, y] = rng.choice((0, 96, 160))
    buffer = io.BytesIO()
    image.save(buffer, format="JPEG", quality=70, dpi=(SCAN_DPI, SCAN_DPI))
    return buffer.getvalue()


def scanned_pdf() -> bytes:
    """One page that is only an image: Docling with OCR has to read it."""
    pdf = pdfium.PdfDocument.new()
    page = pdf.new_page(*A4)
    image = pdfium.PdfImage.new(pdf)
    image.load_jpeg(io.BytesIO(_scan_image()), inline=False)
    image.set_matrix(pdfium.PdfMatrix().scale(*A4))
    page.insert_obj(image)
    page.gen_content()
    return _save(pdf)


def corrupt_pdf() -> bytes:
    """A PDF header followed by bytes that are no PDF structure: `corrupt`."""
    rng = random.Random(1234)  # noqa: S311 (fixture bytes, not security)
    return b"%PDF-1.7\n%\xe2\xe3\xcf\xd3\n" + bytes(rng.randrange(256) for _ in range(2048)) + b"\n%%EOF\n"


def legacy_doc() -> bytes:
    """The OLE signature and an empty header: no root CLSID or known stream, refused as `unsupported_format`."""
    return bytes.fromhex("d0cf11e0a1b11ae1") + bytes(504)


# --- Office and OpenDocument ----------------------------------------------------------------------------------------

ZIP_DATE = (2026, 10, 30, 0, 0, 0)
FIXED_ISO = "2026-10-30T00:00:00Z"
_PACKAGE_DATES = (
    re.compile(rb"(<dcterms:(created|modified)[^>]*>)[^<]*(</dcterms:\2>)"),
    re.compile(rb"(<meta:(creation-date)>)[^<]*(</meta:\2>)"),
    re.compile(rb"(<dc:(date)>)[^<]*(</dc:\2>)"),
)
DOC_TITLE = "Riktlinjer för bygglov i Umeå kommun"
DOC_SECTIONS = (
    (
        "1 Ansökan",
        "En ansökan om bygglov lämnas digitalt via kommunens e-tjänst. Handläggningen börjar först när ansökan är "
        "komplett, och beslut fattas normalt inom tio veckor.",
    ),
    (
        "2 Avgifter",
        "Avgiften för bygglov beräknas enligt kommunens taxa och tas ut även om ansökan avslås.",
    ),
)
DOC_LIST = ("Situationsplan", "Fasadritningar", "Planritningar")
DOC_TABLE = (("Åtgärd", "Avgift"), ("Bygglov för enbostadshus", "25 000 kr"), ("Marklov", "8 000 kr"))
SLIDES = (
    ("Bygglov i Umeå", "Information för sökande"),
    ("Så går ansökan till", "Fyll i e-tjänsten\nBifoga ritningar\nBetala avgiften"),
)
SLIDE_NOTES = "Talarens anteckningar: nämn tidsplanen."
SHEET_ROWS = (("Åtgärd", "Antal", "Avgift"), ("Bygglov", 3, 25000), ("Marklov", 2, 8000), ("Rivningslov", 1, 4500))
HIDDEN_SHEET_ROWS = (("Intern kod", "Konto"), ("BL-1", 3410))
# The total cell: openpyxl writes formulas without a cached value, so the fixture adds the value Excel would store.
TOTAL_FORMULA, TOTAL_VALUE = "SUM(C2:C4)", "37500"


def _rezip(data: bytes, replace: dict[str, bytes] | None = None, add: dict[str, bytes] | None = None) -> bytes:
    """A package re-zipped with fixed entry dates and document dates, entries in their order, compression kept."""
    source = zipfile.ZipFile(io.BytesIO(data))
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w") as target:
        entries = [(i.filename, i.compress_type, source.read(i)) for i in source.infolist()]
        entries += [(name, zipfile.ZIP_DEFLATED, body) for name, body in (add or {}).items()]
        for name, compression, body in entries:
            body = (replace or {}).get(name, body)
            for pattern in _PACKAGE_DATES:
                body = pattern.sub(rb"\g<1>" + FIXED_ISO.encode() + rb"\g<3>", body)
            info = zipfile.ZipInfo(name, date_time=ZIP_DATE)
            info.compress_type = compression
            info.external_attr = 0o644 << 16
            target.writestr(info, body)
    return out.getvalue()


def text_docx() -> bytes:
    """A DOCX with a title, numbered headings in Word's heading styles, paragraphs, a bullet list and a table."""
    import docx

    document = docx.Document()
    document.add_heading(DOC_TITLE, level=0)
    for heading, body in DOC_SECTIONS:
        document.add_heading(heading, level=1)
        document.add_paragraph(body)
    for item in DOC_LIST:
        document.add_paragraph(item, style="List Bullet")
    table = document.add_table(rows=len(DOC_TABLE), cols=2)
    for r, row in enumerate(DOC_TABLE):
        for c, value in enumerate(row):
            table.cell(r, c).text = value
    buffer = io.BytesIO()
    document.save(buffer)
    return _rezip(buffer.getvalue())


def slides_pptx() -> bytes:
    """A PPTX with a title slide and a bulleted slide whose speaker notes must not reach the result."""
    import pptx

    presentation = pptx.Presentation()
    for i, (title, body) in enumerate(SLIDES):
        slide = presentation.slides.add_slide(presentation.slide_layouts[0 if i == 0 else 1])
        slide.shapes.title.text = title
        slide.placeholders[1].text = body
        if i == 1:
            slide.notes_slide.notes_text_frame.text = SLIDE_NOTES
    buffer = io.BytesIO()
    presentation.save(buffer)
    return _rezip(buffer.getvalue())


def _workbook(hidden: bool = True) -> bytes:
    import openpyxl

    workbook = openpyxl.Workbook()
    sheet = workbook.active
    sheet.title = "Avgifter"
    for row in SHEET_ROWS:
        sheet.append(row)
    sheet.append(("Summa", None, f"={TOTAL_FORMULA}"))
    if hidden:
        internal = workbook.create_sheet("Intern")
        for row in HIDDEN_SHEET_ROWS:
            internal.append(row)
        internal.sheet_state = "hidden"
    buffer = io.BytesIO()
    workbook.save(buffer)
    return buffer.getvalue()


def sheets_xlsx() -> bytes:
    """An XLSX with a fee sheet (header row, a formula with its cached total) and a hidden sheet."""
    data = _workbook()
    sheet = zipfile.ZipFile(io.BytesIO(data)).read("xl/worksheets/sheet1.xml")
    cached = sheet.replace(
        f"<f>{TOTAL_FORMULA}</f><v></v>".encode(), f"<f>{TOTAL_FORMULA}</f><v>{TOTAL_VALUE}</v>".encode()
    )
    assert cached != sheet, "openpyxl's formula cell changed shape"  # noqa: S101
    return _rezip(data, replace={"xl/worksheets/sheet1.xml": cached})


def text_odt() -> bytes:
    """The DOCX's content as an OpenDocument text."""
    from odfdo import Document, Header, List, Paragraph, Table

    document = Document("text")
    body = document.body
    body.append(Header(1, DOC_TITLE))
    for heading, text in DOC_SECTIONS:
        body.append(Header(2, heading))
        body.append(Paragraph(text))
    body.append(List(list(DOC_LIST)))
    table = Table("Avgifter", width=2, height=len(DOC_TABLE))
    for r, row in enumerate(DOC_TABLE):
        for c, value in enumerate(row):
            table.set_value((c, r), value)
    body.append(table)
    buffer = io.BytesIO()
    document.save(buffer)
    return _rezip(buffer.getvalue())


def sheets_ods() -> bytes:
    """The XLSX's visible sheet as an OpenDocument spreadsheet."""
    from odfdo import Document, Table

    document = Document("spreadsheet")
    body = document.body
    body.clear()
    table = Table("Avgifter", width=3, height=len(SHEET_ROWS))
    for r, row in enumerate(SHEET_ROWS):
        for c, value in enumerate(row):
            table.set_value((c, r), value)
    body.append(table)
    buffer = io.BytesIO()
    document.save(buffer)
    return _rezip(buffer.getvalue())


def slides_odp() -> bytes:
    """The PPTX's slides as an OpenDocument presentation: a title frame and a text frame per slide."""
    from odfdo import Document, DrawPage, Frame

    document = Document("presentation")
    body = document.body
    body.clear()
    for i, (title, text) in enumerate(SLIDES, start=1):
        page = DrawPage(f"page{i}", name=f"Bild {i}")
        page.append(Frame.text_frame(title, size=("20cm", "3cm"), position=("2cm", "1cm"), presentation_class="title"))
        page.append(Frame.text_frame(text.split("\n"), size=("20cm", "10cm"), position=("2cm", "5cm")))
        body.append(page)
    buffer = io.BytesIO()
    document.save(buffer)
    return _rezip(buffer.getvalue())


# Text that sits only in the code parts of the macro-enabled fixtures: no conversion output may hold it (§3.1, §15.3).
VBA_MARKER = "VBAKODMARKOR"
XLM_MARKER = "XLMKODMARKOR"
_MS_RELS = "http://schemas.microsoft.com/office/2006/relationships"


def _vba_project() -> bytes:
    """Stands in for a VBA project: an OLE header and an AutoOpen macro in clear text that carries the marker."""
    source = f'Attribute VB_Name = "Modul1"\r\nSub AutoOpen()\r\n    Shell "{VBA_MARKER}"\r\nEnd Sub\r\n'
    return bytes.fromhex("d0cf11e0a1b11ae1") + bytes(24) + source.encode("ascii")


def _macro_package(data: bytes, folder: str, main: str, macro_type: str, add: dict[str, bytes] | None = None) -> bytes:
    """A plain package made macro-enabled as Office writes it: the main part's macro-enabled content type, a VBA project
    with a signature (and Word's `vbaData.xml`), the relationships that name them and their content types."""
    package = zipfile.ZipFile(io.BytesIO(data))
    main_rels = f"{folder}/_rels/{main}.rels"
    project_rels = [
        f'<Relationship Id="rIdSig" Type="{_MS_RELS}/vbaProjectSignature" Target="vbaProjectSignature.bin"/>'
    ]
    parts = {
        f"{folder}/vbaProject.bin": _vba_project(),
        f"{folder}/vbaProjectSignature.bin": b"\x30\x82" + f"PKCS7 {VBA_MARKER}".encode("ascii"),
    }
    signature_type = "application/vnd.ms-office.vbaProjectSignature"
    overrides = [f'<Override PartName="/{folder}/vbaProjectSignature.bin" ContentType="{signature_type}"/>']
    if folder == "word":
        project_rels.append(f'<Relationship Id="rIdData" Type="{_MS_RELS}/wordVbaData" Target="vbaData.xml"/>')
        parts["word/vbaData.xml"] = (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n'
            '<wne:vbaSuppData xmlns:wne="http://schemas.microsoft.com/office/word/2006/wordml"><wne:mcds>'
            f'<wne:mcd wne:macroName="PROJECT.MODUL1.{VBA_MARKER}" wne:name="Project" wne:bEncrypt="00" wne:cmg="56"/>'
            "</wne:mcds></wne:vbaSuppData>"
        ).encode()
        overrides.append('<Override PartName="/word/vbaData.xml" ContentType="application/vnd.ms-word.vbaData+xml"/>')
    parts[f"{folder}/_rels/vbaProject.bin.rels"] = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n'
        '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
        + "".join(project_rels)
        + "</Relationships>"
    ).encode("utf-8")
    parts.update(add or {})
    rels = package.read(main_rels).replace(
        b"</Relationships>",
        f'<Relationship Id="rIdVba" Type="{_MS_RELS}/vbaProject" Target="vbaProject.bin"/></Relationships>'.encode(),
    )
    types = package.read("[Content_Types].xml")
    main_type = re.search(rb'PartName="/' + re.escape(f"{folder}/{main}".encode()) + rb'" ContentType="([^"]+)"', types)
    assert main_type, "the main part has no override"  # noqa: S101
    types = types.replace(main_type.group(1), macro_type.encode())
    project_type = "application/vnd.ms-office.vbaProject"
    if b'Extension="bin"' in types:  # PowerPoint's printer settings already have the default for .bin
        overrides.append(f'<Override PartName="/{folder}/vbaProject.bin" ContentType="{project_type}"/>')
    else:
        overrides.insert(0, f'<Default Extension="bin" ContentType="{project_type}"/>')
    types = types.replace(b"</Types>", ("".join(overrides) + "</Types>").encode())
    return _rezip(data, replace={main_rels: rels, "[Content_Types].xml": types}, add=parts)


def macro_docm() -> bytes:
    """The DOCX as a macro-enabled `.docm` with a VBA project: converted from its macro-free copy (§3.1)."""
    return _macro_package(text_docx(), "word", "document.xml", "application/vnd.ms-word.document.macroEnabled.main+xml")


def macro_pptm() -> bytes:
    """The PPTX as a macro-enabled `.pptm` with a VBA project."""
    return _macro_package(
        slides_pptx(), "ppt", "presentation.xml", "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml"
    )


def macro_xlsm() -> bytes:
    """The XLSX as a macro-enabled `.xlsm` with a VBA project and an Excel 4.0 macro sheet, whose cached value would
    be read as a table if the copy kept it."""
    data = sheets_xlsx()
    package = zipfile.ZipFile(io.BytesIO(data))
    sheet = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n'
        '<xm:macrosheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
        'xmlns:xm="http://schemas.microsoft.com/office/excel/2006/main"><sheetData>'
        f'<row r="1"><c r="A1" t="str"><f>EXEC("{XLM_MARKER}")</f><v>{XLM_MARKER}</v></c></row>'
        f'<row r="2"><c r="A2" t="str"><v>{XLM_MARKER}</v></c></row>'
        "</sheetData></xm:macrosheet>"
    ).encode()
    workbook = package.read("xl/workbook.xml")
    with_sheet = re.sub(
        rb"</sheets>",
        b'<sheet xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" name="Makro1" '
        b'sheetId="9" state="visible" r:id="rIdXlm"/></sheets>',
        workbook,
        count=1,
    )
    assert with_sheet != workbook, "openpyxl's workbook part changed shape"  # noqa: S101
    rels = package.read("xl/_rels/workbook.xml.rels").replace(
        b"</Relationships>",
        f'<Relationship Id="rIdXlm" Type="{_MS_RELS}/xlMacrosheet" Target="macrosheets/sheet1.xml"/>'.encode()
        + b"</Relationships>",
    )
    types = package.read("[Content_Types].xml").replace(
        b"</Types>",
        b'<Override PartName="/xl/macrosheets/sheet1.xml" ContentType="application/vnd.ms-excel.macrosheet+xml"/>'
        b"</Types>",
    )
    staged = _rezip(
        data,
        replace={"xl/workbook.xml": with_sheet, "xl/_rels/workbook.xml.rels": rels, "[Content_Types].xml": types},
        add={"xl/macrosheets/sheet1.xml": sheet},
    )
    return _macro_package(staged, "xl", "workbook.xml", "application/vnd.ms-excel.sheet.macroEnabled.main+xml")


def bomb_docx() -> bytes:
    """The DOCX with a 4 MB part of zeros that deflates over 1000:1: the bomb pre-check's ratio limit."""
    return _rezip(text_docx(), add={"word/media/padding.bin": bytes(4 * 1024 * 1024)})


_XXE = (
    b'<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n'
    b'<!DOCTYPE w:document [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>\n'
)


def xxe_docx() -> bytes:
    """The DOCX whose document part declares an external entity to /etc/passwd and uses it in a paragraph."""
    source = zipfile.ZipFile(io.BytesIO(text_docx()))
    document = source.read("word/document.xml")
    document = _XXE + document.split(b"?>", 1)[1].lstrip()
    document = document.replace(b"Situationsplan", b"&xxe;", 1)
    return _rezip(text_docx(), replace={"word/document.xml": document})


def xxe_odt() -> bytes:
    """The ODT whose content part declares an external entity to /etc/passwd and uses it in a paragraph."""
    source = zipfile.ZipFile(io.BytesIO(text_odt()))
    content = source.read("content.xml")
    content = _XXE.replace(b"w:document", b"office:document-content") + content.split(b"?>", 1)[1].lstrip()
    content = content.replace(b"Situationsplan", b"&xxe;", 1)
    return _rezip(text_odt(), replace={"content.xml": content})


def archive_zip() -> bytes:
    """A plain zip of a photo: an archive, refused."""
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w") as archive:
        info = zipfile.ZipInfo("bilder/foto.jpg", date_time=ZIP_DATE)
        archive.writestr(info, _scan_jpeg_small())
    return out.getvalue()


# --- Images ---------------------------------------------------------------------------------------------------------

IMAGE_DPI = 150
IMAGE_LINES = (
    ("heading", "Kungörelse om granskning"),
    ("body", "Byggnadsnämnden i Umeå kommun ställer ut förslaget till"),
    ("body", "detaljplan för kvarteret Björken på Ålidhem för granskning."),
    ("body", "Synpunkter lämnas skriftligen senast den 3 mars 2027."),
)
TIFF_FRAMES = (
    ("Sida ett: Ärendet gäller förhandsbesked för nybyggnad.",),
    ("Sida två: Sökanden har yttrat sig över förslaget.",),
    ("Sida tre: Nämnden beslutar att ge positivt förhandsbesked.",),
)


def _render_lines(lines: tuple[tuple[str, str], ...], size: tuple[float, float], dpi: int, font: bytes = b"Helvetica"):
    """Lines of text rendered by pdfium to a grey image (no font files needed)."""
    pdf = pdfium.PdfDocument.new()
    page = pdf.new_page(*size)
    y = size[1] - 50
    for kind, line in lines:
        text_size = 16 if kind == "heading" else 11
        if line:
            _draw(pdf, page, line, 36, y, text_size, font)
        y -= text_size * 1.8
    page.gen_content()
    image = page.render(scale=dpi / 72, grayscale=True).to_pil()
    pdf.close()
    return image


def _draw(pdf: pdfium.PdfDocument, page: pdfium.PdfPage, text: str, x: float, y: float, size: float, font: bytes):
    if font == b"Helvetica":
        draw_text(pdf, page, text, x, y, size)
        return
    import ctypes

    import pypdfium2.raw as pdfium_c

    raw = pdfium_c.FPDFPageObj_NewTextObj(pdf, font, ctypes.c_float(size))
    wide = ctypes.create_string_buffer((text + "\0").encode("utf-16-le"))
    pdfium_c.FPDFText_SetText(raw, ctypes.cast(wide, ctypes.POINTER(pdfium_c.FPDF_WCHAR)))
    obj = pdfium.PdfObject(raw, pdf=pdf)
    obj.set_matrix(pdfium.PdfMatrix().translate(x, y))
    page.insert_obj(obj)


def _noise(image, seed: int, share: int = 200):
    rng = random.Random(seed)  # noqa: S311 (fixture noise, not security)
    pixels = image.load()
    for _ in range(image.width * image.height // share):
        pixels[rng.randrange(image.width), rng.randrange(image.height)] = rng.choice((0, 96, 160))
    return image


def _scan_jpeg_small() -> bytes:
    buffer = io.BytesIO()
    _render_lines(IMAGE_LINES[:2], (420, 120), 72).save(buffer, format="JPEG", quality=60)
    return buffer.getvalue()


def scan_png() -> bytes:
    """A half page of text as a grey 150 dpi PNG: an image upload, OCR'd."""
    image = _noise(_render_lines(IMAGE_LINES, (420, 200), IMAGE_DPI), 17, share=800)
    buffer = io.BytesIO()
    image.save(buffer, format="PNG", dpi=(IMAGE_DPI, IMAGE_DPI), optimize=False)
    return buffer.getvalue()


def scan_jpeg() -> bytes:
    """The same text as a JPEG photo of a notice (quality 75, no resolution set: Docling assumes 72 dpi)."""
    image = _noise(_render_lines(IMAGE_LINES, (420, 200), IMAGE_DPI), 19, share=800)
    buffer = io.BytesIO()
    image.save(buffer, format="JPEG", quality=75)
    return buffer.getvalue()


def frames_tiff() -> bytes:
    """A three-frame 150 dpi TIFF, one sentence per frame: a scanned case file, rangeable by frame."""
    frames = [
        _noise(_render_lines((("body", t[0]),), (420, 90), IMAGE_DPI), 23 + i, share=800)
        for i, t in enumerate(TIFF_FRAMES)
    ]
    buffer = io.BytesIO()
    frames[0].save(
        buffer,
        format="TIFF",
        save_all=True,
        append_images=frames[1:],
        compression="tiff_deflate",
        dpi=(IMAGE_DPI, IMAGE_DPI),
    )
    return buffer.getvalue()


def _png_chunk(kind: bytes, body: bytes) -> bytes:
    return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))


def huge_png() -> bytes:
    """A PNG header claiming 60 000 by 60 000 pixels (3.6 GP) with one row of data: the pixel limit."""
    header = struct.pack(">IIBBBBB", 60_000, 60_000, 8, 0, 0, 0, 0)
    data = zlib.compress(b"\x00" + bytes(60_000))
    return b"\x89PNG\r\n\x1a\n" + _png_chunk(b"IHDR", header) + _png_chunk(b"IDAT", data) + _png_chunk(b"IEND", b"")


# --- PDFs with active content ----------------------------------------------------------------------------------------


def _pdf(objects: list[bytes], root: int = 1) -> bytes:
    """A PDF from numbered object bodies (1-based), with a correct cross-reference table."""
    out = bytearray(b"%PDF-1.7\n%\xe2\xe3\xcf\xd3\n")
    offsets = []
    for number, body in enumerate(objects, start=1):
        offsets.append(len(out))
        out += f"{number} 0 obj\n".encode() + body + b"\nendobj\n"
    xref = len(out)
    out += f"xref\n0 {len(objects) + 1}\n0000000000 65535 f \n".encode()
    out += b"".join(f"{o:010d} 00000 n \n".encode() for o in offsets)
    out += f"trailer\n<< /Size {len(objects) + 1} /Root {root} 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()
    return bytes(out)


def _text_page_objects(text: str) -> list[bytes]:
    stream = f"BT /F1 12 Tf 72 720 Td ({text}) Tj ET".encode("latin-1")
    return [
        b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >>"
        b" /Contents 5 0 R >>",
        b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"\nendstream",
    ]


def javascript_pdf() -> bytes:
    """One text page whose `/OpenAction` runs JavaScript: reported by inspect, never executed."""
    script = b"<< /Type /Action /S /JavaScript /JS (app.alert\\('hej'\\);) >>"
    catalog = b"<< /Type /Catalog /Pages 2 0 R /OpenAction 6 0 R >>"
    return _pdf([catalog, *_text_page_objects("Kallelse till sammanträde i nämnden."), script])


def attachment_pdf() -> bytes:
    """One text page with an embedded file: reported by inspect, not extracted in P1."""
    body = b"Bilaga: deltagarlista finns inte i denna fil."
    attachment = b"<< /Type /EmbeddedFile /Length " + str(len(body)).encode() + b" >>\nstream\n" + body + b"\nendstream"
    spec = b"<< /Type /Filespec /F (bilaga.txt) /UF (bilaga.txt) /EF << /F 6 0 R >> >>"
    names = b"<< /EmbeddedFiles << /Names [(bilaga.txt) 7 0 R] >> >>"
    catalog = b"<< /Type /Catalog /Pages 2 0 R /Names 8 0 R >>"
    return _pdf([catalog, *_text_page_objects("Protokoll med bilaga."), attachment, spec, names])


def long_pdf(pages: int = 2001) -> bytes:
    """A PDF of `pages` blank pages sharing one page dictionary shape: one more than the 2 000-page limit."""
    kids = " ".join(f"{3 + i} 0 R" for i in range(pages))
    objects = [b"<< /Type /Catalog /Pages 2 0 R >>", f"<< /Type /Pages /Kids [{kids}] /Count {pages} >>".encode()]
    objects += [b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"] * pages
    return _pdf(objects)


# --- Legacy formats and plain e-mail ----------------------------------------------------------------------------------


def legacy_rtf() -> bytes:
    """A small RTF document: converted to DOCX by LibreOffice (ume_parser.legacy)."""
    return b"{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Helvetica;}}\\f0\\fs22 Kallelse till sammantr\\'e4de.\\par}"


def message_eml() -> bytes:
    """A plain RFC 5322 message without attachments (§5)."""
    return (
        b"From: registrator@example.org\r\nTo: namnd@example.org\r\nSubject: Kallelse\r\n"
        b"Date: Fri, 30 Oct 2026 08:00:00 +0100\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n"
        b"Kallelse till sammantr\xc3\xa4de.\r\n"
    )


def _ole(stream_names: tuple[str, ...]) -> bytes:
    """An OLE compound-file header and one directory sector naming `stream_names` (no stream data)."""
    header = bytes.fromhex("d0cf11e0a1b11ae1") + bytes(504)
    sector = b""
    for name in ("Root Entry", *stream_names):
        encoded = (name + "\0").encode("utf-16-le")
        sector += encoded.ljust(64, b"\0") + struct.pack("<H", len(encoded)) + bytes(62)
    return header + sector.ljust(512, b"\0")


def legacy_msg() -> bytes:
    """An Outlook message's OLE header and stream names without their data: sniffed as `.msg`, refused as `corrupt`."""
    return _ole(("__substg1.0_0037001F", "__properties_version1.0"))


def encrypted_docx() -> bytes:
    """A password-protected OOXML package: an OLE file with `EncryptionInfo` and `EncryptedPackage`: `encrypted`."""
    return _ole(("EncryptionInfo", "EncryptedPackage"))


# --- E-mail (§5) ----------------------------------------------------------------------------------------------------

MAIL_SUBJECT = "Kallelse till sammanträde med byggnadsnämnden"
MAIL_BODY = (
    "Hej,\n\nHärmed kallas ledamöterna till sammanträde med byggnadsnämnden den 12 november i Stadshuset.\n\n"
    "Protokollet från förra sammanträdet finns som bilaga.\n\nMed vänliga hälsningar\nNämndsekreteraren\n"
)
MAIL_HTML = (
    "<html><body><p>Hej,</p><p>Härmed kallas ledamöterna till sammanträde med byggnadsnämnden den 12 november i"
    " Stadshuset.</p><p>Protokollet från förra sammanträdet finns som bilaga.</p>"
    '<p>Med vänliga hälsningar<br>Nämndsekreteraren</p><img src="cid:logo@kommun.example.org"></body></html>'
)
MAIL_DATE = "Fri, 30 Oct 2026 08:00:00 +0100"
MAIL_PDF_TEXT = "Protokoll fran byggnadsnamndens sammantrade den 15 oktober."
FORWARDED_SUBJECT = "Yttrande om detaljplan för Ön"
FORWARDED_PDF_TEXT = "Yttrande fran miljo- och halsoskyddsnamnden."
INNER_SUBJECT = "Underlag till yttrandet"
INNER_PDF_TEXT = "Karta over planomradet pa On."


def _attachment_pdf(text: str) -> bytes:
    return _pdf([b"<< /Type /Catalog /Pages 2 0 R >>", *_text_page_objects(text)])


def _logo_png() -> bytes:
    """A small inline image (a signature logo): under 50 KB and referenced from the HTML body, so it is dropped."""
    buffer = io.BytesIO()
    Image.new("RGB", (16, 16), (0, 90, 160)).save(buffer, format="PNG")
    return buffer.getvalue()


def _mime_message(
    subject: str, body: str, attachments: list[tuple[str, str, bytes]], html: str | None = None, logo: bool = False
):
    message = EmailMessage(policy=email_policy.SMTP)
    message["From"] = "Nämndsekreteraren <registrator@example.org>"
    message["To"] = "Byggnadsnämnden <namnd@example.org>"
    message["Cc"] = "Stadsarkivet <arkiv@example.org>"
    message["Subject"] = subject
    message["Date"] = MAIL_DATE
    message["Message-ID"] = "<kallelse-2026-10-30@example.org>"
    message.set_content(body)
    if html is not None:
        message.add_alternative(html, subtype="html")
        if logo:
            message.get_payload()[1].add_related(
                _logo_png(), maintype="image", subtype="png", cid="<logo@kommun.example.org>", filename="logo.png"
            )
    for name, media_type, data in attachments:
        if media_type == "message/rfc822":
            message.add_attachment(message_from_bytes(data, policy=email_policy.default), filename=name)
        else:
            maintype, subtype = media_type.split("/")
            message.add_attachment(data, maintype=maintype, subtype=subtype, filename=name)
    return message


def _message_bytes(message: EmailMessage, name: str) -> bytes:
    """The message with fixed MIME boundaries instead of random ones, so every run writes the same bytes."""
    for number, part in enumerate(p for p in message.walk() if p.is_multipart()):
        part.set_boundary(f"=_{name}_{number}")
    return message.as_bytes()


def mail_eml() -> bytes:
    """An e-mail with a plain and an HTML body, an inline logo (dropped), a PDF attachment, an attached e-mail that
    has a PDF and an e-mail of its own attached (the worker's depth rule), and a reference attachment."""
    inner = _mime_message(
        INNER_SUBJECT, "Kartan bifogas.\n", [("karta.pdf", "application/pdf", _attachment_pdf(INNER_PDF_TEXT))]
    )
    forwarded = _mime_message(
        FORWARDED_SUBJECT,
        "Yttrandet bifogas.\n",
        [
            ("yttrande.pdf", "application/pdf", _attachment_pdf(FORWARDED_PDF_TEXT)),
            ("underlag.eml", "message/rfc822", _message_bytes(inner, "underlag")),
        ],
    )
    message = _mime_message(
        MAIL_SUBJECT,
        MAIL_BODY,
        [
            ("Protokoll 2026-10-15.pdf", "application/pdf", _attachment_pdf(MAIL_PDF_TEXT)),
            ("Vidarebefordrat.eml", "message/rfc822", _message_bytes(forwarded, "vidarebefordrat")),
        ],
        html=MAIL_HTML,
        logo=True,
    )
    reference = message.__class__(policy=message.policy)
    reference["Content-Type"] = 'message/external-body; access-type=URL; URL="https://example.org/handling.pdf"'
    reference.add_header("Content-Disposition", "attachment", filename="handling.pdf")
    phantom = message.__class__(policy=message.policy)
    phantom["Content-Type"] = "application/pdf"
    phantom.set_payload("")
    reference.set_payload([phantom])
    message.attach(reference)
    return _message_bytes(message, "kallelse")


# A minimal Compound File Binary writer (MS-CFB, version 3: 512-byte sectors, a mini stream for streams under 4 KiB),
# enough for Outlook messages (MS-OXMSG). Only the fixtures use it; the parser reads with olefile through python-oxmsg.
_FREESECT, _ENDOFCHAIN, _FATSECT, _NOSTREAM = 0xFFFFFFFF, 0xFFFFFFFE, 0xFFFFFFFD, 0xFFFFFFFF
_SECTOR, _MINI_SECTOR, _MINI_CUTOFF = 512, 64, 4096
OUTLOOK_CLSID = "00020D0B-0000-0000-C000-000000000046"


def _cfb(root: dict, clsid: str | None = None) -> bytes:
    """A compound file from a tree: a dict is a storage (name -> child), bytes a stream."""
    entries: list[dict] = []

    def add(name: str, kind: int, data: bytes | None) -> int:
        entries.append(
            {
                "name": name,
                "type": kind,
                "data": data,
                "left": _NOSTREAM,
                "right": _NOSTREAM,
                "child": _NOSTREAM,
                "start": _ENDOFCHAIN,
                "size": 0,
            }
        )
        return len(entries) - 1

    def tree(items: list[tuple[str, int]]) -> int:
        if not items:
            return _NOSTREAM
        middle = len(items) // 2
        index = items[middle][1]
        entries[index]["left"] = tree(items[:middle])
        entries[index]["right"] = tree(items[middle + 1 :])
        return index

    def walk(storage: dict, index: int) -> None:
        kids = []
        for name, child in storage.items():
            kid = add(name, 1 if isinstance(child, dict) else 2, None if isinstance(child, dict) else child)
            kids.append((name, kid))
            if isinstance(child, dict):
                walk(child, kid)
        kids.sort(key=lambda k: (len(k[0]), k[0].upper()))
        entries[index]["child"] = tree(kids)

    add("Root Entry", 5, None)
    walk(root, 0)

    mini, minifat = bytearray(), []
    for entry in entries:
        data = entry["data"]
        if entry["type"] == 2 and len(data) < _MINI_CUTOFF:
            entry["size"] = len(data)
            if data:
                count = math.ceil(len(data) / _MINI_SECTOR)
                entry["start"] = len(mini) // _MINI_SECTOR
                minifat += [entry["start"] + i + 1 for i in range(count - 1)] + [_ENDOFCHAIN]
                mini += data.ljust(count * _MINI_SECTOR, b"\0")

    sectors: list[bytes] = []
    fat: list[int] = []

    def alloc(data: bytes) -> int:
        count = max(1, math.ceil(len(data) / _SECTOR))
        start = len(sectors)
        for i in range(count):
            sectors.append(data[i * _SECTOR : (i + 1) * _SECTOR].ljust(_SECTOR, b"\0"))
            fat.append(start + i + 1 if i < count - 1 else _ENDOFCHAIN)
        return start

    for entry in entries:
        if entry["type"] == 2 and len(entry["data"]) >= _MINI_CUTOFF:
            entry["start"], entry["size"] = alloc(entry["data"]), len(entry["data"])
    if mini:
        entries[0]["start"], entries[0]["size"] = alloc(bytes(mini)), len(mini)
    minifat_start, minifat_sectors = _ENDOFCHAIN, 0
    if minifat:
        table = struct.pack(f"<{len(minifat)}I", *minifat)
        minifat_sectors = math.ceil(len(table) / _SECTOR)
        minifat_start = alloc(table.ljust(minifat_sectors * _SECTOR, b"\xff"))

    directory = bytearray()
    for i, entry in enumerate(entries):
        encoded = (entry["name"] + "\0").encode("utf-16-le")
        entry_clsid = uuid.UUID(clsid).bytes_le if i == 0 and clsid else bytes(16)
        directory += (
            encoded.ljust(64, b"\0")
            + struct.pack("<HBBIII", len(encoded), entry["type"], 1, entry["left"], entry["right"], entry["child"])
            + entry_clsid
            + struct.pack("<IQQIQ", 0, 0, 0, entry["start"], entry["size"])
        )
    while len(directory) % _SECTOR:
        directory += bytes(64) + struct.pack("<HBBIII", 0, 0, 0, _NOSTREAM, _NOSTREAM, _NOSTREAM) + bytes(48)
    directory_start = alloc(bytes(directory))

    fat_sectors = 1
    while len(fat) + fat_sectors > fat_sectors * (_SECTOR // 4):
        fat_sectors += 1
    fat_start = len(sectors)
    fat += [_FATSECT] * fat_sectors
    fat += [_FREESECT] * (fat_sectors * (_SECTOR // 4) - len(fat))
    table = struct.pack(f"<{len(fat)}I", *fat)
    sectors += [table[i * _SECTOR : (i + 1) * _SECTOR] for i in range(fat_sectors)]

    difat = [fat_start + i for i in range(fat_sectors)] + [_FREESECT] * (109 - fat_sectors)
    header = (
        bytes.fromhex("d0cf11e0a1b11ae1")
        + bytes(16)
        + struct.pack("<HHHHH", 0x3E, 3, 0xFFFE, 9, 6)
        + bytes(6)
        + struct.pack(
            "<IIIIIIIII",
            0,
            fat_sectors,
            directory_start,
            0,
            _MINI_CUTOFF,
            minifat_start,
            minifat_sectors,
            _ENDOFCHAIN,
            0,
        )
        + struct.pack("<109I", *difat)
    )
    return header + b"".join(sectors)


# MAPI property types and the MS-OXMSG property stream.
_PT_LONG, _PT_BOOLEAN, _PT_SYSTIME, _PT_UNICODE, _PT_BINARY, _PT_OBJECT = 0x3, 0xB, 0x40, 0x1F, 0x102, 0xD
_FILETIME_2026_10_30 = (
    int((datetime(2026, 10, 30, 7, tzinfo=UTC) - datetime(1601, 1, 1, tzinfo=UTC)).total_seconds()) * 10**7
)


def _properties(header: bytes, props: list[tuple[int, int, object]]) -> dict:
    """`__properties_version1.0` after `header`, and the value streams of the variable-length properties."""
    stream, out = bytearray(header), {}
    for pid, ptype, value in props:
        tag = struct.pack("<I", (pid << 16) | ptype) + struct.pack("<I", 6)
        if ptype == _PT_LONG:
            stream += tag + struct.pack("<II", value, 0)
        elif ptype == _PT_BOOLEAN:
            stream += tag + struct.pack("<HHI", 1 if value else 0, 0, 0)
        elif ptype == _PT_SYSTIME:
            stream += tag + struct.pack("<Q", value)
        elif ptype == _PT_OBJECT:
            stream += tag + struct.pack("<II", 0xFFFFFFFF, 0)
            out[f"__substg1.0_{pid:04X}{ptype:04X}"] = value
        else:
            data = value.encode("utf-16-le") if ptype == _PT_UNICODE else value
            stream += tag + struct.pack("<II", len(data) + (2 if ptype == _PT_UNICODE else 0), 0)
            out[f"__substg1.0_{pid:04X}{ptype:04X}"] = data
    return {"__properties_version1.0": bytes(stream), **out}


def _msg_storage(subject: str, body: str, html: str | None, attachments: list[dict], embedded: bool) -> dict:
    """The storages and streams of one Outlook message: its properties, two recipients and its attachments, each
    attachment a dict of `method`, `name`, `mime`, `data` (bytes, or a message storage for an embedded message),
    `content_id` and `hidden`."""
    recipients = [("Byggnadsnämnden", "namnd@example.org", 1), ("Stadsarkivet", "arkiv@example.org", 2)]
    counts = struct.pack("<IIII", len(recipients), len(attachments), len(recipients), len(attachments))
    header = bytes(8) + counts + (b"" if embedded else bytes(8))
    props = [
        (0x001A, _PT_UNICODE, "IPM.Note"),
        (0x0037, _PT_UNICODE, subject),
        (0x0039, _PT_SYSTIME, _FILETIME_2026_10_30),
        (0x0C1A, _PT_UNICODE, "Nämndsekreteraren"),
        (0x0C1F, _PT_UNICODE, "registrator@example.org"),
        (0x1000, _PT_UNICODE, body),
        (0x1035, _PT_UNICODE, "<kallelse-2026-10-30@example.org>"),
        (0x3FDE, _PT_LONG, 65001),
    ]
    if html is not None:
        props.append((0x1013, _PT_BINARY, html.encode("utf-8")))
    storage = _properties(header, props)
    if not embedded:
        storage["__nameid_version1.0"] = {
            "__substg1.0_00020102": b"",
            "__substg1.0_00030102": b"",
            "__substg1.0_00040102": b"",
        }
    for i, (name, address, kind) in enumerate(recipients):
        storage[f"__recip_version1.0_#{i:08X}"] = _properties(
            bytes(8), [(0x0C15, _PT_LONG, kind), (0x3001, _PT_UNICODE, name), (0x39FE, _PT_UNICODE, address)]
        )
    for i, attachment in enumerate(attachments):
        props = [(0x3705, _PT_LONG, attachment["method"]), (0x3707, _PT_UNICODE, attachment["name"])]
        if attachment.get("mime"):
            props.append((0x370E, _PT_UNICODE, attachment["mime"]))
        if attachment.get("content_id"):
            props.append((0x3712, _PT_UNICODE, attachment["content_id"]))
        if attachment.get("hidden"):
            props.append((0x7FFE, _PT_BOOLEAN, True))
        data = attachment.get("data")
        if isinstance(data, dict):
            props.append((0x3701, _PT_OBJECT, data))
        elif data is not None:
            props.append((0x3701, _PT_BINARY, data))
        storage[f"__attach_version1.0_#{i:08X}"] = _properties(bytes(8), props)
    return storage


def mail_msg() -> bytes:
    """An Outlook message: a plain and an HTML body, a PDF attachment, a hidden inline logo referenced from the HTML
    (dropped), a reference attachment (a link, no bytes) and an embedded message with a PDF of its own."""
    forwarded = _msg_storage(
        FORWARDED_SUBJECT,
        "Yttrandet bifogas.\n",
        None,
        [{"method": 1, "name": "yttrande.pdf", "mime": "application/pdf", "data": _attachment_pdf(FORWARDED_PDF_TEXT)}],
        embedded=True,
    )
    attachments = [
        {
            "method": 1,
            "name": "Protokoll 2026-10-15.pdf",
            "mime": "application/pdf",
            "data": _attachment_pdf(MAIL_PDF_TEXT),
        },
        {
            "method": 1,
            "name": "logo.png",
            "mime": "image/png",
            "data": _logo_png(),
            "content_id": "logo@kommun.example.org",
            "hidden": True,
        },
        {"method": 4, "name": "handling.pdf", "mime": "application/pdf"},
        {"method": 5, "name": FORWARDED_SUBJECT, "data": forwarded},
    ]
    return _cfb(_msg_storage(MAIL_SUBJECT, MAIL_BODY, MAIL_HTML, attachments, embedded=False), OUTLOOK_CLSID)


# --- OCR acceptance sample (§9.3) -----------------------------------------------------------------------------------

OCR_SAMPLE_TEXT = (
    "Kommunstyrelsens arbetsutskott sammanträdde i Stadshuset den 4 februari.",
    "Närvarande ledamöter: ordföranden, vice ordföranden och tre ersättare.",
    "Ärendet gäller försäljning av tomtmark på Ön och i Röbäck.",
    "Förvaltningen föreslår att köpeskillingen bestäms till 1 250 kronor per kvadratmeter.",
    "Yttrande från miljö- och hälsoskyddsnämnden har inkommit och biläggs handlingarna.",
    "Beslutet får överklagas till förvaltningsrätten inom tre veckor från tillkännagivandet.",
    "Arbetsutskottet återremitterar ärendet för komplettering av kartmaterialet.",
    "Sammanträdet förklaras avslutat och protokollet justeras på måndag.",
    "Mötet behandlade även äldreomsorgens bemanning under sommaren.",
    "Skolförvaltningen redovisar läget för förskolorna på Ålidhem och Ersboda.",
)
OCR_FONTS = (b"Helvetica", b"Times-Roman", b"Courier")
OCR_SAMPLE_PAGES = 20
OCR_LINE_CHARS = 55


def _ocr_page(index: int):
    rng = random.Random(9000 + index)  # noqa: S311 (fixture variation, not security)
    sentences = [OCR_SAMPLE_TEXT[(index + i) % len(OCR_SAMPLE_TEXT)] for i in range(6)]
    # Wrapped so that the widest font (Courier at 13 pt) stays inside the page.
    lines = [line for sentence in sentences for line in textwrap.wrap(sentence, OCR_LINE_CHARS)]
    font = OCR_FONTS[index % len(OCR_FONTS)]
    size = (595, 842)
    pdf = pdfium.PdfDocument.new()
    page = pdf.new_page(*size)
    text_size = 10 + index % 4
    y = size[1] - 80
    for line in lines:
        _draw(pdf, page, line, 56, y, text_size, font)
        y -= text_size * 2.2
    page.gen_content()
    dpi = 200
    image = page.render(scale=dpi / 72, grayscale=True).to_pil()
    pdf.close()
    angle = rng.uniform(1.0, 3.0) * rng.choice((-1, 1))
    image = image.rotate(angle, resample=Image.Resampling.BICUBIC, expand=False, fillcolor=255)
    if index % 3 == 1:
        image = image.filter(ImageFilter.GaussianBlur(0.6))
    image = _noise(image, 9100 + index, share=600 + 200 * (index % 3))
    buffer = io.BytesIO()
    image.save(buffer, format="JPEG", quality=55 + 5 * (index % 4), dpi=(dpi, dpi))
    return buffer.getvalue(), "\n".join(lines) + "\n"


def ocr_sample(out: Path) -> list[Path]:
    """Writes `page-NN.jpg` and its ground truth `page-NN.txt` for each synthetic "print-scanned" page: Helvetica,
    Times and Courier (typewriter) at 10 to 13 pt, 200 dpi, 1 to 3° skew, seeded speckle, some blur, JPEG quality 55
    to 70."""
    out.mkdir(parents=True, exist_ok=True)
    images = []
    for index in range(OCR_SAMPLE_PAGES):
        image, truth = _ocr_page(index)
        path = out / f"page-{index + 1:02d}.jpg"
        path.write_bytes(image)
        path.with_suffix(".txt").write_text(truth, encoding="utf-8")
        images.append(path)
    return images


FIXTURES = {
    "text-layer.pdf": text_layer_pdf,
    "scanned.pdf": scanned_pdf,
    "corrupt.pdf": corrupt_pdf,
    "legacy.doc": legacy_doc,
    "legacy.rtf": legacy_rtf,
    "legacy.msg": legacy_msg,
    "message.eml": message_eml,
    "mail.eml": mail_eml,
    "mail.msg": mail_msg,
    "encrypted.docx": encrypted_docx,
    "text.docx": text_docx,
    "slides.pptx": slides_pptx,
    "sheets.xlsx": sheets_xlsx,
    "text.odt": text_odt,
    "sheets.ods": sheets_ods,
    "slides.odp": slides_odp,
    "scan.png": scan_png,
    "scan.jpg": scan_jpeg,
    "frames.tiff": frames_tiff,
    "macro.docm": macro_docm,
    "macro.xlsm": macro_xlsm,
    "macro.pptm": macro_pptm,
    "bomb.docx": bomb_docx,
    "xxe.docx": xxe_docx,
    "xxe.odt": xxe_odt,
    "archive.zip": archive_zip,
    "huge.png": huge_png,
    "javascript.pdf": javascript_pdf,
    "attachment.pdf": attachment_pdf,
}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", type=Path, default=OUT)
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    for name, make in FIXTURES.items():
        data = make()
        (args.out / name).write_bytes(data)
        print(f"{name}: {len(data)} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
