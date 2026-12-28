using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Hollow Focus' bells (InstanceSessionPoe2.StandingObjects.cs) and the crushing blow of a gem's stat set.</summary>
public class HollowFocusPoe2Tests : SpiritKitPoe2
{
    static InstanceSessionPoe2 Bells(int level, bool on = true, int monster = 205) =>
        Fight("RollingSlamPlayer", 1, on ? "HollowFocusPlayer" : null, level, null, null, Still(monster, 100_000_000));

    // The first bell, put beside the monster: where one appears is rolled.
    static object FirstBell(InstanceSessionPoe2 s)
    {
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object bell = ((System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_standing", hidden)!.GetValue(s)!)[0]!;
        bell.GetType().GetField("<Cell>k__BackingField", hidden)!.SetValue(bell, (205, 200));
        return bell;
    }

    [Theory]
    [Trait("Confirms", "HollowFocusPlayer")]
    [InlineData(1, 3.0)]
    [InlineData(20, 2.05)]
    public void Bells_appear_near_the_player_at_the_gems_interval_and_three_at_most(int level, double every)
    {
        if (!Ready) return;
        var s = Bells(level, monster: 300);
        var seen = new List<double>();
        for (double t = 1; t < 30; t += 1 / 30.0)
        {
            s.Tick(t);
            foreach (var o in s.StandingObjects)
            {
                if (!seen.Contains(o.Until)) seen.Add(o.Until);
                Assert.True(o.Bell && Math.Sqrt(Math.Pow(o.Cell.X - 200, 2) + Math.Pow(o.Cell.Y - 200, 2)) <= InstanceSessionPoe2.AreaCells(30) + 1, $"{o.Cell}");
                Assert.InRange(o.Until - t, 0, 21.0001);
            }
            Assert.InRange(s.StandingObjects.Count, 0, 3);
        }
        Assert.Equal(3, s.StandingObjects.Count);
        Assert.InRange(seen.Count, (int)(28 / every), (int)(30 / every));
        var gaps = seen.Zip(seen.Skip(1), (a, b) => b - a).ToList();
        Assert.All(gaps, g => Assert.InRange(g, every - 0.001, every + 0.04));
        Assert.Empty(Bells(level, on: false).StandingObjects);
    }

    [Fact]
    [Trait("Confirms", "HollowFocusPlayer")]
    public void The_players_hits_destroy_a_bell_and_going_far_away_recalls_it()
    {
        if (!Ready) return;
        var s = Bells(20);
        bool destroyed = false;
        for (double at = 8; at < 60 && !destroyed; at += 2.5)
        {
            s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 205, 200), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
            for (double t = at + 0.1; t < at + 2.4; t += 1 / 30.0)
            {
                int before = s.StandingObjects.Count;
                s.Tick(t);
                destroyed |= s.StandingObjects.Count < before;
            }
        }
        Assert.True(destroyed, "no bell was destroyed");

        var far = Bells(20, monster: 300);
        Run(far, 1, 4);
        Assert.Single(far.StandingObjects);
        far.Walk.Place(200 + (int)InstanceSessionPoe2.AreaCells(90) + (int)InstanceSessionPoe2.AreaCells(30) + 5, 200, 4);
        far.Tick(4.03);
        Assert.Empty(far.StandingObjects);
    }

    // What the first bell's shockwave takes from a monster beside it.
    static int Shockwave(int level, double at = 4)
    {
        var s = Bells(level);
        Run(s, 1, at);
        while (s.StandingObjects.Count == 0) s.Tick(at += 1 / 30.0);
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.99);
        var bell = FirstBell(s);
        int before = s.MonsterLife(0);
        WornStats.Call(s, "StrikeStanding", bell, 0, 0, at);
        Assert.DoesNotContain(s.StandingObjects, o => o.Until == (double)bell.GetType().GetProperty("Until")!.GetValue(bell)!);
        return before - s.MonsterLife(0);
    }

    [Fact]
    [Trait("Confirms", "HollowFocusPlayer")]
    public void The_shockwave_deals_90_percent_of_an_attack_at_level_1_and_237_at_20()
    {
        if (!Ready) return;
        int first = Shockwave(1), last = Shockwave(20);
        Assert.True(first > 0, "the shockwave dealt nothing");
        Assert.InRange((double)last / first, 2.37 / 0.9 * 0.98, 2.37 / 0.9 * 1.02);
    }

    [Theory]
    [Trait("Confirms", "HollowFocusPlayer")]
    [InlineData(0.39, false)]
    [InlineData(0.41, true)]
    public void The_shockwave_heavy_stuns_only_what_is_primed_and_builds_none_up(double share, bool stuns)
    {
        if (!Ready) return;
        var s = Bells(20);
        Run(s, 1, 4);
        // The monster is a Normal one: primed from 40 %.
        double threshold = (double)WornStats.Call(s, "MonsterStunThreshold", 0)!;
        object poise = WornStats.Call(s, "PoiseOf", 0)!;
        poise.GetType().GetField("Buildup")!.SetValue(poise, threshold * share);
        poise.GetType().GetField("LastHit")!.SetValue(poise, 4.0);
        WornStats.Call(s, "StrikeStanding", FirstBell(s), 0, 0, 4.0);
        Assert.Equal(stuns, s.MonsterHeavyStunned(0, 4.01));
        Assert.Equal(stuns ? 0 : share, s.MonsterStunShare(0), 3);
    }
}
