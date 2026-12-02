"""Readers for the code tables the handbook's reference is generated from (admin design §19.2).

Each reader parses one kind of source file: a TypeScript literal (labels.ts, messages.ts, the admin UI's routes), a C#
class of constants with their XML summaries, or a design table. A source whose shape is not what the reader expects is a
`SourceError` naming the file, so the generator stops instead of writing a short or empty table.

Standard library only; imported by generate.py and check.py by path (both run as `python3 -I`).
"""

import html
import re
from dataclasses import dataclass, field
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent


class SourceError(Exception):
    """A source file is missing or has a shape the reader does not know."""

    def __init__(self, source: str, message: str):
        super().__init__(f"{source}: {message}")


def read(rel: str) -> str:
    path = ROOT / rel
    if not path.is_file():
        raise SourceError(rel, "missing")
    return path.read_text(encoding="utf-8").replace("\r\n", "\n")


# ---------- TypeScript literals ----------

@dataclass
class Tpl:
    """A template literal with expressions: `parts` holds strings and token lists (the `${...}` expressions)."""
    parts: list


@dataclass
class Opaque:
    """A value that is not a literal (a function, an expression): its tokens, for readers that look inside."""
    tokens: list = field(default_factory=list)


_PUNCT3 = ("...", "===", "!==", "**=")
_PUNCT2 = ("=>", "??", "?.", "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=")
_ESCAPES = {"n": "\n", "t": "\t", "r": "\r", "b": "\b", "f": "\f", "v": "\v", "0": "\0"}
_REGEX_BEFORE = set("(,=:[!&|?{};") | {"=>", "return", None}


def _escape(s: str, i: int) -> tuple[str, int]:
    """The character of the JS escape sequence at s[i] (a backslash) and the index after it."""
    n = s[i + 1]
    if n == "u":
        if s[i + 2] == "{":
            end = s.index("}", i)
            return chr(int(s[i + 3:end], 16)), end + 1
        return chr(int(s[i + 2:i + 6], 16)), i + 6
    if n == "x":
        return chr(int(s[i + 2:i + 4], 16)), i + 4
    if n == "\n":
        return "", i + 2
    return _ESCAPES.get(n, n), i + 2


def _unescape(s: str, i: int, quote: str) -> tuple[str, int]:
    """Reads a JS string body from s[i] up to the closing quote; returns the value and the index after the quote."""
    out = []
    while i < len(s):
        c = s[i]
        if c == "\\":
            value, i = _escape(s, i)
            out.append(value)
            continue
        if c == quote:
            return "".join(out), i + 1
        if c == "\n" and quote != "`":
            raise ValueError("newline in a string")
        out.append(c)
        i += 1
    raise ValueError("unterminated string")


def ts_tokens(text: str, source: str) -> list:
    """Tokens of a TypeScript file: ('str', value), ('tpl', Tpl), ('id', name), ('num', text), ('p', punctuation)."""
    tokens, _ = _lex(text, 0, source, None)
    return tokens


