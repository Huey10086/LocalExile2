# PoE2 items, modifiers and crafting

> **Build:** the "Per currency", "Corruption" and "Temple" sections are checked against build 27491293 (1.0); every currency with
> its mark is in the list that `scripts/re/poe2/currency_table.py` writes (not in Git). Elsewhere addresses, rows and wire ids are of build 26744644 (0.5.5) unless a
> line names another build: check them on 1.0 first ([message ids](poe2-client-messages.md), [1.0 notes](poe2-1.0.md)).

What the server does when a PoE2 item drops or is crafted, where each rule comes from, and how far it is checked. Steam
build 26744644 (the client data reads as patch 0.5: Abyss bones, Atziri's Temple currencies, Diamonds). Code:
`Poe2ModTable`, `Poe2Currency`, `Poe2Crafting` (+ `Poe2Crafting.Rules.cs`), `Poe2CraftingData`, `Poe2Uniques`,
`Poe2Drops`, `Poe2Benches` (all `src/GameServer.Core/World/`), the session's `InstanceSessionPoe2.Currency.cs`.
History: PORTING-POE2.md waves 39, 42, 67, 69–72, 106 and "2026-12-05 — crafting against the data and the wikis".

## Sources and their weight

1. **The client's data and code** (authority). `scripts/re/poe2/dat.py` reads the tables; the generators write
   `data/poe2/mods.json` (`mods.py`), `crafting.json` (`crafting.py`), `item-types.json`, `uniques.json`, `words.json`.
   What the client holds: every mod row with its level, ranges, families, domains and spawn *tags* (not the weights:
   every SpawnWeight_Values entry is 0 or 1); Rarity.datc64 (magic 1–2 mods, 1 + 1; rare 4–6, 3 + 3); CurrencyItems'
   rule texts; TieredCurrency (Greater / Perfect orbs' minimum mod level); Essences / EssenceMods (with
   OutcomeModWeights); SoulCores / SoulCoreStats; AbyssBenchTicketTypes (the desecration bones); Chanceableitemclasses;
   LiquidEmotionOutcomes; AlternateQualityTypes (catalysts); the VeiledPrefix / VeiledSuffix placeholders (Domain 27,
   five stats: level-range override, `veiled_mod_type`, `veiled_mod_seed`, remaining rerolls, revealed-ever).
2. **Web sources** (reference; every value taken from them is labelled `web:<site>` in the code). Raw pages are cached
   under `data/web/` (gitignored), fetched politely by `scripts/re/poe2/web/webcache.py` (own robots.txt check with
   wildcards, ≥ 1 s between requests, 4 s and Retry-After back-off on the wiki, User-Agent `LocalExile-research`):
   - `poe2db_items.py`: poe2db.tw's 63 item class pages (each `new ModsView({...})`: the "normal", "corrupted",
     "desecrated", "essence", "perfect_essence", "corruption_upgrade", "socketable" and "liquid" lists), the crafting
     pages (Crafting, Desecrated_Modifiers, Essence, Catalysts, Liquid_Emotions, Reforging_Bench, Unique_item) and 40
     currency / omen pages; it writes `data/web/poe2db/parsed-mods.json`. poe2db's row links are opaque tokens since late
     2026 (`?s=…`), so rows are named by what they show (affix name, level, generation type, families, ranges).
   - `poe2wiki_crafting.py`: ~110 poe2wiki.net pages through `api.php` (allowed by its robots.txt; `/index.php` is not):
     every orb, omen, bone, flux, the mechanics pages (Corrupted, Rarity, Quality, Salvage Bench, Reforging Bench,
     Desecrated modifier, Unique item tier, Hinekora's Lock, Recombinator ...). `--dump PAGE` prints one.
3. **Ours**: a value no source gives, chosen and marked "ours" where it is used; listed under "Open" below.

## The client's data against poe2db (`scripts/re/poe2/web/compare_items.py`)

Run after both generators: `python scripts/re/poe2/web/compare_items.py [--mods PATH] [--details]`. Result on
2026-12-05 (data/poe2/mods.json of wave 69 against the fresh poe2db scrape):

| Check | Rows | Differences |
|---|---|---|
| poe2db rows matched to a mods.json row (name, level, kind, families; implicits by Mods Id) | 10 788 | 0 unmatched |
| stat ranges (display scales ×1 / 10 / 100 / 60 / 1000 and "reduced" signs understood) | 10 788 | 11, all display-only (a jewel radius line, the traps' throw-speed rows with no number) |
| weights we hold as poe2db's (`scripts/re/poe2/poe2db-mods.json`) against today's poe2db | 2 475 | 0 |
| mods our pools can roll on a class that poe2db does not list | — | 0 |
| essence rows (poe2db) against crafting.json's EssenceMods for the class | 2 451 | 110: the "or" outcome rows (Infinite), the Abyss mark, Delirium's notable: no single mod to match |
| socketable rows against SoulCoreStats | 5 051 | 19 text-only (multi-line uniques' runes) |

**Weights of 1.0.0c (2026-12-26).** `poe2db-mods.json` holds the 63 pages of patch 1.0.0c. 58 (mod, tag) pairs that were
guesses are now known: 57 from the Daggers page, among them the six local critical hit chance tiers under the shared tag
`weapon` (1000, 1000, 1000, 500, 500, 250), and `MovementVelocity2` on boots. The melee skill level suffixes of daggers (375,
250, 125, 50) differ from the one hand maces' under the same tag, so `mods.py` puts the tag `dagger` in front. 2 463 pairs stay
marked guesses with the numbers they had: the new page does not enter the medians behind them (`NOT_IN_MEDIANS`), or the
unmeasured weights of about twenty classes would have moved with it.

So the pools, levels, ranges, families, essence mods and rune stats are the client's and agree with poe2db; the
weights are poe2db's where poe2db knows them (it shows 0 / 1 for flasks, charms, jewels' special pools, corrupted and
desecrated tables: those stay mods.json's marked guesses). Two generator gaps the comparison found are fixed:
EssenceMods' **OutcomeMods** were not in mods.json (Perfect Essence of the Infinite's `EssencePercentStrength1` ... was
refused), and the distilled emotions' crafted jewel rows were missing (`source: "liquid"`).

## Drops

| Rule | Value | Source |
|---|---|---|
| Rarity limits | magic 1 + 1 (1–2 mods), rare 3 + 3 (4–6), rare jewel 2 + 2; flasks, charms, tablets and relics never rare; waystones as equipment | Rarity.datc64; web:poe2wiki.net/wiki/Rarity |
| Rare drop mod count | 4 : 5 : 6 = **8 : 3 : 1** (was PoE1's 7 : 4 : 1) | web:poe2wiki.net/wiki/Rarity |
| Magic drop mod count | 1 or 2, as likely | ours |
| Tier by item level | a mod rolls when its level ≤ the item level, by weight among all such tiers | client (Mods.Level); poe2db agrees |
| Implicits | the base's Implicit_Mods rolled | client (wave 42) |
| Gear base | any base of the general pool (`IsGeneralGearBase`) whose DropLevel the item level reaches, each as likely | DropLevel: client; the weights are not in the client: ours |
| Bases outside that pool, for monsters, chests and vendors | runeforged (Verisium: made from the plain base, Expedition2VerisiumCrafts NewBaseType), Demigod, the league jewellery (Lake, Delirium, Breach) and the bases of uniques. Nearly all have DropLevel 1, and BaseItemTypes has no flag for them (its columns are the same as an ordinary base's) | craft table, uniques.json and KeywordPopups FragmentedMirror (lists the eight Lake bases): client; Demigod, Delirium and Breach: by their Ids only. The leagues' own sources are not built, so their jewellery drops nowhere |
| No room for a picked-up item | the item stays, S→C 0x12b (1.0 wire 0x13d) and the character says so (CharacterAudioEvents InvFull) | client: handler 0x1424eced7 → 0x1411e4f20. Real client on our server (2026-12-25): each refused click brings one of the character's lines as chat text ("I've no more room.", "My satchel is full.", "I've nowhere to keep that."), the item stays, gold is still picked up. A quest reward without room sends it too (poe2-quests.md). That the official server sends it for a pickup is the likely reading, not seen. ClientStrings 6001 and BackendErrors 94 "Not enough room for item." exist, their use is not known |
| Magic / rare chance | 32.1 % / 6.66 % × (1 + rarity); rarity = player (diminishing) × monster × area (`Poe2ItemFind`; PORTING-POE2.md, wave 67 "Item rarity") | web, low confidence (a PoE1 count); GGG's 10-tier rarity system is not public (web:poe2wiki.net/wiki/Rarity) |
| Unidentified tiers (Tier 2–5 culling) | not done: how often they drop is not known; the item data's byte is (`Item.UnidentifiedTier`; PORTING-POE2.md, wave 67) | byte: client (0x1429070d0, 0x142abff90); culling: web:poe2wiki.net/wiki/Rarity |
| Unique chance / weights | 0.12 % × (1 + rarity), uniform | chance: web, low confidence (the same count), weights ours; tiers are community estimates (web:poe2wiki.net/wiki/Unique_item_tier) |

### Drops as recorded (up to monster level 13)

Recorded on the official server, 28 and 27 December 2026, 1.0.1: 1,810 normal monsters, 18 rare ones, 12 bosses, 370 items, 250 gold piles.
Above level 13 nothing was recorded and the table above holds. Tests: `RecordedDropsPoe2Tests`. None of it was compared in the real client yet.

| What | Recorded | Switch (on; `0` turns it off) |
|---|---|---|
| Rarity of gear | normal monsters: none rare, 9 of 72 magic; a boss: one rare piece; a rare monster: one magic piece or more and gold (18 of 18). The Miller, the Hag, the Behemoth and the plant eater gave no rare one: their row of the monsters' drops guarantees 50 % magic items instead (client) | `Game_POE2_RECORDED_DROPS` |
| Kinds of items | 289 gear, 14 uncut gems, 8 flasks, 4 runes, 1 charm of 370; currency 14 % of the items of a normal monster, 21 % of a rare one, 31 % of a boss; no Transmutation Shard | the same |
| Which base | newer ones more often (weight falls to 1/e in 6 levels: a fit to 164 drops); rings and amulets seldom (the amulet's share is from ONE piece) | the same |
| Gold | the whole part of (1 + 0.255 x level) x 0.57 to 1.43, times 1, 10 or 100: 247 of 250 piles. The line goes on above level 14: ours | `Game_POE2_RECORDED_GOLD` |
| Given once | the chest of each area's supply camp, the Rust King's magic body armour, the messenger's chest, the Freythorn basket, the prowler's ring, the Crowbell's gem: each seen once, each with a quest flag of the client | `Game_POE2_RECORDED_REWARDS` |
| No room in the bag | the item falls again on its cell as a new object (7 of 7) | `Game_POE2_FULL_BAG_FALLS` |
| Unidentified wands, staves, sceptres | sent with the skill of their base (14 of 14), so priced with it | `Game_POE2_UNIDENTIFIED_SKILLS` |

**Vendors** (`Game_POE2_RECORDED_VENDORS`, on; `Poe2Shops`): Renly 53 to 55 lines, Una 22, the classes by their recorded shares, item levels even from three
below to three above the character's, 21 % normal, 78 % magic, 1.1 % rare. At a level-up a line outside the new range goes (24 of 24), another stays with
41 % (62 of 150), a flask with half (23 of 46). From 365 lines at levels 3 to 14; above it and in the later acts the same rules hold, which is ours.
The windows of Una and Renly name no tab (52 windows; the client numbers them "-1-", "-2-", "-3-"), and Buyback comes with the first sale, for which the
window is sent again. A gambler names four (Weapons, Armour, Off-Hands, Jewellery) and Buyback. What a gamble costs was recorded on one visit, at level 2
(35 lines, eight prices by kind); the table GamblePrices is not in the client's files, so these prices hold at every level, which is ours.
Open: the gambler's limited stock, which unique monsters fill up.

### The flight of a drop

On by default (`Game_POE2_DROP_FLIGHT=0` turns it off): the real client has shown it for monster drops; chests, strongboxes, thrown items and the sound were not checked there yet. An item that comes to the ground (monster, chest, strongbox, quest object,
thrown down by the player; gold is the same object) is created with bit 0 of WorldItem's flags. One that lies there when an
area is entered is created without it, as every item before (`WorldItemObjectPoe2`, `InstanceSessionPoe2.DropFlight.cs`). From the
client's code, build 27491293; the component's vtable is `0x14393b7c0`:

| Field, in the reader's order (`+0x98`, `0x142237930`) | Goes to | What it does |
|---|---|---|
| u32, and if it is not 0 one more u32 | `+0x40`; `+0x44`, the end `+0x48` = now + it, bit 31 → `+0x52` | whom the item is reserved for, and for how many ms. The client's own writer (`+0x88`, `0x1422377b0`) sends the first with the time still left, and one 0 once it is over. That the first is a player's id is inferred. We send 0 |
| u8, bit 0 | `+0x50`, and as an argument to `0x142238060` | the item is falling. The writer sets it while `+0x51` is 0, and `+0x51` becomes 1 where the item is put at rest: "has landed" is our name for it |
| u8, bit 1 | `+0x56` | read only in `0x14198f9f0` (at `0x14198fb0b`): with it none of the sounds at the start of the drop |
| u32 | `+0x30` | ItemVisualIdentity HASH16 instead of the item's own; 0: its own |
| the item (`0x1429191d0`) | `+0x28` | |

- **The flight** (`0x142238060`): the client puts the item's model (ItemVisualIdentity AOFile) on the object and plays its
  animation "drop" (`0x143641fb8`), with the bit or without. Without it the animation is moved to its end at once
  (`0x1422383db`), which is the look of an item that lies there. All 651 models with a rig that our item types use have a "drop" clip
  with a "contact" event: 466 ms into 933 ms for an amulet, 533 ms into 1966 ms for gold.
- **The sounds**: at the start `0x14198f9f0` plays the sound of the ItemVisualIdentity row at `+0x3a7`, if it has one (two of these
  sounds also get the stack size / 100 as "drop_treshold"), and the one the item's RenderItem has at `+0xc8`; at the animation event "contact" (hash `0x9b8d`, listener `0x14198f760`) the one
  at `+0x68`. That "contact" is the landing is inferred from the name. Which SoundEffects column each one is was not followed.
  None of them plays without bit 0, with bit 1, for an item the filter hides, with the filter's DisableDropSound, or beside an alert of the filter's own
  (the filter's result, `0x1419903b0`: byte 1, bits 0x10 and 0x20).
- **The filter's alert** (PlayAlertSound, PlayAlertSoundPositional, CustomAlertSound) is played by the item's label, not by WorldItem: the label's
  constructor (`0x140fddf20`) copies bit 0 (`+0x50`) to its `+0x861`, and the filter's style, applied once per label (`0x140ff0750`, `0x140fdfd60`),
  plays the alert only if that is set. A PlayEffect beam does not ask for bit 0 unless it is "Temp". So an item created without the bit
  (`Game_POE2_DROP_FLIGHT=0`, or one that lay there when the area was entered) has its beam and no sound at all. Read in the code of build
  27491293; no limit by distance or time and no condition on the reserved player was found on the way. Measured in the real client (2026-12-27, build 5b9105364, the peak of its sound session): a Divine Orb laid down with the bit 5 of 5
  times at 0.891, without it 0 of 5 above the ambience; all on one place.
- **Several alerts at once**: the client asks for each sound file once a frame (`0x1401949b0` keeps the names in a list, `0x140192d20` empties it), so
  two items with the same alert in one frame give one sound; different alerts all play. No time between two is kept: the filter's bank
  (`Four_ItemFilter.bank`) has no "cooldown" property, which `0x14139fcb0` would ask for, and all its 55 events have 0x7fffffff where the number of
  instances is read (that field's meaning: inferred). 0x200 waiting requests are the limit before new ones are dropped (`0x1413a1df0`).
- **The label mode** at `+0x5b2` of the label manager, in which things within 50 cells share a label, is about dead monsters: it groups by the monster's variety and
  asks for the component Monster (`0x140fe8810`). It is switched on by using one skill (`0x1401e0160`, with the sound "FourSpectreBindShow"; that it is Bind Spectre is inferred).
  Items are never grouped by it; an item gets no label, and so no alert, while it is on.
- **Without risk for odd models**: two models of our item types (WrappedGiftController, WaterGoddessTears; 42 items) have no
  AnimationController. `0x142238060` leaves out the animation and the sounds for them, so they appear as before. Each item has RenderItem
  (`Metadata/Items/Item.it`).
- **An item that the item filter hid** and shows later lies there: `0x14198f5e0` calls `0x142238060` with 0.
- **The place** is the server's. WorldItem's code reads Positioned to place the sounds and nothing in it moves items apart.

### The cells of the drops

Where the client draws the three parts of an item on the ground (build 27491293, read from its code):

- **The filter's beam** (`0x140ff0750`, the label's update for a WorldItem, type hash `0x4084`): the filter's PlayEffect names a row of
  `DropEffects.dat`; `0x140ff1e70` hangs its effect on the item's own model (component AttachedAnimatedObject, map `+0x200`) and
  `0x142092cf0` attaches it with an empty bone name. So it belongs to the object's place and not to a bone that the clip "drop" moves
  (that an empty name means the object itself is inferred).
- **The text** (`0x140fe7bbc`) is anchored at the object's place (Render `+0x138`, else Positioned) and its height. For an NPC or
  another object it can use a bone, for a WorldItem never.
- **Names that cover each other are stacked in a column**, and that is the game's own way: a tester knows it from the official servers.
  The code (build 27491293): the label manager's layouter at `+0x2e8`. Each frame every shown item name is put at its item's place on the
  picture (`0x140fe7a40`) and handed over (`0x1401f7820`); `0x1401f81c0` then gives each a group. A new name that covers another joins its
  group at the nearest free place beside a member (`0x1401f7450`), and groups that meet become one (`0x1401f7f80`). From then on a group
  follows ONE of its items, and the others keep their offsets in pixels: their own places are not looked at again. The offsets are made anew
  only when a name was not shown for a frame or its object went. A group does not come apart when she walks nearer.
- **So names stood metres from their beams** (film of the real client, 2026-12-27, a pack killed from far away and then a jump to it): seen
  from 600 cells three cells are 10 pixels or less, and behind the camera a place is nonsense, as the client does not check the sign of the
  depth (`0x1413cabc0`). Items made there are one heap for good. The server therefore makes an item known within 152 cells
  (`InstanceSessionPoe2.ItemSight.cs`, on unless `Game_POE2_ITEMS_IN_SIGHT=0`), lying if it fell before, and takes it from the client
  again beyond 164. 152 is all the ground a 16:9 picture shows, measured with the real client's camera (131 places of names, middle error
  2 pixels: top corners 150 and 151 cells, sides 94, top 87). *Ours*: the 12 cells between and the 0.25 s she must be near first. The official
  server's distance is not known. On a wider screen an item can appear in the top corners. Not seen in the real client yet.
- **The client moves neither an item nor its beam away from the cell**: with ten and twelve items on one cell, with and without the
  flight, all beams stood on that cell (pictures of the real client, `looks5.py`, 27 December 2026). A single orb, its beam and its name stand together.
  The code agrees: of the component WorldItem only the constructor (`0x142237de0`) rolls anything, a number up to 1023 / 163, so a full
  turn, given to Positioned `+0x454` (`0x1420f3f80`), the angle and not the place. No code found gives it another place, so how far apart
  the official drops lie can only come from the cells the official server sends.

**The official server lays them on one cell** (recorded 28 December 2026, 1.0.1; 41 of 47 sources with two or more items): the items of one source
share a cell and its gold lies on the same cell (11 of 50 heaps) or 2 to 4.5 cells from it. So one beam under a column of names is the game's own look. Bosses, chests and
strongboxes let them fall one after the other, 0.10 to 0.13 s apart (104 of 106 gaps), the best piece last. Built that way: `Game_POE2_DROP_ONE_CELL` and
`Game_POE2_DROPS_IN_TURN`, both on. Not seen in the real client yet.

With `Game_POE2_DROP_ONE_CELL=0`, and always for an item the player throws and for a quest object's (not recorded), the older rule holds. Ten items on one
cell have ten beams in one line under one column of names. Each drop, gold too, therefore gets a cell of its own (`Poe2DropCells`, `InstanceSessionPoe2.DropCells.cs`): the place itself
first (a quest item before all others), then a small scatter of free cells round it to which a straight way is open, near ones first, more
than 2 cells apart; without such room any free one; only in a full room do the rest share the place. Ten drops on open ground lie within
6 cells, and none lies more than 15 away, inside the pickup distance. Their names may still stack: what counts is that each beam, item and the
foot of its name's column belong together.

**These distances are our choice.** The older PoE1 side of this repository
put them on a random ring of 3 to 6 cells, which was its own choice as well. The choice of the cells draws nothing from the random
generator, so what drops for a seed is what dropped before.

## Essence prisons

`Poe2EssencePrisons`, `InstanceSessionPoe2.EssencePrisons.cs`; on unless `Game_POE2_ESSENCES=0`; opened in the real client on 2026-12-27. An area without a pack the server can
make gets none.

| Rule | Value | Source |
|---|---|---|
| Whether an area has one | WorldAreaLeagueChances +0x38 percent, then +0x3c for each further one | client (0x14225cd40, CoreLeagues row 6); at most 3 beside a room's own: ours |
| Prisons a room places | `QuestEssence` of G2_10_2 and G2_6, always there | place and flag (`..._EssenceReward_PickedUp`): client; Lesser Essence of Insulation in G2_10_2: web (Maxroll's Campaign Walkthrough, 1.0); G2_6: no source names it, drawn as any other: ours |
| Which essence | the Essences table's levels and weights | client; that DropLevel and `_4` are paired: inferred |
| How many essences | one | ours: no source has a number |
| Opening it | three clicks (Transitionable 1 to 4: CrackLevel1, CrackLevel2, Shatter) | stages: client (Monolith.ot); three clicks: web (poe2wiki.net/wiki/Essence_encounter) |
| Its monsters | one of the area's packs with one rare monster, which drops the essence | "a single rare monster and several normal minions": web; which pack: ours |
| State | per area instance: emptied when the rare monster dies; left before that, it is whole again | ours |
| The small crystals | up to six `MiniMonolith` 14 to 30 cells from the big one, each with one of the pack's other monsters; they crack with it (`Game_POE2_SMALL_CRYSTALS`, on; needs `essence_prisons.py` run again) | recorded ONCE on the official server, 28 December 2026, 1.0.1 (six of them); how many come otherwise is not known |
| A cold essence's helper | `MonsterEssenceModCold1` comes on the freed rare's cell as the crystal breaks and stays on it; 3.4 s later two orbs 40 to 45 cells round it, half a second apart, and 0.86 s after each thirty shots of cold out of it; gone with the rare (`Game_POE2_ESSENCE_DAEMONS`, on; needs `monster_varieties.py` and `monster_skills.py` run again) | recorded ONCE on the official server, 28 December 2026, 1.0.1 (a Lesser Essence of Ice; the rare died before the second orb's shots); the orbs' places and the count: client tables (GeometryTrigger, GeometryProjectiles). Ours: that it does it again every 3.4 s. The other essences' helpers were not recorded and are not built |
| Component Monolith | at creation u8 corrupted, u16 the variety (HASH16), u8 count, the essences (Essences HASH32), u32 the monster's object id, all little-endian; its update the same without the essences | client (0x141914fd0, 0x1419153a0: its own class, vtable 0x143932a30; the base's readers are empty, and without this data the client ends with "Buffer Underflow") |
| The names over the crystal | with `Game_POE2_ESSENCE_NAMES` (on; no real client has shown them; needs `varietyHashes`, so `essence_prisons.py` run again): the rare monster stands in the crystal from the entry, the crystal's data has its HASH16 and object id. Then its variety's name and the essences are written over it | client (0x140fbb330: no label without a monster of that id) |
| The monster in the crystal | created before it, with `is_hidden_monster` (the mouse passes over it, 0x1401ef0d0) and `monster_inside_monolith`; `this.monster` of Monolith.ot set by `0x2fe`; both stats 0 when the crystal breaks, no second creation | the variable's name: client. The two stats and the variable: recorded once, 28 December 2026, 1.0.1; there the variable is part of the crystal's creation (11 bytes), here a message of its own |

Open: without that switch the monster does not stand in the crystal before it breaks; it has neither the
essence's own modifier (MonsterMod) nor its toughness (`monster_difficulty_tankiness_+%`, meaning not read), and a Vaal Orb on a prison does nothing.

## Shrines

`Poe2Shrines`, `InstanceSessionPoe2.Shrines.cs`; on unless `Game_POE2_SHRINES=0`; a Replenishing Shrine was used in the real client on 2026-12-27, the other effects were not.

| Rule | Value | Source |
|---|---|---|
| Whether an area has one | WorldAreaLeagueChances +0x24 percent, then +0x28 for each further one | client; that they are read so: inferred from the other pairs of that table; at most 3 and the place: ours |
| Which | Shrines rows with a weight in `_4` and no EnableStat: 12 of PoE2's 14 (Gold and Corrupt have 0) | client; that `_4` is the weight: inferred |
| What it gives, how long | BuffTemplates `Buff_StatValues` of Player_ShrineBuffsKey, Duration 45 s; once | client |
| Omen of Answered Prayers | one of the other shrines' effects by the same weights, for the same time | the omen's text; which effect: ours |
| Component Shrine | row and used bit, u8 0, the additional effects' rows, i32 3; an update has one u32 more, who used it | client (creation 0x14198e960 → 0x1421047e0, update 0x14198e400; the i32 is the constructor's value, 0x1421043b0, its meaning is open); that the u32 is the player's object id: inferred |
| Look | `generic_shrine.ao` everywhere: the client chooses it and does not use the `General_shrine.ao` the server names | client (0x1421041a0): ShrineVarieties go by tags that no WorldAreas row carries, else MiscAnimated's GenericShrine |
| Ground | closed within 6 cells, for the player, monsters and shots | client (that model's Hull; its own walk map seen in MapOverlook); 12 open cells to each side of its place: ours |

Open: the meteors, bolts and shards of the Meteoric, Tempest and Freezing Shrine, the Gloom Shrine's explosions, the monsters a shrine strengthens
(Monster_ShrineBuffsKey), and the map modifiers about shrines.

## Strongboxes

`Poe2Strongboxes`, `InstanceSessionPoe2.Strongboxes.cs`; `Game_POE2_STRONGBOXES=0` turns them off. Seen in the real client on
2026-12-27 (a Researcher's Strongbox in G3_9): name and modifiers, five packs of guards one after the other, the lid open and the items out as
the last guard dies, still open on a second visit. That box said
"Guarded by 3 packs of Monsters" (its own) and "Guarded by 2 packs of Magic Monsters" (its modifier Intimidating): five packs, 18 guards,
and all came. On another box the line "Guarded by 4 packs" stood twice: its own packs and those of the modifier Crowded have the same
text, and both come. Chests
(`Game_POE2_CHESTS=1`) need not be on. `Game_POE2_STRONGBOX_WALLS` (on) makes a box a wall, opened or not: the client gets its
blockage as on, the server closes the same cells of its walk map. *Read*: Strongbox.ot `start_blocked = true`, the client lays the model's
`Hull` when the blockage is on (`0x142235dc0`). *Inferred*: that the official server sends it as on. Not seen in the real client.

| Rule | Value | Source |
|---|---|---|
| Whether an area has one | WorldAreaLeagueChances +0x5c percent, then +0x60 for each further one (Act 1 from the Cemetery of the Eternals) | client (0x14225cd40, CoreLeagues row 1); at most 3: ours |
| Which kind | Strongboxes SpawnWeight among those of the area level (Chests MinLevel, MaxLevel) | client; the Expedition's variants are left out |
| Packs of guards | 3-5, 5-7, 7-9 by level, plus the modifiers' (magic, rare) | client (number_of_packs_to_summon and the modifiers' stats) |
| Which packs | a group of StrongboxPacks for the box, each of its rows as likely | rows and members: client; the group and the likelihood: ours (`PickGroup`). All 13 groups only with `Game_POE2_BOSSES=1`, else 10; left out for want of an attack: `LeagueAbyss/Pit/Cocoons2Abyss_legs_inheritStrongbox` |
| Which group | the area's row in ContentCultures, whose last number is the group, by the weights in WorldAreas (`Game_POE2_STRONGBOX_CULTURE`; `strongboxes.json`, `guards`) | client; three of three recorded boxes, all in areas of the Ezomyte culture, agree. That the number means this group is read from the match |
| Model | the kind's own; the cultures' (StrongboxVarieties) are not used | ours: no link between an area and a culture was found in the area table or the layout files read |
| Its rarity | WorldAreaLeagueChances `_4` as weights of normal, magic, rare; the fourth is not drawn | inferred: no read of it found |
| Its modifiers | 1-2 when magic, 4-6 when rare, fewer where the pool has no more; by weight and tag among those whose every stat the server carries out (`Mod.Works`): quantity, rarity, item level, identified, runes, more packs | pool: client; the numbers are an item's (Rarity.datc64): inferred |
| Number of items | Strongboxes `_2` (5, 7, Large 12) x the quantity modifier | inferred: public pages name no number; the text says a Large one holds more |
| What they are | Researcher's currency, Cartographer's waystones, Blacksmith's weapons, Armourer's armour, Arcane caster weapons and foci, Jeweller's rings and amulets | the first two: client (KeywordPopups); the others by their name and tag: inferred |
| Rarity a kind adds | its chest_hidden_item_rarity_+% against the plain Strongbox's of the level (Ornate +100 %) | inferred |
| Place, and where the guards appear | open ground 60 cells from the ways in; 14 cells round the box, 10 or more from the player | ours |
| Waves | the first pack 0.4 s after the box's effect, the next 0.8 to 1.3 s apart whatever was killed, 20 to 70 cells from the box; the items 0.1 s apart from the last guard's death on (`Game_POE2_STRONGBOX_TIMER`, on) | recorded on the official server, 28 December 2026, 1.0.1: three boxes, twelve packs |
| Items up to level 13 | three, two, and one with gold (three boxes) instead of the kind's number | the same recording |
| Waves with `Game_POE2_STRONGBOX_TIMER=0` | the first pack 2 s after the click, the next when 2 guards or fewer are left, only while the player lives and is within 80 cells | one after another: from a tester, who knows the official game; the 2 s: web (allthings.how/path-of-exile-2-strongboxes); when the next one comes, and the player's part: ours |
| State | per area instance (`Poe2Strongboxes.State`): opened once, guards killed stay dead after a death or on another visit, the items wait for the player | ours; KeywordPopups: "can be opened a single time" |

**Currency on a closed box** (C→S 0x92, `Poe2Strongboxes.Use`). Which ones, and on which rarity, are the client's checks of a use on an
object: 0x142155e90 (a strongbox, not open, not locked, identified) and its callers, registered from 0x14003e5f0 on under the actions' names.

| Currency | Box | Does |
|---|---|---|
| Orb of Transmutation, Augmentation, Regal Orb, Exalted Orb (Greater, Perfect too) | normal; magic; magic; rare | one modifier more, of the orb's minimum level. The server carries out four families of the boxes' modifiers and a rare box has them all, so an Exalted Orb is refused until one was removed |
| Orb of Alchemy | normal or magic | rare with 4 new ones |
| Chaos Orb | rare | one out, one in |
| Orb of Annulment | magic or rare | one out |
| Divine Orb | magic or rare | the values again |
| Scroll of Wisdom | unidentified | refused: the server's boxes are identified |
| Vaal Orb | any | refused: the client lets it be used, what it does to a box has no source |
| Cryptic Key | not open, once per box | opens it, and it can be opened once more |

An Orb of Chance, the qualities and sockets have no such check: the client refuses them. The client's list also has actions of items that
are not obtainable or not looked at here (alteration, scouring, `add_strongbox_quality`): refused. The rarities are the client's; what an
orb does is its text's, with the numbers and the pool of a rolled box (inferred). Omens for orbs are not spent on a box (ours). The box is removed and created again
under its id, since how the client takes new modifiers on an object it has was not found. The packs a modifier may add are drawn
with the area, also for a box without one (`Placed.Drawn`), so an orb changes only which of them come.

**The additional opening** (Cryptic Key; an active Omen of Secret Compartments at the click, once per box and not both). The texts say
only that it can be opened again. Inferred: the same guards and new items. Ours: it closes 2 s after the items.

The messages: a click sets the StateMachine's `started` (0x2f9), the end sends the chest's opening (0x1e4) and `opened`. The guards are made
with the area and kept back, as an arena test's; opening only creates their objects.

## Per currency

Status: **data** = the rule is the client's; **web** = from the web, labelled; **ours** = no source; **tests** = unit
tests only (nothing of this is seen live). Every rule refuses mirrored items and, with `Game_POE2_CRAFTING_RULES`,
sanctified ones (augments apart: SoulCores.CanSocketInCorruptedSanctified); a refusal spends nothing.

**Omens** are the types with the Toggleable component. A right click (`0x70`) flips it and the item is sent again: the
component is one u8, 1 for active (1.0 client: read `0x142b5fc20`, write `0x14211d3f0`). The state is saved, counts in the
main inventory only, and a use takes one omen; the rest of the stack is then inactive (ours).

**Minimum Modifier Level** (Greater / Perfect Transmutation and Augmentation 44 / 70, Regal, Exalted and Chaos 35 / 50).
KeywordPopups `BetterCurrencyMinimumLevel` (build 27491293): "Added random Modifiers are at least this level or higher, except
if a specific Modifier type would be excluded entirely from being able to roll. Currency with a Minimum Modifier Level cannot
be used on items with an item level below the Minimum Modifier Level." So such an item refuses the orb, and nothing is drawn,
removed or used up. Of a modifier (ModType, per kind) whose tiers are all below the level, the best tier the item can have
stays, all of them on a tie: **which tier stays is inferred**, the same rule as at the Well of Souls. Weights are unchanged, and
a modifier the item cannot have (family, tags, item level, omen) does not come back. Example: Straw Sandals of item level 82
have six prefixes for a Perfect Orb of Transmutation, not two. Tests: `CraftingTierFloorPoe2Tests`.

**Modifier flags**: the u8 after a modifier's hash (1.0 client: read `0x142b4c130`) has bit 0 for a revealed desecrated
modifier and bit 1 for a crafted one. Both are sent and saved. An item holds one crafted modifier (KeywordPopups); a further
essence or distilled emotion is refused, as in the client (`0x1422e79d0`), unless an augment has
`local_can_have_additional_crafted_mods`. Modifiers crafted before the flag was saved count as ordinary ones.

| Currency | Rule on the server | Source | Status |
|---|---|---|---|
| Orb of Transmutation (+ Greater 44 / Perfect 70) | normal → magic, 1 mod of either kind; the tier's minimum level as below | CurrencyItems, TieredCurrency | data, tests, wave 39 live |
| Orb of Augmentation (+ 44 / 70) | magic with an open kind → 1 more | CurrencyItems, TieredCurrency | data, tests |
| Regal Orb (+ 35 / 50) | magic → rare, mods kept, 1 added, new name; Coronation omens | CurrencyItems | data, tests |
| Exalted Orb (+ 35 / 50) | rare → 1 more; Greater / Sinistral / Dextral / Homogenising Exaltation (Homogenising, the Regal Orb's too: one that shares a tag of Mods.ImplicitTags with a modifier on the item, else refused) | CurrencyItems; web:poe2wiki.net/wiki/Omen_of_Homogenising_Exaltation | data, tests |
| Chaos Orb (+ 35 / 50) | rare: remove 1 (never fractured), add 1; Whittling, Erasure omens | CurrencyItems | data, tests |
| Orb of Alchemy | normal / magic → rare with **2 prefixes + 2 suffixes**; Sinistral / Dextral Alchemy: the kind's maximum, the rest of four of the other | CurrencyItems; web:poe2wiki.net/wiki/Rarity ("2 prefixes and 2 suffixes") | **changed**, tests |
| Orb of Annulment | magic / rare: remove 1 (Greater: 2, Sinistral / Dextral, **Omen of Light: only desecrated mods**) | CurrencyItems | data + web (Light), tests |
| Divine Orb | **implicit and explicit** values rerolled (not fractured); **uniques by their table's ranges**; Omen of the Blessed: implicits only; **Omen of Sanctification**: on a rare, each mod × 0.78–1.22 rounded up (a stat that does not scale unchanged: inferred), item Sanctified | CurrencyItems; web:poe2wiki.net/wiki/Divine_Orb, /Sanctified | **changed**, tests; Sanctified is the Mods component's flag bit 6, mirrored its bit 0 (client `0x1429070d0`) |
| Blessed Orb, Sacred Orb | implicit values / the armour's base roll | CurrencyItems | data, tests |
| Orb of Alteration, Orb of Scouring, Blessed, Sacred | rows of CurrencyItems, but not in CurrencyExchange, the game's list of what exists in 1.0; nothing drops them | CurrencyItems, CurrencyExchange | data, tests |
| Vaal Orb | see "Corruption" below | CurrencyItems; web:poe2wiki.net/wiki/Corrupted | **changed**, tests |
| Orb of Chance | normal, identified, unworn item of a **Chanceableitemclasses** class (36), not fractured, whose base has a unique → that unique (at the item's level) or the item is gone; a base without a unique is refused (web, not client: the client looks at the item class only, `0x14214f860`, so it lets the player try; the orb is kept and no answer is sent, as for every refused use); Omen of Chance keeps the item and is spent by the next orb, whatever comes (the second half inferred from "your next Orb of Chance"); **Omen of the Ancients**: a random unique of the class. The unique keeps the item's sockets and quality; with the Omen of the Ancients they are lost (web:iggm.com/news/poe-2-orb-of-chance-farming-trading-gambling). Ours: what is in the sockets and the base's implicit values stay too, and the omen (as the Vaal Cultivation Orb) refuses an item with a jewel in it | Chanceableitemclasses; the client's check (`currency_actions.py transmute_to_unique`); web:poe2wiki.net/wiki/Omen_of_the_Ancients | data + web, tests; **the success odds are open**: 50 % is ours |
| Fracturing Orb | rare with ≥ 4 **fracturable** (non-desecrated) mods, none fractured: one of them locked | CurrencyItems, KeywordPopups, client `0x142151b70`; the wiki counts desecrated ones towards the four: the client wins | data, tests |
| Mirror of Kalandra | mirrored copy of a non-unique; **refuses corrupted**; a Bejewelled copy keeps its jewels, and none goes in or out (inferred from "Mirrored copies cannot be modified"); ours: supports of its skill are not copied | CurrencyItems; web:poe2wiki.net/wiki/Mirror_of_Kalandra | tests |
| Hinekora's Lock | the next currency's result shown and kept, until the item changes ([rules](poe2-crafting-systems.md#hinekoras-lock)) | web:poe2wiki.net/wiki/Hinekora's_Lock; client `0x142155950` | tests |
| Artificer's Orb | an augment socket on a martial weapon, wand, staff or armour, up to 2 (body armour, two-handed) / 1 | CurrencyItems, the .it Sockets | data, tests. The wiki adds sceptres; the client's text does not name them: the client wins |
| Whetstone, Scrap, Etcher, Bauble | +5 to +1 quality by the item's level (the numbers are below), up to 20 or what the item's `local_maximum_quality_is_%` / `local_maximum_quality_+` say (client `0x14214a550`) | web: the amount falls with item level (web:poe2wiki.net/wiki/Quality) | the amount is **unconfirmed** |
| Gemcutter's Prism | **+5 quality on a skill gem**, up to 20, in the bag or the skill panel, where the skill has it at once; support gems refused | web:poe2wiki.net/wiki/Gemcutter's_Prism (0.1.0c) | web, tests |
| Lesser / Greater / Perfect Jeweller's Orb | a skill gem's support sockets to 3 / 4 / 5; like the Gemcutter's Prism on a gem in the bag or in its skill slot (the request then names the skill slots' inventory) | CurrencyItems | data, tests |
| Essences (Lesser / normal / Greater) | magic → rare + the class's EssenceMods mod; an "outcomes" row picks **by OutcomeModWeights, else among the outcomes the base can roll by their spawn weights** (ours for the latter) | EssenceMods | data, tests |
| Perfect / Corrupted essences, alloys | rare: remove 1 (Crystallisation omens), add the mod; the Breach's is fractured; the Abyss's is refused on a desecrated item | EssenceMods, CurrencyItems, client `0x14214e3e0` | data, tests; special rows (notable) refused |
| Runes, soul cores, idols | into the clicked socket (1.0 wire `0x3e`), replacing the augment there; with `0x8f`, into the first empty augment socket the SoulCoreStats rows allow (a category's classes, or its `_3`: 0 martial weapons, 5 armour), else in place of the one augment that is not socket-bound; `CanSocketInCorruptedSanctified` for corrupted and sanctified items | SoulCores, SoulCoreStatCategories, ClientStrings ("can be replaced by other Augment items") | data, tests; several filled sockets: refused, `0x8f` does not name one |
| **Abyss bones** (Gnawed / Preserved / Ancient Jawbone, Rib, Collarbone; Preserved Cranium) | rare item of the row's classes, item level ≤ MaximumItemLevel (Gnawed 64), no desecrated mod yet → an unrevealed VeiledPrefix / VeiledSuffix in an open slot, on a full item in place of a random mod, and always in place of the Mark of the Abyssal Lord (same kind; its "higher tier" is not known); Ancient: MinimumModLevel 40 kept for the reveal; Necromancy omens pick the kind; Sovereign / Liege / Blackblooded (only the bones with AbyssBenchTicketTypes `_7`, weapons and jewellery) set `veiled_mod_type` 1 / 2 / 3 (Ulaman / Amanamu / Kurgal); Putrefaction: every mod but the fractured ones becomes unrevealed (up to 6) and the item is corrupted | AbyssBenchTicketTypes, Mods, KeywordPopups; web:poe2wiki.net/wiki/Desecrated_modifier, /Omen_of_Putrefaction, /Omen_of_the_Sovereign | **new**, tests |
| Reveal (Well of Souls) | `Poe2Crafting.Reveal`: 3 options of the placeholder's kind, distinct families, item level and the bone's minimum (a type's best tier kept), regular affixes by weight plus at least one desecration-exclusive (Domain 28) from item level 65 (jewels always), the lich's own mods only when marked; seeded by `veiled_mod_seed`; `Revealed` puts the choice in | web:poe2wiki.net/wiki/Desecrated_modifier, /Ancient_Jawbone | **new**, tests; wired to the Well of Souls (1.0), Abyssal Echoes gives one reroll |
| **Fluxes** (Blazing, Chilling, Crackling, Void) | **one random** (0.5.5 profile: every) explicit resistance mod of the other elements (hybrids and maximum resistances included, chaos never a source, all-resistance and minion rows not) becomes the same row of the target element (Ids with the element swapped), its value rerolled; fractured mods stay | CurrencyItems; web:poe2wiki.net/wiki/Blazing_Flux | **new**, tests |
| **Thaumaturgic Fluxes** (level 1 to 20) | a skill gem with the tag `runeforged` (27 skill gems; the 9 supports with it are refused) below the flux's level goes to it, in the bag or the skill panel; a corrupted one too. A gem granted by the ascendancy is refused: its level follows the character's (ours) | KalguuranGemLevelCurrency, client `0x142150bd0` | tests |
| **Distilled emotions** | rare jewel of the emotion's kind (basic or Time-Lost): a random mod makes room for LiquidEmotionOutcomes' mod for the jewel kind; Potent Liquid Contempt's is fractured (refused beside a fractured one) and raises the prefix or suffix limit by 1 | LiquidEmotionOutcomes, CurrencyItems, client `0x14214e9c0` | **new**, tests |
| Catalysts | quality of the catalyst's kind (AlternateQualityTypes) on its classes, up to the same highest quality; another kind starts again; each implicit and explicit modifier with the kind's tag × (1 + quality %), truncated. Sent as the magic properties' flag bit 9, u8 AlternateQualityTypes row, u8 amount (read `0x1429289a0`). The amount per use follows the other quality currencies (ours) | AlternateQualityTypes, ModEffectStats; web:poe2wiki.net/wiki/Catalyst | tests; the amount is **unconfirmed** |
| Omen of Catalysing Exaltation | the Exalted Orb takes all catalyst quality; modifiers with its tag weigh ×5 at 20 %, ×7.5 at 40 % (in between: linear, ours) | web:poe2wiki.net/wiki/Omen_of_Catalysing_Exaltation | web, tests |
| Atziri's Temple currencies | see "Temple" below | — | — |
| Recombinator | not in this client (no CurrencyItems or bench; the wiki marks it historical) | web:poe2wiki.net/wiki/Recombinator | n/a |

### Corruption (Vaal Orb, `Poe2Crafting.Corrupt`)

"The odds of each effect seem to be all equally likely" (web:poe2wiki.net/wiki/Corrupted); with the Omen of Corruption
an outcome that changes nothing is drawn again ("will always result in change", CurrencyItems 1.0):

| Item | Outcomes |
|---|---|
| A belt with the Essence of Insanity's modifier ("On Corruption, Item gains two Enchantments") | two corruption enchantments of different families and nothing else (inferred from the stat's name `local_force_corruption_outcome_two_enchants`; ours: an enchantment it has stays, and an active Omen of Corruption is spent) |
| Non-unique equipment | no change; reroll up to three mods into new ones (ours: min(3, unfractured explicits)); a corruption enchantment (Mods GenerationType 5); a socket on a weapon / armour past the limit, at most the item's cells (jewellery and bejewelled swords: no change); **wands and staves: quality −10..+10 instead of the socket** (web:maxroll.gg/poe2/resources/corruption-outcomes) |
| Unique equipment | no change; each explicit × 0.78–1.22, `trunc(v + 0.5)`, a stat with `Stats.IsScalable` false unchanged (web, 1.0.0 patch notes; `unscalable` in crafting.json); an enchantment; a socket |
| Non-unique jewel | no change; reroll up to three; an enchantment; add or remove a mod (past 2 + 2) |
| Unique jewel | no change; an enchantment; the magnitude; no change |
| Flask, charm | quality −10..+10 (ours: uniform), 0 to 23 |
| Waystone | no change; a tier up or down with new modifiers (1 to 16); every modifier of one kind; on a rare one 0 to 4 more, at most 8 (web:maxroll.gg/poe2/resources/corruption-outcomes, /rolling-waystones-and-precursor-tablets, web:poe2wiki.net/wiki/Waystone) |
| Skill gem | no change; its level ±1 (the SkillGem component's own i32 at +0x34, so it stays through an upgrade; client `0x14290adc0`); a support socket ±1 (1 to 5); quality −10..+10, 0 to 23. Support gems, and gems holding supports, are refused |

An item that "Can be modified while Corrupted" (`local_item_allow_modification_while_corrupted`: Glimpse of Chaos) takes a Vaal Orb again and
again: the client's check of the orb (`0x14214ed90`, build 27491293) asks for corruption only through `0x142916b20`, which passes such an
item. That the live server answers the same way is inferred. The Orbs of Sacrifice, the Architect's Orb and the Vaal Siphoner ask for the
true flag (`0x142152790`, `0x142b978f0`, `0x142153900`) and take it when it is corrupted. The Scroll of Wisdom's check (`0x14214d6b0`) asks for
modifiers and an item not identified yet, and nothing about corruption: a corrupted item (Prospero's Coins) is identified. Tests:
`CraftingPlacesPoe2Tests`.

A value of 1 never drops to 0 (0.2.0). Wave 72's Divine-style reroll is gone (`Game_POE2_CRAFTING_RULES=0` brings it
back).

### Where the item lies

- Worn: the client refuses a Vaal Orb, an Orb of Chance and the like on what is equipped, and its checks take the passive tree's jewels
  (Inventories row 23) for equipped too. The Assassin's coins go by the same rule here (ours).
- A Map tab's page, a Unique tab's cell and a tab's slot for one item do not hold every result: a waystone of another tier (Vaal Orb), another
  unique (Vaal Cultivation Orb), a tablet of another kind (Ancient Infuser). **Ours**: the new item goes into the main inventory, in the same
  save, and without room there for every outcome the use is refused before anything is drawn. The client's checks that were read do not
  ask where the item lies; what the live server does is not known.

### Waystones and tablets (`Poe2Crafting.Waystones.cs`)

Both take the orbs like any item, with the modifiers of their own domain (Mods.Domain 6 and 36, in mods.json with equal
estimated weights: no source has them). A rare waystone has up to 3 + 3, a tablet is magic at most (below).
ItemClasses decides the rest: a waystone can be corrupted and fractured, a tablet neither. The Omens of Chaotic Rarity,
Quantity, Monsters and Effectiveness let the next Chaos Orb replace every modifier of a waystone by ones without the tag
`map_item_rarity`, `map_pack_size`, `map_monster_rarity` or `map_monster_potency`. Not done: rare tablets, since
Regal, Alchemy, Exalted and Chaos Orbs need an Atlas passive there and the server has no Atlas passives. The client's check
(`0x14214c0f1`) looks up CurrencyPerItemClassConditions' number in a bit set of the player (+0x268): 4232 for Regal and Chaos Orbs, 4233
for Exalted Orbs and Alchemy, 5029 for none. Two passives have the stat `dummy_display_tablets_can_be_rare_and_have_+1_mod`: Reverse
Transcription (graph 28843) and Partial Translation (23821); which sets which bit is not found.

### Temple (`Poe2Crafting.Temple.cs`)

Targets are the 1.0 client's checks (`scripts/re/poe2/currency_actions.py`), odds the web's.

| Currency | Rule | Source of the odds |
|---|---|---|
| Architect's Orb | unworn equipment or jewel corrupted once: 50 % a second enchantment of another group (twice corrupted: the Base's flag bit 6), else gone | web:poe2wiki.net/wiki/Architect's_Orb |
| Crystallised Corruption | the same for a skill gem in the bag: 50 % gone, else an outcome other than its first; which of the rest: as likely (inferred from the Vaal Orb) | web:maxroll.gg/poe2/resources/corruption-outcomes |
| Vaal infusers | an item of the kind at its highest quality or up to 9 above: +1 or +2, or corrupted; half and half is ours | web: the same page names the outcomes, not the odds |
| Orbs of Sacrifice | unworn rare corrupted item of the classes: one enchantment `Corruption…` becomes `CorruptionUpgrade…` with new values, a random unfractured modifier goes | none needed (CurrencyItems) |
| Orb of Extraction | equipment is gone, its augments that are not socket-bound come back | none needed (CurrencyItems) |

### Shards and the omens without a currency

A full stack of shards in the main inventory becomes the item CurrencyItems' FullStack names (31 shards, `shards` in
crafting.json; `ShardsTick`), and so does one in a stash or guild tab (the guild's once it was opened). In a slotted tab the orb goes to its
own slot, or stays a stack of shards when that slot is full; Breach Splinters stay as they are there, since the Currency tab stacks
5000 of them (CurrencyItems' CurrencyTab_StackSize; the shards' is 0). An inventory or tab is looked through once after each change of it,
0.3 s later (`ShardsSettleSeconds`, ours): with the orb sent in the same frame as the full stack the client kept drawing the ten shards
in a free cell (live 2026-12-29).

| Omen (`InstanceSessionPoe2.Omens.cs`) | Acts and is spent |
|---|---|
| Resurgence, Refreshment | when the life falls to Low Life: life, mana and energy shield full; flask and charm charges full |
| Amelioration | on a death that costs experience: a quarter of the loss stays |
| Gambling | on a purchase from a gamble tab: half the time free and the omen stays, else paid and spent |

Core Destabiliser, Ancient Infuser and Vaal Cultivation Orb take what the client takes (`0x1421523a0`, `0x1421520e0` with `0x142b978f0`,
`0x1421524e0`) and give the outcomes the web lists; their odds are ours. A Vaal Unique is one with a modifier of
Incursion2MutatedUniqueModsClient's OriginalMods (`0x142b97aa0`, 109 of 515 uniques); the Cultivation Orb refuses it, because the
client does not say which of the 257 UniqueMutatedVaal modifiers a unique may get. The new unique may have another size: it takes the
old place when it fits, else the first free one, else nothing happens. A Core Destabiliser is refused when any of the cores it could
bring would find no room, not only the drawn one: a refusal then tells nothing about the draw (ours).

**Vaal Siphoner** (`Poe2Crafting.Siphoner.cs`, `InstanceSessionPoe2.Siphoner.cs`), read from the client:

- Target: a rare, identified, corrupted ring or amulet (`0x142153900`, `0x142153c80`); a second one starts again (ClientStrings IncubationItemWarning).
- Kills: the Incubators row's per cent (100) of IncubatorBaseRequiredKillsPerLevel, 180 at level 1 to 8000 from 83 (`0x142907790`).
- Monsters count from the siphoner's level - 10, between 1 and GameConstants EndgameStartLevel, 65 (`0x1424fefa0`).
- The item carries it behind the Mods component's flag bit 5: u16 HASH32, u16 kills, u8 level (`0x1429070d0`). The client counts by
  itself from `0xe4`, so the item is sent again only when it is complete.
- Complete (KeywordPopups VaalSiphoner): a random modifier falls a tier, each value of the others is rolled between itself and 10 %
  above its maximum.

Ours: the level is the item's; only explicit modifiers take part, fractured ones do not; one without a lower tier never falls, and
when none has one nothing falls; the 10 % without its fraction. Inferred: only worn items count (the inventory flag +0x149 is not read).

## Benches

The windows, messages, objects and rules of every bench are in [poe2-crafting-systems.md](poe2-crafting-systems.md)
(`Game_POE2_BENCHES`, on by default on 1.0).

- **Salvage Bench** (`Poe2Benches.Salvage`): one quality currency per 5 % quality plus a chance for the rest, one
  Artificer's Shard per socket, augments lost, gems and jewellery refused (web:poe2wiki.net/wiki/Salvage_Bench); the chance for
  the rest is ours (remainder / 5).
- **Forgemaster's Bench** (three to one), **Well of Souls**, the league's **Reforging Bench**, **Gem Reshaping**: `Poe2Crafting.Benches.cs`,
  `InstanceSessionPoe2.Reforging.cs`.
- **Recombinator**: not in this client. Its Omen of Recombination (`OmenRecombination`) is an item type here, but the currency exchange does not
  list it, so it is not a row of the currency list, and nothing could spend it.

## What the hands hold and the quiver (build 27491293)

**Wearing it.** The client asks the character, not the bow: its stats `main_hand_wieldable_type` (17233) and
`off_hand_wieldable_type` (17234), a WieldableClasses row per hand (0 Unarmed, 6 Bow, 11 Quiver), read from the stat
list of each weapon set (0x40, 0x41). They are not virtual, so the client never works them out. The check of what the
character can use (0x14210b480) strikes out every set whose main hand is not 6 for a quiver (0x14210bd0e). Without the
stats every quiver was red and the client sent no request to put it on (traced live 2026-12-25: 0 for both sets with a
bow worn). `Poe2Equipment.WieldableStats` gives them; they go out at the creation (`PlayerObjectPoe2.WeaponSetStats`)
and with every update of the sheet, each set's in its own list and the active set's in the general list too.

Other client code that reads them, from the code only (none of it checked on screen):

| Function | What it does with them |
|---|---|
| 0x14181ec00, 0x141939a30 | beam effects at `R_Weapon` / `L_Weapon` / `blade` for a martial main hand (table 0x14342f098) |
| 0x141a6acd0 | an effect at the wrist bones, by both hands' types |
| 0x141b2ee80, 0x141b2fbc0 | effect packs: armed or unarmed |
| 0x141e74b30 | the bone of an attack's effect: `blade`, or the forearm for an empty hand |
| 0x141cadc50, 0x141dd7780 | an action's mode 3 with a spear (17) |
| 0x141eefee0, 0x141ef0830 | an action's choice from the martial table |
| 0x141fa6740 | an action's choice with a one-hand (3) or two-hand (8) sword |
| 0x14229cab0 | with both hands empty: the unarmed weapon requirement, Facebreaker's mace attacks (0x6274) |
| 0x1423dc1f0 | the off hand's class for a skill's weapon requirement |

**On the back.** The model's visual slots are named at 0x14342eaa0: MainHand 0, OffHand 1, the second set's 2 and 3, and
the quivers' own, Quiver 11, Quiver2 12, Quiver3 13. The slot gives the bone (0x1418dcda0): 1 is `L_Weapon`, the hand that
holds the bow, 11 to 13 are `Back`. Sent in slot 1, as the inventory's own visual slot says, the quiver hung in the bow
hand. `Poe2QuiverLooks.Place` does what the client's function that dresses a model from inventories does (0x142b85980):
the quiver goes to 11 (set II: 12); the off hand's slot beside a bow holds an arrow (type 0x79, sheath 0xb), its art from
ArrowSpearOverrides by the look the quiver shows, else the bow's, else the first row's; a bow without a quiver gets the
default one (type 0x7d, 0x328b, sheath 0xc). It runs after the cosmetics (a quiver wears the Offhand Weapon Skin), for
the character screen, the creation, the 0x2f9 after a change, and so for the player's copies (Mirage, Reflection), which
take the player's records. An update empties the slots that no longer show anything. Monsters are apart
(`Poe2MonsterWeapons`: 0x1421e4660 gives them the arrow itself). The Actor's off-hand type in 0x324 stays the quiver's (21);
whether the client wants the arrow's there is open. The placing has not been seen live yet.

**One hand record per weapon set.** The Actor's three records of S→C 0x324 (`+0x2e0`, stride 0x28: main hand type, off hand
type, stance name) are set I's, set II's and a third set's, by number. The client indexes them with the active set of the
Stats component (`+0x168`: 0x141c60993, 0x141afa824, 0x14221f859, 0x142214355), goes over the sets (0x141c61b80),
and asks for a skill set by set (0x140bf9270, all three for the skill button 0x140bf92e0). A skill's source byte (`+0xdc`) names
the same number in its low six bits: the hand record (0x1423e27ba) and the set's stat list, `0x40 | n` (0x142574f00). So a skill
used with set II has the source 0x41 (`Poe2StartingSkills.WeaponSetSource`), and a swap sends every such skill again.
Until 2026-12-25 the records went out as "hands in use, set I, set II" with every skill on 0x40: with set II active the client
judged skills by set I's hands, so a mace's or spear's own attack was grey ("[Not enough mana]", the text of a failed weapon
check) and never requested (live 2026-12-25). Spells have no weapon requirement and worked. The fix has not been seen live yet.

## Switch

`Game_POE2_CRAFTING_RULES` (on; `0` restores wave 72's Alchemy, Divine, Vaal and Chance rules and refuses bones,
fluxes and distilled emotions). The rare mod-count weights and the Gemcutter's +5 are not behind it (values, not rules).

## Numbers without a source in the client

All of them are in `Poe2Crafting.Numbers.cs`. "web" is a published number, "ours" one that nobody has published.

| Number | Value | Source |
|---|---|---|
| Quality per use of Whetstone, Scrap, Etcher, Bauble and the catalysts | by item level: 5 to 30, 4 to 35, 3 to 43, 2 to 60, 1 above | web for the points: 4 to 10 uses for item level 30 to 60 and about 20 at 82 (poecurrency.com, 2026-12-21), 8 to 9 around 50 and 20 above 80 (iggm.com, 2026-12-23); the steps between, and 61 to 80, are ours. An older source (stratlore, not confirmed) has 5 for every catalyst |
| Quality per Gemcutter's Prism | 5 | web:poe2wiki.net/wiki/Gemcutter's_Prism |
| Orb of Chance gives the unique | 50 % | ours; "more likely to be destroyed than not" (kervangg.com) names no number |
| Second corruption destroys the item | 50 % | web:maxroll.gg/poe2/resources/corruption-outcomes |
| An infuser corrupts instead of adding quality | 50 % | ours; the web names both outcomes only |
| Most quality an item has of its own | 50 % | web, GGG's 1.0.0 patch notes ("The hard cap on item quality is now 50% (previously 40%)", quoted by maxroll.gg); the client's check has no limit |
| More uses by the Ancient Infuser | 1 to 10 | web ("up to 10"); that each is as likely is ours |
| Core Destabiliser, Ancient Infuser: the four outcomes | a quarter each | ours; "not established" (vhpg.com) |
| Vaal Siphoner's level | the item's level | ours; the client only reads the byte |

## Experiments (off, not measured)

- `Game_POE2_EXPERIMENTAL_WEIGHTS=1`: 102 other numbers for guessed weights (`scripts/re/poe2/mod-experiments.json`): 44 from a
  community sheet of the influence modifiers, without its sample; 58 of Craft of Exile by way of another project, for a newer
  client. They stay marked as guesses, and a weight that was measured since stops the load.
- `Game_POE2_EXPERIMENTAL_SCEPTRES=1`: PuppetMasterChance1 and 2 can come on sceptres (2 modifiers on 16 bases). poe2db's page
  lists them; the client's own rows say `scepter`, a tag no item has. Which one the official server goes by is not known.
- `Game_POE2_EXPERIMENTAL_REVEALS=1`: bones used from then on give unrevealed modifiers whose options at the Well of Souls come by
  the bone's own numbers (AbyssBenchTicketTypes _3 as the count of certain exclusive options, _6 as the chance of each further
  one; Preserved and Ancient bones 1 and 8 %). It fits 200 counted reveals on one bow; other weapons, armour and jewellery are
  inferred. Jewels, waystones, lich omens and the Breach bone keep the usual draw: nothing is known about them.

Each unrevealed modifier remembers its bone and which draw was in force (`SavedMod.Veil`, never sent to the client), switch or
not. So the switch never changes options a player has seen, and the minimum level is that of the modifier's own bone, not the
highest one the item ever took. A modifier from an older save has neither and keeps the usual draw and the item's level.

## Generators to rerun

Essence prisons: `essence_prisons.py` (essence-prisons.json).

Shrines: `shrines.py` (shrines.json).

Strongboxes: `strongboxes.py`, `chests.py`, `POE2_STRONGBOX=1 monster_varieties.py` (monster-varieties-strongbox.json, monster-packs-strongbox.json),
then the scripts that add to the varieties: `monster_weapons.py`, `monster_skills.py`, `monster_hit_types.py`, `monster_emerge.py`, `monster_set_stats.py`,
`monster_tags.py`, `monster_mods.py`, `animation_clips.py`.

`python scripts/re/poe2/mods.py` (essence OutcomeMods, `veiled`, `liquid`, forgemark placeholders, waystone, tablet and relic modifiers) and `python scripts/re/poe2/crafting.py`
(outcome weights, chanceable, abyssBones, liquidEmotions, catalysts, shards, fractures, the runes' group / corrupted / bound, threeToOne, forgemarks, uncutGold, corruptible, vaalUniqueMods, tablets, the augments' limits). Both take `--out DIR` to write elsewhere first.
`python scripts/re/poe2/arrow_looks.py` writes `arrow-looks.json` (the arrow beside a bow; without it no arrow is shown; `rows`: the arrow a Lightning Rod is drawn as, without them the quiver's base type's).
Without the rerun the old files still load: bones, fluxes and emotions are refused, Chance falls back to equipment.

## Open

- The Orb of Chance's success odds: no source has them; the server makes the unique half the time (ours). GGG's rule is a random unique
  *tier* per use ("If no uniques exist for that tier, the item will be destroyed", web:poe2wiki.net/wiki/Unique_item_tier),
  but the tiers and their weights are community estimates only.
- The steps of the quality per use between the published points (above), the odds of the infusers, the Core Destabiliser and the Ancient Infuser.
- Omen of Bartering: the client has only its text; the web gives a range of 0.1x to 10x (grindout.com) or 13x (mmoexp.com) and no distribution.
- How often unidentified tiers drop (server-side). The foreseeing flag is the Mods component's bit 7, but the preview the client then shows is
  not decoded.
- What is open of the benches and of waystones and tablets: [crafting systems](poe2-crafting-systems.md).
- Desecrated and corrupted weights (poe2db shows "not known"); the exclusive-mod weights ("uneven", unpublished).
- `scripts/re/poe2/poe2db_mods.py` can no longer refresh `poe2db-mods.json` (poe2db's links no longer carry the Mods
  Id); today's file still matches poe2db exactly (`compare_items.py`).

## Weapon skills and random curse levels

A weapon carries its own skill at the level selected by the higher of item level and base drop level, bounded by the available skill tiers. Keep its saved supports on that entry. A second skill from a unique modifier belongs to a distinct grant. Crafting can replace the latter without removing the base skill. See `CasterWeaponGrantPoe2Tests` for both hands, two grants and weapon swaps.

[Cursecarver](https://www.poe2wiki.net/wiki/Cursecarver) rolls one +4 modifier for Elemental Weakness, Vulnerability, Despair, Enfeeble or Temporal Chains. The client rows give the five values. The server uses equal weights in the absence of weights in this pool. Version 1.0.1 can also read older jewel tables that lack the group. A wand already saved without a roll stays unchanged. `CursecarverPoe2Tests` checks generation, restoration, gem selection and removal.

Triggered damage for Shattered Moon, Dusk Vigil, Earthbound and Choir of the Storm can resolve on the server while the unverified client actions are withheld. This path still checks the grant and cooldown. The Mist Raven actor is still withheld by default. See the companion commands below.

[The Hallowed Monarch](https://poe2db.tw/us/The_Hallowed_Monarch) grants [Holyflame Link](https://poe2db.tw/us/Holyflame_Link). Use `/holyflame` to list nearby damageable minions, `/holyflame <id>` to link one and `/holyflame off` to end the links. Explicitly opting into `HolyflameLinkPlayer` through `Game_POE2_UNTRIED` also enables the existing helmet skill record, hotbar binding and targeted use handler. The server accepts the clicked ally's ID through the ordinary skill request. It never guesses a target from a ground click. The dedicated action and tether animation remain unverified and are withheld.

The server uses presence range and the gem's five-second grace period. Both input paths share the cast delay, upkeep, duplicate suppression and equipment checks. Linked minions gain fire damage on attacks and take less damage. A rare kill by the player transfers supported effects to a single randomly chosen linked minion. These include critical modifiers, added projectiles, chains, ailments, stun, armour break, impale, regeneration, energy shield, armour, evasion, area and weaker chill. Ordinary ranged minion volleys can gain damage from distance and [chain from terrain](https://www.poe2wiki.net/wiki/Chain) once. Distance uses the same inferred ramp as the wild monster. The terrain chance uses an ordinary chain on a successful redirect, distinct from the player's extra-chain stat. These rules do not apply to custom monster spells. Effects end at expiry or disconnection. Custom monster actions, death triggers and hostile auras are not reproduced. See `CasterWeaponGrantPoe2Tests` for the opt-in and fallback paths.

### Server-only equipment effects in 1.0.1

* [The Auspex](https://poe2db.tw/us/The_Auspex) uses the recorded Mist Raven attack with a free companion slot. Use `/raven` for status, `/raven dive` for Mirror Breaker, and `/raven off` or `/raven on` to pause or resume. A visible enemy in culling range takes priority. No unverified actor is created.
* Forgotten Warden's [Spirit Vessel](https://poe2db.tw/us/Spirit_Vessel) lists eligible equipped skill slots with `/vessel`. Pass the displayed numbers, for example `/vessel 1 2`, to select different skills. Use `/vessel off` to dismiss it.
  A recalled vessel keeps its remaining life, capped at its new maximum, even if you change the selected skills.
  Dismissing a dead vessel leaves its revival timer running. It returns at full life once the timer ends.
  This session-only substitute uses the first melee impact of supported bear, wolf and wyvern skills. It leaves saved gems alone and omits the socket panel, shape changes and further skill phases.
* [Vestige of Darkness](https://www.poe2wiki.net/wiki/Vestige_of_Darkness) uses the equipped interval, per-power acceleration and delay variation. The server chooses among the six recorded physical attacks, applying their geometry and timing. The nearest visible target, uniform selection and symmetric random delay are local assumptions. The apparition has no client actor.
* `UniqueVisualSelectorsPoe2Tests` checks equipment stat changes and removal. These checks establish the values sent to the client. They do not verify rendering.
