"""Finds stats that a merge left with more readers than either side had: the usual sign that both teams' code for one
effect stayed and it now counts twice. It compares the source text, so it needs no test, no build and no game data.

    python scripts/re/poe2/stat_readers.py                      HEAD, a merge, against its parents
    python scripts/re/poe2/stat_readers.py REF [PARENT ...]     REF against these parents (default: its own)
    python scripts/re/poe2/stat_readers.py --work [PARENT ...]  the working tree (default: HEAD, and MERGE_HEAD in a merge)
    python scripts/re/poe2/stat_readers.py --range A..B         every merge in A..B, as far as B still has the extra readers
      --first-parent   with --range: only the merges of the branch itself (all of a big branch take minutes)
      --work           with --range: as far as the working tree still has them
      --all    also show what stat_readers_ok.tsv lists

A stat is shown when it has more reads than in EACH parent and more than stat_readers_ok.tsv allows (stat, reads, reason;
the reads are the number looked at, so one more is shown again). A letter before a read says which parent has the same line
(A the first, B the second ...), "new" none. Exit code 1 when something is shown.

A read is a mention of the stat's name in src/: as a string, through a string constant (its declaration does not count),
or as a composed string $"base_{x}" whose parts stand in the same file and give a name the source or the tables have.

It also shows statements that stand twice within REPEAT lines, as they do in no parent: two sides that added the same line at
two places of one function. Those are listed in stat_readers_ok.tsv by "line", the file's name and the statement.

What it CANNOT see:
- reads by number: a stat's key (0x4db0), or a constant of one;
- a stat read once in a shared helper that two places call: the helper's stat has one read, the effect comes twice;
- names put together otherwise ("a" + b, Replace), or from parts of another file, and lists read from data;
- one effect under two names (a stat and the combined stat it flows into), and loops over all stats of a set;
- the difference between a read, a write and a mere list: it only counts mentions, look at each;
- a doubled effect with no more reads than one parent had (one reader replaced by a doubling one).
The tables that only number stats (KEY_TABLES) are left out; the calculators' and conditions' tables count, they apply stats.
"""
import argparse, collections, io, os, re, subprocess, sys, tarfile

KEY_TABLES = re.compile(r'(StatReads100|SkillStatKeys|SetKeys100|MonsterSetStats100)\.cs$|/(obj|bin)/')
OK = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'stat_readers_ok.tsv')
REPEAT = 12
STAT = re.compile(r'^[a-zA-Z0-9%+\-]+(_[a-zA-Z0-9%+\-]+)+$')
TOKEN = re.compile(r'''//[^\n]*|/\*.*?\*/|(?P<raw>\$*"{3,}.*?"{3,})|(?P<verb>\$?@\$?"(?:[^"]|"")*")|(?P<inter>\$"(?:\\.|\{\{|\}\}|\{[^{}\n]*\}|[^"\\\n])*")|(?P<str>"(?:\\.|[^"\\\n])*")|'(?:\\.|[^'\\\n])+\'''', re.S)
MEMBER = re.compile(r'^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|internal|protected|static|readonly|sealed|partial|override|const|async|required|virtual)\s+)+[^=;\n(]*?(\w+)\s*(?:<[^>\n]*>)?\s*(?:\(|=|\{|;|$)', re.M)
CLASS = re.compile(r'\b(?:class|record|struct|interface)\s+(?:struct\s+|class\s+)?(\w+)')


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, check=True).stdout


def sources(ref):
    """path -> text of the C# files under src/ at a commit, or in the working tree (None)."""
    if ref is None:
        out = {}
        for path in git('ls-files', '-co', '--exclude-standard', 'src').decode().splitlines():
            if path.endswith('.cs') and not KEY_TABLES.search(path) and os.path.exists(path):
                out[path] = open(path, encoding='utf-8-sig').read().replace('\r\n', '\n')
        return out
    with tarfile.open(fileobj=io.BytesIO(git('archive', ref, 'src'))) as tar:
        return {m.name: tar.extractfile(m).read().decode('utf-8-sig').replace('\r\n', '\n')
                for m in tar if m.isfile() and m.name.endswith('.cs') and not KEY_TABLES.search(m.name)}


