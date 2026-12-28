using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Detonating Arrow at its first and last level: a channel that gains stages (InstanceSessionPoe2.PerfectTiming.cs).</summary>
public class SkillsEastDetonatingArrowPoe2Tests
{
    const string Arrow = "DetonatingArrowPlayer";
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static bool HasStages => Has(PresetWorldPoe2.Clips.HasStages, "player-clips.json has no stages: run scripts/re/poe2/player_clips.py");

    /// <summary>Holds it at the first monster from second 1 for so long; what the monsters lost.</summary>
    static double[] Hold(int level, int seed, double seconds, params (int X, int Y)[] at)
    {
        var s = InFight(Arrow, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), at[0].X, at[0].Y), 1);
        var full = at.Select((_, i) => (int)s.MonsterLife(i)).ToArray();
        bool held = true;
        for (double t = 1.01; t < 1 + seconds + 2; t += 0.01)
        {
            if (held && t >= 1 + seconds)
            {
                Assert.Equal(full, at.Select((_, i) => (int)s.MonsterLife(i)));   // nothing flies before it is let go
                s.Handle(LetGo, t);
                held = false;
            }
            s.Tick(t);
        }
        return [.. at.Select((_, i) => (double)(full[i] - (int)s.MonsterLife(i)))];
    }

    // When its stages come, from the use on: the clip's events over the attack's time.
    static double[] Stages(int level)
    {
        var s = InFight(Arrow, level, 1, Still(208, 200));
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 208, 200), 1);
        return [.. s.ChannelStages.Select(t => t - 1)];
    }

    static double Least(int level)
    {
        var s = InFight(Arrow, level, 1, Still(208, 200));
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 208, 200), 1);
        return s.ChannelLeast!.Value - 1;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_stage_adds_its_fire_damage_up_to_the_last(int level)
    {
        if (!HasStages) return;
        var stages = Stages(level);
        Assert.Equal(Data(Arrow, level, 0, "detonating_arrow_max_number_of_stages"), stages.Length);
        int per = Data(Arrow, level, 0, "detonating_arrow_all_damage_%_to_gain_as_fire_per_stage");
        double Arrows(double seconds) => Mean(seed => Hold(level, seed, seconds, (208, 200))[0]);
        // Let go sooner than it can end, it gains the stages up to then.
        double least = Least(level), soonest = Arrows(0.05);
        int had = stages.Count(at => at <= least);
        Assert.InRange(had, 0, stages.Length - 2);
        double More(int k) => (1 + k * per / 100.0) / (1 + had * per / 100.0);
        for (int k = had + 1; k < stages.Length; k++)
        {
            Assert.InRange(Arrows(stages[k - 1] + 0.02) / soonest, More(k) * 0.95, More(k) * 1.05);
            Assert.InRange(Arrows(stages[k] - 0.03) / soonest, More(k) * 0.95, More(k) * 1.05);
        }
        // Held on, it stays at the most; there the explosion follows.
        Assert.Equal(0, Gem(Arrow).At(level)!.Combat!.Sets!.First(x => x.Set == 1).Multiplier);   // no share of its own: the arrow's
        double full = More(stages.Length) * 2;
        Assert.InRange(Arrows(stages[^1] + 0.02) / soonest, full * 0.95, full * 1.05);
        Assert.InRange(Arrows(stages[^1] + 2) / soonest, full * 0.95, full * 1.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_explodes_with_all_its_stages_alone(int level)
    {
        if (!HasStages) return;
        var stages = Stages(level);
        int radius = (int)InstanceSessionPoe2.AreaCells(Data(Arrow, level, 1, "active_skill_base_secondary_area_of_effect_radius"));
        (int, int)[] at = [(208, 200), (208, 200 + radius - 1), (208, 200 + radius + 5)];
        var early = Hold(level, 1, stages[^1] - 0.03, at);
        Assert.True(early[0] > 0);
        Assert.Equal((0.0, 0.0), (early[1], early[2]));
        var all = Hold(level, 1, stages[^1] + 0.02, at);
        Assert.True(all[1] > 0);
        Assert.Equal(0, all[2]);
    }
}
