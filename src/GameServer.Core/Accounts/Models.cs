using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameServer.Core.Accounts;

/// <summary>A part of the save. Auth reads each record whole and writes it whole, so a field that a newer build saved and this one
/// does not know would be gone after the first write (seen 2026-12-27: an older Auth beside a newer Gateway took the catalyst's kind off
/// every ring and amulet, without a word). What is not known is kept here instead and written back as it was. Null: nothing unknown, and
/// then nothing of this is written.</summary>
public abstract record SavedPart
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

/// <param name="ClientDigestHash">PBKDF2 over the official client's password digest (SHA-256 of the UTF-16LE password),
/// so logins from the real client can be checked; null for accounts made before it existed until their next dev login.</param>
/// <param name="Poe2Stash">PoE2: the account's stash tabs' items (inventory id 0x800 + tab), saved with a character's
/// inventory by "set_items" (PORTING-POE2.md, wave 47). PoE1 keeps its stash in the Gateway's own saves.</param>
/// <param name="Poe2StashFolders">PoE2: the stash's folders, in order ("set_stash_folders"; PORTING-POE2.md, wave 53).</param>
/// <param name="Poe2ShopPoints">PoE2: the account's points for the in-game shop, a u32 as the client holds them, and
/// <paramref name="Poe2Microtransactions"/> the microtransactions it owns (MtxTypes HASH32s), both saved by "set_shop"
/// (PORTING-POE2.md, wave 56).</param>
/// <param name="Poe2StashTabs">PoE2: the stash tabs bought in the shop, in order, after the four free tabs (tab 4 is the
/// first; "set_stash_tabs", which saves the points with them; PORTING-POE2.md, wave 57).</param>
/// <param name="Poe2FreeTabUpgrades">Premium settings for original free tabs. Kept outside the appended tab list so
/// old account saves and older readers retain all inventory and folder indices.</param>
/// <param name="Poe2MysteryBoxes">PoE2: the account's unopened mystery boxes, one MtxTypes HASH32 per box (duplicates
/// are boxes of the same kind), saved by "set_mystery_boxes" (PORTING-POE2.md, wave 58).</param>
/// <param name="Poe2CharacterSlots">PoE2: the character slots the account bought in the shop (Extra Character Slot),
/// on top of <see cref="AccountService.MaxCharacters"/> ("set_character_slots"; PORTING-POE2.md, wave 59).</param>
/// <param name="Poe2Guild">PoE2: the account's guild (one, its leader the account), null without one ("set_guild";
/// wave 60).</param>
/// <param name="Poe2GuildStash">PoE2: the guild stash tabs' items (inventory id 0x900 + tab), saved with a character's
/// inventory by "set_items" (wave 60). Kept when the guild is left, so a new guild finds them again.</param>
/// <param name="Poe2Merchant">PoE2: what the Merchant's tabs sold for and the Sales History, saved by the "set_items" that takes
/// the sold item out of the stash or puts the currency into the inventory. The account's, as the tabs are (inferred: the
/// client does not say whose it is). Null: nothing sold yet, and every older save.</param>
/// <param name="Poe2StashSettings">PoE2: what the player set on the stash tabs beside their name and colour: order,
/// affinities, the public flag ("set_stash_settings"). A tab without an entry has the defaults; a save from before it has
/// none.</param>
public sealed record Account(Guid Id, string Name, string PasswordHash, string PasswordSalt, DateTimeOffset CreatedUtc,
    string? ClientDigestHash = null, IReadOnlyList<SavedItem>? Poe2Stash = null, IReadOnlyList<SavedStashFolder>? Poe2StashFolders = null,
    uint Poe2ShopPoints = 0, IReadOnlyList<uint>? Poe2Microtransactions = null,
    IReadOnlyList<SavedStashTab>? Poe2StashTabs = null, IReadOnlyList<uint>? Poe2MysteryBoxes = null,
    int Poe2CharacterSlots = 0, SavedGuild? Poe2Guild = null, IReadOnlyList<SavedItem>? Poe2GuildStash = null,
    SavedMerchant? Poe2Merchant = null, IReadOnlyList<SavedStashTab>? Poe2FreeTabUpgrades = null,
    IReadOnlyList<SavedStashTabSettings>? Poe2StashSettings = null) : SavedPart;

