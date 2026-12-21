#!/usr/bin/env python3
"""Writes the handbook's generated reference, and the bundle with its manifest (admin design §19.1, §19.2).

The reference files in handbook/reference/ are written from the code tables they describe (error codes, the V-rules,
Needs attention kinds, settings, roles and policies, run states, failure reasons, deny codes, security events, metrics,
the glossary), each with its front matter. The bundle's manifest.json lists every file of the bundle with its SHA-256;
the files of its operations/ folder are the docs/ pages, listed with their source instead of copied (handbook/README.md,
"Operations"). The manifest is written only into a bundle (`--bundle`), never into handbook/: a committed copy changed
with every page and conflicted between pull requests. The other modes build it in memory, so a bundle that could not be
written still fails them. The page files of handbook/pages/ are written by people; `--pages` writes the skeleton of a
missing one.

A source whose shape is not what its reader expects stops the run with a message naming the source: a table is never
written short or empty.

Usage:
  python3 -I scripts/handbook/generate.py                 write handbook/reference/*.md
  python3 -I scripts/handbook/generate.py --check         exit 1 naming each generated file that is stale
  python3 -I scripts/handbook/generate.py --pages         write the skeleton of each page file that does not exist yet
                                                          (a route or tab of the admin UI); an existing file is left as
                                                          it is, so a person's text is never overwritten
  python3 -I scripts/handbook/generate.py --bundle DIR [--version X.Y.Z]
                                                          write the bundle the admin image carries: every manifest file at
                                                          its path, and the manifest with the release's version
"""

import hashlib
import importlib.util
import json
import re
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path

_spec = importlib.util.spec_from_file_location("handbook_sources", Path(__file__).resolve().parent / "sources.py")
S = importlib.util.module_from_spec(_spec)
sys.modules["handbook_sources"] = S
_spec.loader.exec_module(S)

ROOT = S.ROOT
HANDBOOK = ROOT / "handbook"
REFERENCE = HANDBOOK / "reference"

# The release the generated reference first ships in (front matter `since`).
SINCE = "0.13.0"

# handbook/operations/ holds the docs/ pages (admin design §19.2, "as today"): every docs/*.md but these, which are not
# for the people who run a deployment: the accessibility statement is published on the website only, and README is the
# index by reader for GitHub and the website (Help has its own contents). The developer pages are in docs/develop/,
# which the flat glob below leaves out, and the team's own notes are in plans/ (Decisions "Documentation by reader").
OPERATIONS_EXCLUDED = {"README.md", "accessibility-statement.md"}

LABELS = "src/admin-ui/src/utils/labels.ts"
MESSAGES = "src/admin-ui/src/utils/messages.ts"
SETTINGS_PAGE = "src/admin-ui/src/platform/settingsPage.ts"
SETTINGS_FORM = "src/admin-ui/src/platform/SettingsSectionForm.vue"
ERROR_CODES = "contracts/admin/v1/error-codes.json"
PERMISSIONS = "contracts/admin/v1/permissions.json"
ADMIN_DESIGN = "plans/admin/design.md"
ATTENTION = "src/Kalla.AdminApi/Home/AttentionList.cs"
SETTINGS_ENDPOINTS = "src/Kalla.AdminApi/Settings/SettingsEndpoints.cs"
ADMIN_ASSISTANT_SETTINGS = "src/Kalla.AdminApi/AdminAssistant/AdminAssistantSettings.cs"
PLATFORM_SETTINGS = "src/Kalla.Domain/Entities/CollectionEntities.cs"
POLICIES = "src/Kalla.Domain/Admin/PermissionMatrix.cs"
RUNS = "src/Kalla.Domain/Entities/IngestionEntities.cs"
ACCESS = "src/Kalla.Domain/Access/AccessModel.cs"
SECURITY_EVENTS = "src/Kalla.Infrastructure/Security/SecurityEvents.cs"
METRICS_GLOB = "src/**/*.cs"


class Ts:
    """The parsed TypeScript sources, read once."""

    def __init__(self):
        self._tokens = {}

    def tokens(self, rel: str) -> list:
        if rel not in self._tokens:
            self._tokens[rel] = S.ts_tokens(S.read(rel), rel)
        return self._tokens[rel]

    def export(self, rel: str, name: str):
        return S.ts_export(self.tokens(rel), name, rel)

    def strings(self, rel: str, name: str) -> dict[str, str]:
        return S.string_map(self.export(rel, name), rel, name)


@dataclass
class Ref:
    """One generated reference file: its name, front matter and the function that writes its sections."""
    name: str
    title: str
    policy: str
    topics: list
    also: list
    sources: list
    lead: str
    build: object


def md_quote(text: str) -> str:
    return "“" + text.replace("“", '"').replace("”", '"') + "”"


def front_matter(ref: Ref) -> str:
    def flow(items):
        return "[" + ", ".join(items) + "]"
    return "\n".join([
        "---",
        f"title: {ref.title}",
        "kind: reference",
        f"policy: {ref.policy}",
        f"topics: {flow(ref.topics)}",
        f"also: {flow(ref.also)}",
        f"since: {SINCE}",
        "generated: true",
        f"sources: {flow(ref.sources)}",
        "---",
        "",
    ])


def render(ref: Ref, ts: Ts) -> str:
    sections = ref.build(ts)
    if not sections:
        raise S.SourceError(ref.sources[0], f"no rows for {ref.name}.md")
    out = [front_matter(ref), f"# {ref.title}", "", ref.lead, ""]
    for heading, body in sections:
        out += [f"## {heading}", "", body.strip(), ""]
    return "\n".join(out).rstrip("\n") + "\n"


def number(value: str) -> str:
    """A C# literal as a reader writes it: 3650 → 3,650, 0.05m → 0.05."""
    v = value.strip().rstrip("mMdDfF").replace("_", "")
    if re.fullmatch(r"-?\d+", v):
        return f"{int(v):,}"
    if re.fullmatch(r"-?\d+\.\d+", v):
        whole, frac = v.split(".")
        frac = frac.rstrip("0")
        return f"{int(whole):,}" + (f".{frac}" if frac else "")
    return value


# ---------- Error codes and V-rules ----------

def error_codes() -> list[dict]:
    data = json.loads(S.read(ERROR_CODES))
    codes = data.get("codes") if isinstance(data, dict) else None
    if not isinstance(codes, list) or not codes or not all(
            isinstance(c, dict) and {"code", "status", "message"} <= c.keys() for c in codes):
        raise S.SourceError(ERROR_CODES, "expected {codes: [{code, status, message}, ...]}")
    return codes


@dataclass
class VRule:
    number: str
    title: str
    codes: list
    checked: str


def v_rules(known: set[str]) -> list[VRule]:
    """Admin design §4.6: `#### V<n> <title>` with **Code:** and **Re-checked when:** bullets. Retired rules and codes
    this version does not answer with (not in the error codes) are left out."""
    text = S.read(ADMIN_DESIGN)
    m = re.search(r"^### 4\.6 .*?$(.*?)^### 4\.7 ", text, re.M | re.S)
    if not m:
        raise S.SourceError(ADMIN_DESIGN, "no section '### 4.6' followed by '### 4.7'")
    blocks = re.split(r"^#### (V\d+) (.*)$", m.group(1), flags=re.M)
    rules = []
    for i in range(1, len(blocks), 3):
        number_, title, body = blocks[i], blocks[i + 1].strip(), blocks[i + 2]
        if "*retired*" in title:
            continue
        code = re.search(r"^- \*\*Code:\*\* (.*)$", body, re.M)
        checked = re.search(r"^- \*\*Re-checked when:\*\* (.*)$", body, re.M)
        if not code or not checked:
            raise S.SourceError(ADMIN_DESIGN, f"§4.6 {number_} lacks a **Code:** or **Re-checked when:** line")
        codes = [c for c in re.findall(r"`([a-z][a-z0-9_]*)`", code.group(1)) if c in known]
        if codes:
            rules.append(VRule(number_, S.plain(title), list(dict.fromkeys(codes)), S.plain(checked.group(1))))
    if len(rules) < 20:
        raise S.SourceError(ADMIN_DESIGN, f"§4.6 gave {len(rules)} rules with known codes; expected 20 or more")
    return rules


