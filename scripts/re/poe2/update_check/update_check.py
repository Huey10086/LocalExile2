"""What a game update changed for the server: message ids, layouts, client patch sites, stat keys, tables, constants and
offence calculators (Agents/docs/poe2-update-check.md has the steps for update day).

    python scripts/re/poe2/update_check/update_check.py compare --base 27491293 --exe <new exe> --build <new build>
        [--tables <folder of .datc64 files>] [--bundles <Bundles2>] [--out <folder>] [--no-offence]
    python scripts/re/poe2/update_check/update_check.py reference --exe <exe> --build <build> --shifts "0d:5,55:11,.."
        [--sites-from <build>] [--layouts <Poe2ClientLayouts*.g.cs>] [--tables <folder>] [--bundles <Bundles2>] [--out <file>]

    python scripts/re/poe2/update_check/update_check.py layouts --build <build> [--out <file>]

`compare` reads the stored reference of the known build (references/<build>.json.gz) and an executable already on this PC,
and writes report.json, report.md and proposed C# into the output folder (default Tools/re/out/update-check/<build>).
`reference` stores a build whose id table a person has reviewed, so that the next update can be compared with it.
`layouts` writes a stored build's client message layouts for the live check.
Nothing is downloaded or started, and nothing is written outside the output folder, the table folder, the reference and
the cache in Tools/re/out. Needs capstone, numpy, pefile and unicorn.
"""
import argparse
import hashlib
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(HERE))))


def modules(exe, tables, bundles):
    """The analysis modules read the executable and the tables from the environment when they are first imported."""
    os.environ['POE2_EXE'] = os.path.abspath(exe)
    if tables: os.environ['POE2_CACHE'] = os.path.abspath(tables)
    if bundles: os.environ['POE2_BUNDLES'] = os.path.abspath(bundles)
    sys.path[:0] = [HERE, os.path.dirname(HERE)]
    import code_sites
    import compare as compare_
    import facts
    import index
    import reference as reference_
    import report
    import tables as tables_
    return argparse.Namespace(sites=code_sites, compare=compare_, facts=facts, index=index, reference=reference_, report=report, tables=tables_)


def step(text): print(f'[{time.strftime("%H:%M:%S")}] {text}', flush=True)


def read_exe(mod, exe):
    with open(exe, 'rb') as f: sha = hashlib.sha256(f.read()).hexdigest()
    step('fingerprints of every function')
    index = mod.index.Index.build(os.path.join(REPO, 'Tools', 're', 'out', 'update-check', 'cache', sha[:16] + '.pkl'))
    step('messages, layouts, builders, handlers')
    got, found = mod.facts.collect(index)
    return index, got, dict(size=os.path.getsize(exe), sha256=sha), {k: dict(at=f'{a:x}', votes=v) for k, (a, v) in found.items()}


def read_tables(mod, args, wanted):
    if not args.tables: return None
    if args.bundles:
        import dat
        step(f'{len(wanted)} tables from the bundles')
        dat.fetch([f'Data/Balance/{n}.datc64' for n in wanted])
    return mod.tables.snapshot(args.tables, mod.tables.used(REPO))


def stat_names():
    import dat
    return [r['Id'] for r in dat.table('Stats')]


def compare(args):
    mod = modules(args.exe, args.tables, args.bundles)
    old = mod.reference.load(args.base)
    index, new, exe, found = read_exe(mod, args.exe)
    same = exe['sha256'] == old['exe']['sha256']
    if same: print(f'WARNING: this is the same executable as build {args.base}: has the update been installed?')
    step('pairs')
    res = dict(base=args.base, build=args.build, sameExe=same, exe=exe, primitives=found, protocol=mod.compare.messages(old, new, REPO))
    step('constants, patches, login keys')
    _, res['constants'], functions = mod.sites.follow(index, old['sites'])
    from pe2 import data
    res['patches'], res['loginKeys'] = mod.sites.patches(data), mod.sites.login_keys(REPO, os.path.abspath(args.exe))
    tables = read_tables(mod, args, sorted(old.get('tables') or {}))
    if tables and old.get('tables'):
        changed, same = mod.tables.compare(old['tables'], tables)
        res['tables'] = dict(changed=changed, same=same, notCompared=len(set(old['tables']) - set(tables)))
        if 'Stats' in tables:
            # The server's code writes each inline key as a pair, 1.0's and 0.5.5's: both builds' stats tell a key from
            # any other number.
            both = [mod.reference.load(b)['tables']['Stats'] for b in ('26744644', '27491293')]
            res['statKeys'] = mod.tables.stat_keys(REPO, *both, args.base != '26744644', tables['Stats'])
        if not args.no_offence and {'stat registrar', 'stat lookup', 'stat get', 'stat flag'} <= set(functions):
            step('stat calculators')
            import offence
            names = stat_names()
            rows = offence.registry(functions)
            res['offence'] = dict(replay=offence.replay(offence.vectors(REPO, args.base), functions, rows, names))
            if old.get('registry'):
                res['offence']['registry'] = offence.compare(old['registry'], offence.snapshot(index, rows, names), names)
    out = args.out or os.path.join(REPO, 'Tools', 're', 'out', 'update-check', args.build)
    for f in mod.report.write(res, old, out, REPO): print(f)
    safe, review, unknown = mod.compare.sort_out(res['protocol'])
    print(f'to check live: {len(mod.compare.live(res["protocol"]))} messages (report.md, "Check live")')
    print(f'messages: {len(safe)} safe to apply, {len(review)} to review, {len(unknown)} unknown')