def _lex(s: str, i: int, source: str, until: str | None) -> tuple[list, int]:
    tokens = []
    depth = 0
    while i < len(s):
        c = s[i]
        if c in " \t\r\n":
            i += 1
            continue
        if s.startswith("//", i):
            j = s.find("\n", i)
            i = len(s) if j < 0 else j
            continue
        if s.startswith("/*", i):
            j = s.find("*/", i + 2)
            if j < 0:
                raise SourceError(source, "unterminated comment")
            i = j + 2
            continue
        if until == "}" and c == "}" and depth == 0:
            return tokens, i + 1
        if c in "'\"":
            try:
                value, i = _unescape(s, i + 1, c)
            except (ValueError, IndexError) as e:
                raise SourceError(source, f"line {s.count(chr(10), 0, i) + 1}: {e}") from None
            tokens.append(("str", value))
            continue
        if c == "`":
            parts, buf = [], []
            i += 1
            while True:
                if i >= len(s):
                    raise SourceError(source, "unterminated template literal")
                ch = s[i]
                if ch == "\\":
                    value, i = _escape(s, i)
                    buf.append(value)
                    continue
                if ch == "`":
                    i += 1
                    break
                if s.startswith("${", i):
                    if buf:
                        parts.append("".join(buf))
                        buf = []
                    expr, i = _lex(s, i + 2, source, "}")
                    parts.append(expr)
                    continue
                buf.append(ch)
                i += 1
            if buf:
                parts.append("".join(buf))
            tokens.append(("tpl", Tpl(parts)))
            continue
        if c == "/":
            prev = tokens[-1] if tokens else None
            prev_key = None if prev is None else (prev[1] if prev[0] in ("p", "id") else "value")
            if prev_key in _REGEX_BEFORE:
                j, in_class = i + 1, False
                while j < len(s):
                    if s[j] == "\\":
                        j += 2
                        continue
                    if s[j] == "[":
                        in_class = True
                    elif s[j] == "]":
                        in_class = False
                    elif s[j] == "/" and not in_class:
                        break
                    elif s[j] == "\n":
                        raise SourceError(source, f"line {s.count(chr(10), 0, i) + 1}: unterminated regular expression")
                    j += 1
                j += 1
                while j < len(s) and s[j].isalpha():
                    j += 1
                tokens.append(("regex", s[i:j]))
                i = j
                continue
        m = re.compile(r"[A-Za-z_$][\w$]*").match(s, i)
        if m:
            tokens.append(("id", m.group()))
            i = m.end()
            continue
        m = re.compile(r"\d[\d_]*(\.\d+)?([eE][+-]?\d+)?n?").match(s, i)
        if m:
            tokens.append(("num", m.group()))
            i = m.end()
            continue
        for p in _PUNCT3 + _PUNCT2:
            if s.startswith(p, i):
                tokens.append(("p", p))
                i += len(p)
                break
        else:
            if c in "{([":
                depth += 1
            elif c in "})]":
                depth -= 1
            tokens.append(("p", c))
            i += 1
    if until:
        raise SourceError(source, "unterminated template expression")
    return tokens, i


def _skip(tokens: list, i: int, angle: bool = False) -> int:
    """Skips tokens up to a ',' or a closing bracket at depth 0 (with angle brackets counted in a type)."""
    depth = 0
    while i < len(tokens):
        kind, v = tokens[i]
        if kind == "p":
            if v in "{([" or (angle and v == "<"):
                depth += 1
            elif v in "})]" or (angle and v == ">"):
                if depth == 0:
                    return i
                depth -= 1
            elif v == "," and depth == 0:
                return i
        i += 1
    return i


def _value(tokens: list, i: int, source: str, top: bool = False):
    """Parses one value at tokens[i]; returns (value, index after it, at the next ',' or closer). A `top` value is a
    declaration's whole initializer, which ends without a delimiter (the files have no semicolons)."""
    kind, v = tokens[i]
    if kind == "p" and v == "{":
        obj, i = {}, i + 1
        while True:
            kind, v = tokens[i]
            if kind == "p" and v == "}":
                i += 1
                break
            if kind == "p" and v == ",":
                i += 1
                continue
            if kind in ("id", "str", "num") and tokens[i + 1] == ("p", ":"):
                key = v
                val, i = _value(tokens, i + 2, source)
                obj[key] = val
            elif kind == "id" and tokens[i + 1] == ("p", "("):
                key = v  # a method: opaque
                start = i
                i = _skip(tokens, i + 1)
                obj[key] = Opaque(tokens[start:i])
            else:
                i = _skip(tokens, i)
        value = obj
    elif kind == "p" and v == "[":
        arr, i = [], i + 1
        while True:
            kind, v = tokens[i]
            if kind == "p" and v == "]":
                i += 1
                break
            if kind == "p" and v == ",":
                i += 1
                continue
            val, i = _value(tokens, i, source)
            arr.append(val)
        value = arr
    elif kind == "str":
        value, i = v, i + 1
        while tokens[i] == ("p", "+") and tokens[i + 1][0] == "str":
            value += tokens[i + 1][1]
            i += 2
    elif kind == "tpl":
        value = v.parts[0] if all(isinstance(p, str) for p in v.parts) and len(v.parts) == 1 else (
            "" if not v.parts else v)
        i += 1
    else:
        start = i
        i = _skip(tokens, i)
        return Opaque(tokens[start:i]), i
    # A trailing `as const` or `as Record<...>` (a type, with angle brackets), or an operator: the value is opaque then.
    if tokens[i] == ("id", "as"):
        i = _skip(tokens, i + 1, angle=True)
    elif top:
        pass
    elif not (tokens[i][0] == "p" and tokens[i][1] in ",)]}"):
        start = i
        i = _skip(tokens, i)
        return Opaque(tokens[start:i]), i
    return value, i


