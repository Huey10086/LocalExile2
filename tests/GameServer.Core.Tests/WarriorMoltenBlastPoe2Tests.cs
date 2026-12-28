using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Molten Blast in a fight, by the amounts its text gives. The player stands at (200, 200).</summary>
public class WarriorMoltenBlastPoe2Tests
{
    const string Molten = "MoltenBlastPlayer";

    // With bodies: he runs up to 10 cells before the first and throws from there, so a shard, which flies 30 cells, meets the second at its edge.
    static Poe2Monster Struck => Still(225, 200) with { Variety = ItemWorldPoe2.ZombieBody };
    static Poe2Monster Behind => Still(246, 201) with { Variety = ItemWorldPoe2.ZombieBody };

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_explodes_and_its_shrapnel_flies_on_in_a_cone(int level)
    {
        if (!Ready) return;
        // The one it strikes, one beside it in the explosion, one behind it in the way of a shard (they fly 3.3 degrees to either side of the axis), one as far back towards the player's side.
        var s = Fight(Molten, level, 0, [Struck, Still(225, 210), Behind, Still(204, 215)]);
        s.CombatRandom = new ItemWorldPoe2.Always(0.999);
        var hits = Hits(s, 1, 3, 4, aim: (25, 0));
        double main = hits.First(h => h.Monster == 0).Life;
        Near(main, hits.First(h => h.Monster == 1).Life);
        var shard = Assert.Single(hits, h => h.Monster == 2);
        Near(main, shard.Life);         // the same share of the weapon's damage
        // As fast as the projectile, a quarter more or less (0x141cfdce4), from the impact on: 14 to 21 cells' way, for bodies meet before their middles.
        double speed = Speed(s);
        Assert.InRange(shard.At - hits.First(h => h.Monster == 0).At, 14 / (speed * 1.25) - 0.02, 21 / (speed * 0.75) + 0.02);
        Assert.DoesNotContain(hits, h => h.Monster == 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_ignite_breaks_half_its_damage_in_armour(int level)
    {
        if (!Ready) return;
        var s = Fight(Molten, level, 0, [Still(225, 200, rarity: MonsterRarity.Unique).With(armour: 50_000_000)], roll: 0);
        Hits(s, 1, 2, 1, aim: (25, 0));
        Assert.True(s.HasBuff(s.MonsterId(0), "ignited", 2));
        int armour = s.MonsterArmour(0, 2);
        double burnt = Hits(s, 2, 4, 1).Sum(h => h.Life);
        Assert.True(burnt > 0);
        Near(burnt / 2, armour - s.MonsterArmour(0, 4), 0.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_quality_is_a_chance_to_expose(int level)
    {
        if (!Ready) return;
        // 1.5 % a quality: 30 % at 20.
        bool Exposed(int quality, double roll)
        {
            var s = Fight(Molten, level, quality, [Still(225, 200)], roll: roll);
            double at = Hits(s, 1, 3, 1, aim: (25, 0))[0].At;
            return s.MonsterExposure(0, Poe2DamageType.Fire, at + 0.1) != 0;
        }
        Assert.False(Exposed(0, 0.01));
        Assert.True(Exposed(20, 0.29));
        Assert.False(Exposed(20, 0.31));
    }

    // The row's 1600 units a second over 150 % of the attack time in seconds (0x141f91e60), in cells.
    static double Speed(InstanceSessionPoe2 s) => InstanceSessionPoe2.AttackProjectileSpeed(Molten) / (s.LastPlayerAction!.Value.Seconds * 1.5);

    // "molten_blast_projectile_speed_as_%_of_attack_time": the faster the attack, the faster the projectile and its shards.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 100)]
    [InlineData(20, 100)]
    public void The_projectile_flies_as_fast_as_the_attack_is(int level, int faster)
    {
        if (!Ready) return;
        double plain = 0;
        double Flies(int speed)
        {
            var s = Fight(Molten, level, 0, [Still(245, 200)]);
            if (speed != 0) s.BonusPlayerStats["attack_speed_+%"] = speed;
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 45, 0), 1);
            double flies = Of<double>(Assert.Single(Flying(s)), "CellsPerSecond");
            Assert.Equal(Speed(s), flies, 3);
            if (speed == 0) plain = s.LastPlayerAction!.Value.Seconds;
            return flies;
        }
        double slow = Flies(0);
        Assert.Equal(1 + faster / 100.0, Flies(faster) / slow, 2);
    }

    // The explosion converts 60 % of the physical damage, a shard the main set's 60 and its own 40. A fire Exposure (-30 % resistance)
    // raises that part by 30 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_blast_is_three_fifths_fire_and_the_shards_all_of_it(int level)
    {
        if (!Ready) return;
        double[] Lost(bool exposed)
        {
            var s = Fight(Molten, level, 0, [Struck, Behind], rules: true);
            if (exposed) for (int i = 0; i < 2; i++) _ = s.ExposeMonster(i, 30, 0.9).ToList();
            var hits = Hits(s, 1, 3, 2, aim: (25, 0));
            return [hits.First(h => h.Monster == 0).Life, hits.First(h => h.Monster == 1).Life];
        }
        var (plain, exposed) = (Lost(false), Lost(true));
        Near(1.18, exposed[0] / plain[0]);
        Near(1.30, exposed[1] / plain[1]);
    }

    // projectile_maximum_range_override 60 for the projectile and 60 - 30 for a shard, in cells (0x141b1ba30).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_projectile_flies_sixty_cells_and_a_shard_thirty(int level)
    {
        if (!Ready) return;
        var s = Fight(Molten, level, 0, [Still(225, 200)]);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 25, 0), 1);
        Assert.Equal(60, Of<double>(Assert.Single(Flying(s)), "Length"), 3);
        List<object> shards = [];
        for (double t = 1; t < 4 && shards.Count == 0; t += 1 / 60.0)
        {
            s.Tick(t);
            shards = Flying(s).Where(p => Of<int>(p, "Set") == 1).ToList();
        }
        Assert.Equal(8, shards.Count);
        Assert.All(shards, p => Assert.Equal(30, Of<double>(p, "Length"), 3));
    }

