"""The outputs of msg_catalogue.py: the JSON, the two tables of Agents/docs/poe2-client-messages.md and the C# layouts
(`Poe2ClientLayouts.g.cs`). The analysis is msg_catalogue.py's; the hand-decoded facts are msg_notes.py's.
"""
import glob
import json
import os
import re
import sys

from msg_catalogue import REPO, wire_to_code


def server_sends():
    """Code ids of the S→C messages the server builds: `new LoginWriter().U16(X)` in the PoE2 sources, X a literal or a
    `const ushort` of the same file (else of another PoE2 file)."""
    files = [f for f in glob.glob(os.path.join(REPO, 'src', '**', '*.cs'), recursive=True) if 'Poe2' in os.path.basename(f)]
    consts, per_file, uses = {}, {}, []
    for f in files:
        text = open(f, encoding='utf-8').read()
        local = {}
        for m in re.finditer(r'const ushort ([^;]+);', text):
            for part in m.group(1).split(','):
                kv = re.match(r'\s*(\w+)\s*=\s*(0x[0-9a-fA-F]+|\d+)\s*$', part)
                if kv: local[kv.group(1)] = int(kv.group(2), 0)
        per_file[f] = local
        consts.update(local)
        for m in re.finditer(r'new LoginWriter\(\)\s*\.U16\(([\w.]+)\)', text):
            uses.append((f, m.group(1)))
    out = {}
    for f, x in uses:
        name = x.split('.')[-1]
        cls = os.path.basename(f)[:-3].split('.')[0]
        if re.match(r'^(0x[0-9a-fA-F]+|\d+)$', x): out.setdefault(int(x, 0), '')
        elif name in per_file[f]: out[per_file[f][name]] = f'{cls}.{name}'
        elif name in consts: out[consts[name]] = name
    return out


def merge(cs, sc):
    import msg_notes
    entries = []
    for wire in sorted(set(cs) | set(msg_notes.CS)):
        r = cs.get(wire)
        n = msg_notes.CS.get(wire, {})
        code = wire_to_code(wire)
        w0 = r['writers'][0] if r else None
        auto = w0['frame'] if w0 and all(w['frame'] == w0['frame'] for w in r['writers']) else None
        frame = n.get('frame') or msg_notes.FRAMES.get(wire) or auto
        custom = frame == 'custom'
        if custom: frame = None
        sig = '; '.join(sorted({w['signature'] for w in r['writers']})) if r else ''
        default_layout = (frame if '(' in frame else ', '.join(' '.join(reversed(t.split(':'))) for t in frame.split())) if frame else sig
        entries.append(dict(
            wire=wire, code=code if code is not None else 0x8000 | wire, name=n.get('name') or f'Cs{wire:03X}',
            named='name' in n, layout=n.get('layout') or default_layout, frame=frame, custom=custom,
            signature=sig, fixed=w0['fixed'] if w0 and auto else None,
            vtables=[f'{v:#x}' for v in r['vtables']] if r else [],
            writers=[f"{w['writer']:#x}" for w in r['writers']] if r else [],
            builders=[f'{b:#x}' for b in r['builders']] if r else [], action=n.get('action', ''),
            answer=n.get('answer', ''), live=n.get('live'),
            status=n.get('status') or 'Ignored (framed from the catalogue; no handler)', catalogued=r is not None))
    sent = server_sends()
    sce = []
    for wire, objs in sorted(sc.items()):
        n = msg_notes.SC.get(wire, {})
        code = wire_to_code(wire)
        for o in objs:
            sce.append(dict(wire=wire, code=code, factory=o['factory'], vtable=f"{o['vtable']:#x}",
                            reader=f"{o['reader']:#x}", signature=o['signature'], fixed=o['fixed'],
                            name=n.get('name') or (sent.get(code) or '' if code is not None else ''), note=n.get('note', ''),
                            sent=code is not None and code in sent))
    return entries, sce


def cell(text):
    return str(text).replace('|', '/').replace('\n', ' ')


def doc_cs_table(entries):
    out = ['| Code id | Wire id | Name | Layout after the id | Builder (first) | Live | Status |',
           '|---|---|---|---|---|---|---|']
    for e in entries:
        code = f"`{e['code']:#x}`" if e['code'] < 0x8000 else '-'
        b = e['builders']
        builder = (f'`{b[0]}`' + (f' (+{len(b) - 1})' if len(b) > 1 else '')) if b else '-'
        layout = e['layout'] + (f"; sent by {e['action']}" if e['action'] else '')
        status = e['status'] + (f"; answer: {e['answer']}" if e['answer'] else '')
        out.append(f"| {code} | `{e['wire']:#x}` | {cell(e['name'])} | {cell(layout)} | {builder} | {e['live'] or ''} | "
                   f"{cell(status)} |")
    return '\n'.join(out)


def doc_sc_table(sce):
    out = ['| Wire id | Code id | Factory | Class / reader | Reads | Name | Server |', '|---|---|---|---|---|---|---|']
    for e in sce:
        code = f"`{e['code']:#x}`" if e['code'] is not None else '-'
        reads = cell(e['signature']) or '-'
        if e['fixed'] is not None: reads += f" (= {e['fixed']} bytes after the id)"
        name = e['name'] + (f": {e['note']}" if e['note'] else '')
        out.append(f"| `{e['wire']:#x}` | {code} | {e['factory']} | `{e['vtable']}` / `{e['reader']}` | `{reads}` | "
                   f"{cell(name)} | {'sent' if e['sent'] else ''} |")
    return '\n'.join(out)


