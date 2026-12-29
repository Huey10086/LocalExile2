using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a gem's own quality and its supports do to the areas and grounds of its skill, each beside the same without: the stats
/// active_skill_area_of_effect_+%_final and active_skill_base_area_of_effect_radius of GrantedEffectQualityStats.</summary>
[Collection(SharedState.Name)]
public class GemAreaPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SharedState
{
    const int Big = 100_000_000;
    const string OwnArea = "active_skill_area_of_effect_+%_final";

    static InstanceSessionPoe2 World(string effect, int level, int quality, bool further, IReadOnlyList<Poe2Monster> monsters, params string[] supports)
    {
        List<SavedGem> gems = [new(Gem(effect).Hash, level, 0), .. supports.Select((s, k) => new SavedGem(
            PresetWorldPoe2.Gems.Gems.First(g => g.Name == s && g.Kind == Poe2Gems.SupportKind).Hash, 1, 0, (byte)k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters);
        (s.PlayerClips, s.CombatRules, s.GroundEffectsEnabled, s.BonusSpirit) = (PresetWorldPoe2.Clips, true, true, 2000);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        if (string.Join(" + ", Hands(Gem(effect)).Select(Base)) is { Length: > 0 } items) s.Arrange("wear", 0.01, items);
        s.Arrange("mana", 0.01, "on");
        if (quality > 0) Qualify(s, effect, quality, further);
        return s;
    }

    // Set again after the first ticks for a persistent gem: switching it on reads its sockets, which have no quality here.
    static void Qualify(InstanceSessionPoe2 s, string effect, int quality, bool further)
    {
        var held = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)typeof(InstanceSessionPoe2).GetField("_gems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        held[0] = (Gem(effect).WithQuality(quality, further), held[0].Level);
    }

    /// <summary>The client's factor of a radius: the area's integer square root in percent.</summary>
    static double Factor(int percent) => (int)MathF.Sqrt((100f + percent) * 100f) / 100.0;

    // Every gem whose quality gives more area to all of its areas, at 20 %.
    [Fact]
    public void The_quality_that_gives_area_is_in_the_radius_of_every_gem_that_has_it()
    {
        if (!Ready) return;
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind))
            foreach (bool further in new[] { false, true })
            {
                if ((further ? gem.FurtherQualityStats : gem.QualityStats).FirstOrDefault(q => q.Stat == OwnArea) is not { Stat: not null } gives || !gives.Sets.Contains(0)) continue;
                seen++;
                Assert.Equal(1, SupportsPoe2.Modifiers(gem, []).RadiusMultiplier);
                Assert.Equal(Factor(20 * gives.Permille / 1000), SupportsPoe2.Modifiers(gem.WithQuality(20, further), []).RadiusMultiplier, 6);
            }
        output.WriteLine($"{seen} gems");
        Assert.True(seen > 30);
        // A further set's own is not the whole gem's, and no gem has both: it would count twice in that set.
        foreach (string effect in new[] { "BoneshatterPlayer", "GlacialCascadePlayer", "BladePlungePlayer" })
            Assert.Equal(0, SupportsPoe2.OwnArea(Gem(effect).WithQuality(20, true)));
        Assert.DoesNotContain(PresetWorldPoe2.Gems.Gems, g => g.QualityStats.Concat(g.FurtherQualityStats).Any(q => q.Stat == OwnArea && q.Sets.Contains(0) && q.Sets.Count > 1));
    }

