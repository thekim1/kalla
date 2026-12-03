"""E-mail (parser design §5): the attachment splitter and the message's metadata. Imported only in slot processes.

Docling's e-mail backend converts the body (`convert._run_email`) but never returns attachment contents, so this module
reads the same input once more, before Docling does:

- **`.eml`**: the stdlib `email` package with `policy.default`. Every leaf part that is an attachment (its disposition)
  or has a file name, and is not the body, is returned with its bytes after transfer decoding. An attached message
  (`message/rfc822`) is returned whole as its bytes and not opened here: the worker sends it back as a document of its
  own. A `message/external-body` part is a reference attachment, listed with `skipped: "reference"` and no bytes.
- **`.msg`**: python-oxmsg. An attachment by value gives its `PidTagAttachDataBinary`; an embedded message
  (`afEmbeddedMessage`) is rebuilt as RFC 822 bytes, with its own attachments, at most `MAX_EMBEDDED_MESSAGES` per
  file (the rest `skipped: "limit"`); an attachment by reference (`afByReference*`, `afByWebReference`) is
  `skipped: "reference"`. python-oxmsg 0.0.2 reads neither embedded messages nor references itself
  (`Attachment.file_bytes` is None for both; to-verify #189), so the embedded message's storage
  (`__substg1.0_3701000D`) is read here with python-oxmsg's own `Message` on a 24-byte properties header (MS-OXMSG
  2.4.1.2). An OLE object attachment (`afStorage`, an object embedded in an RTF body) is not a file and is not listed.

Inline images referenced from the HTML body (`cid:`) and smaller than `INLINE_IMAGE_MAX_BYTES` are dropped (logos,
signatures). The limits of §5.3 raise `limit_exceeded` (`attachments`, `attachment_bytes`, `mime_depth`). Names are
data only (`safe_name`): attachment bytes are written to `<job>/att/<index>`, never to a path made from a name, and no
name is logged.
"""

from __future__ import annotations

import email
import functools
import hashlib
import re
import unicodedata
from dataclasses import dataclass, field
from datetime import datetime
from email import policy
from email.message import EmailMessage, Message
from email.utils import format_datetime, formataddr
from pathlib import Path
from typing import Any, Literal

from oxmsg import Message as OxMessage
from oxmsg.domain import constants as c
from oxmsg.properties import Properties

from ume_parser import limits, sniff
from ume_parser.errors import ParserError

MAX_MIME_DEPTH = limits.MAX_MIME_DEPTH
MAX_EMBEDDED_MESSAGES = limits.MAX_EMBEDDED_MESSAGES
INLINE_IMAGE_MAX_BYTES = 50 * 1024
NAME_MAX_CHARS = 200

# PidTagAttachMethod (MS-OXCMSG 2.2.2.9).
_AF_NONE, _AF_BY_VALUE, _AF_EMBEDDED_MESSAGE, _AF_STORAGE = 0, 1, 5, 6
_AF_REFERENCES = frozenset({2, 3, 4, 7})  # afByReference, afByReferenceResolve, afByReferenceOnly, afByWebReference
_EMBEDDED_STORAGE = "__substg1.0_3701000D"
_EMBEDDED_HDR_OFFSET = 24  # the properties header of an embedded message's storage (MS-OXMSG 2.4.1.2)
_RECIPIENT_CC, _RECIPIENT_BCC = 2, 3
_CID = re.compile(r"""cid:([^"'\s>)]+)""", re.IGNORECASE)
_PATH_SEPARATORS = re.compile(r"[\\/]")
# Bidirectional and other format controls are stripped with the control characters: they can make a name read as
# another (an `exe.pdf` written right to left).
_STRIPPED_CATEGORIES = frozenset({"Cc", "Cf"})
_GENERATOR_POLICY = policy.default.clone(linesep="\r\n")

Kind = Literal["file", "message"]


