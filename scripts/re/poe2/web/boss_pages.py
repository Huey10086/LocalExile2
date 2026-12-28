"""Fetches the public boss pages of Path of Exile 2 for the boss engine's server-only facts (phases, rotations, cues).

    python scripts/re/poe2/web/boss_pages.py              fetch what is not cached yet, then list the pages
    python scripts/re/poe2/web/boss_pages.py --offline    only list what is cached

The boss AI (.ais files) is server-side and not in the client bundles: life thresholds of phase changes, which ability a
phase adds, where a teleport goes, which corpses a skill picks. The client data is the authority for everything else
(bosses.json, animation clips, GeometryTrigger rows); this script only gathers what the community has written down
about the fights, so a value taken from it can carry provenance "web:<site>".

Sources (robots.txt checked 2026-12-05):
- poe2wiki.net: the MediaWiki API (api.php, not disallowed; /index.php is), action=parse, prop=wikitext. The boss
  pages carry per-phase skill tables (skill, description, cues: the voice line and telegraph) and the phase thresholds.
- poe2db.tw: the monster page per name (/us/<Name>): the MonsterVarieties stats and the GrantedEffects lists, i.e.
  client data again; kept for cross-checks only.
- maxroll.gg is NOT fetched: its robots.txt forbids automated retrieval. Its guides were the previous source of some
  thresholds in the code; those are now replaced by poe2wiki values or labelled as unconfirmed.

Raw pages go to <cache>/poe2wiki/<title>.json and <cache>/poe2db/<slug>.html, cache = $LOCALEXILE_WEB_CACHE or
<repo>/data/web (gitignored: scraped pages are never committed). Requests carry a generic User-Agent, are spaced at least
2 s apart (longer after a 429), and a cached page is never fetched again.
"""
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", "..", "..", ".."))
CACHE = os.environ.get("LOCALEXILE_WEB_CACHE") or os.path.join(REPO, "data", "web")
UA = {"User-Agent": "LocalExile-research"}
DELAY = 2.0

# Campaign areas (acts and interludes) and the pinnacle / citadel arenas whose bosses are fetched.
CAMPAIGN = re.compile(r"^(G[1-4]_|P[1-3]_)")
PINNACLE = re.compile(r"^(MapUberBoss_|BreachDomain_|Abyss_Pinnacle)")

# Pages that are not one boss: the act overviews and the encounter mechanics pages, and bosses the bosses.json list
# names differently or does not have (the forms a fight changes into).
EXTRA_WIKI = [
    "Act 1", "Act 2", "Act 3", "Act 4", "Interlude", "Act boss", "Pinnacle boss", "Boss", "Monster", "Rare monster",
    "Monster modifier", "Unique monster", "Geonor, the Putrid Wolf", "The King in the Mists", "Jamanra, the Abomination",
    "Tavakai", "Doryani's Triumph", "The Arbiter of Ash", "Xesht, We That Are One", "Zarokh, the Temporal",
    "The Trialmaster", "Sekhema Asala", "The Executioner", "Kosis, The Revelation", "Omniphobia, Fear Manifest",
    "Rotten Wolf", "Court Werewolf", "Drowned", "Crazed Guard", "Hungering Stalker", "Bloom Serpent",
    "The King in the Mists (Freythorn)", "Iktab, the Deathlord", "Court Werewolves", "Rare monsters",
    "Unique monsters", "Monster modifiers",
]

_last = [0.0]


def _get(url):
    """(status, body); status None for a failure that must not be cached (network trouble, 429 / 5xx after the
    retries: the site asked us to slow down, so the next run tries again)."""
    for attempt in range(4):
        wait = _last[0] + DELAY - time.time()
        if wait > 0:
            time.sleep(wait)
        _last[0] = time.time()
        req = urllib.request.Request(url, headers=UA)
        try:
            with urllib.request.urlopen(req, timeout=40) as r:
                return r.status, r.read().decode("utf-8", "replace")
        except urllib.error.HTTPError as e:
            if e.code == 429 or e.code >= 500:
                retry = e.headers.get("Retry-After")
                pause = int(retry) if retry and retry.isdigit() else 30 * (attempt + 1)
                print(f"  ! {url}: {e.code}, waiting {pause} s", file=sys.stderr)
                time.sleep(pause)
                continue
            return e.code, ""
        except Exception as e:
            print(f"  ! {url}: {e}", file=sys.stderr)
            return None, ""
    return None, ""


def _safe(name):
    return re.sub(r"[^A-Za-z0-9_.-]+", "_", name).strip("_")


def wiki_page(title, offline):
    path = os.path.join(CACHE, "poe2wiki", _safe(title) + ".json")
    if os.path.exists(path):
        return json.load(open(path, encoding="utf-8"))
    if offline:
        return None
    q = urllib.parse.urlencode({"action": "parse", "page": title, "prop": "wikitext", "format": "json",
                                "redirects": 1})
    status, body = _get("https://www.poe2wiki.net/api.php?" + q)
    if status is None:
        return None
    doc = {"title": title, "status": status, "fetched": time.strftime("%Y-%m-%d"),
           "url": "https://www.poe2wiki.net/wiki/" + urllib.parse.quote(title.replace(" ", "_"))}
    try:
        doc["api"] = json.loads(body)
    except ValueError:
        doc["api"] = None
    os.makedirs(os.path.dirname(path), exist_ok=True)
    json.dump(doc, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    return doc


def poe2db_slug(name):
    """poe2db's page name: the monster's name with spaces as underscores (commas and apostrophes kept, URL-quoted)."""
    return urllib.parse.quote(name.strip().replace(" ", "_"), safe="_")


def poe2db_page(name, offline):
    slug = poe2db_slug(name)
    path = os.path.join(CACHE, "poe2db", _safe(name) + ".html")
    if os.path.exists(path):
        return path
    if offline:
        return None
    status, body = _get("https://poe2db.tw/us/" + slug)
    if status is None:
        return None
    os.makedirs(os.path.dirname(path), exist_ok=True)
    open(path, "w", encoding="utf-8").write(f"<!-- status {status} fetched {time.strftime('%Y-%m-%d')} -->\n" + body)
    return path


def boss_names():
    rows = json.load(open(os.path.join(REPO, "data", "poe2", "bosses.json"), encoding="utf-8"))
    rows = next(iter(rows.values()))
    names = []
    for b in rows:
        areas = [a["area"] for a in b.get("areas", [])]
        if any(CAMPAIGN.match(a) or PINNACLE.match(a) for a in areas):
            name = b["name"].strip()
            if name not in names:
                names.append(name)
    return names


def main():
    offline = "--offline" in sys.argv
    names = boss_names()
    titles = names + [t for t in EXTRA_WIKI if t not in names]
    found = 0
    for t in titles:
        doc = wiki_page(t, offline)
        api = (doc or {}).get("api") or {}
        ok = "parse" in api
        found += ok
        print(f"wiki {'ok ' if ok else '-- '} {t}")
    for n in names:
        p = poe2db_page(n, offline)
        print(f"db   {'ok ' if p else '-- '} {n}")
    print(f"{found}/{len(titles)} wiki pages; cache {CACHE}")


if __name__ == "__main__":
    main()
