"""Fetches the poe2wiki.net pages on items, modifiers and crafting into data/web/poe2wiki/ and prints what each says
about its rule (Agents/docs/poe2-items-crafting.md).

    python scripts/re/poe2/web/poe2wiki_crafting.py             fetch (cached) and print the summaries
    python scripts/re/poe2/web/poe2wiki_crafting.py --offline   the cache only
    python scripts/re/poe2/web/poe2wiki_crafting.py --dump PAGE print one page's wikitext

The wikitext comes through the MediaWiki API (webcache.wiki). The summary is each page's infobox `description`,
`stat_text`, `help_text` and the lines of its body that hold a number or a rule word, so the reader can find the
rules and check them against the client's data; nothing here is taken as authority.
"""
import re
import sys

import webcache

CURRENCY = [
    "Orb of Transmutation", "Greater Orb of Transmutation", "Perfect Orb of Transmutation",
    "Orb of Augmentation", "Greater Orb of Augmentation", "Perfect Orb of Augmentation",
    "Regal Orb", "Greater Regal Orb", "Perfect Regal Orb", "Exalted Orb", "Greater Exalted Orb", "Perfect Exalted Orb",
    "Chaos Orb", "Greater Chaos Orb", "Perfect Chaos Orb", "Orb of Alchemy", "Orb of Annulment", "Divine Orb",
    "Vaal Orb", "Orb of Chance", "Fracturing Orb", "Mirror of Kalandra", "Hinekora's Lock", "Artificer's Orb",
    "Blacksmith's Whetstone", "Armourer's Scrap", "Arcanist's Etcher", "Glassblower's Bauble", "Gemcutter's Prism",
    "Lesser Jeweller's Orb", "Greater Jeweller's Orb", "Perfect Jeweller's Orb", "Scroll of Wisdom",
    "Orb of Scouring", "Orb of Alteration", "Blessed Orb", "Sacred Orb",
    "Gnawed Jawbone", "Preserved Jawbone", "Ancient Jawbone", "Gnawed Rib", "Preserved Rib", "Ancient Rib",
    "Gnawed Collarbone", "Preserved Collarbone", "Ancient Collarbone", "Preserved Cranium", "Preserved Vertebrae",
    "Blazing Flux", "Chilling Flux", "Crackling Flux", "Void Flux",
    "Flesh Catalyst", "Architect's Orb", "Orb of Extraction", "Vaal Cultivation Orb", "Core Destabiliser",
    "Vaal Armourer's Infuser", "Yaomac's Orb of Sacrifice",
    "Omen of Light", "Omen of Sanctification", "Omen of Catalysing Exaltation", "Omen of the Ancients",
    "Omen of Putrefaction", "Omen of the Sovereign", "Omen of Sinistral Necromancy", "Omen of Abyssal Echoes",
    "Omen of Corruption", "Omen of Whittling", "Omen of Homogenising Exaltation",
    "Lesser Essence of the Body", "Perfect Essence of the Body", "Essence of Hysteria",
    "Runic Alloy", "Diluted Liquid Ire",
]
MECHANICS = [
    "Crafting", "Currency", "Quality", "Rarity", "Item level", "Modifier", "Affix", "Desecrated modifier",
    "Desecration", "Well of Souls", "Corrupted", "Corruption", "Salvage Bench", "Reforging Bench", "Recombinator",
    "Essence", "Omen", "Rune", "Soul Core", "Augment", "Augment socket", "Catalyst", "Fractured modifier",
    "Sanctified", "Unique item", "Item rarity", "Item quantity", "Drop rate", "Gold", "Shard", "Currency shard",
    "Distilled Emotion", "Talisman", "Idol", "Abyss", "Incursion", "Vaal Temple", "Hinekora's Lock",
]

RULE = re.compile(r"\d|chance|always|never|only|cannot|can't|maximum|minimum|weight|tier|outcome|destroy", re.I)


def fields(text, names=("description", "stat_text", "help_text", "drop_level", "drop_text", "acquisition")):
    out = {}
    for n in names:
        m = re.search(r"^\|\s*" + n + r"\s*=\s*(.*)$", text, re.M)
        if m and m.group(1).strip():
            out[n] = m.group(1).strip()
    return out


def summary(title, text):
    print(f"== {title}")
    if text is None:
        print("   (no page)")
        return
    for k, v in fields(text).items():
        print(f"   {k}: {v}")
    body = text.split("}}", 1)[-1] if text.lstrip().startswith("{{Item") else text
    for line in body.splitlines():
        line = line.strip()
        if line and not line.startswith(("{{", "|", "[[Category", "<")) and RULE.search(line) and len(line) < 600:
            print("   - " + line)


def main():
    if "--dump" in sys.argv:
        print(webcache.wiki(sys.argv[sys.argv.index("--dump") + 1]))
        return
    for t in CURRENCY + MECHANICS:
        summary(t, webcache.wiki(t))


if __name__ == "__main__":
    main()
