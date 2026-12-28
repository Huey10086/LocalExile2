using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Sealed skills (InstanceSessionPoe2.Seals.cs): the client's interval, the buff with the count, and what a use gives for each.
public class SupportSealsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Fact]
    public void Unleash_gains_a_seal_every_two_base_cast_times_up_to_two()
    {
        if (!HitSupports) return;
        var s = Equipped("Ice Nova", "Unleash", []);
        var gem = GemNamed("Ice Nova");
        double cast = InstanceSessionPoe2.BaseCastMs(gem.Effect, gem.At(20)?.Combat) / 1000.0;
        Assert.True(cast > 0.2, $"{cast}");
        var gained = new List<double>();
        int buffs = 0;
        for (double t = 0.5; t < 0.02 + 8 * cast; t += Frame)
        {
            int before = s.Seals(First);
            var sent = s.Tick(t);
            if (s.Seals(First) > before) { gained.Add(t); buffs += sent.Count(m => m[0] == 0x01 && m[1] == 0xeb); }
        }
        Assert.Equal(2, gained.Count);
        Assert.Equal(2, buffs);
        Assert.InRange(gained[1] - gained[0], 2 * cast - 0.05, 2 * cast + 0.05);
        Assert.Equal(2, s.RecordStat(First, InstanceSessionPoe2.MaximumSealsStat));
        Assert.Equal(1, s.RecordStat(First, InstanceSessionPoe2.RepeatsPerSealStat));
        Assert.Equal((int)(2000 * cast), s.RecordStat(First, InstanceSessionPoe2.SealIntervalStat));
    }

    // "Sealed Skills have +1 to maximum Seals", "have 50% increased Seal gain frequency": what the player wears.
    [Fact]
    public void The_players_stats_give_more_seals_and_sooner()
    {
        if (!HitSupports) return;
        var gem = GemNamed("Ice Nova");
        double cast = InstanceSessionPoe2.BaseCastMs(gem.Effect, gem.At(20)?.Combat) / 1000.0;
        (int Seals, double Between, int Most, int Interval) Gains(string? support, params (string Id, int Value)[] stats)
        {
            var s = Equipped("Ice Nova", support, []);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            WornStats.Call(s, "InitPassiveSkillRecords");   // as on entering
            var gained = new List<double>();
            for (double t = 0.5; t < 0.02 + 10 * cast; t += Frame)
            {
                int before = s.Seals(First);
                s.Tick(t);
                if (s.Seals(First) > before) gained.Add(t);
            }
            return (gained.Count, gained.Count > 1 ? gained[1] - gained[0] : 0, s.RecordStat(First, InstanceSessionPoe2.MaximumSealsStat), s.RecordStat(First, InstanceSessionPoe2.SealIntervalStat));
        }
        var more = Gains("Unleash", ("base_maximum_seals_for_skill", 1));
        Assert.Equal((3, 3, (int)(2000 * cast)), (more.Seals, more.Most, more.Interval));
        var sooner = Gains("Unleash", ("seal_gain_frequency_+%", 50));
        Assert.Equal(2, sooner.Seals);
        Assert.InRange(sooner.Between, 2 * cast / 1.5 - 0.05, 2 * cast / 1.5 + 0.05);
        Assert.Equal((int)Math.Round(2000 * cast / 1.5), sooner.Interval);
        Assert.Equal((0, 0.0, 0, 0), Gains(null, ("base_maximum_seals_for_skill", 1)));     // a skill that is not sealed
    }

    [Theory]
    [InlineData("Unleash", 2, 0.5, 2.0)]
    [InlineData("Zarokh's Revolt", 5, 0.8, 0.5)]
    public void Unleash_repeats_the_spell_for_each_seal_with_a_part_of_its_damage(string sealing, int seals, double share, double casts)
    {
        if (!HitSupports) return;
        List<(double At, int Damage)> Hits(string? support, double when)
        {
            var s = Equipped("Ice Nova", support, []);
            s.PlayerClips = PresetWorldPoe2.Clips;   // the slow zone of the nova's clip
            To(s, 0.5, when);
            var hits = new List<(double, int)>();
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), when);
            s.Handle(Release, when + 0.02);
            for (double t = when + 0.03; t < when + 3; t += Frame)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < life) { hits.Add((t - when, life - s.MonsterLife(0))); life = s.MonsterLife(0); }
            }
            Assert.True(support != "Unleash" || s.Seals(First) is 0 or 1);   // broken, and gaining again
            return hits;
        }
        var plain = Hits(null, 8);
        Assert.Single(plain);
        double cast = GemNamed("Ice Nova").Effect.CastMs / 1000.0;
        if (sealing == "Unleash") Assert.Single(Hits(sealing, 0.6));   // no seal yet
        Assert.Equal((int)(1000 * casts * cast), Equipped("Ice Nova", sealing, []).RecordStat(First, InstanceSessionPoe2.SealIntervalStat));
        var unleashed = Hits(sealing, 8);
        output.WriteLine(string.Join(" ", unleashed));
        Assert.Equal(1 + seals, unleashed.Count);
        Assert.Equal(1, unleashed[0].Damage / (double)plain[0].Damage, 2);
        Assert.All(unleashed.Skip(1), h => Assert.Equal(share, h.Damage / (double)plain[0].Damage, 2));
        SupportProof.Of(sealing, "base_skill_is_sealed_skill", "base_maximum_seals_for_skill", "skill_rapid_fire_repeats_per_broken_seal",
            "support_%_of_total_cast_time_as_base_skill_seal_gain_interval", "support_spell_rapid_fire_repeat_use_damage_+%_final");
    }

    [Fact]
    public void Expand_widens_the_spell_for_each_seal()
    {
        if (!HitSupports) return;
        // How far from the player the nova still strikes.
        int Reach(double when)
        {
            var s = Equipped("Ice Nova", "Expand", [], [.. Enumerable.Range(0, 30).Select(k => Still(200, 205 + 2 * k, Many))]);
            To(s, 0.5, when);
            s.Handle(PresetWorldPoe2.UseAt(First, 0, 5), when);
            s.Handle(Release, when + 0.02);
            To(s, when + 0.03, when + 2);
            return Enumerable.Range(0, 30).Where(i => s.MonsterLife(i) < Many).Select(i => 5 + 2 * i).DefaultIfEmpty(0).Max();
        }
        double plain = Reach(0.6), wide = Reach(12);
        Assert.True(plain > 5, $"{plain}");
        Assert.InRange(wide / plain, Math.Sqrt(1.9) - 0.15, Math.Sqrt(1.9) + 0.15);   // three seals, 30 % each
        // A seal each two cast times.
        var waits = Equipped("Ice Nova", "Expand", [], Still(300, 300, Many));
        var gained = new List<double>();
        for (double t = 0.5; t < 12; t += Frame)
        {
            waits.Tick(t);
            if (waits.Seals(First) > gained.Count) gained.Add(t);
        }
        Assert.Equal(3, gained.Count);
        double cast = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "IceNovaPlayer").Effect.CastMs / 1000.0;
        Assert.InRange((gained[2] - gained[0]) / 2, 2 * cast - Frame, 2 * cast + Frame);
        SupportProof.Of("Expand", "skill_area_of_effect_+%_per_broken_seal", "base_maximum_seals_for_skill", "base_skill_is_sealed_skill",
            "support_%_of_total_cast_time_as_base_skill_seal_gain_interval");
    }

    [Fact]
    public void Freezing_Salvo_repeats_for_each_of_its_own_seals()
    {
        if (!HitSupports) return;
        int first = Salvo(null, 0.55, out _), ten = Salvo(null, 12, out int left);
        Assert.Equal(1, first);
        Assert.Equal(11, ten);
        Assert.Equal(0, left);
    }

    [Fact]
    public void Freezing_Salvo_takes_more_projectiles_as_repeats()
    {
        if (!HitSupports) return;
        // Twice, as the client's action does.
        Assert.Equal(5, Salvo("Multishot I", 0.55, out _));
        var s = Equipped("Freezing Salvo", "Multishot I", []);
        Assert.Equal(1, s.RecordStat(First, InstanceSessionPoe2.CountIsRepeatsStat));
        Assert.Equal(1, s.RecordStat(First, Protocol.Poe2Build.Stat(0x5d7d)));   // number_of_projectiles_does_not_get_modified
    }

    [Fact]
    public void Salvo_fires_one_more_projectile_for_each_seal()
    {
        if (!HitSupports) return;
        int Fired(double when)
        {
            var s = Equipped("Ice Shot", "Salvo", [], Still(300, 300, Many));
            To(s, 0.5, when);
            s.Handle(PresetWorldPoe2.UseAt(First, 60, 0), when);
            s.Handle(Release, when + 0.02);
            int most = 0;
            for (double t = when + 0.03; t < when + 2; t += Frame) { s.Tick(t); most = Math.Max(most, ((System.Collections.ICollection)Hidden(s, "_skillProjectiles")!).Count); }
            return most;
        }
        Assert.Equal(1, Fired(0.6));
        Assert.Equal(3, Fired(2.7));
        Assert.Equal(7, Fired(8));   // no more than six
        // Its random directions are not made: the client's rule for them is not read yet.
        SupportProof.Of("Salvo", "base_skill_is_sealed_skill", "base_skill_seal_gain_interval_ms", "skill_additional_projectiles_per_seal_broken", "base_maximum_seals_for_skill");
    }
}
