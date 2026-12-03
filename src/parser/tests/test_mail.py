"""E-mail (parser design §5): the attachment splitter, the limits of §5.3, names as data only, and the converted body
with its `email_header` block. Docling's e-mail backend needs no models, so these run outside the image too."""

import email
import hashlib
from email import policy
from email.message import EmailMessage
from pathlib import Path

import pytest

from helpers import fixture_bytes
from scripts import make_fixtures
from ume_parser import convert, limits, mail
from ume_parser.errors import ParserError

ADDRESSES = ("registrator@example.org", "namnd@example.org", "arkiv@example.org")
NAMES = ("Nämndsekreteraren", "Byggnadsnämnden", "Stadsarkivet")


def _split(tmp_path: Path, data: bytes, fmt: str) -> mail.Split:
    source = tmp_path / "input"
    source.write_bytes(data)
    return mail.split(source, fmt, tmp_path / "att")


def _summary(split: mail.Split) -> list[tuple]:
    return [
        (a["index"], a["name"], a["kind"], a["media_type_sniffed"], a["part"], a["skipped"]) for a in split.attachments
    ]


def test_an_eml_gives_its_attachments_and_drops_the_inline_logo(tmp_path):
    split = _split(tmp_path, fixture_bytes("mail.eml"), "eml")

    assert _summary(split) == [
        (1, "Protokoll 2026-10-15.pdf", "file", "application/pdf", "att-1", None),
        (2, "Vidarebefordrat.eml", "message", "message/rfc822", "att-2", None),
        (3, "handling.pdf", "file", None, None, "reference"),
    ]
    pdf = (tmp_path / "att" / "1").read_bytes()
    assert pdf == make_fixtures._attachment_pdf(make_fixtures.MAIL_PDF_TEXT)
    assert split.attachments[0]["sha256"] == hashlib.sha256(pdf).hexdigest()
    assert split.attachments[0]["bytes"] == len(pdf)
    assert sorted(p.name for p in (tmp_path / "att").iterdir()) == ["1", "2"]
    # The attached message is whole: it is a document of its own later, with its own attachments.
    forwarded = email.message_from_bytes((tmp_path / "att" / "2").read_bytes(), policy=policy.default)
    assert str(forwarded["Subject"]) == make_fixtures.FORWARDED_SUBJECT
    assert [p.get_filename() for p in forwarded.iter_attachments()] == ["yttrande.pdf", "underlag.eml"]


def test_the_body_docling_reads_has_no_attachment(tmp_path):
    split = _split(tmp_path, fixture_bytes("mail.eml"), "eml")

    body = email.message_from_bytes(split.body.read_bytes(), policy=policy.default)
    types = [p.get_content_type() for p in body.walk()]
    assert "application/pdf" not in types
    assert "message/rfc822" not in types
    assert "message/external-body" not in types
    assert {"text/plain", "text/html"} <= set(types)


def test_an_msg_gives_its_attachments_and_rebuilds_the_embedded_message(tmp_path):
    split = _split(tmp_path, fixture_bytes("mail.msg"), "msg")

    assert _summary(split) == [
        (1, "Protokoll 2026-10-15.pdf", "file", "application/pdf", "att-1", None),
        (2, "handling.pdf", "file", None, None, "reference"),
        (3, make_fixtures.FORWARDED_SUBJECT, "message", "message/rfc822", "att-3", None),
    ]
    assert (tmp_path / "att" / "1").read_bytes() == make_fixtures._attachment_pdf(make_fixtures.MAIL_PDF_TEXT)
    assert split.body is None
    # python-oxmsg gives no bytes for an embedded message (to-verify #189); the rebuilt one carries its own PDF.
    embedded = email.message_from_bytes((tmp_path / "att" / "3").read_bytes(), policy=policy.default)
    assert str(embedded["Subject"]) == make_fixtures.FORWARDED_SUBJECT
    (attachment,) = embedded.iter_attachments()
    assert attachment.get_filename() == "yttrande.pdf"
    assert attachment.get_content() == make_fixtures._attachment_pdf(make_fixtures.FORWARDED_PDF_TEXT)


