"""The PoE2 gem coverage matrix: every skill, spirit, meta and support gem of this build's data, every stat it uses, and
whether the server honours it.

    python scripts/re/poe2/gem_coverage.py [--export coverage.json] [--out Agents/docs/poe2-gem-coverage.md]

Inputs (all generated from the client, nothing typed in):
- data/poe2/gems.json and data/poe2/supports.json (gems.py, supports.py: SkillGems, GrantedEffects,
  GrantedEffectStatSets(PerLevel), GrantedEffectsPerLevel, ActiveSkills);
- the server's own view (the Gateway's `poe2-gem-coverage`, GemCoveragePoe2.cs): each skill gem's server path and the
  SkillModifiers member each support stat goes into (SupportsPoe2.ApplyStat). Without --export the script runs it;
- the server source (src/**/*.cs): a stat is honoured when its name is a string literal there outside the generated
  stat-key tables, or when its SkillModifiers member is read outside SupportsPoe2.cs (directly or through the derived
  accessor named in DERIVED below);
- optional, REFERENCE only: data/web/poe2db/gems-summary.json (scripts/re/poe2/web/poe2db_gems.py), each gem's
  human-readable description, labelled "web:poe2db.tw" in the output. Where it disagrees with the client data, the
  client data wins.

"missing" also covers stats the client applies on its own side (animation, movement while acting, display-only stats):
the matrix says what the server reads, not what the game needs from the server.
"""
import argparse
import collections
import glob
import json
import os
import re
import subprocess
import sys
import tempfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))
GEMS = os.path.join(ROOT, 'data', 'poe2', 'gems.json')
WEB = os.environ.get('POE2_WEB_CACHE') or os.path.join(ROOT, 'data', 'web')

# Files whose stat names are not uses: the generated stat-key table (a stat's client key is not the server honouring
# it) and the support classifier (SupportsPoe2.cs: a support stat counts through the member it fills, see below).
NOT_USES = {'Poe2SkillStatKeys.cs', 'SupportsPoe2.cs'}

# SkillModifiers members read through a derived accessor (SupportsPoe2.cs): the member counts as read when any of these
# is read outside SupportsPoe2.cs.
DERIVED = {
    'CostMultiplier': ['Cost', 'CostMultiplier'],
    'AttackSpeedIncrease': ['ActionTimeMultiplier'], 'AttackSpeedMore': ['ActionTimeMultiplier'],
    'CastSpeedIncrease': ['ActionTimeMultiplier', 'CastSpeedIncrease'], 'CastSpeedMore': ['ActionTimeMultiplier', 'CastSpeedMore'],
    'AreaIncrease': ['RadiusMultiplier'], 'AreaMore': ['RadiusMultiplier'],
    'DurationIncrease': ['DurationMultiplier'], 'DurationMore': ['DurationMultiplier'],
    'CooldownRecoveryIncrease': ['CooldownRecoveryIncrease', 'CooldownMultiplier'],
    'CooldownRecoveryMore': ['CooldownRecoveryMore', 'CooldownMultiplier'],
    'ProjectileSpeedIncrease': ['ProjectileSpeedMultiplier'], 'ProjectileSpeedMore': ['ProjectileSpeedMultiplier'],
    'More': ['Apply', 'ApplyObserved', 'MoreFor', 'DamageMultiplier'], 'Conversion': ['Apply', 'ApplyObserved', 'DamageMultiplier'],
    'Gain': ['Apply', 'ApplyObserved', 'DamageMultiplier'], 'NoDamage': ['Apply', 'ApplyObserved', 'DamageMultiplier'],
    'AilmentEffectIncrease': ['AilmentEffectOf'], 'AilmentEffectMore': ['AilmentEffectOf'],
    'AilmentDurationIncrease': ['AilmentDurationOf'], 'AilmentDurationMore': ['AilmentDurationOf'],
    'AilmentChance': ['AilmentChance', 'AilmentChanceOf'], 'AilmentChanceMore': ['AilmentChanceMore', 'AilmentChanceOf'],
    'NeverInflicts': ['NeverInflicts', 'AilmentChanceOf'],
    'CullsRareOrUnique': ['Culls'], 'CullsAll': ['Culls'],
}


