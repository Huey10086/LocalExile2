"""Places in the client the server or its tools depend on besides the messages: constants, the functions the offence
emulation needs, the client patches and the login keys (Agents/docs/poe2-update-check.md).

A place is stored as the fingerprint of its function, the instruction's number in it and a hash of the mnemonics around
it. In a new build the function must be the only one with the same code, or clearly the one most alike; the constant is
then read from that instruction.
"""
import re
import subprocess
import os

import index as ix
import msg_catalogue as m
from pe2 import md, read

IMMEDIATE = re.compile(r'(?:^|, )(-?0x[0-9a-f]+|-?\d+)$')

# Where the first reference (build 26744644) finds them; every later build's come from the comparison with the one before.
# constants: name -> (what the server calls it, how its value follows from the operand, [(function, instruction)]).
SEEDS = {
    '26744644': dict(
        constants={
            'skill id base': ('InstanceGemsPoe2.SkillSlotIdBase', 'low 16 bits << 16', [(0x141ec6290, 13)]),
            'inventory row of the skill slots': ('InstanceGemsPoe2.SkillSlotsRow', 'operand', [(0x141ec6290, 4)]),
            'no weapon type': ('InstanceSkillsPoe2.NoWeaponType', 'operand', [
                (0x1401c62b0, 71), (0x1425ae632, 15), (0x1426d5f90, 46), (0x140771390, 50), (0x140646650, 89), (0x1425ae5a0, 24),
                (0x1421fd900, 22)]),
        },
        functions={'stat registrar': 0x1422074d0, 'stat lookup': 0x1426c23a0, 'stat get': 0x1422073c0, 'stat flag': 0x142207440,
                   # The hit rolls of Poe2OffenceCalc.cs: only whether their code is the same.
                   'hit chance': 0x1426fe180, 'hit chance (distance)': 0x1426fe260, 'armour': 0x1426fe100}),
}


def lines_of(addr):
    end = m.body_end(addr)
    return list(md.disasm_lite(read(addr, end - addr), addr))


def around(lines, at):
    """A hash of the four mnemonics before and after an instruction."""
    return ix.digest([l[2] for l in lines[max(0, at - 4):at + 5]] + [str(min(at, 4))], 6)


def operand(line):
    x = IMMEDIATE.search(line[3])
    return int(x[1], 0) if x else None


def value(raw, rule):
    return (raw & 0xffff) << 16 if rule.startswith('low 16') else raw


def place(index, addr, at):
    lines = lines_of(addr)
    return dict(f=index.fingerprint(addr, m.body_end(addr)), at=at, around=around(lines, at)), operand(lines[at])


def locate(index, f, alike=0.6, margin=0.15):
    """(address, how) of the function with this fingerprint in the indexed executable, or (None, why)."""
    for level in ('l0', 'l1', 'l2'):
        if f.get('c' + level[1], 0) != 1: continue
        got = [a for a, x in index.of.items() if x[1 + int(level[1])] == f[level]] if index.counts[f[level]] == 1 else []
        if got: return got[0], 'same code, once in both'
    if f['n'] < 20: return None, 'its function changed and is too short to recognise'
    best = []
    want = set(f['sh'])
    for a, x in index.of.items():
        # .pdata may cut a function into parts: a longer or shorter one is measured through its whole body below.
        if not 0.5 * f['n'] <= x[0] <= 1.6 * f['n']: continue
        end = m.body_end(a)
        have = set(ix.shingles(ix.scan(a, end)[0]))
        best.append((len(want & have) / len(want | have), a))
    best.sort(reverse=True)
    if best and best[0][0] >= alike and best[0][0] - (best[1][0] if len(best) > 1 else 0) >= margin:
        return best[0][1], f'most alike ({best[0][0]:.2f}, next {best[1][0] if len(best) > 1 else 0:.2f})'
    return None, f'no function clearly the same (best {best[0][0]:.2f})' if best else 'no function of its size'


