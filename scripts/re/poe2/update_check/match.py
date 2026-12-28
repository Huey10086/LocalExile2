"""Pairs the messages of two builds by content (Agents/docs/poe2-update-check.md).

Every message gets the set of what is known of its code: the fingerprints of its writer or reader, of the functions that
build it, of its handler's cases, of the functions and strings a case uses. A piece of evidence counts for a pair only
when it belongs to exactly one message in each build; how often the function occurs in the whole executable decides how
much it counts. An id's number is never evidence. The order of the ids is used once, to reject: an update only inserts
ids, so of two pairs that cross, the weaker is dropped.

Confidence: `unique` = one function found once in the whole executable, or two independent lesser identities; `alike` =
the code changed, and one message on each side is clearly the most alike; `weak` = one lesser identity, uncontradicted.

What is not paired this way is unknown. Where the pairs around an unknown id leave exactly one place for it, that place
is reported as its `candidate`, with its reason; it is not a mapping.
"""
from collections import defaultdict

STRONG, MEDIUM, WEAK = 4.0, 2.0, 1.0
ACCEPT = 4.0        # one identity found once in the whole executable, or two lesser independent ones
MARGIN = 2.0        # times the evidence of the next best pair


def rarity(count):
    return STRONG if count == 1 else MEDIUM if count <= 4 else 0


def own_code(f):
    """What a message's own writer or reader proves: a short one says little even when it is alone."""
    return rarity(f['c0']) if f['n'] >= 25 else min(MEDIUM, rarity(f['c0']))


def direction(facts, i):
    d = set()
    if i in facts['cs']: d.add('C')
    d |= {'S' + o['factory'][0] for o in facts['sc'].get(i, [])}
    return d


def evidence(facts):
    """{id: {evidence: weight}}. The kinds: writer, reader, builder (with the layout it sends), case, callee, string."""
    fn = facts['functions']
    out = {}
    for i in sorted(set(facts['cs']) | set(facts['sc']) | set(facts['cases'])):
        e = {}

        def add(kind, what, weight, group):
            if weight: e[kind, what] = max(weight, e.get((kind, what), (0, 0))[0]), group
        for w in facts['cs'].get(i, {}).get('writers', []):
            f = fn[w['f']]
            if f['n'] >= 12: add('writer', f['l0'], own_code(f), 'writer')
        layout = ' | '.join(w['layout'] for w in facts['cs'].get(i, {}).get('writers', []))
        for b in facts['cs'].get(i, {}).get('builders', []):
            f = fn[b['f']]
            if not f or f['n'] < 15: continue
            for level in ('0', '1', '2'):
                if 'l' + level in f: add('builder', (f['l' + level], layout), rarity(f['c' + level]), 'builder ' + b['f'])
            # The same instruction of a function whose code is the same: exact also when it builds several messages.
            for at in b['at']: add('site', (f['l0'], at), rarity(f['c0']), 'builder ' + b['f'])
        for o in facts['sc'].get(i, []):
            f = fn.get(o['f'])
            if f and f['n'] >= 12: add('reader', f['l0'], own_code(f), 'reader')
        for c in facts['cases'].get(i, []):
            if c['ids'] > 1: continue             # a case several ids share says nothing of one id
            if c['n'] >= 12: add('case', c['l0'], MEDIUM, 'case ' + c['at'])
            for h, count in c['calls']: add('callee', h, rarity(count), 'callees ' + c['at'])
            for s in c['strings']: add('string', s, MEDIUM, 'strings ' + c['at'])
        out[i] = e
    return out


def owners(evidence_, facts):
    """{evidence: the only id that has it}."""
    seen = defaultdict(set)
    for i, e in evidence_.items():
        for k in e: seen[k].add(i)
    return {k: next(iter(v)) for k, v in seen.items() if len(v) == 1}


def similar(a, b):
    a, b = set(a), set(b)
    return len(a & b) / len(a | b) if a | b else 0


def fuzzy(old, new, i, j):
    """How alike the code of two messages is (0 to 1): their longest builders and handler cases."""
    best, what = 0, ''
    for kind, x, y in (
            ('builder', [old['functions'][b['f']] for b in old['cs'].get(i, {}).get('builders', []) if b['messages'] == 1],
             [new['functions'][b['f']] for b in new['cs'].get(j, {}).get('builders', []) if b['messages'] == 1]),
            ('case', [c for c in old['cases'].get(i, []) if c['ids'] == 1], [c for c in new['cases'].get(j, []) if c['ids'] == 1])):
        for f in x:
            for g in y:
                if not f or not g or min(f['n'], g['n']) < 30: continue
                s = similar(f.get('sh', ()), g.get('sh', ()))
                if s > best: best, what = s, kind
    return best, what