def v_heading(rule: VRule) -> str:
    return f"{rule.number}: {rule.title}"


def build_error_codes(ts: Ts):
    ui = ts.strings(MESSAGES, "ERROR_MESSAGES")
    codes = error_codes()
    rules = v_rules({c["code"] for c in codes})
    by_code = {}
    for rule in rules:
        for c in rule.codes:
            by_code.setdefault(c, []).append(rule)
    sections = [("How do I read an error message?",
                 "An error message of the admin UI comes from an error code that the admin API answers with. Each "
                 "code has a section of its own with the HTTP status it comes with, the text the admin UI shows and "
                 "the API's own text. A word in braces, such as {model}, is filled in with the name or value the error is "
                 "about. When a form field is wrong, the message appears under that field.")]
    for c in codes:
        code = c["code"]
        if code not in ui:
            raise S.SourceError(MESSAGES, f"ERROR_MESSAGES has no text for {code} ({ERROR_CODES})")
        body = (f"The error code `{code}` comes with HTTP status {c['status']}. The admin UI shows "
                f"{md_quote(ui[code])} The admin API's own text is {md_quote(c['message'])}")
        if code in by_code:
            links = ", ".join(f"[{r.number}](v-rules.md#{S.slug(v_heading(r))})" for r in by_code[code])
            body += f"\n\nThe cross-rules that answer with `{code}`: {links}."
        sections.append((code, body))
    return sections


def build_v_rules(ts: Ts):
    ui = ts.strings(MESSAGES, "ERROR_MESSAGES")
    codes = {c["code"]: c for c in error_codes()}
    sections = [("What is a cross-rule?",
                 "A cross-rule (V1, V2 and so on) is a check the admin API runs across objects when one of them is "
                 "saved or published, such as a source's information class against its knowledge base's. A refusal "
                 "names every object that breaks the rule. On an assistant's draft a broken rule is a warning, and "
                 "publishing or restoring the version is refused until it holds. The numbers stay stable, so a "
                 "retired rule leaves a gap.")]
    for rule in v_rules(set(codes)):
        lines = [f"Cross-rule {rule.number}, {md_quote(rule.title)}, is checked on: {rule.checked}. When it fails, "
                 "the admin UI shows:", ""]
        for code in rule.codes:
            lines.append(f"- [`{code}`](error-codes.md#{S.slug(code)}) (HTTP {codes[code]['status']}): {md_quote(ui[code])}")
        sections.append((v_heading(rule), "\n".join(lines)))
    return sections


# ---------- Needs attention ----------

def build_attention(ts: Ts):
    kinds = S.cs_consts(ATTENTION, "AttentionKinds")
    texts = S.member(ts.export(LABELS, "ATTENTION"), "kinds", LABELS, "ATTENTION")
    if not isinstance(texts, dict):
        raise S.SourceError(LABELS, "ATTENTION.kinds is not an object literal")
    sections = [("What is Needs attention?",
                 "*Needs attention* on *Home* lists what someone has to look at: a removal waiting for a decision, "
                 "fetches that keep failing, search quality that dropped, a gateway key that cannot be used, backups "
                 "that are behind. Each line is one item of one of the kinds listed here, shown only to the people who "
                 "can act on it. A word in braces, such as {name}, is filled in with the object or figure the item is "
                 "about, and … stands for a word the item chooses.")]
    for k in kinds:
        if k.value not in texts or not isinstance(texts[k.value], S.Opaque):
            raise S.SourceError(LABELS, f"ATTENTION.kinds has no text for {k.value} ({ATTENTION})")
        lines = S.arrow_texts(texts[k.value])
        if not lines:
            raise S.SourceError(LABELS, f"ATTENTION.kinds.{k.value} returns no text the reader can read")
        why = f" It is raised for: {k.summary[0].lower()}{k.summary[1:]}" if k.summary else ""
        shown = " or ".join(md_quote(t) for t in lines)
        body = f"The *Needs attention* item `{k.value}` reads {shown}.{why}"
        # A text the line looks up in another table of labels.ts (the key reasons, the settings' names): its values.
        for table in dict.fromkeys(v for v in S.ids(texts[k.value].tokens) if re.fullmatch(r"[A-Z_]+", v)):
            values = ts.strings(LABELS, table)
            body += " The … is one of: " + "; ".join(md_quote(v) for v in values.values()) + "."
        sections.append((k.value, body))
    return sections


# ---------- Settings ----------

@dataclass
class Prop:
    name: str
    type: str
    attrs: str
    default: str | None
    summary: str


def cs_const_value(expr: str) -> str:
    """`Class.Const` resolved to its literal in src/, or the expression when it is a literal already."""
    if re.fullmatch(r"-?[\d_]+(\.\d+)?[mMdDfF]?", expr.strip()):
        return expr.strip()
    if expr.strip() == "int.MaxValue":
        return ""
    m = re.fullmatch(r"(\w+)\.(\w+)", expr.strip())
    if not m:
        raise S.SourceError(SETTINGS_ENDPOINTS, f"cannot read the limit {expr!r}")
    for path in sorted((ROOT / "src").rglob("*.cs")):
        if "/obj/" in path.as_posix() or "/bin/" in path.as_posix():
            continue
        text = path.read_text(encoding="utf-8")
        if not re.search(rf"\b(class|record|struct) {m.group(1)}\b", text):
            continue
        c = re.search(rf"const \w+ {m.group(2)} = ([-\d_.]+[mM]?);", text)
        if c:
            return c.group(1)
    raise S.SourceError(SETTINGS_ENDPOINTS, f"cannot find the constant {expr}")


def record_props(text: str, name: str, source: str) -> list[Prop]:
    body = S.cs_block(text, rf"\brecord {name}\b[^{{;]*\{{", source)
    props, doc, attrs = [], [], []
    for line in body.split("\n"):
        s = line.strip()
        if s.startswith("///"):
            doc.append(s[3:].strip())
            continue
        if s.startswith("["):
            attrs.append(s)
            continue
        m = re.match(r"public ([\w<>?,\s\[\]]+?) (\w+) \{ get; init; \}(?: = (.+);)?$", s)
        if m:
            sm = re.search(r"<summary>(.*?)</summary>", " ".join(doc))
            props.append(Prop(m.group(2), m.group(1), " ".join(attrs), m.group(3), S.plain(sm.group(1)) if sm else ""))
        if s and not s.startswith("["):
            doc, attrs = [], []
    return props


def entity_defaults() -> dict[str, str]:
    body = S.cs_block(S.read(PLATFORM_SETTINGS), r"\bclass PlatformSettings\b[^{]*\{", PLATFORM_SETTINGS)
    out = {m.group(1): m.group(2) for m in re.finditer(r"public [\w<>?\[\]]+ (\w+) \{ get; set; \} = ([^;]+);", body)}
    if "DeletionGuardPercent" not in out:
        raise S.SourceError(PLATFORM_SETTINGS, "PlatformSettings has no property defaults")
    return out


def stored_names(text: str, dto: str) -> dict[str, str]:
    """A section DTO's member → the PlatformSettings property it reads, from `record Dto(params)` and `Of(s) => new(s.X, ...)`."""
    m = re.search(rf"record {dto}\(([^)]*)\)", text)
    o = re.search(rf"public static {dto} Of\(PlatformSettings s\) =>\s*new\((.*?)\);", text, re.S)
    if not m or not o:
        return {}
    params = [p.split()[-1] for p in S.split_args(m.group(1))]
    args = S.split_args(o.group(1))
    return {p: a[2:] for p, a in zip(params, args) if re.fullmatch(r"s\.\w+", a)}


def camel(name: str) -> str:
    return name[0].lower() + name[1:]


def field_label(name: str) -> str:
    """The admin UI's name for a field without a label (platform/schema.ts fieldLabel)."""
    words = [w for w in re.split(r"[\s_-]+", re.sub(r"([a-z0-9])([A-Z])", r"\1 \2", name)) if w]
    text = " ".join(w.upper() if re.fullmatch(r"(?i)id|url|api|oidc", w) else w.lower() for w in words)
    return text[:1].upper() + text[1:]


