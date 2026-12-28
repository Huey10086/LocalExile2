"""Fetch poe2db.tw's page of every skill, spirit and support gem in data/poe2/gems.json, as a cross-reference for the
gem coverage matrix (scripts/re/poe2/gem_coverage.py). Web pages are REFERENCE, not authority: the client's data wins.

    python scripts/re/poe2/web/poe2db_gems.py [--limit N] [--only NAME ...]

Politeness: robots.txt is read first (poe2db disallows only /*/marked and /*/markdown_history), one request per
1.1 s, a generic User-Agent ("LocalExile-research"), every page cached under data/web/poe2db/gems/<slug>.html (data/
is git-ignored: scraped pages are never committed) and never fetched twice. A missing page (404) is cached as an empty
file so it is not asked again.

Output: data/web/poe2db/gems-summary.json, {gem name: {"url", "description", "mods": [stat lines of the gem's first
box], "quality": [...]}} in our own extraction (tags stripped, whitespace collapsed). Consumers label every value they
take from it "web:poe2db.tw/us/<slug>".
"""
import argparse
import html
import json
import os
import re
import sys
import time
import urllib.robotparser

import requests

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..', '..'))
GEMS = os.path.join(ROOT, 'data', 'poe2', 'gems.json')
# data/web lives in the main checkout (git-ignored); a worktree reaches it through POE2_WEB_CACHE or its own data/web.
CACHE = os.environ.get('POE2_WEB_CACHE') or os.path.join(ROOT, 'data', 'web')
BASE = 'https://poe2db.tw/us/'
AGENT = 'LocalExile-research'
DELAY = 1.1


def slug(name):
    return name.replace("'", '').replace(' ', '_')


def text(fragment):
    t = re.sub(r'<br\s*/?>', ' ', fragment)
    t = re.sub(r'<[^>]+>', '', t)
    t = html.unescape(t).replace('�', '-')
    return re.sub(r'\s+', ' ', t).strip()


def parse(page):
    """The gem's description, the stat lines of its first two item boxes and their quality lines."""
    m = re.search(r'<div class="secDescrText">(.*?)</div>', page, re.S)
    description = text(m.group(1)) if m else None
    if description is None:
        og = re.search(r'<meta property="og:description" content="([^"]*)"', page)
        description = html.unescape(og.group(1)) if og else None
    mods, quality = [], []
    start = m.end() if m else 0
    end = page.find('<div class="hybridHeader', page.find('<div class="hybridHeader', start) + 1)
    block = page[start:end if end > start else start + 200000]
    q = block.find('quality-text')
    main, rest = (block[:q], block[q:]) if q >= 0 else (block, '')
    # The explicit lines of the gem's boxes (a meta gem's second box is its support part), quality apart.
    for d in re.findall(r'<div class="explicitMod">(.*?)</div>', main + rest, re.S):
        line = text(d)
        if line: mods.append(line)
    for d in re.findall(r'<div class="(?:secondary)?[qQ]ualityMod">(.*?)</div>', rest, re.S):
        line = text(d)
        if line: quality.append(line)
    return {'description': description, 'mods': mods, 'quality': quality}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--limit', type=int, default=0)
    ap.add_argument('--only', nargs='*')
    args = ap.parse_args()
    gems = json.load(open(GEMS, encoding='utf-8'))['skills']
    names = sorted({g['name'] for g in gems if g.get('name')})
    if args.only: names = [n for n in names if n in args.only]
    out_dir = os.path.join(CACHE, 'poe2db', 'gems')
    os.makedirs(out_dir, exist_ok=True)
    session = requests.Session()
    session.headers['User-Agent'] = AGENT
    # robots.txt through the same session (urllib's own read is refused by the site's CDN, which reads as "disallow all").
    robots = urllib.robotparser.RobotFileParser()
    robots.parse(session.get('https://poe2db.tw/robots.txt', timeout=30).text.splitlines())
    names = [n for n in names if not n.startswith('[DNT]')]   # unreleased placeholder gems have no page
    fetched = 0
    summary = {}
    for name in names:
        s = slug(name)
        path = os.path.join(out_dir, s + '.html')
        url = BASE + s
        if not os.path.exists(path):
            if args.limit and fetched >= args.limit: continue
            if not robots.can_fetch(AGENT, url):
                print('robots.txt disallows', url, file=sys.stderr)
                continue
            for attempt in range(3):
                try:
                    r = session.get(url, timeout=30)
                    break
                except requests.RequestException as e:
                    print('retry', url, e, file=sys.stderr)
                    time.sleep(5)
            else:
                continue
            fetched += 1
            body = r.text if r.status_code == 200 else ''
            with open(path, 'w', encoding='utf-8') as f: f.write(body)
            if r.status_code != 200: print(r.status_code, url, file=sys.stderr)
            time.sleep(DELAY)
        page = open(path, encoding='utf-8').read()
        if page:
            summary[name] = {'url': url, **parse(page)}
    with open(os.path.join(CACHE, 'poe2db', 'gems-summary.json'), 'w', encoding='utf-8') as f:
        json.dump(summary, f, indent=1, ensure_ascii=False)
    print(f'{len(summary)} of {len(names)} gems summarised, {fetched} pages fetched')


if __name__ == '__main__':
    main()
