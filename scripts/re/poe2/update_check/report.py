"""Writes a comparison: report.json, report.md and the proposed C#, all into the output folder and never into src/."""
import json
import os

import compare as cmp


def table(rows, head):
    if not rows: return ['None.', '']

    def cell(x): return str('' if x is None else x).replace('|', '\\|')
    return ['| ' + ' | '.join(head) + ' |', '|' + '---|' * len(head)] + ['| ' + ' | '.join(cell(c) for c in r) + ' |' for r in rows] + ['']


def names(r):
    return ', '.join(n.split('.')[-1] for n in r['server'][:2]) or r['name'] or ''


def markdown(res):
    m = res['protocol']
    safe, review, unknown = cmp.sort_out(m)
    keys, off, tables = res.get('statKeys'), res.get('offence'), res.get('tables')
    constants = res['constants']
    out = [f"# Update check: {res['base']} to {res['build']}", '',
           f"Executable: {res['exe']['size']:,} bytes, SHA-256 `{res['exe']['sha256']}`.", '',
           *([f"**This is the same executable as build {res['base']}: the update is not installed there.**", ''] if res.get('sameExe') else []),
           '| | Count |', '|---|---|',
           f'| Messages safe to apply (one strong content match, same layout) | {len(safe)} |',
           f'| Messages that need review | {len(review)} |',
           f'| Messages unknown | {len(unknown)} (the server names {sum(bool(r["server"]) for r in unknown)} of them) |',
           f"| Ids of the new build without a pair | {len(m['notPaired'])} |", '']

    doubtful = cmp.live(m)
    out += ['## Check live', '',
            'What only the real client can settle, on the local server. Client messages (C→S): record them with '
            '`Game_POE2_PROTOCOL_LOG` and compare them with the layouts. Server messages (S→C): the client acts on them, or it disconnects.', '']
    out += table([(', '.join(r['layouts']), names(r), r['old'], r['code'], r['new'] or (f"{r['candidate']}?" if r.get('candidate') else 'one of ' + ', '.join(r.get('places') or ['?'])),
                   what, r['confidence']) for r, what in sorted(doubtful, key=lambda x: 'C→S' not in x[0]['layouts'])],
                 ['Direction', 'Name', 'Old wire', 'Code', 'New wire', 'In doubt', 'Match'])
    out += ['## Safe to apply', '', f'- The ids of {len(safe)} messages, each paired by its own code (the list is in `report.json`).']
    if keys:
        out.append(f"- {sum(bool(k['new']) for k in keys['table'] + keys['inline'])} stat keys, found by the stat's name (`StatKeys.proposed.txt`).")
    for n, c in constants.items():
        if c['status'] == 'same': out.append(f"- {n}: still {c['new']}.")
        if c['status'] == 'changed' and not c['places'].startswith('1 '):
            out.append(f"- {n} (`{c['used']}`): {c['old']} -> **{c['new']}**; {c['places']} places agree.")
    for b, p in res['patches'].items():
        if p['all']: out.append(f'- Client patches: every site of build {b} in `patch_position.py` matches exactly once.')
    walk = res['walkRecord']
    if walk['all']: out.append(f"- Optional walk record patch: every place of build {walk['build']} in `patch_walk_record.py` is where it was.")
    if res['loginKeys']['status'] == 'fits': out.append('- Login key blobs: a known layout fits.')
    if off:
        out.append(f"- {off['replay']['same']} offence calculators give the committed results ({off['replay']['cases']} cases of {', '.join(off['replay']['vectors'])}).")

    out += ['', '## Needs review', '',
            'Messages whose layout changed. Read the writer or reader before using the new layout: a compiler that only orders the '
            'code differently shows here too.', '']
    out += table([(r['old'], r['code'], r['new'], names(r), r['confidence'],
                   f"{r['bytes'][0] or '?'} -> {r['bytes'][1] or '?'}" if r['bytes'] and any(r['bytes']) else '',
                   '; '.join(f"{k}: " + ', '.join(c['fields']) for k, c in r['changed'].items())) for r in review if r['changed']],
                 ['Old wire', 'Code', 'New wire', 'Name', 'Match', 'Bytes', 'Fields'])
    out += ['Messages with the same layout but a weaker match:', '']
    out += table([(r['old'], r['code'], r['new'], names(r), r['confidence'], ', '.join(r['evidence'])) for r in review if not r['changed']],
                 ['Old wire', 'Code', 'New wire', 'Name', 'Match', 'Evidence'])
    other = [f"- {n} (`{c['used']}`): {c['old']} -> **{c['new']}**, read from one place only." for n, c in constants.items()
             if c['status'] == 'changed' and c['places'].startswith('1 ')]
    if not any(p['all'] for p in res['patches'].values()):
        near = max(res['patches'].items(), key=lambda kv: sum(v.startswith('found once') for v in kv[1]['sites'].values()))
        other.append(f'- Client patches: no known set matches. The nearest is {near[0]}: ' + ', '.join(f'{k}: {v}' for k, v in near[1]['sites'].items()) + '.')
    if not walk['all']: other.append("- Optional walk record patch: " + ', '.join(f'{k}: {v}' for k, v in walk['sites'].items()) + '.')
    if off:
        r = off['replay']
        if r['different']: other.append(f"- {len(r['different'])} offence calculators give other results: {', '.join(r['different'])}.")
        if r['notRun']: other.append(f"- {len(r['notRun'])} offence calculators were not replayed (renamed or missing stats; the reasons are in `report.json`).")
        if 'registry' in off:
            g = off['registry']
            other.append(f"- Stat calculators: {g['calculators'][0]} -> {g['calculators'][1]}, {g['same']} with the same code and inputs, {len(g['inputsChanged'])} with other inputs, "
                         f"{len(g['added'])} new, {g['removed']} gone. Different code alone is often only the compiler.")
    if keys:
        gone = [k['name'] for k in keys['table'] + keys['inline'] if not k['new']]
        if gone: other.append(f"- Stats that no longer exist under their name: {', '.join(gone)}.")
    if tables:
        out += ['Tables whose row size changed. The schema must add up to the new size before the generators run:', '']
        out += table([(x['table'], f"{x['rowSize'][0]} -> {x['rowSize'][1]}", x['schemaBytes'], f"{x['rows'][0]} -> {x['rows'][1]}")
                      for x in tables['changed'] if x['change'] == 'columns'], ['Table', 'Row size', 'Schema', 'Rows'])
        out += ['Tables whose rows moved, so stored row numbers are wrong now:', '']
        out += table([(x['table'], f"{x['rows'][0]} -> {x['rows'][1]}", x['firstDifference'], x['moved'], x['removed'], x['added'])
                      for x in tables['changed'] if x.get('moved') or x.get('removed')],
                     ['Table', 'Rows', 'First difference at', 'Moved', 'Removed', 'Added'])
        other.append(f"- Tables: {tables['same']} unchanged, {len(tables['changed'])} changed, {tables['notCompared']} of the reference's not in the folder given.")
    else:
        other.append('- Tables, stat keys and offence: not compared (no `--tables`).')
    out += ['Other:', ''] + other + ['']

    out += ['## Unknown', '',
            'Nothing identifies these in both builds. "Only place" is the id left between the pairs around it when no id was inserted '
            'there: an indication from the order, not a match. Confirm it live or in the code before relying on it.', '']
    shown = [r for r in unknown if r['server'] or not r.get('candidate') or r['candidateLayout'].startswith('would')]
    out += table([(r['old'], r['code'], names(r), ', '.join(r['layouts']),
                   f"{r['candidate']} ({r['candidateLayout']})" if r.get('candidate') else 'one of ' + ', '.join(r['places']) if r.get('places') else '',
                   r['order']) for r in shown], ['Old wire', 'Code', 'Name', 'Direction', 'Only place', 'Why'])
    out += [f'The other {len(unknown) - len(shown)}, which the server does not name and whose place has the same layout, are in `report.json` with their only place.', '']
    more = [f"- {n}: {'; '.join(c['evidence']) if isinstance(c['evidence'], list) else 'its places disagree: ' + str(c['evidence'])}."
            for n, c in constants.items() if c['status'] == 'unknown']
    if res['loginKeys']['status'] != 'fits': more.append('- Login key blobs: ' + ' '.join(res['loginKeys']['lines']))
    out += more + ['', 'Ids of the new build that no old message has as its pair or only place (the new messages are among them):', '']
    out += table([(r['new'], '; '.join(f'{k}: {v}' for k, v in r['layouts'].items())) for r in m['notPaired'] if not r['candidateOf']], ['New wire', 'Layout'])
    return '\n'.join(out)