def run_export(path):
    cmd = ['dotnet', 'run', '--project', os.path.join(ROOT, 'src', 'GameServer.Gateway'), '-c', 'Release', '--',
           'poe2-gem-coverage', path, GEMS]
    subprocess.run(cmd, check=True, cwd=ROOT)


def source_files():
    files = glob.glob(os.path.join(ROOT, 'src', '**', '*.cs'), recursive=True)
    return [f for f in files if os.path.basename(f) not in NOT_USES and os.sep + 'obj' + os.sep not in f
            and os.sep + 'bin' + os.sep not in f]


def literals(files):
    """Every string literal of the server source, and the files each is in."""
    where = collections.defaultdict(set)
    for f in files:
        text = open(f, encoding='utf-8', errors='replace').read()
        for m in re.finditer(r'"((?:[^"\\\n]|\\.)*)"', text):
            where[m.group(1)].add(os.path.relpath(f, ROOT).replace('\\', '/'))
    return where


def members_read(files):
    """The SkillModifiers members (and derived accessors) read outside SupportsPoe2.cs."""
    read = set()
    for f in files:
        text = open(f, encoding='utf-8', errors='replace').read()
        for m in re.finditer(r'\.\s*([A-Z]\w+)\b', text):
            read.add(m.group(1))
    return read


