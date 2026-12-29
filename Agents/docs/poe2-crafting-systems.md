# PoE2 crafting systems (1.0)

Every way a player makes or changes an item in 1.0, step by step, with what the server does and how far it is proven.
Build 27491293; addresses are of that build. The rules of the single currencies, their sources and what is "ours" are in
[poe2-items-crafting.md](poe2-items-crafting.md).

Marks: **server**: a test sends the client's own message and checks the result and the refusals. **client**: seen or traced
with the real client. **none**: 1.0 has no such thing, nothing to build. **open**: not done or not proven, with the reason. Nothing on this page was newly seen with the real
client, unless a line says so.

Tests: `ReforgingPoe2Tests` (benches, well), `CraftingProjectsPoe2Tests` (whole items), `CraftingRecipesPoe2Tests` (one recipe
each, with what the item then gives the character), `BenchesPoe2Tests` (salvage), `VerisiumAnvilPoe2Tests`,
`CraftingRulesPoe2Tests`, `CraftingPoe2Tests`, `CurrencyPoe2Tests` (single currencies), `AugmentSocketsPoe2Tests`,
`ModsPoe2Tests`, `CraftingEffectsPoe2Tests` (one effect or refusal at a time).

## Table

88 steps: **65 server, 0 client, 2 none, 21 open**.

