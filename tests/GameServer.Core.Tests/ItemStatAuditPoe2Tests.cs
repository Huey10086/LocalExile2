using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the check of the marks (each stat switched off, then halved) found unproven: both ends of a damage range, chances
/// other than 100 %, and effects no test saw.</summary>
[Collection(SharedState.Name)]
public class ItemStatAuditPoe2Tests : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready || !PresetWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string Stat, int Value)[] stats) => stats.ToDictionary(s => s.Stat, s => s.Value);

    // The brute beside the player strikes, or with `shot` shoots an arrow: what the player loses.
    static int Struck(bool shot, params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(1000), Stats = Stats(("base_maximum_life", 100_000)) }, Stats(stats));
        s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(0.5);
        s.HitTypes = new([.. Enumerable.Repeat((1_000_000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
        {
            ["Metadata/Monsters/Test/Brute"] = new(new Poe2HitTypes.Hit("blow", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 100 }, new Dictionary<string, int>()) { Attack = true }, null),
        });
        if (shot)
        {
            List<Poe2Monster> monsters = [.. (IReadOnlyList<Poe2Monster>)SkillsEastWorldPoe2.Field(s, "_monsters")!];
            monsters[1] = monsters[1] with { Attack = monsters[1].Attack! with { Projectile = new("Metadata/Projectiles/DefaultArrow", 100, 1) } };
            WornStats.Set(s, "_monsters", monsters);
        }
        int before = s.PlayerLife;
        for (double end = t + 30; t < end && s.PlayerLife >= before;) t = Bench.Play(s, t, t + 1 / 30.0);
        return before - s.PlayerLife;
    }

    [Fact]
    public void Less_physical_damage_from_projectile_attacks_only()
    {
        if (Off) return;
        const string Shots = "physical_ranged_attack_damage_taken_+", Attacks = "physical_attack_damage_taken_+";
        var (blow, shot) = (Struck(false), Struck(true));
        Assert.True(blow > 100 && shot > 100, $"{blow} and {shot}");
        Assert.Equal((blow, shot - 15), (Struck(false, (Shots, -15)), Struck(true, (Shots, -15))));
        Assert.Equal((blow - 15, shot - 15), (Struck(false, (Attacks, -15)), Struck(true, (Attacks, -15))));
        Assert.Equal(shot - 25, Struck(true, (Shots, -15), (Attacks, -10)));
    }

    // The chaos of Blackheart and the like, which no ordinary modifier has: the lowest roll adds the minimum, the highest the maximum.
    [Theory]
    [InlineData(0, 5)]
    [InlineData(0.999999, 90)]
    public void Added_chaos_damage_of_a_ring_is_dealt_by_attacks(double roll, int added)
    {
        if (Off) return;
        int Strike(bool worn)
        {
            var (mace, ring) = (ItemWorldPoe2.Plain("One Hand Mace"), ItemWorldPoe2.Plain("Ring"));
            var s = World(roll, Wear(mace), worn ? OfUnique(ring, "attack_minimum_added_chaos_damage", 5, 90) : Wear(ring));
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        Assert.Equal(Strike(false) + PlainAttackPoe2.Of(added), Strike(true));
    }

    static SavedItem Wear(Poe2Items.ItemType type, params SavedMod[] mods) =>
        ItemWorldPoe2.Item(type, mods) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };

    // With the modifier of a unique that begins with this stat, as that unique.
    static SavedItem OfUnique(Poe2Items.ItemType type, string stat, params int[] values)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var unique = ItemWorldPoe2.Uniques.All.First(u => u.Word is not null && u.Mods.Any(m => m.Stats.FirstOrDefault()?.Id == stat));
        return ItemWorldPoe2.Item(type, [new SavedMod(unique.Mods.First(m => m.Stats.FirstOrDefault()?.Id == stat).Hash, values)], unique: true, word: unique.Word)
            with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static InstanceSessionPoe2 World(double roll, params SavedItem[] items)
    {
        var s = ItemWorldPoe2.World(items, monsters: ItemWorldPoe2.Dummies(null, (205, 200)), roll: roll);
        if (roll == 0) s.BonusPlayerStats["critical_strike_chance_+%"] = -100;   // the lowest roll would also be a critical hit
        return s;
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(0.999999, 900)]
    public void Agnars_cold_per_level_has_two_ends(double roll, int added)
    {
        if (Off) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        int Strike(SavedItem worn) => ItemWorldPoe2.Attack(World(roll, worn), 1).Damage;
        Assert.Equal(Strike(Wear(mace)) + PlainAttackPoe2.Of(added), Strike(OfUnique(mace, "local_minimum_added_cold_damage_per_player_level", 4, 9)));   // level 100
    }

    // The added part of a base's hidden implicit, at both ends of the weapon's damage.
    [Theory]
    [InlineData(0)]
    [InlineData(0.999999)]
    public void A_bases_hidden_added_damage_has_two_ends(double roll)
    {
        if (Off) return;
        int n = 0;
        foreach (var type in ItemWorldPoe2.Types.Values.Where(t => t.Weapon is not null && t.Id.Contains("/Four") && Item.CanSerialize(t.Components) && ItemWorldPoe2.RowOf(t) != 0xff))
            foreach (var mod in (type.Implicits ?? []).Where(m => m.Stats.Any(s => s.Id.StartsWith("local_weapon_implicit_hidden_added_"))))
            {
                if (type.ClassName is "TrapTool" or "Crossbow" or "Talisman") continue;
                int Of(string part) => mod.Stats.Where(s => s.Id.Contains(part)).Sum(s => s.Max);
                int weapon = roll == 0 ? type.Weapon!.MinimumDamage : type.Weapon!.MaximumDamage;
                double turned = new[] { "fire", "cold", "lightning", "chaos" }.Sum(t => (double)weapon * Of($"hidden_%_base_damage_is_{t}") / 100);
                double expected = weapon * (100 - Of("hidden_%_base_damage_is_")) / 100.0 + turned + Of(roll == 0 ? "hidden_added_minimum_" : "hidden_added_maximum_");
                var item = Wear(type) with { Implicits = [new SavedMod(mod.Hash, [.. mod.Stats.Select(s => s.Max)])] };
                // The attack deals its share of it, each type in whole points.
                Assert.InRange(ItemWorldPoe2.Attack(World(roll, item), 1).Damage, expected * PlainAttackPoe2.Grown - 1.5, expected * PlainAttackPoe2.Grown + 1.5);
                n++;
            }
        Assert.True(n > 0);
    }

    [Theory]
    [InlineData("physical")]
    [InlineData("fire")]
    [InlineData("cold")]
    [InlineData("lightning")]
    public void Thorns_have_two_ends(string type)
    {
        if (Off) return;
        int Back(double roll)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(1000), Stats = Stats(("base_maximum_life", 100_000)) },
                Stats(($"thorns_minimum_base_{type}_damage", 40), ($"thorns_maximum_base_{type}_damage", 300), ("block_chance_+%", -100_000), ("base_cannot_evade", 1)));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(roll);
            int before = s.MonsterLife(1);
            for (double end = t + 10; t < end && s.MonsterLife(1) == before;) t = Bench.Play(s, t, t + 1 / 30.0);
            return before - s.MonsterLife(1);
        }
        Assert.Equal((40, 300), (Back(0), Back(0.999999)));
    }

    // "Adds {0} to {1} Fire Thorns damage per 100 maximum Life".
    [Fact]
    public void Thorns_by_the_life_have_two_ends()
    {
        if (Off) return;
        (int Damage, int Hundreds) Back(double roll)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(1000), Stats = Stats(("base_maximum_life", 100_000)) },
                Stats(("thorns_minimum_fire_damage_per_100_life", 1), ("thorns_maximum_fire_damage_per_100_life", 3), ("block_chance_+%", -100_000), ("base_cannot_evade", 1)));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(roll);
            int hundreds = s.Sheet.MaximumLife / 100, before = s.MonsterLife(1);
            for (double end = t + 10; t < end && s.MonsterLife(1) == before;) t = Bench.Play(s, t, t + 1 / 30.0);
            return (before - s.MonsterLife(1), hundreds);
        }
        var (low, high) = (Back(0), Back(0.999999));
        Assert.True(low.Hundreds >= 1000);
        Assert.Equal((low.Hundreds, 3 * high.Hundreds), (low.Damage, high.Damage));
    }

    // "{0}% chance when you gain a Charge to gain an additional Charge", "... for Energy Shield Recharge to start when you Kill an Enemy".
    [Theory]
    [InlineData(0.24, true)]
    [InlineData(0.26, false)]
    public void Chances_on_a_charge_and_on_a_kill(double roll, bool comes)
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain, Stats(("chance_to_gain_1_more_charge_%", 25)));
        s.ChargeRandom = new ItemWorldPoe2.Always(roll);
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, t);
        Assert.Equal(comes ? 2 : 1, s.PlayerState("current_frenzy_charges", t));

        var killed = Bench.Scenes["killed"];
        (s, t) = Bench.Enter(killed with { Before = null, Stats = Stats(("base_maximum_energy_shield", 10_000)) }, Stats(("energy_shield_recharges_on_kill_%", 25)));
        s.ChargeRandom = new ItemWorldPoe2.Always(roll);
        s.SetPools(shield: 1000, lostAt: t);
        killed.Before!(s, t);
        Bench.Play(s, t, t + 2);
        Assert.Equal(comes, s.PlayerEnergyShield > 1000);
    }

    // The share the flask's own modifier says reaches its recovery; GearPresencePoe2Tests measures what a minion gets of a share.
    [Fact]
    public void A_flasks_minion_share_goes_with_its_recovery()
    {
        if (Off) return;
        var flask = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Life Flask");
        int Share(params SavedMod[] mods)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(flask, mods) with { InventoryId = 12 }]);
            s.Tick(0.5);
            s.SetPools(life: 100);
            s.Handle(Convert.FromHexString("008C0000000000"), 1);
            var going = ((IEnumerable)typeof(InstanceSessionPoe2).GetField("_recoveries", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!).Cast<object>().Single();
            return (int)(going.GetType().GetProperty("ToMinions")?.GetValue(going) ?? going.GetType().GetField("ToMinions")!.GetValue(going))!;
        }
        Assert.Equal((0, 40), (Share(), Share(ItemWorldPoe2.With(("local_flask_minion_heal_%", 40)))));
    }
}
