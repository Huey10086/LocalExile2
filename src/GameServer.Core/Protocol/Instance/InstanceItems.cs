using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Socket colours as the Sockets component stores them (u8 per socket, bits 1..7).</summary>
public enum SocketColour : byte { Red = 1, Green = 2, Blue = 3, White = 4, Abyss = 5, Delve = 6 }

/// <summary>A socket of an item, with the gem in it (if any).</summary>
public sealed record ItemSocket(SocketColour Colour, Item? Gem = null)
{
    /// <summary>What the save has in the socket when the loaded data cannot make it. The client sees an empty socket and
    /// nothing counts it, but the socket is taken and the next save has it again.</summary>
    public UnresolvedSocket? Unresolved { get; init; }

    public bool IsEmpty => Gem is null && Unresolved is null;
}

/// <summary>A saved nested item that could not be restored: its type's HASH32 and, when the save has one, its record.</summary>
public sealed record UnresolvedSocket(uint TypeHash, Accounts.SavedItem? Saved);

/// <summary>An item's rarity: bits 0-2 of the ObjectMagicProperties flags (0x142201d70 → +0x7c).</summary>
public enum ItemRarity : byte { Normal = 0, Magic = 1, Rare = 2, Unique = 3 }

/// <summary>
/// The mod lists of ObjectMagicProperties (0x142201d70), by the flag bit that announces each one. Every list is u8 count +
/// entries; <see cref="Explicit"/> is only read for identified items. The other lists are read whether identified or not.
/// Seen in the tooltip (2026-10-20): implicit under the item's properties, enchant above the implicits, explicit below,
/// scourge as orange lines among the explicits (Hellscape), hidden not shown at all.
/// </summary>
public enum ModSection : byte { Implicit = 4, Explicit = 5, Enchant = 6, Scourge = 10, Hidden = 11 }

/// <summary>A mod on an item: a Mods.dat row by its HASH16 and one value per stat of that row (StatsKey1..8 in order,
/// as many as the row has). The client counts the row's stats itself, so the count must match.</summary>
public sealed record ItemMod(ModSection Section, ushort Hash, IReadOnlyList<int> Values)
{
    /// <summary>The bits of <see cref="Flags"/> (1.0: IsFracturable 0x142b4d320 tests bit 0, IsCrafted 0x142b4d300 bit 1).</summary>
    public const byte DesecratedFlag = 1, CraftedFlag = 2;

    /// <summary>The byte after the hash (1.0: read 0x142b4c130 into +0x38): what the Mods row alone does not say.</summary>
    public byte Flags { get; init; }

    /// <summary>The bone of an unrevealed desecrated modifier. The server's own: it is saved, and never sent.</summary>
    public GameServer.Core.Accounts.SavedVeil? Veil { get; init; }

    /// <summary>A revealed desecrated modifier, also when it is one of the regular pool.</summary>
    public bool Desecrated => (Flags & DesecratedFlag) != 0;

    /// <summary>A crafted modifier: an essence's or a distilled emotion's.</summary>
    public bool Crafted => (Flags & CraftedFlag) != 0;
}

/// <summary>A monster in a gem: its MonsterVarieties HASH16, its rarity and its modifiers.</summary>
public sealed record TamedMonster(ushort Variety, byte Rarity, IReadOnlyList<ItemMod> Mods);

/// <summary>A catalyst's quality (an AlternateQualityTypes row): its HASH16, its row, which is what the item data carries,
/// and the tag of the modifiers it raises.</summary>
/// <remarks>Without a tag: a save's type this server's data does not know, kept and not sent.</remarks>
public sealed record QualityKind(ushort Hash, byte Row, string Tag);

