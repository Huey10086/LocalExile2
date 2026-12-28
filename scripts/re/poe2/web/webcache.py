"""A polite, cached web fetcher for the PoE2 reference sites (Agents/docs/poe2-items-crafting.md, "Web sources").

Every page is stored once under data/web/<site>/ (gitignored: scraped pages are never committed) and read from there
afterwards; a new request waits at least one second after the previous one, sends a generic User-Agent and no personal
data, and asks nothing robots.txt disallows (checked per site with urllib.robotparser). `--offline` on any script that
imports this reads the cache only.

The sites are reference, not authority: the client's data and code win where they disagree, and every value taken
from a page is labelled "web:<site>" where it is used.
"""
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(HERE))))
WEB = os.path.join(REPO, "data", "web")
AGENT = "LocalExile-research"
OFFLINE = "--offline" in sys.argv

_last = [0.0]
# Seconds between two requests per site: at least 1 (the house rule); the wiki answers 429 at that pace.
DELAY = {"poe2wiki": 4.0}
_robots = {}


def _rules(root):
    """The `User-agent: *` (or our agent's) Allow / Disallow rules of the site's robots.txt, read with our own
    User-Agent (urllib's default one is refused by some sites, which robotparser takes as "disallow all")."""
    req = urllib.request.Request(root + "/robots.txt", headers={"User-Agent": AGENT})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            text = r.read().decode("utf-8", errors="replace")
    except Exception:  # no robots.txt: no restriction (the standard's rule)
        return []
    rules, applies = [], False
    for line in text.splitlines():
        line = line.split("#", 1)[0].strip()
        if ":" not in line:
            continue
        key, value = (s.strip() for s in line.split(":", 1))
        key = key.lower()
        if key == "user-agent":
            applies = value == "*" or value.lower() in AGENT.lower()
        elif applies and key in ("allow", "disallow") and value:
            rules.append((key == "allow", value))
    return rules


def _matches(pattern, target):
    regex = "^" + ".*".join(re.escape(p) for p in pattern.rstrip("$").split("*")) + ("$" if pattern.endswith("$") else "")
    return re.match(regex, target) is not None


def _allowed(url):
    """RFC 9309: the longest matching rule wins, Allow on a tie; wildcards (*) and $ understood."""
    parts = urllib.parse.urlsplit(url)
    root = f"{parts.scheme}://{parts.netloc}"
    if root not in _robots:
        _robots[root] = _rules(root)
    target = parts.path + ("?" + parts.query if parts.query else "")
    best = None
    for allow, pattern in _robots[root]:
        if _matches(pattern, target) and (best is None or len(pattern) > len(best[1]) or len(pattern) == len(best[1]) and allow):
            best = (allow, pattern)
    return best is None or best[0]


def _name(url):
    parts = urllib.parse.urlsplit(url)
    tail = parts.path.strip("/") + ("?" + parts.query if parts.query else "")
    return re.sub(r"[^A-Za-z0-9._()-]+", "_", tail)[:180] or "index"


def path_of(site, url, ext):
    return os.path.join(WEB, site, _name(url) + ext)


def get(site, url, ext=".html"):
    """The page's text from data/web/<site>/, fetched first when missing (None offline or when refused)."""
    path = path_of(site, url, ext)
    if os.path.exists(path):
        return open(path, encoding="utf-8").read()
    if OFFLINE:
        return None
    if not _allowed(url):
        print(f"robots.txt disallows {url}", file=sys.stderr)
        return None
    body = None
    for attempt in range(4):
        wait = _last[0] + DELAY.get(site, 1.0) - time.time()
        if wait > 0:
            time.sleep(wait)
        req = urllib.request.Request(url, headers={"User-Agent": AGENT})
        try:
            with urllib.request.urlopen(req, timeout=60) as r:
                body = r.read().decode("utf-8", errors="replace")
            _last[0] = time.time()
            break
        except urllib.error.HTTPError as e:
            _last[0] = time.time()
            if e.code != 429 or attempt == 3:
                print(f"{url}: {e}", file=sys.stderr)
                return None
            # Too many requests: back off as the site asks (Retry-After), else 30 s, 60 s, 90 s.
            pause = int(e.headers.get("Retry-After") or 30 * (attempt + 1))
            print(f"{url}: 429, waiting {pause} s", file=sys.stderr)
            time.sleep(pause)
        except Exception as e:
            _last[0] = time.time()
            print(f"{url}: {e}", file=sys.stderr)
            return None
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(body)
    return body


def wiki(title):
    """A poe2wiki.net page's wikitext through the MediaWiki API (api.php is allowed by its robots.txt; /index.php is
    not), cached as data/web/poe2wiki/<title>.json. None when the page does not exist."""
    url = "https://www.poe2wiki.net/api.php?" + urllib.parse.urlencode(
        {"action": "parse", "page": title, "prop": "wikitext", "format": "json"})
    text = get("poe2wiki", url, ".json")
    if not text:
        return None
    try:
        doc = json.loads(text)
    except json.JSONDecodeError:
        return None
    body = (doc.get("parse") or {}).get("wikitext", {}).get("*")
    # A redirect page is followed by hand (the API's own "redirects" parameter is one robots.txt names).
    m = re.match(r"\s*#REDIRECT\s*\[\[([^\]#|]+)", body or "", re.I)
    return wiki(m.group(1).strip()) if m and _depth(title) else body


_seen = []


def _depth(title):
    _seen.append(title)
    return _seen.count(title) < 2


def poe2db(page):
    """A poe2db.tw page (https://poe2db.tw/us/<page>), cached as data/web/poe2db/us_<page>.html."""
    return get("poe2db", "https://poe2db.tw/us/" + page)
