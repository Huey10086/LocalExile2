using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// What a support changes in the skill's record. The client's action reads the finals from there and works none out itself: where one is
/// missing the server does what the support says and the client plays the skill without it.
/// </summary>
public class SupportRecordFinalsPoe2Tests : SkillSurveyKitPoe2
{
    private static int Told(GrantedSkillPoe2 record, uint key) => (record.RecordStats ?? []).LastOrDefault(s => s.Key == key).Value;

    private static GrantedSkillPoe2 Record(InstanceSessionPoe2 s, uint? id = null) => s.PlayerSkills.First(k => k.Id == (id ?? First));

    /// <summary>How much the client stretches a Perfect Timing window: 1 / its speed, and the skill's own multiplier.</summary>
    internal static double Stretch(InstanceSessionPoe2 s, Poe2Gems.Gem gem) =>
        Math.Max(1, gem.Effect.Sets![0].Stats.GetValueOrDefault("skill_animation_duration_multiplier_override"))
            / (1 + Told(Record(s), Poe2AttackTime.MainHandAttackSpeedStat) / 100.0);

    [Theory]
    [InlineData("Ice Nova", "Astral Projection")]
    [InlineData("Elemental Sundering", "Astral Projection")]
    public void A_nova_at_its_target_is_told_so(string skill, string support)
    {
        if (!HitSupports) return;
        Assert.Equal(0, Told(Record(Leveled(skill, null, 1)), InstanceGemsPoe2.AtTheTargetStat));
        Assert.Equal(1, Told(Record(Leveled(skill, support, 1)), InstanceGemsPoe2.AtTheTargetStat));
    }

    [Theory]
    [InlineData("Fireball")]
    [InlineData("Lightning Arrow")]
    public void Nova_Projectiles_tells_the_circle(string skill)
    {
        if (!HitSupports) return;
        Assert.Equal(0, Told(Record(Leveled(skill, null, 1)), InstanceGemsPoe2.CircleStat));
        Assert.Equal(1, Told(Record(Leveled(skill, "Nova Projectiles", 1)), InstanceGemsPoe2.CircleStat));
    }

    [Theory]
    [InlineData("Ngamahu's Fire", "spells_consume_x_endurance_charges_to_become_ancestrally_boosted", 0x6bcdu)]
    [InlineData("Ancestral Inferno", "support_infernal_ancestors_spells_have_ancestral_boost_when_cast_interval_ms", 0x6bceu)]
    public void The_action_that_boosts_itself_is_told_what_it_takes(string support, string stat, uint key)
    {
        if (!HitSupports) return;
        int value = GemNamed(support).SupportData!.At(1)!.Stats[stat];
        Assert.True(value > 0);
        Assert.Equal(value, Told(Record(Leveled("Fireball", support, 1)), key));
    }

    [Theory]
    [InlineData("Snipe", null, 0)]
    [InlineData("Snipe", "Window of Opportunity I", -35)]
    [InlineData("Snipe", "Window of Opportunity II", -35)]
    [InlineData("Gathering Storm", "Window of Opportunity II", -35)]
    [InlineData("Snipe", "Tasalio's Rhythm", 100)]
    public void The_window_of_Perfect_Timing_is_told(string skill, string? support, int wider)
    {
        if (!HitSupports) return;
        var gem = GemNamed(skill);
        int own = gem.Effect.Sets![0].Stats["perfect_strike_timing_window_base_ms"];
        Assert.Equal(Math.Max(100, (int)Math.Round(own * (100 + wider) / 100.0, MidpointRounding.AwayFromZero)), Told(Record(Armed(skill, support)), InstanceSessionPoe2.PerfectWindowStat));
    }

    [Fact]
    public void Each_stack_of_Tasalios_Rhythm_tells_the_narrower_window()
    {
        if (!HitSupports) return;
        var s = Armed("Snipe", "Tasalio's Rhythm");
        int own = GemNamed("Snipe").Effect.Sets![0].Stats["perfect_strike_timing_window_base_ms"];
        double stretch = Stretch(s, GemNamed("Snipe"));
        var told = new List<int>();
        var played = new List<double>();
        foreach (var (at, perfect) in new[] { (1.0, true), (5, true), (9, true), (13, false), (17, false) })
        {
            told.Add(Told(Record(s), InstanceSessionPoe2.PerfectWindowStat));
            played.Add(Snipe(s, at, perfect).Window);
        }
        // The windows it plays are those told, as long as the clip is stretched (and the same way from "leeway" to "max_stage" before each).
        for (int k = 1; k < told.Count; k++) Assert.Equal(Math.Max(0.1, told[k] * stretch / 1000) - told[0] * stretch / 1000, played[k] - played[0], 0.002);
        Assert.Equal([own * 2, own * 3 / 2, own, own / 2, own * 2], told);
    }

