using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Huntress' whirlwinds at their first and last level: Whirling Slash and Whirlwind Lance.</summary>
public class SkillsEastWhirlwindsPoe2Tests
{
    const string Slash = "WhirlingSlashPlayer", Lance = "WhirlwindLancePlayer";

    static double Cells(int units) => units * 10 * 23 / 250.0;

    static void Place(InstanceSessionPoe2 s, int x, int y, double now)
    {
        var walk = s.GetType().GetField("Walk", Hidden)?.GetValue(s) ?? s.GetType().GetProperty("Walk", Hidden)!.GetValue(s)!;
        walk.GetType().GetMethods(Hidden).First(m => m.Name == "Place" && m.GetParameters().Length == 3).Invoke(walk, [x, y, now]);
    }

    const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    // The damage the first monster takes when the player leaves a whirlwind of so many stages.
    // Enemies with a body, at which his clip stops: past nothing he would run on, out of his whirlwind.
    static InstanceSessionPoe2 Slashing(int level, int seed, params Poe2Monster[] monsters) =>
        InFight(Slash, level, seed, [.. monsters.Select(m => m with { Variety = ItemWorldPoe2.ZombieBody })]);

    static double Collapse(int level, int stages, int seed, bool ignited = false)
    {
        var s = Slashing(level, seed, Still(204, 200));
        double at = 1;
        for (int k = 0; k < stages; k++, at += 1.5) Use(s, at, at + 1.5, x: 4);
        Assert.Equal(stages, Assert.Single(s.Whirlwinds).Stages);
        if (ignited)
        {
            s.GroundEffectsEnabled = true;
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "AddGround", new GroundSpecPoe2("IgnitedGround", 0, (200, 200), 5, 5, Hostile: true, Dot: []), at)!) { }
            s.Tick(at += 0.05);
        }
        int before = (int)s.MonsterLife(0);
        s.Tick(at);
        Assert.Equal(before, (int)s.MonsterLife(0));   // while its creator stays it deals nothing
        Place(s, 260, 200, at + 0.01);
        s.Tick(at + 0.02);
        Assert.Empty(s.Whirlwinds);
        return before - (int)s.MonsterLife(0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Whirling_Slash_leaves_a_whirlwind_that_blinds_slows_and_grows_to_three_stages(int level)
    {
        if (!Ready) return;
        var s = Slashing(level, 1, Still(204, 200), Still(240, 200));
        double speed = s.MonsterMoveSpeed(0, 1);
        Use(s, 1, 2.5, x: 4);
        var first = Assert.Single(s.Whirlwinds);
        Assert.Equal((1, Cells(18)), (first.Stages, first.Radius));
        Assert.True(s.MonsterBlinded(0, 2.5));
        Assert.False(s.MonsterBlinded(1, 2.5));
        Assert.Equal(speed * 0.7, s.MonsterMoveSpeed(0, 2.49), 3);
        Assert.Equal(1, s.MonsterMoveSpeed(1, 2.49), 3);
        for (int k = 1; k < 5; k++) Use(s, 1 + 1.5 * k, 2.5 + 1.5 * k, x: 4);
        var grown = Assert.Single(s.Whirlwinds);
        Assert.Equal((3, Cells(18 + 2 * 3)), (grown.Stages, grown.Radius));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Leaving_the_whirlwind_deals_its_sets_damage_and_150_percent_more_for_each_additional_stage(int level)
    {
        if (!Ready) return;
        double one = Mean(k => Collapse(level, 1, k)), three = Mean(k => Collapse(level, 3, k));
        Assert.InRange(three / one, 4 * 0.93, 4 * 1.07);
        double slash = Mean(k => Use(Slashing(level, k, Still(204, 200)), 1, 2.5, x: 4, monsters: 1).First().Life);
        double expected = Share(Slash, level, 1) / Share(Slash, level, 0);
        Assert.InRange(one / slash, expected * 0.93, expected * 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_whirlwind_over_ignited_ground_gains_half_its_damage_as_fire(int level)
    {
        if (!Ready) return;
        double ratio = Mean(k => Collapse(level, 1, k, ignited: true)) / Mean(k => Collapse(level, 1, k));
        Assert.InRange(ratio, 1.42, 1.58);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Whirlwind_Lance_leaves_one_where_it_lands_that_collapses_when_the_player_enters(int level)
    {
        if (!Ready) return;
        double Enter(int seed, bool charged)
        {
            var s = InFight(Lance, level, seed, Still(240, 200));
            if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            Use(s, 1, 4, target: 0);
            Assert.Equal(charged ? 4 : 1, Assert.Single(s.Whirlwinds).Stages);   // "one more than its normal maximum number of stages"
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 4));
            int before = (int)s.MonsterLife(0);
            Place(s, 238, 200, 4.01);
            s.Tick(4.02);
            Assert.Empty(s.Whirlwinds);
            return before - (int)s.MonsterLife(0);
        }
        double plain = Mean(k => Enter(k, false));
        Assert.True(plain > 0);
        Assert.InRange(Mean(k => Enter(k, true)) / plain, 5.5 * 0.93, 5.5 * 1.07);   // three additional stages of 150 % each

        var late = InFight(Lance, level, 1, Still(240, 200));
        Use(late, 1, 15, target: 0);
        Assert.Single(late.Whirlwinds);
        for (double t = 15; t < 18; t += 0.05) late.Tick(t);
        Assert.Empty(late.Whirlwinds);                                               // 15 seconds
    }
}
