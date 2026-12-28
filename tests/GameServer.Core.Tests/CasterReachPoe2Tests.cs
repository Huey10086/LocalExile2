using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>How far, how often and how many: the limits of the Sorceress' spells that a comparison of two gem levels does not see.</summary>
public class CasterReachPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    const double Cells = 0.92;            // cells per unit of a radius stat
    const int Big = 100_000_000;

    static InstanceSessionPoe2 Cast(string effect, int level, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Sorceress, []);
        s.CombatRules = true;
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        return s;
    }

    static Poe2Monster Dummy(int x, int y = 200) => Still(x, y, Big, level: 1);

    // orb_of_storms_minimum_placement_range_% 25 and _maximum_ 75 of the secondary radius 36: 9 to 27 cells from the player.
    [Theory]
    [InlineData(3, 209)]
    [InlineData(20, 220)]
    [InlineData(27, 227)]
    [InlineData(60, 227)]
    public void Orb_of_storms_is_placed_within_its_range(int aim, int at)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = Cast("OrbOfStormsPlayer", level, Dummy(300));
            Use(s, 1, 3, aim);
            Assert.Equal([(at, 200)], s.SpellOrbs);
        }
    }

    // "Limit 1 Orb of Storms": the older one ends.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_second_orb_of_storms_ends_the_first(int level)
    {
        if (!Ready) return;
        var s = Cast("OrbOfStormsPlayer", level, Dummy(300));
        Use(s, 1, 3, 20);
        Assert.Equal([(220, 200)], s.SpellOrbs);
        Use(s, 3, 5, 0, 20);
        Assert.Equal([(200, 220)], s.SpellOrbs);
    }

    // active_skill_base_area_of_effect_radius 56, which the client compares with cells as it is.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Orb_of_storms_strikes_within_its_radius(int level)
    {
        if (!Ready) return;
        double LossAt(int x)
        {
            var s = Cast("OrbOfStormsPlayer", level, Dummy(x));
            Use(s, 1, 4, 20);
            return Lost(s, 0, Big);
        }
        Assert.True(LossAt(220 + 55) > 0);
        Assert.Equal(0, LossAt(220 + 64));
    }

    // orb_of_storms_maximum_number_of_hits 6: with its bolts twice as often it would have seven in its 12 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Orb_of_storms_ends_after_its_sixth_bolt(int level)
    {
        if (!Ready) return;
        var s = Cast("OrbOfStormsPlayer", level, Dummy(230));
        s.BonusPlayerStats["base_cast_speed_+%"] = 100;
        Use(s, 1, 1.1, 20);                                  // one use: the button is let go after 0.05
        var at = new List<double>();
        double had = 0;
        for (double t = 1.1; t < 16; t += 1 / 60.0)
        {
            Run(s, t, t + 0.001);
            if (Lost(s, 0, Big) is var now && now != had) { at.Add(t); had = now; }
        }
        output.WriteLine(string.Join(" ", at.Select(t => t.ToString("0.00"))));
        Assert.All(at.Zip(at.Skip(1)), p => Assert.InRange(p.Second - p.First, 1.95, 2.05));
        Assert.Equal(6, at.Count);
    }

    // active_skill_base_area_of_effect_radius 100 ahead of the player.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_conduit_reaches_its_radius(int level)
    {
        if (!Ready) return;
        int radius = (int)(100 * Cells);
        double LossAt(int x)
        {
            var s = Cast("LightningConduitPlayer", level, Dummy(x));
            Use(s, 1, 4, 30);
            return Lost(s, 0, Big);
        }
        Assert.True(LossAt(200 + radius - 1) > 0);
        Assert.Equal(0, LossAt(200 + radius + 8));
    }

    // One target beside the Eye's way.
    // A shard's hit is its level's damage, five times that for the first on a target, and twice as much when critical.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eye_of_winters_shards_have_their_damage_and_critical_chance(int level)
    {
        if (!Ready) return;
        var set = Gem("EyeOfWinterPlayer").At(level)!.Combat!.Sets![0];
        double chance = set.SpellCritical / 10000.0;
        List<double> Hits(double roll, double critical)
        {
            var s = Cast("EyeOfWinterPlayer", level, Dummy(245, 212));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            s.CombatRandom = new ItemWorldPoe2.Always(critical);
            var seen = new List<double>();
            double had = 0;
            Use(s, 1, 1.1, 40);
            for (double t = 1.1; t < 9; t += 1 / 240.0)
            {
                Run(s, t, t + 0.0001);
                if (Lost(s, 0, Big) is var now && now != had) { seen.Add(now - had); had = now; }
            }
            Assert.True(seen.Count > 1);
            return seen;
        }
        var (min, max) = set.Damage["cold"];
        void Are(int amount, List<double> seen)
        {
            output.WriteLine($"{amount}: {string.Join(" ", seen)}");
            Assert.Equal(5 * amount, seen[0]);
            Assert.All(seen.Skip(1), x => Assert.Equal(amount, x));
        }
        Are(min, Hits(0.0001, 0.9999));
        Are(max, Hits(0.9999, 0.9999));
        Are(2 * max, Hits(0.9999, chance - 0.0001));
        Are(max, Hits(0.9999, chance + 0.0001));
    }

    // "Fires 20 Shard Projectiles per second": between two rows of monsters each shard meets one, but for the two of 24 that fly along them.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eye_of_winter_throws_twenty_shards_a_second(int level)
    {
        if (!Ready) return;
        var s = Cast("EyeOfWinterPlayer", level, [.. Enumerable.Range(0, 80).Select(k => Dummy(180 + 4 * (k / 2), k % 2 == 0 ? 209 : 191))]);
        Use(s, 1, 1.1, 40);
        var at = new List<double>();
        var had = new double[80];
        for (double t = 1.1; t < 9; t += 1 / 60.0)
        {
            Run(s, t, t + 0.001);
            for (int i = 0; i < 80; i++)
                if (Lost(s, i, Big) is var now && now != had[i]) { at.Add(t); had[i] = now; }
        }
        Assert.NotEmpty(at);
        double from = at[0];
        output.WriteLine($"{at.Count} hits from {from:0.00} to {at[^1]:0.00}");
        Assert.True(at[^1] - from > 1.3);
        Assert.InRange(at.Count(t => t < from + 1.2) / 1.2, 17, 21);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Elemental_weakness_costs_its_mana_and_takes_its_cast_time(int level)
    {
        if (!Ready) return;
        var gem = Gem("ElementalWeaknessPlayer");
        var combat = gem.At(level)!.Combat!;
        var s = Cast("ElementalWeaknessPlayer", level, Dummy(212));
        s.Arrange("mana", 0, "off");
        s.SetPools(mana: 400);
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
        Assert.True(combat.Mana > 0);
        Assert.Equal(combat.Mana, before - s.PlayerMana);
        Run(s, 1.02, 1.05);
        Assert.Equal(gem.Effect.CastMs / 1000.0, s.LastPlayerAction!.Value.Seconds, 3);
    }
}