/// <summary>The Merchant's tabs' Earnings (currency not yet taken out) and the last sales, oldest first
/// (<see cref="World.Poe2MerchantLedger"/>).</summary>
public sealed record SavedMerchant(IReadOnlyList<SavedEarning>? Earnings = null, IReadOnlyList<SavedSale>? Sales = null) : SavedPart;

/// <summary>A currency of the Earnings: its BaseItemTypes HASH32 and the amount.</summary>
public sealed record SavedEarning(uint Currency, uint Amount) : SavedPart;

/// <summary>A sale of the Sales History: its number, the price and the item as it was listed.</summary>
public sealed record SavedSale(ulong Number, uint Currency, uint Amount, SavedItem Item) : SavedPart;

/// <summary>A PoE2 guild as the account keeps it (wave 60): its name, tag and status message, its points (paid for guild
/// items in the shop), how many guild stash tabs it has, when it was made (Unix seconds) and the guild cosmetics it
/// owns (MtxTypes HASH32s).</summary>
public sealed record SavedGuild(string Name, string Tag, string Status = "", uint Points = 0, int Tabs = 1, long CreatedUnix = 0,
    IReadOnlyList<uint>? Microtransactions = null, IReadOnlyList<byte>? TabTypes = null) : SavedPart;

/// <summary>A PoE2 stash folder as the account keeps it (wave 53): its name and the normal tabs in it (tab indices). The
/// folder's own index in the client's tab list is the normal tabs' count plus its place in the account's list. Its colour
/// is the u32 the tab settings send (C→S 0xee; 0 the default), its position the one among the tab buttons (null: where its
/// first tab was).</summary>
public sealed record SavedStashFolder(string Name, IReadOnlyList<int> Tabs, uint Colour = 0, int? Position = null) : SavedPart;

/// <summary>What the player set on a PoE2 stash tab beside its name and colour. <paramref name="Tab"/> is the storage index
/// (0 to 3 the free tabs, then the bought ones), which no reordering changes: the tab's items stay under inventory id
/// 0x800 + that index. <paramref name="Position"/> is its place among the tab buttons (null: after the placed ones, in
/// storage order), <paramref name="Affinities"/> a bitset of StashTabAffinities ids, <paramref name="Public"/> the settings'
/// "public" box.</summary>
public sealed record SavedStashTabSettings(int Tab, int? Position = null, uint Affinities = 0, bool Public = false) : SavedPart;

/// <summary>A PoE2 stash tab bought in the shop (wave 57): its StashType row, its name and its colour (the u32 the tab
/// settings send, C→S 0xee; 0 the default). Its index is 4 + its place in the account's list; its items are in
/// <see cref="Account.Poe2Stash"/> under inventory id 0x800 + that index. A Map tab's pages that were renamed or
/// recoloured are in <paramref name="Pages"/> (null: none, as in a save without them). A non-null <paramref name="FreeTab"/>
/// marks an upgrade of that existing storage index instead, without appending an inventory.</summary>
public sealed record SavedStashTab(byte Type, string Name, uint Colour = 0, IReadOnlyList<SavedStashPage>? Pages = null,
    int? FreeTab = null) : SavedPart;

/// <summary>What the player set on one page of a Map tab: its sub-stash key (Poe2StashLayouts.MapKey), its name and its
/// colour (null: the page's own).</summary>
public sealed record SavedStashPage(ulong Key, string? Name = null, uint? Colour = null) : SavedPart;

/// <summary>PoE1's classes are Characters.dat IntegerIds (0 to 6); PoE2's own six classes follow them (Poe2Classes maps
/// both to PoE2's Characters.datc64 rows).</summary>
public enum CharacterClass { Scion, Marauder, Ranger, Witch, Duelist, Templar, Shadow, Warrior, Sorceress, Huntress, Mercenary, Monk, Druid }