def limits(prop: Prop) -> str:
    r = re.search(r"Range\(([^,]+),\s*([^)]+)\)", prop.attrs)
    if r:
        lo, hi = number(cs_const_value(r.group(1))), cs_const_value(r.group(2))
        return f"at least {lo}" if not hi else f"from {lo} to {number(hi)}"
    m = re.search(r"MaxLength\(([^)]+)\)", prop.attrs)
    if m:
        n = number(cs_const_value(m.group(1)))
        return f"at most {n} characters" if prop.type.startswith("string") else f"at most {n} entries"
    return ""


def default_text(value: str | None) -> str:
    if value is None:
        return ""
    v = value.strip()
    if v in ("[]", '"{}"', "null", "new()"):
        return "empty" if v != "new()" else ""
    if re.fullmatch(r'"[^"]*"', v):
        return f"`{v[1:-1]}`"
    if re.fullmatch(r"-?[\d_]+(\.\d+)?[mMdDfF]?", v):
        return number(v)
    return ""


def own_forms() -> set[str]:
    """The settings sections with a form of their own instead of the generic one (SettingsSectionForm.vue's branches)."""
    found = set(re.findall(r"section === '([\w-]+)'", S.read(SETTINGS_FORM)))
    if not found:
        raise S.SourceError(SETTINGS_FORM, "no `section === '...'` branches")
    return found


def build_settings(ts: Ts):
    sections_order = ts.export(SETTINGS_PAGE, "SETTINGS_SECTIONS")
    if not isinstance(sections_order, list) or not all(isinstance(s, str) for s in sections_order):
        raise S.SourceError(SETTINGS_PAGE, "SETTINGS_SECTIONS is not a list of strings")
    model_fields = ts.export(SETTINGS_PAGE, "SETTINGS_MODEL_FIELDS")
    # The properties the page does not show (sent back as loaded): the handbook does not name them either.
    hidden = ts.export(SETTINGS_PAGE, "SETTINGS_HIDDEN_FIELDS")
    if not isinstance(hidden, dict):
        raise S.SourceError(SETTINGS_PAGE, "SETTINGS_HIDDEN_FIELDS is not an object")
    platform = ts.export(LABELS, "PLATFORM")
    titles = S.string_map(S.member(platform, "settingsSections", LABELS, "PLATFORM"), LABELS, "PLATFORM.settingsSections")
    labels = S.string_map(S.member(platform, "fields", LABELS, "PLATFORM"), LABELS, "PLATFORM.fields")
    hints = S.string_map(S.member(platform, "fieldHints", LABELS, "PLATFORM"), LABELS, "PLATFORM.fieldHints")
    descriptions = S.string_map(S.member(ts.export(LABELS, "SETTINGS_PAGE"), "descriptions", LABELS, "SETTINGS_PAGE"),
                                LABELS, "SETTINGS_PAGE.descriptions")
    page = S.member(ts.export(LABELS, "PAGE"), "settings.title", LABELS, "PAGE")
    endpoints = S.read(SETTINGS_ENDPOINTS)
    records = endpoints + "\n" + S.read(ADMIN_ASSISTANT_SETTINGS)
    typed = {m.group(1): (m.group(2), m.group(3)) for m in re.finditer(
        r'Section\(settings, "([\w-]+)", (\w+)\.Of, \((\w+) r', endpoints)}
    if "retention" not in typed:
        raise S.SourceError(SETTINGS_ENDPOINTS, "no Section(settings, \"retention\", RetentionSettings.Of, ...) calls")
    defaults = entity_defaults()
    special = own_forms()

    def field(name: str, label_name: str, prop: Prop | None, stored: str | None) -> dict:
        hint = hints.get(label_name) or (prop.summary if prop and prop.summary[:1].isupper() else "")
        limit = limits(prop) if prop else ""
        default = ""
        if prop:
            default = default_text(defaults.get(stored)) if stored and stored in defaults else default_text(prop.default)
        return {"name": name, "label": labels.get(label_name), "fallback": field_label(label_name), "hint": hint,
                "limit": limit, "default": default}

    sections = []
    for section in sections_order:
        if section not in titles or section not in descriptions:
            raise S.SourceError(LABELS, f"PLATFORM.settingsSections or SETTINGS_PAGE.descriptions lacks {section}")
        title = titles[section]
        members = model_fields.get(section, []) if isinstance(model_fields, dict) else []
        fields = []
        if section in typed:
            dto, request = typed[section]
            stored = stored_names(records, dto)
            for prop in record_props(records, request, SETTINGS_ENDPOINTS):
                if camel(prop.name) in hidden.get(section, []):
                    continue
                nested = re.fullmatch(r"(\w+Request)", prop.type)
                inner = [m for m in members if isinstance(m, dict) and m.get("in") == camel(prop.name)]
                if nested:
                    for sub in record_props(records, nested.group(1), ADMIN_ASSISTANT_SETTINGS):
                        fields.append(field(f"{camel(prop.name)}.{camel(sub.name)}", camel(sub.name), sub, None))
                elif inner:
                    for m in inner:
                        fields.append(field(f"{camel(prop.name)}.{m['name']}", m["name"], None, None))
                else:
                    fields.append(field(camel(prop.name), camel(prop.name), prop, stored.get(prop.name)))
        else:
            for m in members:
                if isinstance(m, dict) and m.get("in") == "value" and isinstance(m.get("name"), str):
                    fields.append(field(m["name"], m["name"], None, None))
        about = descriptions[section]
        intro = f"The *{title}* section of *{page}* is for platform administrators. {about}"
        if section in special:
            text = f"{intro} It has a form of its own, which the handbook page of *{page}* describes."
            rows = [f"| `{f['name']}` | {f['limit'] or '–'} | {f['default'] or '–'} |" for f in fields
                    if f["limit"] or f["default"]]
            if rows:
                text += (" Each row of the table is one value the form saves, with its limits and default as the "
                         "admin API states them.\n\n| Saved as | Allowed | Default |\n|---|---|---|\n" + "\n".join(rows))
            sections.append((f"{title} settings", text))
            continue
        if not fields:
            raise S.SourceError(SETTINGS_PAGE, f"the settings section {section} has no fields the generator can read")
        listed = "; ".join(f["label"] or f["fallback"] for f in fields)
        sections.append((f"{title} settings", f"{intro} Its fields: {listed}."))
        for f in fields:
            shown = f"*{f['label']}*" if f["label"] else f["fallback"]
            text = [f"{shown} (`{f['name']}`) is a field of the *{title}* section of *{page}*."]
            if f["hint"]:
                text.append(f["hint"])
            if f["limit"]:
                text.append(f"Allowed: {f['limit']}.")
            if f["default"]:
                text.append(f"Default: {f['default']}.")
            sections.append((f"{title}: {f['label'] or f['fallback']}", " ".join(text)))
    return sections


# ---------- Roles and policies ----------

def build_roles(ts: Ts):
    data = json.loads(S.read(PERMISSIONS))
    policies = data.get("policies") if isinstance(data, dict) else None
    if not isinstance(policies, dict) or not policies or not all(isinstance(v, list) for v in policies.values()):
        raise S.SourceError(PERMISSIONS, "expected {policies: {name: [role, ...]}}")
    roles = ts.strings(LABELS, "ROLE_LABEL")
    about = {c.value: c.summary for c in S.cs_consts(POLICIES, "AdminPolicies")}
    for policy, members in policies.items():
        for role in members:
            if role not in roles:
                raise S.SourceError(LABELS, f"ROLE_LABEL has no name for {role} ({PERMISSIONS})")
    order = list(roles)
    header = "| Policy | " + " | ".join(roles[r] for r in order) + " |"
    rule = "|---|" + "---|" * len(order)
    rows = [f"| `{p}` | " + " | ".join("yes" if r in members else "no" for r in order) + " |"
            for p, members in policies.items()]
    sections = [("Which role holds which policy?",
                 "A role is given at sign-in, and each role holds a set of policies; the admin API checks a policy "
                 "on every call. Roles add up: a person with two roles holds the policies of both. Each row of the "
                 "table is one policy and says yes for every role that holds it.\n\n" + "\n".join([header, rule] + rows))]
    for p in policies:
        text = f"The policy `{p}` is held by: " + ", ".join(f"*{roles[r]}*" for r in order if r in policies[p]) + "."
        if about.get(p):
            text += f" It covers: {about[p][0].lower()}{about[p][1:]}"
        sections.append((f"Policy {p}", text))
    for r in order:
        held = [f"`{p}`" for p, members in policies.items() if r in members]
        sections.append((roles[r], f"The role *{roles[r]}* (`{r}`) holds the policies {', '.join(held)}."))
    return sections