class File:
    def __init__(self, text):
        self.text, self.strings, self.composed = text, [], []
        code = []
        last = 0
        def scan(start, end):          # the strings inside an interpolation's holes
            for m in re.finditer(r'"((?:\\.|[^"\\\n])*)"', text[start:end]):
                self.strings.append((start + m.start(), m[1]))
        for m in TOKEN.finditer(text):
            code.append(text[last:m.start()])
            code.append(re.sub(r'[^\n]', ' ', m[0]))
            last = m.end()
            if m['str']: self.strings.append((m.start(), m[0][1:-1]))
            elif m['verb'] and '$' not in m[0][:2]: self.strings.append((m.start(), m[0].split('"', 1)[1][:-1]))
            elif m['inter']:
                holes = [h for h in re.finditer(r'\{([^{}\n]*)\}', m[0])]
                for h in holes: scan(m.start() + h.start(), m.start() + h.end())
                if len(holes) == 1: self.composed.append((m.start(), m[0][2:holes[0].start()], m[0][holes[0].end():-1]))
        code.append(text[last:])
        self.code = ''.join(code)          # as long as the text, strings and comments blank
        self.classes = [(m.start(), m[1]) for m in CLASS.finditer(self.code)]
        self.members = [(m.start(1), m[1]) for m in MEMBER.finditer(self.code)]
        self.lines = [0] + [i + 1 for i, c in enumerate(text) if c == '\n']

    @staticmethod
    def before(marks, at, default=''):
        lo, hi = 0, len(marks)
        while lo < hi:
            mid = (lo + hi) // 2
            if marks[mid][0] <= at: lo = mid + 1
            else: hi = mid
        return marks[lo - 1][1] if lo else default

    def line(self, at):
        import bisect
        n = bisect.bisect_right(self.lines, at)
        end = self.lines[n] - 1 if n < len(self.lines) else len(self.text)
        return n, ' '.join(self.text[self.lines[n - 1]:end].split())


TEXTS = {}


def texts(ref):
    if ref not in TEXTS: TEXTS[ref] = sources(ref)
    return TEXTS[ref]


def reads(ref):
    """stat -> its reads [(file, line number, member, line)]."""
    files = {p: File(t) for p, t in texts(ref).items()}
    consts = collections.defaultdict(list)           # name -> [(class, file, at, value)]
    declared = collections.defaultdict(set)
    for path, f in files.items():
        value = dict(f.strings)
        for m in re.finditer(r'\b(?:const|static\s+readonly)\s+string\s', f.code):
            end = f.code.find(';', m.end())
            for d in re.finditer(r'(\w+)\s*=\s*', f.code[m.end():end]):
                # the blanks of the string were eaten by \s*: it starts right behind the '='
                at = m.end() + d.start() + d[0].index('=') + 1
                while at < end and f.text[at].isspace(): at += 1
                rest = f.text[at + len(value.get(at, '')) + 2:end].lstrip()
                if at in value and rest[:1] in ('', ','):
                    consts[d[1]].append((File.before(f.classes, at), path, at, value[at]))
                    declared[path].add(at)
    known = {s for f in files.values() for _, s in f.strings if STAT.match(s)}
    found = collections.defaultdict(list)
    def add(stat, path, at):
        n, line = files[path].line(at)
        found[stat].append((path, n, File.before(files[path].members, at), line))
    names = re.compile(r'(?:\b(\w+)\s*\.\s*)?\b(' + '|'.join(sorted(map(re.escape, consts), key=len, reverse=True)) + r')\b') if consts else None
    for path, f in files.items():
        for at, s in f.strings:
            if STAT.match(s) and at not in declared[path]: add(s, path, at)
        pieces = {s for _, s in f.strings}
        for at, head, tail in f.composed:
            if len(head) + len(tail) < 6: continue
            for p in pieces:
                if head + p + tail in known: add(head + p + tail, path, at)
        own = {c for _, c in f.classes}
        for m in names.finditer(f.code) if names else ():
            here = File.before(f.classes, m.start())
            of = consts[m[2]]
            if m[1]: pick = [c for c in of if c[0] == m[1]]
            else:
                near = [c for c in of if c[1] == path and c[2] < m.start()]
                pick = near[-1:] or [c for c in of if c[0] == here] or [c for c in of if c[0] in own]
            if not pick or not STAT.match(pick[0][3]): continue
            tail = f.code[m.end():m.end() + 3].lstrip()
            if any(c[1] == path and m.start() < c[2] and c[2] - m.end() < 12 and tail.startswith('=') for c in of): continue   # its declaration
            add(pick[0][3], path, m.start())
    return found