def skill_stats(gem):
    """Every stat and flag a skill gem's data names: its effect's stat sets (constants, flags) and its levels' set and
    K3 stats; damage parts as <element>_damage."""
    stats = set()
    for s in (gem.get('effect') or {}).get('sets') or []:
        stats.update(s.get('stats', {}).keys())
        stats.update(s.get('flags', []))
    for lv in gem.get('levels') or []:
        d = lv[3] if len(lv) > 3 and isinstance(lv[3], dict) else {}
        stats.update((d.get('stats') or {}).keys())
        for s in d.get('sets') or []:
            stats.update((s.get('stats') or {}).keys())
    return stats


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--export', help="the Gateway's poe2-gem-coverage output (run when missing)")
    ap.add_argument('--out', default=os.path.join(ROOT, 'Agents', 'docs', 'poe2-gem-coverage.md'))
    args = ap.parse_args()
    export = args.export or os.path.join(tempfile.gettempdir(), 'poe2-gem-coverage-export.json')
    if not args.export or not os.path.exists(export):
        run_export(export)
    server = json.load(open(export, encoding='utf-8'))
    handler = {s['row']: s['handler'] for s in server['skills']}
    without = {s['row']: ('refused, ' if s['refused'] else '') + (s['handler'] or s['fallback'] or 'none') for s in server['skills']}
    buckets = server['supportBuckets']
    data = json.load(open(GEMS, encoding='utf-8'))
    supports = {s['row']: s for s in json.load(open(os.path.join(ROOT, 'data', 'poe2', 'supports.json'), encoding='utf-8'))['supports']}
    web_path = os.path.join(WEB, 'poe2db', 'gems-summary.json')
    web = json.load(open(web_path, encoding='utf-8')) if os.path.exists(web_path) else {}

    files = source_files()
    lits = literals(files)
    read = members_read(files)

    def bucket_status(stat):
        b = buckets.get(stat)
        if b is None: return None
        names = DERIVED.get(b, [b])
        return 'applied' if any(n in read for n in names) else 'computed'

    def status(stat, support):
        if support:
            bs = bucket_status(stat)
            if bs == 'applied': return 'implemented'
            if stat in lits: return 'implemented'
            if bs == 'computed': return 'computed'
            return 'missing'
        return 'implemented' if stat in lits else 'missing'

    rows = []
    for g in sorted(data['skills'], key=lambda g: (g['kind'], g['name'])):
        support = g['kind'] == 'support'
        if support:
            sd = supports.get(g['row'])
            stats = set()
            for lv in (sd or {}).get('levels', []): stats.update(lv[2].keys())
        else:
            stats = skill_stats(g)
        st = {s: status(s, support) for s in sorted(stats)}
        types = g.get('skillTypes') or (g.get('effect') or {}).get('types') or []
        category = 'support' if support else 'meta' if 'Meta' in types else 'persistent' if 'Persistent' in types else 'skill'
        rows.append({'gem': g, 'category': category, 'stats': st, 'handler': handler.get(g['row']), 'types': types})

    def web_note(name):
        w = web.get(name)
        if not w: return ''
        return f"{w.get('description') or ''} ([web:poe2db]({w['url']}))"

    out = []
    w = out.append
    w('# PoE2 gem coverage')
    w('')
    w('Generated by `scripts/re/poe2/gem_coverage.py`; do not edit by hand. Rerun it after `gems.py` / `supports.py` or a server')
    w('change. Every skill, spirit, meta and support gem of `data/poe2/gems.json` (SkillGems, GrantedEffects,')
    w('GrantedEffectStatSets(PerLevel), GrantedEffectsPerLevel, ActiveSkills of Steam build 26744644), every stat its data')
    w('names, and whether the server reads it:')
    w('')
    w('- **implemented**: the stat\'s name is used by the server source (outside the generated stat-key tables), or for a')
    w('  support stat, the `SkillModifiers` member it goes into (`SupportsPoe2.ApplyStat`) is read by the skills\' code;')
    w('- **computed**: a support stat the server parses into `SkillModifiers` but no skill reads yet;')
    w('- **missing**: nothing on the server reads it. This includes stats the client applies itself (animation, movement')
    w('  while acting, display-only stats), so "missing" is an upper bound of the server\'s gaps.')
    w('')
    w('The "path" of a skill gem is what its use does on the server (`GemCoveragePoe2.HandlerOf`): `engine` (a skill engine')
    w('behaviour), `engine:spell` and `engine:channel` (the general rule for spells), `hand` (the second skill of a reservation), `kind:<Kind>` (`Poe2SkillKinds`: minions, curses, marks, offerings, persistent buffs,')
    w('warcries), `attack:<Shape>` (`AttacksPoe2.ShapeOf`: strikes, slams, projectiles, rains, leaps, charges, escapes,')
    w('ammo), `unearth` (Unearth\'s raise). Without code of its own: `weapon swing` (it lands as a hit of the weapon), `echo` (the')
    w('action alone) or `not cast` (triggered, or on by itself). `refused`: not answered until the real client was seen to play it.')
    w('Descriptions marked web:poe2db are poe2db.tw\'s text (reference only, fetched by `scripts/re/poe2/web/poe2db_gems.py`);')
    w('the client data is the authority. The mechanics built with this matrix are described in')
    w('[poe2-gem-mechanics.md](poe2-gem-mechanics.md).')
    w('')
    # Summary.
    w('## Summary')
    w('')
    w('| Category | Gems | With a server path | Stats | Implemented | Computed | Missing |')
    w('|---|---|---|---|---|---|---|')
    for cat in ('skill', 'persistent', 'meta', 'support'):
        rs = [r for r in rows if r['category'] == cat]
        c = collections.Counter(v for r in rs for v in r['stats'].values())
        total = sum(c.values())
        pathed = sum(1 for r in rs if r['handler']) if cat != 'support' else sum(1 for r in rs if 'implemented' in r['stats'].values())
        w(f"| {cat} | {len(rs)} | {pathed} | {total} | {c['implemented']} | {c['computed']} | {c['missing']} |")
    w('')
    w('For supports, "with a server path" counts the supports with at least one implemented stat. What tests have shown of them is in the table "Support gems" below.')
    w('')
    # Most-used missing stats.
    w('## Most-used stats the server does not read')
    w('')
    w('By the number of gems naming them (the priority list for the next work).')
    w('')
    w('| Stat | Gems | Category | Example gems |')
    w('|---|---|---|---|')
    miss = collections.defaultdict(list)
    for r in rows:
        for s, v in r['stats'].items():
            if v != 'implemented': miss[s].append(r)
    for s, rs in sorted(miss.items(), key=lambda kv: (-len(kv[1]), kv[0]))[:80]:
        cats = ', '.join(sorted({r['category'] for r in rs}))
        ex = ', '.join(sorted({r['gem']['name'] for r in rs})[:4])
        w(f'| `{s}` | {len(rs)} | {cats} | {ex} |')
    w('')
    # Uncut gems.
    w('## Uncut gems')
    w('')
    w('Cut through the gem window (C→S `0x5f` / `0x60`, wave 30); the tier decides the level of the gem it cuts.')
    w('')
    w('| Uncut gem | Kind | Tier |')
    w('|---|---|---|')
    for u in sorted(data.get('uncut', []), key=lambda u: (u['kind'], u['tier'], u['name'])):
        w(f"| {u['name']} | {u['kind']} | {u['tier']} |")
    w('')
    # The matrix per category.
    titles = {'skill': 'Skill gems', 'persistent': 'Persistent skills (Spirit: buffs, heralds, permanent minions)',
              'meta': 'Meta gems (triggers, totems, invocations)', 'support': 'Support gems (incl. lineage supports)'}
    # The supports' table is support_ledger.py's, made of test results: it stays as it stands.
    kept = ''
    if os.path.exists(args.out):
        old = open(args.out, encoding='utf-8').read()
        if '\n## Support gems\n' in old:
            kept = old[old.index('\n## Support gems\n') + 1:].split('\n## ')[0]
    for cat in ('meta', 'persistent', 'skill', 'support'):
        rs = [r for r in rows if r['category'] == cat]
        if cat == 'support' and kept:
            out.extend(kept.rstrip('\n').split('\n'))
            w('')
            continue
        w(f'## {titles[cat]}')
        w('')
        if cat == 'support':
            w('| Support | Effect | Tier | Implemented | Computed, not read | Missing | Behaviour (reference) |')
            w('|---|---|---|---|---|---|---|')
        else:
            w('| Gem | Effect | Path | Implemented | Missing | Behaviour (reference) |')
            w('|---|---|---|---|---|---|')
        for r in rs:
            g = r['gem']
            imp = ', '.join(f'`{s}`' for s, v in r['stats'].items() if v == 'implemented') or '-'
            com = ', '.join(f'`{s}`' for s, v in r['stats'].items() if v == 'computed') or '-'
            mis = ', '.join(f'`{s}`' for s, v in r['stats'].items() if v == 'missing') or '-'
            note = web_note(g['name']) if cat in ('support', 'meta', 'persistent') else (
                f"[web:poe2db]({web[g['name']]['url']})" if g['name'] in web else '')
            name = g['name'].replace('|', '/')
            eff = (g.get('effect') or {}).get('id', '')
            if cat == 'support':
                tier = (supports.get(g['row']) or {}).get('tier', '')
                w(f'| {name} | `{eff}` | {tier} | {imp} | {com} | {mis} | {note} |')
            else:
                w(f"| {name} | `{eff}` | {without.get(r['gem']['row'], 'none')} | {imp} | {mis} | {note} |")
        w('')
    with open(args.out, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(out))
    c = collections.Counter(v for r in rows for v in r['stats'].values())
    print(f"{len(rows)} gems, {sum(c.values())} gem stats: {dict(c)} -> {args.out}")


if __name__ == '__main__':
    main()