def head(res):
    return (f"// PROPOSED by scripts/re/poe2/update_check for Steam build {res['build']}, compared with {res['base']}. Not part of the build:\n"
            '// review it with report.md, then move what is right into the source by hand.\n')


def wire_ids(res):
    m = res['protocol']
    return head(res) + f'''
public static readonly Poe2WireIds Client{res['build']} = new([{', '.join(f'({a}, {d})' for a, d in m['shifts'])}]);

// The ids no content match pins (their shift is only that of the range below them).
private static readonly (ushort From, ushort To)[] Unpinned{res['build']} =
    [{', '.join(f'({a}, {b})' for a, b in m['unpinned'])}];

// The same table as Poe2WireIds.Parse reads it (and `update_check.py reference --shifts`):
// {m['shiftText']}
'''


def straight(layout):
    """The framing layout of plain writes after the id, or None."""
    f = cmp.fields(layout)
    if not f or f[0] != 'u16' or any(x not in ('u8', 'u16', 'u32', 'u64', 'wstr', 'cu') for x in f): return None
    return ' '.join(f[1:])


def client_layouts(res, old):
    lines = [head(res) + 'namespace GameServer.Core.Protocol.Instance;', '', 'public static partial class Poe2ClientLayouts', '{',
             f"    public static readonly IReadOnlyList<Message> All{res['build']} =", '    [']
    for r in res['protocol']['messages']:
        if 'C→S' not in r['layouts']: continue
        i = int(r['old'], 16)
        name, layout = old['layouts'].get(i, [f'Unnamed{i:x}', None])
        if not r['new']:
            lines.append(f"        // {name}: old wire {r['old']}, new wire unknown ({r['order']})")
            continue
        wire = int(r['new'], 16)
        code = int(r['code'], 16) if r['code'] else 0x8000 | wire
        note = '' if r['confidence'] == 'unique' else f" // {r['confidence']} match"
        change = (r['changed'] or {}).get('C→S')
        if change:
            now = straight(change['new'])
            note = f" // CHANGED: {', '.join(change['fields'])}; was {layout or 'framed by its handler'}" + ('' if now else f"; its writer: {change['new']}")
            layout = now
        text = f'"{layout}"' if layout else 'null'
        lines.append(f'        new(0x{code:04x}, 0x{wire:04x}, "{name}", {text}),{note}')
    return '\n'.join(lines + ['    ];', '}', ''])