@dataclass
class Attachment:
    """One attachment in the message's order; `data` is None when it is skipped."""

    name: str | None
    media_type_declared: str | None
    kind: Kind
    data: bytes | None
    skipped: str | None = None


@dataclass
class Split:
    """The message's metadata (`email` in the result) and its attachments as written to the job directory."""

    email: dict[str, Any]
    header_text: str
    attachments: list[dict[str, Any]] = field(default_factory=list)
    body: Path | None = None  # what Docling converts: an `.eml` without its attachments; None for `.msg`


def safe_name(raw: str | None, index: int) -> str:
    """A name that is data only (§5.2): NFC, without path components, control or format characters and `..`, at most
    `NAME_MAX_CHARS` characters; `attachment-<index>` when nothing is left."""
    name = unicodedata.normalize("NFC", raw or "")
    name = _PATH_SEPARATORS.split(name)[-1]
    name = "".join(ch for ch in name if unicodedata.category(ch) not in _STRIPPED_CATEGORIES)
    while ".." in name:
        name = name.replace("..", "")
    name = name.strip()[:NAME_MAX_CHARS].strip()
    return name or f"attachment-{index}"


def _one_line(value: str) -> str:
    return " ".join(value.split())


class _Budget:
    """The limits of §5.3 across one message: attachment count and bytes, rebuilt embedded messages."""

    def __init__(self, input_bytes: int) -> None:
        self.max_bytes = min(int(limits.ATTACHMENT_BYTES_PER_INPUT_BYTE * input_bytes), limits.MAX_ATTACHMENT_BYTES)
        self.count = 0
        self.bytes = 0
        self.embedded = 0

    def add(self, attachment: Attachment) -> Attachment:
        self.count += 1
        if self.count > limits.MAX_ATTACHMENTS:
            raise ParserError("limit_exceeded", limit="attachments")
        self.bytes += len(attachment.data or b"")
        if self.bytes > self.max_bytes:
            raise ParserError("limit_exceeded", limit="attachment_bytes")
        return attachment


# --- .eml -----------------------------------------------------------------------------------------------------------


def _parse_eml(data: bytes) -> EmailMessage:
    try:
        return email.message_from_bytes(data, policy=policy.default)  # type: ignore[return-value]
    except RecursionError:
        raise ParserError("limit_exceeded", limit="mime_depth") from None
    except Exception:  # the parser is lenient; anything it still raises is an unreadable message
        raise ParserError("corrupt") from None


def _html_cids(message: Message) -> set[str]:
    """The Content-IDs the message's HTML parts refer to (`cid:`), lower case."""
    cids: set[str] = set()
    for part in message.walk():
        if part.get_content_type() == "text/html" and not part.is_multipart():
            payload = part.get_payload(decode=True) or b""
            text = payload.decode(part.get_content_charset() or "utf-8", errors="replace")
            cids.update(m.lower() for m in _CID.findall(text))
    return cids


def _content_id(value: object) -> str | None:
    if value is None:
        return None
    return str(value).strip().strip("<>").strip().lower() or None


def _message_bytes(part: Message) -> bytes:
    """The attached message of a `message/rfc822` part, serialised as RFC 822 bytes."""
    payload = part.get_payload()
    inner = payload[0] if isinstance(payload, list) and payload else None
    if not isinstance(inner, Message):
        return part.get_payload(decode=True) or b""
    return inner.as_bytes(policy=_GENERATOR_POLICY)