# ---------- Runs ----------

def build_run_states(ts: Ts):
    states = S.cs_consts(RUNS, "RunStates")
    labels = ts.strings(LABELS, "RUN_STATE_LABEL")
    sections = [("What are a run's states?",
                 "A run is one fetch or reprocessing of a source. It starts running and ends in one of the other states "
                 "listed here; the admin UI shows each state in its own words on the source and on the run.")]
    for s in states:
        if s.value not in labels:
            raise S.SourceError(LABELS, f"RUN_STATE_LABEL has no name for {s.value} ({RUNS})")
        sections.append((labels[s.value], f"The run state *{labels[s.value]}* is `{s.value}` in the API and the logs."))
    return sections


def build_failure_reasons(ts: Ts):
    messages = ts.strings(MESSAGES, "JOB_MESSAGES")
    prefixes = ts.strings(MESSAGES, "JOB_MESSAGE_PREFIXES")
    sections = [("How do I read a failure reason?",
                 "A failure reason is the worker's code for why a run, a command or a preview failed or was refused, "
                 "such as `upload.archive`. The admin UI shows the text of the code. A code that starts with "
                 "`gateway.` or `parser.` and is not listed here gets the text of its prefix with the code after it, "
                 "and any other unknown code a general text that names the code for support.")]
    for code, text in messages.items():
        sections.append((code, f"The failure reason `{code}` is shown as {md_quote(text)}"))
    for prefix, text in prefixes.items():
        sections.append((f"Codes starting with {prefix}",
                         f"A failure reason that starts with `{prefix}` and has no text of its own is shown as "
                         f"{md_quote(text)} followed by the code."))
    return sections


# ---------- Deny codes ----------

def build_deny_codes(ts: Ts):
    codes = [c for c in S.cs_consts(ACCESS, "DenyReasons") if c.value]
    explain = ts.export(LABELS, "EXPLAIN")
    reasons = S.string_map(S.member(explain, "reasons", LABELS, "EXPLAIN"), LABELS, "EXPLAIN.reasons")
    title = S.member(explain, "title", LABELS, "EXPLAIN")
    sections = [("What is a deny code?",
                 "A deny code says why the platform refused a person or an application the use of an assistant: "
                 "the first step of the access check that failed. The chat API answers with it, the security event "
                 f"`rag.access.denied` records it, and *{title}* on an assistant shows it in plain words.")]
    for c in codes:
        if c.value not in reasons:
            raise S.SourceError(LABELS, f"EXPLAIN.reasons has no text for {c.value} ({ACCESS})")
        sections.append((c.value, f"The deny code `{c.value}` is shown in *{title}* as {md_quote(reasons[c.value])}"))
    return sections


# ---------- Security events ----------

def build_security_events(ts: Ts):
    text = S.read(SECURITY_EVENTS)
    events = []
    for m in re.finditer(r"((?:[ \t]*///[^\n]*\n)*)[ \t]*\[LoggerMessage\((\d+),\s*LogLevel\.(\w+),(.*?)\)\]", text, re.S):
        doc = " ".join(line.strip()[3:].strip() for line in m.group(1).strip().split("\n") if line.strip())
        name = re.search(r'EventName = "([^"]+)"', m.group(4))
        if not name:
            raise S.SourceError(SECURITY_EVENTS, f"event {m.group(2)} has no EventName")
        sm = re.search(r"<summary>(.*?)</summary>", doc)
        summary = re.sub(rf"^{m.group(2)}:\s*", "", S.plain(sm.group(1))) if sm else ""
        args = S.split_args(m.group(4))
        line = S.cs_string(args[0]) if args else None
        if not line:
            raise S.SourceError(SECURITY_EVENTS, f"event {m.group(2)} has no message template")
        events.append((int(m.group(2)), name.group(1), m.group(3), summary, line))
    if len(events) < 5:
        raise S.SourceError(SECURITY_EVENTS, f"found {len(events)} [LoggerMessage] events; expected more")
    sections = [("What is a security event?",
                 "A security event is a log record the services write for the organisation's SIEM, under the "
                 "logger category `Kalla.Security`, with a stable numeric id and name. The operations page "
                 "[Security events](../../docs/security-events.md) says how to collect them, what each carries and "
                 "which alerts to set up.")]
    for eid, name, level, summary, line in sorted(events):
        body = f"The security event {eid}, `{name}`, is logged at level {level}."
        if summary:
            body += f" It is written for: {summary[0].lower()}{summary[1:]}"
            body += "" if body.endswith(".") else "."
        body += f" Its log line reads {md_quote(line)}, each word in braces an attribute of the record."
        sections.append((f"{eid} {name}", body))
    return sections


# ---------- Metrics ----------

_INSTRUMENT = re.compile(r"\.Create(Counter|Histogram|Gauge|UpDownCounter|ObservableCounter|ObservableGauge|"
                         r"ObservableUpDownCounter)<\w+>\(")
_KIND = {"Counter": "a counter", "Histogram": "a histogram", "Gauge": "a gauge", "UpDownCounter": "an up-down counter",
         "ObservableCounter": "an observed counter", "ObservableGauge": "an observed gauge",
         "ObservableUpDownCounter": "an observed up-down counter"}
_UNITS = {"s": "seconds", "h": "hours", "USD": "US dollars", "ms": "milliseconds", "By": "bytes"}


def instruments() -> list[tuple[str, str, str, str]]:
    found = {}
    for path in sorted((ROOT / "src").rglob("*.cs")):
        rel = path.relative_to(ROOT).as_posix()
        if "/obj/" in rel or "/bin/" in rel:
            continue
        text = path.read_text(encoding="utf-8")
        for m in _INSTRUMENT.finditer(text):
            depth, j = 1, m.end()
            while depth:
                if text[j] == '"':
                    j += 1
                    while text[j] != '"':
                        j += 2 if text[j] == "\\" else 1
                elif text[j] == "(":
                    depth += 1
                elif text[j] == ")":
                    depth -= 1
                j += 1
            args = S.split_args(text[m.end():j - 1])
            name = S.cs_string(args[0]) if args else None
            if name is None and args and re.fullmatch(r"\w+", args[0]):
                c = re.search(rf'const string {args[0]} = "([^"]+)";', text)
                name = c.group(1) if c else None
            if not name:
                raise S.SourceError(rel, f"cannot read the instrument name at offset {m.start()}")
            unit = description = ""
            positional = []
            for a in args[1:]:
                named = re.match(r"(unit|description|tags):\s*(.*)$", a, re.S)
                value = S.cs_string(named.group(2) if named else a)
                if named and value is not None:
                    if named.group(1) == "unit":
                        unit = value
                    elif named.group(1) == "description":
                        description = value
                elif value is not None:
                    positional.append(value)
            if positional:
                unit = unit or positional[0]
            if len(positional) > 1:
                description = description or positional[1]
            if name in found and found[name][1:] != (m.group(1), unit, description):
                raise S.SourceError(rel, f"metric {name} is defined twice, differently")
            found[name] = (rel, m.group(1), unit, description)
    if len(found) < 20:
        raise S.SourceError(METRICS_GLOB, f"found {len(found)} metric instruments; expected more")
    return [(n, *found[n][1:]) for n in sorted(found)]


