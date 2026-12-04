#!/usr/bin/env python3
"""Check the handbook's evaluation set (admin design §19.5, to-verify #193).

Run from anywhere: python3 -I scripts/evaluation/handbook/check_set.py [questions.jsonl]

Faults (exit 1): a line that is not a JSON object, a missing or unknown field, a duplicate id, a value outside its
enum, a page that is not in the handbook's bundle (as scripts/handbook/generate.py lists it), or a section (or an `also` section) that is not a heading of
level 2 or deeper of that page, compared on the exact text after the #s.

Warning (exit 0): a question that shares a run of 4 or more consecutive words with its section's heading or the
first 40 words of the section, i.e. wording copied from the answer, which makes recall worthless. Text the question
quotes in double quotes is left out of the comparison, since a pasted error message is copied from the UI by
definition. Step 0's twenty baseline questions keep their wording so that the comparison with step 0 holds, so their
overlaps are listed apart and are not warnings.

Prints the counts by language, kind and page, and the bundle pages no question points to.
Stdlib only.
"""
import collections
import importlib.util
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
DEFAULT = Path(__file__).resolve().parent / 'questions.jsonl'

FIELDS = {'id', 'lang', 'question', 'page', 'section', 'also', 'kind', 'baseline'}
REQUIRED = FIELDS - {'also'}
LANGS = {'sv', 'en'}
KINDS = {'how-to', 'what-is', 'why', 'troubleshoot', 'who-can', 'operator'}
ID = re.compile(r'^hb-\d{3}$')
RUN = 4
LEAD_WORDS = 40


def bundle():
    """Bundle path -> repository path of every file of the handbook's bundle, as generate.py lists them. The manifest is
    written only into a bundle (#1324), so the list is taken from the script that writes it."""
    spec = importlib.util.spec_from_file_location('handbook_generate', ROOT / 'scripts' / 'handbook' / 'generate.py')
    generate = importlib.util.module_from_spec(spec)
    sys.modules['handbook_generate'] = generate
    spec.loader.exec_module(generate)
    generated, _ = generate.generate()
    return {path: source for path, source, _ in generate.bundle_files(generated)}


def sections(text):
    """Heading text -> body text, for every heading of level 2 or deeper outside code fences."""
    out, cur, fence = {}, None, False
    for line in text.split('\n'):
        if line.lstrip().startswith('```'):
            fence = not fence
        m = None if fence else re.match(r'^(#{2,6})\s+(.*?)\s*#*\s*$', line)
        if m:
            cur = m.group(2)
            out.setdefault(cur, [])
        elif cur is not None:
            out[cur].append(line)
    return {h: '\n'.join(b) for h, b in out.items()}


def words(text):
    text = re.sub(r'\]\([^)]*\)', ']', text)  # drop link targets
    text = re.sub(r'^---\n.*?\n---\n', '', text, flags=re.S)
    return re.findall(r"[0-9a-zåäöéü]+(?:['’][a-z]+)?", text.lower())


def unquoted(question):
    return re.sub(r'"[^"]*"|“[^”]*”', ' ', question)


def runs(ws, n=RUN):
    return {tuple(ws[i:i + n]) for i in range(len(ws) - n + 1)}