def _eml_attachments(message: EmailMessage, budget: _Budget) -> list[Attachment]:
    body_ids = set()
    for preference in (("html",), ("plain",)):
        body = message.get_body(preferencelist=preference)
        if body is not None:
            body_ids.add(id(body))
    cids = _html_cids(message)
    found: list[Attachment] = []
    taken: set[int] = set()

    def take(part: Message, attachment: Attachment) -> None:
        found.append(budget.add(attachment))
        taken.add(id(part))

    def visit(part: Message, depth: int) -> None:
        if depth > MAX_MIME_DEPTH:
            raise ParserError("limit_exceeded", limit="mime_depth")
        content_type = part.get_content_type()
        filename = part.get_filename()
        if content_type == "message/rfc822" and part is not message:
            take(part, Attachment(filename, content_type, "message", _message_bytes(part)))
            return
        if content_type == "message/external-body":
            take(part, Attachment(filename, content_type, "file", None, skipped="reference"))
            return
        if part.is_multipart():
            subparts = list(part.get_payload())
            for sub in subparts:
                visit(sub, depth + 1)
            # The body Docling reads keeps no attachment: its parser would read an attached message's text as body.
            part.set_payload([sub for sub in subparts if id(sub) not in taken])
            return
        if id(part) in body_ids:
            return
        if part.get_content_disposition() != "attachment" and not filename:
            return
        data = part.get_payload(decode=True) or b""
        if (
            part.get_content_maintype() == "image"
            and len(data) < INLINE_IMAGE_MAX_BYTES
            and _content_id(part.get("Content-ID")) in cids
        ):
            return
        take(part, Attachment(filename, content_type, "file", data))

    try:
        visit(message, 0)
    except RecursionError:
        raise ParserError("limit_exceeded", limit="mime_depth") from None
    return found


# --- .msg -----------------------------------------------------------------------------------------------------------


class _EmbeddedMessage(OxMessage):
    """A message embedded in an attachment's storage: python-oxmsg's `Message` on the 24-byte header."""

    @functools.cached_property
    def properties(self) -> Properties:  # type: ignore[override]
        return Properties(self._storage, properties_header_offset=_EMBEDDED_HDR_OFFSET)


def _load_msg(data: bytes) -> OxMessage:
    try:
        return OxMessage.load(data)
    except RecursionError:
        raise ParserError("limit_exceeded", limit="mime_depth") from None
    except Exception:  # olefile and python-oxmsg raise many types on a damaged file
        raise ParserError("corrupt") from None


def _msg_headers(msg: OxMessage) -> EmailMessage:
    """The message's headers as an RFC 822 message without a body: what `email` metadata is read from."""
    out = EmailMessage()
    props = msg.properties
    headers = {
        "Subject": msg.subject,
        "From": msg.sender,
        "Message-ID": props.str_prop_value(c.PID_INTERNET_MESSAGE_ID),
        "In-Reply-To": props.str_prop_value(c.PID_IN_REPLY_TO_ID),
    }
    grouped: dict[str, list[str]] = {}
    for recipient in msg.recipients:
        address = formataddr((_one_line(recipient.name or ""), _one_line(recipient.email_address or "")))
        if not address:
            continue
        kind = recipient.properties.int_prop_value(c.PID_RECIPIENT_TYPE)
        header = "Cc" if kind == _RECIPIENT_CC else "Bcc" if kind == _RECIPIENT_BCC else "To"
        grouped.setdefault(header, []).append(address)
    for name, value in [*headers.items(), *((k, ", ".join(v)) for k, v in grouped.items())]:
        if value:
            try:
                out[name] = _one_line(value)
            except Exception:  # noqa: S112 (a header the stdlib refuses is left out, never quoted)
                continue
    sent = msg.sent_date
    if isinstance(sent, datetime):
        out["Date"] = format_datetime(sent)
    return out


def _embedded(attachment: Any) -> _EmbeddedMessage | None:
    storage = next((s for s in attachment._storage.storages if s.name == _EMBEDDED_STORAGE), None)
    return _EmbeddedMessage(storage) if storage is not None else None


