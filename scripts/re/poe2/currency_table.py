"""Writes Agents/docs/poe2-currency.md: every currency of the game's own list (CurrencyExchange, 1.0) that is used on an item,
a gem or the character, with its text, target, refusals, stack and shard rule from the data, and how far the server has it.

    python scripts/re/poe2/currency_table.py        (POE2_EXE, POE2_BUNDLES)

The marks are written here by hand, per CurrencyItems action (or per item), because only a test or the real client can say
them: "server" names a test that sends the client's message with the extracted data; "client" was seen in the real client;
"web", "ours" and "inferred" are tested too, with a number or rule of that origin; "open" says what is missing. scripts/re/poe2/currency_actions.py prints the client's own refusals.
"""
import collections
import os
import re

import dat

OUT = os.path.join(dat.REPO, "Agents", "docs", "poe2-currency.md")
SKIP = {"Runes", "Soul Cores", "Idols"}   # augments: the crafting team's page (poe2-items-crafting.md)
COMMON = "corrupted, mirrored, sanctified"
ITEM = COMMON + ", unidentified"

M, C, T, S, G, O = ("CurrencyMatrixPoe2Tests", "CurrencyChecksPoe2Tests", "CurrencyTemplePoe2Tests", "CraftingPoe2Tests", "SlottedGemCurrencyPoe2Tests", "CurrencyOmensPoe2Tests")
BENCH = "Varric's bench: team crafting (poe2-items-crafting.md)"

