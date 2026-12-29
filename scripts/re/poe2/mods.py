"""Writes data/poe2/mods.json: the PoE2 item modifiers (PORTING-POE2.md, waves 39, 42 and 69).

    python scripts/re/poe2/mods.py

The Mods.datc64 rows an item can get, each tagged with its source:
- "regular": the prefixes and suffixes (GenerationType 1 / 2) of the equipment (Domain 1), flask and charm (2), waystone
  (6), relic (8), jewel (11) and tablet (36) domains that can spawn (a positive spawn weight) and are not essence-only: what drops, orbs and the regular
  crafting roll. BaseItemTypes.ModDomain says which domain an item draws from;
- "desecrated": Domain 28's prefixes and suffixes that can spawn on items (the Abyss "of Amanamu" / "Kurgal's" ...
  mods a desecrated item reveals; the "Map..." rows, tag "map", are the waystones');
- "corrupted": the Vaal Orb's corrupted implicits (GenerationType 5, Domains 1 and 11);
- "corruption_upgrade": GenerationType 3 rows of Domain 1 with spawn weights (the CorruptionUpgrade... implicits);
- "essence": rows that never spawn (weight 0 or essence-only) but that an essence grants (EssenceMods.datc64: its Mod,
  and since 2026-12-05 its OutcomeMods too: Perfect Essence of the Infinite's EssencePercentStrength1 ...);
- "conqueror": Domain 30's suffixes (Conquerors..., "of Blood"): what a Bloodmark becomes at the league's Reforging Bench
  (ConquerorsCurrencyTypes' tag names each Bloodvial's), in no other random pool; the client's own weights (0 / 1);
- "reforged": Domain 29's placeholders (ReforgedPrefix1-7, ReforgedSuffix1-7): a Forgemark on an item until it is reforged
  (stats: reforged_currency_hash, its display twin, reforged_from_mod_database_hash);
- "unique": Echo's inherent skill, available for lookup but excluded from every random crafting pool.
- "coin": Domain 40's prefixes and suffixes, Prospero's Coins' own (the Assassin's);
- "veiled": the unrevealed desecrated placeholders VeiledPrefix / VeiledSuffix (Domain 27, GenerationType 1 / 2): what
  a desecration currency (the Abyss bones, AbyssBenchTicketTypes) puts on an item until the Well of Souls reveals it;
- "liquid": rows a distilled emotion grants (LiquidEmotionOutcomes) that no other pool holds (the Concentrated Liquid
  Isolation's maximum chaos resistance, the Potent emotions' crafted jewel rows);
- "converted": rows that no other pool holds and that a Breath, Passion, Ire or Betrayal of Aldur makes of another element's
  (Expedition2ElementalModConversions).

    python scripts/re/poe2/mods.py --out DIR     writes DIR/mods.json and DIR/words.json instead

Per mod:
- id, hash: the row's Id and HASH16 (the item data names the mod by it, mod reader 0x1426b69e0);
- name: the affix text ("Apprentice's", "of the Brute"); kind: "prefix", "suffix", "corrupted" or "implicit";
- source, domain (Mods.Domain), level (the item level it needs), type (ModType row), families (ModFamily Ids: an item
  has at most one mod of a family);
- stats: per stat, Stat1..Stat8 up to the first empty one (the client counts the values the same way, 0x1426b6fb0):
  [Stats Id, minimum, maximum];
- wraps: {id, hash, stats} of the row "HandWraps<Id>", what the mod is on gloves worn as Fists of Stone (Poe2HandWraps.cs). No
  table names the pairs; the rows' names do, and the unique gloves' pages on poe2db show the same pairs.
- spawnWeights: [Tags Id, weight] in the row's order; the first tag the item has decides (0 = never), as in PoE1.
  A third element "guess" marks a weight poe2db does not know (see below);
- modTags: Mods.ImplicitTags, the mod's own tags ("attribute", "life", "attack", "unveiled_mod" ...: what an omen or a
  "modifier of a type" filters on); addsTags: Mods.Tags, the tags the mod gives the item it is on (the wands' fire spell
  damage prefix adds no_cold_spell_mods ... so that a wand gets one element of spell damage);
- essences: [BaseItemTypes Id of the essence, [ItemClasses Ids it applies to]] when an essence grants this row
  (EssenceMods: Essence, TargetItemCategory (EssenceTargetItemCategories.ItemClasses), Mod, or one of OutcomeMods);
- gold: its GoldModPrices row [Value, BasePricePercent] (the vendor price, Poe2Shops.ItemValue).

The weights. The client's SpawnWeight_Values are all 0 or 1 on build 26744644 (GGG keeps the real ones on the server).
poe2db.tw shows them per item class: scripts/re/poe2/poe2db_mods.py saves them in scripts/re/poe2/poe2db-mods.json
(committed, community data). A page's weight belongs to the first of the mod's spawn tags that the page's base has,
so it lands on that (mod, tag). Where poe2db shows 0 or 1 (its "not known": the flasks, charms, corrupted and
desecrated tables) or no page has the pair, the weight is a guess: the median of the mod's known weights on other tags,
else of its families' known weights, else 1000 for a regular mod (the most common known weight) and 1 for the others
(equal chances inside a pool that is unknown as a whole).

Where one class's page shows another weight than the others for the same (mod, tag), the shared tag cannot hold both: the
class's own tag (CLASS_TAGS) goes in front of it with the page's number. Only the daggers do (melee skill levels: 375, 250,
125, 50 against the one hand maces' 750, 500, 250, 100). Any other disagreement stops the run.

It also writes data/poe2/mod-experiments.json from scripts/re/poe2/mod-experiments.json: other numbers for guessed weights,
none of them measured, that the server takes only with its switch (Poe2ModExperiments). mods.json never holds them.

dat.py reads Mods with its StatNValue columns as min/max pairs (see dat.OVERRIDES).

It also writes data/poe2/words.json, the rare item names (wave 42): the Words.datc64 rows of word lists 1 (the name's
first word) and 2 (its second), each {hash: HASH32 (the magic properties' bit 8 sends it, reader 0x1423d3830), text,
list, spawnWeights: [Tags Id, weight]}, drawn by the item's tags as the mods are.
"""
import collections
import json
import os
import statistics
import sys

