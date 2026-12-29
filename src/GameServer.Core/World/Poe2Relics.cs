using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

// Ordinary domain-8 affixes from the matching local tables. mods.json omits domain 8.
// A magic relic must never become a source of affixes for currency crafting on regular gear.
internal sealed class Poe2Relics
{
    internal enum Effect
    {
        Life, Maximum, Restoration, Spring, Room, Avoid, MonsterTaken, GuardTaken, BossTaken,
        MonsterDealt, GuardHonour, BossHonour, Resistance, MaximumResistance, PreventZero,
        DoubleMonsterWater, DoubleFountainWater, MerchantCost, BossHonourRestore, StartingWater,
        WaterPerRoom, Reveal, MerchantOptions, RelicDrop, Defences, TrapDamage, Movement, RollDistance,
        SlowPotency, CritReduction, AdditionalKey, KeyHonour, MonsterSpeed, KeyDrop, UpgradeKey
    }

    internal readonly record struct Tier(Effect Stat, int Size, bool Prefix, int Level, int Min, int Max);
    internal static readonly IReadOnlyDictionary<ushort, Tier> Tiers = Build();

    private static Dictionary<ushort, Tier> Build()
    {
        // 1.0.1 Mods, Stats and Tags. The two zero-weight tiers are recognisable on existing items only.
        // The arguments after prefix are (HASH16, minimum item level, roll min, roll max).
        var rows = new Dictionary<ushort, Tier>();
        void Add(Effect stat, int size, bool prefix, params (ushort Hash, int Level, int Min, int Max)[] tiers)
        {
            foreach (var t in tiers) rows.Add(t.Hash, new(stat, size, prefix, t.Level, t.Min, t.Max));
        }
        Add(Effect.Life, 2, true, (7678, 1, 5, 8), (32869, 40, 9, 12), (18791, 55, 13, 16), (47482, 67, 17, 20), (27029, 76, 21, 25));
        Add(Effect.Maximum, 2, true, (13878, 1, 9, 12), (41811, 40, 13, 16), (20611, 55, 17, 20), (29044, 67, 21, 24), (34073, 76, 25, 30));
        Add(Effect.Maximum, 3, true, (20323, 1, 17, 20), (42222, 40, 21, 24), (56833, 55, 25, 30), (36670, 67, 31, 35), (43895, 76, 36, 45));
        Add(Effect.Restoration, 3, true, (22396, 1, 16, 20), (50243, 50, 21, 24), (42907, 70, 25, 29), (17636, 75, 30, 34), (45887, 80, 35, 45));
        Add(Effect.Restoration, 2, true, (21602, 1, 6, 10), (22655, 50, 11, 15), (22596, 70, 16, 20), (54573, 75, 21, 24), (16362, 80, 25, 29));
        Add(Effect.Spring, 3, false, (11180, 1, 25, 35), (36518, 45, 30, 39), (50007, 60, 40, 49), (15356, 72, 50, 59), (60403, 78, 60, 75));
        Add(Effect.Room, 4, false, (32055, 60, 10, 14), (56059, 70, 15, 19), (12200, 75, 20, 24), (9743, 80, 25, 30));
        Add(Effect.Avoid, 4, false, (63792, 1, 6, 7), (1047, 55, 8, 9), (2672, 69, 10, 11), (48680, 78, 12, 15));
        Add(Effect.MonsterTaken, 4, true, (36535, 1, 11, 15), (49199, 56, 16, 20), (59172, 77, 21, 30));
        Add(Effect.GuardTaken, 3, true, (63326, 1, 11, 15), (23783, 60, 16, 20), (3607, 78, 21, 30));
        Add(Effect.BossTaken, 3, true, (15606, 1, 11, 15), (45029, 60, 16, 20), (42191, 78, 21, 30));
        Add(Effect.MonsterDealt, 4, true, (41836, 1, -6, -6), (26377, 56, -8, -7), (41286, 77, -12, -9));
        Add(Effect.GuardHonour, 3, true, (39114, 1, -5, -5), (58873, 60, -7, -6), (52188, 78, -10, -8));
        Add(Effect.BossHonour, 3, true, (51462, 1, -5, -5), (22527, 60, -7, -6), (15995, 78, -10, -8));
        Add(Effect.Resistance, 2, false, (24587, 1, 8, 10), (45598, 40, 11, 13), (40250, 55, 14, 16), (42231, 67, 17, 19), (18120, 76, 20, 22));
        Add(Effect.Resistance, 3, false, (11259, 1, 15, 20), (51990, 40, 21, 25), (19010, 55, 26, 30), (20269, 67, 31, 35), (25843, 76, 36, 40));
        Add(Effect.MaximumResistance, 4, false, (61415, 60, 2, 3), (54889, 78, 4, 5));
        Add(Effect.PreventZero, 4, true, (61653, 1, 5, 8), (29617, 75, 9, 12));
        Add(Effect.DoubleMonsterWater, 2, false, (19934, 1, 5, 6), (24866, 35, 7, 8), (31246, 54, 9, 10), (29349, 70, 11, 15));
        Add(Effect.DoubleFountainWater, 2, false, (43003, 1, 5, 6), (45423, 35, 7, 8), (3534, 54, 9, 10), (27392, 70, 11, 15));
        Add(Effect.MerchantCost, 3, false, (23705, 1, -7, -6), (1893, 74, -10, -8));
        Add(Effect.BossHonourRestore, 3, false, (3545, 1, 40, 59), (60920, 45, 60, 79), (59243, 60, 80, 99), (31918, 72, 100, 119), (11398, 78, 120, 150));
        Add(Effect.StartingWater, 2, true, (20085, 1, 30, 39), (37681, 40, 40, 49), (32482, 55, 50, 59), (44860, 67, 40, 49), (45401, 76, 50, 59));
        Add(Effect.WaterPerRoom, 4, false, (16671, 1, 11, 15), (27439, 56, 16, 20), (17227, 77, 21, 30));
        Add(Effect.Reveal, 3, false, (39256, 1, 1, 1), (27232, 76, 2, 2));
        Add(Effect.Reveal, 4, false, (12574, 1, 2, 3), (17199, 76, 4, 4));
        Add(Effect.MerchantOptions, 3, true, (23196, 60, 1, 1), (10978, 72, 1, 1));
        Add(Effect.RelicDrop, 2, false, (25670, 1, 6, 10), (60229, 50, 11, 15), (60464, 80, 16, 20));
        Add(Effect.Defences, 2, true, (19951, 1, 20, 29), (17196, 50, 30, 39), (33278, 65, 40, 49), (31491, 75, 50, 70));
        Add(Effect.TrapDamage, 2, true, (29928, 1, -4, -3), (52799, 1, -7, -5), (45865, 78, -10, -8));
        Add(Effect.Movement, 2, true, (26439, 1, 3, 4), (56260, 55, 5, 6), (19812, 78, 7, 10));
        Add(Effect.RollDistance, 2, false, (39880, 1, 3, 4), (3833, 70, 5, 7));
        Add(Effect.SlowPotency, 2, false, (30390, 1, -11, -8), (32596, 55, -15, -12), (60121, 76, -20, -16));
        Add(Effect.CritReduction, 2, false, (12966, 1, 12, 15), (48584, 55, 16, 19), (22003, 76, 20, 25));
        Add(Effect.AdditionalKey, 4, true, (22961, 1, 7, 9), (48701, 60, 10, 12), (58426, 78, 13, 16));
        Add(Effect.KeyHonour, 4, false, (25395, 1, 25, 35), (10261, 45, 30, 39), (14619, 60, 40, 49), (46547, 72, 50, 59), (45610, 78, 60, 75));
        Add(Effect.MonsterSpeed, 4, true, (65428, 1, -4, -4), (26969, 60, -5, -5), (59061, 78, -7, -6));
        Add(Effect.KeyDrop, 2, false, (47638, 1, 6, 10), (60509, 50, 11, 15), (55753, 65, 16, 20), (45492, 75, 21, 25));
        Add(Effect.UpgradeKey, 4, true, (6617, 1, 3, 4), (47929, 60, 5, 6), (28488, 77, 7, 9));
        return rows;
    }