# action: (what it may be used on and what it must do, beyond the text; what it refuses; mark; proof or what is missing)
ACTIONS = {
    "transmute_to_magic": ("normal item; one modifier of at least the orb's minimum level", ITEM + ", not normal, item level below the minimum", "server", M),
    "add_mod_to_magic": ("magic item with a free prefix or suffix", ITEM + ", not magic, full, item level below the minimum", "server", M),
    "upgrade_magic_to_rare": ("magic item (not a flask or charm)", ITEM + ", not magic, item level below the minimum", "server", M),
    "add_mod_to_rare": ("rare item with a free prefix or suffix", ITEM + ", not rare, full, item level below the minimum", "server", M),
    "reroll": ("rare item: one modifier out, one in; a fractured one stays", ITEM + ", not rare, a gem in its skill's sockets, item level below the minimum", "server", M),
    "transmute_to_rare": ("normal or magic item (not a flask or charm): exactly four new modifiers", ITEM + ", rare", "server", M),
    "remove_random_mod": ("magic or rare item with a modifier that is not fractured", ITEM + ", normal, a gem in its skill's sockets", "server", M),
    "reroll_mod_values": ("item with implicit or explicit modifiers: every value rolled again in its range; fractured ones stay", ITEM + ", nothing to roll", "server", M),
    "fracture_random_mod": ("rare item with four or more fracturable modifiers", ITEM + ", worn, fewer than four, one fractured already", "server", M),
    "corrupt_item": ("equipment, jewel, flask, charm, waystone or skill gem: one of its outcomes, then corrupted for good", ITEM + ", worn, a tablet, a support gem, a gem with supports in it", "server", M + ", " + S + ", " + G ),
    "transmute_to_unique": ("normal item of a Chanceableitemclasses class whose base has a unique: the unique or nothing", ITEM + ", worn, not normal, a base without a unique", "ours", "works (" + S + ", " + M + "); that a base without a unique is refused is web, not client (the client looks at the item class only, 0x14214f860); the odds have no source: 50 % is ours"),
    "duplicate": ("item that is not unique: a mirrored copy beside it", COMMON + ", unique, no room", "server", M + ", " + S),
    "hinekoras_lock": ("item with modifiers", "worn, " + ITEM + ", locked already", "server", "HinekorasLockPoe2Tests; the result shown is the one obtained ([rules](poe2-crafting-systems.md#hinekoras-lock))"),
    "strongbox_key": ("strongbox in the world", "a box already opened, or that had its additional opening", "inferred", "StrongboxPoe2Tests; not with Game_POE2_STRONGBOXES=0; that the second opening has the guards and new items is inferred"),
    "add_skill_gem_socket_3": ("skill gem with fewer sockets, in the bag or the skill panel", "corrupted, support gem, as many sockets already", "client", G + "; live 2026-12-25"),
    "add_armour_quality": ("armour below its highest quality; quality by the item's level: +5 to 30, +4 to 35, +3 to 43, +2 to 60, +1 above", COMMON + ", another class, highest quality", "web", "works (" + M + ", " + C + "); that the item level decides is web, only 5 at 30, 2 at 60 and 1 above 80 rest on published numbers, the steps between are ours (Poe2Crafting.Numbers.cs)"),
    "add_flask_quality": ("flask or charm below its highest quality", COMMON + ", another class, highest quality", "web", "as the scrap"),
    "add_weapon_quality": ("martial weapon below its highest quality", COMMON + ", another class, highest quality", "web", "as the scrap"),
    "add_magic_item_quality": ("wand, staff or sceptre below its highest quality", COMMON + ", another class, highest quality", "web", "as the scrap"),
    "add_gem_quality": ("skill gem: +5 %, at most 20 %", "corrupted, support gem, highest quality", "web", G + ", " + M + "; the +5 % is web:poe2wiki.net/wiki/Gemcutter's_Prism; seen in the real client 2026-12-25"),
    "add_equipment_socket": ("weapon or armour with fewer augment sockets than its base may have", COMMON + ", another class, full", "server", M),
    "identify": ("unidentified item", "identified", "server", M),
    "use_essence": ("magic (Lesser to Greater) or rare (Perfect, special, alloys) item of the class its text names", ITEM + ", worn, wrong rarity, another class, a crafted modifier already, no room for the modifier", "server", M),
    "use_liquid_emotion": ("rare basic (Ancient ones: Time-Lost) jewel", ITEM + ", in the passive tree, not rare, the other jewels, a crafted modifier already", "server", M),
    "add_alternate_quality": ("item of its classes: quality that raises the modifiers with its tag, in place of another kind", COMMON + ", another class, highest quality", "web", "works (" + M + ", " + C + "); how much one use gives: as the scrap"),
    "abyssal_bench_ticket": ("rare item of its classes: an unrevealed modifier, in place of a random one on a full item", ITEM + ", worn, not rare, another class, item level above its maximum, desecrated already", "server", M + "; the reveal: team crafting"),
    "toggle_item": ("active after a click; spent by the next use its text names, and by nothing else", "", "server", M),
    "incursion_corrupt_equipment": ("item corrupted once: a second enchantment of another group, or gone (50 %)", "worn, mirrored, not corrupted, twice corrupted, flasks", "web", T + "; web:poe2wiki.net/wiki/Architect's_Orb"),
    "incursion_corrupt_skill_gem": ("skill gem corrupted once, in the bag: another outcome, or gone (50 %)", "in the skill panel, supports in it, not corrupted, twice corrupted", "web", M + "; 50 % is web:maxroll.gg/poe2/resources/corruption-outcomes, that the other outcomes are as likely is inferred"),
    "incursion_modify_soul_core": ("soul core: one more of it, another of its level, an Ancient one, or one less", "runes, idols, talismans; a core in an item", "ours", "works (" + T + ", " + M + "); the outcomes are web:poe2wiki.net/wiki/Core_Destabiliser, a quarter each is ours, and that it is refused when any outcome would find no room"),
    "incursion_corrupt_tablet": ("tablet that is not unique, corrupted by it: a modifier past its limit, 1 to 10 more uses, another tablet with new modifiers, or gone", ITEM + ", unique, another class", "ours", "works (" + T + ", " + M + "); the outcomes are web:maxroll.gg/poe2/resources/corruption-outcomes, a quarter each is ours; the server has no tablets on the atlas"),
    "incursion_mutate_unique": ("unique item of a class that can be corrupted: a corrupted unique of the same class", ITEM + ", worn, not unique, a Vaal Unique", "ours", "works for the uniques that are not Vaal (" + T + ", " + M + "); a Vaal Unique (the client's own list) is refused: which UniqueMutatedVaal modifiers it may get is not in the client; that it is refused when any unique of the class would find no room (as an Orb of Chance with the Omen of the Ancients) is ours"),
    "incursion_mutate_corruption_enchant": ("rare corrupted item of its classes with an enchantment not upgraded yet: its upgraded row, and a random modifier out", "worn, mirrored, unidentified, not corrupted, not rare, another class, upgraded already", "server", T),
    "incursion_quality": ("item of its class at its highest quality or up to 9 above: +1 or +2, or corrupted", ITEM + ", another class, below the highest quality, ten above it", "ours", "works (" + T + "); the odds have no source: half and half is ours"),
    "incursion_extract_all_socketables_currency": ("equipment with augments that are not socket-bound: gone, the augments in the bag", "worn, mirrored, nothing to give back, jewels only, no room", "server", T),
    "apply_incubator": ("rare corrupted ring or amulet: counts the kills while worn; then a random modifier falls a tier and the others roll up to 10 % above their maximum", "mirrored, sanctified, unidentified, not corrupted, not rare, another class", "ours", "CurrencySiphonerPoe2Tests, " + M + "; kills, monster level and rule are the client's; ours: the level is the item's, fractured modifiers stay, without a lower tier nothing falls; inferred: only a worn item counts"),
    "set_kalguuran_skill_gem_level": ("Kalguuran skill gem (tag runeforged: 27 skill gems) below the level, in the bag or the skill panel", "mirrored, support gem, another gem, its level or above", "server", M + ", " + G),
    "set_skill_gem_level_20": ("item with a skill from a modifier, below level 20", "mirrored, sanctified, every skill at level 20", "server", "on, Game_POE2_PERFECT_FLUX=0 turns it off (ModSkillsPoe2Tests); seen in the real client on 2026-12-27 with The Thaumic Draw; the skill of a weapon base is not inside the item yet"),
    "convert_elemental_resists": ("rare item: a random resistance of the other elements becomes the same tier of its own", ITEM + ", worn, not rare, nothing to turn, its element there already", "server", M),
    "reroll_expedition2_remnant": ("remnant in the world", "", "open", "use on an object (C→S 0x92) is not handled"),
    "add_simulacrum": ("map on the atlas", "", "open", "atlas"),
    "add_wildwood": ("map on the atlas", "", "open", "atlas"),
    "conquerors_reforge": ("item at the bench: holds one modifier, which the bench makes fractured", "a modifier already marked, another class, an item outside its levels", "server", M + ", ReforgingPoe2Tests; the Bloodvial of Komaki has no modifier in the data for claws, axes, flails, rods and sceptres, which it names; " + BENCH),
    "apply_blood_moon_to_castle": ("castle on the atlas", "", "open", "atlas"),
}
MARKS = ("server", "client", "web", "ours", "inferred", "open")
PREFIXES = ["add_skill_gem_socket", "abyssal_bench_ticket", "incursion_mutate_corruption_enchant", "convert_elemental_resists", "conquerors_reforge", "use_liquid_emotion"]