import dat

OUT_DIR = sys.argv[sys.argv.index("--out") + 1] if "--out" in sys.argv else os.path.join(dat.REPO, "data", "poe2")
OUT = os.path.join(OUT_DIR, "mods.json")
WORDS_OUT = os.path.join(OUT_DIR, "words.json")
VEILED = ("VeiledPrefix", "VeiledSuffix")
LIQUID_COLUMNS = [k + s for k in ("Ruby", "Emerald", "Sapphire", "Diamond") for s in ("Prefix", "Suffix")]
POE2DB = os.path.join(os.path.dirname(os.path.abspath(__file__)), "poe2db-mods.json")
RARE_WORD_LISTS = (1, 2)
# The enchantments Instilling gives (crafting.py "instilling"): in the table so a saved one is known, never rolled.
INSTILLED = ("GrantedPassive", "GrantedPassive2", "GrantedPassive3", "GrantedPassive4")
KINDS = {1: "prefix", 2: "suffix", 3: "corrupted", 5: "corrupted"}
REGULAR_DOMAINS = (1, 2, 6, 8, 11, 36)  # equipment, flasks and charms, waystones, relics, jewels, tablets (BaseItemTypes.ModDomain)
DESECRATED_DOMAIN = 28
CORRUPTED_DOMAINS = (1, 11)
CONQUEROR_DOMAIN = 30
REFORGED_DOMAIN = 29
COIN_DOMAIN = 40
# poe2db's sections by our source.
SECTIONS = {"regular": ("normal",), "corrupted": ("corrupted",), "desecrated": ("desecrated",),
            "corruption_upgrade": ("corruption_upgrade",)}
DEFAULT_WEIGHT = {"regular": 1000}
EXPERIMENTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mod-experiments.json")
EXPERIMENTS_OUT = os.path.join(OUT_DIR, "mod-experiments.json")
CLASS_TAGS = {"Daggers": "dagger"}  # poe2db page: the tag every base of the class has
# Pages whose weights stand for themselves only and do not enter the medians behind the guesses. Most of the Daggers page
# became known on 2026-12-26; in the medians it would move unmeasured weights of about twenty classes, some by 500 times.
NOT_IN_MEDIANS = {"Daggers"}


def check_experiments(experiments, out):
    """Stops when an experiment is not about a guess of these mods: a number that was measured since must win. A tag the game
    has put right itself (1.0.1: Puppet Master's scepter is sceptre) needs no experiment any more and is left out."""
    rows = {(m["id"], w[0]): w for m in out for w in m["spawnWeights"]}
    for e in experiments["weights"]:
        if rows.get((e["id"], e["tag"])) != [e["tag"], e["before"], "guess"]:
            raise ValueError(f"mod-experiments.json is out of date: {e} against {rows.get((e['id'], e['tag']))}")
    done = [e for e in experiments["tags"] if (e["id"], e["tag"]) not in rows and (e["id"], e["becomes"]) in rows]
    for e in done:
        print(f"{e['id']}: the game has {e['becomes']} itself, its experiment is left out", file=sys.stderr)
    experiments["tags"] = [e for e in experiments["tags"] if e not in done]
    for e in experiments["tags"]:
        if len(rows.get((e["id"], e["tag"]), [])) != 3 or (e["id"], e["becomes"]) in rows:
            raise ValueError(f"mod-experiments.json is out of date: {e}")


