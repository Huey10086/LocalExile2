"""Fetches the community quest references for the PoE2 campaign (Acts 1-4, the interludes) into data/web/ and writes a
plain-text digest of each page for reading next to the client's QuestStates (Agents/docs/poe2-quests-act1-2.md,
poe2-quests-act3-4.md).

    python scripts/re/poe2/web/quests_web.py            fetch what is not cached yet, then write the digests
    python scripts/re/poe2/web/quests_web.py --offline  only the cached pages

Web data is REFERENCE: the client's tables and scripts win where they disagree, and every value the server takes from
these pages is labelled "web:<site>" where it is used. The raw pages are gitignored (data/web/) and never committed.

Sources (robots.txt checked 2026-12-05: poe2wiki.net disallows /index.php and Special: pages, not /api.php; poe2db.tw
disallows only /*/marked and /*/markdown_history):
- poe2wiki.net: the "Quest" page's Act 1-4 and Interludes sections name every quest page; each page's wikitext comes
  from api.php?action=parse&prop=wikitext (data/web/poe2wiki/<Page>.json), plus the act pages, "Quest reward",
  "Ascendancy class" and the trials' pages;
- poe2db.tw: /us/Quest (quest items, rewards, the quests with their steps) and /us/Act (data/web/poe2db/<page>.html).

Politeness: one request per 3 s at most (the wiki rate-limits faster clients; a 429 backs off and is not cached), User-Agent "LocalExile-research", every page cached and never fetched twice.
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
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(HERE))))
WEB = os.path.join(REPO, "data", "web")
UA = "LocalExile-research"
WIKI_API = "https://www.poe2wiki.net/api.php?action=parse&format=json&prop=wikitext&redirects=1&page="
POE2DB = "https://poe2db.tw/us/"
SECTIONS = ("act1", "act2", "act3", "act4", "interlude")
EXTRA_WIKI = ["Quest", "Act 1", "Act 2", "Act 3", "Act 4", "Interludes", "Quest reward", "Ascendancy class",
              "Trial of the Sekhemas", "The Trial of Chaos", "Book of Specialisation", "Spirit"]
POE2DB_PAGES = ["Quest", "Act"]

DELAY = 3.0   # seconds between requests (poe2wiki.net answers 429 at one per second)
_last = [0.0]
OFFLINE = "--offline" in sys.argv


def fetch(url, path):
    """The page at url, from the cache at path or fetched (≤ 1 request/s) and cached. None offline without a cache."""
    if os.path.exists(path):
        with open(path, encoding="utf-8") as f:
            return f.read()
    if OFFLINE:
        return None
    body = None
    for attempt in range(6):
        wait = DELAY - (time.time() - _last[0])
        if wait > 0:
            time.sleep(wait)
        _last[0] = time.time()
        req = urllib.request.Request(url, headers={"User-Agent": UA})
        try:
            body = urllib.request.urlopen(req, timeout=60).read().decode("utf-8", "replace")
            break
        except urllib.error.HTTPError as e:
            if e.code == 429 or e.code >= 500:  # rate limited: back off (Retry-After when given), not cached
                pause = int(e.headers.get("Retry-After") or 0) or 15 * (attempt + 1)
                print(f"  {url}: {e.code}, waiting {pause} s")
                time.sleep(pause)
                continue
            print(f"  {url}: {e}")   # a missing page is kept as an empty record, so it is not asked for again
            body = json.dumps({"error": str(e)}) if path.endswith(".json") else ""
            break
        except Exception as e:
            print(f"  {url}: {e}")
            return None
    if body is None:
        return None
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        f.write(body)
    return body


def safe(name):
    return re.sub(r"[^\w\-. ()']", "_", name)


def wiki(page):
    body = fetch(WIKI_API + urllib.parse.quote(page), os.path.join(WEB, "poe2wiki", safe(page) + ".json"))
    if not body:
        return None
    try:
        doc = json.loads(body)
    except ValueError:
        return None
    return doc.get("parse", {}).get("wikitext", {}).get("*")


def quest_pages(index):
    """The quest page names of the Quest page's act and interlude sections ({{Ql|Page|Label}})."""
    pages = []
    for sec in SECTIONS:
        m = re.search(rf"<section begin={sec} />(.*?)<section end={sec} />", index, re.S | re.I)
        if not m:
            continue
        for q in re.findall(r"\{\{[Qq]l\|([^}|]+)", m.group(1)):
            pages.append((sec, q.strip()))
    return pages


def plain(wikitext):
    """Wikitext as readable lines: templates' arguments kept, links unwrapped, markup dropped."""
    t = re.sub(r"<!--.*?-->", "", wikitext, flags=re.S)
    t = re.sub(r"<ref[^>]*>.*?</ref>|<ref[^>]*/>", "", t, flags=re.S)
    t = re.sub(r"\[\[(?:[^|\]]*\|)?([^\]]*)\]\]", r"\1", t)
    t = re.sub(r"\{\{(?:il|Il|ql|Ql|c|C)\|([^}|]*)(?:\|[^}]*)?\}\}", r"\1", t)
    t = re.sub(r"'''?", "", t)
    t = re.sub(r"<[^>]+>", "", t)
    return "\n".join(line.rstrip() for line in t.splitlines() if line.strip())


def html_text(html):
    t = re.sub(r"<script.*?</script>|<style.*?</style>", "", html, flags=re.S)
    t = re.sub(r"<(?:br|/p|/div|/li|/tr|/h\d)[^>]*>", "\n", t)
    t = re.sub(r"<[^>]+>", " ", t)
    t = re.sub(r"&amp;", "&", t)
    t = re.sub(r"&#39;|&apos;", "'", t)
    t = re.sub(r"&quot;", '"', t)
    t = re.sub(r"[ \t]+", " ", t)
    return "\n".join(line.strip() for line in t.splitlines() if line.strip())


def main():
    index = wiki("Quest") or ""
    pages = quest_pages(index)
    digest = []
    for page in EXTRA_WIKI:
        text = wiki(page)
        digest.append((f"wiki:{page}", plain(text) if text else "(missing)"))
    for sec, page in pages:
        text = wiki(page)
        digest.append((f"wiki:{page} [{sec}]", plain(text) if text else "(missing)"))
    for page in POE2DB_PAGES:
        html = fetch(POE2DB + page, os.path.join(WEB, "poe2db", safe(page) + ".html"))
        digest.append((f"poe2db:{page}", html_text(html) if html else "(missing)"))
    out = os.path.join(WEB, "quests-digest.txt")
    os.makedirs(WEB, exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        for name, text in digest:
            f.write(f"===== {name}\n{text}\n\n")
    print(f"{len(pages)} quest pages, {len(EXTRA_WIKI)} wiki and {len(POE2DB_PAGES)} poe2db pages; digest {out}")


if __name__ == "__main__":
    main()