@pytest.mark.parametrize(("name", "fmt"), [("mail.eml", "eml"), ("mail.msg", "msg")])
def test_metadata_holds_the_addresses_and_the_header_text_does_not(tmp_path, name, fmt):
    split = _split(tmp_path, fixture_bytes(name), fmt)

    assert split.email["subject"] == make_fixtures.MAIL_SUBJECT
    assert split.email["from"] == "Nämndsekreteraren <registrator@example.org>"
    assert split.email["to"] == ["Byggnadsnämnden <namnd@example.org>"]
    assert split.email["cc"] == ["Stadsarkivet <arkiv@example.org>"]
    assert split.email["message_id"] == "<kallelse-2026-10-30@example.org>"
    assert split.email["date"].startswith("2026-10-30T")
    assert split.header_text.startswith(make_fixtures.MAIL_SUBJECT + "\n2026-10-30 ")
    assert not any(a in split.header_text for a in ADDRESSES + NAMES)


def test_a_rebuilt_message_is_the_same_bytes_every_time(tmp_path):
    (tmp_path / "a").mkdir()
    (tmp_path / "b").mkdir()
    first = _split(tmp_path / "a", fixture_bytes("mail.msg"), "msg").attachments[2]["sha256"]
    assert _split(tmp_path / "b", fixture_bytes("mail.msg"), "msg").attachments[2]["sha256"] == first


def test_the_embedded_message_limit_skips_the_rest(tmp_path, monkeypatch):
    monkeypatch.setattr(mail, "MAX_EMBEDDED_MESSAGES", 0)
    split = _split(tmp_path, fixture_bytes("mail.msg"), "msg")
    assert split.attachments[2]["skipped"] == "limit"
    assert split.attachments[2]["part"] is None


def _with_attachments(count: int) -> bytes:
    message = EmailMessage()
    message["Subject"] = "Många bilagor"
    message.set_content("Se bilagorna.")
    for i in range(count):
        message.add_attachment(f"Bilaga {i}".encode(), maintype="text", subtype="plain", filename=f"bilaga-{i}.txt")
    return message.as_bytes()


def test_one_hundred_attachments_pass_and_one_more_is_refused(tmp_path):
    (tmp_path / "a").mkdir()
    assert len(_split(tmp_path / "a", _with_attachments(100), "eml").attachments) == 100
    (tmp_path / "b").mkdir()
    with pytest.raises(ParserError) as raised:
        _split(tmp_path / "b", _with_attachments(101), "eml")
    assert (raised.value.code, raised.value.limit) == ("limit_exceeded", "attachments")
    assert not (tmp_path / "b" / "att").exists()


def test_attachment_bytes_are_bounded_by_the_input(tmp_path, monkeypatch):
    monkeypatch.setattr(limits, "ATTACHMENT_BYTES_PER_INPUT_BYTE", 0.01)
    with pytest.raises(ParserError) as raised:
        _split(tmp_path, fixture_bytes("mail.eml"), "eml")
    assert (raised.value.code, raised.value.limit) == ("limit_exceeded", "attachment_bytes")


def _nested(depth: int) -> bytes:
    inner = "Content-Type: text/plain\r\n\r\nDjupt.\r\n"
    for level in range(depth):
        boundary = f"b{level}"
        inner = (
            f'Content-Type: multipart/mixed; boundary="{boundary}"\r\n\r\n--{boundary}\r\n{inner}\r\n--{boundary}--\r\n'
        )
    return ("Subject: Djup\r\nMIME-Version: 1.0\r\n" + inner).encode()


def test_mime_nesting_is_limited(tmp_path):
    (tmp_path / "ok").mkdir()
    _split(tmp_path / "ok", _nested(limits.MAX_MIME_DEPTH), "eml")
    (tmp_path / "deep").mkdir()
    with pytest.raises(ParserError) as raised:
        _split(tmp_path / "deep", _nested(limits.MAX_MIME_DEPTH + 1), "eml")
    assert (raised.value.code, raised.value.limit) == ("limit_exceeded", "mime_depth")