def agreed(by_page):
    """The weight of a (mod, tag) from {page: weight}, and {class tag: weight} for the classes that have their own."""
    shared = {w for p, w in by_page.items() if p not in CLASS_TAGS} or set(by_page.values())
    if len(shared) > 1:
        raise ValueError(f"poe2db's pages disagree: {by_page}")
    weight = shared.pop()
    return weight, {CLASS_TAGS[p]: w for p, w in by_page.items() if w != weight}


def source_of(m, spawns):
    d, g = m["Domain"], m["GenerationType"]
    if d == 1 and g == 3 and m["Id"] == "UniqueGrantsReflection1":
        return "unique"
    if d == CONQUEROR_DOMAIN and g in (1, 2):
        return "conqueror"
    if d == REFORGED_DOMAIN and g in (1, 2):
        return "reforged"
    if spawns and d == COIN_DOMAIN and g in (1, 2):
        return "coin"
    if spawns and g in (1, 2) and d in REGULAR_DOMAINS and not m["IsUnscalable"]:
        return "regular"
    if spawns and g in (1, 2) and d == DESECRATED_DOMAIN:
        return "desecrated"
    if spawns and g == 5 and d in CORRUPTED_DOMAINS:
        return "corrupted"
    if spawns and g == 3 and d == 1:
        return "corruption_upgrade"
    return None


def load_poe2db():
    return json.load(open(POE2DB, encoding="utf-8")) if os.path.exists(POE2DB) else []