def seed(index, build):
    """The stored places of the first reference, from its known addresses."""
    s = SEEDS.get(build)
    if not s: return None
    constants = {}
    for name, (used, rule, places) in s['constants'].items():
        got = [place(index, a, at) for a, at in places]
        raw = {v for _, v in got}
        if len(raw) != 1: raise SystemExit(f'{name}: its places disagree: {raw}')
        constants[name] = dict(used=used, rule=rule, value=value(raw.pop(), rule), places=[p for p, _ in got])
    return dict(constants=constants, functions={k: index.fingerprint(a, m.body_end(a)) for k, a in s['functions'].items()})


def follow(index, sites):
    """(the same places in the indexed executable, {name: result}) for a reference's places."""
    memo = {}

    def find(f):
        key = f['l0'], f['n']
        if key not in memo: memo[key] = locate(index, f)
        return memo[key]
    out, results = dict(constants={}, functions={}), {}
    for name, c in sites['constants'].items():
        votes, places, why = {}, [], []
        for p in c['places']:
            addr, how = find(p['f'])
            why.append(how)
            if addr is None: continue
            lines = lines_of(addr)
            at = [p['at']] if how.startswith('same') and p['at'] < len(lines) else [i for i in range(len(lines)) if around(lines, i) == p['around']]
            if len(at) != 1 or operand(lines[at[0]]) is None: continue
            got, raw = place(index, addr, at[0])
            places.append(got)
            votes.setdefault(value(raw, c['rule']), []).append(f'{addr:x}+{at[0]}')
        new = next(iter(votes)) if len(votes) == 1 else None
        results[name] = dict(used=c['used'], old=f"{c['value']:#x}", new=f'{new:#x}' if new is not None else None,
                             places=f'{len(places)} of {len(c["places"])}', status='unknown' if new is None else 'same' if new == c['value'] else 'changed',
                             evidence={f'{v:#x}': a for v, a in votes.items()} or sorted(set(why)))
        if new is not None: out['constants'][name] = dict(used=c['used'], rule=c['rule'], value=new, places=places)
    found = {}
    for name, f in sites['functions'].items():
        addr, how = find(f)
        results['function: ' + name] = dict(status='found' if addr else 'unknown', at=f'{addr:x}' if addr else None, evidence=[how])
        if addr:
            found[name] = addr
            out['functions'][name] = index.fingerprint(addr, m.body_end(addr))
    return out, results, found


def patches(data):
    """Each known build's client patch sites (patch_position.py) against this executable."""
    import patch_position
    out = {}
    for build, sites in patch_position.BUILDS.items():
        rows = {}
        for name, before, jump, after, replacement in sites:
            new = replacement or patch_position.NOP * len(jump)
            n, done = data.count(before + jump + after), data.count(before + new + after)
            rows[name] = 'found once' if (n, done) == (1, 0) else 'found once, already patched' if (n, done) == (0, 1) else f'{n + done} matches'
        out[build] = dict(sites=rows, all=all(v.startswith('found once') for v in rows.values()))
    return out


def walk_record(data):
    """The places of the optional patch_walk_record.py in this executable."""
    import patch_walk_record
    rows = patch_walk_record.places(data)
    return dict(build=patch_walk_record.BUILD, sites=rows, all=all(v.startswith('found once') for v in rows.values()))


def login_keys(repo, exe):
    """`GameServer.Auth probe`: whether a known layout of the login key blobs fits (it reads the file, nothing else)."""
    cmd = [os.environ.get('LE2_DOTNET', 'dotnet'), 'run', '--project', os.path.join(repo, 'src', 'GameServer.Auth'), '--', 'probe', exe]
    try:
        r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace', cwd=repo, timeout=600)
    except (OSError, subprocess.TimeoutExpired) as e:
        return dict(status='unknown', lines=[f'GameServer.Auth probe did not run: {type(e).__name__}'])
    lines = [l.strip() for l in (r.stdout + r.stderr).splitlines() if '[auth]' in l]
    good = r.returncode == 0 and any('valid subgroup element' in l for l in lines)
    return dict(status='fits' if good else 'unknown', lines=lines or (r.stdout + r.stderr).splitlines()[-3:])
