using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// PoE2's gem window (PORTING-POE2.md, wave 30, written without a live test): an uncut gem is cut into a skill gem
/// that sits in a skill slot and grants its skill. C→S 0x5f cuts a gem, 0x60 cuts it into a chosen slot; the skill
/// reaches the client as an Actor component update with the whole skill list and a 0x66 merge.
/// </summary>
public static class InstanceGemsPoe2
{
    public const ushort CutGemId = 0x5f, CutGemIntoSlotId = 0x60, CutSupportGemId = 0x61;
    public const int CutGemIntoSlotLength = 20, CutSupportGemLength = 25;

    /// <summary>15 bytes on build 26744644, 29 on 1.0 (writer 0x142160260: three u32 and two u8 more).</summary>
    public static int CutGemLength => 29;

    /// <summary>A cut request: <paramref name="Key"/> names the chosen gem (<see cref="Poe2Gems.Resolve"/>), the uncut
    /// gem is <paramref name="ItemId"/> in <paramref name="InventoryId"/>; <paramref name="Target"/> is the slot asked
    /// for with 0x60, null with 0x5f. 1.0's 0x5f names the skill slot its window was opened from (<paramref name="Slot"/>),
    /// 0x61 the socket the support goes into (<paramref name="Into"/>).</summary>
    public sealed record CutGem(uint Key, uint InventoryId, uint ItemId, uint? Target, uint? Slot = null, CutSocket? Into = null);

    /// <summary>A socket a support gem is cut into: of the skill gem <paramref name="ItemId"/> in <paramref
    /// name="InventoryId"/>, or of that item's <paramref name="GrantedSkill"/> (<see cref="Absent"/> without);
    /// <paramref name="Socket"/> is <see cref="Absent"/> when none was chosen.</summary>
    public sealed record CutSocket(uint InventoryId, uint ItemId, byte GrantedSkill, byte Socket);

    /// <summary>What an optional u8 of a cut request holds when it is not there.</summary>
    public const byte Absent = 0xff;

    /// <summary>
    /// C→S 0x5f (15 bytes; builder 0x140a4ca20 at 0x140a4d1f1, vtable 0x1434e5198, writer 0x141f388f0 "2 1 4 4 4"): u8
    /// route, u32 BE the selected entry's +0x8c (the gem), u32 BE the uncut gem's inventory (the window's +0x424, an
    /// inventory id looked up with 0x141cf1b70), u32 BE its item (+0x428). C→S 0x60 (20 bytes; 0x142113800, writer
    /// 0x141f39f80 "2 1 4 4 4 4 1"): u8 route, u32 BE inventory, u32 BE item, u32 BE the target, u32 BE the gem, u8.
    /// On 1.0 0x5f goes on with u32 × 3, u8 × 2: the inventory, x and y of the cell the window was opened from (window +0x42c,
    /// +0x430, +0x434, filled by 0x140b8a6a0, which takes an empty cell of the skill slots only), the granted skill and the
    /// socket (+0x438, +0x440); all 0 and 0xff when it was opened from the bag.
    /// The field order is the builders' store order, not seen on the wire yet. C→S 0x61 (25 bytes; 1.0's writer 0x1421607e0,
    /// builder 0x1424f8c80): u8 route, u32 BE the gem, inventory and item as 0x5f, u32 BE the inventory and u32 BE the item
    /// of a skill gem to put the support in (0, 0: none chosen), u8, u8 (0xff: absent). 1.0's window sends this one, never
    /// 0x5f, while it offers support gems (+0x448 is 1: 0x140b8de05, sent at 0x140b8e092 without a skill gem and at
    /// 0x140b8dfc7 with one: then the last u8 is the socket chosen, or that of a lower support of the same family,
    /// 0x140f62af0). Null for any other message.
    /// </summary>
    public static CutGem? ReadCutGem(ReadOnlySpan<byte> m)
    {
        if (m.Length == CutGemLength && m[0] == 0 && m[1] == CutGemId)
            return new(U32(m[3..]), U32(m[7..]), U32(m[11..]), null,
                U32(m[15..]) == SkillSlotsInventoryId && m[27] == Absent && m[28] == Absent ? U32(m[19..]) : null);
        if (m.Length == CutGemIntoSlotLength && m[0] == 0 && m[1] == CutGemIntoSlotId)
            return new(U32(m[15..]), U32(m[3..]), U32(m[7..]), U32(m[11..]));
        if (m.Length == CutSupportGemLength && m[0] == 0 && m[1] == CutSupportGemId)
            return new(U32(m[3..]), U32(m[7..]), U32(m[11..]), null,
                Into: U32(m[15..]) == 0 && U32(m[19..]) == 0 ? null : new(U32(m[15..]), U32(m[19..]), m[23], m[24]));
        return null;
    }

    static uint U32(ReadOnlySpan<byte> m) => BinaryPrimitives.ReadUInt32BigEndian(m);

    /// <summary>A click on a socket of an item (wave 46): the item <paramref name="ItemId"/> in <paramref
    /// name="InventoryId"/> and its zero-based <paramref name="Socket"/>. Place moves the held item into the socket.</summary>
    public sealed record SocketClick(bool Place, uint InventoryId, uint ItemId, uint Socket, byte InherentSkill = byte.MaxValue);

    /// <summary>
    /// The socket panel's messages on build 26744644 (static, 2026-11-29). The socket element (0x140a8aca0 /
    /// 0x140a8aed0, the gem panel 0x140aa4f73) keeps its item's inventory at +0x318, the socket index at +0x31c (checked
    /// below 6), a second index at +0x328 (−1 normally) and gets the item id from 0x140a88d40.
    /// C→S 0x39 (18 bytes; builders 0x1421230c0 and, with +0x328 set, 0x1421232d0; vtable 0x1434fc8e8): u8
    /// route, u32 BE inventory, u32 BE item, u32 BE socket, u8 the second index (0xff without), u16.
    /// C→S 0x38 (19 bytes; 0x1421231c0 / 0x142123350; vtable 0x1434fbf10): u8 route, u32 BE inventory, u32 BE
    /// item, u32 BE socket, u8 (the panel's 0x142e9db68 key state bit 15, or 0), u8 the second index (0xff), u16.
    /// They have the length and id of wave 31's grid pick up and place, which this build sends as 0x2a / 0x2c; the
    /// session takes them as socket clicks on skill gems and Bejewelled equipment. On 1.0 build 27491293 a Ruby
    /// placed into Echo sent wire 0x3e (code 0x39), removal sent wire 0x3d (code 0x38). Preserve the archived
    /// profile's convention and leave non-socket grid handlers alone.
    /// </summary>
    public static SocketClick? ReadSocketClick(ReadOnlySpan<byte> m)
    {
        if (m.Length == InstanceItemsPoe2.PlaceLength && m[0] == 0 && m[1] == InstanceItemsPoe2.PlaceId)
            return new(false, U32(m[3..]), U32(m[7..]), U32(m[11..]), m[^3]);
        if (m.Length == InstanceItemsPoe2.PickUpLength && m[0] == 0 && m[1] == InstanceItemsPoe2.PickUpId)
            return new(true, U32(m[3..]), U32(m[7..]), U32(m[11..]), m[^3]);
        return null;
    }

    /// <summary>The support sockets a cut skill gem has (PoE2 gems start with two; Jeweller's Orbs, not modelled, add
    /// up to five). Their kind: <see cref="Poe2Items.SupportSocketColour"/>.</summary>
    public const int SupportSocketCount = 2;

    /// <summary>The most a skill gem can have (a Perfect Jeweller's Orb: five).</summary>
    public const int MaximumSupportSockets = 5;

    /// <summary>Stats key of <c>mana_cost</c> (Stats row 10945 + 1, virtual) and <c>base_mana_cost</c> (10946 + 1) on
    /// build 26744644. The skill's cost getter 0x141e953b0 reads the skill's stats (+0x170, the record's stats list over
    /// its source) through 0x141e958c0: mana_cost, life_cost 0x3333, es_cost 0x3659, rage_cost 0x3356 ... into the
    /// cost the skill bar and tooltip show and check; the GEPL row's CostAmounts are not read there.</summary>
    public static uint ManaCostStat => 0x29fbu;
    public static uint BaseManaCostStat => 0x29fcu;

    /// <summary>Stats key of <c>life_cost</c> (Stats row 13106 + 1, virtual) and <c>base_life_cost</c> (13103 + 1) on build
    /// 26744644, for Blood Magic's life costs. 1.0's cost getter (0x14229dc56, build 27491293) reads mana_cost 0x29fb then
    /// 0x324b; base_life_cost three rows before it is 0x3248 (read by the cost calculator 0x1427cf954).</summary>
    public static uint LifeCostStat => 0x324bu;
    public static uint BaseLifeCostStat => 0x3248u;
    /// <summary>Stats keys of <c>ward_cost</c> (virtual) and <c>base_ward_cost</c>.</summary>
    public static uint DivinityCostStat => 26815u;
    public static uint SkillsCostDivinityStat => 26818u;
    public static uint WardCostStat => 0x61b9u;
    public static uint BaseWardCostStat => 0x61b4u;
    /// <summary>Stats key of <c>es_cost</c> (virtual), read by the same cost getter: Derange's.</summary>
    public static uint EnergyShieldCostStat => 0x356eu;

    /// <summary>A gem level's combat values with its supports applied (server side): the mana cost times each
    /// support's CostMultiplier and cost final, each area radius times the square root of 1 + the area increases (area
    /// is a surface), the action time times the speed factor. The supports' damage is in the skill record's stats (<see
    /// cref="SupportedStats"/>), which the server's hits read (<see cref="AttackPoe2.Of"/>), so the hits' multipliers stay
    /// the gem's (wave 46 follow-up; wave 46 multiplied them here).</summary>
    public static Poe2Gems.Combat? Supported(Poe2Gems.Combat? combat, IEnumerable<Poe2Gems.Support> supports) =>
        Supported(combat, SupportsPoe2.Modifiers(supports));

    /// <inheritdoc cref="Supported(Poe2Gems.Combat?, IEnumerable{Poe2Gems.Support})"/>
    public static Poe2Gems.Combat? Supported(Poe2Gems.Combat? combat, SkillModifiers m, bool attack = true)
    {
        if (combat is null) return null;
        double radius = m.RadiusMultiplier, time = m.ActionTimeMultiplier(attack);
        int ward = m.WardCost(combat.Ward, combat.Mana);
        if (m is { CostMultiplier: 1, SupportCostMultiplier: 1, SupportCostFinal: 1, CostAdded: 0 } && ward == combat.Ward && m is { CostIncrease: 0, CostEfficiency: 0 } && radius == 1 && time == 1
            && m is { AddedCastMs: 0, ManaCostEfficiency: 0, LifeInsteadOfMana: 0, EnergyShieldOfMana: 0 }) return combat;
        return combat with
        {
            Mana = m.Cost(combat.Mana), Ward = ward, EnergyShield = combat.EnergyShield > 0 ? m.BaseCost(combat.EnergyShield) : 0, CostIncrease = m.CostIncrease, CostEfficiency = m.CostEfficiency,
            SanguimancyLife = m.BaseCost(combat.Mana), AddedLife = m.BaseCost(combat.AddedLife), TotalMana = m.BaseCost(m.WithAdded(combat.Mana)), CostFinal = m.CostFinalPercent,
            LifeInsteadOfMana = m.LifeInsteadOfMana, EnergyShieldOfMana = m.EnergyShieldOfMana,
            Hits = [.. (combat.Hits.Count > 0 ? combat.Hits : [new Poe2Gems.Hit(0, 0)]).Select(h => h with
            {
                Radius = SkillModifiers.Radius(h.Radius, radius),
            })],
            ActionTimeMultiplier = combat.ActionTimeMultiplier * time,
            AddedCastMs = combat.AddedCastMs + m.AddedCastMs,
        };
    }

