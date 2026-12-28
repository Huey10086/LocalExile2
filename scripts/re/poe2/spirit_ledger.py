"""Writes Agents/docs/poe2-spirit-gems.md: every Spirit, trigger and meta gem of gems.json with three marks.

    dotnet test tests/GameServer.Core.Tests -c Release --filter "Confirms~Player" --logger "trx;LogFileName=confirms.trx"
    python scripts/re/poe2/spirit_ledger.py --results tests/GameServer.Core.Tests/TestResults/confirms.trx

(POE2_EXE, POE2_BUNDLES as for the other scripts: the tables say who can get a gem.)

server  the rule of the shared ledger (skill_survey.py): tests with [Trait("Confirms", "<GrantedEffects Id>")] passed in the given
        results at the gem's first and last level (their parameter `level`), each in a fight that meets the gem's condition
        and with the amount of its data and text, nothing of the gem is open, and the audit's check (every amount of its data changed or
        removed is noticed by those tests) passed: spirit_gem_marks.json ("audited": effect id to the commit it was measured on).
        A name in the server's source never gives it.
client  seen in the real client, with the evidence, from spirit_gem_marks.json ("client").
open    what is missing, from spirit_gem_marks.json ("open"); without an entry the script says whether the server knows the gem.
"note" there is what is inferred, or what the client's side still lacks.
The spirit gems that are cut from uncut gems go to skill_checks_spirit.json too, which skill_survey.py reads.
"""
import argparse
import collections
import glob
import json
import os
import re
import xml.etree.ElementTree as ET

import dat

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..'))
UNUSED = re.compile(r'^\[DNT|Coming Soon', re.I)


def test_methods():
    """{effect id: {Class.Method, ...}} from the Confirms traits of the test sources; a trait may name a string constant of its class."""
    found, constants, named = collections.defaultdict(set), {}, []
    for path in glob.glob(os.path.join(ROOT, 'tests', 'GameServer.Core.Tests', '*.cs')):
        lines, waiting, name = open(path, encoding='utf-8-sig').read().splitlines(), [], os.path.basename(path)[:-3]
        for line in lines:
            waiting += re.findall(r'\[Trait\("Confirms", ("?\w+"?)\)\]', line)
            if c := re.match(r'(?:public |sealed |partial |static )*class (\w+)', line):
                name = c[1]     # a class can lie in several files
            if 'const string' in line:
                constants.update({(name, k): v for k, v in re.findall(r'(\w+) = "(\w+)"', line)})
            m = re.search(r'\bpublic (?:async )?(?:void|Task) (\w+)\(', line)
            if m:
                named += [(name, effect, m[1]) for effect in waiting]
                waiting = []
    for name, effect, method in named:
        found[effect.strip('"') if effect[0] == '"' else constants[name, effect]].add(f'{name}.{method}')
    return found


def outcomes(trx):
    """{Class.Method: (all its cases passed, the gem levels its `level` parameter had)}"""
    out = {}
    for r in ET.parse(trx).getroot().iterfind('.//{*}UnitTestResult'):
        name = re.sub(r'\(.*$', '', r.get('testName'), flags=re.S).split('.')
        passed, levels = out.get('.'.join(name[-2:]), (True, frozenset()))
        given = re.findall(r'[(,] ?level: (\d+)', r.get('testName'))
        out['.'.join(name[-2:])] = passed and r.get('outcome') == 'Passed', levels | {int(g) for g in given}
    return out


def ends(x):
    """The first and the last level a gem reaches by itself."""
    own = [lv[0] for lv in x['levels'] if lv[0] <= 20]
    return min(own), max(own)


