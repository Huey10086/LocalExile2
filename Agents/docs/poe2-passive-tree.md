# PoE2: the passive tree on the server

> **Build:** the addresses, table rows and wire ids on this page are for Steam build 26744644 (0.5.5) unless a line
> names another build. Check them on 1.0 before use: [message ids](poe2-client-messages.md), [1.0 notes](poe2-1.0.md).

What the server does with the PoE2 passive skill tree on Steam build 26744644: the messages, the points, the weapon set
nodes, the ascendancies, the jewel sockets, and which node stats its stat engine applies.
The full per-stat table of the small and notable nodes, with the client's own description, is
written by `python scripts/re/poe2/passive_stat_coverage.py` (not in Git).
The message layouts and addresses are in [PORTING-POE2.md](../../PORTING-POE2.md), waves 28 and 101.

## Sources

- **Client data** (the authority): PassiveSkills (`data/poe2/passives.json`, `scripts/re/poe2/passives.py`), the
  `.psg` graph (`data/poe2/passive-tree.json`, `passive_tree.py`), Ascendancy, PassiveJewelSlots, PassiveJewelRadii,
  Inventories, Stats.
- **Client stat descriptions** (what a stat means): `data/statdescriptions/passive_skill_stat_descriptions.csd` and
  `stat_descriptions.csd`, read with `python scripts/re/poe2/stat_descriptions.py <stat> ...`. Every rule below quotes
  the English line of its stat.
- **Client code**: the point counts and connections (wave 101: `0x141eaf940`, `0x141eafb80`, `0x141eaf9d0`,
  `0x141eac700`, `0x141ebb3a0`), the cost getter `0x141e953b0` (`life_cost` 0x3333 for Blood Magic), and the finding
  that the client computes none of the player's virtual stats (PORTING-POE2.md, "The attack duration": a raw stat the
  server sends changes nothing unless the server folds it into what the client reads).
