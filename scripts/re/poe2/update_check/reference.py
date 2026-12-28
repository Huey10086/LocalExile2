"""The stored form of one client build (Agents/docs/poe2-update-check.md): references/<build>.json.gz. Hashes, counts, ids,
layouts and addresses; no instruction, string or table text of the game. With it the old executable is not needed again.
"""
import gzip
import json
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
FOLDER = os.path.join(HERE, 'references')
FORMAT = 1
BY_ID = 'cs', 'sc', 'cases', 'codes', 'layouts'


def path(build):
    return os.path.join(FOLDER, f'{build}.json.gz')


def save(ref, file):
    os.makedirs(os.path.dirname(os.path.abspath(file)), exist_ok=True)
    text = json.dumps({**ref, 'format': FORMAT}, separators=(',', ':'), sort_keys=True)
    with open(file, 'wb') as f:
        f.write(gzip.compress(text.encode(), 9, mtime=0))       # the same reference gives the same file


def load(build_or_file):
    file = build_or_file if os.path.isfile(build_or_file) else path(build_or_file)
    if not os.path.exists(file):
        raise SystemExit(f'no reference for {build_or_file}; there are: ' + ', '.join(sorted(f[:-8] for f in os.listdir(FOLDER))))
    with gzip.open(file, 'rt', encoding='utf-8') as f: ref = json.load(f)
    if ref.get('format') != FORMAT: raise SystemExit(f'{file}: format {ref.get("format")}, this tool reads {FORMAT}')
    for k in BY_ID: ref[k] = {int(i): v for i, v in ref.get(k, {}).items()}
    return ref


def parse_shifts(text):
    """Poe2WireIds.Parse's form: "9b:1,2f0:6", hexadecimal first code id, decimal shift."""
    out = sorted((int(a, 16), int(b)) for a, b in (p.split(':') for p in text.replace(' ', '').split(',') if p))
    if any(b[1] < a[1] for a, b in zip(out, out[1:])): raise SystemExit('id shifts must grow with the id: an update only inserts ids')
    return out


def to_wire(shifts, code):
    return code + next((d for s, d in reversed(shifts) if s <= code), 0)


def codes(shifts, wires):
    """{wire id: code id} for the ids the table gives; an inserted id has none."""
    back = {to_wire(shifts, c): c for c in range(1, 0x500)}
    return {w: back[w] for w in wires if w in back}


ENTRY = re.compile(r'new\(0x([0-9a-f]+), 0x([0-9a-f]+), "([^"]*)", (?:"([^"]*)"|null)\)')


def layouts(file):
    """{wire id: [name, framing layout or None]} of a Poe2ClientLayouts*.g.cs."""
    with open(file, encoding='utf-8') as f: return {int(x[2], 16): [x[3], x[4]] for x in ENTRY.finditer(f.read())}
