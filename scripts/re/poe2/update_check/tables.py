"""The game tables of one build, reduced to what an update can change under the server: rows, row size, content hash and
a short hash of each row's Id (Agents/docs/poe2-update-check.md). Row numbers go on the wire: a stat key is the row of
Stats plus 1. No text of the tables is kept.
"""
import base64
import hashlib
import json
import os
import re
import struct

import dat
from index import digest

PREFIX, SUFFIX = 'Data_Balance_', '.datc64'


def used(repo):
    """The tables the generators and the server name: only their rows are followed."""
    out = set()
    for root in ('scripts/re/poe2', 'src'):
        for folder, dirs, files in os.walk(os.path.join(repo, root)):
            dirs[:] = [d for d in dirs if d not in ('bin', 'obj', 'references')]
            for f in files:
                if f.endswith(('.py', '.cs')):
                    with open(os.path.join(folder, f), encoding='utf-8') as h: out |= set(re.findall(r'''["']([A-Z][A-Za-z0-9]+)["']''', h.read()))
    return out


def id_hash(text):
    return hashlib.blake2b(text.encode(), digest_size=5).digest()


def ids(d, rows, size, cols):
    """The Id column of a table (its Name where it has no Id), or None."""
    at = 0
    for c in cols:
        if c.get('name') in ('Id', 'Name') and c['type'] == 'string' and not c.get('array'): break
        at += dat.width(c)
    else:
        return None
    var = 4 + rows * size
    out = []
    for i in range(rows):
        p = var + struct.unpack_from('<Q', d, 4 + i * size + at)[0]
        e = p
        while d[e:e + 2] not in (b'\0\0', b''): e += 2
        out.append(d[p:e].decode('utf-16le', 'replace'))
    return out if len(set(out)) == rows else None


def names(cache):
    return sorted(f[len(PREFIX):-len(SUFFIX)] for f in os.listdir(cache) if f.startswith(PREFIX) and f.endswith(SUFFIX))


def snapshot(cache, follow):
    """{table: dict(rows, size, sha, schema, ids)} of the tables in a cache folder; ids for the tables in follow."""
    out = {}
    for name in names(cache):
        path = os.path.join(cache, PREFIX + name + SUFFIX)
        if not os.path.exists(path): continue
        with open(path, 'rb') as f: d = f.read()
        var = d.find(b'\xbb' * 8, 4)
        rows = struct.unpack_from('<I', d, 0)[0]
        if var < 0 or (rows and (var - 4) % rows): continue
        size = (var - 4) // rows if rows else 0
        try:
            cols = dat.columns(name)
        except SystemExit:
            cols = None
        row = dict(rows=rows, size=size, sha=hashlib.sha256(d).hexdigest()[:24], schema=sum(dat.width(c) for c in cols) if cols else None)
        got = ids(d, rows, size, cols) if name in follow and rows and cols and row['schema'] <= size else None
        if got: row['ids'] = base64.b64encode(b''.join(id_hash(x) for x in got)).decode()
        out[name] = row
    return out


def unpack(row):
    raw = base64.b64decode(row['ids']) if row.get('ids') else b''
    return [raw[i:i + 5] for i in range(0, len(raw), 5)]


def compare(old, new):
    """([dict(table, change, ...)] of the tables in both that differ, the number of equal ones). A row size the schema
    does not add up to means new columns nobody has named yet."""
    out, same = [], 0
    for name, a in sorted(old.items()):
        b = new.get(name)
        if not b: continue
        if a['sha'] == b['sha']:
            same += 1
            continue
        r = dict(table=name, rows=[a['rows'], b['rows']], rowSize=[a['size'], b['size']], schemaBytes=b['schema'])
        x, y = unpack(a), unpack(b)
        if x and y:
            at = {k: i for i, k in enumerate(y)}
            first = next((i for i, (p, q) in enumerate(zip(x, y)) if p != q), min(len(x), len(y)))
            r.update(firstDifference=first, moved=sum(1 for i, k in enumerate(x) if k in at and at[k] != i),
                     removed=sum(1 for k in x if k not in at), added=len(set(y) - set(x)))
        r['change'] = ('columns' if a['size'] != b['size'] else 'rows' if r.get('moved') or r.get('removed') or a['rows'] != b['rows']
                       else 'values')
        out.append(r)
    return out, same


# ---------------------------------------------------------------------------------------------------------- stat keys

PAIR = re.compile(r'(\w+)\s*(?:=>|=|\()\s*[^\n;]{0,40}?Is100\s*\?\s*(?:\(\w+\))?0x([0-9a-fA-F]+)u?\s*:\s*(?:\(\w+\))?0x([0-9a-fA-F]+)')
TUPLES = re.compile(r'\[([\w.]+)\][^\n;]{0,40}?Is100\s*\?\s*\(0x([0-9a-f]+)u, 0x([0-9a-f]+)u\)\s*:\s*\(0x([0-9a-f]+)u, 0x([0-9a-f]+)u\)')
NAMED = re.compile(r'\["([^"]+)"\]\s*=\s*0x([0-9a-f]+)')


def stat_keys(repo, stats_055, stats_100, base_is_100, stats_new):
    """The stat keys written in the server's code, moved to a new build by the hashed names of their rows.

    An inline pair (`Is100 ? a : b`) counts as a stat key when both values name the same stat in their builds; the other
    pairs are listed as constants a person has to check. The named table is checked by name, so its result is exact."""
    a, b, new = unpack(stats_055), unpack(stats_100), unpack(stats_new)
    where = {k: i + 1 for i, k in enumerate(new)}
    out, constants = [], []

    def row(l, key): return l[key - 1] if 0 < key <= len(l) else None

    def moved(name, file, x, y):
        if row(b, x) is None or row(b, x) != row(a, y):
            constants.append(dict(name=name, file=file, value=f'{x if base_is_100 else y:#x}'))
            return
        key = x if base_is_100 else y
        to = where.get(row(b, x))
        out.append(dict(name=name, file=file, old=f'{key:#x}', new=f'{to:#x}' if to else None))
    root = os.path.join(repo, 'src')
    for folder, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
        for f in files:
            if not f.endswith('.cs'): continue
            with open(os.path.join(folder, f), encoding='utf-8') as h: text = h.read()
            if 'Is100' not in text: continue
            name = os.path.relpath(os.path.join(folder, f), repo).replace(os.sep, '/')
            for x in PAIR.finditer(text): moved(x[1], name, int(x[2], 16), int(x[3], 16))
            for x in TUPLES.finditer(text):
                for i in (0, 1): moved(f'{x[1]}[{i}]', name, int(x[2 + i], 16), int(x[4 + i], 16))
    table = os.path.join(root, 'GameServer.Core', 'World', 'Poe2SkillStatKeys100.cs' if base_is_100 else 'Poe2SkillStatKeys.cs')
    named = []
    with open(table, encoding='utf-8') as h:
        for x in NAMED.finditer(h.read()):
            to = where.get(id_hash(x[1]))
            named.append(dict(name=x[1], old=f'0x{x[2]}', new=f'{to:#x}' if to else None))
    return dict(inline=out, constants=constants, table=named, file=os.path.basename(table))