/// <param name="AreaId">Stored for compatibility with existing character saves.</param>
/// <param name="LastTown">WorldAreas Id of the last town the character entered (Auth records it when the Gateway resolves
/// a town ticket); null = never entered a town. Only a character without <paramref name="Poe2LastArea"/> logs in by it.</param>
/// <param name="Portrait">The worn portrait (a MicrotransactionCharacterPortraitVariations variation, 0 = the class's):
/// the character list shows it (the Gateway reports picks with "set_portrait").</param>
/// <param name="QuestFlags">PoE2: the character's quest flags (QuestFlags.datc64 Ids), kept by the Gateway with
/// "set_quest_flags" (PORTING-POE2.md, wave 27). PoE1 keeps its own in the character saves.</param>
/// <param name="Waypoints">PoE2: the WorldAreas Ids whose waypoint the character has activated ("set_waypoints").</param>
/// <param name="Passives">PoE2: the allocated passive nodes (PassiveSkillGraphIds, "set_passives"; wave 28).</param>
/// <param name="Experience">PoE2: the character's total experience and <paramref name="Gold"/> its gold
/// ("set_progress", or "set_items" for a vendor trade; wave 29). PoE1 keeps both in the character saves.</param>
/// <param name="Gems">PoE2: the socketed skill gems by BaseItemTypes row (Poe2Gems.Encode; wave 30), as they were saved before
/// <paramref name="SkillGems"/>: another client build has other rows. Never changed any more.</param>
/// <param name="Items">PoE2: the main inventory's items and the one on the cursor ("set_items"; wave 31).</param>
/// <param name="SkillSlots">PoE2: the skill bar, one value per bound slot (slot &lt;&lt; 24 | skill id; "set_skill_slots").</param>
/// <param name="WeaponSet">PoE2: the active weapon set, 0 (I) or 1 (II) ("set_weapon_set"; wave 48).</param>
/// <param name="Poe2Cosmetics">PoE2: the worn cosmetics, one per MicrotransactionSlot ("set_cosmetics"; wave 56). The
/// owned ones are the account's (<see cref="Account.Poe2Microtransactions"/>), what is worn is the character's.</param>
/// <param name="Poe2Checkpoints">PoE2: what builds up to 2026-12-25 saved of the lit checkpoints; ignored, and kept as it
/// is (<see cref="SavedCheckpointsPoe2"/>).</param>
/// <param name="Poe2Atlas">PoE2: the endgame Atlas: seed, completed nodes and open map ("set_atlas", or "set_items" when a
/// waystone was spent; wave 105).</param>
/// <param name="SkillGems">PoE2: the socketed skill gems and their supports ("set_gems", or "set_items" when an item changed
/// with them). Null: only <paramref name="Gems"/> was ever saved.</param>
/// <param name="Poe2LastArea">PoE2: the area the character was last in ("set_last_area"), where a campaign login puts it. Null:
/// not in one since this was saved.</param>
/// <param name="Poe2SkillSwitches">PoE2: the persistent skills' switches, one value per skill slot (slot &lt;&lt; 8 | the weapon
/// sets it is on for), and slot &lt;&lt; 8 | sets &lt;&lt; 3 for the sets the player keeps another skill from; "set_skill_switches". Null: a save from before they were kept.</param>
/// <param name="Poe2CaravanStop">PoE2: the area Act 2's caravan stands by (its CaravanStops row's WorldAreas Id; "set_caravan_stop"). Null:
/// never aboard since this was saved.</param>
public sealed record Character(
    Guid Id, Guid AccountId, string Name, CharacterClass Class, int Level,
    string League, string AreaId, DateTimeOffset CreatedUtc, DateTimeOffset LastPlayedUtc, string? LastTown = null,
    ushort Portrait = 0, HardcoreDeathRecord? HardcoreDeath = null, IReadOnlyList<string>? QuestFlags = null,
    IReadOnlyList<string>? Waypoints = null, IReadOnlyList<int>? Passives = null, uint Experience = 0, uint Gold = 0,
    IReadOnlyList<int>? Gems = null, IReadOnlyList<SavedItem>? Items = null, IReadOnlyList<int>? SkillSlots = null,
    byte WeaponSet = 0, IReadOnlyList<SavedCosmeticPoe2>? Poe2Cosmetics = null,
    IReadOnlyList<SavedCheckpointsPoe2>? Poe2Checkpoints = null, SavedAtlasPoe2? Poe2Atlas = null,
    IReadOnlyList<SavedGem>? SkillGems = null, SavedAreaPoe2? Poe2LastArea = null,
    IReadOnlyList<int>? Poe2SkillSwitches = null, string? Poe2CaravanStop = null) : SavedPart
{
    /// <summary>Versioned Sekhemas checkpoint from the Gateway. Absent on old saves and after an attempt ends.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Poe2SekhemasCheckpoint { get; init; }
}

