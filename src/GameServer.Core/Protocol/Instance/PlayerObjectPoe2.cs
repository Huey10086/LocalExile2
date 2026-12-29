namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The smallest component blob for a PoE2 player object (`Metadata/Characters/{class}`, base Character.ot), read by
/// 0x141e712a0: u8 object flags, base data (0x141e715a0), each component's vtable +0x98 deserializer in the object's
/// component order, then tasks. Order and sizes were traced live with Frida (2026-11-03, PORTING-POE2.md wave 10):
/// Positioned 17, Stats 13, Pathfinding 0, Buffs 2, Life 125, Animated 1, Player 39, PlayerClass 0, Inventories 2,
/// Actor 40 (sizes with no stats and an empty name). The position, the stats, the life, energy shield and mana pools,
/// and the Player component's name, class and experience are mapped; everything else is sent as zeros, which the client
/// accepts (the HUD shows the three pools).
/// </summary>
/// <param name="ClassRow">Characters.datc64 row (<see cref="Accounts.Poe2Classes"/>); 1 is the Witch. In the blob the ascendancy may be
/// packed on top (<see cref="InstancePassivesPoe2.ClassByte"/>): the client unpacks both.</param>
/// <param name="Experience">The client derives the level from it (0x141dd1360 → +0x204), as PoE1 does.</param>
/// <param name="Stats">Final stat values by client key (<see cref="Poe2CharacterStats"/>): the character panel and the
/// HUD's maximums show them.</param>
/// <param name="Skills">The Actor's granted skills (<see cref="ActorSkillsPoe2"/>): the skill bar offers them.</param>
/// <param name="Visible">What the model wears, by visual slot (<see cref="Login.CharacterPreviewPoe2"/>).</param>
/// <param name="QuestFlags">The character's quest flags (QuestFlags rows) in the Player component's first flag set
/// (<see cref="InstanceQuestsPoe2"/>); the session sends them again with 0x2f9 anyway.</param>
/// <param name="WeaponSet">The active weapon set, from 0 (the Stats component's +0x168; PORTING-POE2.md wave 48).</param>
public sealed record PlayerObjectPoe2(int GridX, int GridY, uint Life, uint EnergyShield = 0, uint Mana = 0,
    string Name = "", byte ClassRow = 1, uint Experience = 0, IReadOnlyList<(uint Key, int Value)>? Stats = null,
    IReadOnlyList<GrantedSkillPoe2>? Skills = null, IReadOnlyList<VisibleItem>? Visible = null,
    IReadOnlyCollection<int>? QuestFlags = null, byte WeaponSet = 0)
{
    /// <summary>The Player component's second flag set, taken to be the league quest flags as PoE1's (bits, id − 1:
    /// <see cref="World.Poe2Benches.LeagueBits"/>; wave 106, not seen live). Null or empty: an empty set.</summary>
    public IReadOnlyCollection<int>? LeagueQuestFlags { get; init; }

    /// <summary>The Player component's input device (+0x44f; 1.0.1 only): <see cref="PlayerInputPoe2.Gamepad"/>, or 0 for the mouse.</summary>
    public byte InputDevice { get; init; }

    /// <summary>The Runic Ward: full, the maximum among <see cref="Stats"/>.</summary>
    public uint Ward => (uint)Math.Max(0, (Stats ?? []).FirstOrDefault(s => s.Key == Poe2CharacterStats.MaximumWard).Value);

    /// <summary>The Divinity: full, as the ward.</summary>
    public uint Divinity => (uint)Math.Max(0, (Stats ?? []).FirstOrDefault(s => s.Key == Poe2CharacterStats.MaximumDivinity).Value);

    /// <summary>The stats that differ between the weapon sets, one list per set
    /// (<see cref="World.Poe2Equipment.WieldableStats"/>). Null: none.</summary>
    public IReadOnlyList<IReadOnlyList<(uint Key, int Value)>>? WeaponSetStats { get; init; }

    // The stats of a set's list: the base's and the set's own; a value of 0 is left out, as the base leaves them out.
    IReadOnlyList<(uint Key, int Value)>? StatsOf(int set) => WeaponSetStats is { } own && set < own.Count
        ? [.. Stats ?? [], .. own[set].Where(s => s.Value != 0)] : Stats;

    /// <summary>The blob's length with an empty name, no skills and nothing worn; each name character adds two bytes.</summary>
    public static int BlobLength => Poe2Build.Is100 ? 269 : 246;

    /// <summary>Where the Player component starts in the blob.</summary>
    public static int PlayerOffset => Poe2Build.Is100 ? 178 : 164;

    public byte[] Blob()
    {
        var w = new BlobWriter();
        w.U8(0x02);         // object flags (bit0 → +0x8d|1, bit1 → +0x8d|4: in the wake zone)
        w.U8(0);            // base data entry count
        // Positioned (0x141dd89a0): i32 x, i32 y, f32 rotation, u16 +0x1e0, three flag bytes (PoE1 had two). The type's
        // +0x29 prefix is off. The client clamps the position to the area (size × 23).
        w.I32(GridX).I32(GridY).F32(0).U16(0).U8(0).U8(0).U8(0);
        // Stats (0x142181160): compact count of (compact key, compact value) pairs as PoE1 (0x1426acb60 sets each),
        // then 12 bytes. Build 26744644 (reader 0x1421915b0, wave 48): with weapon sets (the type data's +0x20) u8 the
        // active set (+0x168), u8, 3 × u8, u8 count of per-set stat lists (0x142192270), u32 +0x1b0, u8 +0x1b4, u8 +0x1b5.
        // The tail (0x1421915b0): u8 active weapon set, four u8, u8 n weapon-set stat lists × (u8 id, a stat list), u32,
        // u8, u8. Two lists (0x40, 0x41: set I and II) with the base's stats: the Life pools listen only to the weapon-set
        // lists (0x141e0baf0), so a later 0x1d3 reaches the maximums (with none, life, mana and shield maximums moved
        // only on the next entry, live 2026-11-29; 0x141d99a00 → each pool's +0x38), and the gems' attribute check read
        // an empty one as no intelligence. Every player 0x1d3 goes to all three (InstanceCombatPoe2.PlayerStatsUpdate).
        w.Stats(StatsOf(WeaponSet)).U8(WeaponSet).U8(0).U8(0).U8(0).U8(0).U8((byte)Math.Max(InstanceCombatPoe2.WeaponSetLists.Length, WeaponSetStats?.Count ?? 0));
        for (int set = 0; set < Math.Max(InstanceCombatPoe2.WeaponSetLists.Length, WeaponSetStats?.Count ?? 0); set++) w.U8(InstanceCombatPoe2.WeaponSetList(set)).Stats(StatsOf(set));
        w.U32(0).U8(0).U8(0);
        w.U16(0);           // Buffs (0x141db5080): count
        // Life (0x141d8c260): pool +0x1a8 (life; current life is the first u32, ≤ 0 runs the death path 0x141d87120),
        // base +0x200, pool +0x240 (energy shield), base +0x298, pools +0x2e0 (mana: the HUD showed 30 sent here, live
        // 2026-11-03) and +0x330, a fixed array of three (u32, i16) at +0x380, one more (u32, i16) at +0x398, flags u8.
        // Pool = u32 current, u32, u16, u32, u32 (as PoE1); base = 14 bytes.
        // Build 26744644 (reader 0x141d99920, constructor 0x141d93aa0, cost check 0x141d9b090): life +0x1a8 (long pool),
        // mana +0x200 (short pool), energy shield +0x240, rage +0x298 (short), ward +0x2e0, divinity +0x330. Mana in the
        // ward pool left the orb at 0, regenerating by itself (live 2026-11-29).
        Pool(w, Life); ShortPool(w, Mana);
        Pool(w, EnergyShield); w.Zeros(14);
        // 1.0 (0x1421edba0): a short pool more (+0x2e0) after rage, then ward (+0x330) and divinity (+0x380).
        w.Zeros(Poe2Build.LifeExtra);
        Pool(w, Ward); Pool(w, Divinity);
        w.Zeros(3 * 6).Zeros(6).U8(0);
        w.U8(0);            // Animated (0x141da66c0): flags
        // Player (0x141dcf4a0): u32-counted UTF-16 name (0x1421c04a0 → +0x1b0), u8 Characters row (PlayerClass +0x158),
        // u32 experience, u32 +0x1d0, u32 +0x1d4, u16 +0x200, u16 +0x202, two flag sets (0x141deebf0, u16 count), 5 raw
        // bytes +0x278, two u16 dat keys (+0x280, +0x290), u8 flags (bits 0-3), u8 +0x205, u8 +0x3e7, u8 count of u32,
        // u8 count (0x141deecb0). 35 bytes after an empty name.
        w.WStr32(Name).U8(ClassRow).U32(Experience);
        w.Zeros(12);
        // 1.0.0 (reader 0x1420dd180): a u64 (+0x1d0) before the flag sets, and six raw bytes (+0x280) instead of five.
        if (Poe2Build.Is100) w.Zeros(8);
        InstanceQuestsPoe2.WriteFlagSet(w, QuestFlags ?? []);   // the quest flags (wave 27)
        // The second set: the league quest flags (PoE1's order; wave 106, only with Game_POE2_BENCHES), else empty.
        if (LeagueQuestFlags is { Count: > 0 } league) InstanceQuestsPoe2.WriteFlagSet(w, league);
        else w.U16(0);
        // 1.0.1 (reader 0x1420f49b0): the six bytes, two u16 keys, u8 flags and u8 +0x20d, then the input device (+0x44f, 0x1420f4f19).
        if (Poe2Build.Is101) w.Zeros(11).U8(InputDevice).Zeros(3);
        else w.Zeros(Poe2Build.Is100 ? 15 : 14);
        // Inventories (vtable 0x1434c8c38, read 0x141d82bc0): u8 count of (u8 visual slot, the character screen's
        // record 0x1426c41a0), then a u8 count of a second list (none).
        w.U8((byte)(Visible?.Count ?? 0));
        foreach (var item in Visible ?? []) { w.U8(item.Slot); Login.CharacterPreviewPoe2.Record(w, item); }
        w.U8(0);
        // Actor (0x1416d8210 → body 0x142147300): three (u8, u8, WStr32) entries, then 0x142149510's flags byte f0 and,
        // on create, the skill list; 40 bytes in all with no skills while alive (48 at zero life). The entries are the
        // hands' weapon types (+0x2c8 main, +0x2cc off, stride 0x28): ItemClasses row + 1, what a skill's
        // WeaponRequirements are checked against (0x141e859c0 → 0x141e85dc0). The first is the one used without weapon
        // sets. Sending the club's 13 here (or in all three) did not make Mace Strike usable (live 2026-11-04).
        // One for each weapon set: the client looks into the active set's. With set I's alone a copy of the player made in set II (Mirage
        // Deadeye) had empty hands and used none of the shots it was sent (lab 2026-12-27: 0 of 116, in set I 115 of 115).
        for (int set = 0; set < 3; set++) w.U8(HandType(set)).U8(0).WStr32("");
        w.U8(InstanceGemsPoe2.ActorKeepsAim);
        ActorSkillsPoe2.WriteList(w, Skills ?? []);
        w.Zeros(14);
        w.U8(0);            // tasks (0x141e7dd60)
        return w.ToArray();
    }

    /// <summary>The main hand's weapon type (<see cref="VisibleItem.Type"/>), 0 without a weapon.</summary>
    public byte MainHandType => HandType(0);

    // Weapon1, Weapon2 and Weapon3 are the visual slots 0, 2 and 4.
    private byte HandType(int set) => Visible?.FirstOrDefault(v => v.Slot == Login.CharacterPreviewPoe2.Weapon1 + 2 * set)?.Type ?? 0;

    private static void Pool(BlobWriter w, uint current) => w.U32(current).U32(0).U16(0).U32(0).U32(0);

    // A short pool (mana, rage): u32 current, u32 reserved, u16 reserved permyriad, u32; the long pool adds a u32.

    private static void ShortPool(BlobWriter w, uint current) => w.U32(current).U32(0).U16(0).U32(0);
}