    private const string Base = "Metadata/Items/Relics/SanctumRelic";
    private static int Size(Poe2Items.ItemType type)
    {
        if (!Poe2Build.Is100 || type.ClassName != "Relic" || !type.Components.Contains("Mods") ||
            type.Id != $"{Base}{type.Width}x{type.Height}") return 0;
        int cells = type.Width * type.Height;
        return cells is 2 or 3 or 4 ? cells : 0;
    }

    // 10978 and 29928 have no positive spawn tag. Critical mitigation is read for
    // preservation but cannot be rolled without a source of confirmed incoming critical strikes.
    internal static bool CanRoll(ushort hash) =>
        hash is not (10978 or 29928) && Tiers.TryGetValue(hash, out var row) && row.Stat != Effect.CritReduction;

    internal static bool Fits(Poe2Items.ItemType type, ItemMod mod) =>
        mod.Section == ModSection.Explicit && mod.Values is [var value] && Tiers.TryGetValue(mod.Hash, out var tier) &&
        tier.Size == Size(type) && value >= tier.Min && value <= tier.Max;

    // Local rewards: an urn with two low-level lines for the first admission and a random
    // usable base for the boss. No claims about the server's original weights or drop rate.
    internal static (Poe2Items.ItemType Type, Item Item)? Roll(IReadOnlyDictionary<string, Poe2Items.ItemType> types,
        int level, Random random, bool starter = false)
    {
        level = Math.Clamp(level, 1, 100);
        var options = types.Values.Where(t => Size(t) > 0 && t.DropLevel <= level &&
            (!starter || t.Id == Base + "1x2")).OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        if (options.Count == 0) return null;
        var type = options[random.Next(options.Count)];
        var pool = Tiers.Where(p => p.Value.Size == Size(type) && p.Value.Level <= level && CanRoll(p.Key) &&
            (!starter || p.Key is 13878 or 24587)).ToList();
        var mods = new List<ItemMod>();
        foreach (var group in pool.GroupBy(p => p.Value.Prefix))
        {
            var (hash, roll) = group.ElementAt(random.Next(group.Count()));
            mods.Add(new(ModSection.Explicit, hash, [random.Next(roll.Min, roll.Max + 1)]));
        }
        return mods.Count == 0 ? null : (type, Poe2Items.Create(type) with
            { ItemLevel = (byte)level, Rarity = ItemRarity.Magic, Identified = true, Mods = mods });
    }