def _rebuild(msg: OxMessage, budget: _Budget) -> bytes:
    """An embedded message as RFC 822 bytes: its headers, bodies and attachments (embedded ones rebuilt in turn,
    within the budget; references as `message/external-body`)."""
    out = _msg_headers(msg)
    plain, html = msg.body, msg.html_body
    if plain:
        out.set_content(plain)
        if html:
            out.add_alternative(html, subtype="html")
    elif html:
        out.set_content(html, subtype="html")
    else:
        out.set_content("")
    for attachment in _msg_attachments(msg, budget, count=False):
        name = attachment.name
        if attachment.skipped == "reference":
            part = EmailMessage()
            part["Content-Type"] = "message/external-body; access-type=x-reference"
            if name:
                part.add_header("Content-Disposition", "attachment", filename=_one_line(name))
            phantom = EmailMessage()
            phantom["Content-Type"] = attachment.media_type_declared or "application/octet-stream"
            phantom.set_payload("")
            part.set_payload([phantom])
            if out.get_content_type() != "multipart/mixed":
                out.make_mixed()
            out.attach(part)
        elif attachment.data is not None and attachment.kind == "message":
            inner = email.message_from_bytes(attachment.data, policy=policy.default)
            out.add_attachment(inner, filename=_one_line(name) if name else None)
        elif attachment.data is not None:
            maintype, _, subtype = (attachment.media_type_declared or "application/octet-stream").partition("/")
            out.add_attachment(
                attachment.data,
                maintype=maintype or "application",
                subtype=subtype or "octet-stream",
                filename=_one_line(name) if name else None,
            )
    _fixed_boundaries(out)
    return out.as_bytes(policy=_GENERATOR_POLICY)


def _fixed_boundaries(message: EmailMessage) -> None:
    """Boundaries from the content instead of random ones, so the same `.msg` gives the same bytes (and SHA-256) every
    time. `=_` cannot occur in base64 or quoted-printable text."""
    digest = hashlib.sha256()
    for part in message.walk():
        if not part.is_multipart():
            payload = part.get_payload()
            digest.update(payload.encode("utf-8", "surrogateescape") if isinstance(payload, str) else b"")
    for number, part in enumerate(p for p in message.walk() if p.is_multipart()):
        part.set_boundary(f"=_kalla_{number}_{digest.hexdigest()[:24]}")


def _msg_attachments(msg: OxMessage, budget: _Budget, *, count: bool = True) -> list[Attachment]:
    """The attachments of `msg`. `count` is False for the attachments of an embedded message: they travel inside its
    bytes and are counted when the worker sends that message back."""
    html = msg.html_body or ""
    cids = {m.lower() for m in _CID.findall(html)}
    found: list[Attachment] = []
    for attachment in msg.attachments:
        props = attachment.properties
        method = props.int_prop_value(c.PID_ATTACH_METHOD) or _AF_NONE
        name = (
            attachment.file_name
            or props.str_prop_value(c.PID_ATTACH_FILENAME)
            or props.str_prop_value(c.PID_DISPLAY_NAME)
        )
        if method == _AF_EMBEDDED_MESSAGE:
            embedded = _embedded(attachment)
            if embedded is None:
                continue
            if budget.embedded >= MAX_EMBEDDED_MESSAGES:
                item = Attachment(name, "message/rfc822", "message", None, skipped="limit")
            else:
                budget.embedded += 1
                item = Attachment(name, "message/rfc822", "message", _rebuild(embedded, budget))
        elif method in _AF_REFERENCES:
            item = Attachment(name, attachment.mime_type, "file", None, skipped="reference")
        elif method == _AF_BY_VALUE:
            data = attachment.file_bytes or b""
            mime_type = attachment.mime_type or "application/octet-stream"
            content_id = _content_id(props.str_prop_value(c.PID_ATTACH_CONTENT_ID))
            if mime_type.startswith("image/") and len(data) < INLINE_IMAGE_MAX_BYTES and content_id in cids:
                continue
            item = Attachment(name, mime_type, "file", data)
        else:  # afNone, afStorage (an OLE object of an RTF body): not a file
            continue
        found.append(budget.add(item) if count else item)
    return found