# Single items that differ from their action.
ITEMS = {
    "CurrencyCorruptedEssenceDelirium": ("inferred", "ReforgingPoe2Tests; which notables a body armour may get is inferred"),
    "AbyssalBenchTicketBreach": ("ours", "works as the other bones (" + M + "); the chance for otherworldly modifiers has no source"),
    "AbyssalBenchTicketWaystone": ("server", "CurrencyMatrixPoe2Tests"),
    "OmenOnLowLifeRecoverCharges": ("server", O), "OmenOnLowLifeFullyHeal": ("server", O), "OmenOnDeathPreventExpLoss": ("server", O),
    "OmenOnExaltConsumeQuality": ("web", C + "; web:poe2wiki.net/wiki/Omen_of_Catalysing_Exaltation"),
    "OmenShrineAdditionalEffect": ("open", "shrines have no second effect yet"), "OmenTormentedMonsterReleased": ("open", "possessed monsters are not in the server"),
    "OmenRogueExileSummonsPartyMember": ("open", "Rogue Exiles are not in the server"), "OmenStrongboxOpenableAgain": ("inferred", "StrongboxPoe2Tests; not with Game_POE2_STRONGBOXES=0; as the Cryptic Key"),
    "OmenGambleNoGoldCost": ("server", "ShopPoe2Tests"), "OmenSellVendorRandomise": ("open", "the client has only the text; the web disagrees on the range (0.1x to 10x or 13x) and gives no distribution"),
    "OmenOnAbyssRerollOptions": ("server", "ReforgingPoe2Tests; spent at the Well of Souls: team crafting"),
}
for name in ("Special", "Medved", "Vorana", "Uhtred", "Olroth"):
    ITEMS["Expedition2Logbook" + name] = ("open", "the logbooks' areas are not in the server")
for name in ("ItemRarity", "PackSize", "MonsterRarity", "MonsterEffectiveness"):
    ITEMS["OmenOnChaosMap" + name] = ("server", "CurrencyMatrixPoe2Tests")