    // RelicInventoryLayout has six central starting cells. Each test unlocks another three.
    // Local UI substitute: pack identified magic relics once at admission in main-bag order,
    // without rotation. No stats are read again from items during the attempt.
    private static readonly int[,] Unlock = { { 3, 1, 1, 2, 9 }, { 2, 0, 0, 0, 3 }, { 3, 0, 0, 0, 4 }, { 9, 4, 1, 2, 4 } };
    private int _occupied;
    private readonly Dictionary<Effect, int> _stats = [];
    internal int Count { get; private set; }
    internal int this[Effect stat] => _stats.GetValueOrDefault(stat);

    // The relic grid is fixed for the attempt. Persist its rolled totals, never re-read what
    // happens to be in the bag when the player returns to a room or crosses to the next floor.
    internal Dictionary<string, int> SaveTotals() => _stats.ToDictionary(p => p.Key.ToString(), p => p.Value);
    internal static Poe2Relics RestoreTotals(int count, Dictionary<string, int> totals)
    {
        if (count is < 0 or > 20 || totals is null || totals.Count > 2 * count)
            throw new InvalidDataException("Invalid relic count.");
        var relics = new Poe2Relics { Count = count };
        foreach (var (name, total) in totals)
        {
            if (!Enum.TryParse<Effect>(name, out var effect) || !Enum.IsDefined(effect) || effect.ToString() != name ||
                total is < -10000 or > 10000) throw new InvalidDataException("Invalid relic total.");
            relics._stats.Add(effect, total);
        }
        return relics;
    }

    internal bool Add(Poe2Items.ItemType type, Item item, int cleared)
    {
        if (item.StackSize != 1 || item.Rarity != ItemRarity.Magic || !item.Identified || item.TypeHash != type.Hash ||
            item.Mods.Count is < 1 or > 2 || item.Mods.Any(m => !Fits(type, m) || Tiers[m.Hash].Level > item.ItemLevel) ||
            item.Mods.Count == 2 && Tiers[item.Mods[0].Hash].Prefix == Tiers[item.Mods[1].Hash].Prefix)
            return false;
        if (!Place(type, cleared)) return false;
        Count++;
        foreach (var m in item.Mods)
        {
            Effect stat = Tiers[m.Hash].Stat;
            _stats[stat] = this[stat] + m.Values[0];
        }
        return true;
    }

    internal bool Place(Poe2Items.ItemType type, int cleared)
    {
        if (Size(type) == 0) return false;
        for (int y = 0; y + type.Height <= 4; y++)
        for (int x = 0; x + type.Width <= 5; x++)
        {
            int mask = 0;
            for (int dy = 0; dy < type.Height; dy++)
            for (int dx = 0; dx < type.Width; dx++)
                if (Unlock[y + dy, x + dx] <= Math.Clamp(cleared, 0, 4)) mask |= 1 << ((y + dy) * 5 + x + dx);
            if ((_occupied & mask) != 0 || System.Numerics.BitOperations.PopCount((uint)mask) != type.Width * type.Height) continue;
            _occupied |= mask;
            return true;
        }
        return false;
    }
}