/// <summary>
/// An item as the client deserializes it (Agents/docs/protocol/05-inventories-and-ui.md §6). The type is a BaseItemTypes
/// row: <see cref="TypeHash"/> is its HASH32 (MurmurHash2 of the Id, <see cref="InstanceEntities.ObjectTypeHash"/>),
/// which the client looks up in Metadata/ItemTypeRegister; <see cref="Components"/> are the type's components from its
/// .it chain (`scripts/re/ot_components.py --items`), in order. Each one reads its own data (vtable slot 5, +0x28).
/// </summary>
public sealed record Item(uint TypeHash, IReadOnlyList<string> Components, ushort VisualIdentity)
{
    public byte ItemLevel { get; init; } = 1;
    public byte Quality { get; init; }

    /// <summary>What kind of quality <see cref="Quality"/> is on a ring, amulet or jewel (a catalyst's); null for the plain one
    /// of the Quality component.</summary>
    public QualityKind? QualityType { get; init; }

    /// <summary>The catalyst's quality of an item that has one beside its base's own (Grasping Mail: "Catalysts can be applied to this item").</summary>
    public byte CatalystQuality { get; init; }

    /// <summary>How much quality of the kind <see cref="QualityType"/> the item has.</summary>
    public byte KindQuality => QualityType is null ? (byte)0 : CatalystQuality > 0 ? CatalystQuality : Quality;

    // A kind's quality beside the base's own has been sent to no client yet: without its name in Game_POE2_UNTRIED the record is that of the
    // item without the catalyst. The server counts it all the same.
    private byte SentKindQuality => CatalystQuality > 0 && !InstanceSessionPoe2.UntriedDefault.Contains(InstanceSessionPoe2.CatalystBesideShown) ? (byte)0 : KindQuality;

    /// <summary>The levels a corruption added to a gem or took from it (SkillGem +0x34, signed): build 27491293 adds it to the
    /// gem's own level (0x14290adc0, 0x14290c650) and keeps the sum between 1 and the gem's highest (+0x5c).</summary>
    public sbyte GemLevelBonus { get; init; }
    public const byte MaximumDefenceBaseRoll = 31;
    public const byte SpecialDefenceBaseRoll = 32;
    byte defenceBaseRoll;

    /// <summary>An armour's base-defence roll as the save keeps it: 0..31, 32 for PoE1's special minimum base. The PoE2
    /// clients of 1.0 have no such roll (<see cref="Payload"/>), so it is not sent to them.</summary>
    public byte DefenceBaseRoll
    {
        get => defenceBaseRoll;
        init => defenceBaseRoll = value <= SpecialDefenceBaseRoll ? value
            : throw new ArgumentOutOfRangeException(nameof(DefenceBaseRoll), value, "Defence base roll must be 0..32.");
    }
    public int Charges { get; init; }
    public ushort StackSize { get; init; } = 1;
    public IReadOnlyList<ItemSocket> Sockets { get; init; } = [];

    /// <summary>Link groups: the number of sockets in each, in socket order (null: every socket alone).</summary>
    public IReadOnlyList<byte>? Links { get; init; }
    public int GemExperience { get; init; }
    /// <summary>The skill gems nested in the item (what it grants), in the order the client numbers them by
    /// (<see cref="InstanceSessionPoe2.ModSkillId"/>).</summary>
    public IReadOnlyList<Item> InherentSkills { get; init; } = [];

    /// <summary>The granted skills the client is sent: the item's own, else the one of its base when the server gives it an item (<see
    /// cref="World.Poe2GrantedSkillItems"/>, off by default), else a shield's Raise Shield (<see cref="World.Poe2Shields"/>).</summary>
    public IReadOnlyList<Item> SentSkills => InherentSkills.Count > 0 ? InherentSkills : World.Poe2GrantedSkillItems.Current?.For(this) is { } based ? [based]
        : World.Poe2Shields.RaiseShieldGem(this) is { } raise ? [raise] : [];

