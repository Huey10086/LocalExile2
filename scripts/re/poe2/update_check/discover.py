"""Finds the client's message primitives without any fixed address (Agents/docs/poe2-update-check.md).

Everything starts from two things no build changes: the ws2_32 imports htons / htonl, and the shape of a message class
(vtable slot 1 = writer, slot 2 = reader, the u16 id at +8). From there each primitive is the one most of its users
agree on; the vote is returned, so a weak one is seen in the report instead of being trusted.
"""
from collections import Counter

import numpy as np

import pe2
from pe2 import BASE, SECTIONS, _pe, _text, _tv, _tvs, md, read, rip_target

TEXT = BASE + _tv, BASE + _tv + _tvs
RDATA = BASE + SECTIONS['.rdata'][0], BASE + SECTIONS['.rdata'][0] + SECTIONS['.rdata'][1]
ORDINALS = {8: 'htonl', 9: 'htons', 14: 'ntohl', 15: 'ntohs'}   # ws2_32's fixed export ordinals


class NotFound(Exception):
    pass


def imports():
    """{name: import slot address} of the byte swaps."""
    _pe.parse_data_directories(directories=[1])
    out = {}
    for entry in _pe.DIRECTORY_ENTRY_IMPORT:
        if entry.dll.lower() != b'ws2_32.dll': continue
        for i in entry.imports:
            name = i.name.decode() if i.name else ORDINALS.get(i.ordinal)
            if name in ORDINALS.values(): out[name] = i.address
    if not {'htons', 'htonl'} <= set(out): raise NotFound('ws2_32 htons / htonl imports')
    return out


def head(addr, count=40, size=0x100):
    try:
        blob = read(addr, size)
    except ValueError:
        return []
    out = []
    for i in md.disasm(blob, addr):
        out.append(i)
        if len(out) >= count or i.mnemonic in ('int3',): break
    return out


