using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>An attack skill's weapon values, from the stats the server granted it (<see cref="Poe2StartingSkills"/>):
/// damage per hit, the attack time and the reach in cells. A <paramref name="Projectile"/> (a weapon's spell) flies
/// from the player: it hits <paramref name="Range"/> cells away at most, after its flight.</summary>
/// <param name="Ranged">A weapon's projectile (a bow's or crossbow's attack, K2): a <paramref name="Projectile"/> whose
/// hit is an attack's (physical, main hand), not a spell's; <paramref name="Range"/> is in cells.</param>
public sealed record AttackPoe2(int MinimumDamage, int MaximumDamage, int AttackMs, int Range, bool Projectile = false,
    bool Ranged = false)
{
    /// <summary>The main hand's WieldableClasses row in a skill's stats (0 unarmed), what a skill's weapon requirement checks.</summary>
    public static int WieldableOf(GrantedSkillPoe2 skill) =>
        (skill.Stats ?? []).FirstOrDefault(s => s.Key == Poe2StartingSkills.MainHandWeaponType).Value;

    /// <summary>How far a bow's or crossbow's projectile flies, in cells (ours, as the weapons' spells).</summary>
    public const int RangedAttackRange = Poe2StartingSkills.SpellProjectileRange;

    /// <summary>The attack of a skill whose stats carry a main-hand damage range and attack time, or the spell the server
    /// knows it by, else null (the dodge roll has no stats). With a bow or a crossbow in the main hand
    /// (<see cref="Poe2StartingSkills.MainHandWeaponType"/>) the attack is <see cref="Ranged"/>.</summary>
    public static AttackPoe2? Of(GrantedSkillPoe2 skill)
    {
        if (skill.Spell is { } spell) return spell;
        var stats = (skill.Stats ?? []).ToDictionary(s => s.Key, s => s.Value);
        if (!stats.TryGetValue(Poe2StartingSkills.MainHandMinimumTotalDamage, out int min) ||
            !stats.TryGetValue(Poe2StartingSkills.MainHandMaximumTotalDamage, out int max) ||
            !stats.TryGetValue(Poe2StartingSkills.MainHandBaseWeaponAttackDurationMs, out int ms)) return null;
        int range = stats.GetValueOrDefault(Poe2StartingSkills.MainHandMaximumAttackDistance, Poe2StartingSkills.UnarmedAttackDistance);
        bool ranged = stats.GetValueOrDefault(Poe2StartingSkills.MainHandWeaponType) is World.Poe2Items.BowWieldable or World.Poe2Items.CrossbowWieldable;
        return new(min, Math.Max(min, max), ms, ranged ? RangedAttackRange : range, ranged, ranged);
    }
}

/// <summary>PoE2 hits and life (PORTING-POE2.md, wave 22).</summary>
public static class InstanceCombatPoe2
{
    public const ushort LifeUpdateId = 0x1cf;

    /// <summary>The Life component's pools in <see cref="LifeUpdate"/> (handler 0x141d8ea60): 0 life (+0x1a8), 1 +0x200,
    /// 2 energy shield (+0x240), 3 +0x298, 4 mana (+0x2e0), 5 +0x330.</summary>
    public const byte LifePool = 0, EnergyShieldPool = 2, ManaPool = 1, WardPool = 4, DivinityPool = 5;   // build 26744644: 1 is mana (4 is ward; handler 0x141d9c120)

    // The flags byte's field bits (reader 0x141f6cb20); the low 3 bits are the pool.
    const byte HasCurrent = 0x80, HasU24 = 0x40, HasU28 = 0x20, HasU2e = 0x10;

    /// <summary>
    /// S→C 0x1cf (world group, read 0x141f6cb20; the world handler routes 0x1cf–0x1d1 and 0x296 to the Life component's
    /// 0x141d8ea60), PoE1's life update 0x1b1 made compact: object header, u8 flags (pool in bits 0–2; bit 7: a compact
    /// current value, bit 6: u32 → +0x24, bit 5: u32 → +0x28, bit 4: u16 → +0x2e; all big-endian), u8 (+0x30, passed to
    /// the death slot), then the fields. The pool store 0x141d88f20 copies every field whether sent or not, so all are
    /// sent (0 as in the blob). For the life pool, life going from ≥ 1 to ≤ 0 calls the owner's death slot (vtable
    /// +0x130), and back above 0 its revive slot (+0x158), as in PoE1.
    /// </summary>
    public static byte[] LifeUpdate(uint objectId, int current, byte pool = LifePool, byte reason = 0) =>
        LifeUpdate(objectId, current, pool, reason, 0);