def build_metrics(ts: Ts):
    sections = [("Where do the metrics come from?",
                 "The services export their metrics with OpenTelemetry to the collector the deployment sets in "
                 "`OTEL_EXPORTER_OTLP_ENDPOINT`. Every metric name starts with `rag.`; the tags a metric has, such as "
                 "outcome or reason, are named in its description. The operations pages "
                 "[Costs](../../docs/costs.md) and [The admin assistant](../../docs/admin-assistant.md) say what to "
                 "look for in them.")]
    for name, kind, unit, description in instruments():
        body = f"The metric `{name}` is {_KIND[kind]}"
        if unit:
            body += f", in {_UNITS.get(unit, unit)}"
        body += "."
        body += f" {S.plain(description)}" if description else " The code gives it no description."
        if not body.endswith("."):
            body += "."
        sections.append((name, body))
    return sections


# ---------- Glossary ----------

GLOSSARY = [
    ("ROLE_LABEL", "Roles", "role", "A role is what a person may do in the admin UI, given at sign-in."),
    ("LEVEL_LABEL", "Information classes", "information class",
     "An information class says who may read a knowledge base's content and which apps and models may handle it."),
    ("RESIDENCY_LABEL", "Where models run", "residency",
     "A residency says where an AI model runs; an information class allows models up to a residency."),
    ("SOURCE_TYPE_LABEL", "Source types", "source type", "A source type says where a knowledge base's documents come from."),
    ("SHARING_LABEL", "Sharing levels", "sharing level", "A sharing level says which departments may use a knowledge base."),
    ("RUN_STATE_LABEL", "Run states", "run state", "A run state says how a fetch or reprocessing of a source went."),
]


def build_glossary(ts: Ts):
    help_ = ts.strings(LABELS, "LEVEL_HELP")
    pages = ts.export(LABELS, "PAGE")
    sections = []
    for name, heading, word, lead in GLOSSARY:
        words = ts.strings(LABELS, name)
        explained = name == "LEVEL_LABEL"
        rows = (["| The admin UI says | In the API and logs | Meaning |", "|---|---|---|"] if explained
                else ["| The admin UI says | In the API and logs |", "|---|---|"])
        for code, label in words.items():
            rows.append(f"| *{label}* | `{code}` | {help_[code]} |" if explained else f"| *{label}* | `{code}` |")
        sections.append((heading, f"{lead} Each row is one {word}, in the admin UI's words and as the API and the logs "
                         "write it.\n\n" + "\n".join(rows)))
    if not isinstance(pages, dict):
        raise S.SourceError(LABELS, "PAGE is not an object literal")
    rows = ["| Page | What it is for |", "|---|---|"]
    for key, value in pages.items():
        if isinstance(value, dict) and isinstance(value.get("title"), str) and isinstance(value.get("description"), str):
            rows.append(f"| *{value['title']}* | {value['description']} |")
    if len(rows) < 5:
        raise S.SourceError(LABELS, "PAGE has too few pages with a title and a description")
    sections.append(("Pages", "The admin UI's pages are in its side menu. Each row is one page, by the name the menu "
                     "gives it.\n\n" + "\n".join(rows)))
    return sections


REFS = [
    Ref("error-codes", "Error codes and messages", "read", ["errors", "validation"],
        ["error message", "refusal", "felkod", "felkoder", "felmeddelande", "fel", "nekad", "går inte att spara"], [ERROR_CODES, MESSAGES, ADMIN_DESIGN],
        "Every error code the admin API answers with, and the message the admin UI shows for it.", build_error_codes),
    Ref("v-rules", "Cross-rules (V-rules)", "read", ["errors", "validation"],
        ["validation rule", "V-rule", "regel", "regler", "valideringsregel", "kontroll", "publiceringsregel"], [ADMIN_DESIGN, ERROR_CODES, MESSAGES],
        "The checks across objects that the admin API runs on save and publish, and the messages they answer with.",
        build_v_rules),
    Ref("needs-attention", "Needs attention kinds", "read", ["home", "monitoring"],
        ["attention", "alert", "warning", "kräver uppmärksamhet", "varning", "varningar", "larm", "avvikelse", "startsidan"], [ATTENTION, LABELS],
        "Every kind of item on Home's Needs attention, with the line it shows and why it is raised.", build_attention),
    Ref("settings", "Platform settings", "admin", ["settings", "platform"],
        ["configuration", "inställningar", "konfiguration", "plattformsinställningar", "standardvärde", "gräns"],
        [SETTINGS_PAGE, SETTINGS_FORM, LABELS, SETTINGS_ENDPOINTS, ADMIN_ASSISTANT_SETTINGS, PLATFORM_SETTINGS],
        "The sections and fields of Settings, with their limits and defaults where the code states them.",
        build_settings),
    Ref("roles-and-policies", "Roles and policies", "read", ["roles", "access"],
        ["permission", "access rights", "roll", "roller", "behörighet", "behörigheter", "vem får", "plattformsadministratör", "förvaltningsadministratör", "granskare", "redaktör", "läsbehörighet"], [PERMISSIONS, LABELS, POLICIES],
        "Which role holds which policy, the policies the admin API checks on every call.", build_roles),
    Ref("run-states", "Run states", "read", ["runs", "sources"], ["fetch", "sync", "körning", "hämtning", "status", "tillstånd", "körningsstatus", "pågår", "klar", "misslyckad", "avbruten"],
        [RUNS, LABELS], "The states a run of a source can be in, in the admin UI's words.", build_run_states),
    Ref("failure-reasons", "Failure reasons", "read", ["runs", "errors"],
        ["worker error", "failed run", "felorsak", "misslyckad körning", "varför misslyckades", "fel vid hämtning"], [MESSAGES],
        "The worker's codes for a failed or refused run, command or preview, and the text the admin UI shows.",
        build_failure_reasons),
    Ref("deny-codes", "Deny codes", "read", ["access", "assistants"],
        ["access denied", "refused", "nekad åtkomst", "åtkomst", "får inte använda", "nekas"], [ACCESS, LABELS],
        "The reasons the platform refuses a person or an application the use of an assistant.", build_deny_codes),
    Ref("security-events", "Security events", "admin", ["security", "operations"],
        ["SIEM", "audit", "säkerhetshändelse", "säkerhetshändelser", "säkerhetslogg", "logg"], [SECURITY_EVENTS],
        "The security events the services log for the organisation's SIEM, by id and name.", build_security_events),
    Ref("metrics", "Metrics", "admin", ["monitoring", "operations"],
        ["OpenTelemetry", "telemetry", "mätvärden", "mätvärde", "övervakning"], [METRICS_GLOB],
        "The metrics the services export, with their kind, unit and description.", build_metrics),
    Ref("glossary", "Glossary", "read", ["glossary"], ["terms", "words", "ordlista", "begrepp", "vad betyder", "ord", "termer"], [LABELS],
        "The admin UI's words for roles, information classes, residencies, source types, sharing levels, run states "
        "and pages, with the codes the API and the logs use.", build_glossary),
]


# ---------- Page files ----------
#
# A page file (handbook/pages/) is written by a person, from a skeleton this generator writes once: `--pages` writes the
# skeleton of every router route and tab that has no page file yet and never touches a file that exists. One file per
# route, `pages/<route>.md`, or per tab of a route whose view has tabs, `pages/<route>-<tab>.md` with the front matter
# route `<route>?tab=<tab>`; a part of a tab with a file of its own (PAGE_PARTS) is `pages/<route>-<part>.md`. The
# routes, their views, titles and roles are read from the router; the tabs and the skeleton's fields and actions from
# the view (see view_tabs and page_items).

ADMIN_UI = "src/admin-ui/src"
ROUTERS = [f"{ADMIN_UI}/router/index.ts", f"{ADMIN_UI}/platform/routes.ts"]
NAV = f"{ADMIN_UI}/router/nav.ts"
RESOURCES = f"{ADMIN_UI}/platform/resources.ts"

# Router routes that are not pages a person works on in the admin UI, so they have no page file, each with the reason.
# A redirect has no route name of its own, so it is not a route here.
ROUTES_WITHOUT_PAGE = {
    "forbidden": "the no-access page that an address the role may not open leads to; it says what happened itself",
    "help": "Help shows the handbook itself, its contents and each of its files",
    "not-found": "the page an unknown address shows",
    "setup": "the sign-in setup wizard, opened before anyone can sign in and outside the menu; the operations pages "
             "describe setting up sign-in",
}

# The title of a detail page whose router title is its list's (the menu highlights the list on it).
TITLES = {"assistant": "Assistant", "collection": "Knowledge base"}