def reference(args):
    mod = modules(args.exe, args.tables, args.bundles)
    shifts = mod.reference.parse_shifts(args.shifts)
    index, new, exe, _ = read_exe(mod, args.exe)
    step('constants')
    base = mod.reference.load(args.sites_from) if args.sites_from else None
    if base:
        sites, results, functions = mod.sites.follow(index, base['sites'])
        for n, r in results.items():
            if r['status'] == 'unknown': print(f'  not found, left out: {n} ({r["evidence"]})')
    else:
        sites = mod.sites.seed(index, args.build)
        if not sites: raise SystemExit('give --sites-from <build>: only the first reference has its own list of places')
        functions = mod.sites.SEEDS[args.build]['functions']
    ids = set(new['cs']) | set(new['sc']) | set(new['cases'])
    ref = dict(new, build=args.build, exe=exe, shifts=shifts, codes=mod.reference.codes(shifts, ids), sites=sites,
               layouts=mod.reference.layouts(args.layouts) if args.layouts else {})
    tables = read_tables(mod, args, sorted((base or {}).get('tables') or {}))
    if tables:
        ref['tables'] = tables
        if 'stat registrar' in functions:
            step('stat calculators')
            import offence
            ref['registry'] = offence.snapshot(index, offence.registry(functions), stat_names())
    out = args.out or mod.reference.path(args.build)
    mod.reference.save(ref, out)
    print(f'{out}: {os.path.getsize(out):,} bytes')


def client_layouts(args):
    """The C→S layouts of a stored build as JSON, for the live check."""
    sys.path[:0] = [HERE, os.path.dirname(HERE)]
    import json
    import reference as reference_
    import report
    ref = reference_.load(args.build)
    rows = []
    for wire in sorted(set(ref['cs']) | set(ref['layouts'])):
        name, layout = ref['layouts'].get(wire, [f'Unnamed{wire:x}', None])
        written = {w['layout'] for w in ref['cs'].get(wire, {}).get('writers', [])}
        # Without a reviewed layout, a writer that only writes one field after another is its own.
        if layout is None and len(written) == 1: layout = report.straight(next(iter(written)))
        code = ref['codes'].get(wire)
        rows.append(dict(wire=f'{wire:#x}', code=None if code is None else f'{code:#x}', name=name, layout=layout))
    out = args.out or os.path.join(REPO, 'Tools', 're', 'out', 'update-check', args.build, 'client-layouts.json')
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, 'w', encoding='utf-8', newline='\n') as f: json.dump(dict(build=args.build, messages=rows), f, indent=1)
    print(f'{out}: {len(rows)} messages, {sum(r["layout"] is None for r in rows)} without a layout')


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = ap.add_subparsers(required=True)
    for name, run in (('compare', compare), ('reference', reference)):
        p = sub.add_parser(name)
        p.set_defaults(run=run)
        p.add_argument('--exe', required=True, help='an executable on this PC; it is only read')
        p.add_argument('--build', required=True, help='its Steam build number')
        p.add_argument('--tables', help='the folder of its .datc64 tables (a POE2_CACHE); filled from --bundles, then by default in the output folder')
        p.add_argument('--bundles', help='its Bundles2 folder, read to fill --tables')
        p.add_argument('--out')
        if run is compare:
            p.add_argument('--base', required=True, help='the known build')
            p.add_argument('--no-offence', action='store_true')
        else:
            p.add_argument('--shifts', required=True, help='the reviewed id table, as Poe2WireIds.Parse reads it')
            p.add_argument('--sites-from', help="the build whose reference lists the constants' places")
            p.add_argument('--layouts', help='the reviewed Poe2ClientLayouts file, for names and layouts')
    p = sub.add_parser('layouts')
    p.set_defaults(run=client_layouts)
    p.add_argument('--build', required=True, help='a build with a stored reference')
    p.add_argument('--out')
    args = ap.parse_args()
    # A folder of its own per build: a table that is already in the folder is not read again.
    if getattr(args, 'bundles', None) and not args.tables:
        args.tables = os.path.join(REPO, 'Tools', 're', 'out', 'update-check', args.build, 'tables')
    args.run(args)


if __name__ == '__main__':
    main()