def stat_keys(res):
    k = res['statKeys']
    named = [f'        ["{x["name"]}"] = {x["new"]},' if x['new'] else f'        // "{x["name"]}" ({x["old"]}): no such stat now' for x in k['table']]
    inline = [f"// {x['file']} {x['name']}: {x['old']} -> {x['new'] or 'no such stat now'}" for x in k['inline']]
    return '\n'.join([head(res), f"// {k['file']}, by name", *named, '', '// Inline keys: file, name, old key -> new key', *inline]) + '\n'


def write(res, old, folder, repo):
    folder, src = os.path.abspath(folder), os.path.join(os.path.abspath(repo), 'src')
    if (folder + os.sep).lower().startswith((src + os.sep).lower()):
        raise SystemExit('the output folder is inside src/: proposals never go into the source')
    os.makedirs(folder, exist_ok=True)
    files = {'report.json': json.dumps(res, indent=1, ensure_ascii=False), 'report.md': markdown(res),
             'Poe2WireIds.proposed.cs.txt': wire_ids(res), 'Poe2ClientLayouts.proposed.cs.txt': client_layouts(res, old)}
    if res.get('statKeys'): files['StatKeys.proposed.txt'] = stat_keys(res)
    for name, text in files.items():
        with open(os.path.join(folder, name), 'w', encoding='utf-8', newline='\n') as f: f.write(text)
    return [os.path.join(folder, n) for n in files]