@dataclass
class PagePart:
    """A part of a tab with a page file of its own: a place people ask about by name, too big for one section."""
    route: str
    tab: str
    slug: str
    title: str
    component: str


PAGE_PARTS = [
    PagePart("assistant", "build", "test-panel", "The assistant's test panel",
             f"{ADMIN_UI}/components/assistants/AssistantTestPanel.vue"),
]


@dataclass
class Route:
    """A named router route: its view, the title the menu and the browser tab give it, and who may open it."""
    name: str
    view: str
    title: str
    roles: str | None
    resource: str | None


@dataclass
class Tab:
    id: str
    label: str


@dataclass
class PageSpec:
    """One page file: its path in handbook/, its front matter route, title and policy, and where its skeleton comes
    from."""
    path: str
    route: str
    title: str
    policy: str
    view: str
    tab: Tab | None
    part: PagePart | None
    # The page's header, dialogs and drawers (outside every tab panel) are described here: on the first tab's file.
    common: bool


def _find(tokens: list, *seq, start: int = 0, end: int | None = None) -> int:
    """The index after the first run of `seq` in tokens[start:end], or -1."""
    stop = (len(tokens) if end is None else end) - len(seq) + 1
    for i in range(start, max(stop, start)):
        if all(tokens[i + k] == s for k, s in enumerate(seq)):
            return i + len(seq)
    return -1


def _close(tokens: list, i: int, source: str) -> int:
    """The index of the bracket that closes tokens[i]."""
    depth = 0
    for j in range(i, len(tokens)):
        kind, v = tokens[j]
        if kind == "p" and v in "{([":
            depth += 1
        elif kind == "p" and v in "})]":
            depth -= 1
            if depth == 0:
                return j
    raise S.SourceError(source, "unbalanced brackets")


def _path(tokens: list, i: int) -> list[str]:
    """The member path `A.b.c` that starts at tokens[i], as names."""
    out = []
    while i < len(tokens) and tokens[i][0] == "id":
        out.append(tokens[i][1])
        if tokens[i + 1:i + 2] != [("p", ".")]:
            break
        i += 2
    return out


def router_routes(ts: Ts) -> list[Route]:
    """The named routes of the router files' `RouteRecordRaw[]` arrays, in order. A redirect (`redirect: { name }`) names
    its target, not a route of its own, and is left out."""
    page = ts.export(LABELS, "PAGE")
    out = []
    for rel in ROUTERS:
        tokens = ts.tokens(rel)
        j = _find(tokens, ("id", "RouteRecordRaw"), ("p", "["), ("p", "]"), ("p", "="), ("p", "["))
        if j < 0:
            raise S.SourceError(rel, "no `const ...: RouteRecordRaw[] = [` array")
        records = []
        while tokens[j] != ("p", "]"):
            if tokens[j] == ("p", "{"):
                records.append(j)
                j = _close(tokens, j, rel)
            j += 1
        for j in records:
            end = _close(tokens, j, rel)
            at = _find(tokens, ("id", "name"), ("p", ":"), start=j + 1, end=end)
            redirect = _find(tokens, ("id", "redirect"), ("p", ":"), start=j + 1, end=end) >= 0
            if at < 0 or tokens[at][0] != "str" or redirect:
                continue
            name = tokens[at][1]
            at = _find(tokens, ("id", "import"), ("p", "("), start=j, end=end)
            if at < 0 or tokens[at][0] != "str":
                raise S.SourceError(rel, f"route {name} has no `component: () => import('...')`")
            target = tokens[at][1]
            view = f"{ADMIN_UI}/{target[2:]}" if target.startswith("@/") else (Path(rel).parent / target).as_posix()
            meta = _find(tokens, ("id", "meta"), ("p", ":"), ("p", "{"), start=j, end=end)
            meta_end = _close(tokens, meta - 1, rel) if meta >= 0 else -1
            at = _find(tokens, ("id", "title"), ("p", ":"), start=meta, end=meta_end) if meta >= 0 else -1
            ref = _path(tokens, at) if at >= 0 else []
            if ref[:1] != ["PAGE"] or not isinstance(title := S.member(page, ".".join(ref[1:]), LABELS, "PAGE"), str):
                raise S.SourceError(rel, f"route {name} has no `meta: {{ title: PAGE.<page>.title }}`")
            at = _find(tokens, ("id", "roles"), ("p", ":"), start=meta, end=meta_end) if meta >= 0 else -1
            roles = tokens[at][1] if at >= 0 and tokens[at][0] == "id" else None
            at = _find(tokens, ("id", "resource"), ("p", ":"), start=j, end=end)
            resource = tokens[at][1] if at >= 0 and tokens[at][0] == "str" else None
            out.append(Route(name, view, title, roles, resource))
    if len(out) < 5:
        raise S.SourceError(ROUTERS[0], f"found {len(out)} routes; expected more")
    return out


def route_policies() -> dict[str | None, str]:
    """The router's roles constants (nav.ts) → the policy of the permission matrix they stand for; None (any signed-in
    user) and the constant of every role → the policy every role holds."""
    data = json.loads(S.read(PERMISSIONS))["policies"]
    every = set().union(*map(set, data.values()))
    everyone = next((p for p, roles in data.items() if set(roles) == every), None)
    text = S.read(NAV)
    out = {m.group(1): m.group(2) for m in re.finditer(r"export const (\w+): Role\[\] = rolesFor\('([\w-]+)'\)", text)}
    for m in re.finditer(r"export const (\w+): Role\[\] = \[\.\.\.ROLES\]", text):
        out[m.group(1)] = everyone
    if not out or not everyone:
        raise S.SourceError(NAV, "no `export const X: Role[] = rolesFor('policy')` constants")
    out[None] = everyone
    return out


def vue_parts(rel: str) -> tuple[str, str]:
    """A single-file component's `<script setup>` and `<template>` (the outermost one)."""
    text = S.read(rel)
    script = re.search(r"<script setup[^>]*>(.*?)</script>", text, re.S)
    start, end = text.find("<template>"), text.rfind("</template>")
    if not script or start < 0 or end < start:
        raise S.SourceError(rel, "no <script setup> or <template>")
    return script.group(1), text[start + len("<template>"):end]


def label_aliases(script: str) -> dict[str, str]:
    """The names a script uses for the exports of labels.ts: `import { A, B as L } from '@/utils/labels'` and
    `const L = A`."""
    out = {}
    for m in re.finditer(r"import \{([^}]*)\} from '@/utils/labels'", script):
        for name in m.group(1).split(","):
            parts = name.split(" as ")
            if parts[0].strip():
                out[parts[-1].strip()] = parts[0].strip()
    for m in re.finditer(r"^const (\w+) = ([A-Z][A-Z_]*)$", script, re.M):
        if m.group(2) in out.values():
            out[m.group(1)] = m.group(2)
    return out


def label_text(ref: list[str], aliases: dict[str, str], ts: Ts) -> str | None:
    """The text of a labels.ts member a component names (`ASSISTANT.tabs.build`, `L.save`), or None when it is not a
    fixed text (a function, a lookup by key)."""
    if not ref or ref[0] not in aliases:
        return None
    try:
        value = S.member(ts.export(LABELS, aliases[ref[0]]), ".".join(ref[1:]), LABELS, aliases[ref[0]]) if ref[1:] \
            else None
    except S.SourceError:
        return None
    return value if isinstance(value, str) else None