def rdata_qwords():
    n = (SECTIONS['.rdata'][3] // 8) * 8
    return np.frombuffer(read(RDATA[0], n), dtype='<u8')


def vote(counter, what, least=0.5):
    if not counter: raise NotFound(what)
    (best, n), total = counter.most_common(1)[0], sum(counter.values())
    if n < total * least: raise NotFound(f'{what}: only {n} of {total} users agree')
    return best, f'{n}/{total}'


def direct(i):
    return int(i.op_str, 16) if i.mnemonic in ('call', 'jmp') and i.op_str.startswith('0x') else None


def through_jump(addr):
    """The function a one-jump thunk leads to."""
    first = head(addr, 1, 16)
    return direct(first[0]) if first and first[0].mnemonic == 'jmp' and direct(first[0]) else addr


def run(m):
    """Sets msg_catalogue's addresses (module m) for this exe; returns {name: (address, votes)}."""
    imp = imports()
    found = {k: (v, 'import') for k, v in imp.items()}
    htons, htonl = imp['htons'], imp['htonl']
    shorts = {imp[k] for k in ('htons', 'ntohs') if k in imp}
    m.HTONS, m.HTONL, m.SWAPS = htons, htonl, set(imp.values())

    # Writers: slot 1 of an .rdata vtable, `movzx ecx, word ptr [rcx + 8]; call [htons]`, then the raw writer.
    raw = rdata_qwords()
    text = (raw >= TEXT[0]) & (raw < TEXT[1])
    slot1 = np.unique(raw[1:][text[1:] & text[:-1]])
    raw_w, writers = Counter(), []
    for f in slot1.tolist():
        h = head(f, 24, 0x70)
        k = next((k for k, i in enumerate(h) if i.mnemonic == 'movzx' and 'word ptr [rcx + 8]' in i.op_str), None)
        if k is None or not any(rip_target(i) == htons for i in h[k:] if i.mnemonic == 'call'): continue
        writers.append(f)
        call = next((direct(i) for i in h[k:] if direct(i)), None)
        if call: raw_w[call] += 1
    m.RAW_W, v = vote(raw_w, 'raw write')
    found['raw write'] = m.RAW_W, v

    # The other write primitives by what they do.
    u32, wstr = Counter(), Counter()
    for t, n in _callees(writers).items():
        if n < 3 or t == m.RAW_W: continue
        sizes, swaps, ins = _raw_calls(t, m.RAW_W, m)
        if sizes == [4] and swaps == [htonl]: u32[t] += n
        if _is_wide_string(sizes, swaps, ins, shorts): wstr[t] += n
    found['u32 write'] = vote(u32, 'u32 write') if u32 else (1, 'inlined in this build')
    found['wide string write'] = vote(wstr, 'wide string write')
    m.U32_W, m.WSTR_W = found['u32 write'][0], found['wide string write'][0]
    m.WRITE_PRIMS = {m.RAW_W: 'raw', m.U32_W: 'u32be', m.WSTR_W: 'wstr'}
    vts = m.writer_vtables()

    # The send helper: the first call after a message vtable is loaded that itself calls the writer slot.
    send, is_send = Counter(), {}
    for vt in vts:
        for site in m.lea_sites(vt)[:12]:
            for i in head(site, 60, 0x180):
                t = direct(i)
                if i.mnemonic == 'ret': break
                if i.mnemonic != 'call' or not t: continue
                if t not in is_send:
                    is_send[t] = any(x.mnemonic == 'call' and x.op_str.endswith('ptr [rax + 8]') for x in head(t, 60, 0x180))
                if is_send[t]:
                    send[t] += 1
                    break
    found['send'] = vote(send, 'send helper')
    m.SEND = found['send'][0]

    # Readers: slot 2 of the same classes.
    readers = sorted({m.qword(vt + 16) for vt in vts if m.is_text(m.qword(vt + 16))})
    raw_r = Counter()
    for f in readers:
        size = False
        for i in head(f, 60, 0x180):
            if i.mnemonic == 'mov' and i.op_str.startswith('r8d, '): size = True
            t = direct(i)
            if t and size and i.mnemonic == 'call':
                raw_r[t] += 1
                break
            if i.mnemonic == 'ret': break
    found['raw read'] = vote(raw_r, 'raw read')
    m.RAW_R = found['raw read'][0]
    hdr, cu, ci, wstr = Counter(), Counter(), Counter(), Counter()
    for t, n in _callees(readers).items():
        if t == m.RAW_R: continue
        sizes, swaps, ins = _raw_calls(t, m.RAW_R, m)
        if sizes == [4, 4, 1, 2] and len(swaps) == 3: hdr[t] += n
        if len(sizes) > 3 and set(sizes) == {1} and not swaps and any(i.mnemonic == 'js' for i in ins):
            (ci if any('0xffffff80' in i.op_str for i in ins) else cu)[t] += n
        if _is_wide_string(sizes, swaps, ins, shorts): wstr[t] += n
    for key, c, attr in (('object header read', hdr, 'HDR_R'), ('compact u32 read', cu, 'CU32_R'),
                         ('compact i32 read', ci, 'CI32_R'), ('wide string read', wstr, 'WSTR_R')):
        found[key] = vote(c, key)
        setattr(m, attr, found[key][0])
    m.READ_PRIMS = {m.RAW_R: 'raw', m.HDR_R: 'hdr', m.CU32_R: 'cu32', m.CI32_R: 'ci32', m.WSTR_R: 'wstr'}

    # The factories (fn(rcx, rdx = where the object goes, r8d = id)): of the functions that build the most message
    # classes, the two that, run for every id, give an object that holds the id they were asked for.
    built = {}
    for vt in vts:
        for site in m.lea_sites(vt):
            f = m.primary_start(site)
            if f: built.setdefault(f, set()).add(vt)
    top = sorted(built, key=lambda f: -len(built[f]))[:4]
    alloc = Counter()
    for f in top[:2]:
        ins = m.disasm(f, m.body_end(f))
        for a, b in zip(ins, ins[1:]):
            if a.mnemonic == 'mov' and a.op_str.startswith('ecx, ') and b.mnemonic == 'call' and direct(b):
                alloc[through_jump(direct(b))] += 1
    found['allocator'] = vote(alloc, 'allocator')
    m.ALLOC = found['allocator'][0]
    good = Counter()
    for a, b in (top[:2], top[2:]):
        m.MAIN_FACTORY, m.WORLD_FACTORY = a, b
        for mid, objects in m.sc_catalogue().items():
            for o in objects:
                if o['stored_id'] == mid: good[a if o['factory'] == 'main' else b] += 1
    ranked = good.most_common() + [(0, 0)] * 3
    if ranked[1][1] < 40 or ranked[2][1] * 3 > ranked[1][1]: raise NotFound(f'the two message factories: {ranked[:3]}')
    (m.MAIN_FACTORY, n), (m.WORLD_FACTORY, k) = ranked[:2]
    found['instance factory'] = m.MAIN_FACTORY, f'{n} ids'
    found['world factory'] = m.WORLD_FACTORY, f'{k} ids (next candidate: {ranked[2][1]})'
    return found, vts


def _callees(functions):
    out = Counter()
    for f in functions:
        for i in head(f, 200, 0x400):
            t = direct(i)
            if t and TEXT[0] <= t < TEXT[1]: out[t] += 1
            if i.mnemonic in ('ret', 'int3'): break
    return out


def _raw_calls(addr, prim, m):
    """The sizes given to the raw primitive in code order, the byte swaps, and the instructions of a function."""
    ins, sizes, swaps, size = [], [], [], None
    for i in head(addr, 200, 0x400):
        if i.mnemonic == 'int3': break
        ins.append(i)
        if i.mnemonic == 'mov' and i.op_str.startswith('r8d, '):
            v = i.op_str[5:]
            size = int(v, 0) if v[0].isdigit() else None
        if i.mnemonic in ('call', 'jmp'):
            if direct(i) == prim: sizes.append(size)
            elif rip_target(i) in m.SWAPS: swaps.append(rip_target(i))
    return sizes, swaps, ins


def _is_wide_string(sizes, swaps, ins, shorts):
    """A u16 count, then two bytes a character ([base + index * 2]) in a loop."""
    return (sizes[:2] == [2, 2] and shorts & set(swaps)
            and any(i.mnemonic == 'lea' and '*2]' in i.op_str for i in ins[:60]))
