using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Growing Storm and Advancing Storm (InstanceSessionPoe2.Spells.cs, SpellStormOf), each against the same storm without it.
public class StormSupportsPoe2Tests : SkillSurveyKitPoe2
{
    // A storm at the player's own place: which of the monsters so many cells away lose life, and when first.
    static double[] StormHits(string storm, string? support, (int X, int Y) aim, params int[] away)
    {
        var gem = GemNamed(storm);
        List<SavedGem> gems = [new(gem.Hash, 20, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [.. away.Select(x => Still(200 + x, 200, Many))], new Middle(0.5));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), aim.X, aim.Y), 0.5);
        s.Handle(Release, 0.52);
        var first = away.Select(_ => double.NaN).ToArray();
        double began = double.NaN;
        for (double t = 0.53; t < 16; t += Frame)
        {
            s.Tick(t);
            if (double.IsNaN(began) && (s.SpellStorms.Count > 0 || s.SpellGroundEffects > 0)) began = t;
            for (int i = 0; i < away.Length; i++) if (double.IsNaN(first[i]) && s.MonsterLife(i) < Many) first[i] = t - began;
        }
        Assert.False(double.IsNaN(began), $"no {storm}");
        return first;
    }

    // Tornado: a circle of 30 (27.6 cells) for 8 s. With 10 % more area each second its radius is 1.34 times as large at the end.
    [Fact]
    public void Growing_Storm_adds_ten_percent_area_a_second()
    {
        if (!HitSupports) return;
        Assert.Equal((0, 10, 35, 100, 100), (InstanceSessionPoe2.StormGrowth(10, 100, 0.09), InstanceSessionPoe2.StormGrowth(10, 100, 1), InstanceSessionPoe2.StormGrowth(10, 100, 3.55),
            InstanceSessionPoe2.StormGrowth(10, 100, 10), InstanceSessionPoe2.StormGrowth(10, 100, 12)));
        var plain = StormHits("Tornado", null, (1, 0), 20, 33, 36, 45);
        Assert.Equal([false, true, true, true], plain.Select(double.IsNaN));
        var with = StormHits("Tornado", "Growing Storm", (1, 0), 20, 33, 36, 45);
        Assert.Equal([false, false, false, true], with.Select(double.IsNaN));
        Assert.True(1 < with[1] && with[1] + 1 < with[2] && with[2] < 8, string.Join(", ", with));
        SupportProof.Of("Growing Storm", "skill_area_of_effect_+%_per_second_of_storm_current_lifetime_up_to_cap", "skill_area_of_effect_+%_from_storm_current_lifetime_cap");
    }

    // A storm of bolts takes it in the bolts' own area too.
    [Fact]
    public void Growing_Storm_reaches_further_with_a_storm_of_bolts()
    {
        if (!HitSupports) return;
        int[] away = [5, 34];   // 27.6 cells, 1.26 times that after its 6 s
        Assert.True(double.IsNaN(StormHits("Firestorm", null, (1, 0), away)[1]));
        Assert.True(StormHits("Firestorm", "Growing Storm", (1, 0), away)[1] > 1);
    }

    // Aimed 20 cells away it begins at the player and goes on past the aim, 25 cells a second.
    [Theory]
    [InlineData("Firestorm")]
    [InlineData("Thunderstorm")]
    public void Advancing_Storm_goes_from_the_player_towards_the_aim_and_on(string storm)
    {
        if (!HitSupports) return;
        List<(double After, int X)> Way(string? support)
        {
            var s = Armed(storm, support);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 0.5);
            s.Handle(Release, 0.52);
            List<(double, int)> way = [];
            double began = double.NaN;
            for (double t = 0.53; t < 4; t += Frame)
            {
                s.Tick(t);
                if (s.SpellStorms is not [var at, ..]) continue;
                if (double.IsNaN(began)) began = t;
                Assert.Equal(200, at.Y);
                way.Add((t - began, at.X - 200));
            }
            return way;
        }
        Assert.All(Way(null), w => Assert.Equal(20, w.X));
        var with = Way("Advancing Storm");
        Assert.Equal(0, with[0].X);
        Assert.All(with, w => Assert.InRange(w.X, Math.Max(0, w.After - 0.25) * 25 - 1.01, Math.Max(0, w.After - 0.25) * 25 + 1.01));
        Assert.True(with[^1].X > 40);
        if (storm == "Firestorm")
            SupportProof.Of("Advancing Storm", "storm_skills_spawn_at_initiator_location", "support_storm_base_movement_speed");
    }

    // Used at 0.5; the storm is paused for ten seconds so long after it began, with the ticks going on.
    static (InstanceSessionPoe2 Session, double Began, double Resumed) PausedStorm(string storm, string support, int aim, double after, (int X, int Y)[]? others = null)
    {
        var s = Armed(storm, support, others: others);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), aim, 0), 0.5);
        s.Handle(Release, 0.52);
        double t = 0.53, began = double.NaN;
        for (; !(t >= began + after); t += Frame)
        {
            Assert.True(t < 5, $"no {storm}");
            s.Tick(t);
            if (double.IsNaN(began) && s.SpellStorms.Count + s.SpellGroundEffects > 0) began = t;
        }
        HeldSkillsPoe2TestsLockout.Pause(s, true, t);
        double resumed = t + 10;
        for (t += Frame; t < resumed; t += Frame) s.Tick(t);
        HeldSkillsPoe2TestsLockout.Pause(s, false, resumed);
        return (s, began, resumed);
    }

    [Fact]
    public void A_storm_neither_moves_nor_grows_while_the_client_is_paused()
    {
        if (!HitSupports) return;
        var (moving, began, resumed) = PausedStorm("Firestorm", "Advancing Storm", 20, 1);
        for (double t = resumed; t < resumed + 1; t += Frame)
        {
            moving.Tick(t);
            double far = (t - 10 - began - InstanceSessionPoe2.StormSetsOffSeconds) * 25;
            Assert.InRange(Assert.Single(moving.SpellStorms).X - 200, far - 1.01, far + 1.01);
        }

        // The tornado reaches the monster 33 cells off after more than a second (Growing_Storm_adds_ten_percent_area_a_second).
        (var growing, _, resumed) = PausedStorm("Tornado", "Growing Storm", 1, 0.3, [(233, 200)]);
        for (double t = resumed; t < resumed + 0.5; t += Frame) growing.Tick(t);
        Assert.Equal(Many, growing.MonsterLife(1));
        for (double t = resumed + 0.5; t < resumed + 7; t += Frame) growing.Tick(t);
        Assert.True(growing.MonsterLife(1) < Many);
    }
}