    // How far from the aim a use still reaches, in cells: a row of monsters, one a cell.
    static int Reach(InstanceSessionPoe2 s, int count, Func<int, double, bool> struck, double until)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
        s.Handle(Release, 1.05);
        var seen = new HashSet<int>();
        for (double t = 1.05; t < until; t += 1 / 30.0)
        {
            s.Tick(t);
            for (int i = 0; i < count; i++) if (struck(i, t)) seen.Add(i);
        }
        return seen.Count;
    }

    static Poe2Monster[] Row(int from, int count) => [.. Enumerable.Range(0, count).Select(k => Still(220, 200 + from + k, Big, level: 1))];

    [Theory]
    [InlineData("VulnerabilityPlayer")]
    [InlineData("DespairPlayer")]
    [InlineData("EnfeeblePlayer")]
    public void A_curse_reaches_farther_at_quality(string curse)
    {
        if (!Ready) return;
        int Cursed(int quality)
        {
            var s = World(curse, 20, quality, true, Row(1, 60));
            return Reach(s, 60, (i, t) => s.MonsterDebuffs(i, t).Count > 0, 4);
        }
        int plain = Cursed(0), with = Cursed(20);
        output.WriteLine($"{curse}: {plain} {with}");
        Assert.InRange(plain, 5, 50);
        // The row stands a cell apart: the reach is the radius and a cell or two of the monster's own size.
        Assert.InRange(with - plain, SkillModifiers.Radius(plain - 2, Factor(20)) - (plain - 2), SkillModifiers.Radius(plain, Factor(20)) - plain);
    }

    // active_skill_base_area_of_effect_radius of the part that the throw sets off: 3 units at 20 %.
    [Fact]
    public void The_first_burst_of_Freezing_Trap_has_its_further_quality()
    {
        if (!Ready || PresetWorldPoe2.Gems.Triggered("FreezingTrapPlayer") is not { } trap) return;
        int units = trap.WithQuality(20, true).Effect.Sets![0].Stats["active_skill_base_area_of_effect_radius"] - trap.Effect.Sets![0].Stats["active_skill_base_area_of_effect_radius"];
        Assert.Equal(3, units);
        double Radius(int quality, bool further)
        {
            var s = World("FreezingTrapThrowPlayer", 20, quality, further, [Still(300, 300)]);
            s.Tick(0.5);
            var made = typeof(InstanceSessionPoe2).GetMethod("SecondEffect", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(uint), typeof(string)])!
                .Invoke(s, [InstanceGemsPoe2.GemSkillId(0), "FreezingTrapPlayer"]);
            return ((Poe2Gems.Gem)made!).Effect.Sets![0].Stats["active_skill_base_area_of_effect_radius"];
        }
        Assert.Equal(Radius(0, false), Radius(20, false));
        Assert.Equal(Radius(0, false) + units, Radius(20, true));
        // One answer is kept for each kind of quality.
        InstanceSessionPoe2.TriggeredQuality = false;
        try { Assert.Equal(Radius(0, false), Radius(20, true)); }
        finally { InstanceSessionPoe2.TriggeredQuality = true; }
    }

    // base_skill_effect_duration of Grasp of Darkness: 2 s at 20 % of the skill's further quality, on its 6.
    [Theory]
    [InlineData(0, false, 6)]
    [InlineData(20, false, 6)]
    [InlineData(20, true, 8)]
    public void Engulfed_in_Darkness_lasts_longer_by_the_further_quality(int quality, bool further, double seconds)
    {
        if (!Ready) return;
        var s = World("BladeOfNightPlayer", 20, quality, further, [Still(206, 200)]);
        s.Tick(0.5);
        _ = s.Engulf(InstanceGemsPoe2.GemSkillId(0), 0, 1).Count();
        Assert.True(s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 1 + seconds - 0.1));
        Assert.False(s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 1 + seconds + 0.1));
    }

    [Theory]
    [InlineData("Magnified Area II")]
    [InlineData("Concentrated Area")]
    public void A_detonated_corpse_has_the_area_its_supports_give(string support)
    {
        if (!Ready) return;
        int radius = Gem("DetonateDeadPlayer").Effect.Sets![0].Stats["active_skill_base_area_of_effect_radius"];
        var modifiers = SupportsPoe2.Modifiers(Gem("DetonateDeadPlayer"), [(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support && g.Kind == Poe2Gems.SupportKind), 1)]);
        Assert.NotEqual(1, modifiers.RadiusMultiplier);
        int Struck(params string[] supports)
        {
            var s = World("DetonateDeadPlayer", 1, 0, false, [Still(220, 200, 10, level: 1), .. Row(8, 40)], supports);
            _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), 0.5).Count();
            return Reach(s, 41, (i, _) => i > 0 && s.MonsterLife(i) < Big, 4);
        }
        int plain = Struck(), with = Struck(support);
        output.WriteLine($"{support}: {plain} {with}, x{modifiers.RadiusMultiplier}");
        Assert.True(plain > 0);
        Assert.Equal(SkillModifiers.Radius(radius, modifiers.RadiusMultiplier) - radius, with - plain);
    }

    // The cascades are laid out when the curse is used, for a time still to come: her walk is only looked at, not walked.
    [Fact]
    public void The_cascades_of_a_curse_do_not_walk_her_ahead()
    {
        if (!Ready) return;
        Assert.True(DirectionWalk.ThrowAhead);
        var s = World("ElementalWeaknessPlayer", 7, 0, false, [Still(220, 200, level: 1)], "Spell Cascade");
        double t = 0.1;
        for (; t < 1; t += 1 / 30.0) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), t);
        s.Handle(Release, t + 0.05);
        bool cursed = false;
        for (double end = t + 3; t < end; t += 1 / 30.0) { s.Tick(t); cursed |= s.MonsterDebuffs(0, t).Count > 0; }
        Assert.True(cursed);
    }

    // "ground_effect_duration_+%" counts for the chilled ground a quenched blade leaves: 6 seconds, 9 with Persistent Ground.
    [Theory]
    [InlineData(6.0, "Quench")]
    [InlineData(9.0, "Quench", "Persistent Ground I")]
    public void The_ground_of_Quench_lasts_as_long_as_a_ground(double seconds, params string[] supports)
    {
        if (!Ready) return;
        var s = World("BladePlungePlayer", 20, 0, false, [Still(206, 200)], supports);
        s.Tick(0.1);
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.6);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 6, 0), 1);
        double from = double.NaN, ends = double.NaN;
        for (double t = 1.03; t < 4 && double.IsNaN(from); t += 1 / 30.0)
        {
            if (t > 2.5) s.Handle(Release, t);
            s.Tick(t);
            if (s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ChilledGround") is { Type: not null } ground) (from, ends) = (t, ground.Ends);
        }
        Assert.Equal(seconds, ends - from, 0.05);
    }

    // The culminating spike of Glacial Cascade is its further set's: the last blow of the use, over its own width to either side of the place
    // where the fissure ends. The further quality's area is that set's alone.
    [Theory]
    [InlineData(0)]
    [InlineData(100)]   // a fifth of it is cut away: 9 units are 9.81
    public void The_last_spike_of_Glacial_Cascade_is_as_wide_as_its_own_set_says(int quality)
    {
        if (!Ready) return;
        var sets = Gem("GlacialCascadePlayer").Effect.Sets!;
        int end = sets[0].Stats["cascade_attack_base_total_distance"], 
            own = sets[0].Stats["active_skill_base_area_of_effect_radius"] + sets[1].Stats["active_skill_base_area_of_effect_radius"];   // a further set adds to the first
        int Struck(int quality)
        {
            var s = World("GlacialCascadePlayer", 20, quality, true, [.. Enumerable.Range(0, 20).Select(k => Still(200 + end, 200 + k, Big, level: 1))]);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
            s.Handle(Release, 1.05);
            var life = Enumerable.Repeat(Big, 20).ToArray();
            List<int> last = [];
            for (double t = 1.05; t < 4; t += 1 / 60.0)
            {
                s.Tick(t);
                List<int> now = [.. Enumerable.Range(0, 20).Where(i => s.MonsterLife(i) < life[i])];
                foreach (int i in now) life[i] = s.MonsterLife(i);
                if (now.Count > 0) last = now;
            }
            return last.Count;
        }
        int plain = Struck(0), with = Struck(quality);
        output.WriteLine($"{quality} %: {plain} {with}");
        Assert.True(plain > own);
        Assert.Equal(SkillModifiers.Radius(own, Factor(quality)) - own, with - plain);
    }

    // She plants her banner and stands 65 cells away: out of its 61, within the 69 that 30 % more area makes of them.
    [Theory]
    [InlineData("WarBannerReservationPlayer", "WarBannerPlayer")]
    [InlineData("DefianceBannerReservationPlayer", "DefianceBannerPlayer")]
    [InlineData("DreadBannerReservationPlayer", "DreadBannerPlayer")]
    public void A_planted_banner_reaches_as_far_as_the_quality_of_its_gem_says(string banner, string planted)
    {
        if (!Ready) return;
        double units = PresetWorldPoe2.Gems.Triggered(planted)?.At(20)?.Combat?.Stats.GetValueOrDefault("active_skill_base_area_of_effect_radius") ?? 61;
        (double Radius, bool Near, bool Far) With(int quality)
        {
            var s = World(banner, 20, quality, true, [Still(206, 200)]);
            double t = 1;
            for (; t < 2; t += 1 / 30.0) s.Tick(t);
            if (quality > 0) Qualify(s, banner, quality, true);
            WornStats.Call(s, "GainGlory", 0, t);
            var glory = ((System.Collections.IDictionary)WornStats.Get(s, "_glory")!)[banner]!;
            glory.GetType().GetField("Amount")!.SetValue(glory, 10_000.0);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(0), 0, 0), t);
            for (double to = t + 1; t < to; t += 1 / 30.0) s.Tick(t);
            Assert.NotNull(s.BannerOf(banner));
            bool Inside() => WornStats.Get(s, "_bannerInside") is not null;
            bool near = Inside();
            s.Arrange("tp", t, "265", "200");
            s.Tick(t += 0.1);
            return (s.BannerOf(banner)!.Value.Radius, near, Inside());
        }
        Assert.Equal((units, true, false), With(0));
        Assert.Equal((SkillModifiers.Radius((int)units, Factor(30)), true, true), With(20));
    }
}