def _declaration(tokens: list, name: str, source: str, exported: bool):
    """The parsed initializer of `const <name> ... = <value>` (with `export` before it when `exported`), or None."""
    for i in range(len(tokens) - 1):
        if tokens[i] == ("id", "const") and tokens[i + 1] == ("id", name) and (
                not exported or (i > 0 and tokens[i - 1] == ("id", "export"))):
            j = i + 2
            while tokens[j] != ("p", "="):
                j += 1
            value, _ = _value(tokens + [("p", ";")], j + 1, source, top=True)
            return value
    return None


def _reference(value) -> list[str] | None:
    """`NAME` or `NAME.key.key` as a path of names, when an opaque value is only that."""
    if not isinstance(value, Opaque) or not value.tokens or len(value.tokens) % 2 == 0:
        return None
    toks = value.tokens
    if all(t[0] == "id" for t in toks[0::2]) and all(t == ("p", ".") for t in toks[1::2]):
        return [t[1] for t in toks[0::2]]
    return None


def _resolve(value, tokens: list, source: str, seen: frozenset = frozenset()):
    """The value with every member reference (`NAME.key`) or bare identifier that names a `const` of the same file
    replaced by what it names, when that is a literal; anything else stays opaque, so a string map still fails on it."""
    if isinstance(value, dict):
        return {k: _resolve(v, tokens, source, seen) for k, v in value.items()}
    if isinstance(value, list):
        return [_resolve(v, tokens, source, seen) for v in value]
    path = _reference(value)
    if not path or path[0] in seen:
        return value
    target = _declaration(tokens, path[0], source, exported=False)
    if target is None:
        return value
    target = _resolve(target, tokens, source, seen | {path[0]})
    for key in path[1:]:
        if not isinstance(target, dict) or key not in target:
            return value
        target = target[key]
    return target if isinstance(target, (str, dict, list)) else value


def ts_export(tokens: list, name: str, source: str):
    """The literal value of `export const <name> ... = <value>`, references to the file's other consts resolved."""
    value = _declaration(tokens, name, source, exported=True)
    if value is None:
        raise SourceError(source, f"no 'export const {name}'")
    return _resolve(value, tokens, source, frozenset({name}))


def ts_const(tokens: list, name: str, source: str):
    """The literal value of `const <name> ... = <value>`, exported or not (a view's own constants), or None."""
    return _declaration(tokens, name, source, exported=False)


def ts_strings(tokens: list) -> set[str]:
    """Every string literal of the file, and every static part of a template literal, nested ones included."""
    out = set()

    def walk(toks):
        for kind, v in toks:
            if kind == "str":
                out.add(v)
            elif kind == "tpl":
                for p in v.parts:
                    if isinstance(p, str):
                        out.add(p)
                    else:
                        walk(p)
    walk(tokens)
    return out


def string_map(value, source: str, name: str) -> dict[str, str]:
    """A flat object of strings, or a SourceError."""
    if not isinstance(value, dict) or not value:
        raise SourceError(source, f"{name} is not a non-empty object literal")
    for k, v in value.items():
        if not isinstance(v, str):
            shown = " ".join(t[1] for t in v.tokens if isinstance(t[1], str))[:80] if isinstance(v, Opaque) else type(v).__name__
            raise SourceError(source, f"{name}.{k} is not a string literal, nor a const of the file that holds one ({shown})")
    return value


def member(value, path: str, source: str, root: str):
    """value[a][b]... for path 'a.b', or a SourceError."""
    for key in path.split("."):
        if not isinstance(value, dict) or key not in value:
            raise SourceError(source, f"no {root}.{path}")
        value = value[key]
    return value