/// <summary>A PoE2 area instance as the character record keeps it: the area's WorldAreas HASH16 and its seed.</summary>
public sealed record SavedAreaPoe2(ushort Area, uint Seed) : SavedPart;

/// <summary>A socketed PoE2 gem as the character record keeps it: its item's HASH32 (that of its BaseItemTypes Id, the same in
/// every client build), its level, the skill slot, and for a support its socket in that slot's gem. <paramref name="Item"/> is the
/// gem as an item when it has more than that to keep (quality, a corruption, its number of sockets ...); a gem in a
/// socket of a slot's gem is always an entry of its own, never inside that gem's item. Null: a gem as it is cut, and every older save.
/// <paramref name="Host"/> (ours) is on a support kept aside only: the hash of the skill gem it belongs to, once another gem has
/// taken that one's slot. Null: the slot's first skill gem.</summary>
public sealed record SavedGem(uint TypeHash, int Level, int Slot, int? Socket = null, SavedItem? Item = null, uint? Host = null) : SavedPart;

/// <summary>A PoE2 character's endgame Atlas (wave 105, "set_atlas"; Game_POE2_ENDGAME=1): the seed of its node layout
/// (World.Poe2Atlas.Generate) and the nodes it has completed. Null on a character that never ran a map (older saves
/// load as before). <paramref name="Open"/> is the map a waystone opened (null: none, and every older save);
/// <paramref name="Runs"/> the Gateway's count of runs, from which each run's seed is drawn (0 in older saves).</summary>
public sealed record SavedAtlasPoe2(uint Seed, IReadOnlyList<int> Completed, SavedOpenMapPoe2? Open = null, int Runs = 0) : SavedPart;

/// <summary>The open map of a <see cref="SavedAtlasPoe2"/>: its node and area (WorldAreas Id), the seed of its level, the
/// waystone's run, whether its objective is done, and the waystone spent on it.</summary>
public sealed record SavedOpenMapPoe2(int Node, string Area, uint Seed, World.Poe2Waystones.MapRun Run, bool Completed = false,
    SavedItem? Waystone = null) : SavedPart;

/// <summary>An area's lit checkpoints as builds up to 2026-12-25 saved them: the area's WorldAreas HASH16, the positions among its
/// checkpoints, the level's seed and tile hash. Nothing reads or writes them any more (<see cref="World.Poe2LitCheckpoints"/>);
/// they stay in the record so that saving a character does not drop them from it.</summary>
public sealed record SavedCheckpointsPoe2(ushort Area, IReadOnlyList<int> Lit, uint Seed = 0, uint Layout = 0) : SavedPart;

/// <summary>A worn PoE2 cosmetic as the character record keeps it (wave 56): the MicrotransactionSlot Id it fills, the
/// microtransaction (MtxTypes HASH32) and the pick's option byte.</summary>
public sealed record SavedCosmeticPoe2(byte Slot, uint Hash, byte Option = 0) : SavedPart;

/// <summary>A PoE2 item as the character record keeps it (wave 31): its inventory id, cell, base type HASH32 and stack
/// size; since wave 39 also its item level (0: level 1, as a save without it), rarity (ItemRarity), level requirement
/// (null: the base's) and explicit mods, so a crafted item comes back as it was; since wave 42 its implicit mods' rolls
/// (null: rolled again from the base, as a save from before) and a rare item's name (Words HASH32s). Note keeps a
/// merchant listing. GemExperience stores the SkillGem value for a loose gem (a support's level).</summary>
public sealed record SavedItem(uint InventoryId, byte X, byte Y, uint TypeHash, int Stack, byte ItemLevel = 0, byte Rarity = 0,
    int? RequiredLevel = null, IReadOnlyList<SavedMod>? Mods = null, IReadOnlyList<SavedMod>? Implicits = null,
    IReadOnlyList<uint>? Name = null, bool Unidentified = false, SavedCraft? Craft = null, string? Note = null,
    int GemExperience = 0, SavedTamed? Tamed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FlaskCharges = null) : SavedPart;