    [Fact]
    public void Shifting_Rapid_Casting_tells_each_new_speed()
    {
        if (!HitSupports) return;
        List<SavedGem> gems = [new(GemNamed("Ice Nova").Hash, 20, 0), new(GemNamed("Fireball").Hash, 20, 1), new(GemNamed("Shifting Rapid Casting").Hash, 1, 0, 0)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Ice Nova")), gems, [Still(205, 200, Many)], new Middle());
        s.Arrange("mana", 0.01, "on");
        int each = GemNamed("Shifting Rapid Casting").SupportData!.At(1)!.Stats["support_cast_speed_+%_per_num_unique_spells_cast_in_last_8_seconds"];
        int Speed(uint? id = null) => Told(Record(s, id), InstanceGemsPoe2.CombinedCastSpeedStat);
        int own = Speed(), other = Speed(InstanceGemsPoe2.GemSkillId(1));
        void Cast(int slot, double at)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(slot), s.MonsterId(0), 205, 200), at);
            s.Handle(Release, at + 0.01);
        }
        Cast(1, 0.5);
        To(s, 0.52, 2);
        Assert.Equal((own + each, other), (Speed(), Speed(InstanceGemsPoe2.GemSkillId(1))));
        Cast(0, 2);
        To(s, 2.02, 8.4);
        Assert.Equal(own + 2 * each, Speed());
        To(s, 8.4, 9);        // the first is eight seconds ago
        Assert.Equal(own + each, Speed());
        To(s, 9, 11);
        Assert.Equal(own, Speed());
    }

    // Which of the enemies about her a use hits: the scenes the lab plays them in.
    private static int[] Struck(string skill, string[] supports, int seed, params (int X, int Y)[] at)
    {
        var s = WithMana(EquippedWith(skill, supports, 1, [.. at.Select(a => Still(200 + a.X, 200 + a.Y, Many))]));
        Put(s, "_random", new Random(seed));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 200 + at[0].X, 200 + at[0].Y), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, 4);
        return [.. Enumerable.Range(0, at.Length).Where(i => s.MonsterLife(i) < Many)];
    }

    [Fact]
    public void A_nova_hits_round_her_or_round_the_place_aimed_at()
    {
        if (!HitSupports) return;
        (int, int)[] at = [(32, -32), (-8, 8)];
        Assert.Equal([1], Struck("Ice Nova", [], 1, at));
        Assert.Equal([0], Struck("Ice Nova", ["Astral Projection"], 1, at));
    }

    [Fact]
    public void Three_arrows_go_a_third_of_a_circle_apart()
    {
        if (!HitSupports) return;
        (int, int)[] at = [(16, -16), (14, 34), (-34, -14)];     // points without a body, in the 38th cell of each way (LineCells) from the arrows' start cell, (4, -4)
        Assert.Equal([0], Struck("Lightning Arrow", ["Multishot I"], 1, at));
        Assert.Equal([0, 1, 2], Struck("Lightning Arrow", ["Multishot I", "Nova Projectiles"], 1, at));
    }

    // The lab's scene of the Perfect Timing supports: four releases early in the window, then one late in Snipe's own. Beside the arrow's target
    // stand eight that only the explosion of a perfect one reaches.
    [Theory]
    [InlineData(null, true, 1, 1, 1, 1)]
    [InlineData("Window of Opportunity I", false, 1.35, 1.35, 1.35, 1.35)]
    [InlineData("Window of Opportunity II", false, 1.45, 1.45, 1.45, 1.45)]
    [InlineData("Tasalio's Rhythm", false, 1.15, 1.3, 1.45, 1.45)]
    public void Released_early_and_late_in_Snipes_window(string? support, bool lateIsPerfect, double first, double second, double third, double fourth)
    {
        if (!HitSupports) return;
        (int X, int Y)[] at = [(13, -13), (17, -9), (9, -17), (18, -13), (13, -18), (8, -13), (13, -8), (17, -17), (5, -14)];
        double[] Fight(string? with)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Snipe")), with is null ? [new(GemNamed("Snipe").Hash, 3, 0)] : [new(GemNamed("Snipe").Hash, 3, 0), new(GemNamed(with).Hash, 1, 0, 0)],
                [.. at.Select(a => Still(200 + a.X, 200 + a.Y, Many))], new Middle());
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1");
            s.Arrange("mana", 0.02, "on");
            var lost = new List<double>();
            double t = 0.5;
            foreach (double hold in new[] { 2.2, 2.2, 2.2, 2.2, 2.95 })
            {
                double before = Enumerable.Range(1, 8).Sum(i => (double)s.MonsterLife(i));
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 213, 187), t);
                To(s, t + 0.01, t + hold);
                s.Handle(Release, t + hold);
                To(s, t + hold + 0.01, t + 4.5);
                t += 4.5;
                lost.Add(before - Enumerable.Range(1, 8).Sum(i => (double)s.MonsterLife(i)));
            }
            return [.. lost];
        }
        var (plain, with) = (Fight(null), Fight(support));
        Assert.All(plain, l => Assert.True(l > 0));
        double[] more = [first, second, third, fourth];
        for (int k = 0; k < 4; k++) Assert.Equal(more[k], with[k] / plain[k], 0.06);     // whole points of life
        Assert.Equal(lateIsPerfect, with[4] > 0);
    }

    // What stands is among the scene's effects of her skills: how many at once, and for how long.
    [Theory]
    [InlineData(null, 1, 12.0)]
    [InlineData("Overabundance I", 2, 6.0)]
    [InlineData("Overabundance II", 2, 7.2)]
    public void The_orbs_that_stand_are_told_to_the_trainer(string? support, int most, double seconds)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled("Orb of Storms", support, 1, Still(205, 200, Many)));
        List<double> Left(double at) => [.. JsonSerializer.SerializeToElement(s.Arrange("effects", at).Result.Data).EnumerateArray()
            .Where(e => e.GetProperty("kind").GetString() == "OrbOfStormsPlayer").Select(e => e.GetProperty("seconds").GetDouble())];
        var (count, longest) = (0, 0.0);
        foreach (double at in new[] { 0.5, 2, 3.5 })
        {
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
            s.Handle(Release, at + 0.01);
            for (double t = at + 0.02; t < at + 1.5; t += 0.02)
            {
                s.Tick(t);
                var left = Left(t);
                (count, longest) = (Math.Max(count, left.Count), Math.Max(longest, left.DefaultIfEmpty().Max()));
            }
        }
        Assert.Equal(most, count);
        Assert.Equal(seconds, longest, 0.1);
    }
}