    /// <summary>
    /// A main hand's final stats (<see cref="Poe2StartingSkills.WeaponStats"/>) for a skill with its supports, as the
    /// skill record carries them: the client's skill tooltip shows the record's stats and derives none of them (the
    /// PoE1 server sends final values too), and the server's hits read the same stats, so the tooltip and the hits
    /// agree. The weapon's damage by type goes through <see cref="SkillModifiers.Apply"/> (conversion, gain, the types
    /// the supports remove, each type's "more" for the skill's scope); the elemental and chaos parts get their own
    /// min / max stats, the totals are the sum; attacks per second and damage per second take the attack speed. The base
    /// attack duration stays the weapon's. Unchanged without supports.
    /// </summary>
    public static IReadOnlyList<(uint Key, int Value)>? SupportedStats(IReadOnlyList<(uint Key, int Value)>? stats, SkillModifiers m)
    {
        if (stats is null || m.IsEmpty) return stats;
        var d = stats.ToDictionary(s => s.Key, s => s.Value);
        if (!d.ContainsKey(Poe2StartingSkills.MainHandMinimumPhysicalDamage)
            || !d.ContainsKey(Poe2StartingSkills.MainHandMaximumPhysicalDamage)) return stats;
        var set = new Dictionary<uint, int>();
        int Hand(uint off)
        {
            var (low, high) = DamageRange(stats, off);
            (low, high) = (m.Apply(low), m.Apply(high));
            int totalMin = 0, totalMax = 0;
            foreach (var t in DamagePoe2.Types)
            {
                int a = Round(low[t]), b = Math.Max(a, Round(high[t]));
                totalMin += a; totalMax += b;
                var (minKey, maxKey) = (DamageKeys[t].Min + off, DamageKeys[t].Max + off);
                // A support may remove an element already present on the weapon.
                if (a != 0 || b != 0 || d.ContainsKey(minKey) || d.ContainsKey(maxKey)) { set[minKey] = a; set[maxKey] = b; }
            }
            set[Poe2StartingSkills.MainHandMinimumTotalDamage + off] = totalMin;
            set[Poe2StartingSkills.MainHandMaximumTotalDamage + off] = totalMax;
            return (totalMin + totalMax) * 50;
        }
        int average100 = Hand(0);
        if (HasOffHandDamage(d)) average100 = Average(average100, Hand(OffHandDamageKey));
        if (d.TryGetValue(Poe2StartingSkills.HundredTimesAttacksPerSecond, out int aps))
        {
            int supported = Round(aps / m.ActionTimeMultiplier(attack: true));
            set[Poe2StartingSkills.HundredTimesAttacksPerSecond] = supported;
            set[Poe2StartingSkills.HundredTimesDamagePerSecond] = average100 * supported / 100;
        }
        if (d.ContainsKey(Poe2StartingSkills.DisplayHundredTimesDamagePerSkillUse))
            set[Poe2StartingSkills.DisplayHundredTimesDamagePerSkillUse] = average100;
        var result = stats.Select(s => set.Remove(s.Key, out int v) ? (s.Key, v) : s).ToList();
        result.AddRange(set.Select(s => (s.Key, s.Value)));
        return result;
    }

    /// <summary>How far the off hand's damage stats are from the main hand's (1.0: off_hand_minimum_physical_damage 0x112 after
    /// main_hand_minimum_physical_damage 0x110, and so each type and the total).</summary>
    public const uint OffHandDamageKey = 2;

    private static bool HasOffHandDamage(IReadOnlyDictionary<uint, int> stats) =>
        stats.ContainsKey(Poe2StartingSkills.MainHandMinimumTotalDamage + OffHandDamageKey);

    // hundred_times_average_damage_per_hit (0x14275bfb0) and attack_time_ms_for_stat_scaling_effects with a weapon in each hand: half
    // the sum, to the nearest (10000 and 6001 are 8001 under the emulator, 700 and 801 ms are 751).
    private static int Average(int main, int off) => (main + off + 1) / 2;

    /// <summary>A hand's stats with a weapon in the other one too: the average hit, the attacks and the damage a second of both.</summary>
    public static IReadOnlyList<(uint Key, int Value)> BothHands(IReadOnlyList<(uint Key, int Value)> stats)
    {
        var d = stats.DistinctBy(s => s.Key).ToDictionary(s => s.Key, s => s.Value);
        if (!HasOffHandDamage(d)) return stats;
        int Hit(uint off) => (d.GetValueOrDefault(Poe2StartingSkills.MainHandMinimumTotalDamage + off) + d.GetValueOrDefault(Poe2StartingSkills.MainHandMaximumTotalDamage + off)) * 50;
        int hit = Average(Hit(0), Hit(OffHandDamageKey));
        int aps = 100_000 / Math.Max(1, Average(d.GetValueOrDefault(Poe2StartingSkills.MainHandBaseWeaponAttackDurationMs), d.GetValueOrDefault(Poe2AttackTime.OffHandBaseWeaponAttackDurationStat)));
        return [.. stats.Select(s => s.Key == Poe2StartingSkills.HundredTimesAttacksPerSecond ? (s.Key, aps)
            : s.Key == Poe2StartingSkills.HundredTimesDamagePerSecond ? (s.Key, hit * aps / 100)
            : s.Key == Poe2StartingSkills.DisplayHundredTimesDamagePerSkillUse ? (s.Key, hit) : s)];
    }

    /// <summary>A hand's damage range by type in its stats (<see cref="DamageKeys"/>), the main one's without
    /// <paramref name="off"/>.</summary>
    public static (DamagePoe2 Low, DamagePoe2 High) DamageRange(IReadOnlyList<(uint Key, int Value)> stats, uint off = 0)
    {
        int Of(uint key) => stats.FirstOrDefault(s => s.Key == key + off).Value;
        return (DamagePoe2.From(t => Of(DamageKeys[t].Min)), DamagePoe2.From(t => Of(DamageKeys[t].Max)));
    }

    static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary>The main hand's min / max damage stat keys by type (Stats row + 1, builds 26744644 and 27491293).</summary>
    public static readonly IReadOnlyDictionary<DamageType, (uint Min, uint Max)> DamageKeys = new Dictionary<DamageType, (uint, uint)>
    {
        [DamageType.Physical] = (Poe2StartingSkills.MainHandMinimumPhysicalDamage, Poe2StartingSkills.MainHandMaximumPhysicalDamage),
        [DamageType.Fire] = (0x104u, 0x105u),
        [DamageType.Cold] = (0x100u, 0x101u),
        [DamageType.Lightning] = (0x108u, 0x109u),
        [DamageType.Chaos] = (0x10cu, 0x10du),
    };

    /// <summary>The Actor's index in the PoE2 player's component order (Positioned 0, Stats 1, Pathfinding 2, Buffs 3,
    /// Life 4, Animated 5, Player 6, PlayerClass 7, Inventories 8, Actor 9; <see cref="PlayerObjectPoe2.Blob"/>).</summary>
    public const byte ActorComponent = 9;   // PlayerClass is 7 and Inventories 8 (InstanceEquipmentPoe2.InventoriesComponent)

    /// <summary>On build 27491293 the Actor update reader (0x142532410) selects the skill delta
    /// (0x142576980) with 0x04; 0x08 selects a minion list. Creation always reads the full list.</summary>
    public const byte ActorHasSkills = 0x04;

    /// <summary>Flag 0x02 of the Actor's flags byte on build 27491293 (0x14253262f): the reader writes it to Actor +0x91e at creation
    /// and again in EVERY update, so an update without it takes it away. Set, a step of the walk leaves her facing alone
    /// (0x14221f306 → Positioned +0x1e3 = 0) while she walks with WASD (Actor +0x91f = 0, 0x1420eb820); clear, each step turns her
    /// to the walk, also inside a skill, and the arrow leaves along her facing. The client's own rule sets it for a player who
    /// rides nothing (0x1420ead10), so the player always has it. Not read for build 26744644, which stays as it was.</summary>
    public static byte ActorKeepsAim => (byte)0x02;

    /// <summary>
    /// S→C 0x2f9 to the Actor component: the flags byte with <see cref="ActorHasSkills"/>, then the skill change. On build
    /// 26744644 (Actor reader 0x142158e80, f0 bit 3 → change reader 0x14219bbd0): u8 added count, u8 removed count, the
    /// added skills' records (0x14219b580 → 0x1421991a0, the create list's records; an added id that exists replaces that
    /// skill), the removed skills' u32 ids, little-endian (0x14219b930; removals run after the additions), then u8 m ×
    /// (u32 row, u32), u8 n × (u32 row, u32, u32) and u8 flag (non-zero: u8 count × u8), all sent empty. With two
    /// trailing bytes (0.5.5e's layout) every update was one short: "Buffer Underflow" on a weapon swap, live 2026-11-29.
    /// Sending the whole list again as the create list crashed the client too (live 2026-11-05).
    /// </summary>
    /// <param name="player">False for an object that is not the player: it goes without <see cref="ActorKeepsAim"/>.</param>
    public static byte[] ActorSkills(uint playerId, IReadOnlyList<GrantedSkillPoe2> added, IReadOnlyList<uint>? removed = null, byte component = ActorComponent, bool player = true)
    {
        var w = new BlobWriter().U8((byte)(ActorHasSkills | (player ? ActorKeepsAim : 0))).U8(checked((byte)added.Count)).U8(checked((byte)(removed?.Count ?? 0)));
        foreach (var s in added) ActorSkillsPoe2.WriteRecord(w, s);
        foreach (uint id in removed ?? []) w.U32(id);
        w.U8(0).U8(0).U8(0);
        return InstanceProgressionPoe2.ComponentUpdate(playerId, component, w.ToArray());
    }

    /// <summary>What an entry of <see cref="ActorDeployed"/> does to the list: a new entry, its end, or another object in its
    /// place (0x14252c130).</summary>
    public enum DeployedChange : byte { Add = 0, Remove = 1, Replace = 2 }

    /// <summary>An object a skill of the player has out. <paramref name="Number"/> names the entry (Remove and Replace find it
    /// by that); <paramref name="Action"/> and <paramref name="MinionType"/> are the skill's ActionTypes HASH16 and its
    /// MinionType row (<see cref="World.Poe2Gems.NoMinionType"/>: none).</summary>
    public readonly record struct Deployed(DeployedChange Change, uint Number, uint ObjectId, uint SkillId, ushort Action, int MinionType);

    /// <summary>
    /// S→C 0x2f9 to the Actor component, flag 0x08 of build 27491293 (0x142532485 → 0x14252bdb0): the changes to the list of
    /// what the player's skills have out (Actor +0xbb0; entries of 0x18 bytes at its +0x98). u32, u32 (+8, +0xc: the
    /// constructor's 0x7fffffff, 0x14252fb5d, which 0x141d9b2f1 takes for none), u16 n × (u32 object id, u32 skill id, u16 action, u32
    /// MinionType row, u8, u32 number, u8 change), little-endian. The u8 of a removal plays something on the object; 0. The
    /// skill panel counts a minion skill's entries (0x1421b0eb0).
    /// </summary>
    public static byte[] ActorDeployed(uint playerId, IReadOnlyList<Deployed> changes)
    {
        var w = new BlobWriter().U8((byte)(0x08 | ActorKeepsAim)).U32(int.MaxValue).U32(int.MaxValue).U16(checked((ushort)changes.Count));
        foreach (var d in changes)
            w.U32(d.ObjectId).U32(d.SkillId).U16(d.Action).U32((uint)d.MinionType).U8(0).U32(d.Number).U8((byte)d.Change);
        return InstanceProgressionPoe2.ComponentUpdate(playerId, ActorComponent, w.ToArray());
    }

    /// <summary>Inventories row 62 "SkillSlots1" (InventoryType 41, 15 × 1), where PoE2 keeps the socketed skill gems.</summary>
    public const byte SkillSlotsRow = 62, SkillSlotCount = 15;