def view_tabs(route: Route, ts: Ts) -> list[Tab]:
    """A view's tabs, each named in `?tab=`: its `const TABS = ['a', ...]`, else its
    `const tabs = [{ value: 'a', label }]`, else, for the generic platform page, its resource's `tabs` in resources.ts. Labels from the view's `X.tabs.<tab>`
    or the tab's `label`; the tab's id when neither resolves."""
    script, _ = vue_parts(route.view)
    tokens = S.ts_tokens(script, route.view)
    aliases = label_aliases(script)
    labels = {m.group(2): label_text(m.group(1).split("."), aliases, ts)
              for m in re.finditer(r"\b(\w+(?:\.\w+)*\.tabs\.([\w-]+))\b", script)}
    ids = S.ts_const(tokens, "TABS", route.view)
    if isinstance(ids, list) and ids and all(isinstance(t, str) for t in ids):
        return [Tab(t, labels.get(t) or t.capitalize()) for t in ids]
    tabs = S.ts_const(tokens, "tabs", route.view)
    if isinstance(tabs, list) and tabs and all(isinstance(t, dict) and isinstance(t.get("value"), str) for t in tabs):
        refs = [_path(t["label"].tokens, 0) if isinstance(t.get("label"), S.Opaque) else [] for t in tabs]
        return [Tab(t["value"], label_text(ref, aliases, ts) or labels.get(t["value"]) or t["value"].capitalize())
                for t, ref in zip(tabs, refs)]
    if route.resource:
        return resource_tabs(route.resource, ts)
    return []


def resource_tabs(resource: str, ts: Ts) -> list[Tab]:
    """A generic platform page's tabs (resources.ts `tabs: { list, others: [{ id, label }] }`): `list` first."""
    tokens = ts.tokens(RESOURCES)
    aliases = label_aliases(S.read(RESOURCES))
    at = _find(tokens, ("id", "id"), ("p", ":"), ("str", resource))
    if at < 0:
        raise S.SourceError(RESOURCES, f"no resource with id '{resource}'")
    depth, j = 0, at - 4
    while j >= 0 and not (depth == 0 and tokens[j] == ("p", "{")):
        depth += {"}": 1, "{": -1}.get(tokens[j][1], 0) if tokens[j][0] == "p" else 0
        j -= 1
    start = _find(tokens, ("id", "tabs"), ("p", ":"), ("p", "{"), start=at, end=_close(tokens, j, RESOURCES))
    if start < 0:
        return []
    end = _close(tokens, start - 1, RESOURCES)
    at = _find(tokens, ("id", "list"), ("p", ":"), start=start, end=end)
    out = [Tab("list", label_text(_path(tokens, at), aliases, ts) or "List")] if at >= 0 else []
    i = start
    while (i := _find(tokens, ("id", "id"), ("p", ":"), start=i, end=end)) >= 0:
        if tokens[i][0] == "str":
            lab = _find(tokens, ("id", "label"), ("p", ":"), start=i, end=end)
            out.append(Tab(tokens[i][1], label_text(_path(tokens, lab), aliases, ts) or tokens[i][1].capitalize()))
    return out


def page_specs(ts: Ts | None = None) -> list[PageSpec]:
    """The page files the router asks for: one per route, or per tab, and the parts (PAGE_PARTS)."""
    ts = ts or Ts()
    policies = route_policies()
    out = []
    for route in router_routes(ts):
        if route.name in ROUTES_WITHOUT_PAGE:
            continue
        if route.roles not in policies:
            raise S.SourceError(NAV, f"route {route.name}: no policy for the roles constant {route.roles}")
        policy = policies[route.roles]
        base = TITLES.get(route.name, route.title)
        tabs = view_tabs(route, ts)
        for tab in tabs or [None]:
            if tab is None:
                out.append(PageSpec(f"pages/{route.name}.md", route.name, base, policy, route.view, None, None, True))
            else:
                out.append(PageSpec(f"pages/{route.name}-{tab.id}.md", f"{route.name}?tab={tab.id}",
                                    f"{base}, {tab.label} tab", policy, route.view, tab, None, tab is tabs[0]))
        for part in PAGE_PARTS:
            if part.route == route.name:
                tab = next((t for t in tabs if t.id == part.tab), None)
                if tab is None:
                    raise S.SourceError(route.view, f"PAGE_PARTS names the tab {part.tab}, which {route.name} lacks")
                out.append(PageSpec(f"pages/{route.name}-{part.slug}.md", f"{route.name}?tab={part.tab}", part.title,
                                    policy, part.component, tab, part, False))
    return out


_REF = r"[A-Za-z_$][\w$]*(?:\.[\w$-]+)+"


def _element(template: str, start: int) -> str:
    """The element that starts at template[start] (`<tag ...>`), up to its closing tag."""
    tag = re.match(r"<([\w-]+)", template[start:]).group(1)
    depth = 0
    for m in re.finditer(rf"<{tag}\b[^>]*?(/?)>|</{tag}>", template[start:]):
        if m.group(0).startswith("</"):
            depth -= 1
        elif not m.group(1):
            depth += 1
        if depth == 0:
            return template[start:start + m.end()]
    return template[start:]


def tab_panels(template: str) -> tuple[dict[str, str], str]:
    """A view's tab panels (`<div id="x-panel-<tab>" role="tabpanel">`) by tab, and the template without them (the page's
    header, dialogs and drawers, common to every tab). A tab with two panels (one per case) gets both."""
    panels, rest = {}, template
    for m in re.finditer(r"<[\w-]+\s[^>]*?\bid=\"[\w-]*-panel-([\w-]+)\"[^>]*>", template):
        if 'role="tabpanel"' not in m.group(0):
            continue
        element = _element(template, m.start())
        panels[m.group(1)] = panels.get(m.group(1), "") + element
        rest = rest.replace(element, "", 1)
    return panels, rest


def _declarations(script: str, names: list[str]) -> str:
    """The text of the script's `const <name>` declarations among `names`, each up to the next top-level statement."""
    out = []
    for name in names:
        m = re.search(rf"^const {name}\b.*?(?=^(?:const|function|async function|let|watch|onMounted)\b|\Z)", script,
                      re.M | re.S)
        if m:
            out.append(m.group(0))
    return "\n".join(out)


def page_items(text: str, script: str, aliases: dict[str, str], ts: Ts) -> list[tuple[str, str]]:
    """The fields, actions, columns, cards and states a piece of template shows, as (kind, the UI's text): a field's
    `:label` or legend, a fold's summary, a button's or link's text, a confirmation's label, a menu item's label, a
    column of a table, a card's title and a badge's label. Texts that are not fixed (built from a function or a lookup)
    are left out."""
    found = []
    refs = text + "\n" + _declarations(script, list(dict.fromkeys(re.findall(r':(?:items|columns)="(\w+)"', text))))

    def add(kind, ref):
        value = label_text(ref.split("."), aliases, ts)
        if value:
            found.append((kind, value))

    text = re.sub(r'<span class="sr-only">.*?</span>', "", text, flags=re.S)
    moustache = rf"\{{\{{\s*({_REF})\s*\}}\}}"
    for m in re.finditer(rf'<([\w-]+)\b[^>]*?:label="({_REF})"|<legend[^>]*>\s*{moustache}|<summary[^>]*>\s*{moustache}', text):
        if m.group(1) in ("UiTabs", "UiMeter"):
            continue
        add("state" if m.group(1) == "UiBadge" else "field", m.group(2) or m.group(3) or m.group(4))
    for m in re.finditer(r"<(UiButton|RouterLink)\b[^>]*>(.*?)</\1>", text, re.S):
        for r in re.findall(rf"\{{\{{\s*({_REF})\s*\}}\}}", m.group(2)):
            add("action", r)
    for m in re.finditer(rf':confirm-label="({_REF})"', text):
        add("action", m.group(1))
    for m in re.finditer(rf"\{{\s*key: '[\w-]+', label: ({_REF})([^}}]*)\}}", refs):
        add("action" if "icon:" in m.group(2) else "column", m.group(1))
    for m in re.finditer(rf'<UiCard\b[^>]*:title="({_REF})"', text):
        add("card", m.group(1))
    return found


def _components(text: str, script: str, rel: str, skip: list[str]) -> list[str]:
    """The page's own components a piece of template uses (not the shared ui/ and layout/ ones), as repository paths."""
    imports = {m.group(1): m.group(2) for m in re.finditer(r"^import (\w+) from '([^']+\.vue)'", script, re.M)}
    out = []
    for name in dict.fromkeys(re.findall(r"<([A-Z]\w+)", text)):
        target = imports.get(name, "")
        if target.startswith("@/"):
            path = f"{ADMIN_UI}/{target[2:]}"
        elif target.startswith("./"):
            path = (Path(rel).parent / target).as_posix()
        else:
            continue
        if not re.search(r"/components/(ui|layout)/", path) and path not in skip:
            out.append(path)
    return out


