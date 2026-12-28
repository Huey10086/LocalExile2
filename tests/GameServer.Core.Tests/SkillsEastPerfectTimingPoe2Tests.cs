using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The channelled attacks let go with Perfect Timing (InstanceSessionPoe2.PerfectTiming.cs): Snipe and Gathering Storm.</summary>
public class SkillsEastPerfectTimingPoe2Tests
{
    const string Snipe = "SnipePlayer", Storm = "GatheringStormPlayer", Bell = "TempestBellPlayer";
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static bool HasMarks => Has(Window(Snipe) is not null, "player-clips.json has no timing windows: run scripts/re/poe2/player_clips.py");

    static (double From, double To)? Window(string effect)
    {
        var s = InFight(effect, 1, 1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1);
        return s.PerfectWindow;
    }

    internal enum When { Early, Leeway, Late, TooLate }

    /// <summary>Holds the skill from second 1, lets go at the moment asked for, and gives the losses of life.</summary>
    internal static (List<Loss> Lost, double Released) Hold(InstanceSessionPoe2 s, When when, int monsters, int? target = 0, int x = 10, uint? skill = null, Action<double>? each = null, double at = 1)
    {
        uint id = skill ?? Skill;
        if (target is int m) { var c = s.MonsterCell(m, at); s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(m), c.X, c.Y), at); }
        else s.Handle(PresetWorldPoe2.UseAt(id, x, 0), at);
        var (from, to) = s.PerfectWindow!.Value;
        double release = when switch { When.Early => from - 0.03, When.Leeway => from + 0.01, When.Late => to - 0.02, _ => to + 0.03 };
        var lives = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
        var lost = new List<Loss>();
        bool held = true;
        for (double t = at + 0.01; t < release + 2; t += 0.01)
        {
            if (held && t >= release) { s.Handle(LetGo, t); held = false; }
            s.Tick(t);
            each?.Invoke(t);
            for (int i = 0; i < monsters; i++)
                if ((int)s.MonsterLife(i) is var left && left != lives[i]) { lost.Add(new(t, i, lives[i] - left)); lives[i] = left; }
        }
        return (lost, release);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Snipe_fires_when_let_go_and_only_then(int level)
    {
        if (!HasMarks) return;
        foreach (var when in Enum.GetValues<When>())
        {
            var (lost, released) = Hold(InFight(Snipe, level, 1, Still(208, 200)), when, 1);
            Assert.NotEmpty(lost);
            Assert.All(lost, l => Assert.True(l.At >= released));
        }
        // Not before the least time it channels.
        var s = InFight(Snipe, level, 1, Still(208, 200));
        var quick = Use(s, 1, 3, target: 0, monsters: 1);
        Assert.Single(quick);
        Assert.True(quick[0].At >= 1 + Data(Snipe, level, 0, "base_minimum_channel_time_ms") / 1000.0);
    }

    // In the real client no arrow flies then: a cyclone goes through all enemies at 69 cells a second, and small ones leave it where it ends.
    [Fact]
    public void Perfect_Squall_sends_a_cyclone_with_Perfect_Timing()
    {
        const string squall = "PerfectSquallPlayer";
        if (!Ready || !Has(Window(squall) is not null, "player-clips.json has no timing window of Perfect Squall")) return;
        var s = InFight(squall, 1, 1, Still(240, 200), Still(270, 200));
        var (lost, released) = Hold(s, When.Leeway, 2, target: null);
        double first = lost.First(l => l.Monster == 0).At, second = lost.First(l => l.Monster == 1).At;
        Assert.InRange(first, released + 0.15, released + 0.45);
        Assert.InRange(second - first, 0.39, 0.48);
        Assert.Single(s.Twisters);
        for (double t = released + 2; t < released + 3.4; t += 0.01) s.Tick(t);
        Assert.Equal(Data(squall, 1, 2, "base_number_of_projectiles"), s.Twisters.Count);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Snipes_arrow_explodes_with_Perfect_Timing_alone(int level)
    {
        if (!HasMarks) return;
        int near = 200 + (int)InstanceSessionPoe2.AreaCells(Data(Snipe, level, 1, "active_skill_base_area_of_effect_radius")) - 2;
        double Of(When when, int monster) => Mean(seed => Hold(InFight(Snipe, level, seed, Still(208, 200), Still(208, near)), when, 2).Lost.Where(l => l.Monster == monster).Sum(l => (double)l.Life));
        double arrow = Of(When.Early, 0);
        Assert.Equal(0, Of(When.Early, 1));
        Assert.Equal(0, Of(When.TooLate, 1));
        double blast = Share(Snipe, level, 1) / Share(Snipe, level, 0);
        foreach (var when in new[] { When.Leeway, When.Late })
        {
            Assert.InRange(Of(when, 1) / arrow, blast * 0.93, blast * 1.07);
            Assert.InRange(Of(when, 0) / arrow, (1 + blast) * 0.93, (1 + blast) * 1.07);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Snipe_consumes_Freeze_with_Perfect_Timing_for_the_larger_explosion(int level)
    {
        if (!HasMarks) return;
        (double Beside, bool Frozen) Of(When when, int seed)
        {
            var s = InFight(Snipe, level, seed, Still(208, 200), Still(208, 201));
            Freeze(s, 0, 20);
            var lost = Hold(s, when, 2).Lost;
            return (lost.Where(l => l.Monster == 1).Sum(l => (double)l.Life), s.IsMonsterFrozen(0, 6));
        }
        Assert.Equal((0, true), Of(When.Early, 1));
        Assert.False(Of(When.Leeway, 1).Frozen);
        double plain = Mean(seed => Hold(InFight(Snipe, level, seed, Still(208, 200), Still(208, 201)), When.Leeway, 2).Lost.Where(l => l.Monster == 1).Sum(l => (double)l.Life));
        double ratio = Share(Snipe, level, 2) / Share(Snipe, level, 1);
        Assert.InRange(Mean(seed => Of(When.Leeway, seed).Beside) / plain, ratio * 0.93, ratio * 1.07);
    }

    // The damage of each stat set: the arrow let go early, the explosion, and the one that takes a Freeze, both on the one beside.
    static double Sniped(int level, int set, int seed, Action<InstanceSessionPoe2>? before = null)
    {
        var s = Weighed(InFight(Snipe, level, seed, Still(208, 200), Still(208, 201)));
        if (set == 2) Freeze(s, 0, 20);
        before?.Invoke(s);
        int struck = set == 0 ? 0 : 1;
        return Hold(s, set == 0 ? When.Early : When.Leeway, 2).Lost.Where(l => l.Monster == struck).Sum(l => (double)l.Life);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Snipes_arrow_and_explosions_deal_their_share_of_the_weapons_damage(int set)
    {
        if (!HasMarks) return;
        foreach (int level in new[] { 1, 20 })
            Assert.InRange(Mean(k => Sniped(level, set, k)) / (WeaponDamage(Snipe) * Share(Snipe, level, set)), 0.93, 1.07);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_explosion_that_takes_a_Freeze_is_all_cold_and_the_other_is_not(int level)
    {
        if (!HasMarks) return;
        double Colder(int set) => Mean(k => Sniped(level, set, k, s => Lower(s, 1, Poe2DamageType.Cold))) / Mean(k => Sniped(level, set, k));
        Assert.InRange(Colder(1), 0.99, 1.01);
        Assert.InRange(Colder(2), 1.49, 1.51);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Snipes_explosions_reach_as_far_as_their_radius(int level)
    {
        if (!HasMarks) return;
        foreach (int set in new[] { 1, 2 })
        {
            int radius = (int)InstanceSessionPoe2.AreaCells(Data(Snipe, level, set, "active_skill_base_area_of_effect_radius"));
            var s = InFight(Snipe, level, 1, Still(208, 200), Still(208, 200 + radius - 1), Still(208, 200 + radius + 5));
            if (set == 2) Freeze(s, 0, 20);
            var struck = Hold(s, When.Leeway, 3).Lost.Select(l => l.Monster).Distinct().Order();
            Assert.Equal([0, 1], struck);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Snipe_never_freezes(int level)
    {
        if (!HasMarks) return;
        // All its damage made cold and a threshold that any cold passes: what another arrow then freezes.
        bool Freezes(string id, When? when)
        {
            var s = InFight(id, level, 1, Still(208, 200));
            s.StunBar = false;
            s.BonusPlayerStats["non_skill_base_physical_damage_%_to_convert_to_cold"] = 100;
            AilmentThreshold(s, 1);
            bool frozen = false;
            if (when is { } w) Hold(s, w, 1, each: t => frozen |= s.IsMonsterFrozen(0, t));
            else Use(s, 1, 3, target: 0, each: t => frozen |= s.IsMonsterFrozen(0, t));
            return frozen;
        }
        Assert.True(Freezes("PoisonBurstArrowPlayer", null));
        Assert.False(Freezes(Snipe, When.Early));
        Assert.False(Freezes(Snipe, When.Leeway));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_dashes_when_let_go_and_farther_with_Perfect_Timing(int level)
    {
        if (!HasMarks) return;
        foreach (var when in Enum.GetValues<When>())
        {
            var s = InFight(Storm, level, 1);
            var way = new List<(double At, int X)>();
            var (_, released) = Hold(s, when, 0, target: null, x: 110, each: t => way.Add((t, s.Walk.Cell(t).X)));
            // While he charges the clip takes him back (ClipMovesPoe2Tests: 19.6 cells), never ahead; the dash starts from there.
            var held = way.Where(w => w.At < released).ToList();
            Assert.All(held, w => Assert.InRange(w.X, PresetWorldPoe2.Clips.HasMoveEnds ? 180 : 200, 200));
            Assert.All(held.Zip(held.Skip(1)), w => Assert.True(w.Second.X <= w.First.X, $"{when}: ahead at {w.Second.At}, let go at {released}"));
            int stood = held[^1].X;
            int far = Data(Storm, level, when is When.Leeway or When.Late ? 1 : 0, "base_melee_dash_range");
            double on = PresetWorldPoe2.Clips.HasMoveEnds ? far + 66.752 / InstanceSessionPoe2.UnitsPerCell : far;   // what its end clip adds
            Assert.InRange(s.Walk.Cell(released + 2).X - stood, on - 1, on + 1);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_strikes_ahead_where_its_dash_ends(int level)
    {
        if (!HasMarks) return;
        // Beyond the dash's own radius: straight ahead within the weapon's reach, as far to the side, and past the reach.
        // The charge's clip takes him back first, and the dash starts from there (Gathering_Storm_dashes_when_let_go_...).
        var way = new List<(double At, int X)>();
        var alone = InFight(Storm, level, 1);
        var (_, released) = Hold(alone, When.Early, 0, target: null, x: 110, each: t => way.Add((t, alone.Walk.Cell(t).X)));
        int end = way.First(w => w.At >= released).X + Data(Storm, level, 0, "base_melee_dash_range"), reach = InFight(Storm, level, 1).PlayerSkills.First(k => k.Id == Skill).Stats!.First(x => x.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value;
        double radius = InstanceSessionPoe2.AreaCells(Data(Storm, level, 0, "active_skill_base_area_of_effect_radius"));
        Assert.True(reach + 1 > radius + 6, $"reach {reach}, radius {radius}");
        var (lost, _) = Hold(InFight(Storm, level, 1, Still(end + reach, 200), Still(end, 200 + reach + 6), Still(end + reach + 12, 200)), When.Early, 3, target: null, x: 110);
        Assert.Equal([0], lost.Select(l => l.Monster));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_with_Perfect_Timing_releases_a_shockwave_from_each_enemy_it_passes(int level)
    {
        if (!HasMarks) return;
        double Of(When when, int seed, bool two) => Hold(InFight(Storm, level, seed, two ? [Still(203, 200), Still(203, 201)] : [Still(203, 200)]), when, 1, target: null, x: 60)
            .Lost.Sum(l => (double)l.Life);
        double plain = Mean(seed => Of(When.Early, seed, false)), dash = Share(Storm, level, 1) / Share(Storm, level, 0), wave = Share(Storm, level, 2) / Share(Storm, level, 0);
        Assert.InRange(Mean(seed => Of(When.Early, seed, true)) / plain, 0.93, 1.07);
        Assert.InRange(Mean(seed => Of(When.Late, seed, false)) / plain, (dash + wave) * 0.93, (dash + wave) * 1.07);
        Assert.InRange(Mean(seed => Of(When.Late, seed, true)) / plain, (dash + 2 * wave) * 0.93, (dash + 2 * wave) * 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_with_Perfect_Timing_bursts_the_bells_it_passes_and_leaves_Shocked_Ground(int level)
    {
        if (!HasMarks) return;
        // The bell stands ahead of where the slam's clip has carried him; the monster 15 cells before it.
        var alone = InFight([Storm, Bell], level, 1);
        GiveCombo(alone, InstanceGemsPoe2.GemSkillId(1), 4, 1);
        Use(alone, 1, 3, x: 3, skill: InstanceGemsPoe2.GemSkillId(1));
        int stands = Assert.Single(alone.StandingObjects).Cell.X;
        foreach (var when in new[] { When.Early, When.Leeway })
        {
            var s = InFight([Storm, Bell], level, 1, Still(stands - 15, 224));
            uint bell = InstanceGemsPoe2.GemSkillId(1);
            GiveCombo(s, bell, 4, 1);
            Use(s, 1, 3, x: 3, skill: bell);
            Assert.True(Assert.Single(s.StandingObjects).Bell);
            var (lost, _) = Hold(s, when, 1, target: null, x: 60, at: 3);
            Assert.Equal(when == When.Early, s.StandingObjects.Count == 1);
            Assert.Equal(when == When.Leeway, lost.Count > 0);   // 24 cells off the way: the bell's burst alone reaches it
            Assert.Equal(when == When.Leeway, s.GroundEffectsNow.Any(g => g.Type == "ShockedGround"));
        }
    }

    // "Supported Skills deal {0}% more Damage when released with Perfect Timing", "{0}% chance to gain an Endurance Charge when hitting an
    // Enemy with Supported Skill when Perfectly Timed": a release at the right moment alone.
    [Theory]
    [InlineData("Window of Opportunity I", "support_window_of_opportunity_perfect_timing_damage_+%_final")]
    [InlineData("Window of Opportunity II", "support_window_of_opportunity_perfect_timing_damage_+%_final")]
    [InlineData("Perfected Endurance", "chance_to_gain_endurance_charge_on_perfect_timing_hit_%")]
    public void A_support_asks_for_a_release_with_Perfect_Timing(string support, string stat)
    {
        if (!HasMarks) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name == support);
        int value = gem.SupportData!.At(1)!.Stats[stat];
        (double First, int Charges) Of(bool with, When when, int seed)
        {
            var s = Supported([Snipe], with ? gem.Effect.Id : null, 20, seed, Still(208, 200));
            var lost = Hold(s, when, 1).Lost;
            return (lost[0].Life, s.Charges(ChargeTypePoe2.Endurance, 1));
        }
        if (support == "Perfected Endurance")
        {
            Assert.Equal(0, Enumerable.Range(1, 20).Sum(k => Of(true, When.Early, k).Charges));
            Assert.InRange(Enumerable.Range(1, 60).Count(k => Of(true, When.Leeway, k).Charges > 0) / 60.0, value / 100.0 - 0.2, 1);
        }
        else
        {
            Assert.Equal(1, Mean(k => Of(true, When.Early, k).First) / Mean(k => Of(false, When.Early, k).First), 1);
            Assert.InRange(Mean(k => Of(true, When.Leeway, k).First) / Mean(k => Of(false, When.Leeway, k).First), 1 + value / 100.0 - 0.06, 1 + value / 100.0 + 0.06);
        }
        SupportProof.Of(support, stat);
    }
}