def test_a_damaged_msg_is_corrupt(tmp_path):
    with pytest.raises(ParserError) as raised:
        _split(tmp_path, fixture_bytes("legacy.msg"), "msg")
    assert raised.value.code == "corrupt"


@pytest.mark.parametrize(
    ("raw", "safe"),
    [
        ("Protokoll.pdf", "Protokoll.pdf"),
        ("../../etc/passwd", "passwd"),
        ("C:\\Users\\x\\rapport.docx", "rapport.docx"),
        ("a..b.pdf", "ab.pdf"),
        ("fil\x00namn\r\n.pdf", "filnamn.pdf"),
        ("rapport\u202egpj.exe", "rapportgpj.exe"),
        ("A\u0308rende.pdf", "Ärende.pdf"),
        ("x" * 300, "x" * 200),
        ("", "attachment-4"),
        (None, "attachment-4"),
        ("..", "attachment-4"),
    ],
)
def test_names_are_data_only(raw, safe):
    assert mail.safe_name(raw, 4) == safe


# --- Conversion -----------------------------------------------------------------------------------------------------


@pytest.fixture(scope="module")
def pipelines(tmp_path_factory):
    return convert.Pipelines(tmp_path_factory.mktemp("models"), 1)


def _convert(tmp_path: Path, pipelines, data: bytes, fmt: str, sniffed: str | None = None) -> dict:
    source = tmp_path / "input"
    source.write_bytes(data)
    options = {"request_id": "mail-1", "file_ext": f".{fmt}", "outputs": {"docling_json": True, "markdown": True}}
    job = {"request_id": "mail-1", "input": str(source), "dir": str(tmp_path), "format": sniffed, "options": options}
    return convert.run_job(job, pipelines)


@pytest.mark.parametrize(("name", "fmt"), [("mail.eml", "eml"), ("mail.msg", "msg")])
def test_an_email_converts_to_a_header_block_and_its_body(tmp_path, pipelines, name, fmt):
    out = _convert(tmp_path, pipelines, fixture_bytes(name), fmt, fmt)

    assert (out["format"], out["status"], out["pipeline"], out["page_count"]) == (fmt, "success", "docling", None)
    header, *body = out["blocks"]
    assert header["kind"] == "email_header"
    assert header["md"].startswith(make_fixtures.MAIL_SUBJECT + "\n2026-10-30 ")
    assert [b["id"] for b in out["blocks"]] == [f"b{i}" for i in range(len(out["blocks"]))]
    text = "\n".join(b["md"] for b in body)
    assert "Härmed kallas ledamöterna" in text
    # Only the body: not the attached message's text, not the attachment list, and no sender or recipient.
    assert "Yttrandet bifogas" not in out["markdown"]
    assert "Protokoll 2026-10-15.pdf" not in out["markdown"]
    for value in (*ADDRESSES, "From:", "To:", "Cc:"):
        assert value not in out["markdown"]
    assert len(out["pages"]) == 1
    assert out["pages"][0]["page"] is None
    assert out["email"]["to"] == ["Byggnadsnämnden <namnd@example.org>"]
    assert [a["index"] for a in out["attachments"]] == [1, 2, 3]
    assert (tmp_path / convert.DOCLING_JSON).exists()


def test_an_html_only_email_is_read_through_the_html_backend(tmp_path, pipelines):
    message = EmailMessage()
    message["From"] = "registrator@example.org"
    message["Subject"] = "Endast HTML"
    message.set_content("<h2>Dagordning</h2><ul><li>Bygglov</li><li>Marklov</li></ul>", subtype="html")
    out = _convert(tmp_path, pipelines, message.as_bytes(), "eml", "eml")

    assert out["blocks"][0]["md"] == "Endast HTML"
    assert "Bygglov" in out["markdown"] and "Marklov" in out["markdown"]
    assert out["attachments"] == []
    assert "registrator@example.org" not in out["markdown"]


def test_other_formats_have_no_email_fields(tmp_path, pipelines):
    out = _convert(tmp_path, pipelines, fixture_bytes("text.docx"), "docx")
    assert (out["email"], out["attachments"]) == (None, None)