    /// <summary>The player's num_additional_skill_slots: the client takes a change of it, 0 to 3, as the count at its skills' +0x1a8
    /// that opens the slots from 9 on (0x1422a370a).</summary>
    public static uint AdditionalSkillSlots => 0x4d8bu;

    /// <summary>The skill slots every character can cut a gem into: 1.0's client gives 0 to 8 (0x1422a49a0). 9 to 11 are open by
    /// <see cref="AdditionalSkillSlots"/> (<see cref="InstanceSessionPoe2.OpenSkillSlots"/>); 12 to 14 need an inventory in the
    /// list at +0x190, which nothing the server sends is known to fill; it shows a gem's skill there as disabled (0x142575641).</summary>
    public static byte OpenSkillSlotCount => (byte)9;

    /// <summary>Inventories row 95 "AscendancySkills1" (8 × 1 on 1.0): the gems of the skills that passive nodes grant (PassiveSkills
    /// GrantedSkill). The client's composer has a case of its own for it (0x1422d20b1, build 27491293; <see cref="AscendancySkillIdBase"/>).
    /// The server numbers its cells as the gem slots after the skill slots': <see cref="FirstAscendancySlot"/> on.</summary>
    public const byte AscendancySkillsRow = 95, AscendancySkillCount = 8, FirstAscendancySlot = SkillSlotCount, GemSlotCount = SkillSlotCount + AscendancySkillCount;

    public static uint AscendancySkillsInventoryId => InstanceInventoriesPoe2.InventoryId(AscendancySkillsRow);

    /// <summary>The skill id of the gem in the first cell of the ascendancy skills: (0xfffffe00 | 2, the inventory's code of
    /// 0x14229e9b0) &lt;&lt; 22 (0x1422d20d9), then the cell, further skill and socket as <see cref="GemSkillId"/>.</summary>
    public const uint AscendancySkillIdBase = 0x80800000;

    public static uint SkillSlotsInventoryId => InstanceInventoriesPoe2.InventoryId(SkillSlotsRow);

    /// <summary>
    /// The skill id of the gem in a skill slot, as the client composes it from the gem's place (0x141ec6290, inventory
    /// 0x3e = <see cref="SkillSlotsRow"/>): 0x86000000 (<see cref="SkillSlotIdBase"/>) | slot &lt;&lt; 16 | k &lt;&lt; 12 | (socket + 1) &lt;&lt; 8. The top three
    /// bits (100) are the class of the skills that come from an item; 0x14 in bits 22..27 is the skill slots (the
    /// decoder 0x141ec6190 gives inventory 0x3e and x = bits 16..21 for it, and the record reader 0x14219a85b tests
    /// (id &gt;&gt; 16 &amp; 0xfc0) == 0x500); k (bits 12..15) numbers a gem's further skills (0x140a83f90 tries 1..3) and
    /// is 0 for its own; bits 8..11 are 0 for the gem in the slot itself; the low byte 0 is the one instance that is
    /// not of a weapon set (0x141e96dc8 takes the first candidate whose low byte is 0).
    /// </summary>
    /// <remarks>The gem panel does not take a skill's id from the Actor: its slot widgets (0x140a63210, 0x140a62730) and
    /// the skill detail panel (0x140a7b6a0 through 0x140a867b0) compose this id from the gem's place and look it up in
    /// the Actor's skills (0x140a83a20 → 0x141e96a20 → 0x141e96c40), and a gem without a skill under it shows no
    /// stats. The server numbered the gems' skills 0x112 + slot before (class 000), which no lookup found (live
    /// 2026-12-09: the skills panel showed no numbers for Spark). The client keeps the Actor's skills sorted by id
    /// itself (0x14219b61a), so their order in the list is free. Whether the official server also sends an instance
    /// per weapon set (low byte 0x40 | set, which 0x141e96c40 picks by the Actor's weapon set) is not known: no
    /// capture shows one, so the server sends the plain instance only.</remarks>
    public static uint GemSkillId(int slot) =>
        LocationSkillIds ? slot >= FirstAscendancySlot ? AscendancySkillIdBase | (uint)(slot - FirstAscendancySlot) << 16 : SkillSlotIdBase | (uint)slot << 16 : LegacyFirstGemSkillId + (uint)slot;

    /// <summary>The skill slot of a gem's skill id (<see cref="GemSkillId"/>), or uint.MaxValue for any other id.</summary>
    public static uint SlotOf(uint skillId)
    {
        if (LocationSkillIds && (skillId & 0xffc0ffff) == AscendancySkillIdBase)
            return (skillId >> 16 & 0x3f) is < AscendancySkillCount and var cell ? FirstAscendancySlot + cell : uint.MaxValue;
        uint slot = !LocationSkillIds ? skillId - LegacyFirstGemSkillId
            : (skillId & 0xffc0ffff) == SkillSlotIdBase ? skillId >> 16 & 0x3f : uint.MaxValue;
        return slot < SkillSlotCount ? slot : uint.MaxValue;
    }

    /// <summary>The id of the second skill of the gem in a slot (k = 1): the banner that War Banner's gem places, and
    /// Gale Force of Wind Dancer's.</summary>
    public static uint FurtherSkillId(int slot) => GemSkillId(slot) | 1u << 12;

    /// <summary>The id of a skill gem socketed in the meta gem of a slot, as the client composes it (1.0: 0x1422d2070).</summary>
    public static uint SocketedSkillId(int slot, int socket) => SocketedIn(GemSkillId(slot), socket);

    public static uint SocketedIn(uint metaSkill, int socket) => metaSkill | (uint)(socket + 1) << 8;

    public static bool IsFurtherSkill(uint skillId) => LocationSkillIds && (skillId & 1u << 12) != 0
        && (IsGemSkill(skillId & ~(1u << 12)) || (skillId & ~(1u << 12)) == Poe2StartingSkills.WeaponGrantedSkillId);

    /// <summary>difficulty_of_meeting_conditional_requirement_+%.</summary>
    public static uint HarderStat => 0x520au;

    /// <summary>number_of_additional_fissures (virtual, 0x1428036a0), repeat_last_step_of_combo_attack and support_crescendo_non_final_strike_attack_speed_+%.</summary>
    public static uint RepeatsFinalStat => 0x48e1u;
    public static uint FasterBeforeFinalStat => 0x5948u;

    /// <summary>virtual_amount_of_glory_required and virtual_maximum_amount_of_glory (Stats rows 22454 and 29792, + 1):
    /// what the client's checks and its Glory holder read from the skill's record.</summary>
    public static uint GloryRequiredStat => 0x57b7u;
    public static uint GloryMaximumStat => 0x7461u;

    public static bool IsGemSkill(uint skillId) => SlotOf(skillId) != uint.MaxValue;

    /// <summary>The id of the gem in skill slot 0.</summary>
    public static uint FirstGemSkillId => GemSkillId(0);

    /// <summary>Class 100 with the skill slots' code (0x18 &lt;&lt; 22): <see cref="GemSkillId"/>. The client's
    /// composer 0x1422d2070 (build 27491293; inventory 0x3e) starts from 0xffff8600, and
    /// its decoders (0x14229aeab, 0x14229fd80, 0x1422a0d10) test (id &gt;&gt; 16 &amp; 0xfc0) == 0x600.</summary>
    public static uint SkillSlotIdBase => 0x86000000;

    /// <summary>The server's own numbering before the client's (slot n: 0x112 + n, after the starting skills). The
    /// saved skill bar keeps it (InstanceSessionPoe2.SavedSkillId), and <c>Game_POE2_GEM_SKILL_IDS=0</c> sends it.</summary>
    public const uint LegacyFirstGemSkillId = ActorSkillsPoe2.FirstSkillId + 0x10;