def _ternary(tokens: list) -> list | None:
    """The two branches of `cond ? 'a' : 'b'` (each a single string or template literal), or None."""
    depth, q, c = 0, None, None
    for i, (kind, v) in enumerate(tokens):
        if kind == "p" and v in "{([":
            depth += 1
        elif kind == "p" and v in "})]":
            depth -= 1
        elif depth == 0 and (kind, v) == ("p", "?") and q is None:
            q = i
        elif depth == 0 and (kind, v) == ("p", ":") and q is not None:
            c = i
            break
    if q is None or c is None:
        return None
    a, b = tokens[q + 1:c], tokens[c + 1:]
    if len(a) == 1 and len(b) == 1 and a[0][0] in ("str", "tpl") and b[0][0] in ("str", "tpl"):
        return [a[0][1], b[0][1]]
    return None


def render_variants(value) -> list[str]:
    """A UI text with its figures as {name}: `${d.points ?? '?'}` reads {points}, `${name}` reads {name}, a choice
    `${c ? 'a' : 'b'}` gives one text per branch, anything else reads …"""
    if isinstance(value, str):
        return [value]
    variants = [""]
    for part in value.parts:
        if isinstance(part, str):
            options = [part]
        else:
            branches = _ternary(part)
            if branches:
                options = [t for b in branches for t in render_variants(b)]
            elif len(part) == 1 and part[0][0] == "id":
                options = ["{" + part[0][1] + "}"]
            elif len(part) >= 3 and part[0][0] == "id" and part[1] == ("p", ".") and part[2][0] == "id" and (
                    len(part) == 3 or part[3] == ("p", "??")):
                options = ["{" + part[2][1] + "}"]
            else:
                options = ["…"]
        variants = [v + o for v in variants for o in options]
    return list(dict.fromkeys(re.sub(r"\s+", " ", v).strip() for v in variants))


def ids(tokens: list) -> list[str]:
    """Every identifier of the tokens, those inside template expressions included."""
    out = []
    for kind, v in tokens:
        if kind == "id":
            out.append(v)
        elif kind == "tpl":
            for p in v.parts:
                if not isinstance(p, str):
                    out += ids(p)
    return out


def arrow_texts(value: Opaque) -> list[str]:
    """The texts an arrow function `(...) => ...` returns: the template or strings at the top of its body."""
    toks = value.tokens
    try:
        start = next(i for i, t in enumerate(toks) if t == ("p", "=>")) + 1
    except StopIteration:
        return []
    body = toks[start:]
    if len(body) == 1 and body[0][0] in ("str", "tpl"):
        return render_variants(body[0][1])
    texts, depth = [], 0
    for kind, v in body:
        if kind == "p" and v in "{([":
            depth += 1
        elif kind == "p" and v in "})]":
            depth -= 1
        elif depth == 0 and kind in ("str", "tpl"):
            texts += [t for t in render_variants(v) if " " in t]
    return texts


# ---------- C# ----------

def cs_block(text: str, header: str, source: str) -> str:
    """The body of the first block (class, record, method) whose header matches the regex `header`, braces matched
    outside strings and comments."""
    m = re.search(header, text)
    if not m:
        raise SourceError(source, f"no block matching {header!r}")
    i = text.find("{", m.start())
    if i < 0:
        raise SourceError(source, f"no block after {header!r}")
    depth, j = 0, i
    while j < len(text):
        c = text[j]
        if text.startswith("//", j):
            j = text.find("\n", j)
            continue
        if text.startswith("/*", j):
            j = text.find("*/", j) + 2
            continue
        if c == '"':
            verbatim = j > 0 and text[j - 1] == "@"
            j += 1
            while text[j] != '"' or (verbatim and text[j + 1] == '"'):
                j += 2 if (text[j] == "\\" and not verbatim) or (verbatim and text[j] == '"') else 1
            j += 1
            continue
        if c == "'" and re.match(r"'(\\.|[^\\'])'", text[j:j + 4]):
            j = text.index("'", j + 2) + 1
            continue
        if c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
            if depth == 0:
                return text[i + 1:j]
        j += 1
    raise SourceError(source, f"unbalanced block after {header!r}")