def main():
    tags = [r["Id"] for r in dat.table("Tags")]
    stats = [r["Id"] for r in dat.table("Stats")]
    families = [r["Id"] for r in dat.table("ModFamily")]
    # GoldModPrices (vendor price, Poe2Shops.ItemValue): [Value, BasePricePercent] by Mods row.
    gold = {r["Mod"]: [r["Value"], r["BasePricePercent"]] for r in dat.table("GoldModPrices")}
    rows = dat.table("Mods")
    by_id = {m["Id"]: m for m in rows}
    pages = load_poe2db()

    def spawn_list(m):
        return [(tags[t], w) for t, w in zip(m["SpawnWeight_Tags"], m["SpawnWeight_Values"])]

    def rolls(m):
        rolled = []
        for i in range(1, 9):
            key = m[f"Stat{i}"]
            if key is None:
                break
            lo, hi = m[f"Stat{i}Value"]
            rolled.append([stats[key], min(lo, hi), max(lo, hi)])
        return rolled

    def matched(m, page_tags):
        for t, w in spawn_list(m):
            if t in page_tags:
                return t, w
        return None, 0

    # poe2db's weights by (mod, tag), and the essences by mod.
    known = collections.defaultdict(dict)
    essences = collections.defaultdict(set)
    for p in pages:
        page_tags = set(p.get("tags") or []) | {"default"}
        for source, sections in SECTIONS.items():
            for s in sections:
                for entry in p["mods"].get(s, []):
                    m = by_id.get(entry[0])
                    tag, w = matched(m, page_tags) if m else (None, 0)
                    if tag and w > 0 and entry[2] > 1:
                        known[(m["Id"], tag)][p["page"]] = entry[2]
    # EssenceMods.datc64: per essence and item category (EssenceTargetItemCategories, a list of ItemClasses) the Mods row.
    bases = dat.table("BaseItemTypes")
    classes = [c["Id"] for c in dat.table("ItemClasses")]
    categories = dat.table("EssenceTargetItemCategories")
    essence_rows = dat.table("Essences")
    for e in dat.table("EssenceMods"):
        if e["Essence"] is None or e["TargetItemCategory"] is None:
            continue
        essence = bases[essence_rows[e["Essence"]]["BaseItemType"]]["Id"]
        cat = categories[e["TargetItemCategory"]]
        for granted in ([e["Mod"]] if e["Mod"] is not None else []) + list(e["OutcomeMods"] or []):
            essences[rows[granted]["Id"]].add((essence, tuple(classes[c] for c in cat["ItemClasses"])))
    liquid = {rows[r[c]]["Id"] for r in dat.table("LiquidEmotionOutcomes") for c in LIQUID_COLUMNS if r[c] is not None}
    converted = {rows[r[c]]["Id"] for r in dat.table("Expedition2ElementalModConversions") for c in ("FireMod", "ColdMod", "LightningMod", "ChaosMod") if r[c] is not None}
    weights_of = {k: agreed(by_page) for k, by_page in known.items()}
    weight_of = {k: w for k, (w, _) in weights_of.items()}
    by_mod = collections.defaultdict(list)
    for (i, t), w in weight_of.items():
        if not NOT_IN_MEDIANS.issuperset(known[(i, t)]):
            by_mod[i].append(w)
    by_family = collections.defaultdict(list)
    for i, ws in by_mod.items():
        for f in by_id[i]["Families"]:
            by_family[f].extend(ws)

    out, guessed, exact = [], 0, 0
    for m in rows:
        spawns = any(w > 0 for _, w in spawn_list(m))
        source = source_of(m, spawns)
        if source is None:
            if m["Id"] in essences and m["GenerationType"] in (1, 2):
                source = "essence"
            elif m["Id"] in VEILED:
                source = "veiled"
            elif m["Id"] in INSTILLED:
                source = "instilled"
            elif m["Id"] in liquid and m["GenerationType"] in (1, 2):
                source = "liquid"
            elif m["Id"] in converted and m["GenerationType"] in (1, 2):
                source = "converted"
            else:
                continue
        weights = []
        for t, w in spawn_list(m):
            if source == "conqueror":
                weights.append([t, w])
            elif w <= 0 or source in ("essence", "veiled", "liquid", "instilled", "converted"):
                weights.append([t, w if source != "essence" and w <= 0 else 0])
            elif source == "coin":  # all alike in the table; no page shows others
                weights.append([t, w])
            elif (m["Id"], t) in weight_of:
                weight, own = weights_of[(m["Id"], t)]
                weights.extend([[c, w] for c, w in own.items()] + [[t, weight]])
                exact += 1 + len(own)
            else:
                pool = by_mod.get(m["Id"]) or [x for f in m["Families"] for x in by_family.get(f, [])]
                guess = statistics.median_low(pool) if pool else DEFAULT_WEIGHT.get(source, 1)
                weights.append([t, guess, "guess"])
                guessed += 1
        rolled = rolls(m)
        kind = "implicit" if source == "unique" else "enchant" if source == "instilled" else KINDS[m["GenerationType"]]
        row = {"id": m["Id"], "hash": m["HASH16"], "name": m["Name"], "kind": kind,
               "source": source, "domain": m["Domain"], "level": m["Level"], "type": m["ModType"],
               "families": [families[f] for f in m["Families"]], "stats": rolled, "spawnWeights": weights,
               "modTags": [tags[t] for t in m["ImplicitTags"]], "addsTags": [tags[t] for t in m["Tags"]]}
        if m["Id"] in essences:
            row["essences"] = sorted([[e, list(c)] for e, c in essences[m["Id"]]])
        if m["_row"] in gold:
            row["gold"] = gold[m["_row"]]
        if hands := by_id.get("HandWraps" + m["Id"]):
            row["wraps"] = {"id": hands["Id"], "hash": hands["HASH16"], "stats": rolls(hands)}
        out.append(row)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(r, separators=(",", ":"), ensure_ascii=False) for r in out) + "\n]\n")
    counts = collections.Counter(r["source"] for r in out)
    print(f"{len(out)} mods ({dict(counts)}; weights: {exact} from poe2db, {guessed} guessed) -> {OUT}", file=sys.stderr)
    with open(EXPERIMENTS, encoding="utf-8") as f:
        experiments = json.load(f)
    check_experiments(experiments, out)
    with open(EXPERIMENTS_OUT, "w", encoding="utf-8") as f:
        json.dump(experiments, f, separators=(",", ":"), ensure_ascii=False)
    print(f"{len(experiments['weights'])} + {len(experiments['tags'])} experiments, off by default -> {EXPERIMENTS_OUT}", file=sys.stderr)
    words = [{"hash": w["HASH32"], "text": w["Text"], "list": w["Wordlist"],
              "spawnWeights": [[tags[t], v] for t, v in zip(w["SpawnWeight_Tags"], w["SpawnWeight_Values"])]}
             for w in dat.table("Words") if w["Wordlist"] in RARE_WORD_LISTS]
    with open(WORDS_OUT, "w", encoding="utf-8") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(r, separators=(",", ":"), ensure_ascii=False) for r in words) + "\n]\n")
    print(f"{len(words)} rare name words -> {WORDS_OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()