    /// <summary>The same with <paramref name="fraction"/> (+0x24, a float), which the client adds to the current value: its own
    /// drain and recovery keep the part of a point there (InstanceSessionPoe2.LifeDrain.cs).</summary>
    public static byte[] LifeUpdate(uint objectId, int current, byte pool, byte reason, float fraction)
    {
        var w = new LoginWriter().U16(LifeUpdateId).U32(objectId).U32(0).U8(0).U16(0)
            .U8((byte)(HasCurrent | HasU24 | HasU28 | HasU2e | (pool & 7))).U8(reason);
        InstanceProtocol.CompactInt(w, current);
        return w.U32(BitConverter.SingleToUInt32Bits(fraction)).U32(0).U16(0).ToArray();
    }

    /// <summary>What <see cref="LifeUpdate(uint, int, byte, byte, float)"/> wrote, or null for another message.</summary>
    internal static (uint ObjectId, byte Pool, byte Reason, int Current, float Fraction)? ReadLifeUpdate(byte[] message)
    {
        int at = 15;
        if (message.Length < 26 || (message[0] << 8 | message[1]) != LifeUpdateId || (message[13] & 0xf0) != (HasCurrent | HasU24 | HasU28 | HasU2e)
            || !InstanceMovementPoe2.TryReadCompactInt(message, ref at, out int current) || message.Length != at + 10) return null;
        return (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(2)), (byte)(message[13] & 7), message[14], current,
            System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(message.AsSpan(at)));
    }

    /// <summary>Whether a message sets an object's life to 0 (<see cref="LifeUpdate(uint, int, byte, byte)"/>).</summary>
    internal static bool IsDeath(byte[] message, out uint objectId)
    {
        bool death = message.Length > 15 && (message[0] << 8 | message[1]) == LifeUpdateId && (message[13] & 7) == LifePool && (message[13] & HasCurrent) != 0 && message[15] == 0;
        objectId = death ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(2)) : 0;
        return death;
    }

    public const ushort StatsUpdateId = 0x1d3;

    /// <summary>Stats keys (Stats.datc64 row + 1): hide_mini_life_bar.</summary>
    public static uint HideMiniLifeBar => 0x2675u;

    /// <summary>is_hidden_monster (1.0): the client's choice of what the mouse is over (0x1401ef0d0) leaves such a monster out, its life
    /// bar (0x1402a6895) and buffs' looks (0x14189da00) are not shown; it is still drawn.</summary>
    public const uint IsHiddenMonster = 0x365;

    /// <summary>monster_inside_monolith (1.0); the client reads it once (0x141b5f359), what for is not known.</summary>
    public static uint MonsterInsideMonolith => 0x126fu;

    /// <summary>
    /// S→C 0x1d3 (world group, read 0x141f6de60; the world handler routes 0x1d3–0x1d7 to the Stats component's
    /// 0x1421820a0), PoE1's 0x1b3 with a u8 after the object header: u8 (+0x20, 0 here), compact count, then per stat a
    /// compact key and a compact signed value.
    /// </summary>
    public static byte[] StatsUpdate(uint objectId, IReadOnlyList<(uint Key, int Value)> stats, byte list = 0)
    {
        var w = new LoginWriter().U16(StatsUpdateId).U32(objectId).U32(0).U8(0).U16(0).U8(list);
        InstanceProtocol.CompactUInt(w, (uint)stats.Count);
        foreach (var (key, value) in stats)
        {
            InstanceProtocol.CompactUInt(w, key);
            InstanceProtocol.CompactInt(w, value);
        }
        return w.ToArray();
    }

    /// <summary>The player's weapon-set stat lists (the u8 of 0x1d3): set I and II (PlayerObjectPoe2's Stats tail).</summary>
    public static readonly byte[] WeaponSetLists = [0x40, 0x41];

    /// <summary>The list of any set, the third's (0x42) too. A list the client does not have yet it makes when it is told of it
    /// (0x14256c730).</summary>
    public static byte WeaponSetList(int set) => (byte)(0x40 | set);

    /// <summary>The stats of a monster or a minion: with weapon sets (the Squire) to every list, as the player's.</summary>
    public static IEnumerable<byte[]> StatsUpdate(uint objectId, bool weaponSets, IReadOnlyList<(uint Key, int Value)> stats) =>
        weaponSets ? PlayerStatsUpdate(objectId, stats) : [StatsUpdate(objectId, stats)];

    public const ushort SpiritReservationId = 0x1d0;

    /// <summary>S→C 0x1d0 (1.0: wire 0x1e3, reader 0x14246f0c0; the Life component's case 0x1421f12a1): object header, u8 weapon set (its Spirit
    /// pool: +0x3d0, 0x28 each), u32 Spirit reserved (the pool's +0x18), u16 reserved permyriad of the maximum (+0x1c). The
    /// pool's maximum (+0x20) is the set's stat spirit. The HUD, the skill panel and the costs take what is reserved from
    /// here (0x140280b10), not from the stat spirit_reserved. The creation blob has the same u32, u16 for each of the three
    /// (0x1421edba0).</summary>
    public static byte[] SpiritReservation(uint objectId, byte weaponSet, int reserved, ushort permyriad = 0) =>
        new LoginWriter().U16(SpiritReservationId).U32(objectId).U32(0).U8(0).U16(0).U8(weaponSet).U32((uint)reserved).U16(permyriad).ToArray();

    /// <summary>The player's stats: the base list, then each weapon-set list with the same values. Some readers take the
    /// active set's list (the Life pools' maximums), others its own entries only: live 2026-11-29 with empty set lists the
    /// gems' attribute check failed ("9 Intelligence required (Current Intelligence: 26)"). Every player update goes to all
    /// three, so no list shadows another with an old value.</summary>
    /// <param name="perSet">What differs between the weapon sets (<see cref="World.Poe2Equipment.WieldableStats"/>): each
    /// goes to its own set's list, the <paramref name="active"/> set's to the base list too.</param>
    public static IEnumerable<byte[]> PlayerStatsUpdate(uint playerId, IReadOnlyList<(uint Key, int Value)> stats,
        IReadOnlyList<IReadOnlyList<(uint Key, int Value)>>? perSet = null, byte active = 0)
    {
        yield return StatsUpdate(playerId, With(active));
        for (int set = 0; set < Math.Max(WeaponSetLists.Length, perSet?.Count ?? 0); set++) yield return StatsUpdate(playerId, With(set), WeaponSetList(set));

        IReadOnlyList<(uint Key, int Value)> With(int set) => perSet is null || set >= perSet.Count ? stats : [.. stats, .. perSet[set]];
    }

    public const ushort DeathScreenId = 0x6d, ResurrectId = 0x6c;

    /// <summary>C→S 0x6c (4 bytes): the death screen's button, PoE1's 0x54 with a u8 more. Live 2026-11-04 "Resurrect at
    /// Checkpoint" sent 00 00 (the client hides the panel itself).</summary>
    public static bool IsResurrect(ReadOnlySpan<byte> m) =>
        m.Length >= 4 && m[0] == ResurrectId >> 8 && m[1] == (ResurrectId & 0xff);

    /// <summary>
    /// S→C 0x6d (instance group, read 0x142154590; the dispatcher's case 0x12 at 0x142123e6f fires the listeners at
    /// instance +0x12f0 → in-game 0x141010240 → a task → HUD vtable +0x5c0 0x140fee6d0 → the "death_screen" panel at
    /// HUD +0xa88, setup 0x1403b0f60): PoE1's death screen 0x55 with a u8 first and no trailing fields. u8 (+0x10), u8
    /// flags: bit0 → +0x1a, bit1 → +0x1b, bit2 → +0x18, bit3 → +0x19 (hides the panel), bit4 → +0x1c. The panel takes
    /// (bit2, bit0, bit1).
    /// </summary>
    public const byte HideDeathScreen = 0x08;

    public static byte[] DeathScreen(byte flags = 0) => new LoginWriter().U16(DeathScreenId).U8(0).U8(flags).ToArray();
}