def main():
    path = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT
    manifest = bundle()
    cache = {}

    def page_sections(page):
        if page not in cache:
            cache[page] = sections((ROOT / manifest[page]).read_text(encoding='utf-8'))
        return cache[page]

    faults, warnings, baseline_overlaps = [], [], []
    ids = set()
    rows = []
    for n, line in enumerate(path.read_text(encoding='utf-8').splitlines(), 1):
        if not line.strip():
            continue
        where = f'line {n}'
        try:
            q = json.loads(line)
        except json.JSONDecodeError as e:
            faults.append(f'{where}: not JSON ({e})')
            continue
        if not isinstance(q, dict):
            faults.append(f'{where}: not a JSON object')
            continue
        where = f"line {n} ({q.get('id', '?')})"
        missing, unknown = REQUIRED - q.keys(), q.keys() - FIELDS
        if missing:
            faults.append(f'{where}: missing {sorted(missing)}')
        if unknown:
            faults.append(f'{where}: unknown fields {sorted(unknown)}')
        if missing:
            continue
        if not isinstance(q['id'], str) or not ID.match(q['id']):
            faults.append(f"{where}: id {q['id']!r} is not hb-NNN")
        elif q['id'] in ids:
            faults.append(f"{where}: duplicate id {q['id']}")
        ids.add(q['id'])
        if q['lang'] not in LANGS:
            faults.append(f"{where}: lang {q['lang']!r} not in {sorted(LANGS)}")
        if q['kind'] not in KINDS:
            faults.append(f"{where}: kind {q['kind']!r} not in {sorted(KINDS)}")
        if not isinstance(q['baseline'], bool):
            faults.append(f'{where}: baseline is not true or false')
        if not isinstance(q['question'], str) or len(q['question'].split()) < 3:
            faults.append(f'{where}: question is not a sentence')
            continue
        targets = [(q['page'], q['section'], 'section')]
        also = q.get('also', [])
        if not isinstance(also, list):
            faults.append(f'{where}: also is not a list')
            also = []
        for a in also:
            if not isinstance(a, dict) or set(a) != {'page', 'section'}:
                faults.append(f'{where}: an also entry is not {{"page", "section"}}: {a!r}')
                continue
            if (a['page'], a['section']) == (q['page'], q['section']):
                faults.append(f'{where}: also repeats the section')
            targets.append((a['page'], a['section'], 'also'))
        ok = True
        for page, section, what in targets:
            if page not in manifest:
                faults.append(f'{where}: {what} page {page!r} is not in the manifest')
                ok = False
            elif section not in page_sections(page):
                faults.append(f'{where}: {what} {section!r} is not a heading of {page}')
                ok = False
        if not ok:
            continue
        rows.append(q)
        body = page_sections(q['page'])[q['section']]
        answer = runs(words(q['section'])) | runs(words(body)[:LEAD_WORDS])
        shared = runs(words(unquoted(q['question']))) & answer
        if shared:
            line_ = f"{q['id']}: shares {' / '.join(' '.join(r) for r in sorted(shared))!r} with {q['page']} › {q['section']}"
            (baseline_overlaps if q['baseline'] is True else warnings).append(line_)

    def table(title, counter):
        print(f'\n{title}:')
        for k, v in sorted(counter.items(), key=lambda kv: (-kv[1], kv[0])):
            print(f'  {v:4d}  {k}')

    print(f'{path.relative_to(ROOT) if path.is_relative_to(ROOT) else path}: {len(rows)} questions checked')
    table('By lang', collections.Counter(q['lang'] for q in rows))
    table('By kind', collections.Counter(q['kind'] for q in rows))
    table('Baseline (step 0)', collections.Counter('baseline' if q['baseline'] else 'new' for q in rows))
    table('By folder', collections.Counter(q['page'].split('/')[0] for q in rows))
    table('By page', collections.Counter(q['page'] for q in rows))
    used = {q['page'] for q in rows} | {a['page'] for q in rows for a in q.get('also', [])}
    print('\nBundle pages no question points to (section or also):')
    for p in sorted(set(manifest) - used):
        print(f'  {p}')
    if baseline_overlaps:
        print('\nBaseline questions kept in step 0\'s wording that share 4+ words with their section (not a warning):')
        for w in baseline_overlaps:
            print(f'  {w}')
    if warnings:
        print(f'\nWarnings: {len(warnings)} question(s) share 4+ consecutive words with their section (copied wording):')
        for w in warnings:
            print(f'  {w}')
    if faults:
        print(f'\nFaults: {len(faults)}')
        for f in faults:
            print(f'  {f}')
        return 1
    print(f'\nOK: no faults, {len(warnings)} warning(s).')
    return 0


if __name__ == '__main__':
    sys.exit(main())