def rule(action):
    if action in ACTIONS:
        return ACTIONS[action]
    if action.startswith("incursion_") and action.endswith("_quality"):
        return ACTIONS["incursion_quality"]
    for p in PREFIXES:
        if action.startswith(p):
            return ACTIONS.get(p) or ACTIONS["add_skill_gem_socket_3" if p == "add_skill_gem_socket" else p]
    raise SystemExit("no rule for the action " + action)


def plain(text):
    text = re.sub(r"\[([^\]|]*)\|([^\]]*)\]", r"\2", text or "")
    return re.sub(r"\s+", " ", text.replace("[", "").replace("]", "")).strip().replace("|", "/")


def main():
    base, cat = dat.table("BaseItemTypes"), dat.table("CurrencyExchangeCategories")
    cur = {r["BaseItemType"]: r for r in dat.table("CurrencyItems")}
    makes = {r["FullStack_BaseItemType"]: i for i, r in cur.items() if r["FullStack_BaseItemType"] is not None}
    groups, other = collections.OrderedDict(), collections.OrderedDict()
    for r in dat.table("CurrencyExchange"):
        i, name = r["Item"], cat[r["Category"]]["Name"]
        if name in SKIP:
            continue
        c = cur.get(i)
        uncut = name == "Uncut Gems"
        if not uncut and (c is None or not c["Action"]) and not (c is not None and c["FullStack_BaseItemType"] is not None):
            other.setdefault(name, []).append(base[i]["Name"])
            continue
        short = base[i]["Id"].split("/")[-1]
        if uncut:
            row = ("a free skill slot, or a gem of its kind with a lower level", "a gem of another kind, a level that is not higher, a gem above its tier", "server", "CurrencyMatrixPoe2Tests, InstanceGemsPoe2Tests")
        elif not c["Action"]:
            row = ("a full stack becomes one " + base[c["FullStack_BaseItemType"]]["Name"], "", "server", C)
        else:
            row = rule(c["Action"])
        mark, proof = ITEMS.get(short, row[2:4])
        stack = str(c["StackSize"]) if c else "1"
        if i in makes and mark:
            stack += ", from " + str(cur[makes[i]]["StackSize"]) + " " + base[makes[i]]["Name"]
        groups.setdefault(name, []).append((base[i]["Name"], plain(c["Description"]) if c else "", row[0], row[1], stack, mark, proof))
    count = collections.Counter(r[5] for g in groups.values() for r in g)
    total = sum(count.values())
    out = ["# Path of Exile 2 currency (1.0): what each does here", "",
           "Generated by `scripts/re/poe2/currency_table.py` from build 27491293 (CurrencyExchange, CurrencyItems); change the script, not this",
           "file. The rules and their sources are in [poe2-items-crafting.md](poe2-items-crafting.md), the client's refusals come from",
           "`scripts/re/poe2/currency_actions.py`.", "",
           "- **server**: a test sends the client's message and checks the change, one unit spent, the answer, the save and the refusals.",
           "- **client**: the same, and seen in the real client.",
           "- **web**: tested like server, but a number or rule is from a public source; the last column names it, and what in it is ours.",
           "- **ours**: tested like server, but a number or rule that decides the outcome has no source at all.",
           "- **inferred**: the same, with a rule read from the data that nothing confirms.",
           "- **open**: not done; the last column says what is missing.", "",
           "| Mark | Items |", "|---|---|"]
    out += [f"| {k} | {count[k]} |" for k in MARKS] + [f"| all | {total} |", "",
            f"Built with values and rules **from the client: {count['server'] + count['client']}**, **from public sources: {count['web']}**, **ours: {count['ours'] + count['inferred']}**. Open: {count['open']}.", ""]
    for name, rows in groups.items():
        out += [f"## {name} ({len(rows)})", "", "| Item | Text | On what, and what it does | Refuses | Stack | Mark | Proof, or what is missing |", "|---|---|---|---|---|---|---|"]
        out += ["| " + " | ".join(r) + " |" for r in rows] + [""]
    out += ["## Listed by the game but not used on an item, a gem or the character", ""]
    out += [f"- {k}: {', '.join(v)}" for k, v in other.items()] + [""]
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out))
    print(f"{total} currencies: {dict(count)} -> {OUT}")


if __name__ == "__main__":
    main()
