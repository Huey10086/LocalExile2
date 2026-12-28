"""Compares a stored reference with the facts of a new build: the id map, the shift table, the layout changes, and what
is safe, needs a person, or is unknown (Agents/docs/poe2-update-check.md)."""
import difflib
import os
import re

import match


def fields(layout):
    """A layout's tokens; a helper's group stays one token."""
    out, depth, word = [], 0, ''
    for c in layout or '':
        if c == ' ' and not depth:
            if word: out.append(word)
            word = ''
            continue
        depth += (c == '(') - (c == ')')
        word += c
    return out + [word] if word else out


def layout_change(a, b):
    """[text] of the fields that differ, by their number (the u16 id of a C→S message is field 0)."""
    x, y, out = fields(a), fields(b), []
    for op, i, k, j, n in difflib.SequenceMatcher(None, x, y, autojunk=False).get_opcodes():
        if op == 'insert': out.append(f'before field {i}: + {" ".join(y[j:n])}')
        elif op == 'delete': out.append(f'field {i}: - {" ".join(x[i:k])}')
        elif op == 'replace': out.append(f'field {i}: {" ".join(x[i:k])} -> {" ".join(y[j:n])}')
    return out


def message_layouts(facts, i):
    """{which code writes or reads it: layout}."""
    out = {}
    if i in facts['cs']: out['C→S'] = ' | '.join(sorted({w['layout'] for w in facts['cs'][i]['writers']}))
    for o in facts['sc'].get(i, []): out['S→C ' + o['factory']] = o['layout'] or ''
    return out


def size(facts, i):
    s = {w['bytes'] for w in facts['cs'].get(i, {}).get('writers', [])}
    return s.pop() if len(s) == 1 else None


def server_ids(repo):
    """{code id: [names]} of the message ids the server's code names."""
    out = {}
    folder = os.path.join(repo, 'src', 'GameServer.Core', 'Protocol', 'Instance')
    for base, _, files in os.walk(folder):
        for f in files:
            if not f.endswith('.cs') or f.endswith('.g.cs'): continue
            with open(os.path.join(base, f), encoding='utf-8') as h:
                for x in re.finditer(r'ushort\s+(\w*Id)\s*=\s*0x([0-9a-fA-F]+)\b', h.read()):
                    out.setdefault(int(x[2], 16), []).append(f'{f[:-3]}.{x[1]}')
    return out


def shift_table(ids):
    """[(first code id, shift)] of the paired ids. An entry starts at the first pair that has its shift, so an unknown id
    just below it is not claimed."""
    out = []
    for code, wire in sorted(ids):
        if not out or out[-1][1] != wire - code: out.append((code, wire - code))
    return out


def ranges(numbers):
    out = []
    for n in sorted(numbers):
        if out and out[-1][1] == n - 1: out[-1][1] = n
        else: out.append([n, n])
    return out


def messages(old, new, repo):
    """The message part of the comparison."""
    pairs = match.pair(old, new)
    used = server_ids(repo)
    codes = old['codes']
    rows, taken = [], {r['new'] for r in pairs.values() if r['new'] is not None}
    for i, r in sorted(pairs.items()):
        code = codes.get(i)
        row = dict(old=f'{i:#x}', new=None if r['new'] is None else f'{r["new"]:#x}', code=None if code is None else f'{code:#x}',
                   name=old['layouts'].get(i, [None])[0], confidence=r['confidence'], evidence=r.get('evidence'),
                   server=used.get(code, []) if code is not None else [], layouts=message_layouts(old, i))
        if r['new'] is None:
            row['reason'] = r['reason']
            candidate, row['order'] = match.bounded(pairs, i, new, old)
            if candidate is not None:
                row['candidate'] = f'{candidate:#x}'
                there = message_layouts(new, candidate)
                fields_ = [t for k in sorted(set(there) & set(row['layouts'])) for t in layout_change(row['layouts'][k], there[k])]
                row['candidateLayout'] = ('same' if there == row['layouts'] else 'would change: ' + ', '.join(fields_) if fields_
                                          else 'not known in both')
            else:
                lo = max((q['new'] for k, q in pairs.items() if k < i and q['new'] is not None), default=0)
                hi = min((q['new'] for k, q in pairs.items() if k > i and q['new'] is not None), default=0x500)
                mine = match.direction(old, i)
                row['places'] = {f'{j:#x}': message_layouts(new, j) for j in range(lo + 1, hi)
                                 if match.direction(new, j) and (not mine or match.direction(new, j) & mine)}
        else:
            j = r['new']
            was, now = row['layouts'], message_layouts(new, j)
            changed = {k: dict(old=was.get(k), new=now.get(k), fields=layout_change(was.get(k), now.get(k)))
                       for k in sorted(set(now) | set(was)) if now.get(k) != was.get(k)}
            row.update(changed=changed or None, bytes=[size(old, i), size(new, j)] if i in old['cs'] else None)
        rows.append(row)
    fresh = [dict(new=f'{j:#x}', layouts=message_layouts(new, j),
                  candidateOf=[r['old'] for r in rows if r.get('candidate') == f'{j:#x}'])
             for j in sorted(set(new['cs']) | set(new['sc']) | set(new['cases'])) if j not in taken]
    table = shift_table((int(r['code'], 16), int(r['new'], 16)) for r in rows if r['new'] and r['code'])
    unpinned = ranges(int(r['code'], 16) for r in rows if not r['new'] and r['code'])
    return dict(messages=rows, notPaired=fresh, shifts=[[f'{a:#x}', d] for a, d in table],
                shiftText=','.join(f'{a:x}:{d}' for a, d in table), unpinned=[[f'{a:#x}', f'{b:#x}'] for a, b in unpinned],
                newToOld={r['new']: r['old'] for r in rows if r['new']})


def sort_out(protocol):
    """(safe, needs review, unknown) of the messages."""
    safe, review, unknown = [], [], []
    for r in protocol['messages']:
        if r['new'] is None: unknown.append(r)
        elif r['changed'] or r['confidence'] != 'unique': review.append(r)
        else: safe.append(r)
    return safe, review, unknown


def live(protocol):
    """[(message, what is in doubt)] that only the real client can settle. A client message with a wrong length or id
    breaks the stream after it even when the server does nothing with it, so every doubtful one is listed; of the
    server's own messages, those its code names."""
    out = []
    for r in protocol['messages']:
        sent = 'C→S' in r['layouts']
        if r['new'] is None:
            would = r.get('candidateLayout', '').startswith('would')
            if r['server'] or would and sent or sent and not r.get('candidate'):
                out.append((r, 'id' + (' and layout' if would else '')))
        elif r['changed']:
            if sent or r['server']: out.append((r, 'layout' + ('' if r['confidence'] == 'unique' else ' and id')))
        elif r['confidence'] != 'unique' and r['server']: out.append((r, 'id'))
    return out