| System | Step | Mark | Note |
|---|---|---|---|
| Modifiers | Which modifiers an item class takes at an item level, tiers, families, tags | server | `ModsPoe2Tests`; the pools per domain below |
| Modifiers | Prefix and suffix limits by rarity and item kind, moved by implicits and explicits | server | table below |
| Modifiers | Weights | open | not in the client (0 or 1 only); poe2db's estimates, the rest guessed |
| Modifiers | Minimum modifier level of Greater, Perfect and Ancient currency | server | a type wholly below the minimum keeps its best tier (KeywordPopups BetterCurrencyMinimumLevel) |
| Modifiers | Values within the tier's range, rolled by the server, saved | server |  |
| Modifiers | Rare name of two words | server | `RareName`; the word pool by item tags |
| Modifiers | Level requirement: the base's or 80 % of a modifier's level | server | the lower share of a fractured modifier is not known: counted in full |
| Modifiers | Attribute requirement of the finished item, reduced by its own modifier | server | `ItemStatRulesPoe2Tests`, team item-stats |
| Modifiers | Local modifiers act on the item, global ones on the character | server | `ItemStatLocalPoe2Tests`; the worn body armour project compares the sheet after each step |
| Currency | Transmutation, Augmentation, Regal, Alchemy, Exalted, Chaos, Annulment, Divine, with their omens | server | team currency; as steps of whole projects here |
| Currency | Essences: Lesser to Greater on magic, Perfect and Corrupted on rare | server | one crafted modifier per item |
| Currency | Fracturing Orb | server | four fracturable modifiers, once |
| Currency | Quality currencies to 20 % | server | the amount by item level is not published: ours |
| Currency | Catalysts, Omen of Catalysing Exaltation | server | team currency |
| Currency | Hinekora's Lock: the result of the next currency shown and kept | server | see below |
| Currency | Distilled emotions on jewels | server |  |
| Currency | Fluxes | server |  |
| Currency | Orb of Chance, Omen of the Ancients | open | works, but the odds are not published |
| Currency | Vaal Orb: equipment, unique, jewel, flask | server | the odds are community knowledge: equal |
| Currency | Vaal Orb on a skill gem | server | a level, a socket or quality; the odds are equal: ours |
| Currency | Vaal Orb on a waystone and on a tablet | server | team currency: `Poe2Crafting.Waystones.cs`; a tablet refuses it |
| Sockets | Artificer's Orb to the base's limit | server | two-handed weapon and body armour two, others one |
| Sockets | Rune, soul core, idol into the clicked socket | server | mace, bow, body armour; of every augment a mace takes those of its classes and no other |
| Sockets | Another augment replaces the one there; not the same one, not a bound one | server |  |
| Sockets | Into a corrupted item only what SoulCores allows (`CanSocketInCorruptedSanctified`) | server | the client's own column, so a corrupted wand rightly takes those |
| Sockets | A corruption's extra socket | server |  |
| Sockets | Talismans as a weapon base | server | a base like any other in the pools |
| Sockets | An Aldur's Legacy rune does not go into the unique it is of | server | client `0x142b593f0` |
| Sockets | "Only Runes / Only Soul Cores" items and the three rings for one jewel refuse the rest | server | client `0x14213ee5b` to `0x14213ef5e` |
| Sockets | A base's limit with "+1 to maximum Sockets"; "Has 3 Sockets" bases have them from the start | server | client `0x142910e60`; that a forged base adds the missing ones is ours |
| Sockets | Darkness Enthroned is found with 2 sockets, Runeseeker's Call with 5 | server | web:poe2db.tw; no client table has the numbers. The belt takes a body armour's augments (inferred from its text) |
| Sockets | Passion, Breath, Ire and Betrayal of Aldur transform the other elements' modifiers of a Magic or Rare weapon | server | client `0x142b706d0`, `Expedition2ElementalModConversions` (`0x142b6ff60`; its resistance rows are not for the runes); not fractured ones, not without one to transform. Inferred: the new values are rolled anew |
| Sockets | Cadigan's Epiphany: gloves lose their augment sockets for a jewel socket | server | client `0x142b70a60`; no more sockets after it (`0x142926160`). Inferred from the same: the rune keeps one socket, the jewel socket is behind it |
| Sockets | Aldur's Legacy used on a unique | open | "destroys the item to create a Rune imbued with that …" (its text, `RuneWarpingOlrothsLegacy`, stat `dummy_display_stat_rune_olroths_legacy`; the pairs: `Expedition2OlrothsLegacyRuneClient`, in crafting.json `legacyOf`). Today it goes into a socket like a plain rune, which should be refused until it is built. The finished legacy runes work |
| Sockets | Jiquani's Thesis on gloves | open | `energy_shield_recharge_starts_after_spending_2000_mana_every_2_seconds` (Stats row 24251): nothing reads it |
| Sockets | Atziri's Soul Cores: "Corrupting will always result in change" | open | `soul_core_cannot_roll_no_outcome_with_corruption` (Stats row 27724): nothing reads it; the Omen of Corruption's path in `Poe2Crafting.Corrupt` does the same. Their other line, per corrupted item worn, works |
| Sockets | A socketed rune that allows one more suffix (`RuneWarpingAdditionalSuffix`), and the six that let their item roll an influence's modifiers (`warping_rune_add_item_tag_1` to `_6`) | tests | `Poe2Currency.AffixLimits` and `Poe2ModTable.TagsOf(item, type)`; which tag a rune adds is by its name and the modifiers' (`RuneWarpingTimeInfluence`, `TimeInfluence...`: chronomancy). No source of the runes drops them yet |
| Sockets | The level an augment asks for (0, 15, 30, 50, 60, 65) | open | `SoulCores.RequiredLevel` is in crafting.json; whether the item's own requirement rises was not looked up in the client, and the server does not raise it |
| Sockets | Limits of augments (`SoulCoreLimits`: one Ancient, one Aldur's Legacy, one of a kind) | server | see below; that every item over the limit loses its effect is inferred |
| Salvage Bench | Renly gets the tools back, the bench appears | server |  |
| Salvage Bench | Quality currency and Artificer's Shards for an item | server | the chance for a rest below 5 % is ours |
| Salvage Bench | The benches of the Act 2 and Act 3 towns | server | they work with the first one's unlock (`BenchesPoe2Tests`); that the real client shows them there is not seen |
| Forgemaster's Bench | Oswald gets the Hammer of Kamasa, the bench appears in the camp | server |  |
| Forgemaster's Bench | Opening, laying in by click and by hand, taking out | server |  |
| Forgemaster's Bench | Recipes (runes, essences, emotions, waystones), stacks | server |  |
| Forgemaster's Bench | A random one of a kind where the recipe names none | server | each as often: inferred |
| Forgemaster's Bench | Three of a base, three different jewels, three of one unique | server |  |
| Forgemaster's Bench | Tablets: the uses add up, at most 10 | server |  |
| Forgemaster's Bench | Every refusal; nothing lost with a full bag or a new login | server |  |
| Disenchant | Magic to Transmutation Shard, rare to Regal Shard, unique to Chance Shard | server | `SalePoe2Tests`; 1.0's ItemDisenchantValues are the same |
| Desecration | Bones by class, item level and tier; Necromancy and lich omens; Putrefaction | server |  |
| Desecration | Preserved Vertebrae on a waystone | server | 17 Abyss modifiers (Domain 28, tag `map`) beside the waystones' own |
| Desecration | Altered Collarbone: the Breach's modifiers | open | acts as a Preserved Collarbone. Its 36 modifiers are in `mods.json` (tag `breach_desecration`), but not their chance, nor how the unrevealed modifier remembers the bone |
| Desecration | Well of Souls: opening, three options, choosing | server |  |
| Desecration | Omen of Abyssal Echoes: one reroll | server |  |
| Desecration | Reaching the Well of Souls: Mastodon Badlands, Lightless Passage, Abyss_Hub, and the quest's steps | server | played over the client's levels (`CampaignChainPoe2Tests`); the Abyss encounter that starts the quest is on branch `fix/abyss-minimal`, switched off until the lab has seen it |
| Desecration | Unrevealed modifiers of unique items | open | endgame bosses' items. The rows are the client's Mods of Domain 27 and 28 (`HistoricAbyssJewelVeiled…`, `UniqueHeartJewelVeiled…`, `UniqueWatcherVeiled…`, `UniqueKulemakVeiled…`; `veiled_mod_type` 1001 to 1014) and are not in `mods.json`; which type draws from which pool is not proven. Inferred where the name leaves one candidate: 1001 to 1004 the tags `historic_abyss_jewel_1` to `4`, 1007 `heart_unique_jewel_suffix`, 1012 `watcher_abyss_suffix`. Open: 1005 and 1014 (Kulemak), 1006 and 1013 (Heart), and every weight |
| Desecration | An item in the well cannot be modified | server | ClientStrings VeiledItemCannotBeModifiedError |
| Modifiers | Jewel modifiers that raise its prefixes or suffixes | server | that they add to a catalyst's quality is inferred |
| Instilling | Three Distilled Emotions give an amulet a passive skill | server | 958 notables and 2 others by their order; the opening NPC is ElderMadoxHub |
| Instilling | What the window refuses; another skill takes the first one's place | server | corrupted, mirrored, sanctified, not an amulet; a unique with more places: which one goes is ours |
| Instilling | The worn item's passive skill counts for the character | server | once, also when the tree has it |
| Instilling | The skill shown as allocated in the client's tree | open | whether the client marks it by the item alone is not seen |
| Instilling | Zarokh's Gift | open | its recipe (Potent Liquid Melancholy, Ferocity, Contempt) works, but the Sinister Jewel Socket it gives (`dummy_stat_zarokhs_gift_jewel_slot`, passive 11184) is read by nothing |
| Instilling | Essence of Delirium's random notable | server | its pool is inferred: the skills Instilling can give |
| League bench | Varek gets the Reforging Hammer, the bench unlocks | server |  |
| League bench | Forgemark, Bloodmark, Upgrading Forgemark on a chosen modifier, every refusal | server |  |
| League bench | Reforge into fractured modifiers | server |  |
| League bench | Bloodstone of Sevira | open | its tag has no modifier in the data: refused |
| League bench | Weights of the Bloodforged modifiers | open | server side in the original; the client's 1s are used |
| League bench | Finding Forgemarks and Bloodvials | open | no drop table names a `ConquerorsReforge…` currency, so nothing gives one yet. Sources are web only (gamingcy.com: the factions' treasuries, Greater from area level 65, Perfect from 75, Bloodvials from Sanguar bosses); the weights are the server's |
| Gems | Cutting a skill, spirit or support gem from an uncut one; into a chosen slot or socket | server | `InstanceGemsPoe2Tests` |
| Gems | Raising a gem's level with an uncut gem | server | a corrupted one too, its corruption's level stays |
| Gems | Support sockets with Jeweller's Orbs, quality with Gemcutter's Prisms, in the bag and in the slot | server | `SlottedGemCurrencyPoe2Tests` |
| Gems | Gem Reshaping: a gem back into an uncut gem for gold, every refusal | server | that it lies in the window afterwards is inferred |
| Waystones | Magic and rare with their own modifiers by tier | server | projects of tier 1, 8 and 15 |
| Waystones | What a waystone's modifiers do in the map | open | only some are served: rewards, packs, and the monsters' stats for elemental penetration, lower resistances, armour and evasion (`Poe2Waystones`). Their use in a hit is on branch `fix/damage-math` (`611f9f90` penetration, `119080ec` armour) |
| Tablets | Magic, two modifiers of the tablet's kind; rare refused | server |  |
| Tablets | Rare tablets after the Atlas passive | open | the Atlas passives are not served |
| Relics | Magic, two modifiers by relic size | server | that a relic is never rare is inferred |
| Tablets, relics | Finding one: from which source and how often | open | nothing drops them (branch `item-rarity` neither), and no source or chance is published; one that is found would be magic at most (`CraftingEffectsPoe2Tests`) |
| Other | Recombinator | none | not in 1.0: the client's own handler does nothing with its window |
| Verisium Anvil | Runeforging an item | server | in Kingsmarch (Act 4); its rules are below. The quest that leads to it waits for Farrow's dungeon (`Act4ExpeditionDungeonVerisiumComplete`), which is not served |
| Verisium Anvil | Items with several results; the Starlit Ores | open | refused. 18 items have 2 to 4 rows each (61 in all): the client shows no result for them, and the odds are not in its data. Five ores make a unique for no material: its item level and rolls are not known |
| Other | Atziri's Temple currencies | server | team currency; four of them are open |
| Other | The temple doctor's bench | open | see below |
| Other | Brequel, Loreweave and unique exchange windows | open | see below |
| Other | The explosives of Plunder's Point, on the way to the Verisium Anvil | open | built (`Game_POE2_EXPLOSIVES`, on); not seen with the real client. Gaps and what to look at: [Acts 3 and 4](poe2-quests-act3-4.md), "The explosives" |
| Other | Vendor recipes | none | none is known in 1.0; the client holds no table of them |
| Whole items | Bow of item level 82, body armour worn, ring, jewel, flask, charm, waystone, tablet, relic from white to finished | server | `CraftingProjectsPoe2Tests`; the recipes one by one, each step's modifiers, tiers, levels and the character's stats: `CraftingRecipesPoe2Tests` |

How far "server" goes: on 2026-12-26 each refusal, added or removed modifier, amount, spent item, omen and saved field of this code
was taken out on its own (504 places), and the tests of these systems noticed 423. The other 81 were taken out again on `345253a4`, after more tests:
8 are noticed now, 29 lie in the single currencies' code and are team currency's to settle, 44 are left. Those are below with the reason;
none of them takes a step's "server" away.

| Not noticed | Why |
|---|---|
| Quality of a catalyst on a normal or magic item; room for what an Orb of Extraction gives back; the save after shards become an orb and after a currency on a gem in the skill panel; Crystallised Corruption on such a gem; Hinekora's Lock by currency, and with a flask's charges; a saved skill gem in a support socket | noticed since then |
| Sockets of a saved jewel in a socket, stack of it and of a saved support | the item is made with at most its type's stack (1), and without the sockets the jewels in them are not read: the same result |
| A granted skill's saved supports; an item's note | only reached by tests outside the audited classes (`ReflectionPoe2Tests`, `StashTabsPoe2Tests`) |
| Three parts of the save line | the audit takes out a value of its own for each field; those are all noticed |
| A currency on itself; a worn item that would be destroyed; no room for the Mirror's copy; a bench or the Well without its unlock; the Well's item after a change; an unidentified item at an orb; the duplicate modifier (same hash, same family) | a check before or after it refuses the same |
| Salvage without room | an item's own cells always hold what it gives |
| Flux on another element's or a minion's modifier, or of another kind; an emotion for something that is not a jewel or without choices; the Well without options or with an empty one; desecrated options below item level 65 | no row of the data comes to it (the desecrated rows start at level 65) |
| The magic and rare roll of a drop: no modifiers in the item type or in the table, already magic, no count | callers only give it fresh items on the whole table, and the rest does the same |
| A modifier without added tags, a spell damage increase of 0, an already enchanted section, a message under 2 bytes | the same result without it |
| Benches and Salvage switched off; a Salvage reward of an unknown type | tested, but not with the runner of this audit |
| `local_implicit_stat_magnitude_+%`; the filter of `RollAffix` | no item in the data has the stat; only the waystone's omens use the filter (team currency) |

## Modifier pools

`mods.json` keeps the client's rows with their domain (`Mods.Domain`, which `BaseItemTypes.ModDomain` chooses): equipment 1,
flasks and charms 2, waystones 6, relics 8, jewels 11, tablets 36; Abyss 28 (its `Map…` rows for waystones), forgemark
placeholders 29, Bloodforged 30. A row's spawn tags are the client's; the client's weights are only 0 or 1. The real
weights are the community's (poe2db) where known, a guess of the same family's otherwise (marked `guess` in the file), and
equal ones for waystones, relics and tablets.

| Item | Magic | Rare |
|---|---|---|
| Equipment, waystones | 1 + 1 | 3 + 3 |
| Jewels | 1 + 1 | 2 + 2 |
| Flasks, charms | 1 + 1 | never |
| Tablets | 1 + 1 | only with an Atlas passive (`CurrencyPerItemClassConditions`, "You must unlock an Atlas Passive Skill to use this item on a Tablet."): refused, the Atlas passives are not served |
| Relics | 1 + 1 | never (inferred: no source names a rare relic) |

## Hinekora's Lock

- The item has bit 7 of the Mods component's flags (`+0x24c`) and nothing else. The client's check (`0x142155950`): not worn, with
  modifiers, identified, not mirrored, not locked. Corrupted and sanctified items are refused after web:poe2wiki.net/wiki/Hinekora's_Lock.
- With a currency in hand over a locked item the client asks after half a second (`0x1404c55c0`): C→S `0x2ce` (a currency by its id),
  `0x2d0` (by its type) or `0x2cf` (two used items), each with the request's number. The answer `0x2d1` (reader `0x1421710e0`): number, u32
  error, u64 count, the items; an error closes the preview, no item means that nothing would be left. The two integers are little-endian.
- The server keeps a seed on the item (saved with it), and a currency on a locked item rolls from that seed and the currency's type: the
  result shown is the result obtained, another currency shows another one, active omens count. Any change of the item takes the lock off,
  a flask's charges and a price do not.
- `0x2cf` is for a currency that takes two items: its sender (`0x1404c57b0`) asks `0x1419792e0`, which says two for use kind 4 and one for 2
  and 7. Those are the values of `CurrencyItems.CurrencyUseType` (inferred: where the client copies the column was not followed), and the
  only currency of type 4 is the Awakener's Orb, which is not among this server's items. It is answered with the error.
- Not seen in the real client.

## Limits of augments

- `SoulCores.Limit`: 136 augments one of the same kind, 16 Ancient Augments and 73 runes of Aldur's Legacy one of the whole group, 93 none.
  `GenericLimit2` (two) is used by no augment.
- The client's check at the socket (`0x14213d8f0`, counter `0x14213db30`, "You have reached this Rune's limit"): the item's other sockets count
  and, when the item is worn, those of every other worn item, the inactive weapon set's too. An item in the bag is checked alone.
- The client does not check when an item is put on. "The items socketed with these augments will be disabled"
  (web:poe2wiki.net/wiki/Augment): here all worn items that hold more of it than allowed give nothing, as an item whose requirements are not
  met. That it is all of them, and not the last one put on, is inferred from the plural.

## Forgemaster's Bench (three to one)

- Object `CraftingBenchVaalHammerAct1Act2` in the first camp (the room `town_1.arm` places it), behind the league flag
  `CraftingBenchVaalHammerUsed`, which Oswald's "The Hammer" sets when he gets the Hammer of Kamasa.
- S→C open window kind **0x45** (0x3e, noted earlier for 0.5.5, is another panel). Inventories rows 91 (input, 6 × 4: three
  slots two cells wide) and 89 (output). Ctrl + click `0x10a`; by hand the grid's own messages; the button `0x2cd`.
- Rule (client `0x14212e530`; web:poe2wiki.net/wiki/Reforging_Bench): three identified items, not corrupted or mirrored, at
  most two cells wide; equipment not normal and of one rarity, waystones of any. Of one type: `ThreeToOneRecipes` (176)
  or, for a piece of gear, the same base again. Three different: the Ruby, Emerald and Sapphire give a Diamond, the
  Time-Lost ones a Time-Lost Diamond, three amulets a Pearlescent one. Uniques: three of one name.
- The result has the rarity, the lowest item level, new modifiers, no quality, no sockets. A tablet has the sum of the uses,
  at most 10.
- Ours: the result is identified; a recipe that names no output takes each item of its kind as often; from several stacks
  one is taken in turn; the items stay in the bench when the window closes (the client is not known to send a close for
  this window) and are saved there.

## Well of Souls

- The way: a transition in the Mastodon Badlands (`2_5/Objects/LightlessPassageTransition`, room `abyss_entrance.arm`) to the Lightless Passage
  (Abyss_Intro), whose far end (`to_well.arm`) leads to Abyss_Hub. Both have a waypoint.
- The quest AbyssTutorial: markers before each entrance set `LightlessPassageEntranceSeen` and `WellOfSoulsEntranceSeen`; entering sets the
  areas' league quest flags (`WorldAreas` column `_65`: `EnteredLightlessPassage` 4219, `EnteredWellOfSouls` 4220); using the Well sets
  `WellOfSoulsUsed` (4221). That its window opening is the use is ours. The client gets a new league quest flag on the next area entry.
- Open: the Abyss encounter, whose trove starts the quest (state 893 needs `AbyssChestOpened`). In the client: the fissure
  (`AbyssCrackSegment`, `AbyssStartNode`: 16 states), the pit (`AbyssNodeMini` / `Small` / `Large`, `AbyssFinalNode`: 4 states, a
  blockage), the troves (`Metadata/Chests/Abyss`, in `chests.json`), the monsters (`Metadata/Monsters/LeagueAbyss`) and 41
  rows of `AbyssMonsterModReplacement`. Only the server knew: where fissures lie and how many, which kills close them, which monsters
  come out and how many, the odds of a rare trove and of the Abyssal Depths, what a trove holds.
- Object `AbyssWellInteractable` in Abyss_Hub (room `abysshub.arm`, 306 307). Window kind **0x1d**, Inventories row 33.
- Ctrl + click `0x113`, Reveal `0x278`, reroll `0x279`, take `0x27b` with the option's index; the options S→C `0x27a`: route,
  count, then per option the modifier's HASH16, its flags and its values as compact ints.
- Three options of the unrevealed modifier's kind. The same item shows the same three until it is rerolled, in another
  session too (the seed is one of its values). An active Omen of Abyssal Echoes is used by the first reveal and gives one
  reroll. Several unrevealed modifiers (Omen of Putrefaction) are revealed one after another, on a corrupted item too.

## Reforging Bench of the Conquerors league

- Object `CraftingBenchConquerors` in the first camp (`town_1.arm`, 407 339), usable once Varek has the Reforging Hammer
  (`ConquerorsCraftingBenchUnlocked`). Window kind **0x56**, Inventories row 131. Ctrl + click wire `0x121`, Reforge wire
  `0x26d`. A Forgemark is put on a modifier from the inventory: wire `0x9d` with the modifier's index.
- `ConquerorsCurrencyTypes`: 19 currencies. The client's checks (`0x142b64530`, `0x142b64880`): a class of the row,
  identified, not corrupted, mirrored or sanctified, magic or rare, nothing fractured, item level from the row's minimum modifier level to
  its maximum item level, one Bloodmark, not on a Forgemark, a Bloodmark in place of a suffix, an Upgrading Forgemark only
  below the highest tier.
- The marked modifier is a placeholder until then (`ReforgedPrefix1`–`7`, `ReforgedSuffix1`–`7`), so its family is free for
  another roll. Reforge (`0x142b64a70`) makes all of them fractured modifiers: a Forgemark a new one of the pool, a Bloodmark one of its
  bloodline (Domain 30), an Upgrading Forgemark the old one a tier higher, whatever the item level.
- Open: Bloodstone of Sevira names the tag `conquerors_vampire_jewel_mod`, which no modifier of 1.0 has: refused. That the
  placeholder's third value is the old modifier's HASH16 is inferred from its stat's name.
- Ours: a Bloodmark is refused, before it is spent, where its bloodline has no modifier for the item (Bloodvial of Komaki on a claw, an
  axe, a flail, a sceptre). The client's checks let it on, and no reforging could then make anything of it.

## Gem Reshaping

- An option of the Hooded One (and Doryani in the endgame), on 1.0: `SendOpenScreen( GemRecycling )`, window kind **0x57**, Inventories row 133.
  Ctrl + click wire `0x122`, Reshape wire `0x26e`.
- Rule (client `0x14212df10`): a gem that an uncut gem can be cut into (its SkillGems row's flag; the same as a CraftingLevel above
  0), not corrupted or mirrored, no gem in its sockets. It becomes the uncut gem of its level (1 to 20; a spirit gem at
  least 4; a support gem of its tier) for the uncut gem's `GoldBaseTypePrices` gold (level 1: 11, 13: 1,310, 20: 13,750). Quality and added sockets are
  lost, which the client asks about first.
- The uncut gem and its gold are one save, as are the Verisium Anvil's item, metal and flag.
- Inferred: the uncut gem lies in the window's slot afterwards.

## Instilling

- An option of Elder Madox (`ElderMadoxHub` 10): `SendOpenScreen( InstillingWindow )`, window kind **0x22**, Inventories rows 36 (the
  emotions, cells 0 to 2) and 37 (the item). Ctrl + click and the emptying of the window: wire `0x126`; the button (client
  `0x140558ec0`): wire `0x2bf`.
- Rule (client `0x14212a8a0`): an amulet, one of the seven uniques of `BlightCraftingUniques` or an item with
  `local_item_can_be_instilled` (a helmet with a Raven-Touched Shard in its socket); not corrupted (unless `local_item_allow_modification_while_corrupted`), mirrored or sanctified; exactly
  three emotions. `BlightCraftingRecipes` gives the passive skill for their order (0x142b5fc80): 1,018 rows, 960 with a result.
- The skill is the modifier `GrantedPassive` (value: the PassiveSkillGraphId, "Allocates {0}") among the enchantments. While the item is
  worn the skill counts for the character, once, also when the tree has it.
- Inferred: a new skill takes the old one's place; a Ctrl + click lays one emotion of the stack; one of each cell is used up.

## Verisium Anvil

Static, build 27491293; not seen with the real client. `VerisiumAnvilPoe2Tests`.

- Where: `Act4/4_town/Objects/CraftingBenchExpedition` in Kingsmarch, beside Farrow. The Act 1 camp's anvil has `league_category`
  "Expedition2" and no room of the 1.0 camp places it.
- Unlock: Farrow's option "Crafting Bench" (needs `ExpeditionAct1DungeonVerisiumCollected`, which her offer of Verisium sets) gives the
  league quest flag `ExpeditionAct1CraftingBenchUnlocked` (4419). Her next option opens the window (0x50) itself. The flag reaches the
  client with the next area, as the other benches' do.
- Messages: Ctrl + click `0x109` (wire 0x117: item, then 0x80 from the main inventory or 0 from the anvil, 0x14050daa1), Forge `0x17e`
  (wire 0x190, only the route, 0x14063bba0). The item lies in Inventories row 16 and the result takes its place.
- Recipes: `Expedition2VerisiumCrafts`, 811 rows, found by the base and a unique's name ("Void": none; 0x14212d920). 495 rows are for
  items without a name. The materials are taken from the main inventory (ours: where the client counts them is not traced).
- Refused (0x14212d0c0, in its order): sanctified or corrupted, mirrored, supports in the sockets, a recipe not learned. The table's `_5`
  holds league quest flags, not base items: 4419 for most armour, 4429 (`ExpeditionAct3CraftingKnowledgeUnlocked`) for most uniques, 4775 to
  4777 (the logbooks' weapon, armour and jewellery knowledge) for the last. 4429 comes from the
  knowledge stone in the last room of Act 3's sub-area, the Mystic Refuge (`CraftingKnowledgeUnlockAct3`: it hides with that league flag,
  `per_player_league_flag_state_disable_1`). That area is not playable here yet, so the quest flag `ExpeditionAct3QuestComplete` stands for
  4429 (ours, after the text "Farrow's Runeseeker Quest in Act 3"); nothing sets 4775 to 4777 yet. The client also
  refuses three states the server does not have (Base +0xc7 bit 4, item +0x28 and +0x29).
- What stays (0x142b95a60): item level, rarity, name, explicit modifiers, quality, sockets and what is in them. `_7` says what happens to the
  implicits: 0 the new base's (8 rows), 3 the item's own and those of the new base it lacks (803); 1 only its own, 2 both.
- Forging sets `ExpeditionFarrowAct1CraftingBenchUsed`, the quest's step "Use the Verisium Anvil".

## Windows of the client without a rule here

| Window | Kind | Why open |
|---|---|---|
| Verisium crafting | 0x51 | VerisiumCraftingWindow (Inventories rows 21 and 22): what opens it and what it sends is not traced |
| Incursion doctor's bench | 0x4b | `Incursion2Crafting`; needs the temple |
| Brequel, Loreweave, unique exchanges | messages `0x259`, `0x25a` | their encounters are not served |
| Recombinator | 0x48 | the client's own handler does nothing with it: not in 1.0 |