def replace_section(doc, heading, body):
    start = doc.find('\n' + heading + '\n')
    if start < 0:
        return doc.rstrip('\n') + '\n\n' + heading + '\n\n' + body + '\n'
    start += 1
    end = doc.find('\n## ', start + 1)
    return doc[:start] + heading + '\n\n' + body + '\n' + (doc[end:] if end >= 0 else '')


CS_INTRO = """Generated by `python scripts/re/poe2/msg_catalogue.py` (PORTING-POE2.md, wave 110) from the client's code and
`scripts/re/poe2/msg_notes.py`: edit the notes, not this table. Every C→S message class of build 26744644 is here. The
classes are found by their writers (vtable slot 1, which byte-swaps the u16 id at `+8`); each `lea` of a class vtable
that a send follows is a builder, and the id is the u16 stored next to the vtable there (following a jump to a shared
send tail). A straight writer's writes are the layout (`u8 route` first); a writer that branches or loops has its layout
written by hand from its code (`msg_notes.py`, key `frame`, the framing language of `Poe2ClientLayouts`). The Gateway
frames every id here through `Poe2ClientLayouts` (generated from the same data) when no handler frames it itself, so an
id the server does not act on is read and dropped instead of stopping the split. "Ignored (framed from the catalogue;
no handler)" is the default status. The machine-readable form, with every builder, writer and vtable, is
[poe2-messages.json](poe2-messages.json)."""

SC_INTRO = """Generated with the table above (wave 110). Every S→C class the client's two factories build (main `0x142180510`,
switch on id − 0xd; world `0x142197070`), found by running each factory in unicorn for every id. The reader is the
class's vtable slot 2; its reads are listed like the writers' (`hdr` the object header `0x141f5a300`, 11 bytes; `cu32` /
`ci32` compact ints; `wstr` u16 count + UTF-16; `*` inside a loop, `?` behind a branch, `@off` the object offset; a call
to another reader is `c<address>`). "sent" marks the ids the server builds (`new LoginWriter().U16(...)` in the PoE2
sources); the name is then the server's constant for it. Other names and notes come from `msg_notes.py` (`SC`) and the
sections above."""


def write_csharp(entries):
    lines = ['// <auto-generated>',
             '// Generated by scripts/re/poe2/msg_catalogue.py from the PoE2 client (Steam build 26744644) and',
             '// scripts/re/poe2/msg_notes.py. Do not edit: change the notes and run the script again.',
             '// </auto-generated>',
             '',
             'namespace GameServer.Core.Protocol.Instance;',
             '',
             'public static partial class Poe2ClientLayouts',
             '{',
             '    /// <summary>Every C→S message of the client (msg_catalogue.py): code id (0x8000 | wire id for an id the',
             '    /// code has no number for), wire id, name, and framing layout (null: framed by a handler of its own, or not',
             '    /// known).</summary>',
             '    public static readonly IReadOnlyList<Message> All =',
             '    [']
    for e in entries:
        frame = 'null' if not e['frame'] else '"' + e['frame'].replace('\\', '\\\\').replace('"', '\\"') + '"'
        lines.append(f"        new(0x{e['code']:04x}, 0x{e['wire']:04x}, \"{e['name']}\", {frame}),")
    lines += ['    ];', '}', '']
    path = os.path.join(REPO, 'src', 'GameServer.Core', 'Protocol', 'Instance', 'Poe2ClientLayouts.g.cs')
    open(path, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines))
    return path


def write(cs, unresolved, sc):
    entries, sce = merge(cs, sc)
    missing = [e for e in entries if not e['frame'] and not e['custom']]
    for e in missing:
        print(f"warning: C-S wire {e['wire']:#x} {e['name']} has no framing layout ({e['signature']})", file=sys.stderr)
    for s, vt, w, why in unresolved:
        print(f'warning: builder site {s:#x} (vtable {vt:#x}) without an id: {why}', file=sys.stderr)
    json_path = os.path.join(REPO, 'Agents', 'docs', 'poe2-messages.json')
    with open(json_path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(dict(build='26744644', generator='scripts/re/poe2/msg_catalogue.py', cs=entries, sc=sce), f, indent=1,
                  ensure_ascii=False)
        f.write('\n')
    doc_path = os.path.join(REPO, 'Agents', 'docs', 'poe2-client-messages.md')
    doc = open(doc_path, encoding='utf-8').read()
    doc = replace_section(doc, '## The catalogue', CS_INTRO + '\n\n' + doc_cs_table(entries) + '\n')
    doc = replace_section(doc, '## The S→C catalogue', SC_INTRO + '\n\n' + doc_sc_table(sce) + '\n')
    open(doc_path, 'w', encoding='utf-8', newline='\n').write(doc)
    cs_path = write_csharp(entries)
    print(f'{len(entries)} C-S ids ({sum(1 for e in entries if e["named"])} named, {len(missing)} without a layout), '
          f'{len(sce)} S-C classes ({sum(1 for e in sce if e["sent"])} sent by the server)')
    print(f'wrote {json_path}\nwrote {doc_path}\nwrote {cs_path}')
