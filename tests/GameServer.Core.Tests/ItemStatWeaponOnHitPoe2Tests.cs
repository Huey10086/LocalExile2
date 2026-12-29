using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>What a weapon's own mods do when it hits, each mod of the table at its lowest and highest roll: penetration, bleeding,
/// maim, blind, daze, Culling Strike, Rage, broken armour. And what an item's mods keep off the player or give back of a hit.</summary>
public class ItemStatWeaponOnHitPoe2Tests(ITestOutputHelper output)
{
    internal static readonly Poe2Monsters.LevelStats Level = new(60, 100_000, 0, 0, Accuracy: 1000, Evasion: 100, Armour: 0);

    static Poe2Items.ItemType Mace => ItemWorldPoe2.Plain("One Hand Mace");
    static SavedItem Worn(Poe2Items.ItemType type, params SavedMod[] mods) =>
        ItemWorldPoe2.Item(type, mods) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };

    static IEnumerable<(string Mod, int Value, SavedMod Rolled)> Rolls(string stat) =>
        ItemStatLocalPoe2Tests.Rolls(id => id == stat).Select(r => (r.Mod.Id, r.Of(stat), r.Rolled));

    // Every item that has the stat at its lowest and highest roll: the mods on a mace, the implicits on their own bases; each beside
    // the same item without it.
    internal static IEnumerable<(string Name, int Value, SavedItem With, SavedItem Without)> Carriers(string stat) =>
        Rolls(stat).Select(r => (r.Mod, r.Value, Worn(Mace, r.Rolled), Worn(Mace))).Concat(
            from type in ItemWorldPoe2.Types.Values
            // Axes and claws too: no source gives them yet, a saved or made one works.
            where type.Id.Contains("/Four", StringComparison.Ordinal) && Item.CanSerialize(type.Components) && ItemWorldPoe2.RowOf(type) != 0xff
            from mod in type.Implicits ?? []
            where mod.Stats is [{ } only] && only.Id == stat
            from value in new[] { mod.Stats[0].Min, mod.Stats[0].Max }.Distinct()
            select (type.Name, value, ItemWorldPoe2.Item(type, implicits: [new SavedMod(mod.Hash, [value])]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }, Worn(type)));

    static (string Name, int Value, SavedItem With, SavedItem Without) Carrier(string stat) => Carriers(stat).Last();

    internal static InstanceSessionPoe2 World(IEnumerable<SavedItem> items, Poe2Monsters.LevelStats? level = null, MonsterRarity rarity = MonsterRarity.Normal,
        double chance = 0, params (string, int)[] monsterStats)
    {
        var monster = ItemWorldPoe2.Dummies(level, (205, 200))[0];
        monster = monster with
        {
            Object = monster.Object with { Life = 100_000, Rarity = rarity },
            Rolled = new Poe2MonsterRarity.Rolled(rarity, [], [], monsterStats.ToDictionary(s => s.Item1, s => s.Item2)),
        };
        var s = ItemWorldPoe2.World(items, monsters: [monster]);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);      // it hits, and is no critical hit
        s.MaimRandom = new ItemWorldPoe2.Always(chance);
        s.AilmentRandom = new ItemWorldPoe2.Always(chance);
        return s;
    }

    void Report(List<string> faults, int n, int least)
    {
        output.WriteLine($"{n} measured");
        Assert.True(faults.Count == 0, $"{faults.Count} of {n}: {string.Join("\n", faults.Take(20))}");
        Assert.True(n >= least, $"only {n} measured");
    }

    // 100 of the type beside the mace's own physical damage, on a monster of 60 % resistance.
    [Theory]
    [InlineData("local_fire_penetration_%", "fire")]
    [InlineData("local_cold_penetration_%", "cold")]
    [InlineData("local_lightning_penetration_%", "lightning")]
    [InlineData("local_fire_penetration_%", "cold")]
    public void Penetration_lowers_the_resistance_its_hits_meet(string stat, string type)
    {
        if (!ItemWorldPoe2.Ready) return;
        bool counts = stat.Contains(type);
        var added = ItemWorldPoe2.With(($"local_minimum_added_{type}_damage", 100), ($"local_maximum_added_{type}_damage", 100));
        int Dealt(int resistance, params SavedMod[] mods) =>
            ItemWorldPoe2.Attack(World([Worn(Mace, [added, .. mods])], monsterStats: ($"base_{type}_damage_resistance_%", resistance)), 1).Damage;
        int all = Dealt(0);
        // The attack deals its share of the hundred; what the resistance leaves is rounded down.
        int After(int resistance) => all - PlainAttackPoe2.Of(100) + (int)(PlainAttackPoe2.Of(100) * (100 - resistance) / 100.0 + 1e-6);
        Assert.Equal(After(60), Dealt(60));
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, value, rolled) in Rolls(stat))
            foreach (int resistance in new[] { 60, 5 })
            {
                n++;
                int expected = After(counts ? Math.Max(0, resistance - value) : resistance), actual = Dealt(resistance, rolled);
                if (actual != expected) faults.Add($"{mod} {value} against {resistance}: {actual} instead of {expected}");
            }
        Report(faults, n, 4);
    }

    // The state is put on when the roll of 100 is under the chance, and not at the chance.
    [Theory]
    [InlineData("local_chance_to_bleed_on_hit_%")]
    [InlineData("local_maim_on_hit_%")]
    [InlineData("local_chance_to_blind_on_hit_%")]
    [InlineData("local_weapon_daze_chance_%")]
    public void A_chance_on_hit_is_the_mods(string stat)
    {
        if (!ItemWorldPoe2.Ready) return;
        bool On(InstanceSessionPoe2 s, double t) => stat switch
        {
            "local_chance_to_bleed_on_hit_%" => s.MonsterSpellDot(0) > 0,
            "local_maim_on_hit_%" => s.MonsterMaimed(0, t) < 1,
            "local_chance_to_blind_on_hit_%" => s.MonsterBlinded(0, t),
            _ => s.MonsterDazed(0, t),
        };
        bool After(double chance, SavedItem weapon)
        {
            var s = World([weapon], Level, chance: chance);
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
            Assert.True(damage > 0);
            return On(s, 1 + seconds);
        }
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, value, rolled, plain) in Carriers(stat))
        {
            n++;
            if (After(0, plain)) faults.Add($"{mod}: also without it");
            if (!After((value - 0.5) / 100, rolled)) faults.Add($"{mod} {value}: not under its chance");
            if (value < 100 && After((value + 0.5) / 100, rolled)) faults.Add($"{mod} {value}: over its chance");
        }
        Report(faults, n, 2);
    }

    [Fact]
    public void A_bleed_is_30_percent_of_the_physical_damage_a_second()
    {
        if (!ItemWorldPoe2.Ready) return;
        var s = World([Carrier("local_chance_to_bleed_on_hit_%").With], Level);
        int damage = ItemWorldPoe2.Attack(s, 1).Damage;
        Assert.Equal(damage * 0.3, s.MonsterSpellDot(0), 3);
    }

    // KeywordPopups: Blind 20 % less accuracy and evasion for 4 seconds; Maim 15 % reduced evasion; Daze 50 % more stun buildup for 8.
    [Fact]
    public void Blind_and_daze_do_what_their_words_say()
    {
        if (!ItemWorldPoe2.Ready) return;
        var s = World([Carrier("local_chance_to_blind_on_hit_%").With], Level);
        Assert.Equal((1000, 100), (s.MonsterAccuracy(0, 1), s.MonsterEvasion(0, 1)));
        double hit = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
        Assert.Equal((800, 80), (s.MonsterAccuracy(0, hit), s.MonsterEvasion(0, hit)));
        Assert.Equal((800, 80), (s.MonsterAccuracy(0, hit + 3.9), s.MonsterEvasion(0, hit + 3.9)));
        Assert.Equal((1000, 100), (s.MonsterAccuracy(0, hit + 4.1), s.MonsterEvasion(0, hit + 4.1)));

        var daze = Carrier("local_weapon_daze_chance_%");
        double Buildup(double after, bool with)
        {
            var w = World([with ? daze.With : daze.Without], Level);
            double t = 1 + ItemWorldPoe2.Attack(w, 1).Seconds + after;
            WornStats.Call(w, "StunMonster", 0, 100, 0, t);
            double before = w.MonsterStunShare(0);
            WornStats.Call(w, "StunMonster", 0, 100, 0, t);
            return w.MonsterStunShare(0) - before;
        }
        Assert.True(Buildup(0, false) > 0);
        Assert.Equal(1.5, Buildup(0, true) / Buildup(0, false), 6);
        Assert.Equal(1.5, Buildup(7.9, true) / Buildup(7.9, false), 6);
        Assert.Equal(1, Buildup(8.1, true) / Buildup(8.1, false), 6);
    }

    // "Normal enemies if their life is at 35% or below. Magic enemies ... at 20%, Rare at 10% and Unique at 5%", before the hit.
    [Theory]
    [InlineData("local_culling_strike", MonsterRarity.Normal, 35, true)]
    [InlineData("local_culling_strike", MonsterRarity.Magic, 20, true)]
    [InlineData("local_culling_strike", MonsterRarity.Rare, 10, true)]
    [InlineData("local_culling_strike", MonsterRarity.Unique, 5, true)]
    [InlineData("local_culling_strike_vs_unique_enemy", MonsterRarity.Unique, 5, true)]
    [InlineData("local_culling_strike_vs_unique_enemy", MonsterRarity.Rare, 10, false)]
    [InlineData(null, MonsterRarity.Normal, 35, false)]
    public void A_culling_weapon_kills_at_the_rarities_share(string? stat, MonsterRarity rarity, int percent, bool culls)
    {
        if (!ItemWorldPoe2.Ready) return;
        bool Dies(int life)
        {
            var s = World([stat is null ? Worn(Mace) : Carrier(stat).With], Level, rarity);
            WornStats.SetMonsterLife(s, 0, life);
            WornStats.Set(s, "_random", new Random(1));      // its drops draw until one fits
            Assert.True(ItemWorldPoe2.Attack(s, 1).Damage > 0);
            return s.MonsterLife(0) <= 0;
        }
        Assert.Equal(culls, Dies(percent * 1000));
        Assert.False(Dies(percent * 1000 + 1));
    }

    [Fact]
    public void Rage_and_broken_armour_on_hit()
    {
        if (!ItemWorldPoe2.Ready) return;
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, value, rolled, _) in Carriers("local_gain_X_rage_on_hit"))
        {
            n++;
            var s = World([rolled], Level);
            ItemWorldPoe2.Attack(s, 1);
            if (s.CurrentRage != value) faults.Add($"{mod} {value}: {s.CurrentRage} Rage");
        }
        foreach (var (mod, value, rolled, _) in Carriers("local_apply_X_armour_break_on_hit"))
        {
            n++;
            var s = World([rolled], Level with { Armour = 5000 });
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            // A normal monster's armour breaks by three times the amount (ArmourBreakPoe2Tests).
            if (s.MonsterArmour(0, t) != 5000 - 3 * value) faults.Add($"{mod} {value}: {s.MonsterArmour(0, t)} armour left");
        }
        var plain = World([Worn(Mace)], Level with { Armour = 5000 });
        double at = 1 + ItemWorldPoe2.Attack(plain, 1).Seconds;
        Assert.Equal((0, 5000), (plain.CurrentRage, plain.MonsterArmour(0, at)));
        Report(faults, n, 6);
    }

    [Fact]
    public void An_item_keeps_light_stuns_and_bleeding_off_the_player()
    {
        if (!ItemWorldPoe2.Ready) return;
        bool Stunned(SavedItem item)
        {
            var s = World([item], Level);
            s.StunMessages = true;
            s.StunRandom = new ItemWorldPoe2.Always(0);
            WornStats.Call(s, "StunPlayer", 0, 800, new Poe2Monsters.Attack(800, 800, 2000, 7, 21391, 26777), 1.0);
            return s.PlayerStunned(1.01);
        }
        var (_, _, plate, bare) = Carrier("cannot_be_light_stunned");
        Assert.True(Stunned(bare));
        Assert.False(Stunned(plate));

        var (_, _, coat, plain) = Carrier("immune_to_bleeding");
        Assert.False(World([plain]).PlayerAilmentImmune(PlayerAilmentPoe2.Bleed, 1));
        Assert.True(World([coat]).PlayerAilmentImmune(PlayerAilmentPoe2.Bleed, 1));
    }

    // Of a hit of 300 physical and 100 fire, 60 cold, 40 lightning: the share of the types' part, over 8 seconds.
    [Theory]
    [InlineData("elemental_damage_taken_%_recouped_as_life", 200)]
    [InlineData("fire_damage_taken_goes_to_life_over_4_seconds_%", 100)]
    [InlineData("cold_damage_taken_goes_to_life_over_4_seconds_%", 60)]
    [InlineData("lightning_damage_taken_goes_to_life_over_4_seconds_%", 40)]
    public void Damage_taken_of_a_type_is_recouped_as_life(string stat, int part)
    {
        if (!ItemWorldPoe2.Ready) return;
        double Life(SavedItem item)
        {
            var s = World([item]);
            s.Tick(0.1);
            WornStats.Set(s, "_playerLife", 1);
            IReadOnlyList<(Poe2DamageType, int)> parts = [(Poe2DamageType.Physical, 300), (Poe2DamageType.Fire, 100), (Poe2DamageType.Cold, 60), (Poe2DamageType.Lightning, 40)];
            WornStats.Set(s, "_playerHitParts", parts);
            WornStats.Call(s, "NoteRecoup", 500, 0.1);
            for (int i = 2; i <= 100; i++) s.Tick(i / 10.0);
            return s.PlayerLife;
        }
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, value, with, without) in Carriers(stat))
        {
            n++;
            double gained = Life(with) - Life(without);
            if (Math.Abs(gained - part * value / 100.0) > 1) faults.Add($"{mod} {value}: {gained}");
        }
        Report(faults, n, 1);
    }
}
