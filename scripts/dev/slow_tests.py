"""Which tests are slow, from the trx files of a run, and the trait by which the quick set leaves them out.

    python -B scripts/dev/slow_tests.py <trx file or folder> ...             lists what is slow but not marked, or marked but fast
    python -B scripts/dev/slow_tests.py --mark <trx file or folder> ...      brings [Trait("Speed", "Slow")] in line with the run

A test method is slow when its longest case took --seconds (5) or more. A method that the files do not name keeps its mark, so the
files of a filtered run are fine. Take a full run: on a busy machine a test takes longer. Exit code 1: the list is not empty.
"""
import argparse
import collections
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
MARK = '[Trait("Speed", "Slow")]'
CLASS = re.compile(r'( *)(?:(?:public|internal|private|protected|sealed|abstract|static|partial) )*class (\w+)')
METHOD = re.compile(r'( *)public (?:static |async |override |virtual )*(?:void|Task|ValueTask) (\w+)\(')
TEST = re.compile(r' *\[(?:Fact|Theory)\b')


def durations(paths):
    """{(class, method): seconds of its longest case} from the trx files."""
    longest = collections.defaultdict(float)
    for path in paths:
        for f in sorted(glob.glob(os.path.join(path, '**', '*.trx'), recursive=True)) if os.path.isdir(path) else [path]:
            for _, e in ET.iterparse(f):
                if e.tag.endswith('}UnitTestResult'):
                    h, m, s = (e.get('duration') or '0:0:0').split(':')
                    name = e.get('testName').split('(')[0].replace('+', '.').split('.')
                    key = name[-2], name[-1]
                    longest[key] = max(longest[key], int(h) * 3600 + int(m) * 60 + float(s))
    return dict(longest)


def methods(lines):
    """(class, method, line of its [Fact] or [Theory], line of its mark or None) of each test in a source file."""
    around, test, mark = [], None, None
    for i, line in enumerate(lines):
        if c := CLASS.match(line):
            around = [a for a in around if a[0] < len(c[1])] + [(len(c[1]), c[2])]
        if TEST.match(line):
            test = i
        if line.strip() == MARK:
            mark = i
        if m := METHOD.match(line):
            if test is not None:
                yield next(name for indent, name in reversed(around) if indent < len(m[1])), m[2], test, mark
            test = mark = None


def bring_in_line(text, took, seconds):
    """The source with its marks right, what is newly marked and what no longer is."""
    lines, slow, fast = text.split('\n'), [], []
    for name, method, test, mark in reversed(list(methods(lines))):
        time = took.get((name, method))
        if time is None or (time >= seconds) == (mark is not None):
            continue
        if mark is not None:
            del lines[mark]
            fast.append((time, f'{name}.{method}'))
        else:
            end = '\r' if lines[test].endswith('\r') else ''
            lines.insert(test + 1, re.match(' *', lines[test])[0] + MARK + end)
            slow.append((time, f'{name}.{method}'))
    return '\n'.join(lines), slow, fast


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('trx', nargs='+')
    ap.add_argument('--seconds', type=float, default=5)
    ap.add_argument('--mark', action='store_true', help='write the marks into the sources')
    args = ap.parse_args()
    took, slow, fast = durations(args.trx), [], []
    if not took:
        sys.exit('no results in these files')
    for path in sorted(glob.glob(os.path.join(ROOT, 'tests', '**', '*.cs'), recursive=True)):
        if re.search(r'[\\/](bin|obj)[\\/]', path):
            continue
        with open(path, encoding='utf-8', newline='') as f:
            text = f.read()
        new, s, q = bring_in_line(text, took, args.seconds)
        slow, fast = slow + s, fast + q
        if args.mark and new != text:
            with open(path, 'w', encoding='utf-8', newline='') as f:
                f.write(new)
    done = 'marked' if args.mark else 'slow, not marked'
    undone = 'mark taken away' if args.mark else 'marked, but fast'
    for what, tests in ((done, slow), (undone, fast)):
        for time, name in sorted(tests, reverse=True):
            print(f'{time:7.1f} s  {name}  ({what})')
    print(f'{len(took)} test methods in the results; {done}: {len(slow)}, {undone}: {len(fast)}')
    return 0 if args.mark or not slow + fast else 1


if __name__ == '__main__':
    sys.exit(main())
