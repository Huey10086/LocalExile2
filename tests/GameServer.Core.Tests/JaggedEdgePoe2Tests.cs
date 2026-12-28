using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Jagged Edge (InstanceSessionPoe2.JaggedEdge.cs).</summary>
public class JaggedEdgePoe2Tests : SpiritKitPoe2
{
    [Theory]
    [Trait("Confirms", "JaggedEdgePlayer")]
    [InlineData(1, 2, 1, 2)]
    [InlineData(20, 21, 3, 4)]
    public void Each_impale_taken_off_is_a_shard_that_adds_to_melee_hits(int level, int most, int minimum, int maximum)
    {
        if (!Ready) return;
        foreach (bool on in new[] { true, false })
        {
            var s = Fight("RollingSlamPlayer", 1, on ? "JaggedEdgePlayer" : null, level);
            WornStats.Call(s, "ImpaleMonster", 0, 1000.0, 1, 0u, 1.0);
            Assert.Single(s.MonsterImpales(0, 1));
            for (double at = 2; at < 14 && s.MonsterImpales(0, at).Count > 0; at += 2.5) Use(s, Slot(0), at);
            Assert.Empty(s.MonsterImpales(0, 14));

            // The hit's range with and without: the same skill, nothing else changed.
            var t = Fight("RollingSlamPlayer", 1, on ? "JaggedEdgePlayer" : null, level);
            var plain = Range(t);
            for (int n = 1; n <= most + 2; n++)
            {
                WornStats.Call(t, "AfterExtraction", 0, 0u, DamagePoe2.Of(GameServer.Core.World.DamageType.Physical, 10), false, 2.0);
                int shards = on ? Math.Min(n, most) : 0;
                Assert.Equal(shards, t.Shards(2));
                var (low, high) = Range(t);
                Assert.Equal(shards * minimum, low - plain.Low, 1.01);
                Assert.Equal(shards * maximum, high - plain.High, 1.01);
            }
            t.Tick(9.9);
            Assert.Equal(on ? most : 0, t.Shards(9.9));
            t.Tick(10.1);
            Assert.Equal(0, t.Shards(10.1));
            Assert.Equal(plain, Range(t));
        }

        static (double Low, double High) Range(InstanceSessionPoe2 s)
        {
            object use = WornStats.Call(s, "HeraldUse", "RollingSlamPlayer", 2.0)!;
            object typed = ((Delegate)use.GetType().GetProperty("Typed")!.GetValue(use)!).DynamicInvoke(0, 0)!;
            var (low, high) = ((DamagePoe2)typed.GetType().GetProperty("Minimum")!.GetValue(typed)!, (DamagePoe2)typed.GetType().GetProperty("Maximum")!.GetValue(typed)!);
            return (low.Physical, high.Physical);
        }
    }

    [Fact]
    [Trait("Confirms", "JaggedEdgePlayer")]
    public void The_shards_come_from_the_hit_that_takes_the_impale()
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, "JaggedEdgePlayer", 20);
        WornStats.Call(s, "ImpaleMonster", 0, 1000.0, 2, 0u, 1.0);
        int had = s.MonsterImpales(0, 1).Count;
        Assert.Equal(2, had);
        double at = 2;
        Use(s, Slot(0), at, 2.4);
        int taken = had - s.MonsterImpales(0, 4.4).Count;
        Assert.InRange(taken, 1, 2);
        Assert.Equal(taken, s.Shards(4.4));
    }
}