def spec_items(spec: PageSpec, ts: Ts) -> list[tuple[str, str]]:
    """What a skeleton lists under What is on it: the items of the view's part (the tab's panels, the header and dialogs
    on the first tab, or the part's component) and of the page's own components that part uses, one level deep."""
    script, template = vue_parts(spec.view)
    skip = [p.component for p in PAGE_PARTS if spec.part is None]
    if spec.tab and not spec.part:
        panels, rest = tab_panels(template)
        text = panels.get(spec.tab.id, "") + (rest if spec.common else "")
    else:
        text = template
    aliases = label_aliases(script)
    found = page_items(text, script, aliases, ts)
    for component in _components(text, script, spec.view, skip):
        c_script, c_template = vue_parts(component)
        found += page_items(c_template, c_script, label_aliases(c_script), ts)
    seen, out = set(), []
    for kind, value in found:
        if value not in seen:
            seen.add(value)
            out.append((kind, value))
    return out


def yaml_value(text: str) -> str:
    """A front matter value, in double quotes when plain YAML would misread it (handbook/README.md, front matter)."""
    plain = not (text[:1] in "[]{}&*!|>'%@`#\"" or ": " in text or " #" in text)
    return text if plain else '"' + text.replace('"', '\\"') + '"'


def page_front_matter(spec: PageSpec) -> str:
    return "\n".join([
        "---",
        f"title: {yaml_value(spec.title)}",
        "kind: page",
        f"route: {spec.route}",
        f"policy: {spec.policy}",
        f"topics: [{spec.route.split('?')[0]}]",
        "also: []",
        f"since: {SINCE}",
        "generated: false",
        "---",
        "",
    ])


_ITEM_TODO = {
    "field": "TODO: what it means, its default, its limits, the error code it can raise, and who may change it.",
    "action": "TODO: what it does, when it is offered or greyed out, what the user sees after it, and who may use it.",
    "column": "TODO: what the column shows.",
    "state": "TODO: what the state means, when it shows and what to do about it.",
    "card": "TODO: what the card shows and when.",
}


def skeleton(spec: PageSpec, ts: Ts) -> str:
    """A page file's skeleton: front matter, the fixed sections, and one `###` per item of spec_items, each a TODO."""
    roles = ts.strings(LABELS, "ROLE_LABEL")
    holders = json.loads(S.read(PERMISSIONS))["policies"][spec.policy]
    who = ", ".join(roles.get(r, r) for r in roles if r in holders)
    out = [page_front_matter(spec), f"# {spec.title}", "",
           "## What it is for", "", "TODO: what the page is for, in the user's words.", "",
           "## Who sees it", "", f"TODO: who sees it and who may change what, per role. It opens for the policy "
           f"`{spec.policy}`: {who}.", "",
           "## What is on it", ""]
    items = spec_items(spec, ts)
    if not items:
        out += ["TODO: the fields, buttons and states, one `###` each.", ""]
    for kind, text in items:
        out += [f"### {text.rstrip('.:…').strip()}", "", _ITEM_TODO[kind], ""]
    out += ["## What you can do here", "", "TODO: the tasks, as numbered steps.", "",
            "## When something looks wrong", "", "TODO: the symptoms and what to do.", "",
            "## Related", "", "TODO: links to the related page files and reference.", ""]
    return "\n".join(out)


def write_skeletons() -> list[str]:
    """Writes the skeleton of every page file that does not exist yet; an existing file is never touched."""
    ts = Ts()
    written = []
    for spec in page_specs(ts):
        path = HANDBOOK / spec.path
        if not path.exists():
            write_text(path, skeleton(spec, ts))
            written.append(f"handbook/{spec.path}")
    return written


# ---------- Manifest and bundle ----------

def version() -> str:
    """The repository's version, as Directory.Build.props states it (a release passes its own: --version)."""
    m = re.search(r"<Version>([^<]+)</Version>", S.read("Directory.Build.props"))
    if not m:
        raise S.SourceError("Directory.Build.props", "no <Version>")
    return m.group(1)


def content(data: bytes, name: str) -> bytes:
    """A text file with LF line ends, so a checkout's line ends do not change its hash."""
    return data.replace(b"\r\n", b"\n") if name.endswith((".md", ".json", ".txt", ".svg")) else data


def bundle_files(generated: dict[str, str]) -> list[tuple[str, str, bytes]]:
    """(path in the bundle, path in the repository, content) of every bundle file, the generated ones as generated."""
    files = []
    for path in sorted(HANDBOOK.rglob("*")):
        rel = path.relative_to(HANDBOOK).as_posix()
        if not path.is_file() or rel in ("README.md", "manifest.json") or any(p.startswith(".") for p in rel.split("/")):
            continue
        if rel.startswith("operations/"):
            raise S.SourceError(f"handbook/{rel}", "operations/ is listed from docs/, not kept in handbook/")
        data = generated[rel].encode("utf-8") if rel in generated else path.read_bytes()
        files.append((rel, f"handbook/{rel}", content(data, rel)))
    for rel, text in generated.items():
        if not (HANDBOOK / rel).is_file():
            files.append((rel, f"handbook/{rel}", text.encode("utf-8")))
    for path in sorted((ROOT / "docs").glob("*.md")):
        if path.name not in OPERATIONS_EXCLUDED:
            files.append((f"operations/{path.name}", f"docs/{path.name}", content(path.read_bytes(), path.name)))
    return sorted(files)


def manifest(files: list[tuple[str, str, bytes]], ver: str) -> str:
    entries = [{"path": p, "source": s, "sha256": hashlib.sha256(data).hexdigest()} for p, s, data in files]
    return json.dumps({"version": ver, "files": entries}, indent=2, ensure_ascii=False) + "\n"


def generate() -> tuple[dict[str, str], str]:
    """The generated reference (path in handbook/ → text) and the manifest's text."""
    ts = Ts()
    generated = {f"reference/{r.name}.md": render(r, ts) for r in REFS}
    return generated, manifest(bundle_files(generated), version())


def stale() -> list[str]:
    """The generated files that differ from what generate() writes, and reference files it does not write. The manifest is
    built too (and not compared), so a file the bundle cannot take fails here as well."""
    generated, _ = generate()
    out = []
    for rel, text in generated.items():
        path = HANDBOOK / rel
        if not path.is_file() or content(path.read_bytes(), rel) != text.encode("utf-8"):
            out.append(f"handbook/{rel}")
    for path in sorted(REFERENCE.glob("*")):
        if path.is_file() and f"reference/{path.name}" not in generated and not path.name.startswith("."):
            out.append(f"handbook/reference/{path.name} (not generated: remove it)")
    return out


def write_text(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def main(argv: list[str]) -> int:
    try:
        if argv[:1] == ["--check"]:
            files = stale()
            for f in files:
                print(f"{f}: stale; run python3 -I scripts/handbook/generate.py")
            print(f"{len(files)} stale")
            return 1 if files else 0
        if argv[:1] == ["--bundle"] and len(argv) in (2, 4) and (len(argv) == 2 or argv[2] == "--version"):
            out = Path(argv[1]).resolve()
            ver = argv[3] if len(argv) == 4 else version()
            generated, _ = generate()
            files = bundle_files(generated)
            if out.exists():
                shutil.rmtree(out)
            for rel, _, data in files:
                (out / rel).parent.mkdir(parents=True, exist_ok=True)
                (out / rel).write_bytes(data)
            write_text(out / "manifest.json", manifest(files, ver))
            print(f"Wrote {len(files)} files and manifest.json ({ver}) into {out}")
            return 0
        if argv == ["--pages"]:
            written = write_skeletons()
            for path in written:
                print(f"Wrote the skeleton {path}")
            print(f"{len(written)} page skeletons written")
            return 0
        if argv:
            print(__doc__)
            return 2
        generated, _ = generate()
        for path in REFERENCE.glob("*.md"):
            if f"reference/{path.name}" not in generated:
                path.unlink()
        for rel, text in generated.items():
            write_text(HANDBOOK / rel, text)
        print(f"Wrote {len(generated)} reference files")
        return 0
    except S.SourceError as e:
        print(f"error: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