def plain(text: str) -> str:
    """A developer's sentence (an XML summary, a design line) for a reader: tags and design references taken out."""
    text = re.sub(r'<see cref="(?:[\w.]*\.)?(\w+)"\s*/>', r"\1", text)
    text = re.sub(r'<(?:paramref|typeparamref) name="(\w+)"\s*/>', r"\1", text)
    text = re.sub(r"<c>(.*?)</c>", r"`\1`", text)
    text = re.sub(r"</?\w+[^>]*>", "", text)
    text = html.unescape(text)
    ref = r"(?:§|#\d|\bDecisions\b|\bB-\d|\bM-\d|\bP\d\w*\b|\bdesign\b|\bpass\b|\breview\b|\bplan\b|\bR\d\b)"
    while True:
        new = re.sub(r"\s*\((?:[^()]|\([^()]*\))*?" + ref + r"(?:[^()]|\([^()]*\))*\)", "", text)
        if new == text:
            break
        text = new
    text = re.sub(r"(?<!\*)\*\*(?!\*)(.+?)\*\*", r"\1", text)
    text = re.sub(r"(?<![*\w])\*(?![*\s])(.+?)(?<![*\s])\*(?![*\w])", r"\1", text)
    text = re.sub(r"\s+", " ", text).strip()
    text = re.sub(r"\s+([.,;:])", r"\1", text)
    # A sentence that still cites a design section outside parentheses is about the design, not the product: left out.
    text = " ".join(t for t in re.split(r"(?<=\.)\s+", text) if "§" not in t)
    return re.sub(r"^V\d+:\s*", "", text)


@dataclass
class CsConst:
    name: str
    value: str
    summary: str


def cs_consts(rel: str, class_name: str) -> list[CsConst]:
    """`public const string X = "y";` of a static class, in order, each with its XML summary (may be empty)."""
    body = cs_block(read(rel), rf"\bclass {class_name}\b[^{{]*\{{", rel)
    out, doc = [], []
    for line in body.split("\n"):
        s = line.strip()
        if s.startswith("///"):
            doc.append(s[3:].strip())
            continue
        m = re.match(r'public const string (\w+) = "([^"]*)";', s)
        if m:
            summary = " ".join(doc)
            sm = re.search(r"<summary>(.*?)</summary>", summary)
            out.append(CsConst(m.group(1), m.group(2), plain(sm.group(1)) if sm else ""))
        if s:
            doc = []
    if not out:
        raise SourceError(rel, f"class {class_name} has no string constants")
    return out


def split_args(text: str) -> list[str]:
    """Top-level comma-separated arguments of a C# argument list, strings and brackets respected."""
    out, depth, buf, i = [], 0, [], 0
    while i < len(text):
        c = text[i]
        if c == '"':
            j = i + 1
            while text[j] != '"':
                j += 2 if text[j] == "\\" else 1
            buf.append(text[i:j + 1])
            i = j + 1
            continue
        if c in "([{<":
            depth += 1
        elif c in ")]}>":
            depth -= 1
        if c == "," and depth == 0:
            out.append("".join(buf).strip())
            buf = []
        else:
            buf.append(c)
        i += 1
    if "".join(buf).strip():
        out.append("".join(buf).strip())
    return out


def cs_string(arg: str) -> str | None:
    """The value of a C# string argument, "a" + "b" concatenations included; None when it is not one."""
    parts = re.findall(r'"((?:\\.|[^"\\])*)"', arg)
    rest = re.sub(r'"((?:\\.|[^"\\])*)"', "", arg)
    if not parts or rest.replace("+", "").strip():
        return None
    return "".join(re.sub(r"\\(.)", lambda m: {"n": " ", "t": " "}.get(m.group(1), m.group(1)), p) for p in parts)


# ---------- Markdown ----------

def slug(text: str) -> str:
    """GitHub's heading anchor (and site/build.mjs's): lower case, tags and punctuation out, each space a hyphen."""
    text = re.sub(r"<[^>]+>", "", text)
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", text)
    text = text.replace("`", "").replace("*", "")
    text = text.lower()
    text = "".join(c for c in text if c.isalnum() or c in " _-")
    return text.strip().replace(" ", "-")