/// <summary>The monster in a "Companion: {0}" or "Spectre: {0}" gem: its MonsterVarieties HASH16, rarity and modifiers.</summary>
public sealed record SavedTamed(ushort Monster, byte Rarity, IReadOnlyList<SavedMod> Mods) : SavedPart;

/// <summary>A PoE2 character's total experience and gold, saved together.</summary>
public sealed record SavedProgress(uint Experience, uint Gold);

/// <summary>A mod of a <see cref="SavedItem"/>: its Mods HASH16, its rolled values, one per stat, and its flags (crafted,
/// desecrated; 0 in older saves).</summary>
public sealed record SavedMod(ushort Hash, IReadOnlyList<int> Values, byte Flags = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SavedVeil? Veil = null) : SavedPart;

/// <summary>Where an unrevealed desecrated modifier came from: the BaseItemTypes Id of its bone, and whether its options are drawn
/// by that bone's own numbers (<c>Game_POE2_EXPERIMENTAL_REVEALS</c> when the bone was used; kept here, so that the switch never
/// changes options a player has seen). Null for every other modifier and in saves from before.</summary>
public sealed record SavedVeil(string Bone, bool OwnOdds = false) : SavedPart;

/// <summary>What PoE2 crafting changed on a <see cref="SavedItem"/> beyond its mods (wave 72): quality, corrupted (Vaal
/// Orb), the fractured mod count (Fracturing Orb), mirrored (a Mirror of Kalandra copy), the corruption implicits (the
/// enchant list), sockets (0: empty, else the nested item's type HASH32), the armour's defence roll (Sacred Orb) and an active omen.
/// Jewels retain the full item by socket index, including any rolls and name. Older saves only have hashes. A nested item
/// the loaded data does not know stays here as it is (UnresolvedSocket).
/// Foresight: the seed of Hinekora's Lock (Item.Foresight), 0 without one. Hatching: the kills Serpent's Egg still needs (0: it does not hatch, as the ones saved before).
/// JewelSockets: the sockets that take jewels on an item whose base has none (Cadigan's Epiphany), bit n for socket n.
/// GemSockets is a skill gem's number of support sockets (0: the two it is cut with, as in older saves).</summary>
public sealed record SavedCraft(byte Quality = 0, bool Corrupted = false, byte Fractured = 0, bool Mirrored = false,
    IReadOnlyList<SavedMod>? Enchants = null, IReadOnlyList<uint>? Sockets = null, byte DefenceRoll = 0,
    IReadOnlyDictionary<int, SavedItem>? Jewels = null, IReadOnlyDictionary<int, SavedItem>? InherentSupports = null,
    bool Sanctified = false, byte DesecratedMinimumLevel = 0, bool Toggled = false, byte GemSockets = 0,
    ushort QualityType = 0, sbyte GemLevelBonus = 0, bool TwiceCorrupted = false, byte CorruptionResult = 0,
    uint Foresight = 0, IReadOnlyDictionary<int, int>? InherentExperience = null, int Hatching = 0, SavedSiphon? Siphon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] byte CatalystQuality = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] byte JewelSockets = 0) : SavedPart;

/// <summary>A Vaal Siphoner on an item: its Incubators row (HASH32), the kills so far and its level.</summary>
public sealed record SavedSiphon(ushort Incubator, ushort Kills, byte Level) : SavedPart;

/// <summary>A committed Hardcore death. The source league is retained after migration.
/// Stored with the account's character record, separately from mutable inventory/progress saves.</summary>
public sealed record HardcoreDeathRecord(string SourceLeague, DateTimeOffset AtUtc, bool PermanentlyDead) : SavedPart;

public sealed record Session(string Token, Guid AccountId, DateTimeOffset IssuedUtc, DateTimeOffset ExpiresUtc);