    /// <summary>Whether the gems' skills have the ids the client composes (<see cref="GemSkillId"/>): on unless
    /// <c>Game_POE2_GEM_SKILL_IDS=0</c>, which is the server's old numbering (the gem panel shows no stats with it).
    /// The switch is the server's own, for a live comparison.</summary>
    public static bool LocationSkillIds { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GEM_SKILL_IDS") != "0";

    /// <summary>The weapon a gem's skill is used with: the main hand's final stats (<see
    /// cref="Poe2StartingSkills.MainHandStats"/>) and the skill record's source byte (<see
    /// cref="Poe2StartingSkills.WeaponSetSource"/> with a weapon in hand, 0 unarmed).</summary>
    public sealed record Hand(IReadOnlyList<(uint Key, int Value)>? Stats, byte Source)
    {
        /// <summary>The empty hands' damage by skill level with Hollow Palm Technique (<see cref="HollowPalmPoe2"/>), else null.</summary>
        public IReadOnlyList<(int Minimum, int Maximum)>? Palm { get; init; }
    }

    // Support stats (1.0 keys) the client's action reads from the skill's record: the way before the next use, whose count starts again with
    // such an action (0x1424695d0), a storm's start at the player and its speed (0x141db1749, 0x141db1821), its growth (0x141d78f9b).
    private static readonly (string Stat, uint Key)[] ReadByTheAction =
    [
        ("skill_unusable_until_moved_X_distance", 0x50bbu), ("storm_skills_spawn_at_initiator_location", 0x5e7au), ("support_storm_base_movement_speed", 0x5facu),
        ("skill_area_of_effect_+%_per_second_of_storm_current_lifetime_up_to_cap", 0x6c10u), ("skill_area_of_effect_+%_from_storm_current_lifetime_cap", 0x6c11u),
        // Ngamahu's Fire and Ancestral Inferno (1.0.1: 0x141d92d30): the action takes the charge or the time up itself and shows its boost.
        ("spells_consume_x_endurance_charges_to_become_ancestrally_boosted", 0x6bcdu), ("support_infernal_ancestors_spells_have_ancestral_boost_when_cast_interval_ms", 0x6bceu),
        // Delayed Gratification: only with it does the client look for the buff that counts the further uses (1.0.1: 0x141c2b4fc).
        ("conditional_skill_additional_usages_after_meeting_requirement", 0x520bu),
        // Walls in a circle or along a fissure (1.0.1: 0x141e2d8fe, 0x141e2d778), a grenade that waits for a Detonator (0x141d51672), and Skitterbots'
        // distance and legs (0x141ca31be, 0x141ca3f39).
        ("wall_is_created_in_a_circle_instead", 0x46ecu), ("wall_is_created_along_a_fissure_instead", 0x595cu), ("grenade_only_detonate_from_detonators", 0x58a0u),
        ("throw_trap_target_distance_override", 0x753bu), ("traps_have_legs", 0x747du),
        // The area for each broken seal (Expand) and each Combo spent (Vruun's Inevitability): 0x141d8a35f, 0x141d8a32e.
        ("skill_area_of_effect_+%_per_broken_seal", 0x5e69u), ("area_of_effect_+%_per_combo_stack", 0x66a3u),
        // Danse Macabre's second skeleton (0x141dbe33c), and how far Scattered Fragments' fragments fly (0x141ed3bdf to 0x141ed3dca); 1.0.0 has no key for its two distances.
        ("skill_offering_targets_an_additional_skeleton", 0x4e72u), ("skill_fragments_use_normal_distribution", 0x75f2u),
        ("skill_fragment_min_firing_distance_override", 0x5eaeu), ("skill_fragment_max_firing_distance_override", 0x5eafu),
        // What the action multiplies with a state it knows: Cadence's speed by its buff's stacks (0x141d8fb90), Medved's Felling's by the Rage once the life for it is there (0x141d90399,
        // 0x141d97ecc), Volt's chains by its charge (0x141d8fce2, 0x141d03a28). And Ancestral Crescendo's last strike (0x141d95112), a branch's smaller area (0x141d8a6ed).
        ("support_measured_speed_attack_speed_+%_final_per_stack", 0x5049u), ("support_medveds_felling_lose_x%_of_life_per_5_rage_on_skill_use", 0x64f8u),
        ("support_medveds_felling_attack_speed_+%_per_5_rage", 0x64f9u), ("support_static_charge_maximum_charge", 0x504fu),
        ("support_static_charge_X_chains_per_40_charge", 0x6c1fu), ("final_strike_is_ancestrally_boosted", 0x5947u),
        ("branching_fissure_area_of_effect_+%_final", 0x575fu),
        // Its echoes and cascades (0x141dafabf, 0x141dafad4, 0x141db0500).
        (InstanceSessionPoe2.SpellEchoes, 0x4462u), (InstanceSessionPoe2.EchoedArea, 0x5bebu), (InstanceSessionPoe2.CascadesPerSide, 0x4210u), (InstanceSessionPoe2.CascadeArea, 0x18e6u),
    ];

    // A support's stats with its flags, each as 1: skill_has_double_limit and storm_skills_spawn_at_initiator_location are flags alone.
    private static IReadOnlyDictionary<string, int> WithFlags(IReadOnlyDictionary<string, int> stats, Poe2Gems.Effect effect)
    {
        var all = new Dictionary<string, int>(stats);
        foreach (string flag in effect.FlagsOf(0)) all.TryAdd(flag, 1);
        return all;
    }

    // The infusions a supported skill may not consume, by a flag of the support, the element's own or that of all: virtual_cannot_consume_{fire,cold,lightning,chaos}_infusions
    // (0x1420ca903, 0x1420ca853).
    private static readonly (string Flag, uint Key)[] InfusionsKept =
        [("cannot_consume_fire_infusions", 0x5609u), ("cannot_consume_cold_infusions", 0x560au), ("cannot_consume_lightning_infusions", 0x560bu), ("cannot_consume_chaos_infusions", 0x560cu)];

    /// <summary>
    /// The Actor skill of a gem at a level in a slot, or null for a gem without rows. It carries the main hand's values
    /// and source byte as the weapon's own attack does (wave 26 follow-up): with source 0 the client judged Rolling
    /// Slam with the Actor's default hands (unarmed) and greyed it as "[Not enough mana]" at full mana (live
    /// 2026-11-05); the server's hit takes the same values (<see cref="AttackPoe2.Of"/>).
    /// </summary>
    /// <remarks>Wave 46: the supports socketed in the gem go in the record's supports list, and the skill's mana cost
    /// (the level's CostAmounts with the supports' multipliers, <see cref="Supported"/>) in its stats as <see
    /// cref="ManaCostStat"/> and <see cref="BaseManaCostStat"/>, which the skill bar and tooltip show.</remarks>
    /// <remarks>wave 46 follow-up: only the supports that can support the gem's skill (<see cref="SupportsPoe2.Compatible"/>) go
    /// in the record and count; their damage and speed are in the hand's stats (<see cref="SupportedStats"/>).</remarks>
    /// <remarks>Wave 83: a skill with a cooldown (<see cref="SkillCooldownPoe2.Of"/>: GEPL Cooldown and StoredUses with
    /// the supports and <paramref name="playerRecoveryPercent"/>) carries its base time in the record (<see
    /// cref="GrantedSkillPoe2.CooldownMs"/>) and its uses and recovery in the stats (<see
    /// cref="SkillCooldownPoe2.RecordStats"/>), so the client keeps the cooldown and the skill bar greys and sweeps;
    /// off with <see cref="CooldownsOnSkillBar"/>.</remarks>
    public static GrantedSkillPoe2? Skill(Poe2Gems.Gem gem, int level, int slot, Hand? hand = null,
        IReadOnlyList<(Poe2Gems.Gem Gem, int Level)>? supports = null, int playerRecoveryPercent = 0,
        IReadOnlyDictionary<string, int>? playerStats = null)
    {
        var compatible = SupportsPoe2.Compatible(gem, supports ?? []);
        // The player's own skill stats (passive attack / cast speed, area, Eldritch Battery's cost ...) join the supports'
        // (Poe2PassiveStats.SkillStats): the client reads the speed and cost from the record only.
        var modifiers = SupportsPoe2.Modifiers(gem, compatible, playerStats);
        level = SupportedLevel(gem, level, modifiers);
        if (gem.At(level) is not { } rows || rows.StatSetRows.Count == 0) return null;
        hand = WithMeleeRange(gem, level, OwnHand(gem, rows.Combat, HollowPalmPoe2.HandOf(gem, level, hand)), playerStats?.GetValueOrDefault(World.Poe2PassiveStats.MeleeRange) ?? 0);
        rows = rows with { Combat = BallistasPoe2.WithSockets(gem, rows.Combat, supports) };
        var refs = compatible.Select(s => s.Gem.At(s.Level)).Where(r => r is { StatSetRows.Count: > 0 })
            .Select(r => new SkillSupportPoe2(r!.EffectsPerLevelRow, r.StatSetRows)).ToList();
        var supported = Supported(rows.Combat, modifiers);
        int mana = supported?.Mana ?? 0;
        var handStats = SupportedStats(hand?.Stats, modifiers);
        // Blood Magic: "Skill Mana Costs Converted to Life Costs": the cost goes out as base_life_cost / life_cost, which the
        // client's cost getter 0x141e953b0 reads (life_cost 0x3333) for the skill bar's check. Sanguimancy's life cost goes
        // out beside the mana cost, without a base: the client adds base_mana_cost to base_life_cost itself (0x1427cfaa7).
        var (manaCost, lifeCost, shieldCost) = supported is null ? default : Poe2PassiveStats.Costs(playerStats, supported, gem.Effect.Types);
        int divinityCost = supported is null ? 0 : Poe2PassiveStats.DivinityCost(playerStats, supported, gem.Effect.Types);
        int baseMana = rows.Combat?.Mana ?? 0;
        bool bloodMagic = lifeCost > 0 && (Poe2PassiveStats.Has(playerStats, Poe2PassiveStats.BloodMagic) || modifiers.LifeInsteadOfMana > 0);
        IReadOnlyList<(uint Key, int Value)>? stats = mana > 0 || lifeCost > 0 || shieldCost > 0
            ? [.. (handStats ?? []).Where(s => s.Key != ManaCostStat && s.Key != BaseManaCostStat && s.Key != LifeCostStat && s.Key != BaseLifeCostStat),
                .. bloodMagic ? new[] { (BaseLifeCostStat, baseMana) } : [],
                .. lifeCost > 0 ? new[] { (LifeCostStat, lifeCost) } : [],
                .. shieldCost > 0 ? new[] { (EnergyShieldCostStat, shieldCost) } : [],
                .. divinityCost > 0 ? new[] { (SkillsCostDivinityStat, 1), (DivinityCostStat, divinityCost) } : [],
                .. manaCost > 0 ? new[] { (BaseManaCostStat, baseMana), (ManaCostStat, manaCost) } : []]
            : handStats;
        // Runic Ward costs: ward_cost, which the client's cost getter reads (0x14229dc8f), and its base.
        if (supported is { Ward: > 0 })
            stats = [.. (stats ?? []).Where(s => s.Key != WardCostStat && s.Key != BaseWardCostStat),
                .. rows.Combat!.Ward > 0 ? new[] { (BaseWardCostStat, rows.Combat.Ward) } : [], (WardCostStat, supported.Ward)];
        // The cost of a channel while it goes on. The player's own maxima are not known here, so a share of them is left out
        // (no gem that is channelled costs one).
        if (rows.Combat is { PerMinute.Count: > 0 } channel && gem.Effect.Is("Channel")
            && ChannelCostPoe2.Of(gem, level, modifiers, playerStats, default) is { None: false } running)
            stats = [.. stats ?? [], .. ChannelCostPoe2.RecordStats(running, channel.PerMinute.GetValueOrDefault("Mana"))];
        var cooldown = CooldownsOnSkillBar
            ? SkillCooldownPoe2.Of(rows.Combat, modifiers, playerRecoveryPercent, SkillCooldownPoe2.SkillStats(gem, level),
                SkillCooldownPoe2.PlayerAddedUses(playerStats, gem), playerStats?.GetValueOrDefault(SkillCooldownPoe2.PlayerModifierMs) ?? 0)
            : SkillCooldownPoe2.None;
        if (cooldown.HasCooldown)
            stats = [.. (stats ?? []).Where(s => s.Key != SkillCooldownPoe2.BaseCooldownCountStat && s.Key != SkillCooldownPoe2.TotalCooldownCountStat
                && s.Key != SkillCooldownPoe2.CooldownSpeedStat), .. cooldown.RecordStats()];
        if (CastTimeStats(gem.Effect, Supported(rows.Combat, modifiers), modifiers) is { Count: > 0 } cast)
            stats = [.. (stats ?? []).Where(s => !cast.Any(c => c.Key == s.Key)), .. cast];
        if (modifiers.SkillTypes.Contains("SummonsTotem") && TotemPlacementSpeed(modifiers, playerStats) is not 0 and var placement)
            stats = [.. stats ?? [], (TotemPlacementSpeedStat, placement)];
        if (AttackTimeStats(gem.Effect, AtItsSpeed(gem, rows.Combat, Supported(rows.Combat, modifiers)), stats) is { Count: > 0 } speed)
            stats = [.. (stats ?? []).Where(s => !speed.Any(c => c.Key == s.Key)), .. speed];
        // The gem's added attack time is in the hands' total base duration, which the client's swing takes from the record.
        if (gem.Effect.Is("Attack") && rows.Combat is { AddedAttackMs: not 0 })
            stats = [.. (stats ?? []).Select(s => s.Key == Poe2AttackTime.MainHandTotalBaseAttackDurationStat || s.Key == Poe2AttackTime.OffHandTotalBaseAttackDurationStat
                ? (s.Key, AttacksPoe2.WithAddedTime(s.Value, rows.Combat)) : s)];
        // A projectile skill's count, release and fan, which the client reads from the record only (Poe2ProjectileCount):
        // without them its volley fired the innate one projectile while the server flew the gem's and supports' count.
        var projectile = World.Poe2SkillRecordStats.PlayerProjectileStats(SkillCooldownPoe2.SkillStats(gem, level),
            gem.Effect.Sets is [var set, ..] ? set.Flags : null, gem.Effect.Types, modifiers.AdditionalProjectiles,
            World.Poe2ProjectileCount.ExtraChance(playerStats, gem.Weapons is [6]), playerStats?.ContainsKey(World.Poe2PassiveStats.DualWielding) == true);
        // The speed of its projectiles: the client reads the folded virtual only, for arrows arrow_speed_+% (0x141c506c0).
        if (projectile.Count > 0) projectile = [.. projectile, .. ProjectileSpeedStats(modifiers)];
        if (projectile.Count > 0) projectile = [.. projectile, .. WornNova(modifiers, gem.Effect.Sets is [var turned, ..] ? turned.Flags : [])];
        // The speed of a rain, which no action works out itself, and Rain of Arrows' two times for an enemy.
        if (Poe2RainFall.Reads(gem.Effect.Id) && SkillCooldownPoe2.SkillStats(gem, level) is var rain)
            projectile = [.. projectile, .. new[]
            {
                (Poe2RainFall.SpeedStat, Poe2RainFall.Percent(modifiers, rows.Combat?.AttackSpeed ?? 0, rain?.GetValueOrDefault("rain_of_arrows_arrow_speed_+%") ?? 0)),
                (Poe2RainFall.TargetDelayStat, rain?.GetValueOrDefault("rain_of_arrows_target_delay_ms") ?? 0), (Poe2RainFall.HitDelayStat, rain?.GetValueOrDefault("rain_hit_delay_ms") ?? 0),
            }.Where(s => s.Item2 != 0)];
        // The supports' pierce, fork and chain, which the client's own projectiles read from the record
        // (ProjectileContinuationPoe2.RecordStats), so they continue as the server's do.
        if (projectile.Count > 0)
        {
            var own = SkillCooldownPoe2.SkillStats(gem, level);
            var flags = gem.Effect.Sets is [var main, ..] ? main.Flags : [];
            if (ProjectileContinuationPoe2.RecordStats(modifiers, n => own.GetValueOrDefault(n), flags.Contains) is { Count: > 0 } more)
                projectile = [.. projectile, .. more];
        }
        // Lightning Arrow's beams: the client looks for their targets itself, with these of the record (0x141f9b8a0).
        if (projectile.Count > 0 && SkillCooldownPoe2.SkillStats(gem, level) is var arrow && arrow?.GetValueOrDefault("lightning_arrow_maximum_number_of_extra_targets") is > 0 and int targets)
            projectile = [.. projectile, (BeamTargetsStat, targets),
                (AreaRadiusStat, SkillModifiers.Radius(arrow.GetValueOrDefault("active_skill_base_area_of_effect_radius"), modifiers.RadiusMultiplier)),
                .. BeamChainsInRecord && BeamChains(gem, modifiers) is > 0 and var chains ? [(BeamChainsStat, chains)] : Array.Empty<(uint, int)>()];
        // Tornado Shot's action, also Blazing Vortex's, spreads its shots over the secondary radius (0x141c96842).
        if (projectile.Count > 0 && gem.Effect.ActiveSkill is ("tornado_shot" or "blazing_vortex")
            && SkillCooldownPoe2.SkillStats(gem, level)?.GetValueOrDefault("active_skill_base_secondary_area_of_effect_radius") is > 0 and int spread
            && World.Poe2SkillStatKeys.ByName.TryGetValue("active_skill_secondary_area_of_effect_radius", out uint spreadKey))
            projectile = [.. projectile, (spreadKey, (int)Math.Round(spread * modifiers.RadiusMultiplier, MidpointRounding.AwayFromZero))];
        // A sustained orb's duration, period, hits, limit and radii, which its client action reads from the record only
        // (Poe2SkillRecordStats.Orb): without them Orb of Storms had no duration and no hit count (live 2026-12-09).
        if (World.Poe2SkillRecordStats.PlayerOrbStats(OrbOf(gem.Effect.ActiveSkill, SkillCooldownPoe2.SkillStats(gem, level), null, modifiers),
                SkillCooldownPoe2.SkillStats(gem, level)) is { Count: > 0 } orb)
            projectile = [.. projectile, .. orb];
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.Divisors(SkillCooldownPoe2.SkillStats(gem, level))];
        var supportStats = compatible.Select(s => WithFlags(SkillCooldownPoe2.SkillStats(s.Gem, s.Level), s.Gem.Effect)).ToList();
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.PlayerVariations(gem.Effect)];
        var bomb = SkillCooldownPoe2.SkillStats(gem, level);
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.FrostBomb(gem.Effect.Id,
            name => (bomb?.GetValueOrDefault(name) ?? 0) + supportStats.Sum(s => s.GetValueOrDefault(name)),
            SkillModifiers.Radius(bomb?.GetValueOrDefault("active_skill_base_area_of_effect_radius") ?? 0, modifiers.RadiusMultiplier), modifiers.LimitAdded)];
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.PlayerPaceStats(gem.Effect,
            name => (playerStats?.GetValueOrDefault(name) ?? 0) + supportStats.Sum(s => s.GetValueOrDefault(name)))];
        // The charges its supports consume: the client's action takes them itself when it starts.
        projectile = [.. projectile, .. InstanceSessionPoe2.SupportChargeStats100.Concat(InstanceSessionPoe2.SupportFlightStats100).Select(s => (s.Key, supportStats.Sum(x => x.GetValueOrDefault(s.Stat)))).Where(s => s.Item2 != 0)];
        // What the client's action reads of its supports itself.
        projectile = [.. projectile, .. ReadByTheAction.Select(s => (s.Key, supportStats.Sum(x => x.GetValueOrDefault(s.Stat)))).Where(s => s.Key != 0 && s.Item2 != 0),
            .. InfusionsKept.Where(s => compatible.Any(c => c.Gem.Effect.Sets is [var main, ..] && (main.Flags.Contains(s.Flag) || main.Flags.Contains("cannot_consume_infusions")))).Select(s => (s.Key, 1))];
        // Where a nova or a storm of the player's own place happens (virtual_self_targeted_skills_target_location_instead; 1.0.1: 0x1427dfbe0 makes it
        // of these two). The client works out no final from the record, so without it a nova sent to its target was played round the player.
        if ((gem.Effect.Is("Nova") && modifiers.Stat("nova_skills_cast_at_target_location") != 0
            || gem.Effect.Is("Storm") && modifiers.Stat("self_targeted_storm_skills_target_a_location_instead") != 0))
            projectile = [.. projectile, (AtTheTargetStat, 1)];
        // The chance to echo, which the client's action rolls itself (0x141daf94f; its virtual stat adds this base, 0x14275cea0).
        if ((bomb?.GetValueOrDefault(InstanceSessionPoe2.EchoChance) ?? 0) + supportStats.Sum(x => x.GetValueOrDefault(InstanceSessionPoe2.EchoChance)) is not 0 and var echo)
            projectile = [.. projectile, (0x4bb4u, echo)];
        // A warcry's echoes, which the client's action counts and times itself.
        if (InstanceSessionPoe2.WarcryEchoes(n => supportStats.Sum(s => s.GetValueOrDefault(n))) is { Count: > 0 } echoes)
            projectile = [.. projectile, (InstanceSessionPoe2.WarcryEchoCountStat, echoes.Count), (InstanceSessionPoe2.WarcryEchoDelayStat, echoes.DelayMs),
                (InstanceSessionPoe2.WarcryEchoAreaStat, supportStats.Sum(s => s.GetValueOrDefault("warcry_echo_area_of_effect_+%_final_per_repeat")))];
        // Its seals: the client's action breaks as many as the buff counts, at most the record's most.
        int Own(string name) => (bomb?.GetValueOrDefault(name) ?? 0) + new[] { gem }.Concat(compatible.Select(s => s.Gem)).Count(x => x.Effect.Sets is [var main, ..] && main.Flags.Contains(name)) + supportStats.Sum(s => s.GetValueOrDefault(name));
        var (most, interval) = InstanceSessionPoe2.SealsOf(n => Own(n) + (n is InstanceSessionPoe2.MaximumSeals or InstanceSessionPoe2.SealFrequency ? playerStats?.GetValueOrDefault(n) ?? 0 : 0), InstanceSessionPoe2.BaseCastMs(gem.Effect, rows.Combat), gem.Is("HasSeals"));
        if (most > 0)
            projectile = [.. projectile, .. new[]
            {
                (InstanceSessionPoe2.MaximumSealsStat, most), (InstanceSessionPoe2.SealIntervalStat, interval), (InstanceSessionPoe2.IsSealedStat, 1),
                (InstanceSessionPoe2.RepeatsPerSealStat, Own("skill_rapid_fire_repeats_per_broken_seal")), (InstanceSessionPoe2.ProjectilesPerSealStat, Own("skill_additional_projectiles_per_seal_broken")),
                (0x664fu, Own(InstanceSessionPoe2.SealPerBlocks)), (0x6650u, Own(InstanceSessionPoe2.EchoesPerSeal)),
            }.Where(s => s.Item2 != 0)];
        // The repeats the skill has by itself (Soulrend's two): the client's action reads the virtual (0x141d83054), or fires once.
        if (Own(InstanceSessionPoe2.OwnRepeats) is > 0 and var innate) projectile = [.. projectile, (InstanceSessionPoe2.InnateRepeatsStat, innate)];
        if (Own("base_modifiers_to_number_of_projectiles_instead_apply_to_repeats") != 0 && Own("modifiers_to_projectile_count_do_not_apply") == 0)
            projectile = [.. projectile, (InstanceSessionPoe2.CountIsRepeatsStat, 1)];
        // The Glory it needs, and the most it holds: the same.
        if (InstanceSessionPoe2.GloryEnabled && InstanceSessionPoe2.GloryRequired(InstanceSessionPoe2.GloryStats(gem.Effect, rows.Combat, modifiers), modifiers) is > 0 and var glory)
            projectile = [.. projectile, (GloryRequiredStat, glory), (GloryMaximumStat, glory * (playerStats?.GetValueOrDefault(World.Poe2PassiveStats.DoubleGlory) is > 0 ? 2 : 1))];
        // How much harder its requirement is to meet: the client multiplies the Combo a skill needs by it (0x1423db0ae). The Glory above has it already.
        if (modifiers.Stat(InstanceSessionPoe2.Harder) is not 0 and var harder) projectile = [.. projectile, (HarderStat, harder)];
        // Crescendo: which strike comes next, and how fast it is, the client's action works out itself (0x14221260f, 0x141d86cb6).
        projectile = [.. projectile, .. new[] { (RepeatsFinalStat, modifiers.Stat(InstanceSessionPoe2.RepeatsFinal)), (FasterBeforeFinalStat, modifiers.Stat(InstanceSessionPoe2.FasterBefore)) }.Where(s => s.Item2 != 0)];
        // What the client counts Combo by.
        projectile = [.. projectile, .. InstanceSessionPoe2.ComboStats(gem.Effect, name => bomb?.GetValueOrDefault(name) ?? 0, name => supportStats.Sum(s => s.GetValueOrDefault(name)), modifiers, playerStats)
            .Where(s => s.Key != HarderStat || projectile.All(p => p.Key != HarderStat))];   // told above already
        // What else its action reads, where nothing above has set it.
        var sent = projectile.Concat(stats ?? []).Select(s => s.Key).ToHashSet();
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.ActionStats(gem.Effect, bomb ?? new Dictionary<string, int>(),
            name => (bomb?.GetValueOrDefault(name) ?? 0) + supportStats.Sum(s => s.GetValueOrDefault(name)), modifiers.RadiusMultiplier, modifiers.DurationMultiplier, modifiers.LimitAdded)
            .Where(s => sent.Add(s.Key))];
        // Unearth's cone and Contagion's radius on 1.0.1.
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.PlayerAreaStats(gem.Effect.Id, SkillCooldownPoe2.SkillStats(gem, level), modifiers.RadiusMultiplier)
            .Where(s => sent.Add(s.Key))];
        // A grenade's fuse, as the server counts it (FuseMs): with the player's fuse and detonation time in the supports' one sum.
        int fuseIncrease = gem.Effect.Is("Grenade") ? (playerStats?.GetValueOrDefault("grenade_fuse_duration_+%") ?? 0) + (playerStats?.GetValueOrDefault("skill_detonation_time_+%") ?? 0) : 0;
        int OfSupports(string name) => supportStats.Sum(s => s.GetValueOrDefault(name)) + (name == "skill_detonation_time_+%" ? fuseIncrease : 0);
        if (World.Poe2SkillRecordStats.GrenadeFuse && gem.Effect.Is("Grenade") && !InstanceSessionPoe2.HangRefused(gem.Effect.Id, InstanceSessionPoe2.UntriedDefault, World.Poe2FurtherSetStats.Enabled) && World.Poe2FurtherSetStats.KeyOf("grenade_fuse_duration") is { } fuseKey
            && World.Poe2SkillRecordStats.DetonationMs(name => gem.Effect.Stat(rows.Combat, 0, name) + OfSupports(name)) is > 0 and var fuse && sent.Add(fuseKey))
            projectile = [.. projectile, (fuseKey, fuse)];
        // How it flies: only a grenade told to bounce does (0x141d13d80), any other bursts at its first touch, whatever its fuse.
        projectile = [.. projectile, .. World.Poe2SkillRecordStats.GrenadeFlight(gem.Effect, name => supportStats.Sum(s => s.GetValueOrDefault(name))).Where(s => sent.Add(s.Key))];
        projectile = [.. projectile, .. RolledStats(modifiers).Where(s => !projectile.Any(p => p.Key == s.Key))];
        projectile = [.. projectile, .. InstanceSessionPoe2.SeriesStats(gem, cooldown).Where(s => sent.Add(s.Key))];
        projectile = [.. projectile, .. SlamStats(modifiers, bomb, stats).Concat(FissureStats(modifiers, bomb)).Where(s => !projectile.Any(p => p.Key == s.Key))];
        if (PanelSpiritCost(gem, level, supports, playerStats) is > 0 and var spirit) projectile = [.. projectile, (InstanceSessionPoe2.SpiritReservationKey, spirit)];
        var record = new GrantedSkillPoe2(GemSkillId(slot), rows.EffectsPerLevelRow, rows.StatSetRows[0], stats, hand?.Source ?? 0,
            AdditionalStatSetRows: rows.StatSetRows.Count > 1 ? [.. rows.StatSetRows.Skip(1)] : null, Minion: gem.Effect.Minion,
            Supports: refs.Count > 0 ? refs : null, CooldownMs: (uint)Math.Max(0, cooldown.BaseMs),
            SkillStats: projectile.Count > 0 ? projectile : null) { HandStats = hand?.Stats, CooldownBypass = SkillCooldownPoe2.BypassOf(gem.Effect.Id) };
        return record with
        {
            FurtherSetStats = DiskLists(gem.Effect, rows.Combat, playerStats, modifiers, World.Poe2FurtherSetStats.Of(gem.Effect, rows.Combat, record.RecordStats, OfSupports, modifiers,
                (set, flags) => World.Poe2SkillRecordStats.PlayerProjectileStats(set, flags, gem.Effect.Types, modifiers.AdditionalProjectiles,
                        World.Poe2ProjectileCount.ExtraChance(playerStats, gem.Weapons is [6]), playerStats?.ContainsKey(World.Poe2PassiveStats.DualWielding) == true) is { Count: > 0 } volley
                    ? [.. volley, .. WornNova(modifiers, flags), .. ProjectileContinuationPoe2.RecordStats(modifiers, n => set.GetValueOrDefault(n), flags.Contains)] : [])),
        };
    }

    // The player's own on Sand Disks, in the list of the set that throws them: the disk's action reads sand_disk_movement_speed_+% itself
    // (0x142027764); sand_disk_area_of_effect_+% is one more increase in the final radius of such a set alone (0x142736a13).
    private static IReadOnlyList<IReadOnlyList<(uint Key, int Value)>>? DiskLists(Poe2Gems.Effect effect, Poe2Gems.Combat? level,
        IReadOnlyDictionary<string, int>? player, SkillModifiers modifiers, IReadOnlyList<IReadOnlyList<(uint Key, int Value)>>? lists)
    {
        int speed = player?.GetValueOrDefault("sand_disk_movement_speed_+%") ?? 0, area = player?.GetValueOrDefault("sand_disk_area_of_effect_+%") ?? 0;
        if (lists is null || speed == 0 && area == 0) return lists;
        uint radius = World.Poe2FurtherSetStats.KeyOf("active_skill_area_of_effect_radius")!.Value;
        return [.. lists.Select((list, k) =>
        {
            if (!effect.FlagsOf(k + 1).Contains("is_sand_disk_stat_set")) return list;
            var own = new SortedDictionary<uint, int>(list.ToDictionary(s => s.Key, s => s.Value));
            if (speed != 0) own[DiskSpeedStat] = speed;
            if (area != 0) own[radius] = SkillModifiers.Radius(effect.Stat(level, k + 1, "active_skill_base_area_of_effect_radius"), modifiers.RadiusMultiplierWith(1, area));
            return (IReadOnlyList<(uint Key, int Value)>)[.. own.Select(s => (s.Key, s.Value))];
        })];
    }

    /// <summary>sand_disk_movement_speed_+%.</summary>
    public static uint DiskSpeedStat => 0x61e8u;

    /// <summary>
    /// The Spirit the client's skill panel compares with what is free (1.0: 0x140bf9170, spirit_reservation of the skill's own
    /// record): without it a skill that does not fit gives no "Not enough Spirit". 0, and not sent, for every skill that is
    /// used by hand: the cost check of an action (0x141c156a0) reads the same stat of the skill used, finds no Spirit pool for
    /// it and drops the action. Those are the attacks and spells, the banner War Banner places (<c>WarBannerPlayer</c>, a
    /// record of its own) and the persistent Invocations (ActiveSkills IsManuallyCasted). A minion skill's stat is what one
    /// minion costs, while the server switches them all: not sent either.
    /// </summary>
    public static int PanelSpiritCost(Poe2Gems.Gem gem, int level, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)>? supports,
        IReadOnlyDictionary<string, int>? playerStats = null)
    {
        var effect = gem.Effect;
        if (Poe2SkillKinds.Of(effect.Id) is not { Kind: Poe2SkillKinds.Kind.Persistent } info || effect.Is("Invocation")
            || effect.Id == InstanceSessionPoe2.SwarmEffect && !InstanceSessionPoe2.RavenousSwarmDefault
            || InstanceSessionPoe2.NoReservation(effect, playerStats)
            || SupportsPoe2.Modifiers(gem, supports ?? []).Stat("skill_reserves_X_life_permyriad_per_spirit_instead_of_spirit") > 0) return 0;
        // Without its second skill the banner's reservation is what places it.
        if (effect.Is("Banner") && !(InstanceSessionPoe2.GloryEnabled && LocationSkillIds)) return 0;
        return SupportedCombat(gem, level, supports) is { } combat
            ? InstanceSessionPoe2.Reservation(info, combat, World.Poe2PassiveStats.ReservationEfficiency(playerStats, effect.Types, SkillCooldownPoe2.SkillStats(gem, level).GetValueOrDefault("base_reservation_efficiency_+%")),
                InstanceSessionPoe2.SocketedSpirit(gem, supports)) : 0;
    }

    /// <summary>virtual_self_targeted_skills_target_location_instead.</summary>
    public static uint AtTheTargetStat => 0x2657u;

    /// <summary>virtual_projectiles_nova.</summary>
    public static uint CircleStat => 0x4e93u;

    // The circle a worn stat turns a spell's volley into, or a support (Nova Projectiles) a skill's: the client's action reads the final from the
    // record (1.0.1: 0x1427a4890 makes it of projectiles_nova).
    private static IReadOnlyList<(uint Key, int Value)> WornNova(SkillModifiers m, IReadOnlyCollection<string>? flags) =>
        (m.PlayerStats.GetValueOrDefault(World.Poe2PassiveStats.Nova) != 0 || m.Stat(World.Poe2PassiveStats.Nova) != 0) && flags?.Contains(World.Poe2PassiveStats.Nova) != true ? [(CircleStat, 1)] : [];

    // The player's chances and counts of a volley that the client's action reads from the record and rolls itself (Poe2ProjectileCount.RolledVolley).
    internal static IEnumerable<(uint Key, int Value)> RolledStats(SkillModifiers m) => new (uint Key, int Value)[]
        {
            (0x48e1u, m.Stat(World.Poe2PassiveStats.FinalStrikeAgain)), (0x1f6eu, m.Stat(World.Poe2ProjectileCount.ChainChance)), (0x491eu, m.Stat(ProjectileContinuationPoe2.TerrainChainChance)), (0x5bfau, m.Stat(World.Poe2ProjectileCount.TwoMoreChance)), (0x7591u, m.Stat(World.Poe2ProjectileCount.MergingDoubles)),
            (0x7588u, m.Stat(World.Poe2ProjectileCount.BowRainArrows)), (0x7587u, m.Stat(World.Poe2ProjectileCount.RepeatChance)),
            // With what the skill is, which the action asks for beside the chance: skill_is_merging, skill_is_dagger_skill.
            (0x7592u, m.Stat(World.Poe2ProjectileCount.MergingDoubles) != 0 ? 1 : 0), (0x70ddu, m.Stat(World.Poe2ProjectileCount.DaggerDoubles)), (0x62edu, m.Stat(World.Poe2ProjectileCount.DaggerDoubles) != 0 ? 1 : 0),
            (0x5a40u, m.Stat(World.Poe2PassiveStats.InstantReload)),
            // The echo of a sword's skill from Ready Stance with skill_is_sword_skill, and the shield's Parry that keeps the stance.
            (0x6fb3u, m.Stat(World.Poe2PassiveStats.SwordEcho)), (0x62eau, m.Stat(World.Poe2PassiveStats.SwordEcho) != 0 ? 1 : 0), (0x6b2eu, m.Stat(World.Poe2PassiveStats.ParryKeepsStance)),
        }.Where(s => s.Value != 0);

    // What the client's slams read of the record for the aftershocks they roll and place themselves (0x141e773e0, 0x141e77f60,
    // 0x141e77b90): the chance of either hand, Tectonic Slams' pairs and area, and the skill's own delays, distance and angle.
    private static IEnumerable<(uint Key, int Value)> SlamStats(SkillModifiers m, IReadOnlyDictionary<string, int>? own, IReadOnlyList<(uint Key, int Value)>? stats)
    {
        if (!m.SkillTypes.Contains("Slam")) return [];
        int Own(string stat) => own?.GetValueOrDefault(stat) ?? 0;
        // The gem's own chance is its quality's (Volcanic Fissure, Stampede).
        int chance = m.Stat("slam_aftershock_chance_%") + Own("slam_aftershock_chance_%"), pairs = m.Stat("number_of_dual_cascade_aftershocks");
        if (m.Stat(AftershockPerQuarter) is > 0 and var each && stats is not null)
            chance += TimedAftershockChance(each, stats, Own("skill_minimum_use_time_ms"));
        if (chance == 0 && pairs == 0) return [];
        return new (uint Key, int Value)[]
        {
            (AftershockChanceStat, chance), (AftershockChanceStat + 1, chance), (0x4508u, Own("aftershock_delay_ms")), (0x5d0du, pairs),
            (0x5389u, m.Stat("aftershock_area_of_effect_+%_final_from_support_dual_cascade_aftershocks")), (0x5d0eu, Own("cascade_aftershock_delay_ms")),
            (0x5d0fu, Own("cascade_aftershock_additional_offset_distance")), (0x5d10u, Own("cascade_aftershock_angle_offset_override")),
            (0x5d11u, Own("cascade_aftershock_spacing_area_%_override")),
        }.Where(s => s.Value != 0);
    }

    internal const string AftershockPerQuarter = "chance_to_aftershock_+%_per_250_ms_attack_time";

    // Aftershock III: each complete 250 ms of the attack time used for stat scaling. These durations already include
    // the skill's added attack time. As for the skill panel, round each hand to ms before averaging a pair.
    internal static int TimedAftershockChance(int each, IReadOnlyList<(uint Key, int Value)> stats, int minimum)
    {
        int Read(uint key) => stats.FirstOrDefault(p => p.Key == key).Value;
        int Time(uint duration, uint speed) => Math.Max(minimum, Round(1000 * Poe2AttackTime.Seconds(Read(duration), Read(speed))));
        int ms = Time(Poe2AttackTime.MainHandTotalBaseAttackDurationStat, Poe2AttackTime.MainHandAttackSpeedStat);
        if (stats.Any(p => p.Key == Poe2AttackTime.OffHandTotalBaseAttackDurationStat))
            ms = Average(ms, Time(Poe2AttackTime.OffHandTotalBaseAttackDurationStat, Poe2AttackTime.OffHandAttackSpeedStat));
        return each * (ms / 250);
    }

    // What the client counts and places the fissures of a use by (0x141c24820, 0x141c248b0): the chance, its surpassing part and
    // the additional ones, the skill's own with them.
    private static IEnumerable<(uint Key, int Value)> FissureStats(SkillModifiers m, IReadOnlyDictionary<string, int>? own) => !m.SkillTypes.Contains("CreatesFissure") ? []
        : new (uint Key, int Value)[]
        {
            (FissureChanceStat, m.Stat(World.Poe2PassiveStats.FissureChance) + (own?.GetValueOrDefault(World.Poe2PassiveStats.FissureChance) ?? 0)), (SurpassingFissuresStat, m.Stat(World.Poe2PassiveStats.SurpassingFissures)),
            (FissureBranchStat, m.Stat(World.Poe2PassiveStats.FissureBranch)),
            (AdditionalFissuresStat, m.Stat("base_number_of_additional_fissures") + (own?.GetValueOrDefault("base_number_of_additional_fissures") ?? 0)),
        }.Where(s => s.Value != 0);

    /// <summary>1.0 stat keys: virtual_main_hand_slam_surpassing_aftershock_chance_% (the off hand's is the next) and the fissures' chance,
    /// surpassing chance and additional ones.</summary>
    public static uint AftershockChanceStat => 0x4b40u;
    public static uint FissureChanceStat => 0x58e7u;
    public static uint SurpassingFissuresStat => 0x7194u;
    public static uint AdditionalFissuresStat => 0x4db2u;
    public static uint FissureBranchStat => 0x6e68u;

    /// <summary>The change of a skill's projectile speed, for its record, so the client's projectiles fly as the server's: the client
    /// reads the folded virtual only (0x141679235 through 0x141c175b0), for arrows arrow_speed_+% (0x141c506c0).</summary>
    public static IReadOnlyList<(uint Key, int Value)> ProjectileSpeedStats(SkillModifiers m) =>
        (int)Math.Round(InstanceSessionPoe2.SpeedFactor(m) * 100 - 100, MidpointRounding.AwayFromZero) is not 0 and var change
            ? [(InstanceSessionPoe2.ArrowSpeedStat, change), (InstanceSessionPoe2.ProjectileSpeedStat, change)] : [];

    /// <summary>1.0 stat keys: lightning_arrow_maximum_number_of_extra_targets, active_skill_area_of_effect_radius.</summary>
    public const uint BeamTargetsStat = 0x32e;
    public static uint AreaRadiusStat => 0x42b7u;

    /// <summary>1.0 stat key unscaled_number_of_chains_for_beams_from_modifiers: how often each of Lightning Arrow's beams
    /// goes on (client 0x141d78c70, as for Orb of Storms' bolts; the server's ChainingBeams). The client reads it through the
    /// arc's stat set, which takes what it lacks from the skill's own list (0x142574642). It is the beams' alone: an arrow's
    /// chains are <see cref="ProjectileContinuationPoe2.ChainsStat"/>, and number_of_chains is not read there.</summary>
    public static uint BeamChainsStat => 0x4ebfu;

    // The beams' set's own chains (LightningArrowArcPlayer), and the supports'.
    private static int BeamChains(Poe2Gems.Gem gem, SkillModifiers m) =>
        ProjectileContinuationPoe2.BeamChains(m, (gem.Effect.Sets ?? []).Skip(1).Sum(s => s.Stats.GetValueOrDefault("number_of_chains")));

    /// <summary>Whether Lightning Arrow's record carries <see cref="BeamChainsStat"/>: env <c>Game_POE2_BEAM_CHAINS</c>, on
    /// unless "0" (the client's beams then end at the first monster).</summary>
    public static bool BeamChainsInRecord { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BEAM_CHAINS") != "0";

    /// <summary>
    /// A sustained orb (<see cref="World.Poe2SkillRecordStats.Orb"/>) with the server's own modifiers, for the record and
    /// for the server's orb alike: the duration (<paramref name="durationMs"/>, or the gem's with the supports' duration
    /// when null), the area as the client's calculators fold it into a radius percent, the cast speed the record carries
    /// (<see cref="CastTimeStats"/>) and the supports' <c>base_limit_+</c>.
    /// </summary>
    public static World.Poe2Orb? OrbOf(string? active, IReadOnlyDictionary<string, int> stats, int? durationMs, SkillModifiers m)
    {
        static int Final(double more) => (int)Math.Round((more - 1) * 100, MidpointRounding.AwayFromZero);
        int duration = durationMs ?? (SupportMechanicsPoe2.Duration
            ? SupportMechanicsPoe2.ScaleMs(stats.GetValueOrDefault("base_skill_effect_duration"), m.DurationMultiplier)
            : stats.GetValueOrDefault("base_skill_effect_duration"));
        var area = new Dictionary<string, int> { ["base_skill_area_of_effect_+%"] = m.AreaIncrease, ["skill_area_of_effect_+%_final"] = Final(m.AreaMore) };
        return World.Poe2SkillRecordStats.Orb(active, stats, duration, World.Poe2SkillRecordStats.TotalAreaRadiusPercent(area, null),
            World.Poe2SkillRecordStats.CastSpeedForScaling(m.CastSpeedIncrease, Final(m.CastSpeedMore)), m.LimitAdded, m.Stat("skill_has_double_limit") != 0) is { } orb
            ? orb with { Chains = ProjectileContinuationPoe2.BeamChains(m, orb.Chains) } : null;     // with the supports': its record and its bolts go by them
    }

    /// <summary>virtual_base_spell_cast_time_ms, combined_cast_speed_+% and combined_cast_speed_+%_final (Stats rows
    /// 8677, 7344, 7345 + 1), build 26744644.</summary>
    public static uint VirtualBaseSpellCastTimeMsStat => 0x217eu;
    /// <summary>total_cast_time_+_ms (1.0; the client's spell_cast_time_ms, 0x14275a540, adds it after the speed).</summary>
    public static uint TotalCastTimeAddedStat => 0x4379u;
    public static uint CombinedCastSpeedStat => 0x1c59u;
    public static uint CombinedCastSpeedFinalStat => 0x1c5au;

    /// <summary>virtual_warcry_speed_+% (1.0): all that a warcry's action divides its time by, but the action speed (0x141d98460); its value has
    /// warcry_speed_+%, virtual_skill_speed_+% and the finals (0x1428037d0). virtual_skill_speed_+%: that of a skill that is neither an attack
    /// nor a spell (0x141d862e4), a mark's with mark_use_speed_+% (0x1428024b0).</summary>
    public static uint WarcrySpeedStat => 0x4dbeu;
    public static uint SkillSpeedStat => 0x4cabu;

    /// <summary>virtual_totem_placement_speed_+% (Stats row 19902 + 1): the ShockwaveTotem action (0x141c2c6f0) times
    /// the placing with it.</summary>
    public static uint TotemPlacementSpeedStat => 0x4dbfu;

    /// <summary>virtual_totem_placement_speed_+% (1.0 client 0x142803ae0): summon_totem_cast_speed_+% and the skill speed's
    /// increases add up, times the skill speed's "more". An attack's speed does not count.</summary>
    public static int TotemPlacementSpeed(SkillModifiers m, IReadOnlyDictionary<string, int>? player)
    {
        int increase = m.Stat("summon_totem_cast_speed_+%") + (player?.GetValueOrDefault("summon_totem_cast_speed_+%") ?? 0)
            + (player?.GetValueOrDefault("skill_speed_+%") ?? 0);
        return Round(Math.Max(0, 100 + increase) * m.CastSpeedMore - 100);
    }

    /// <summary>
    /// The stats a spell's record carries for the client to time its cast (PORTING-POE2.md, "Hit timing from animation
    /// data", "The player", *The requested duration*). The generic action's request 0x141a48000 asks the animation for
    /// duration = base × vt+0x6f0 + vt+0x730. For a spell (action vt+0x738: the action's kind, vt+0x10, is 1) the base
    /// 0x141a4e260 is the skill's virtual_base_spell_cast_time_ms / 1000 (0x141a4e4e9), and when that is 0 the client logs
    /// "Skill {} missing attack d…" (0x143425000) and takes 1.0 s; vt+0x6f0 (0x141a4e8e0) is
    /// 1 / max(0.01, (1 + combined_cast_speed_+% / 100) × (1 + combined_cast_speed_+%_final / 100) × the action speed);
    /// vt+0x730 (0x141a4eb90) adds total_cast_time_+_ms. Without these stats every spell asked for 1.0 s: live
    /// (logs/combat-client-20261201b) Spark (CastTime 700), Unearth (950) and Contagion (1000) all played their
    /// 1000 ms `_01` clip with the contact at clip 0.425 s about 395 ms in, while the server timed Spark's `_02` (750 ms,
    /// contact 386 ms) at 0.7 s: release 360 ms. The values are the server's own (<see
    /// cref="InstanceSessionPoe2.BaseCastMs"/>, <see cref="SkillModifiers.CastSpeedIncrease"/> / <see
    /// cref="SkillModifiers.CastSpeedMore"/>), so the client's cast and the server's agree. Empty for a non-spell.
    /// </summary>
    public static IReadOnlyList<(uint Key, int Value)> CastTimeStats(Poe2Gems.Effect effect, Poe2Gems.Combat? combat, SkillModifiers m)
    {
        // Cries and marks take their time from the game's table, and only the speed from the record. Without it the client's cry took its whole
        // 0.8 s, and what it does came here before it was heard (lab, 2026-12-27: the cry at 107 ms here, at 331 ms there).
        if (!effect.Is("Spell") && !effect.Is("Attack") && (effect.Is("Warcry") || effect.Is("Mark")))
        {
            int faster = (int)Math.Round((1 / m.ActionTimeMultiplier(attack: true) - 1) * 100, MidpointRounding.AwayFromZero);
            return faster == 0 ? [] : [(effect.Is("Warcry") ? WarcrySpeedStat : SkillSpeedStat, faster)];
        }
        // A Command is timed by the same stat (the CommandMinion action's vt+0x820 is true, 0x141d85b99 reads it): without it 1.0 s for its 0.4.
        if (!effect.Is("Spell") && !effect.Is("CommandsMinions") || effect.Is("Attack")) return [];
        int ms = InstanceSessionPoe2.BaseCastMs(effect, combat);
        if (ms <= 0) return [];
        var stats = new List<(uint Key, int Value)> { (VirtualBaseSpellCastTimeMsStat, ms) };
        if (m.CastSpeedIncrease != 0) stats.Add((CombinedCastSpeedStat, m.CastSpeedIncrease));
        // The client takes one final factor; the supports' "more" multipliers are their product (an integer percent,
        // rounded: the server's own factor is the unrounded product, which differs by under 0.5 %).
        int final = (int)Math.Round((m.CastSpeedMore - 1) * 100, MidpointRounding.AwayFromZero);
        if (final != 0) stats.Add((CombinedCastSpeedFinalStat, final));
        if (m.AddedCastMs != 0) stats.Add((TotalCastTimeAddedStat, m.AddedCastMs));
        return stats;
    }

    /// <summary>
    /// The stats an attack's record carries for the client to time its swing (<see cref="Poe2AttackTime"/>; PORTING-POE2.md,
    /// "The player", *The attack duration*): the hand's base duration is already in the hand's stats
    /// (main_hand_total_base_attack_duration_ms, and off_hand_total_base_attack_duration_ms with a weapon in the off hand,
    /// <see cref="Poe2StartingSkills.OffHandStats"/>); the speed is main_hand_attack_speed_+% (and off_hand_attack_speed_+%
    /// when the off hand's base is there), the gem's AttackSpeedMultiplier and its supports' attack speed folded into one
    /// whole percent (<see cref="AttacksPoe2.SpeedPercent"/>), which the server times the attack with too. Before, the
    /// record carried no speed: a gem attack asked the client for its weapon's time (Boneshatter's −40 % ignored).
    /// The gem's added time is in the hands' base durations (<see cref="AttacksPoe2.WithAddedTime"/>). Empty for a
    /// non-attack and for an attack at its weapon's speed.
    /// </summary>
    public static IReadOnlyList<(uint Key, int Value)> AttackTimeStats(Poe2Gems.Effect effect, Poe2Gems.Combat? combat,
        IReadOnlyList<(uint Key, int Value)>? handStats)
    {
        if (!effect.Is("Attack") || AttacksPoe2.SpeedPercent(combat) is not (not 0 and var pct)) return [];
        bool offHand = handStats?.Any(s => s.Key == Poe2AttackTime.OffHandTotalBaseAttackDurationStat) == true;
        return offHand
            ? [(Poe2AttackTime.MainHandAttackSpeedStat, pct), (Poe2AttackTime.OffHandAttackSpeedStat, pct)]
            : [(Poe2AttackTime.MainHandAttackSpeedStat, pct)];
    }

    /// <summary>Whether the gem skills' records carry their cooldowns (wave 83): on unless <c>Game_POE2_COOLDOWN_BAR=0</c>.
    /// Off, the client keeps no cooldown and shows none (as before wave 83); the server refuses early uses either way.</summary>
    public static bool CooldownsOnSkillBar { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COOLDOWN_BAR") != "0";

    /// <summary>The server's values of the supports socketed in a gem (<see cref="Poe2Gems.Support"/>).</summary>
    public static IEnumerable<Poe2Gems.Support> SupportValues(IEnumerable<(Poe2Gems.Gem Gem, int Level)>? supports) =>
        (supports ?? []).Select(s => s.Gem.At(s.Level)?.Combat?.Support).Where(s => s is not null)!;

    /// <summary>"This Skill's Attack Speed cannot be modified": 0 of every increase and more (the calculator
    /// main_hand_attack_speed_+%), so the gem's own multiplier stays, in the fight and in the client's record.</summary>
    internal static Poe2Gems.Combat? AtItsSpeed(Poe2Gems.Gem gem, Poe2Gems.Combat? own, Poe2Gems.Combat? supported) =>
        own is not null && supported is not null && gem.Effect.Flag(0, "attack_speed_cannot_be_modified")
            ? supported with { ActionTimeMultiplier = own.ActionTimeMultiplier } : supported;

    // The item retains its saved level. Use the last available row when a mastery exceeds the table.
    private static int SupportedLevel(Poe2Gems.Gem gem, int level, SkillModifiers modifiers) =>
        modifiers.MinionLevelAdded == 0 ? level : gem.At(level + modifiers.MinionLevelAdded)?.GemLevel ?? level;

    /// <summary>A gem's level combat values with the supports that can support it (wave 46 follow-up): <see cref="Supported(
    /// Poe2Gems.Combat?, SkillModifiers, bool)"/> of <see cref="SupportsPoe2.Modifiers"/>; spells take the cast speed.</summary>
    public static Poe2Gems.Combat? SupportedCombat(Poe2Gems.Gem gem, int level, IEnumerable<(Poe2Gems.Gem Gem, int Level)>? supports,
        IReadOnlyDictionary<string, int>? player = null)
    {
        var m = SupportsPoe2.Modifiers(gem, supports, player);
        var plain = BallistasPoe2.WithSockets(gem, gem.At(SupportedLevel(gem, level, m))?.Combat, supports);
        var combat = Supported(plain, m, attack: !m.SkillTypes.Contains("Spell") || m.SkillTypes.Contains("Attack"));
        combat = AtItsSpeed(gem, plain, combat);
        // The supports' duration and limit (SupportMechanicsPoe2.Duration).
        combat = SupportMechanicsPoe2.Lasting(combat, m);
        // The spirit the compatible supports reserve themselves (SupportMechanicsPoe2.Spirit).
        return SupportMechanicsPoe2.Spirit && combat is not null && supports is not null
            ? combat with
            {
                SupportSpirit = SupportsPoe2.Compatible(gem, supports).Where(s => s.Gem.Kind == Poe2Gems.SupportKind).Sum(s => s.Gem.At(s.Level)?.Combat?.Spirit ?? 0),
                SupportReservationPermyriad = SupportsPoe2.Compatible(gem, supports)
                    .Aggregate(10000, (all, s) => all * (s.Gem.SupportData?.At(s.Level)?.ReservationMultiplier ?? 100) / 100),
            }
            : combat;
    }

    /// <summary>The Actor skills of a character's saved gems (<see cref="Poe2Gems.Encode"/>), with the supports saved in
    /// the same list (<see cref="Poe2Gems.EncodeSupport"/>), for its player object.</summary>
    public static IReadOnlyList<GrantedSkillPoe2> Skills(Poe2Gems table, IEnumerable<int> gems, Hand? hand = null)
    {
        var list = gems.ToList();
        var supports = SavedSupports(table, list);
        var quality = Poe2Gems.Qualities(list);
        return
        [
            .. list.Where(v => !Poe2Gems.IsSupport(v)).Select(Poe2Gems.Decode)
                .Select(g => table.FindRow(g.Row) is { } gem
                    ? Skill(gem.WithQuality(quality.GetValueOrDefault(g.Slot)), Math.Max(1, g.Level), g.Slot, hand, supports.TryGetValue(g.Slot, out var s) ? [.. s.Values] : null)
                    : null)
                .Where(s => s is not null)!,
        ];
    }

    /// <summary>The saved supports by skill slot, then socket: support gems of the table only, sockets below <see
    /// cref="MaximumSupportSockets"/>, and in a meta gem the skill gems it uses, the first of a socket kept.</summary>
    public static Dictionary<int, SortedList<int, (Poe2Gems.Gem Gem, int Level)>> SavedSupports(Poe2Gems table, IEnumerable<int> gems)
    {
        var bySlot = new Dictionary<int, SortedList<int, (Poe2Gems.Gem Gem, int Level)>>();
        var saved = Poe2SavedGems.FoldSupportPairs(gems as IReadOnlyCollection<int> ?? gems.ToList());
        var metaSlots = saved.Where(v => !Poe2Gems.IsSupport(v) && !Poe2Gems.IsSupportState(v)).Select(Poe2Gems.Decode)
            .Where(g => table.FindRow(g.Row)?.Effect.Is("Meta") == true).Select(g => g.Slot).ToHashSet();
        foreach (var (row, level, slot, socket) in saved.Where(v => Poe2Gems.IsSupport(v) && !Poe2Gems.IsSupportState(v)).Select(Poe2Gems.DecodeSupport))
        {
            if (socket >= MaximumSupportSockets || table.FindRow(row) is not { } gem
                || (gem.Kind != Poe2Gems.SupportKind && !metaSlots.Contains(slot))) continue;
            var sockets = bySlot.TryGetValue(slot, out var found) ? found : bySlot[slot] = [];
            sockets.TryAdd(socket, (gem, Math.Max(1, level)));
        }
        return bySlot;
    }

    /// <summary>The hand with the skill's own <c>melee_range_+</c>: the client's main_hand_maximum_attack_distance (0x142779510)
    /// and the off hand's (0x142779db0) have it in them, so the record carries the sum for the client's range test and the
    /// server's.</summary>
    /// <param name="player">What the player's stats add to it.</param>
    internal static Hand? WithMeleeRange(Poe2Gems.Gem gem, int level, Hand? hand, int player = 0)
    {
        if (!InstanceSessionPoe2.HitDebuffs || hand?.Stats is not { } stats || !gem.Effect.Is("Melee")
            || player + (SkillCooldownPoe2.SkillStats(gem, level)?.GetValueOrDefault("melee_range_+") ?? 0) is var more && more == 0) return hand;
        return hand with { Stats = Farther(stats, more) };
    }

    /// <summary>An attack's stats with this much more reach of both hands.</summary>
    internal static IReadOnlyList<(uint Key, int Value)> Farther(IReadOnlyList<(uint Key, int Value)> stats, int more) =>
        [.. stats.Select(s => s.Key == Poe2StartingSkills.MainHandMaximumAttackDistance
            || s.Key == World.Poe2AttackTime.OffHandMaximumAttackDistanceStat ? (s.Key, s.Value + more) : s)];

    /// <summary>
    /// The hand with what the skill brings itself: its attack time (<see cref="Poe2Gems.Combat.AttackTimeMs"/>) and its
    /// weapon damage (<see cref="Poe2Gems.LevelSet.Weapon"/>) instead of the item's. The client does the same: with
    /// replace_off_hand_unarmed_attack_stats_with_shield_wieldable_type the off hand counts as one with weapon stats
    /// (0x1427cb1b0), so its base damage is off_hand_weapon_minimum_physical_damage (0x1426735b0), which the skill's level
    /// gives, and its time the override (0x142711390).
    /// </summary>
    public static Hand? OwnHand(Poe2Gems.Gem gem, Poe2Gems.Combat? combat, Hand? hand)
    {
        var own = combat?.Sets?.FirstOrDefault()?.Weapon;
        int time = combat is null ? 0 : combat.AttackTimeMs is not 0 and var level ? level : gem.Effect.Stat(combat, 0, "active_skill_base_attack_time_override");
        int stance = combat is null ? 0 : StanceTime(gem, combat);
        if (hand is null || !gem.Effect.Is("Attack") || time <= 0 && stance == 0 && own is not { Count: > 0 }) return hand;
        var stats = (hand.Stats ?? []).ToDictionary(s => s.Key, s => s.Value);
        if (time <= 0) time = stats.GetValueOrDefault(Poe2StartingSkills.MainHandBaseWeaponAttackDurationMs, Poe2StartingSkills.UnarmedAttackMs);
        time += stance;
        if (own is { Count: > 0 })
        {
            foreach (var keys in DamageKeys.Values.Append((Poe2StartingSkills.MainHandMinimumTotalDamage, Poe2StartingSkills.MainHandMaximumTotalDamage)))
                foreach (uint key in new[] { keys.Item1, keys.Item2 }) { stats.Remove(key); stats.Remove(key + OffHandDamageKey); }
            foreach (var (type, keys) in DamageKeys)
                if (own.TryGetValue(type.ToString().ToLowerInvariant(), out var range)) (stats[keys.Min], stats[keys.Max]) = range;
            int min = own.Values.Sum(v => v.Min), max = own.Values.Sum(v => v.Max);
            foreach (var (key, value) in Poe2StartingSkills.WeaponStats(min, max, time, stats.GetValueOrDefault(Poe2StartingSkills.MainHandMaximumAttackDistance)))
                if (!DamageKeys.Values.Any(k => k.Min == key || k.Max == key)) stats[key] = value;
        }
        stats[Poe2StartingSkills.MainHandBaseWeaponAttackDurationMs] = stats[Poe2StartingSkills.MainHandTotalBaseAttackDurationMs] = time;
        if (gem.Is("ShieldSkill")) stats[Poe2AttackTime.OffHandTotalBaseAttackDurationStat] = time;
        return hand with { Stats = [.. stats.Select(s => (s.Key, s.Value))] };
    }

    /// <summary>What a bear's skill takes longer on all fours, before the speed (0x1427110c0), in milliseconds. Nothing in the client sets
    /// is_in_bear_standing_stance_or_would_be: the server would have to, and this one never does.</summary>
    public static int StanceTime(Poe2Gems.Gem gem, Poe2Gems.Combat combat) =>
        gem.Effect.Stat(combat, 0, "bear_skills_additional_base_attack_time_when_performing_from_default_stance");

    /// <summary>The hand of a character's starting skills (<see cref="Poe2StartingSkills.For"/>): the attack's stats,
    /// and the weapon set's source when the weapon's own attack is there or the hand holds a weapon (its stats carry a
    /// main_hand_weapon_type: a bow before item-types.json had Bow Shot, K2; with source 0 the client judged Lightning
    /// Arrow with the default, unarmed hands and greyed it).</summary>
    public static Hand HandOf(IReadOnlyList<GrantedSkillPoe2>? skills, byte weaponSet = 0)
    {
        var stats = skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.PunchId)?.Stats;
        bool weapon = skills?.Any(s => s.Id == Poe2StartingSkills.WeaponAttackId) == true
            || stats?.Any(s => s.Key == Poe2StartingSkills.MainHandWeaponType && s.Value > 0) == true;
        // The weapon's own reach: what the player adds is the plain attack's here, and each gem gets it once (WithMeleeRange).
        if (stats?.FirstOrDefault(s => s.Key == Poe2StartingSkills.MainHandBaseMaximumAttackDistance).Value is > 0 and var reach)
            stats = [.. stats.Select(s => s.Key == Poe2StartingSkills.MainHandMaximumAttackDistance ? (s.Key, reach) : s)];
        return new(stats, weapon ? Poe2StartingSkills.WeaponSetSource(weaponSet) : (byte)0);
    }
}