    // "100% more Ignite duration": twice BaseIgniteDuration, which is five seconds (Poe2AilmentConstants).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_ignite_lasts_twice_as_long(int level)
    {
        if (!Ready) return;
        var s = Fight(Molten, level, 0, [Still(225, 200)], roll: 0);
        var lost = Hits(s, 1, 3, 1, aim: (25, 0));
        double at = lost.Last(h => h.Life > lost.Max(l => l.Life) / 20).At;     // each hit ignites anew; the rest is what burns
        Assert.True(s.HasBuff(s.MonsterId(0), "ignited", at + 9.8));
        Assert.False(s.HasBuff(s.MonsterId(0), "ignited", at + 10.2));
    }

    // The explosion reaches 16 units: as far beside the one it strikes, and no farther.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_blast_reaches_its_radius(int level)
    {
        if (!Ready) return;
        bool Reached(int y)
        {
            var s = Fight(Molten, level, 0, [Still(225, 200), Still(225, 200 + y)]);
            double at = Hits(Fight(Molten, level, 0, [Still(225, 200)]), 1, 3, 1, aim: (25, 0))[0].At;
            return Hits(s, 1, at + 0.03, 2, aim: (25, 0)).Any(h => h.Monster == 1);
        }
        int far = 8;
        while (far < 60 && Reached(far + 1)) far++;
        var world = Fight(Molten, level, 0, [Still(225, 200)]);
        double body = ((Poe2ClientReach.Body)WornStats.Call(world, "MonsterBody", 0)!).TargetingSize;
        Assert.InRange(far, InstanceSessionPoe2.AreaCells(16) + body - 2, InstanceSessionPoe2.AreaCells(16) + body + 2);
    }

    static List<object> Flying(InstanceSessionPoe2 s) => ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_skillProjectiles")!).Cast<object>().ToList();

    static T Of<T>(object of, string name) => (T)(of.GetType().GetField(name)?.GetValue(of) ?? of.GetType().GetProperty(name)!.GetValue(of))!;

    // The client rolls each shard's speed at its release, 50 in all: a quarter up or down, from the action's sequence, the copy's number and
    // the player. The projectile is copy 2, its shards 3 to 10; the second of two shares the numbering.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_shard_has_a_speed_of_its_own_as_the_client_rolls_it(int level)
    {
        if (!Ready) return;
        var s = Fight(Molten, level, 0, [Still(225, 200)]);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 25, 0), 1);
        ushort sequence = Of<ushort>(Of<object>(Assert.Single(Flying(s)), "Use"), "Sequence");
        List<object> shards = [];
        for (double t = 1; t < 4 && shards.Count == 0; t += 1 / 60.0)
        {
            s.Tick(t);
            shards = Flying(s).Where(p => Of<int>(p, "Set") == 1).ToList();
        }
        Assert.Equal(8, shards.Count);
        double[] speeds = [.. shards.Select(p => Of<double>(p, "CellsPerSecond"))];
        for (int k = 0; k < 8; k++)
            Assert.Equal(Speed(s) * (1 + new Poe2TinyMt(sequence, (uint)(3 + k), s.PlayerId, 0, 0, 0, 0, 0).Uniform(-0.25f, 0.25f)), speeds[k], 3);
        Assert.True(speeds.Max() - speeds.Min() > 5, string.Join(" ", speeds));
    }

    // "While Dual Wielding, fires twice as many Projectiles distributed between your weapons": one with each.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_of_two_maces_throws_its_own_projectile(int level)
    {
        if (!Ready) return;
        string weak = Base(5), strong = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && t.DropLevel is > 0 and <= 60 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique")
            && !t.Id.Contains("Test") && Item.CanSerialize(t.Components)).MaxBy(t => t.Weapon!.MaximumDamage)!.Id;
        List<(int Low, int High)> Thrown(params string[] wear)
        {
            var s = Fight(Molten, level, 0, [Still(225, 200)], wear: wear, added: 0);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 25, 0), 1);
            return [.. Flying(s).Select(p => (Of<int>(p, "Minimum"), Of<int>(p, "Maximum")))];
        }
        var (low, high) = (Thrown(weak, weak), Thrown(strong, strong));
        Assert.Equal((2, 2), (low.Count, high.Count));
        Assert.True(high[0].High > 1.5 * low[0].High, $"{low[0]} {high[0]}");
        Assert.Equal([low[0], low[0]], low);
        Assert.Equal([low[0], high[0]], Thrown(weak, strong));
        Assert.Equal([high[0], low[0]], Thrown(strong, weak));
    }

    [Fact]
    public void Two_maces_fling_twice_as_many()
    {
        if (!Ready) return;
        int Flung(params string[] wear)
        {
            var s = Fight(Molten, 1, 0, [Still(225, 200)], wear: wear);
            return (int)WornStats.Call(s, "AttackProjectileCount", Slot(), 1, (ushort)1, null)!;
        }
        Assert.Equal((1, 2), (Flung(Base(5)), Flung(Base(5), Base(5))));
    }
}