    /// <summary>What an unidentified item shows of them: the skill its base grants, as seven of seven on the official server did (28 Dec, 1.0.1); one a hidden
    /// modifier gives stays hidden. Env <c>Game_POE2_UNIDENTIFIED_SKILLS=0</c>: none.</summary>
    public IReadOnlyList<Item> UnidentifiedSkills => ShowUnidentifiedSkills && World.Poe2GrantedSkillItems.Current?.For(this) is { } based
        ? [InherentSkills.FirstOrDefault(s => s.TypeHash == based.TypeHash) ?? based] : [];
    public static bool ShowUnidentifiedSkills { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_UNIDENTIFIED_SKILLS") != "0";

    /// <summary>The first of <see cref="InherentSkills"/>; setting it makes it the only one.</summary>
    public Item? InherentSkill
    {
        get => InherentSkills.Count > 0 ? InherentSkills[0] : null;
        init => InherentSkills = value is null ? [] : [value];
    }

    // Conflicting old support records cannot be reduced to one SavedItem per socket.
    // Keep this layout verbatim until it can be read unambiguously.
    internal SavedCraft? UnresolvedCraft { get; init; }

    /// <summary>A socket of the item or of its inherent skill holds an <see cref="UnresolvedSocket"/>. It may be moved,
    /// but not crafted on, copied, sold or salvaged: that would lose or double what the player cannot see.</summary>
    public bool HasUnresolvedSocket => UnresolvedCraft is not null || Sockets.Any(s => s.Unresolved is not null || s.Gem?.HasUnresolvedSocket == true)
        || InherentSkills.Any(s => s.HasUnresolvedSocket);

    /// <summary>The GemEffects index of the SkillGem component.</summary>
    public int GemVariant { get; init; }

    /// <summary>The captured monster of a "Companion: {0}" gem (Tame Beast), or null: the SkillGem's last u16 (+0x12) and the
    /// TamedMonster component.</summary>
    public TamedMonster? Tamed { get; init; }

    /// <summary>The SkillGem flags. Payload derives bit 5 from GemVariant.</summary>
    public byte GemFlags { get; init; }

    /// <summary>
    /// PoE2's SkillGem component +0x38 (read 0x1421f7732): the weapon sets the gem's skill is usable in, bit n = set n.
    /// 7 is the value the client's own constructor of the component gives it (0x1421f67d5), all three sets. The gem
    /// panel takes the current set's bit for the gem's look (0x140a5f97e: 1 &lt;&lt; set &amp; byte) and clears the sets
    /// whose weapon the skill cannot use (0x140a638e6, 0x140a95889 with 0x140a84770).
    /// </summary>
    /// <remarks>With 0, which the server sent before, no support went into any skill gem (live 2026-12-09, Spark): the
    /// socket check 0x141d033e0 asks 0x141e0a860 for a gem in the skill slots (0x141d04c05, r9 = 0), which refuses the
    /// gem whose byte is 0 before anything else (0x141e0a92e: cmp byte [SkillGem + 0x38], 0; je fail). The server has
    /// no per-skill weapon set choice yet, so every gem carries the client's default.</remarks>
    public byte GemWeaponSets { get; init; } = 7;

    public ItemRarity Rarity { get; init; }

    /// <summary>Unidentified items carry no <see cref="ModSection.Explicit"/> list (the client does not read it).</summary>
    public bool Identified { get; init; } = true;

    /// <summary>Corrupted (Vaal Orb): the Base component's u8 +0xc7 bit 0, which the client checks for corrupted-only
    /// and corrupted-refused crafting ("input_is_corrupted", 0x141d68e64).</summary>
    public bool Corrupted { get; init; }

    /// <summary>Corrupted a second time (Architect's Orb, Crystallised Corruption): bit 6 of the same byte (+0xc7), which the
    /// client's check of those currencies refuses.</summary>
    public bool TwiceCorrupted { get; init; }

    /// <summary>What a gem's first corruption did (Poe2Crafting.CorruptionOutcome), which a second one does not repeat.
    /// Server-side only.</summary>
    public byte CorruptionResult { get; init; }

    /// <summary>A Vaal Siphoner on it, or null. Sent with the Mods component's flag bit 5.</summary>
    public World.Siphon? Siphon { get; init; }

    /// <summary>Fracturing Orb: the first this many explicit mods are fractured (kept by every other currency). Sent as
    /// the magic properties' u8 +0x7a, right after their flags; the client shows those mods fractured.</summary>
    public byte FracturedCount { get; init; }

    /// <summary>Mirrored (a Mirror of Kalandra copy): no currency changes it and it cannot be mirrored again. Sent as the
    /// Mods component's flag bit 0 (+0x264): every currency check of build 27491293 reads that byte for "Item is mirrored".</summary>
    public bool Mirrored { get; init; }

    /// <summary>Sanctified (a Divine Orb under an Omen of Sanctification, Agents/docs/poe2-items-crafting.md): no crafting
    /// changes it any more. The Mods component's flag bit 6 (+0x26c, 0x1429070d0), which the client's currency checks refuse
    /// with "Item is Sanctified" (0x142b97520).</summary>
    public bool Sanctified { get; init; }

    /// <summary>Hinekora's Lock (<see cref="World.Poe2Foresight"/>): the seed of what the next currency makes of the item,
    /// 0 without a lock. The client is only told that there is one, by the Mods component's flag bit 7. Whatever changes
    /// the item makes it 0 again.</summary>
    public uint Foresight { get; init; }

    /// <summary>The lowest mod level the item's unrevealed desecrated mods reveal (the desecration bone's MinimumModLevel:
    /// the Ancient bones 40; 0 for none). Server-side only, kept until the Well of Souls reveals them.</summary>
    public byte DesecratedMinimumLevel { get; init; }

    /// <summary>Serpent's Egg before it hatches (<see cref="World.Poe2UniqueJewels.Hatch"/>); null for one that does not. Server-side only:
    /// where the client keeps its "Incubating a New Modifier" is not known, so it does not show it. The count is the item's own and goes
    /// with every copy of the record.</summary>
    public KillCount? Hatching { get; init; }

    public sealed class KillCount(int left) { public int Left { get; set; } = left; }

    /// <summary>The Toggleable component's one byte: an omen set active by a right-click. The client draws the active
    /// frame on the icon from it and from nothing else, so a changed state needs the item sent again.</summary>
    public bool Active { get; init; }

    /// <summary>The item this one was before it was transformed (the Transformed component): the gloves worn as Fists of Stone
    /// (<see cref="World.Poe2HandWraps"/>). It is what is saved and what comes back when it is taken off.</summary>
    public Item? Original { get; init; }

    /// <summary>The saved mods this server's data does not have (null: none). Server-side only: never sent, written back
    /// with the item's save.</summary>
    public KeptMods? Kept { get; init; }

    /// <summary>The saved gems of the granted skill or of a skill gem that have no socket in this server's data (null: none), by
    /// socket index; all of a granted skill's while the server gives it no item (<see cref="World.Poe2GrantedSkillItems"/> is
    /// off). Server-side only, as <see cref="Kept"/>.</summary>
    public IReadOnlyDictionary<int, SavedItem>? KeptSupports { get; init; }

    /// <summary>The indexes in <see cref="Mods"/> of the fractured explicit mods.</summary>
    public IReadOnlySet<int> FracturedIndexes() => Mods.Select((m, i) => (m, i)).Where(p => p.m.Section == ModSection.Explicit)
        .Take(FracturedCount).Select(p => p.i).ToHashSet();

    /// <summary>Implicit, explicit and other mods, written into the Mods component per <see cref="ModSection"/>.</summary>
    public IReadOnlyList<ItemMod> Mods { get; init; } = [];

    /// <summary>A rare item's name: Words.dat keys (ObjectMagicProperties bit 8), prefix then suffix; only sent for
    /// identified items.</summary>
    public IReadOnlyList<uint> NameWords { get; init; } = [];

    /// <summary>A vendor price: (item type hash, amount) entries, Base flag bit 7 (17-npcs.md §5). Empty for items not
    /// in a shop.</summary>
    public IReadOnlyList<(uint TypeHash, uint Amount)> Price { get; init; } = [];

    /// <summary>The item's note: a Merchant's tab listing's price as the client's price dialog writes it ("~b/o 5
    /// exalted", <see cref="InstanceAsyncTradePoe2.Note"/>). Base flag bit 4; null or empty for no note.</summary>
    public string? Note { get; init; }

    /// <summary>The tier of an unidentified magic or rare item: from 2 up the client writes " (Tier N)" behind its name
    /// (build 27491293: read by 0x1429070d0 into Mods +0x248, shown by 0x142abff90, ClientStrings ItemTierDisplay). The
    /// server drops none: how often there are tiers is not known.</summary>
    public byte UnidentifiedTier { get; init; }

    /// <summary>The four item types whose data ends with an extra u16 (0x1421ebe90; the writer sends 1).</summary>
    static readonly uint[] TrailingU16 = [0x192c7aab, 0x365f206a, 0x503da850, 0x9aff2df6];

    /// <summary>Components whose slot 5 reads nothing (their vtables' slot 5 is the bare `ret` 0x1400f0f00).
    /// PoE2's Spirit (sceptres), Belt and SoulCore (runes, soul cores, talismans) are taken as data-less too (wave 70, not
    /// seen live): their values are per type (ItemSpirit, SoulCores). On build 27491293 the reader (slot 5 of the vtable
    /// the component's type creates it with) is `ret 0` for each of these.</summary>
    public static readonly HashSet<string> NoData = ["LocalStats", "AttributeRequirements", "Weapon", "Usable", "Flask", "Quest", "Shield", "RenderItem", "Wieldable",
        "Spirit", "Belt", "SoulCore"];

    // The level goes in Base when there is no Mods to hold it: an Inscribed Ultimatum and a Djinn Barya (Poe2GemRewards.DjinnBarya's HASH32).
    const uint DjinnBaryaHash = 2476637612;
    private bool OwnLevel => ItemLevel > 0 && (Components.Contains("UltimatumKey") || TypeHash == DjinnBaryaHash);

    /// <summary>Components <see cref="Payload"/> can write.</summary>
    public static readonly HashSet<string> Supported = [.. NoData, "Base", "Mods", "Armour", "Quality", "Sockets", "Charges", "Stack", "SkillGem", "Map", "MapKey", "Toggleable", "Transformed", "TamedMonster", "UltimatumKey"];

    /// <summary>The character level the item requires, sent in the Mods component (+0x2bc). The client keeps the byte
    /// it receives (it only recomputes it, 0x1421e03d0, when an item's mods change on its side) and shows it in the
    /// tooltip and checks it before equipping, so the server must send it. The Gateway sets this from the type and the
    /// mods; without it 0 is sent. <see cref="RequiredLevel"/> overrides it for one item.</summary>
    public static Func<Item, int>? LevelRequirementOf { get; set; }

    /// <summary>This item's level requirement, instead of <see cref="LevelRequirementOf"/>.</summary>
    public int? RequiredLevel { get; init; }

    /// <summary>Whether an item can be made of a type with these components. Not of a transformed one (Fists of Stone, the
    /// Energy Blades): it is written with the item it was inside, so it only comes from that item (<see cref="Original"/>).</summary>
    public static bool CanSerialize(IEnumerable<string> components) => components.All(c => c != "Transformed" && Supported.Contains(c));

    /// <summary>
    /// The item data the reader 0x1421ec390 takes (all little-endian: it reads with memcpy): u32 type hash, u16 flags
    /// (bits 0-8 → item +0x28..+0x2f, bit 4 also passed to the item ctor; bit 9 → a u64 follows), then each component's
    /// data in the type's order, then a u16 for four types.
    /// </summary>
    public byte[] Payload()
    {
        if (!Components.All(Supported.Contains)) throw new ArgumentException($"unsupported item components: {string.Join(", ", Components.Where(c => !Supported.Contains(c)))}");
        var w = new BlobWriter().U32(TypeHash).U16(0);
        foreach (string c in Components)
        {
            switch (c)
            {
                // 0x1421e69c0: u16 ItemVisualIdentity HASH16 (null → "Attempt to set visual identity to NULL"), u8 +0xc0,
                // u8 +0xc7 flags, u16 flags (low: bit0 → u8 +0xc5, bit1 flavour text u16, bit2 wide string, bit3 u32,
                // bit4 wide string, bit5 u8 n × (u32, i32), bit6 nested item, bit7 u8 n × (u32 item type, compact);
                // high: bits 0-2 → +0xc4, bit4 → 2 × u32), u8 +0xc6.
                // Bit 7 (a vendor price): u8 n, then n × (u32 item type hash, compact uint amount; 0x141fa5290 looks the type
                // up, 0x141e61010 reads the amount); stored in the Base's +0xb8 item list.
                case "Base":
                    w.U16(VisualIdentity).U8(0).U8((byte)((Corrupted ? 1 : 0) | (TwiceCorrupted ? 0x40 : 0)))
                        .U16((ushort)((Price.Count > 0 ? 0x80 : 0) | (string.IsNullOrEmpty(Note) ? 0 : 0x10) | (OwnLevel ? 1 : 0))).U8(0);
                    // Bit 0: the level of an item without Mods (+0xc5, build 27491293: 0x1429143cb), its panel's "Area Level".
                    if (OwnLevel) w.U8(ItemLevel);
                    // Bit 4: the item's note (PoE2 build 26744644, Base reader 0x1425b17b0 at 0x1425b1bf2: wide string
                    // reader 0x1421d08f0, u32 little-endian character count then UTF-16LE, into the Base's +0x60), the
                    // price a Merchant's tab lists the item at ("~b/o 5 exalted"; the price dialog 0x140c89bf0 reads it
                    // back from +0x60). Read before bit 7's price list.
                    if (!string.IsNullOrEmpty(Note))
                    {
                        w.U32((uint)Note.Length);
                        foreach (char ch in Note) w.U8((byte)ch).U8((byte)(ch >> 8));
                    }
                    if (Price.Count > 0)
                    {
                        // PoE2 (build 26744644, Base reader 0x1425b17b0 at 0x1425b1d01): bit 7 first reads a u8 (+5) and a
                        // u32 (+8) into a 0x28-byte record at the Base's +0xb8, then the same u8-counted list (its entry
                        // reader 0x1419a2c00 is the compact uint). Their meaning is unknown: 0 and 0.
                        w.U8(0).U32(0);
                        w.U8((byte)Price.Count);
                        foreach (var (type, amount) in Price)
                        {
                            w.U32(type);
                            var cw = new LoginWriter();
                            InstanceProtocol.CompactUInt(cw, amount);
                            foreach (byte b in cw.ToArray()) w.U8(b);
                        }
                    }
                    break;
                // Armour 0x1424affc0 reads u8 (0..0x20); it is stored in +0x28 (0x1424afc90 clamps to 0x1f,
                // 0x20 sets +0x2a and uses minimum bases instead of a percentile). Neither 1.0 client has a roll: the reader is
                // empty (vtable 0x143b53408 on 27491293, 0x143b6e7f0 on 1.0.1), and one more byte ends an item on the ground in "Buffer Underflow".
                case "Armour":
                    break;
                case "Mods": Poe2Mods(w); break;
                case "Quality": w.U8(Quality); break;                 // 0x1424aec50
                case "Charges": w.CompactI(Charges); break;           // 0x14249d4b0: signed compact (0x141e490e0)
                case "Stack": w.U16(StackSize); break;                // 0x1423f4b30
                // One u8, the active state (component +0x18): reader 0x142b5fc20 and writer 0x14211d3f0 on build 27491293,
                // 0x142b75fa0 and 0x14212ae90 on 27643583.
                case "Toggleable": w.U8((byte)(Active ? 1 : 0)); break;
                // Transformed (1.0: the component 0x143b52688 of 0x142b53800, read 0x142b538e0): the item it was, as item data
                // without a length (0x1429191d0). The writer (0x142b538d0) goes through it without a test: never left out.
                case "Transformed": w.Bytes((Original ?? throw new ArgumentException("a transformed item needs the item it was")).Payload()); break;
                // 0x1423f3f10 (write 0x1423f3e60): u8 +0x19, u8 +0x18, u8 flag (1: a u32 HASH32 follows, looked up in a
                // table; stored at +0x20). Zeros: the map's tier and area come from Maps.dat by its type. The 1.0
                // readers are empty (vtable 0x143b52508 on 27491293, 0x143b6d7e8 on 1.0.1).
                case "Map":
                    break;
                // MapKey 0x1424ae7c0 reads a flag byte, then optional u32/u16/u8. The generic map base already names its
                // tier; 0 sends no overrides.
                case "MapKey": w.U8(0); break;
                // An Inscribed Ultimatum (build 27491293: reader 0x142b6eda0): u8, which boss waits at the end of a key of ten trials
                // (+0x1d; 3 Deadly, 2 Cowardly, else Victorious: 0x142acc2b8, shown at ten only). What follows is read for
                // UltimatumKeyInProgress alone (type hash 0x5b66fca).
                case "UltimatumKey": w.U8(0); break;
                // PoE2's SkillGem (build 26744644: vtable 0x14352bf60, read 0x1421f7690, write 0x1421f7590): i32 — a
                // GemType 1 (support) gem's level, otherwise experience the client derives the level from (0x1421f8730,
                // ItemExperiencePerLevel; -1 = the max level + 1) — i32 the added levels (+0x34, GemLevelBonus), u32 the GemEffects index (+0x30), u8 flags
                // (+0x10), u8 the usable weapon sets (+0x38, GemWeaponSets), u16 the captured monster's MonsterVarieties HASH16
                // (+0x12; 1.0: 0x14290ba20 looks it up in SpectreOverrides and keeps at +0x14 what the companion is).
                case "SkillGem": w.I32(GemExperience).I32(GemLevelBonus).U32((uint)GemVariant)
                    .U8((byte)((GemFlags & ~0x20) | (GemVariant > 0 ? 0x20 : 0))).U8(GemWeaponSets).U16(Tamed?.Variety ?? 0); break;
                // Its own modifiers, as any magic properties (1.0 read 0x142b77c80 -> 0x1429289a0, write 0x142b77c70). The client
                // fills it from the beast's explicit list (0x140f5be18), and shows it as "Monster Modifiers:".
                case "TamedMonster": MagicProperties.Write(w, Tamed?.Rarity ?? 0, identified: true, Tamed?.Mods ?? []); break;
                // 0x1421e2e20: u8 = bit0/bit1 (special, nothing more) | socket count << 2 | link group count << 5; per socket
                // u8 colour << 1 | has gem, then the gem (item data without the length prefix); then a u8 per link group
                // (assumed: the group's socket count).
                case "Sockets":
                    int n = Math.Min(Sockets.Count, 6);
                    var links = Links ?? [.. Enumerable.Repeat((byte)1, n)];
                    w.U8((byte)(n << 2 | Math.Min(links.Count, 7) << 5));
                    foreach (var s in Sockets.Take(n))
                    {
                        w.U8((byte)((byte)s.Colour << 1 | (s.Gem is null ? 0 : 1)));
                        if (s.Gem is not null) w.Bytes(s.Gem.Payload());
                    }
                    foreach (byte g in links.Take(7)) w.U8(g);
                    break;
            }
        }
        if (Array.IndexOf(TrailingU16, TypeHash) >= 0) w.U16(1);
        return w.ToArray();
    }

    /// <summary>Mods +0x263. The value 7 lets the client use an equipped item's skills.</summary>
    public const byte Poe2Usable = 7;

    /// <summary>
    /// PoE2's Mods component (read 0x1421e3420, write 0x1421e3100; vtable 0x1435151f8): u8 item level (+0x240), u8 level
    /// requirement (+0x244), u8 usable (+0x263, <see cref="Poe2Usable"/>), u8 flags (bit 0 → +0x264, bit 1 +0x265, bit 2 +0x266, bit 3 → +0x268 and a u8
    /// +0x269, bit 4 +0x26a, bit 5 → u16, u16, u8, bit 6 +0x26c, bit 7 +0x24c), two u8-counted lists of nested items (0x1429070d0, build 27491293: the first fills +0x210, the second +0x228),
    /// the magic properties (0x1423c2ee0: u16 flags, u8 +0x7a, then lists by flag), then for unidentified items one u8
    /// (+0x248, <see cref="UnidentifiedTier"/>). Bit 0 is mirrored, bit 6 sanctified, bit 7 Hinekora's Lock (1.0 reader 0x1429070d0). On build 26744644 the
    /// reader is 0x1421f3870 and the magic properties 0x1423d3830, whose mods carry an extra u8 (MagicProperties.Write;
    /// wave 39).
    /// </summary>
    void Poe2Mods(BlobWriter w)
    {
        w.U8(ItemLevel).U8((byte)Math.Clamp(RequiredLevel ?? LevelRequirementOf?.Invoke(this) ?? 0, 0, 255)).U8(Poe2Usable)
            .U8((byte)((Mirrored ? 0x1 : 0) | (Siphon is not null ? 0x20 : 0) | (Sanctified ? 0x40 : 0) | (Foresight != 0 ? 0x80 : 0)));
        if (Siphon is { } siphon) w.U16(siphon.Incubator).U16(siphon.Kills).U8(siphon.Level);
        var skills = Identified ? SentSkills : UnidentifiedSkills;
        w.U8((byte)skills.Count);
        foreach (var skill in skills) w.Bytes(skill.Payload());
        w.U8(0);
        MagicProperties.Write(w, (byte)Rarity, Identified, Mods, NameWords, u7a: FracturedCount, quality: SentKindQuality > 0 && QualityType is { Tag.Length: > 0 } kind ? (kind.Row, SentKindQuality) : null);
        if (!Identified) w.U8(UnidentifiedTier);
    }

    /// <summary>The item as inventories and other messages carry it (0x1421ec1d0 / 0x1421ec2c0): u16 big-endian length,
    /// then <see cref="Payload"/>.</summary>
    public byte[] Wire() => new LoginWriter().Blob(Payload()).ToArray();
}

/// <summary>A visual slot for <see cref="CharacterPreviewPoe2.Record"/> and equipment updates.</summary>
public sealed record VisibleItem(byte Slot, ushort VisualIdentity, byte Stance = 0xff, byte Type = 1)
{
    /// <summary>
    /// A worn skin (the first reference, 0x1424f3fc0 → entry +0x18): the cosmetic's ItemVisualIdentity HASH16 and its
    /// MTXTypeGameSpecific HASH32, which the client also looks up for tiered cosmetics. 0 shows the item's own art.
    /// </summary>
    public ushort SkinVisual { get; init; }
    public uint SkinHash { get; init; }

    /// <summary>A worn effect (the second reference, 0x1424f4250 → entry +0x40): an ItemVisualEffect HASH16 (weapon
    /// effects) and its MTXTypeGameSpecific HASH32; 0 for none.</summary>
    public ushort EffectVisual { get; init; }
    public uint EffectHash { get; init; }

    /// <summary>The record names only the art it shows (+0x18) and no item of its own (+0x68 stays 0): the arrow and the
    /// default quiver of a bow (<see cref="World.Poe2QuiverLooks"/>).</summary>
    public bool ArtOnly { get; init; }

    /// <summary>The first of the record's last three bytes (+0x78), the sheath type; 0 takes the item class's own.</summary>
    public byte Sheath { get; init; }

    /// <summary>An empty slot (tag 0): what clears an unequipped item from the model. A slot left out of the list keeps
    /// whatever the model showed before.</summary>
    public static VisibleItem Empty(byte slot) => new(slot, 0);
}

/// <summary>An item at a grid cell of an inventory. <see cref="Id"/> identifies it within the inventory (the client keeps
/// a map by id and drops duplicates).</summary>
public sealed record InventoryItem(uint Id, byte X, byte Y, Item Item);
