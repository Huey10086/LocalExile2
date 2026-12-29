"""The ledger of the support gems: what tests have shown of each, in the section "Support gems" of
Agents/docs/poe2-gem-coverage.md.

    python scripts/re/poe2/support_ledger.py <ledger.json> [--out Agents/docs/poe2-gem-coverage.md]

The input is written by the tests, not read from the source: Game_POE2_SUPPORT_LEDGER_OUT=<ledger.json> with
`dotnet test tests/GameServer.Core.Tests` gives <ledger.json> (SupportLedgerPoe2Tests: each stat with a plain amount, alone,
in a fight, against that amount) and <ledger.json>.proofs (SupportProof.Of: the tests of single supports). Delete the second
before a run. A folder with a "/" at its end takes both, as ledger.json; let one program write them (a filtered run on a server). OPEN_FILE names the parts of the texts no test has shown ("open": such a support is open whatever its stats say)
and the rules that are ours ("inferred"), and what the client is sent for a support and nobody has looked at yet ("unseen": it does not make it open). A stat whose value depends on the support's level needs a proof at the first and the
last level. The marks of the client are in CLIENT below, each with where it was seen.
"""
import argparse
import collections
import json
import os

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))
HEAD = '## Support gems'

OPEN_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'support_open.json')

# Support name -> what the lab saw in the real game. Only what was looked at itself.
CLIENT = {}

COST = '(cost multiplier)'

# Stats the client alone plays or shows, with what they are; the server has nothing to do for them.
CLIENT_ONLY = {
    'terrain_arrow_attachment_chance_reduction_+%': 'arrows sticking in walls',
    'support_crazed_minions_revived_recently_visual': 'the look of a minion just revived',
    'support_crazed_minions_two_revived_recently_visual': 'the look of a minion just revived',
    'support_pin_spell_pinned_art_variation': 'the look of a pinned enemy',
    'impale_visuals_are_ice': 'the look of the impalement',
    'support_scouring_flame_ignite_art_variation': 'the look of the Ignite',
}


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('ledger')
    ap.add_argument('--out', default=os.path.join(ROOT, 'Agents', 'docs', 'poe2-gem-coverage.md'))
    a = ap.parse_args()
    data = {s['row']: s for s in json.load(open(os.path.join(ROOT, 'data', 'poe2', 'supports.json'), encoding='utf-8'))['supports']}
    ledger = json.load(open(a.ledger, encoding='utf-8'))
    proved, levels = collections.defaultdict(set), collections.defaultdict(set)
    texts = json.load(open(OPEN_FILE, encoding='utf-8'))
    names = {s['name'] for s in data.values()}
    unknown = [n for n in [*texts['open'], *texts['inferred'], *texts['unseen']] if n not in names]
    if unknown:
        raise SystemExit(f'{OPEN_FILE}: no such supports: {unknown}')
    if os.path.exists(a.ledger + '.proofs'):
        for line in open(a.ledger + '.proofs', encoding='utf-8'):
            p = json.loads(line)
            proved[p['Row']].update(p['Stats'])
            levels[p['Row'], p.get('Level', 1)].update(p['Stats'])
    supports = collections.defaultdict(dict)
    for r in ledger:
        supports[r['Row']][r['Stat']] = r
    rows, count, open_stats = [], collections.Counter(), collections.Counter()
    for row, stats in sorted(supports.items(), key=lambda p: (p[1][next(iter(p[1]))]['Tier'] or 99, data[p[0]]['name'])):
        shown, missing = [], []
        for stat, r in sorted(stats.items()):
            if r['Verdict'] == 'ok' or stat in proved[row]:
                shown.append(stat)
            elif stat not in CLIENT_ONLY and any(level[2].get(stat) for level in data[row]['levels']) or stat.startswith('('):   # not one that is 0 at every level
                why = {'none': 'changes nothing', 'wrong': 'another amount', 'unmeasured': 'no fight measures it'}.get(r['Verdict'], '')
                missing.append(f'`{stat}`' + (f' ({why})' if why else ''))
                open_stats[stat] += 1
        first, last = data[row]['levels'][0], data[row]['levels'][-1]
        for stat in sorted({*first[2], *last[2]} | {COST}):
            value = (lambda level: level[1] if stat == COST else level[2].get(stat, 0))
            if value(first) != value(last) and stat not in levels[row, last[0]]:
                missing.append(f'`{stat}` at level {last[0]}')
        name = data[row]['name']
        missing += texts['open'].get(name, [])
        mark = 'open' if missing else 'yes'
        count['open, some of it shown'] += bool(missing) and any(not s.startswith('(') for s in shown)
        client = CLIENT.get(name) or ('not seen: ' + texts['unseen'][name] if name in texts['unseen'] else '-')
        count[mark] += 1
        count['client'] += name in CLIENT
        inferred = ['inferred: ' + n for n in texts['inferred'].get(name, [])]
        rows.append(f"| {name} | {data[row]['craftingLevel'] or data[row]['source']} | {mark} | {client} | {'; '.join([', '.join(missing)] * bool(missing) + inferred) or '-'} |")
    # What uncut gems cannot become comes last, under the source it has.
    unlisted = [s for s in data.values() if (s.get('craftingLevel', 0) > 0 or s.get('source')) and s['row'] not in supports]
    out = [HEAD, '',
           f"{len(rows)} supports a player can have: {sum(1 for r in supports if data[r]['craftingLevel'])} an uncut gem becomes, {sum(1 for r in supports if not data[r]['craftingLevel'])} from the currency exchange (lineage) or the Expedition. **Server**: {count['yes']} yes (every part of the text changed a fight by its amount), "
           f"{count['open']} open ({count['open, some of it shown']} of them with some parts shown). **Client**: {count['client']} seen in the real game; \"not seen\" names what the client is sent and nobody has looked at yet.", '',
           'Generated by `scripts/re/poe2/support_ledger.py` from the results of the tests; "open" says that no test has shown the stat,',
           'which is not the same as that the server lacks it.', '']
    if unlisted:
        out += ['Without a stat or a cost of their own, so that nothing is measured: ' + ', '.join(sorted(s['name'] for s in unlisted)) + '.', '']
    out += ['| Support | Level | Server | Client | Open |', '|---|---|---|---|---|', *rows, '']
    text = open(a.out, encoding='utf-8').read()
    start = text.index(HEAD)
    end = text.find('\n## ', start + 1)
    text = text[:start] + '\n'.join(out) + (text[end:] if end >= 0 else '')
    open(a.out, 'w', encoding='utf-8', newline='\n').write(text)
    print(f"{len(rows)} supports:", dict(count), 'unlisted', len(unlisted))
    print('open stats:', open_stats.most_common(12))


if __name__ == '__main__':
    main()