# --- Metadata -------------------------------------------------------------------------------------------------------


def _header(message: Message, name: str) -> Any:
    try:
        return message[name]
    except Exception:  # a header policy.default cannot parse is treated as absent
        return None


def _addresses(message: Message, name: str) -> list[str]:
    header = _header(message, name)
    if header is None:
        return []
    try:
        return [_one_line(str(a)) for a in header.addresses if str(a)]
    except Exception:
        return [_one_line(str(header))] if str(header).strip() else []


def _metadata(message: Message) -> tuple[dict[str, Any], str]:
    """`email` (§5.2) and the `email_header` block's text: the subject and the date, nothing else."""
    subject_header = _header(message, "Subject")
    subject = _one_line(str(subject_header)) if subject_header is not None else ""
    date_header = _header(message, "Date")
    date = getattr(date_header, "datetime", None) if date_header is not None else None
    senders = _addresses(message, "From")
    meta = {
        "subject": subject or None,
        "date": date.isoformat() if isinstance(date, datetime) else None,
        "from": ", ".join(senders) or None,
        "to": _addresses(message, "To"),
        "cc": _addresses(message, "Cc"),
        "message_id": _one_line(str(_header(message, "Message-ID") or "")) or None,
        "in_reply_to": _one_line(str(_header(message, "In-Reply-To") or "")) or None,
    }
    header_text = "\n".join(
        line for line in (subject, date.strftime("%Y-%m-%d %H:%M") if isinstance(date, datetime) else "") if line
    )
    return meta, header_text


# --- Entry point ----------------------------------------------------------------------------------------------------


def _write(attachments: list[Attachment], target: Path) -> list[dict[str, Any]]:
    """Writes each attachment's bytes to `target/<index>` and returns `attachments[]` (§5.2)."""
    target.mkdir(parents=True, exist_ok=True)
    out = []
    for index, attachment in enumerate(attachments, start=1):
        entry: dict[str, Any] = {
            "index": index,
            "name": safe_name(attachment.name, index),
            "media_type_declared": attachment.media_type_declared,
            "media_type_sniffed": None,
            "bytes": None,
            "sha256": None,
            "kind": attachment.kind,
            "part": None,
            "skipped": attachment.skipped,
        }
        if attachment.data is not None and attachment.skipped is None:
            path = target / str(index)
            path.write_bytes(attachment.data)
            entry.update(
                media_type_sniffed=_sniffed(path, attachment.data),
                bytes=len(attachment.data),
                sha256=hashlib.sha256(attachment.data).hexdigest(),
                part=f"att-{index}",
            )
        out.append(entry)
    return out


def _sniffed(path: Path, data: bytes) -> str | None:
    """The attachment's media type by the parser's own sniff, `application/zip` for a zip it does not open, None when
    the sniff names nothing."""
    try:
        sniffed = sniff.sniff_file(path, data[: sniff.HEAD_BYTES])
    except ParserError:
        return None
    return sniffed.media_type or "application/zip"


def split(path: Path, fmt: str, target: Path) -> Split:
    """The message at `path` (`eml` or `msg`): its metadata, its attachments written under `target`, and for `.eml`
    the message without them beside `target` (`body.eml`). A `.msg` goes to Docling as it is: the backend's own RFC 822
    projection carries the attachments' names with no bytes."""
    data = path.read_bytes()
    budget = _Budget(len(data))
    body: Path | None = None
    if fmt == "msg":
        msg = _load_msg(data)
        attachments = _msg_attachments(msg, budget)
        headers: Message = _msg_headers(msg)
    else:
        message = _parse_eml(data)
        attachments = _eml_attachments(message, budget)
        headers = message
        body = target.parent / "body.eml"
        body.write_bytes(message.as_bytes(policy=_GENERATOR_POLICY))
    meta, header_text = _metadata(headers)
    return Split(meta, header_text, _write(attachments, target), body)
