"""Writes data/poe2/crafting.json: what the PoE2 crafting items need beyond the mods (PORTING-POE2.md, wave 72).

    python scripts/re/poe2/crafting.py

- tiered: TieredCurrency, the Greater / Perfect orbs' minimum modifier level by BaseItemTypes Id
  (Greater Orb of Transmutation 44, Perfect 70; Greater Exalted Orb 35, Perfect 50 ...);
- essences: per Essences row its BaseItemTypes Id, whether it is Perfect, whether its CurrencyItems text "Removes a
  random modifier" (the Perfect and Corrupted essences, the alloys: they work on a rare item) or upgrades a magic item,
  and its EssenceMods: the target ItemClasses Ids (EssenceTargetItemCategories), the guaranteed Mods Id (or the
  OutcomeMods the base picks from, Essence of Enhancement's armour / evasion / energy shield) and the row's text (a
  special effect: "Allocates a random Notable Passive Skill" ...);
- soulCores: per SoulCores row (runes, soul cores, idols ...) its BaseItemTypes Id, SoulCoreTypes Id, required level,
  whether it may go into a unique item / jewellery / a corrupted or sanctified item, whether it is socket-bound, and per SoulCoreStats row the category's target ItemClasses Ids (an
  empty list: the category's Id names it, "Martial Weapon", "Armour", "All"), its unnamed _3 as "group" (0 the martial
  weapon categories, 5 Armour, 8 the rest) and its stats;
- essences' mods also carry "weights": EssenceMods.OutcomeModWeights, the outcome mods' weights when the row has them
  (Essence of the Abyss 50 / 50, Perfect Essence of the Infinite 50 / 50 / 50; empty: the base decides);
- essences and liquidEmotions carry "fractures": the CurrencyItems text says "Fractured" (Essence of the Breach) or the action
  is use_liquid_emotion_then_fracture (Potent Liquid Contempt);
- siphoner: the Vaal Siphoner (its Incubators row, IncubatorBaseRequiredKillsPerLevel, GameConstants EndgameStartLevel);
- chanceable: Chanceableitemclasses, the ItemClasses Ids an Orb of Chance may be used on (34 rows: equipment, flasks,
  charms, traps, tablets);
- abyssBones: AbyssBenchTicketTypes, the desecration currencies (Gnawed / Preserved / Ancient Jawbone, Rib, Collarbone,
  Cranium, Vertebrae): BaseItemTypes Id, the ItemClasses Ids they desecrate, MaximumItemLevel (0: none; the Gnawed bones
  64), MinimumModLevel (the Ancient bones 40) and the unnamed columns _3, _6 and _7 as they are (_7 is set on the
  Preserved / Ancient Jawbones and Collarbones only, the weapons and jewellery the lich omens name; _3 and _6 not known);
  tag: its Tags Id (only the Breach's row has one, breach_desecration; whether that pool replaces or joins the usual one is
  not known, so the server does not use it);
- liquidEmotions: LiquidEmotionOutcomes, per distilled emotion its BaseItemTypes Id, whether it is for radius
  (Time-Lost) jewels, and per jewel kind (Ruby, Emerald, Sapphire, Diamond) its prefix and suffix Mods Ids;
- catalysts: AlternateQualityTypes, per catalyst its BaseItemTypes Id, quality type Id, HASH16, row (what the item data
  sends), ModEffectStat, the tag of the modifiers it raises (ModEffectStats) and ItemClasses Ids;
- qualityTags: per such tag the HASH16 of every implicit and unique modifier (GenerationType 3) that has it (ImplicitTags);
  the affixes' tags are in mods.json;
- shards: CurrencyItems.FullStack_BaseItemType, per shard how many (its StackSize) become which item (Transmutation Shard 10 ->
  Orb of Transmutation).
- threeToOne: ThreeToOneRecipes, the Forgemaster's Bench's recipes of three items of one type: [input BaseItemTypes Id,
  output Id, or null: a random one of the input's kind (which ones and how often is not in the data)];
- forgemarks: ConquerorsCurrencyTypes, the league Reforging Bench's currencies (1.0): BaseItemTypes Id, the ItemClasses Ids
  they mark, maxItemLevel (_2; 0: none), minModLevel (_3, also the lowest item level), hash (_4: the item's
  reforged_currency_hash; the client looks the row up by it, 0x142b64530), tag (_5: a Bloodmark's mods, Mods.ImplicitTags),
  bloodmark and suffixOnly (_6's two bools: one per item, 0x142b64530; only on a suffix, 0x142b64880) and upgrades (_8).
- runeforging: Expedition2VerisiumCrafts, the Verisium Anvil: [base Id, unique name HASH32 (0: none), new base Id, new unique HASH32, _7
  (what happens to the implicits), _5 (league quest flag ids the player needs), [[material Id, count], ...]];
- uncutGold: what an uncut gem costs at the Gem Reshaping window (UncutGemTiers, then GoldBaseTypePrices; 0x14212df10).

    python scripts/re/poe2/crafting.py --out DIR      writes DIR/crafting.json instead (to check before replacing)
"""
import json
import os
import re
import sys