def repeats(ref):
    """(file name, statement) -> line number, of the statements that stand twice within REPEAT lines."""
    out = {}
    for path, text in texts(ref).items():
        lines = [' '.join(l.split()) for l in text.split('\n')]
        for i, l in enumerate(lines):
            if len(l) >= 28 and not re.match(r'(//|case |return |\[|private|public|internal|protected)', l) and l in lines[i + 1:i + REPEAT]:
                out.setdefault((os.path.basename(path), l), i + 1)
    return out


def show_repeats(ref, parents, ok, tip=False):
    """The repeated statements of ref that no parent has; with tip only those that stand there still."""
    before = [repeats(p) for p in parents]
    now = repeats(ref); last = repeats(tip) if tip is not False else now
    got = [k for k in now if k in last and not any(k in b for b in before) and '\t'.join(('line',) + k) not in ok]
    for name, line in got: print(f"repeated line  {name.replace('InstanceSessionPoe2.', '~')}:{last[(name, line)]}: {line[:190]}")
    return len(got)


def allowed():
    out = {}
    if os.path.exists(OK):
        for line in open(OK, encoding='utf-8'):
            if line.strip() and not line.startswith('#'):
                stat, count, *rest = line.rstrip('\r\n').split('\t')
                if stat == 'line': out['\t'.join((stat, count, rest[0]))] = 1
                else: out[stat] = int(count)
    return out


def compare(merged, parents, ok, tip=None):
    shown = {}
    for stat, places in merged.items():
        count = len(places)
        if count <= max(len(p.get(stat, [])) for p in parents) or count <= ok.get(stat, 0): continue
        if tip is not None:
            if len(tip.get(stat, [])) < count: continue
            places = tip[stat]
            if len(places) <= ok.get(stat, 0): continue
        shown[stat] = places
    return shown


def show(shown, parents):
    for stat in sorted(shown):
        print(f"{stat}  {len(shown[stat])} reads; parents {' '.join(str(len(p.get(stat, []))) for p in parents)}")
        for path, n, member, line in shown[stat]:
            has = ''.join(chr(65 + i) for i, p in enumerate(parents) if any(r[0] == path and r[3] == line for r in p.get(stat, [])))
            print(f"    {has or 'new':4}{path.split('/')[-1].replace('InstanceSessionPoe2.', '~')}:{n} {member}: {line[:170]}")


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument('refs', nargs='*'); a.add_argument('--work', action='store_true'); a.add_argument('--range'); a.add_argument('--first-parent', action='store_true'); a.add_argument('--all', action='store_true')
    o = a.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    os.chdir(git('rev-parse', '--show-toplevel').decode().strip())
    ok = {} if o.all else allowed()
    cache = {}
    def of(ref):
        key = ref and git('rev-parse', ref + '^{commit}').decode().strip()
        if key not in cache: cache[key] = reads(key)
        return cache[key]
    total = 0
    if o.range:
        tip = of(None if o.work else o.range.split('..')[1])
        for row in git('log', '--merges', '--reverse', *(['--first-parent'] if o.first_parent else []), '--format=%h %p|%s', o.range).decode('utf-8').splitlines():
            hashes, subject = row.split('|', 1)
            ref, *parents = hashes.split()
            sides = [of(p) for p in parents]
            got = compare(of(ref), sides, ok, tip)
            print(f'== {ref} {subject}'); show(got, sides)
            total += len(got) + show_repeats(ref, parents, ok, None if o.work else o.range.split('..')[1])
    else:
        if o.work:
            parents = o.refs or ['HEAD'] + (['MERGE_HEAD'] if subprocess.run(['git', 'rev-parse', '-q', '--verify', 'MERGE_HEAD'], capture_output=True).returncode == 0 else [])
            ref = None
        else:
            ref = o.refs[0] if o.refs else 'HEAD'
            parents = o.refs[1:] or git('log', '-1', '--format=%p', ref).decode().split()
        sides = [of(p) for p in parents]
        got = compare(of(ref), sides, ok)
        show(got, sides); total = len(got) + show_repeats(ref, parents, ok)
    print(f'{total} stats or lines stand more often than in each parent')
    sys.exit(1 if total else 0)


if __name__ == '__main__': main()