def sources(rows):
    """{effect id: how a player gets it}"""
    ascendancies = [r['Name'] for r in dat.table('Ascendancy')]
    nodes, weapons, uniques = {}, set(), {}
    for r in dat.table('PassiveSkills'):
        if r['GrantedSkill'] is not None and r['Name']:
            a = r.get('Ascendancy')
            who = ascendancies[a] if isinstance(a, int) and a < len(ascendancies) else 'passive tree'
            if not UNUSED.search(who):
                nodes.setdefault(r['GrantedSkill'], f'{r["Name"]} ({who})')
    for r in dat.table('ItemInherentSkills'):
        weapons.update(r['SkillsGranted'] or [])
    mods, granted = dat.table('Mods'), {}
    for r in dat.table('ModGrantedSkills'):
        granted[mods[r['Mod']]['HASH16']] = r['Skill']
    with open(os.path.join(ROOT, 'data', 'poe2', 'uniques.json'), encoding='utf-8') as f:
        for u in json.load(f):
            for m in u.get('mods', []):
                if m.get('hash') in granted:
                    uniques[granted[m['hash']]] = u['name']
            for m in u.get('mods', []):
                for name in re.findall(r'Grants Skill: (?:Level \S+ )?(.+)', m.get('text') or ''):
                    uniques[name.strip()] = u['name']
    out = {}
    for x in rows:
        e, k = x['effect']['id'], x['skillGemsRow']
        out[e] = (f'gem, level {x["minLevel"]}' if x['tier'] > 0 else nodes[k] if k in nodes else 'granted by an item\'s base' if k in weapons
                  else f'{uniques[x["name"]]} (unique)' if x['name'] in uniques
                  else f'{uniques[k]} (unique)' if k in uniques else None)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--results', required=True, help='the trx file of the Confirms tests')
    ap.add_argument('--out', default=os.path.join(ROOT, 'Agents', 'docs', 'poe2-spirit-gems.md'))
    ap.add_argument('--checks', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), 'skill_checks_spirit.json'), help="the gems' marks for skill_survey.py")
    args = ap.parse_args()
    with open(os.path.join(ROOT, 'data', 'poe2', 'gems.json'), encoding='utf-8') as f:
        gems = json.load(f)
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'spirit_gem_marks.json'), encoding='utf-8') as f:
        marks = json.load(f)
    rows, seen = [], set()
    for x in gems['skills']:
        if (x.get('kind') == 'spirit' or x.get('gemType') == 2) and (x['effect']['id'] not in seen or UNUSED.search(x['name'])):
            seen.add(x['effect']['id'])
            rows.append(x)
    got, methods, results = sources(rows), test_methods(), outcomes(args.results)
    code = '\n'.join(open(p, encoding='utf-8-sig').read() for p in glob.glob(os.path.join(ROOT, 'src', 'GameServer.Core', '**', '*.cs'), recursive=True))
    unknown = (set(marks['client']) | set(marks['open']) | set(marks['note']) | set(marks.get('audited', {})) | set(marks['unobtainable'])) - seen
    if unknown:
        raise SystemExit(f'spirit_gem_marks.json names no gem: {sorted(unknown)}')

    table, apart, count, checks = [], [], collections.Counter(), {}
    for x in sorted(rows, key=lambda r: (r['tier'] == 0, r['minLevel'] if r['tier'] > 0 else 0, r['name'], r['effect']['id'])):
        e = x['effect']['id']
        if UNUSED.search(x['name']) or got[e] is None:
            apart.append((x['name'], e, 'unused or "Coming Soon"' if UNUSED.search(x['name']) else marks['unobtainable'].get(e, 'what gives it is not in the tables read here')))
            continue
        tests = methods.get(e, set())
        passed = bool(tests) and all(results.get(t, (False,))[0] for t in tests)
        levels = frozenset().union(*(results[t][1] for t in tests)) if passed else frozenset()
        lacking = [str(n) for n in ends(x) if n not in levels]
        client = marks['client'].get(e)
        missing = [m for m in (marks['open'].get(e), passed and lacking and f'no test names gem level {" and ".join(lacking)}') if m]
        if not passed and not missing:
            missing = ['the server names it, no test confirms it' if f'"{e}"' in code else 'no server code']
        if not missing and e not in marks.get('audited', {}):
            missing, count['waiting'] = ['its tests pass, the audit has not confirmed them'], count['waiting'] + 1
        server, note = not missing, '; '.join([*missing, *filter(None, [marks['note'].get(e)])])
        count['tested'] += passed
        # The shared ledger (skill_survey.py) holds the gems that are cut from uncut gems; those of kind skill are in the class teams' files.
        if x['tier'] > 0 and x['kind'] == 'spirit':
            check = {'server': sorted(tests) if passed else [], 'client': client, 'open': '; '.join(missing), 'note': marks['note'].get(e)}
            checks[e] = {k: v for k, v in check.items() if v}
        count['all'] += 1
        count['server'] += server
        count['client'] += bool(client)
        count['open'] += not server
        where = 'a' if x['tier'] > 0 else 'b'
        count[where] += 1
        count[where + 'server'] += server
        table.append(f'| {x["name"]} | `{e}` | {got[e]} | {"yes" if server else ""} | {client or ""} | {"" if server else "open: "}{note} |')
    with open(args.out, 'w', encoding='utf-8', newline='\n') as f:
        f.write('# PoE2 Spirit, trigger and meta gems\n\n'
                'Generated by `scripts/re/poe2/spirit_ledger.py` (its header has the two commands) from the results of the tests that name a gem\n'
                '(`[Trait("Confirms", ...)]`) and `spirit_gem_marks.json`; do not edit by hand. Build 27491293. The rules behind the gems are in\n'
                '[poe2-gem-mechanics.md](poe2-gem-mechanics.md).\n\n'
                '- **server**: tests use the gem at its first and its last level in a fight that meets its condition, and what changes is the amount its text and\n  data say; nothing of its text is open, and the audit found that these tests notice every amount of its data;\n'
                '- **client**: seen in the real client, with the evidence;\n'
                f'- **open**: anything of its text not built or not proven, with what is missing; it wins over every other mark ({count["tested"]} gems have a passing test, {count["waiting"]} wait for nothing but the audit).\n\n'
                '| | gems | server | client | open |\n|---|---|---|---|---|\n'
                f'| all a player can get | {count["all"]} | {count["server"]} | {count["client"]} | {count["open"]} |\n'
                f'| of them cut from uncut gems | {count["a"]} | {count["aserver"]} | | {count["a"] - count["aserver"]} |\n'
                f'| of them from nodes and items | {count["b"]} | {count["bserver"]} | | {count["b"] - count["bserver"]} |\n\n'
                '| Gem | Effect | From | Server | Client | Open, or what is still missing |\n|---|---|---|---|---|---|\n')
        f.write('\n'.join(table))
        f.write(f'\n\n## Not counted: {len(apart)} rows of the data\n\n| Gem | Effect | Why |\n|---|---|---|\n')
        f.write('\n'.join(f'| {n} | `{e}` | {w} |' for n, e, w in apart) + '\n')
    with open(args.checks, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(checks, f, indent=1, ensure_ascii=False, sort_keys=True)
        f.write('\n')
    print(dict(count), 'apart', len(apart))


if __name__ == '__main__':
    main()