- **Web, reference only** (labelled `web:` where used):
  - `web:github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2` `src/Modules/CalcDefence.lua`: armour that applies to
    elemental damage is the armour formula over `Armour × share + Evasion × share`, then times the resistance factor.
  - `web:poe2wiki.net/wiki/Skill_speed`, `web:mobalytics.gg/poe-2/guides/skill-speed`: Skill Speed increases add to
    Attack and Cast Speed increases (both pages agree; the client's calculator is not decoded).
  - Deflection: `web:mobalytics.gg/poe-2/guides/deflection` gives 150 × (1 − A / (A + 0.12 × D)) capped at 95 %,
    `web:mmoso.com/news/path-of-exile-2-deflection-mechanic-breakdown` gives (1 − 0.9 A / (A + 0.2 D)), and the PoE2 wiki
    page (bot-blocked here) is said to name no cap. The client's own is the first (`0x142b94f10`, build 27491293).
  - poe2db.tw and poe2wiki.net block automated fetches (Anubis); nothing was taken from them directly.

## Messages and points (waves 28, 101)

| Part | State | Where |
|---|---|---|
| Tree `0x3a`, allocate `0x3c` (with the attribute choice), refund `0x3e` / `0x3f` paid in GoldRespecPrices gold times the node's factor (0 free and multiple choice, 5 an ascendancy's, 1 else) | live since wave 28 (the client's refund click does not go through yet) | `InstancePassivesPoe2.cs`, `InstanceSessionPoe2.Passives.cs` |
| Passive points: (level − 1) + quest points (QuestStaticRewards) + SkillPointsGranted | live | `Poe2Quests.PassivePoints` |
| Weapon set nodes (`0x3c` byte 5), the client's point pools and connection check | `Game_POE2_PASSIVE_RULES=1`, not seen live | `Poe2PassiveTree.Spend` / `Unconnected` |
| Ascendancy choice `0x40` (the first, and a variant's) and `0x41` once earned, `/ascendancy` without a check, the quest flag HaveAscendancy, AscendancyPoints1..4 (2 each), ascendancy nodes | `Game_POE2_ASCENDANCY=1`, not seen live | `Poe2PassiveTree`, `ChooseAscendancy` |
| The client's node locks, the Weapon Masteries' sets, the variant ascendancy's nodes (below) | with either switch, not seen live | `Poe2PassiveTree.Locked` / `NodesRow` / `EffectOf` |
| Attribute nodes (+5 of the player's choice) | live: the chosen generic node's stat counts | `Poe2Passives.Modifiers` |
| Weapon set nodes' stats only while their set is in use | the sheet since wave 101; the combat rules' and the charges' stat bags since this work (they counted a set node always) | `PassiveModifiers()` |

## What the 1.0 client checks of a tree (build 27491293)

Read from the executable; the server follows it, so that the two agree about the tree.

- **Ascendancy choice.** Wire `0x45` (code `0x40`, sender `0x1424f7f80`) while the character has no ascendancy (the
  window's byte `+0x781` is 0, `0x140ea8286`) and for a row with a BaseAscendancy (`0x140ea8357`); wire `0x46` (code `0x41`)
  else. HaveAscendancy (QuestFlags row 4938) ends "choose an ascendancy" (QuestStates 214 / 215). What earns the first and
  allows a change, and what each costs: PORTING-POE2.md, "Earning and changing an ascendancy".
- **Price of a refund** (`0x1422cb420`): the level's GoldRespecPrices; × GameConstants AscendancyRespecCost (5) for an ascendancy
  node, nothing for an IsFree or IsMultipleChoice node (level 50: 1089 and 5445). The tree subtracts it from the gold it shows,
  and so it does for another option of a node with a VariantType (`0x1422b2bf0`; ours changes the option without a price: whether
  the client then sends the old one's refund is open). The ascendancy window shows the sum over the ascendancy's nodes as "Refund
  Cost to Change Ascendancy" (`0x140ea5070`) and needs that much gold for its button, not for a variant; ours charges it for `0x41`.
- **Variants.** The Abyssal Lich (row 15, base 14) has no nodes of its own: the client's ownership checks look up the base
  row by the class byte (`0x1429236e0`, used at `0x1422b3cbf` and `0x1422b47ab`), so the ids on the wire stay the Lich's.
  AscendancyPassiveSkillOverrides (13 rows) says which node's stats count instead (`0x1422bde80`): 2995 grants 12474's.
- **A class's own nodes** (build 27643583). ClassPassiveSkillOverrides (255 rows; none for the Ranger and the Sorceress) does the
  same by the Characters row: 51184 Raw Power is the Witch's 5788 Raw Destruction. `0x1422d7900` asks the ascendancy's table
  first, then this one, one step only, and only when the node has no chosen option (`0x1422d2ec0`). The wire, the way through the
  tree, the jewels round a node and whether it is small or notable go by the node's own id: a timeless jewel reads the node's own
  flags (`0x1422e2955`), and 15 of the other nodes lack or have the notable flag where the node has it or not. That Hulking Form
  and the radius jewels do so too, and that a notable an item allocates is the class's one, is inferred. 88 rows change a stat: 23
  the Witch's, 19 the Druid's, 18 the Huntress's, 16 the Duelist's, 12 the Shadow's; those of the Marauder, Warrior, Mercenary and
  Monk change names and icons. Tests: `ClassNodesPoe2Tests`, `ClassPassivesPoe2Tests`.
- **UnlockedBy** (PassiveSkills `+0x147`, `0x1422b3f81`): each must be allocated or be a node's chosen option. Sacred Unity
  28254, Master at Arms' warband notables (unlocked by the choice made at 635), the nodes of The Unseen Path 5571.
- **QuestFlag** (`+0x1b7`, `0x1422b40a7`): it must be set. The Ritualist's 30100 and 38813, the nodes of quest rewards.
- **Weapon Masteries** (columns `_70` at `+0x1d8`, `_73` at `+0x1ea`): never on the main tree (`0x1422b3d39`), one per weapon
  set (`0x1422b3d42`); no other ascendancy node may be on a set (`0x1422b46ab`; the server puts such a click on the main
  tree). The client's list of eight ids at `0x1433ce1a8` also has 55932 Giant Maul, which has neither column.
- **Main tree only** (`0x1422b46ab` to `0x1422b46cd`): a keystone (`+0x4a`), a jewel socket (`+0x65`), a multiple choice node
  (`+0x7b`) and its options (`+0x7c`) are refused on a weapon set.
- **Points** (`0x1422b78b0`, `0x1422b7a80`, `0x1422b7b60`, `0x1422b79a0`, `0x1422b7c60`, `0x1422b7d50`): the weapon sets' counts
  leave ascendancy nodes out, and the ascendancy nodes on the sets share their points as the main sets share theirs.
- **Connections** (`0x1422d49a0`, edge test `0x1422d4b3e`): only the way from a main node into an ascendancy node is closed.
  Path of the Warrior 57253 opens 3936 and 38646, Path of the Sorceress 12795 opens 4739 and 44871.

- **Choices** (`0x1422d8ca0`, after the nodes' check): one stays only when its node is allocated (`0x1422d2800`) and has a
  VariantType (`+0x1a3`); any other is dropped, and nothing else changes.
- **Nodes of quest rewards** (`_74` at `+0x1eb`; the Clan Relics' 22820): no connection needed (`0x1422b3b88`), and free ones cost no
  point (`0x1422b6e64`).
- **The tree's quest flags** (its set at `+0x2b8`): S→C 0x3a's flag set (`+0x90`) fills it. The client goes through the flags the tree's
  nodes name, sets those in the message and clears the others (build 27643583: `0x1422cb100`, `0x1422e86f0`, `0x1422e8810`), before the
  nodes' check. So a node with a QuestFlag needs its flag in the same message. The set was sent empty until 2026-12-29: live, every node
  of a relic in use was dropped ("Removing 1 invalid/unconnected passive skill ... id: 22820") and the altar's window marked neither side.
- **Too many points** (`0x1422b4180`, before the nodes' check): the client throws (`0x1422b29b3`); it does not repair the tree.

The server refuses an allocation, a refund or another choice that would leave a node locked. A refund is also refused while the
passive or weapon set points the node grants are spent (2026-12-26; that the client refuses it too is inferred: it refuses a
login tree that spends too many passive points). A change of ascendancy drops the old one's nodes, so it asks the same as a
refund of them: no jewel in the Phylactery, room for the granted skills' supports, no spent points, and no main node left
unconnected or locked. Otherwise it is refused and the tree stays; `/ascendancy` says why. That is ours: what the game does then
is not known. A pool or node that was wrong before may stay so, not get worse. A saved tree is not changed:
nodes that a check would refuse now stay in it. A character that has its ascendancy from `/ascendancy` or from
before the server set HaveAscendancy gets the flag when it picks the same one again after a trial.

## The tree's place in the login messages

The tree (`0x3a`) is sent before enter area (`0x23`), after the player's object, inventories, items and gems.
The client makes each local player a new, empty tree while it handles the area's message (`0x14211b450`, called at
`0x1421323a3` in the instance handler `0x1421317e0`).
The end of case `0x23` sets the instance state to 3 and raises an event (`0x142132a62`), on which the HUD attaches to
the game (`0x140fe08e0` live with mouse and keyboard; the other HUD's `0x140f90670` holds the same check).
That attach looks once per HUD (flag `+0xc60` / `+0xea8`) at the tree's allocated list (`+0x1a8` against `+0x1b0`).
When the list is empty and the character's level byte (Player `+0x204`) is above 7 and not 28, it opens a notice
through `0x140490f40`: ClientStrings `HUDNoAllocatedSkillsMessageTitle` / `...Text` (ids `0x2cd` / `0x2ce`), "You've
logged into a character that has no passive skills allocated".
Otherwise, with an ascendancy class and at least 4 unspent ascendancy points, it opens the same window with text id
`0xfa8`.
Sent after `0x23`, the tree came too late for that look: live 2026-12-10, a level 8 character with 99 nodes got the
notice at every login (at level 7 the check does not fire, so it had not shown before).
Why level 28 is left out is not known.
The probe is `scripts/re/frida/poe2-trace-passive-notice.js`.
`InstancePassivesPoe2Tests.The_tree_is_sent_before_enter_area` keeps the order.
The new order is not confirmed live yet.

## Jewel sockets (build 27491293)

Jewels lie in inventory 24 `PassiveJewels1`, 70 cells in one row; the cell is the row of PassiveJewelSlots. They come and go
with the ordinary grid messages (`0x2a`, `0x2c`). The right click that takes a jewel out ("Right click to remove from the
Socket") has a message that nobody has captured yet; the server does not answer it.
Code: `Poe2JewelSockets.cs`, `InstanceSessionPoe2.TreeJewels.cs`; tests: `TreeJewelsPoe2Tests`. Data: `jewel-sockets.json`
(`jewel_sockets.py`), made from the client's own list of distances, `Data/PassiveJewelDistanceList.pjd`.

- **What a socket takes**: a jewel, in an allocated socket. The Crystalline Phylactery (17788, cell 24) takes no unique and no
  jewel with a radius, the Sinister sockets no unique. UniqueJewelLimits holds the number of a unique. The level requirement is
  the server's rule for all worn items; that the client asks for it here is inferred.
- **Refund**: with a jewel in the tree the client refuses to refund everything (ClientStrings, SocketedJewels). That the single
  socket cannot be refunded either is inferred.
- **The jewel's own stats** go into the socket's node, each times (100 + effect) / 100, cut. The effect is The Adorned's for
  corrupted magic jewels, and the Phylactery's own 100 there. In a Sinister socket no effect counts.
- **Radius**: the jewel's radius x (100 + Baryanic Leylines' increase, not for uniques) / 100 x 0.84 (GameConstants
  PassiveTreeJewelDistanceMultiplier), cut. Sockets, class starts and ascendancy nodes are not in a radius.
  A mod with RadiusJewelType 1 goes to every small passive in it, 2 to every notable; attribute nodes are neither.
- **Effect of passives** in the radius raises the node's own stats and what the jewel added, summed first, then cut
  (`0x1422b9510`, `0x1422bbba0`). Hulking Form's effect of small passives is the same step.
- **Unconnected passives**: the client gives every opened node the stat `passive_can_be_allocated_without_connection`. Entwined
  Realities (32905, `0x1422bbf00`) opens what lies within 1150 x 0.84 of each allocated keystone, but no keystone, jewel socket
  or ascendancy node. A jewel with `local_unique_jewel_nearby_disconnected_passives_can_be_allocated` opens its radius.
  That an opened node does not lead on to others is inferred. Split Personality lets the tree grow from another class's start.
  A jewel that nodes hang on stays in the tree (the client's check `0x1422cd570` reads the same stats; the refusal is inferred).
- **Currency on a jewel in the tree** goes by the rules of a worn item: the client's checks answer "currently equipped" for this inventory
  too (`0x14214ed90`). The stats, the sheet and the skills' records follow the change. Refused, ours: a result the socket would not take, or one
  that would leave a passive without its connection. Tests: `CraftingPlacesPoe2Tests`.
- **From Nothing** opens the radius round the keystone its stat names by graph id (`0x1422beae1`), not that keystone itself.
- **Timeless jewels**: a passive in the radius grants what `Poe2TimelessJewels.Conquer` makes of it, and no later jewel changes it
  (`0x1422bf026`). That the jewels go in the order of their sockets is inferred.
- **Pale Sovereign's Demand, Against the Darkness**: their modifiers and the affinities are in `unique-jewels.json` (`unique_jewels.py`).
- **Open**: Controlled Metamorphosis' ring (its stats, a radius of 800 and the ring Medium-Large from 1250, give an empty ring in
  the client's own functions), Voices, Megalomaniac, Flesh Crucible, Heart of the Well, Prism of Belief and the jewels that change
  attributes or damage types into others. Of Pale Sovereign's Demand's 317 affinity bonus stats, 62 are named nowhere in the server's
  code as they are written (some are read by a name put together, such as the ailments' effect on you): the others change nothing. The
  defences are in `InstanceSessionPoe2.AffinityDefences.cs`; of damage over time they turn nothing into another element (open).
  Catalyst quality on jewels exists in the client; the server has no catalysts. Nothing of this has been seen in the real client.

### Prospero's Coins

The Assassin's Prospero's Blade (1053, `has_ascendancy_assassin_contracts`) opens inventory 133 `AssassinCoins1`, four cells in one row.
Code: `InstanceSessionPoe2.AssassinCoins.cs`; tests: `AssassinCoinsPoe2Tests`; data: the "coin" mods of `mods.json`, both bases in `item-types.json`.

- **Slots**: GameConstants BaseAssassinCoinSlots (2) + `can_equip_ascendancy_assassin_coins_+`, at most MaxAssassinCoinSlots (4): the
  client's 0x140b0c151. Without the node the client keeps the inventory shut (0x14210b2bb).
- **A coin**: corrupted (base type column), magic, one prefix and one suffix of Mods' domain 40; mods with spawn weight 0 never come. The
  affixes, and that it drops unidentified, are from the web (source in the code). Its stats count as the node's own.
- **Inferred**: one coin for each unique boss, all mods equally likely, no rule for the higher prefix tier. The client's tables have no
  number for these.
- **Refund**: a refund, or another ascendancy, that would shut the slot of a worn coin is refused with a log line until the coin is out, so
  none is lost. Ours: the client has the same for jewels only (`SocketedJewels`), and neither text nor check for the coins.
- **Tests**: a coin's line counts as proven only with a rule and a test of it. The stats that only coins have: `AssassinCoinStatsPoe2Tests`, and by name in `item-stat-marks-coins.tsv`.
- **Open suffixes**, no rule on this branch: the cursed enemies' explosion on death and the allies' form of it (they belong into the one
  place for explosions on a kill), life regeneration of cursed enemies (no monster regenerates here), the cost efficiency of totems' skills
  (they cost nothing here), shocking ground on a shock, chilling ground on a freeze and corpses that explode on a warcry (their radius is
  in no table), Deja Vu's additional time.
- **Open**: Soul Contracts, of which the client has only the name.

## Timeless jewels (build 27491293)

`Poe2TimelessJewels.Conquer(node, type, jewel stats)` says what Heroic Tragedy or Undying Hate makes of a passive in its radius. It
follows the client's `0x1422c8dc0` (one passive) and `0x1422cf210` (the jewel's stats, called from `0x1422be720`), with the tables of
`data/poe2/timeless-jewels.json` (`python scripts/re/poe2/timeless_jewels.py`; `--vectors` prints the client's own random numbers, which
`TimelessJewelsPoe2Tests` compares).

- The random numbers are TinyMT32's, seeded with the passive's graph id, `local_unique_jewel_break_timeless_jewel_calculators` (cut to
  16 bits) and 12345. The number in the jewel's text (`local_unique_jewel_alternate_tree_seed`) is not read there. The data give the
  first stat the range 0 to 0, so all jewels of one kind and conqueror conquer a passive alike here; what the official server sends is
  not known.
- Conquered are the passives in the radius except jewel sockets and class starts. The Kalguur replace notables and keystones only; the
  Abyssals also replace small passives (Tribute +5), and give attribute passives 3 Tribute.
- What the replacing passives do: tribute (`Poe2Tribute`: `..._per_N_tribute` in whole steps, `..._if_you_have_at_least_N_tribute`),
  the three keystones of Heroic Tragedy (the inherent bonus of Strength, Dexterity or Intelligence goes, half the attribute in percent
  comes) and Sacrifice of Blood (`InstanceSessionPoe2.AbyssalKeystones.cs`).
- Not built: the jewel in the tree itself (it needs the served jewel sockets), the desecrated line "One Conquered Notable Passive Skill
  becomes ..." (`0x593b`, `0x593c`), and the keystones Sacrifice of Flesh, of Loyalty, of Mind and of Sight.

## The sheet's formulas (build 27491293)

`Poe2CharacterStats.For` follows the client's calculators. `scripts/re/poe2/sheet_vectors.py` runs them under emulation and
writes `tests/GameServer.Core.Tests/Data/poe2-sheet-vectors-100.json`, which `SheetVectorsPoe2Tests` checks. They work in
single precision and round to the nearest whole number, a half away from zero.

- **An attribute** (`0x1427459e0`, `0x142746160`, `0x1427469c0`): (class + `base_` / `additional_` flats, the pairs and all
  attributes included) × (1 + its own, its pairs' and all attributes' `_+%`) × `gemling_all_attributes_+%_final`.
- **Life** (`0x142644f50`): the base less `maximum_life_%_to_convert_to_maximum_energy_shield`, rounded, × (1 +
  `maximum_life_+%` + `maximum_life_mana_and_energy_shield_+%`) × more. Chaos Inoculation: 1, and 1 is what is converted.
- **Energy shield** (`0x142648ee0`): (flats + the converted base life) × (1 + its increases, those of life, mana and energy
  shield and of armour, evasion and energy shield).
- **Mana** (`0x142647a70`): Eldritch Battery adds the base energy shield, without its increases, to the base mana, and mana's
  increases apply to it. Converted life stays energy shield (`0x142647e60`).
- **Spirit** (`0x1427f4340`, `Poe2Spirit.Of`; vectors in `poe2-spirit-vectors-100.json`, the same script): (`base_spirit` +
  gear + the ascendancies' and runes' flat terms, `0x1427f4a00`) × (1 + the increases) × 0.5 with Lord of the Wilds; 0 with
  `spirit_does_not_exist` or Embrace the Night. Gear (`0x1427f4900`) is `base_spirit_from_equipment` (the prefix, the uniques'
  "+X to Spirit") + `base_spirit_per_socketed_idol` × the idols; "Cannot gain Spirit from Equipment" takes it all. A sceptre's
  own Spirit (`0x142b72450`: (base + `local_spirit`) × (1 + `local_spirit_+%`), rounded) is counted as gear too: that sum is the
  official server's, the client has none, and the text says "from Equipment". Corrupted items count over the worn equipment rows,
  not flasks or jewels: what else the official server counts is not known. The client shows the final `spirit` it is sent
  (`0x3deb`); it does not add up `base_spirit`.

Not in the port: the stats only uniques have (`dexterity_+%_if_strength_higher_than_intelligence`, `intelligence_is_0`,
`maximum_life_%_to_gain_as_maximum_energy_shield`).

### The defences on the sheet (build 27491293)

The client shows the player's defences as the stats it is sent and derives none of them: with only the `base_*` stats a level
88 character with 134 % fire resistance on its gear read 0 % on every line (live 2026-12-25). The panel's resistances
(`0x1407c2c90`) read the capped and the uncapped stat; its other lines are CharacterPanelStats rows.

| Line | Stat (client number) |
|---|---|
| Fire, cold, lightning, chaos | `X_damage_resistance_%` `0x12c`, `0x12b`, `0x12d`, `0x12e` |
| the same in brackets | `uncapped_X_damage_resistance_%` `0x7df`, `0x7e0`, `0x7e1`, `0x7e2` |
| their maximum (rows 1008 to 1011) | `maximum_X_damage_resistance_%` `0x8b`, `0x8d`, `0x8f`, `0x91` |
| Armour (row 11), its rating (12) | `display_estimated_physical_damage_reduction_%` `0x2dd`, `armour` `0xec` |
| Evasion (34 to 36), its rating (33) | `chance_to_evade_%_estimate` `0x2b4`, `effective_…` `0x5b02`, `evasion_rating` `0x115` |
| Block (37, 39, 103), its chance (38) | `display_effective_block_%` `0x54ee`, `block_%` `0x3ad`; the projectile pair `0x54f1`, `0x429` alike, or it is shown apart |

`InstanceSessionPoe2.SheetDefences.cs` sends them with every update of the sheet, and again within 0.25 s when one changes by
itself (the area's penalty on entering, a charm, "recently"). They come from the functions that mitigate a hit, with the penalty
and the cap. The two estimates are against a monster of the player's level, at most 82 (`character_sheet_monster_level`,
`0x1427540f0`): DefaultMonsterStats' whole Damage as the hit (`0x1427541f0`) and its Accuracy (`0x142b94bc0`).
Nothing is counted twice: of the client's 4317 calculators 91 others read one of these stats, and none of them also adds the
stats that one is made of. Not sent: armour's estimates against elemental and chaos hits (rows 20 to 32).

**Deflection** (`InstanceSessionPoe2.Deflection.cs`). Rating (`deflection_rating`, `0x1427f74d0`): the shares of evasion and armour,
whole each, plus the flat rating, × (1 + increases). Chance (`0x142b94f10`): 1.5 × (1 − A / (A + 0.12 D)), 0 to 95 %, A the
attacker's accuracy. A deflected hit loses 40 % (GameConstants BasePercentDamageDeflected) + `base_damage_%_deflected`
(`0x1427f8520`). The sheet gets the rating, the chance against the same reference monster and the share. Ours: the share comes off
after armour and resistances. Not done: luck (Glancing Blows), the parts for tribute, ward, stealth, moving and surrounded, and
whether the client shows a deflected hit differently.

## The stat engine: what a node stat does

Every allocated node's stats go to the client raw in the player's Stats (`0x1d3`); the client derives nothing from
them, so a stat acts only when a server consumer reads it. How many are proven, and each stat's mark, is in the
generated ledger: **server** there means that a case measures the amount in play, not that the source
names the stat.

The consumers: the sheet (`Poe2CharacterStats.For`: attributes, life, mana, energy shield, movement), wave 104's
combat rules (`InstanceSessionPoe2.CombatRules.cs`, behind `Game_POE2_COMBAT_RULES=1`), wave 101's increased damage
(`Game_POE2_PASSIVE_DAMAGE=1`), wave 95's charges and flasks, wave 83's cooldown recovery, and this work's
`Poe2PassiveStats` (`Game_POE2_PASSIVE_STATS`, on).

### Added by this work (Game_POE2_PASSIVE_STATS)

| Family | Stats (nodes) | What the server does |
|---|---|---|
| Skill speed | `attack_speed_+%` (65), `base_cast_speed_+%` (31), `skill_speed_+%` (27), `attack_and_cast_speed_+%` | folded into every gem skill's modifiers (`SupportsPoe2.Modifiers(gem, supports, player)`): the record's `main_hand_attack_speed_+%` / `combined_cast_speed_+%`, which the client times its action with, and the server's own timing; records go again when the tree changes |
| Area, duration, projectiles | `attack_area_of_effect_+%` (49), `base_skill_area_of_effect_+%` (28), `spell_area_of_effect_+%`, `skill_effect_duration_+%` (47), `base_projectile_speed_+%`, `base_chance_to_pierce_%`, `number_of_additional_projectiles` (Deadeye) | the same path (radius, duration, projectile count in the record and on the server) |
| Ailments dealt | `base_chance_to_inflict_bleeding_%`, `base_chance_to_poison_on_hit_%`, `*_duration_+%`, `base_poison_duration_+%`, `shock_effect_+%`, `chill_effect_+%` | the same path (the supports' ailment fields) |
| Damage by type | `elemental_damage_+%` (54), `lightning_` (51) / `fire_` (47) / `chaos_` (41) / `cold_damage_+%` (39), `elemental_damage_with_attack_skills_+%`, `damage_vs_enemies_on_low_life_+%` | with `Game_POE2_PASSIVE_DAMAGE=1`: by the hit's main type (the server's hit is one number); `physical_damage_+%` now only on a physical hit |
| Elemental armour | `armour_%_applies_to_fire_cold_lightning_damage` (39), `base_armour_%_applies_to_{fire,cold,lightning,chaos}_damage`, Pathfinder's `elemental_damage_reduction_%_from_evasion_rating` | the armour formula over that rating, then the resistance (web: PoB2) |
| Recovery | `damage_taken_goes_to_life_over_4_seconds_%` (23, recoup), `base_life_leech_amount_+%` (23), `base_mana_leech_amount_+%`, `base_life_leech_rate_+%`, `recover_%_maximum_life_on_kill`, `recover_%_maximum_mana_on_kill`, `base_damage_removed_from_mana_before_life_%` | recoup over 4 s (always), leech amount and rate, on-kill recovery, mana before life |
| Thresholds | `stun_threshold_+%` (43), `stun_threshold_+_from_%_maximum_energy_shield` (18), `_per_strength`, `_per_dexterity`; `ailment_threshold_+%` (23), `ailment_threshold_+_from_%_maximum_energy_shield`, `_per_dexterity` | the player's stun (wave 82) and ailment (wave 92) thresholds |
| Keystones | 15 of 33 | below |
| Ascendancy rules | 24 stats | below |

### Keystones

Implemented (each by the client's description, quoted in `Poe2PassiveStats`):

| Keystone | Graph id | Server rule |
|---|---|---|
| Chaos Inoculation | 56349 | sheet life 1, the stun and ailment thresholds by the life without it (`0x142644580`); a hit's chaos part 0 (and chaos damage over time); no bleeding |
| Resolute Technique | 44017 | accuracy × 2; attack crit chance 0 |
| Giant's Blood | 32349 | life per strength 2 → 1; a two-hand sword, axe or mace is held as the one-hand class and needs three times its attributes (`Poe2Equipment.Together`, `MeetsRequirements`) |
| Unwavering Stance | 14540 | no light stun; the dodge roll gets no `0x1c8` and the sprint does not start |
| Blood Magic | 51749 | mana 0; gem costs go out as `base_life_cost` / `life_cost` (0x3330 / 0x3333) and are paid with life |
| Zealot's Oath | 52 | regeneration beyond full life goes to the energy shield; the shield does not recharge |
| Pain Attunement | 55048 | crit bonus × 0.7 on full life, × 1.3 on low life (35 %) |
| Eldritch Battery | 57513 | the base energy shield goes into the base mana ("The sheet's formulas"); gem costs × 2 |
| Mind Over Matter | 45918 | a hit's damage after the shield comes from mana first; mana regeneration × 0.5 |
| Eternal Youth | 33404 | life recharges (the shield's delay and rate, of maximum life); the shield does not; life flasks × 0.5 |
| Oasis | 25100 | charms never trigger; flask recovery × 1.3 |
| Vaal Pact | 33369 | life leech × 1.5 amount, × 0.33 rate, kept at full life; no regeneration, recoup, flask or on-kill life |
| Iron Reflexes | 28492 | evasion added to armour, none left (the final evasion; the client's order is not decoded) |
| Resonance | 25520 | frenzy → power, endurance → frenzy, power → endurance on every gain |
| Conduit | 33979 | the player gains no charge (no allies in presence on this server) |
| Indomitable Will | 16498 | the stun and ailment threshold stats "from maximum energy shield" read the maximum mana (`0x1427df7b0`, `0x1427df8d0`) |
| Embrace the Night | 14793 | no Spirit; what damage would take from energy shield or life reserves Nightguard instead, at most 100 + 10 per level (`0x1427ff370`), each part for 5 s (`0x1427ffac0`); damage taken from mana reserves none |
| Withering Disintegration | 59451 | the player's damage over time is 0, the debuffs stay; its Withered half has nothing to act on |
| Trarthan Ingenuity | 33420 | a grenade with any martial main hand (the client's table `0x14342f038`: no wand, staff or sceptre), for 10 charges (× the charges used stats, `0x141d3e569`) of the mana flask with the most; refused without them |

Open, with what each needs: Avatar of Fire and Blackflame Covenant (per-type damage of the player's hits: the hit is
one number), Ancestral Bond (totems), Whispers of Doom (curse limit and activation delay), Necromantic Talisman
(amulet to minions), Emergency Aid (companions), Arcane Archery's "50% less bonuses gained from Equipped Wand"
(`virtual_wand_mod_effect_+%`, `0x14282ef90`), Primal Hunger (rage), Dance with Death (the weapon's class: martial one-hander), Heartstopper (DoT
timing), Glancing Blows (deflection), Elemental Equilibrium (infusion remnants), Bulwark (dodge roll avoidance is not
modelled), Crimson Assault (aggravated bleeding), Trusted Kinship (companions), Hollow Palm Technique (unarmed
quarterstaff), Ritual Cadence (invocation), Scarred Faith (ES recoup per enemy power), Lord of the Wilds (spirit
reservation), Wildsurge Incantation (storm and plant spells).

### Ascendancies

This build's enabled ascendancies (Ascendancy rows; `[DNT-UNUSED]` rows skipped): Titan, Warbringer, Smith of Kitava,
Deadeye, Pathfinder, Amazon, Spirit Walker, Ritualist, Infernalist, Blood Mage, Lich, Abyssal Lich (row 15, a
BaseAscendancy of the Lich, chosen with code `0x40`), Stormweaver, Chronomancer, Disciple of Varashta, Tactician,
Witchhunter, Gemling Legionnaire, Oracle, Shaman, Martial Artist, Invoker, Acolyte of Chayula.

Implemented ascendancy stats (the last three rows added on 1.0; the generated table is from the older build's data and
still lists them as open):

| Ascendancy | Notable | Rule |
|---|---|---|
| Titan | Mysterious Lineage | `titan_maximum_life_+%_final` 15 % more life |
| Oracle | Harmony Within | `oracle_maximum_life/mana_+%_final` 15 % less (the mana-before-life condition is open) |
| Gemling Legionnaire | Enhanced Effectiveness | attribute bonuses doubled (4 life a strength, 4 mana an intelligence, 16 accuracy a dexterity); 20 % less attributes |
| Gemling Legionnaire | Adaptive Capability | the gem requirement stats (`*_for_gem_requirements`) are the highest attribute |
| Infernalist | Altered Flesh | physical → chaos, cold / lightning → fire, 20 % each, before mitigation |
| Shaman | Avatar of Evolution | physical → lightning / cold / fire 5 % each (the adaptations are open) |
| Chronomancer | Phased Form | 30 % less damage taken (the delayed 30 % is open) |
| Smith of Kitava | Coal Stoker, Forged in Flame | fire resistance mods also give cold / lightning at 50 %; maximum fire mods give maximum cold / lightning |
| Acolyte of Chayula | Chayula's Gift | chaos resistance doubled, +10 % maximum chaos resistance |
| Witchhunter | Obsessive Rituals | 50 % less armour and evasion |
| Invoker | ...and Protect me from Harm | 35 % less evasion; armour's reduction from armour + evasion |
| Pathfinder | Sustainable Practices | evasion as elemental reduction (the armour formula) |
| Pathfinder | Enduring Elixirs | (wave 95) life flask effects stay at full life |
| Tactician | Stay Light, Use Cover | double armour effect; evade at most 50 %; physical reduction at most 50 % (the distance accuracy falloff is open) |
| Disciple of Varashta | Sacred Rituals | 60 % of current ES added to armour against physical hits |
| Warbringer | Turtle Charm | block capped at 75 %; blocked hits deal 20 % |
| Deadeye | Endless Munitions, Avidity | +1 projectile (skill records); 50 % chance of one more frenzy charge (wave 95) |
| Ritualist | Intricate Sigils | (wave 95) a charm slot, charm charges |
| Stormweaver | Force of Will | 20 % of damage from mana before life (the arcane surge part is open) |
| Infernalist | Beidat's Gaze, Beidat's Hand | one base mana per 6, one base energy shield per 8 maximum life, before the increases (`0x1426486d0`, `0x14264a720` on 1.0). Their 33 % life reservation is open: the server reserves no life |
| Blood Mage | Sanguimancy | a skill's base life cost is raised by its base mana cost, before the supports' multiplier, and the product is cut to a whole number (`0x1427cf920` on 1.0; the cost finals after it, `0x1427d2465`, cut as well). The record carries `life_cost` and no `base_life_cost`, because the client adds `base_mana_cost` to that itself; Eldritch Battery's doubling is of the mana cost only. The life remnants are open |
| Martial Artist | Attributes 20437 | `base_all_attributes` adds to each attribute's base as `additional_all_attributes` does (`0x142745a4b` on 1.0) |

Counts per ascendancy (notables and keystones of the ascendancy; "no stats" nodes act through GrantedSkill or
PassiveSkillBuffs, which `passives.py` does not export yet; on 1.0 the ascendancies have over 60 nodes with a GrantedSkill,
among them 25239 Demon Form, 3605 Time Snap and 47184 Manifest Weapon, and the server gives none of these skills):

| Ascendancy | server | partial | open | no stats |
|---|---|---|---|---|
| Titan | 1 | 0 | 7 | 0 |
| Warbringer | 1 | 0 | 7 | 0 |
| Smith of Kitava | 2 | 0 | 13 | 3 |
| Deadeye | 2 | 0 | 3 | 3 |
| Pathfinder | 3 | 0 | 3 | 2 |
| Amazon | 0 | 0 | 9 | 0 |
| Spirit Walker | 0 | 0 | 8 | 1 |
| Ritualist | 1 | 0 | 6 | 1 |
| Infernalist | 1 | 0 | 10 | 0 |
| Blood Mage | 0 | 1 | 8 | 0 |
| Lich | 0 | 0 | 9 | 0 |
| Stormweaver | 0 | 1 | 9 | 0 |
| Chronomancer | 0 | 1 | 3 | 4 |
| Disciple of Varashta | 1 | 0 | 5 | 11 |
| Tactician | 0 | 1 | 8 | 1 |
| Witchhunter | 1 | 0 | 6 | 1 |
| Gemling Legionnaire | 2 | 0 | 5 | 1 |
| Oracle | 1 (display) | 1 | 4 | 2 |
| Shaman | 0 | 1 | 6 | 1 |
| Martial Artist | 0 | 0 | 5 | 3 |
| Invoker | 1 | 0 | 7 | 1 |
| Acolyte of Chayula | 1 | 0 | 5 | 4 |

What is open, node by node with the reason, is in what `scripts/re/poe2/keystone_ledger.py` writes (not in Git).

### Ascendancy nodes with a rule of their own

`InstanceSessionPoe2.AscendancyRules.cs`; tests `AscendancyRulesPoe2Tests`. Marked *inferred* is what neither the data nor the client's code says.

| Node | Rule | From |
|---|---|---|
| Forced Outcome 55135 | a hit that is not critical rolls again until it is; its critical bonus is halved for each failure (multiplied: *inferred*) | text |
| Reactive Growth 58646, Avatar of Evolution 61983 | an Adaptation to the highest element of each hit taken, 10 % less of it each; the oldest makes room (*inferred*) | client 0x142774689 |
| Witchbane 46535, No Mercy 3704 | hits break Concentration, back by 10 % a second after 5 s; more damage and slower cooldowns by what is missing. A cooldown takes the rate at its start (*inferred*) | text |
| Eldritch Empowerment 58932 | every spell cast sacrifices energy shield, a curse too; more damage, over time as well, only when the whole share was there; the recharge goes on | text; `combined_all_damage_+%_final` (`0x1426ce5b5`) |
| Way of the Mountain 51546 | a Teaching by the enemy's power when it is immobilised (`OnImmobilised`: freeze, electrocution, heavy stun, pin), all lost after 20 s without a new one | KeywordPopups |
| Wildwood Persistence 62804 | 10 % life recovery rate for each whole 5 % of missing unreserved life | client 0x14264cea8 |
| Quicksand Hourglass 10731 | skill speed 60 % to 1 % and area 1 % to 60 % over 10 s, and back | KeywordPopups Chronobuff |
| Unravelling 42427 | chaos damage also freezes, ignites or shocks, another every 2 s | text |
| Jade Heritage 6127 | one Jade a second up to 10, 1 % physical reduction each; Encase in Jade turns them into guard | KeywordPopups Jade |
| Now and Again 10987 | a Cascadable spell echoes once more when 1 to 100, drawn from the cast's own generator after the cascade's angle, is at most 20 | client 0x141daf971 |
| Watch How I Do It 16249 | allies in the Presence add a quarter of the main hand weapon's own damage to attacks | text |
| Loyal Pack 10694 | two Infernal Hounds | `number_of_infernal_familiars_allowed` |

### Proof of a node stat: the cases

`tests/GameServer.Core.Tests/Data/player-stat-cases.tsv` has one line for each: stat, value, what is measured, the scene in which
it holds, the scene in which it must do nothing, and the amount. `PlayerStatCasesPoe2Tests` plays both runs with and without the
stat under the same random numbers (`PlayerStatBenchPoe2`: the scenes and probes). To add a stat, add its line; then run
`python scripts/re/poe2/passive_stat_coverage.py`. Never edit the ledger by hand.

### Stats with a condition

- Outside the hit damage: `Poe2ConditionalStats` (the rows) and `InstanceSessionPoe2.PlayerStates.cs` (what holds now, under the
  client's names). The rows come from running the client's calculators (`scripts/re/poe2/stat_conditions.py`). The movement ones
  are in the sheet, which goes to the client again when one begins or ends.
- Hit damage, critical hits and accuracy: `Poe2OffenceConditions100` ([damage order](poe2-damage-order.md)). Every state of
  `PlayerStates.cs` reaches those rules under its name.
- By skill type or held weapon: `Poe2PassiveStats.OfSkillType` and `WithHeld`. Inferred: no calculator of the client reads the
  speed and accuracy stats named after one weapon ("with Axes"); they count while the main hand holds it. With two different
  weapons the main hand's decides, for both hands.
- Attack, cast and skill speed and area under a condition ("if you've killed Recently"): rows of the same table, kept apart
  (`OfRecords`), for they are in the skill records the client plays from. Cost and cost efficiency under a condition go the
  same way. `ConditionalSpeedTick` sums them once a tick; when a sum changes it sends the sheet's changed stats and the changed
  records. There is no other limit on how often.
  - *What the client takes* (1.0, by reading, not seen live): a skill's stats object is its record's list; the lookup
    `0x142b60d80` gives the record's number as it stands and asks the owner's stats (`+0xe8`) only for a key the record lacks.
    The action's time (`0x141d8618b`) reads main_hand_attack_speed_+% or combined_cast_speed_+% there and adds only
    support_crescendo_non_final_strike_attack_speed_+%, a totem's speed by its lifetime and the action's own factors. So a
    condition's speed counts once, and only if the record has it. Not read: what the character panel shows.
  - *The load* (`ConditionalSpeedLoadPoe2Tests`: 20 attackers, the player walks to and fro through them for 30 s with "per enemy
    within 2 metres"; the number changes 8 times a second): 8.4 KB/s against 2.2 KB/s without such a stat, 0.7 to 0.9 ms a tick
    against 0.4. It was 11.5 KB/s while the whole sheet went out each time.
- By the target (`TargetDamage`, `TargetCritical` in `InstanceSessionPoe2.AttackDamage.cs`): "against Ignited Enemies", "within 2
  metres". Inferred: most are read by no calculator of the client; they join the one sum of increases their text names.
- Shapeshifted: not in these rows; `Poe2ShapeShiftForms.WhileShapeshifted` has them, the damage and accuracy ones are the offence
  conditions'. An attack's damage is taken before its action changes the form, so it counts in the form its own action takes
  (`WithPlayerDamage`); before, the first bear hit counted as a human's.
- Blind, Daze, pin and Exposure put on a monster: the player's effect, magnitude and duration stats are taken when it is put on
  (`HitDebuffs.cs`, `Pin.cs`, `WarcrySupports.cs`). Pin build-up: the pin's and the immobilisation's increases are one sum, as in the
  client's `combined_physical_spell_hit_damage_pin_multiplier_+%_including_final`.
- Hazards: `damage_counts_as_hazard_damage` (0x142781fa0) is set for a hazard and for what a trap sets off (`Poe2SkillFlags`); every
  hazard stat asks for it.
- Freeze lasts by `virtual_freeze_duration_+%` in the build-up bar and Arctic Howl too (`FreezeLasts`); a grenade's fuse by
  `grenade_fuse_duration`; jagged ground by `jagged_ground_duration_ms`. Its slow with `jagged_ground_effect_+%` is by the text: the
  client's function was not run.
- Auras: `combined_aura_magnitude_+%` (0x142797000) raises every magnitude of the sceptres' auras and the banners, a banner with
  `banner_aura_effect_+%` in the same sum, rounded to the nearest whole number. Malice, Heart of Ice and Fulmination have no
  magnitude on the player and are not changed.
- Remnants: `virtual_remnant_effect_+%` raises the life and mana of a globe. A fragment's fuse is `combined_skill_detonation_time_+%`.
  Inferred from the texts: Power counted by a warcry (whole powers), a remnant whose results are granted twice, the life
  regeneration after one was collected.
- Parry: Parried's 50 % by `parried_magnitude_+%` (the client's `parry_buff_attack_damage_taken_+%_final_magnitude_to_apply`), its
  time (2 s + `parry_duration_ms_+`) by `parry_skill_effect_duration_+%`; the stun threshold and evasion while Parry is held
  (`is_parrying`), the movement speed after one. `parry_damage_+%` by its text. Parry has no area here yet.
- A slam the player uses himself: `your_slam_`, `your_mace_slam_` and `slam_aftershock_chance_%` in one sum (0x14011b6d0), an
  animal form's by the text. Combo: `additional_combo_gain_chance_%` with the support's. An Ancestral Boost's own damage and area
  increases, by the text. Buried Blades in the presence: `number_of_blade_pillars_in_presence`.
- Charms: `virtual_charm_effect_+%` raises a resistance charm's percent (an immunity is one or none); charges, duration and what
  asks for an active charm are measured. A corpse consumed recently counts for the supports, the raising skills and Detonate Dead.
- Impale: the magnitude's increases are one sum, with 1 % per Impale extracted in 8 s (at most 40) and what a pinned target adds;
  a poison's per Impale and a curse's per Impale (at most 20) join those sums (inferred: no calculator of the client reads them).
- "Used while Readied" (`is_readied_or_skill_used_from_readied`): damage, critical bonus, leech, bleeding and area are measured.
- Critical hits of enemies: a pinned or marked one scores none, a blinded one more often; "Defend with 200 % of Armour" and the
  deflection against them count on such a hit alone. A passed on Decay goes to the nearest enemy (ours).
- The player's Heavy Stun build-up empties by 50 % a second times the node's increases.
- Inferred, no calculator read: Intimidate's effect raises both its halves; `physical_bow_damage_+%` counts as the bow's physical
  attack damage (the client reads it for minions); a flask takes the ailment its stat names off when it is used.
- `attack_speed_+%_per_20_dex_up_to_12%`: its text says per 20 Dexterity, the client's calculator steps every 25 (24 gives 0, 25
  gives 1, 300 gives 12). The server follows the calculator.
- What a use costs of each pool, `Poe2PassiveStats.Costs`, measured under the emulator on `0x1427d1690` (mana) and `0x1427d2200` (life): `cost_+%` and `mana_cost_+%` are one sum; a share paid as life (Blood Magic 100, "Converted to Life Costs", Lifetap, one sum) is cut from the mana and taken to the nearest from the cost before the mana cost's own increases, Eldritch Battery and efficiency; on the life `cost_+%` + `life_cost_+%` and the general + the life cost's efficiency are one sum each. Not seen in the real client.
- Opening Blows (KeywordPopups OpeningBlow): the target's life before the hit is at least 65 % (normal), 80 % (magic), 90 % (rare)
  or 95 % (unique). Arcane Surge from a critical hit lasts the 8 seconds of its popup.
- "Meta Skills gain increased Energy" adds to the gem's own `energy_generated_+%` (57 % at level 20) in one sum.
- A gem's duration has the player's and the supports' modifiers already (`SupportedCombat`); its radius has not, and each kind of
  skill multiplies it. An offering did not: its area is built, not measured.
- The animal forms' nodes (`InstanceSessionPoe2.Forms.cs`). The thorns of the life are the client's sum (`0x14267e0b0`). Inferred
  from the texts: Boon of the Beast counts whole seconds in the form; the random element is rolled once for each use.
- Inferred from the texts: the pierce within 3 metres is rolled at each enemy and costs no pierce; the increase after a parried
  melee hit waits for the next projectile attack without an end; a critical hit does not count against itself for "if you haven't
  dealt a Critical Hit Recently"; whoever made the ground stands on it for "while on Ignited / Shocked Ground"; the reach with a
  sword or a dagger is by the class, as the client's sets for one- and two-handed melee weapons are.
- A raised shield's movement penalty is multiplied by its increase (emulated: 20 and -50 give -40 on the client's stat).
- Inferred, since no calculator of the client reads them: the critical damage bonus named after a weapon (bow, spear, crossbow,
  quarterstaff, dagger) counts for attacks in the one sum; the sprint's speed adds to the sprint's own 50 %; the chance of one more
  projectile is rolled for spells as for attacks; a minion counts as killed when a monster killed it, not when its time was up.
- An attribute node gives 5 of the attribute chosen, for each of the tree's attribute nodes and each choice (PassiveStatsPoe2Tests).

### What the client's calculators say (build 27491293)

| Stat | Rule |
|---|---|
| `base_curse_duration_+%` | adds up with `skill_effect_duration_+%` (0x142734130) |
| `curse_effect_+%` | each value of the curse x (100 + x) / 100, to the nearest whole (0x1428189e0); Temporal Chains adds `base_debuff_slow_magnitude_+%` to it (0x142817b80) |
| `life_recovery_rate_+%` | multiplies flasks, leech and recoup (0x142651c90, 0x1426524a0, 0x1426527b0); adds up with the regeneration's increases (0x142651890) |
| `base_skill_cost_life_instead_of_mana_%` | the mana share is cut, the life share goes to the nearest; `base_life_cost_+%` after it (0x1427d1690, 0x1427d2200) |
| `warcry_speed_+%`, `mark_use_speed_+%` | in one sum with skill speed (0x1428037d0, 0x1428024b0); the record carries it as `virtual_warcry_speed_+%` / `virtual_skill_speed_+%`, the only speed the client's action reads |
| cost efficiencies | one sum, a divisor: 1000 with 25 and 25 is 667 |
| reservation efficiency | `reservation_efficiency_+%` (0x1427691b0) and `spirit_reservation_efficiency_+%` (0x142768fe0) in one sum, a divisor, rounded: 100 with 25 and 25 is 67 (0x1427d4b20); a persistent minion's each |
| one worn piece's defences | the general increases and the piece's own are one sum per piece (shield 0x14272b7e0, 0x142726900, 0x14264ae30; body 0x14272bbb0, 0x1427269f0, 0x14264b1c0; focus 0x14264b310) |
| `hit_damage_immobilisation_multiplier_+%` | in one sum with the freeze and with the stun build-up (`combined_X_hit_damage_{freeze,stun}_multiplier_+%_including_final`); for electrocute inferred from KeywordPopups Immobilised, its calculator does not read it |
| `leech_rate_+%` | in one sum with the life's and with the mana's own leech rate |
| `base_minion_duration_+%` | in one sum with `skill_effect_duration_+%` (0x14276aad0: 10 s with 50 and 50 is 20 s) |
| `gain_x_rage_on_hit` | one sum of the skill's, the melee and the consumed-Frenzy-Charge forms (0x1427be0d0) |
| read by no calculator | `attack_damage_vs_bleeding_enemies_+%`, `non_damaging_ailment_effect_+%_with_critical_strikes`, `critical_hit_bleeding_effect_+%`, `broken_armour_and_sundered_armour_debuff_effect_+%`: added to the sum their text names (inferred) |
| `base_slow_potency_+%` | multiplies a slow on the player: -30 % at -50 is -15 %; the client applies it to its own movement |

### Archon, and what monsters put on the player

- **Archon** (`InstanceSessionPoe2.Archon.cs`): `GainArchon`, `LoseArchon`, `ArchonRecovering`. The addresses are in the file.
- **Curses, Blind, Maim, Hinder on the player** (`InstanceSessionPoe2.PlayerDebuffs.cs`): the monsters' curse skills and auras come from
  `monster-skills.json` (six skills of five curses), the hits' chances from `monster-hit-types.json`. One curse at a time. Slows of the
  action speed multiply, as do those of the movement speed; each product times 100 + slow potency, never past 75 %.
  A curse needs its caster alive at the cast's contact, not after it (inferred). A new one sets off the Cleansing Charm, which takes it off.
  A resurrection takes all of these off, with their messages.
  "Duration of Curses on you" changes a curse's own time, not an aura's (inferred from its text).
  A new Maim, Hinder or Temporal Chains sets off the Silver Charm, as a chill does. While it lasts no slow counts ("Your speed is
  unaffected by Slows"); what slows stays on, with Maim's loss of evasion.
  A rare monster's Hinder aura (`Game_POE2_MONSTER_MODS=1`) hinders within 36 units, once however many bearers are near.
  The Serpent Shaman's Vulnerability has only stats of the older game in the data: it curses without an effect.
- **Corrupted Blood and Armour Break on the player** (`InstanceSessionPoe2.PlayerBlood.cs`): at most half the maximum life; life lost to
  damage takes as much of it off and is lost once more. "Increased Armour Break taken" scales the amount (inferred: no calculator reads it).
- **Withered and Exposure on the player** (`InstanceSessionPoe2.PlayerWithered.cs`): 5 % more Chaos Damage taken each, at most ten. The only
  monster skill of `monster-hit-types.json` with it is a rogue exile's Chaos Bolt. The Voodoo King's has it on later levels only, which
  the generator (first level row) does not read. No monster in the data exposes the player with a hit; the code waits for one.
- **The clock of the player's buffs**: `buff_time_passed_+%_only_buff_category` counts for the BuffCategories 1, 7, 13 and 16, in one sum
  with the Archon recovery's own, at least a quarter (client 0x14230ba36). `buffs.json` has the category.

### Explosions on a kill, a crossbow's ammunition

- **Costs of skills used by totems** (`InstanceSessionPoe2.TotemCosts.cs`): the player pays for each use, as 1.0's patch notes say (source: web,
  see the file). Both cost efficiencies of skills used by totems join the one sum of the efficiencies. Placing the totem costs as before.
  Without enough mana the totem waits (inferred).
- **Explosions** (`InstanceSessionPoe2.KillExplosions.cs`): Fire Damage of a tenth (a melee totem's kill: a quarter) of the dead enemy's maximum
  life. Inferred: 2 metres (the text of the minions' like explosion), nothing of the player's raises it, no ailment. No code of the client reads these stats, so it
  draws nothing by itself. For the Empowered Attacks' one the server places the effect that MiscAnimated names for it (row 10039,
  ExertedAttackFireCorpseExplode, `impact_fire.ao`, 666 ms); nothing names one for the burning enemies', the
  totems' and the one on Blood Ground (all 12 444 rows read by name): those are not shown.
- **Blood Ground** (`InstanceSessionPoe2.BloodGround.cs`, tests `BloodGroundPoe2Tests`): the numbers are the client's own texts (KeywordPopups
  BloodGround, Satiated, BloodFever) and the stat set of the skill that leaves it. Blade Plunge from Blood Stance is the first: a pool round each
  blade for as long as the skill is held. The nodes: the magnitude of bleeding in the ground's one sum of increases; Satiated, one a second up
  to ten, gone eight seconds after the last, with Onslaught at ten; Blood Fever, 2 % of the maximum life a second as Corrupted Blood that
  damage over time does not consume; the explosion, physical. *Inferred*: Blood Fever goes when the enemy steps off, and the first Satiated comes
  after a whole second. The pools of Sand Disks and of slams on corpses are other skills'; `LeaveBloodGround` lays them.
- **Ammunition** (`InstanceSessionPoe2.CrossbowNodes.cs`): types fired in ten seconds, a bolt not expended, a reload at once. The client
  is not told that a reload was at once: to be seen in the real client.
- `flask_duration_+%` stays open: no calculator of the client reads it, and no source says whether a life flask's recovery gets longer
  at the same rate or at the same amount.

### Stats against an enemy in a state

`InstanceSessionPoe2.TargetNodes.cs`, `StateNodes.cs` and `HitNodes.cs`. No calculator of the client reads these stats: each row names the
stat whose sum it joins, as its text says (inferred). A stat must be in one place only: `damage_+%_per_active_curse_on_self` is a row of
`Poe2OffenceConditions100.cs`, and a second one in the target's sum counted it twice.

### A monster's life regeneration

`RegenerationFactor` (`InstanceSessionPoe2.LateNodes.cs`), used by `MonsterRegenTick`: curses, the presence, critical hits of undead minions, extracted
Impales and Abyssal Wasting are each the monster's own `life_regeneration_rate_+%` (BuffDefinitions), so they are one sum, never below
none of it. It also counts for healing skills and Consecrated Ground, which are regeneration in the data. A fully broken armour stops it all
(`broken_armour_enemies_cannot_regenerate_life`), whoever broke it (inferred; the text says "you").

### Skills of ascendancy nodes

`InstanceSessionPoe2.AscendancySkills.cs`; tests `AscendancyGrantsPoe2Tests`. Numbers are the granted gem's at its level. Other
granted skills run through the general skill engine.

| Skill | Rule |
|---|---|
| Time Freeze 58747 | enemies in the area stop for its duration, halved for each time they were stopped in the past 30 seconds (the client's text of the skill) |
| Temporal Rift 26638 | an afterimage every 250 ms, 16 at most; the use goes back to the oldest: place, life, mana, energy shield; what Phased Form put off is gone; the afterimages are not drawn |
| Time Snap 3605 | ends the cooldowns of the other skills |
| Elemental Storm 12882 | a spell's critical hit leaves a storm of the hit's element, a hit every quarter second |
| Hollow Resonance 17356 | a critical hit rings the bell around the player |
| Elemental Expression 52448 | a melee critical hit triggers fire, cold or lightning, each as likely as strength, intelligence or dexterity is of the three |
| The Concoctions 38004, 18940, 56618, 58379, 9710 | five charges of the mana flask a throw, none without them; Shattering puts 30 % exposure for 4 s on what it hits; Bleeding aggravates its own bleeding too; Explosive throws a smaller flask at up to four ignited enemies in reach (30 units, ours; the data has none); Acidic turns the regular poisons of what it hits into necrotic ones with their whole time anew, and only then leaves its cloud, with 30 % more damage and area a poison (counted over all targets: *inferred*) |
| Temper Weapon 60298 | each cycle of the channel (1.5 s through the skill speed, the hammer at 1053/1500 of it) empowers three melee attacks, twelve at most; an attack combusts once, at the first enemy it hits (*inferred*); the buff that shows the attacks left was not found |
| Apocalypse 28745 | triggers one of three elemental skills every three quarters of a second while it lasts; no Glory is gathered meanwhile |
| Dominate 65518 | the curse, and a monster slain under it rises in its body's place for 15 s with 50 % of its damage (*inferred* from the client's "Dominated Minion damage: 50%", which writes "More" elsewhere); a unique monster does not (not known) |
| Covenants 60556, 14424, 10155 | a circle round the player (*inferred*) for 10 s; in it 5 % of the maximum mana, life or energy shield is lost each second and the buff counts (`InstanceSessionPoe2.Covenants.cs`); the Tribute of Beidat's stacks and K'Tash's Souls are in, Ghorr's swarms of Bloatflies are not: how many come is not in the data found |
| Advanced Thaumaturgy 14429 (no skill of its own) | gem quality gives the AltStats of GrantedEffectQualityStats too (`altQuality` in gems.json) |
| Demon Form 25239, Mastered Darkness 61267 | one Demonflame a second, more spell damage and life loss for each; ends with a non-spell, another use or at 1 life; the cooldown starts there |
| Unbound Avatar 64031 | elemental ailments give Unbound Fury; 100 of it are spent for more elemental damage |
| Meditate 12876 | while held the energy shield recharges at twice the rate, at once (*inferred*), up to 1.5 times its maximum; damage ends it |
| Into the Breach 50098 and its Choices | a flame every 1.21 s as a remnant: red and blue leech a share of maximum life or mana, purple adds a stack of extra chaos damage (8 s, at most 10; that a new one renews all: *inferred*) |
| Herald of the Dreamer 34817 | an attack hit leaves Decay; a killing blow consumes it for an explosion of that much base chaos damage (`InstanceSessionPoe2.Heralds.cs`); the killing hit leaves none (*inferred*); Dreamer's Wrath is not there |
| Elemental Surge 7979, Surging Avatar 42441 | a consumed charge gives one surge of each type (6 of each at most, 15 s, per weapon set); a projectile attack takes one of each type (*inferred*) for a blast each where the projectile ends |

The Storm Lord 9029: an electrocution shocks without a roll, as strong as any shock of that hit (*inferred*).

## Approximations (ours, to be checked)

- Embrace the Night: a loss larger than the unreserved Nightguard reserves what there is and the rest is lost ("if able" may
  also mean all or nothing). The energy shield's loss reserves first, then the life's after mana's share (Mind Over Matter);
  the client's code for the order was not found. The client is not told of the reservation.
- A grenade's flask cost that is not whole is rounded up.
- The increased damage of a hit takes its main type's increases (the server's hit is one number).
- Elemental armour is capped at the player's 90 % physical cap; the chaos share uses the same formula.
- Eternal Youth recharges life at the energy shield's rate (12.5 % of the maximum a second) after the shield's delay.
- Iron Reflexes converts the final evasion; skill speed adds to attack and cast speed (web).

## Switch, tests, generators

- `Game_POE2_PASSIVE_STATS` (on; `0` turns every rule of this page's "Added by this work" off; the wave 28 / 101 / 104
  behaviour stays). The defence and recovery rules ride on `Game_POE2_COMBAT_RULES=1`, the damage on
  `Game_POE2_PASSIVE_DAMAGE=1`; the sheet, skill records, recoup, mana before life, thresholds, keystones' flasks,
  charges, dodge and sprint act with the switch alone.
- Tests: `tests/GameServer.Core.Tests/PassiveStatsPoe2Tests.cs` (pure rules; nodes allocated in a session: Chaos
  Inoculation's life 1, Mysterious Lineage, Resolute Technique, Mind Over Matter against a zombie, Unwavering Stance's
  refused roll; the real `passives.json` when present).
- Generators: `passive_stat_coverage.py` (the ledger; rerun after a new case), `stat_descriptions.py`
  (no output file). `passive_tree.py` also writes the locks (`unlockedBy`,
  `flag`, `onSet`, `setOnly`), the `overrides` and the refunds' `ascendancyRespecCost`; a file without them checks none of these
  and takes 5 for the last.

## To check live

- The first ascendancy choice at an Altar of Ascendancy sends wire `0x45` and the tree comes back with the ascendancy.
- The change window: `Game_POE2_ASCENDANCY=1`, `Game_POE2_OPEN_SCREENS=1`, the quest flags HaveAscendancy, CanRespecAscendancy and
  SanctumRelicAltarUsed, then Balbala's "Change Ascendancy": the price shown, wire `0x46`, and the tree and gold that come back.
- The refund price the tree shows for an ascendancy node, a free node and an ordinary one.
- An Abyssal Lich's nodes show their own texts and stay allocated after a relog; a Weapon Mastery on each weapon set.
- A level 2+ character allocating an attack speed node: Default Attack / a gem attack plays faster and the server's hit
  lands with it (the record's `main_hand_attack_speed_+%`).
- Chaos Inoculation: the globe shows 1 life; Blood Magic: the skill bar shows life costs and a cast takes life.
- Embrace the Night: whether the client shows a Nightguard pool, and what message moves it.
- Trarthan Ingenuity: a grenade with a mace is thrown and the mana flask loses 10 charges.
- After a kill with `movement_speed_+%_if_enemy_killed_recently`: the panel's movement speed and the walk go up for 4 seconds. With
  `movement_speed_+%_while_you_have_energy_shield`: whether the client adds it itself as well (it would count twice).
- Increased projectile speed: the drawn projectile arrives when the hit lands. Increased warcry speed: the shout plays faster.
- Slowing potency on the player: a chilled character walks less slowly. Mana cost converted to life: the skill bar shows both.
- A timeless jewel in the tree: the passives it conquers show the names and texts `Poe2TimelessJewels` gives them.
- Unwavering Stance: Space does nothing (if the client plays a roll of its own, the refusal needs an answer).
- A cursed, blinded, maimed or hindered player: the buff's icon shows and goes with it, and the walk is as slow on both sides. A curse aura
  (Ribrattle) shows without an end. An Archon buff shows its time and its recovery period.
- An immediate crossbow reload: whether the client still plays its reload before the next shot. The explosion of an
  enemy killed by an Empowered Attack: whether its effect is seen, and at what size (its art is drawn for 220).
- Blood Ground: Blade Plunge from Blood Stance shows a pool round each blade until it is let go; the icons of Satiated (with its number) and,
  on an enemy, of Blood Fever.
- Corrupted Blood and a broken armour on the player: whether the client shows anything (the server sends no buff for either).
