using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What every spell of the Sorceress' gems has in its table row: mana, cast time, base damage and critical chance, exact and
/// at the first and last gem level.</summary>
public class CasterBasicsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    const int Big = 100_000_000;

    static InstanceSessionPoe2 World(string effect, int level, double roll, double critical = 0.9999)
    {
        var s = Fight(effect, level, [Still(effect == "SparkPlayer" ? 208 : 212, 200, Big, level: 1)], CharacterClass.Sorceress, []);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
        s.CombatRandom = new ItemWorldPoe2.Always(critical);   // each hit draws its critical roll from this one
        s.CombatRules = true;
        // Sparks wander: they are shut in with their monster.
        if (effect == "SparkPlayer") WornStats.Set(s, "_walkable", (Func<int, int, bool>)((x, y) => Math.Abs(x - 204) < 10 && Math.Abs(y - 200) < 6));
        return s;
    }

    static List<double> Losses(string effect, int level, double roll, double critical = 0.9999, double seconds = 12, double hold = 9)
    {
        var s = World(effect, level, roll, critical);
        var seen = new List<double>();
        double had = 0;
        Use(s, 1, 1.01, 12, target: 0);
        bool held = true;
        for (double t = 1.01; t < 1 + seconds; t += 1 / 60.0)
        {
            if (held && t > 1 + hold) { held = false; s.Handle(Release, t); }
            Run(s, t, t + 0.001);
            if (Lost(s, 0, Big) is var now && now != had) { seen.Add(now - had); had = now; }
        }
        return seen;
    }

    public static IEnumerable<object[]> Spells => new[] { "ArcPlayer", "BallLightningPlayer", "CometPlayer", "EmberFusilladePlayer", "FireballPlayer", "FirestormPlayer", "FlameWallPlayer",
        "FrostBombPlayer", "FrostDartsPlayer", "FrostWallPlayer", "FrostboltPlayer", "IceNovaPlayer", "LightningConduitPlayer", "LightningWarpPlayer", "LivingBombPlayer", "OrbOfStormsPlayer", "SnapPlayer",
        "SparkPlayer", "EyeOfWinterPlayer" }.SelectMany(e => new object[][] { [e, 1], [e, 20] });

    [Theory]
    [MemberData(nameof(Spells))]
    public void A_use_costs_its_mana_and_takes_its_cast_time(string effect, int level)
    {
        if (!Ready) return;
        var gem = Gem(effect);
        var combat = gem.At(level)!.Combat!;
        var s = World(effect, level, 0.5);
        s.Arrange("mana", 0, "off");
        s.SetPools(mana: 400);
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 212, 200), 1);
        Assert.True(combat.Mana > 0);
        Assert.Equal(combat.Mana, before - s.PlayerMana);
        s = World(effect, level, 0.5);
        var starts = Use(s, 1, 9, 12, hold: 10, target: 0).Where(m => BinaryPrimitives.ReadUInt16BigEndian(m.Message) == InstanceSkillsPoe2.ActionStartedId)
            .Select(m => m.At).ToList();
        Assert.True(starts.Count > 1);
        double each = (starts[^1] - starts[0]) / (starts.Count - 1);
        // One with a cooldown waits for it, from the start or from its contact.
        if (combat.CooldownMs > 0) Assert.InRange(each, combat.CooldownMs / 1000.0, combat.CooldownMs / 1000.0 + gem.Effect.CastMs / 1000.0 + 0.05);
        else Assert.InRange(each, gem.Effect.CastMs / 1000.0 - 0.001, gem.Effect.CastMs / 1000.0 + 0.04);   // a frame of the test's
    }

    // The first set's damage of a hit, and how many hits of one use land at one moment: a Fireball strikes and explodes.
    public static IEnumerable<object[]> Hits =>
    [
        ["ArcPlayer", 1], ["CometPlayer", 1], ["FireballPlayer", 2], ["FirestormPlayer", 1], ["FrostDartsPlayer", 1], ["FrostboltPlayer", 1],
        ["IceNovaPlayer", 1], ["LightningConduitPlayer", 1], ["OrbOfStormsPlayer", 1], ["SparkPlayer", 1], ["BallLightningPlayer", 1],
    ];

    // Its least and its most, by the least and the most the dice give, without a critical hit.
    [Theory]
    [MemberData(nameof(Hits))]
    public void It_deals_the_damage_of_its_level(string effect, int hits)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var range = Gem(effect).At(level)!.Combat!.Sets![0].Damage.Single().Value;
            foreach (var (roll, expected) in new[] { (0.0001, range.Min), (0.9999, range.Max) })
            {
                var seen = Losses(effect, level, roll);
                output.WriteLine($"{effect} {level} {range} roll {roll}: {string.Join(" ", seen.Take(8))}");
                Assert.NotEmpty(seen);
                Assert.All(seen, x => Assert.Equal(expected * hits, x));
            }
        }
    }

    // A roll just under its chance makes every hit critical, for twice the damage; one just over it none.
    [Theory]
    [MemberData(nameof(Hits))]
    public void It_is_critical_at_exactly_its_chance(string effect, int hits)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var set = Gem(effect).At(level)!.Combat!.Sets![0];
            double chance = set.SpellCritical / 10000.0;
            Assert.True(chance > 0);
            List<double> under = Losses(effect, level, 0.9999, chance - 0.0001), over = Losses(effect, level, 0.9999, chance + 0.0001);
            output.WriteLine($"{effect} {level} critical {chance}: under {string.Join(" ", under.Take(6))}, over {string.Join(" ", over.Take(6))}");
            Assert.NotEmpty(under);
            Assert.NotEmpty(over);
            int most = set.Damage.Single().Value.Max * hits;
            Assert.All(under, x => Assert.Equal(2 * most, x));
            Assert.All(over, x => Assert.Equal(most, x));
        }
    }
}