import dat

OUT = os.path.join(sys.argv[sys.argv.index("--out") + 1] if "--out" in sys.argv else os.path.join(dat.REPO, "data", "poe2"),
                   "crafting.json")


def main():
    bases = dat.table("BaseItemTypes")
    mods = dat.table("Mods")
    stats = dat.table("Stats")
    classes = dat.table("ItemClasses")
    tags = dat.table("Tags")
    currency = {r["BaseItemType"]: r for r in dat.table("CurrencyItems")}

    def base(i):
        return bases[i]["Id"] if i is not None else None

    def mod(i):
        return mods[i]["Id"] if i is not None else None

    tiered = {base(r["BaseItemType"]): r["MinimumModLevel"] for r in dat.table("TieredCurrency")}

    essences = dat.table("Essences")
    categories = dat.table("EssenceTargetItemCategories")
    by_essence = {}
    for r in dat.table("EssenceMods"):
        cat = categories[r["TargetItemCategory"]] if r["TargetItemCategory"] is not None else None
        by_essence.setdefault(r["Essence"], []).append({
            "classes": [classes[c]["Id"] for c in cat["ItemClasses"]] if cat else [],
            "mod": mod(r["Mod"]), "outcomes": [mod(m) for m in r["OutcomeMods"]], "weights": list(r["OutcomeModWeights"] or []),
            "text": r["Text"] or ""})
    out_essences = []
    for r in essences:
        text = (currency.get(r["BaseItemType"]) or {}).get("Description") or ""
        out_essences.append({"id": base(r["BaseItemType"]), "perfect": r["Perfect"], "removes": text.startswith("Removes"), "fractures": "[Fracture|" in text,
                             "mods": by_essence.get(r["_row"], [])})

    cores = dat.table("SoulCores")
    types = dat.table("SoulCoreTypes")
    limits = dat.table("SoulCoreLimits")
    stat_categories = dat.table("SoulCoreStatCategories")
    core_stats = {}
    for r in dat.table("SoulCoreStats"):
        cat = stat_categories[r["StatCategory"]] if r["StatCategory"] is not None else None
        core_stats.setdefault(r["SoulCore"], []).append({
            "category": cat["Id"] if cat else "", "classes": [classes[c]["Id"] for c in cat["TargetItemClasses"]] if cat else [],
            "group": cat["_3"] if cat else 8,
            "stats": [[stats[s]["Id"], v] for s, v in zip(r["Stats"], r["StatsValues"])]})
    out_cores = [{"id": base(r["BaseItemType"]), "type": types[r["Type"]]["Id"] if r["Type"] is not None else "",
                  "level": r["RequiredLevel"], "unique": r["CanSocketInUniqueItems"], "jewellery": r["CanSocketInJewellery"],
                  "corrupted": r["CanSocketInCorruptedSanctified"], "bound": r["IsSocketBound"],
                  # CanSocketInMartialArtistSlots: the Martial Artist's Runic Meridians; TierHigher: what a Masterwork Rune makes of it.
                  "tattoo": r["CanSocketInMartialArtistSlots"], **({} if r["TierHigher"] is None else {"higher": base(cores[r["TierHigher"]]["BaseItemType"])}),
                  **({} if r["Limit"] is None else {"limit": [limits[r["Limit"]]["Id"], limits[r["Limit"]]["Limit"], limits[r["Limit"]]["_3"]]}),
                  "stats": core_stats.get(r["_row"], [])} for r in cores]

    chanceable = [classes[r["ItemClass"]]["Id"] for r in dat.table("Chanceableitemclasses") if r["ItemClass"] is not None]
    # The Vaal Cultivation Orb's targets (client 0x1421524e0) and the Ancient Infuser's: classes that can be corrupted, the
    # modifiers that make a unique a Vaal Unique (0x142b97aa0), the tablets.
    corruptible = [c["Id"] for c in classes if c["CanBeCorrupted"]]
    vaal = [mods[i]["HASH16"] for r in dat.table("Incursion2MutatedUniqueModsClient") if r["Id"] == "OriginalMods" for i in r["Mods"]]
    tablets = [r["Id"] for r in bases if classes[r["ItemClass"]]["Id"] == "TowerAugmentation"]
    # The Vaal Siphoner (client 0x142907790 and 0x1424fefa0): its Incubators row, the kills per level, the monsters' level.
    siphoner = next(r for r in dat.table("Incubators") if base(r["BaseItemType"]).endswith("CurrencyIncursionVaalIncubator"))
    siphoner = {"hash": siphoner["HASH32"], "percent": siphoner["_1"], "monsterLevel": siphoner["_9"],
                "highestMonsterLevel": next(r["Value"] for r in dat.table("GameConstants") if r["Id"] == "EndgameStartLevel"),
                "kills": [r["RequiredKills"] for r in sorted(dat.table("IncubatorBaseRequiredKillsPerLevel"), key=lambda r: r["Level"])]}
    bones = [{"id": base(r["BaseItemType"]), "classes": [classes[c]["Id"] for c in r["UsableOnItemClasses"]],
              "maxItemLevel": r["MaximumItemLevel"], "minModLevel": r["MinimumModLevel"], "_3": r["_3"], "_6": round(r["_6"], 4), "_7": r["_7"],
              "tag": tags[r["Tag"]]["Id"] if r["Tag"] is not None else None}
             for r in dat.table("AbyssBenchTicketTypes")]
    kinds = ("Ruby", "Emerald", "Sapphire", "Diamond")
    emotions = [{"id": base(r["BaseItemType"]), "radius": bool(r["RadiusJewel"]),
                 "fractures": (currency.get(r["BaseItemType"]) or {}).get("Action") == "use_liquid_emotion_then_fracture",
                 "mods": {k: [mod(r[k + "Prefix"]), mod(r[k + "Suffix"])] for k in kinds}}
                for r in dat.table("LiquidEmotionOutcomes")]
    tags = dat.table("Tags")
    effects = dat.table("ModEffectStats")
    catalysts = [{"id": base(r["Item"]), "quality": r["Id"], "hash": r["HASH16"], "row": r["_row"], "stat": r["ModEffectStat"],
                  "tag": tags[effects[r["ModEffectStat"]]["Tags"][0]]["Id"],
                  "classes": [classes[c]["Id"] for c in r["ItemClass"]]} for r in dat.table("AlternateQualityTypes")]
    three = [[base(r["InputBaseItem"]), base(r["OutputBaseItem"])] for r in dat.table("ThreeToOneRecipes")]
    forgemarks = [{"id": base(r["_0"]), "classes": [classes[c]["Id"] for c in r["ItemClasses"]], "maxItemLevel": r["_2"], "minModLevel": r["_3"],
                   "hash": r["_4"], "tag": tags[r["_5"]]["Id"] if r["_5"] is not None else None, "bloodmark": bool(r["_6"] & 0xff),
                   "suffixOnly": bool(r["_6"] >> 8), "upgrades": r["_8"]} for r in dat.table("ConquerorsCurrencyTypes")]
    # What an uncut gem costs at the gem reshaping window (client 0x14212df10: UncutGemTiers, then GoldBaseTypePrices).
    gold = {r["BaseItemType"]: r["Cost"] for r in dat.table("GoldBaseTypePrices")}
    uncut = {base(r["BaseItemTypes"]): gold[r["BaseItemTypes"]] for r in dat.table("UncutGemTiers") if r["BaseItemTypes"] in gold}
    # An Aldur's Legacy rune does not go into the unique it is of (client 0x142b593f0): per rune the base and the name's hash.
    legacy = dat.table("Expedition2OlrothsLegacyRuneClient")[0]
    for b, word, rune in zip(legacy["BaseItemType"], legacy["UniqueName"], legacy["_3"]):
        next(c for c in out_cores if c["id"] == base(rune)).setdefault("legacyOf", []).append([base(b), dat.table("Words")[word]["HASH32"]])
    # What the four runes of Aldur make of an element's modifier (client 0x142b6ff60): HASH16 of the fire, cold, lightning and chaos rows
    # (0: none), and whether the row is one of the resistances, which the runes leave alone.
    mods_rows = dat.table("Mods")
    conversions = [[*(0 if r[c] is None else mods_rows[r[c]]["HASH16"] for c in ("FireMod", "ColdMod", "LightningMod", "ChaosMod")), r["_5"]]
                   for r in dat.table("Expedition2ElementalModConversions")]
    # Instilling (client 0x14212a8a0, 0x142b5fc80): three Distilled Emotions in their order give a passive skill (by its graph
    # id) through the modifiers GrantedPassive to GrantedPassive4; rows without a result are none for the client either.
    passives, words = dat.table("PassiveSkills"), dat.table("Words")
    emotion = [base(r["BaseItemType"]) for r in dat.table("BlightCraftingItems")]
    results = dat.table("BlightCraftingResults")
    instil = {"emotions": emotion,
              "recipes": [[*r["BlightCraftingItems"], passives[results[r["BlightCraftingResult"]]["PassiveSkill"]]["PassiveSkillGraphId"]]
                          for r in dat.table("BlightCraftingRecipes") if results[r["BlightCraftingResult"]]["PassiveSkill"] is not None],
              "mods": [next(m["HASH16"] for m in mods if m["Id"] == i) for i in ("GrantedPassive", "GrantedPassive2", "GrantedPassive3", "GrantedPassive4")],
              "essenceMod": next(m["HASH16"] for m in mods if m["Id"] == "EssenceGrantedPassive"),
              "uniques": [words[r["WordsKey"]]["HASH32"] for r in dat.table("BlightCraftingUniques")]}
    # The Verisium Anvil (client 0x14212d920): an item's base and unique name (HASH32, 0: none) give one new base; kind is what
    # happens to the implicits (0x14212dd40), flags the league quest flags the player needs (their built-in ids).
    forging = []
    for r in dat.table("Expedition2VerisiumCrafts"):
        name = lambda w: words[w]["HASH32"] if w is not None and words[w]["Text"] != "Void" else 0
        row = [base(r["OriginalBaseType"]), name(r["UniqueName"]), base(r["NewBaseType"]), name(r["NewUniqueName"]), r["_7"], list(r["_5"] or []),
               [[base(i), n] for i, n in zip(r["CraftingItem"], r["CraftingItemCount"])]]
        forging.append(row)
    quality_tags = {tag: sorted({m["HASH16"] for m in mods if m["GenerationType"] == 3 and any(tags[t]["Id"] == tag for t in m["ImplicitTags"])})
                    for tag in sorted({c["tag"] for c in catalysts})}
    # The stats of modifiers that no multiplier changes (corruption, sanctification): Stats.IsScalable false.
    all_stats = dat.table("Stats")
    used = {v for m in mods for k, v in m.items() if re.fullmatch(r"Stat\d+", k) and v is not None}
    unscalable = sorted(all_stats[i]["Id"] for i in used if not all_stats[i]["IsScalable"])
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        shards = [{"id": base(i), "count": r["StackSize"], "item": base(r["FullStack_BaseItemType"])}
                  for i, r in currency.items() if r["FullStack_BaseItemType"] is not None]
        json.dump({"shards": shards, "tiered": tiered, "essences": out_essences, "soulCores": out_cores, "chanceable": chanceable,
                   "abyssBones": bones, "liquidEmotions": emotions, "catalysts": catalysts, "qualityTags": quality_tags,
                   "threeToOne": three, "forgemarks": forgemarks, "uncutGold": uncut, "instilling": instil, "runeforging": forging,
                   "corruptible": corruptible, "vaalUniqueMods": vaal, "tablets": tablets, "siphoner": siphoner, "unscalable": unscalable, "conversions": conversions}, f, ensure_ascii=False, separators=(",", ":"))
    print(f"{len(tiered)} tiered, {len(out_essences)} essences, {len(out_cores)} soul cores, {len(chanceable)} chanceable classes, "
          f"{len(bones)} bones, {len(emotions)} emotions, {len(catalysts)} catalysts, "
          f"{len(three)} three to one recipes, {len(forgemarks)} forgemarks, {len(uncut)} uncut gem prices -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