def chain(pairs):
    """The heaviest set of pairs in which both ids grow together: [(old, new)]."""
    items = sorted(pairs)
    best = []
    for n, (i, j) in enumerate(items):
        w, prev = pairs[i, j], -1
        for k in range(n):
            if items[k][0] < i and items[k][1] < j and best[k][0] + pairs[i, j] > w: w, prev = best[k][0] + pairs[i, j], k
        best.append((w, prev))
    at = max(range(len(best)), key=lambda k: best[k][0]) if best else -1
    out = []
    while at >= 0:
        out.append(items[at])
        at = best[at][1]
    return set(out)


def pair(old, new):
    """{old id: dict(new, status, evidence, ...)} for every message of the old build."""
    eo, en = evidence(old), evidence(new)
    oo, on = owners(eo, old), owners(en, new)
    score, why = defaultdict(lambda: defaultdict(float)), defaultdict(set)
    for k in set(oo) & set(on):
        i, j = oo[k], on[k]
        if direction(old, i) and direction(new, j) and not direction(old, i) & direction(new, j): continue
        # Several fingerprints of one function are one piece of evidence: the heaviest counts.
        w, group = min(eo[i][k][0], en[j][k][0]), eo[i][k][1]
        score[i, j][group] = max(score[i, j][group], w)
        why[i, j].add(k[0])
    total = {p: sum(g.values()) for p, g in score.items()}

    def best(p, side):
        others = [w for q, w in total.items() if q[side] == p[side] and q != p]
        return total[p] >= ACCEPT and total[p] >= MARGIN * max(others, default=0)
    good = {p: w for p, w in total.items() if best(p, 0) and best(p, 1)}

    # Then the messages whose code changed a little: the one best likeness on both sides, clearly before the next.
    left_o = [i for i in eo if i not in {p[0] for p in good}]
    left_n = [j for j in en if j not in {p[1] for p in good}]
    table = {}
    for i in left_o:
        for j in left_n:
            if direction(old, i) != direction(new, j): continue
            s, kind = fuzzy(old, new, i, j)
            if s: table[i, j] = s, kind
    alike = {}
    for (i, j), (s, kind) in table.items():
        rival = max([t for (a, b), (t, _) in table.items() if (a == i) != (b == j)], default=0)
        # Any message at all that looks like it, already paired or not, makes it not unique.
        rival = max([rival] + [fuzzy(old, new, i, b)[0] for b in en if b != j] + [fuzzy(old, new, a, j)[0] for a in eo if a != i]) if s >= 0.6 else 1
        if s >= 0.6 and s - rival >= 0.2: alike[i, j] = 1.0 + s; why[i, j].add(f'{kind} {s:.2f} alike, next {rival:.2f}')

    # And those with one lesser identity (a function a few others share, a short reader) that nothing contradicts.
    taken = {p[0] for p in list(good) + list(alike)}, {p[1] for p in list(good) + list(alike)}
    weak = {p: 0.5 for p, w in total.items() if w < ACCEPT and p[0] not in taken[0] and p[1] not in taken[1]
            and not any(q != p and (q[0] == p[0] or q[1] == p[1]) for q in total)}

    kept = chain({**weak, **alike, **good})
    result = {}
    for i in eo:
        rivals = sorted(((w, j) for (a, j), w in total.items() if a == i), reverse=True)
        p = next((p for p in kept if p[0] == i), None)
        if p:
            result[i] = dict(new=p[1], confidence='unique' if p in good else 'alike' if p in alike else 'weak', score=round(total.get(p, alike.get(p, 0)), 2),
                             evidence=sorted(why[p]))
        else:
            crossed = [j for (a, j) in [*good, *alike, *weak] if a == i]
            reason = ('its best match crosses stronger ones' if crossed else
                      'several matches' if len(rivals) > 1 else 'too little evidence' if rivals else 'nothing of it is unique in both builds')
            result[i] = dict(new=None, confidence='unknown', reason=reason, seen=[f'{j:#x}' for _, j in rivals[:3]])
    return result


def bounded(result, i, new, old):
    """The one id the pairs around an unknown id leave for it, or None: the nearest pairs below and above have the same
    shift, so no id was inserted between them (ids are only inserted), and the direction and layout do not disagree."""
    lo = max((k for k, r in result.items() if k < i and r['new'] is not None), default=None)
    hi = min((k for k, r in result.items() if k > i and r['new'] is not None), default=None)
    if lo is None or hi is None: return None, 'no pair on one side'
    a, b = result[lo]['new'] - lo, result[hi]['new'] - hi
    if a != b: return None, f'between {lo:#x} (shift {a}) and {hi:#x} (shift {b})'
    j = i + a
    if direction(old, i) and direction(new, j) and not direction(old, i) & direction(new, j):
        return None, f'{j:#x}, the only place left, goes the other way'
    return j, f'{lo:#x} and {hi:#x} both moved by {a}'
