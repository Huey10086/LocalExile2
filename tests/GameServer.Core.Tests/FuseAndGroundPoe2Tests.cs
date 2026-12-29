using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The supports of the time to a detonation and of ground surfaces (InstanceSessionPoe2.FuseAndGround.cs), each against the same
// fight without it.
public class FuseAndGroundPoe2Tests : SkillSurveyKitPoe2
{
    // When the first damage came after a use at 0.5 s, and how much.
    // The damage is without what Frost Bomb's pulses add before its burst: their exposure, more of it the longer the bomb lies.
    static (double At, double Damage) FirstHit(string skill, string? support, double until)
    {
        var s = Armed(skill, support);
        double at = Strike(s, 0.5, until, _ => s.MonsterLife(0) < Many);
        Assert.False(double.IsNaN(at), $"{skill} with {support} hit nothing");
        return (at, (Many - s.MonsterLife(0)) / (1 + (skill == "Frost Bomb" ? s.MonsterExposure(0, Poe2DamageType.Cold, at) : 0) / 100.0));
    }

    [Theory]
    [InlineData("Explosive Grenade", 3.0, "Short Fuse I", 0.6, 1)]
    [InlineData("Explosive Grenade", 3.0, "Short Fuse II", 0.2, 0.7)]
    [InlineData("Explosive Grenade", 3.0, "Long Fuse I", 1.5, 1.3)]
    [InlineData("Explosive Grenade", 3.0, "Long Fuse II", 1.7, 1.35)]
    [InlineData("Frost Bomb", 4.0, "Short Fuse I", 0.6, 1)]
    [InlineData("Frost Bomb", 4.0, "Short Fuse II", 0.2, 0.7)]
    [InlineData("Frost Bomb", 4.0, "Long Fuse I", 1.5, 1.3)]
    [InlineData("Frost Bomb", 4.0, "Long Fuse II", 1.7, 1.35)]
    public void A_fuse_support_changes_the_time_to_the_detonation_and_its_damage(string skill, double fuse, string support, double time, double damage)
    {
        if (!HitSupports) return;
        var plain = FirstHit(skill, null, 12);
        var with = FirstHit(skill, support, 12);
        Assert.Equal(fuse * (time - 1), with.At - plain.At, 0.05);
        Assert.Equal(damage, with.Damage / plain.Damage, 2);
        if (support.StartsWith("Short", StringComparison.Ordinal))
            SupportProof.Of(support, ["support_fast_forward_detonation_time_+%_final", .. damage != 1 ? new[] { "support_short_fuse_damage_+%_final" } : []]);
        else SupportProof.Of(support, "support_long_fuse_detonation_damage_+%_final", "skill_detonation_time_+%");
    }

    [Fact]
    public void Adhesive_Grenades_II_count_whole_stationary_seconds_at_the_actual_burst_and_cap_at_forty_percent()
    {
        if (!HitSupports) return;
        const string support = "Adhesive Grenades II";
        double Blast(string? with, int fuse = 0, double? early = null)
        {
            var s = Armed("Explosive Grenade", with);
            s.BonusPlayerStats["grenade_fuse_duration_+%"] = fuse;
            double at = Strike(s, 0.5, early ?? 8, _ => s.MonsterLife(0) < Many);
            if (early is double when)
            {
                Assert.True(double.IsNaN(at));
                WornStats.Call(s, "SetOffGrenades", (205, 200), 100d, when);
                s.Tick(when + 0.01);
            }
            Assert.True(s.MonsterLife(0) < Many);
            return Many - s.MonsterLife(0);
        }
        double plain = Blast(null);
        Assert.Equal(plain, Blast("Adhesive Grenades I"));
        Assert.Equal(1, Blast(support, -80) / plain, 2);   // 0.6 s fuse
        Assert.Equal(1.2, Blast(support) / plain, 2);      // 3 s less flight
        Assert.Equal(1.4, Blast(support, 100) / plain, 2);
        Assert.Equal(1.1, Blast(support, 100, early: 2.35) / plain, 2);
        SupportProof.Of(support, "grenade_hit_damage_+%_final_per_500_ms_stopped_up_to_cap", "grenade_hit_damage_+%_final_per_500_ms_stopped_cap");
    }

    [Fact]
    public void Adhesive_Grenades_II_also_counts_the_time_a_planned_grenade_waits_on_the_ground()
    {
        if (!HitSupports) return;
        double Blast(int fire, params string[] supports)
        {
            var scene = new PlayerStatBenchPoe2.Scene("planned grenade",
                new Dictionary<string, int> { ["attack_minimum_added_fire_damage"] = fire, ["attack_maximum_added_fire_damage"] = fire },
                Weapon: PlayerStatBenchPoe2.BaseOf(18),
                Supports: supports, Roll: 0.5, CriticalRoll: 0.999);
            var (s, t) = PlayerStatBenchPoe2.Enter(scene, gem: "ExplosiveGrenadePlayer");
            int before = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), t);
            s.Handle(Release, t + 0.02);
            PlayerStatBenchPoe2.Play(s, t + 0.03, t + 7);
            Assert.Single(s.PlannedGrenades(t + 7));
            Assert.Equal(before, s.MonsterLife(0));
            WornStats.Call(s, "DetonatePlanned", (205, 200), 20d, t + 7);
            s.Tick(t + 7.01);
            Assert.Empty(s.PlannedGrenades(t + 7.01));
            Assert.True(s.MonsterLife(0) < before);
            return before - s.MonsterLife(0);
        }
        // Small hits lose a whole point to integer damage. Also check the multiplier with a large, fixed roll.
        double small = Blast(0, "Planned Fuse");
        Assert.InRange(Blast(0, "Planned Fuse", "Adhesive Grenades II"), Math.Floor(small * 1.4), Math.Floor((small + 1) * 1.4));
        Assert.Equal(1.4, Blast(5000, "Planned Fuse", "Adhesive Grenades II") / Blast(5000, "Planned Fuse"), 3);
    }

    // Planned Fuse: the grenade lies until a Detonator reaches it, then deals 40 % more; four lie at the most, the oldest goes unexploded.
    [Fact]
    public void Planned_Fuse_waits_for_a_detonator()
    {
        if (!HitSupports) return;
        const byte Planned = 0, Lit = 1;
        // The losses of the monster by blast: what one tick takes and a burning does not.
        var s = Equipped("Explosive Grenade", "Planned Fuse", ["Explosive Grenade"], Still(225, 200, Many));
        double t = 1;
        var blasts = new List<int>();
        void Run(double until)
        {
            for (; t < until; t += Frame)
            {
                int had = s.MonsterLife(0);
                s.Tick(t);
                if (had - s.MonsterLife(0) is var lost && lost > 0) blasts.Add(lost);
            }
        }
        void Throw(byte slot, double seconds)
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 25, 0), t);
            s.Handle(Release, t + 0.02);
            t += 0.03;
            Run(t + seconds);
        }
        Throw(Planned, 12);      // its own fuse is 3 s
        Assert.Empty(blasts);
        Assert.Single(s.PlannedGrenades(t));
        for (int k = 0; k < 5; k++) Throw(Planned, 12);
        Assert.Equal(4, s.PlannedGrenades(t).Count);
        Assert.Empty(blasts);
        Throw(Lit, 6);
        Assert.Empty(s.PlannedGrenades(t));
        int plain = blasts[0];
        // The four go off together one tick after the plain one.
        Assert.Equal(4 * 1.4, blasts.Skip(1).Max() / (double)plain, 0.06);
        SupportProof.Of("Planned Fuse", "grenade_only_detonate_from_detonators", "base_grenade_limit", "support_long_fuse_detonation_damage_+%_final");
    }

    // Earthquake's slam is no detonation; its aftershock is.
    [Fact]
    public void Long_Fuse_leaves_the_blow_before_the_detonation()
    {
        if (!HitSupports) return;
        (int Slam, int Aftershock) Quake(string? support)
        {
            var s = Armed("Earthquake", support);
            double hit = Strike(s, 0.5, 3.5);
            Assert.False(double.IsNaN(hit));
            int slam = Many - s.MonsterLife(0);
            for (double t = 3.5; t < 10; t += Frame) s.Tick(t);
            return (slam, Many - s.MonsterLife(0) - slam);
        }
        var (plain, with) = (Quake(null), Quake("Long Fuse I"));
        Assert.True(plain.Aftershock > 0, $"{plain}");
        Assert.Equal(plain.Slam, with.Slam);
        Assert.Equal(1.3, with.Aftershock / (double)plain.Aftershock, 2);
    }

    // The shocked ground a Lightning Warp leaves: how long it lies, and its radius over that time.
    static (double Seconds, Func<double, (double At, double Radius)> Radius) WarpGround(string? support)
    {
        var s = Armed("Lightning Warp", support, 10_000);
        s.GroundEffectsEnabled = true;
        s.LeaveMonsterLife(0, 100);
        double laid = double.NaN;
        Strike(s, 0.5, 4, t => { if (s.GroundEffectsNow.Count > 0) laid = t; return s.GroundEffectsNow.Count > 0; });
        Assert.False(double.IsNaN(laid), "no ground");
        double seconds = s.GroundEffectsNow[0].Ends - laid;
        var radii = new List<(double At, double Radius)>();
        for (double t = laid; s.GroundEffectsNow.Count > 0; t += Frame) { s.Tick(t); if (s.GroundEffectsNow is [var g, ..]) radii.Add((t - laid, g.RadiusCells)); }
        Assert.Equal(seconds, radii[^1].At, 0.1);
        return (seconds, at => radii.First(r => r.At >= at));
    }

    [Theory]
    [InlineData("Persistent Ground I", 1.5)]
    [InlineData("Persistent Ground II", 1.5)]
    public void Persistent_Ground_makes_surfaces_last_longer(string support, double times)
    {
        if (!HitSupports) return;
        Assert.Equal(8, WarpGround(null).Seconds, 1);
        Assert.Equal(8 * times, WarpGround(support).Seconds, 1);

        // Gas Arrow's cloud lies 4 s; the poison of its last breath stays its own time after it.
        double Gas(string? with)
        {
            var s = Armed("Gas Arrow", with);
            double first = double.NaN, last = 0;
            Strike(s, 0.5, 14, t =>
            {
                if (s.MonsterSpellDot(0) > 0) { if (double.IsNaN(first)) first = t; last = t; }
                return false;
            });
            Assert.False(double.IsNaN(first));
            return last - first;
        }
        double plain = Gas(null);
        Assert.Equal(4 + Poe2AilmentConstants.PoisonSeconds, plain, 0.1);
        Assert.Equal(4 * (times - 1), Gas(support) - plain, 0.1);
        SupportProof.Of(support, "ground_effect_duration_+%");
    }

    // The first ground of a kind that a use leaves: its seconds, its radius as it is laid and `after` seconds later.
    static (double Seconds, double First, double Later) GroundOf(string skill, string type, string? support, double after)
    {
        var s = Armed(skill, support);
        s.GroundEffectsEnabled = true;
        foreach (string what in new[] { "frenzy", "glory", "infusion_fire" }) s.Arrange("fill", 0.45, what);
        s.Arrange("afflict", 0.45, "parried", "1");      // what Fangs of Frost consumes
        double laid = double.NaN;
        GroundEffectInfoPoe2? Lies() => s.GroundEffectsNow.FirstOrDefault(g => g.Type == type);
        Strike(s, 0.5, 8, t => { if (Lies() is not null) laid = t; return Lies() is not null; });
        Assert.False(double.IsNaN(laid), $"{skill}: no {type}");
        var first = Lies()!;
        for (double t = laid; t < laid + after; t += Frame) s.Tick(t);
        s.Tick(laid + after);
        if (type == "Oil") Assert.Equal(Lies()!.RadiusCells, Assert.Single(s.OilOnGround(laid + after)).Radius, 1);     // what the fire asks for
        return (first.Ends - laid, first.RadiusCells, Lies()!.RadiusCells);
    }

    // Every ground of a skill's takes both supports: skill_ground_effect_duration and secondary_skill_ground_effect_duration are made of
    // virtual_skill_ground_effect_duration_+%, and the growth is the ground object's own.
    [Theory]
    [InlineData("Oil Grenade", "Oil", 6)]
    [InlineData("Blade Conduit", "ShockedGround", 4)]
    [InlineData("Explosive Spear", "IgnitedGround", 8)]
    [InlineData("Fangs of Frost", "ChilledGround", 8)]
    [InlineData("Storm Lance", "ShockedGround", 8)]
    [InlineData("Ball Lightning", "IgnitedGround", 4)]
    [InlineData("Spear of Solaris", "IgnitedGround", 0)]     // its own time is its pulses', and it grows by itself
    public void The_ground_of_every_skill_grows_and_lasts(string skill, string type, double seconds)
    {
        if (!HitSupports) return;
        const double After = 2;
        var plain = GroundOf(skill, type, null, After);
        var grown = GroundOf(skill, type, "Encroaching Ground", After);
        Assert.Equal(plain.First, grown.First, 0.2);
        Assert.Equal(1 + 0.1 * After, grown.Later / plain.Later, 0.01);
        Assert.Equal(plain.Seconds, grown.Seconds, 0.05);
        if (seconds == 0) return;
        Assert.Equal(seconds, plain.Seconds, 0.05);
        Assert.Equal(seconds * 1.5, GroundOf(skill, type, "Persistent Ground I", After).Seconds, 0.05);
    }

    // The skill's own duration counts for its ground once, a spell's too, whose data has it from the use on.
    [Theory]
    [InlineData("Oil Grenade", "Oil", 6)]
    [InlineData("Ball Lightning", "IgnitedGround", 4)]
    public void A_longer_duration_counts_once_for_the_ground(string skill, string type, double seconds)
    {
        if (!HitSupports) return;
        Assert.Equal(seconds * 1.3, GroundOf(skill, type, "Prolonged Duration I", 1).Seconds, 0.05);
    }

    // One that stands beyond the oil's first edge is covered once the oil has grown to it.
    [Fact]
    public void Growing_oil_covers_who_it_reaches()
    {
        if (!HitSupports) return;
        double Covered(string? support)
        {
            var s = Equipped("Oil Grenade", support, [], Still(225, 200, Many), Still(225, 232, Many));
            s.GroundEffectsEnabled = true;
            double first = double.NaN;
            Strike(s, 0.5, 9, t => { if (double.IsNaN(first) && s.MonsterOiled(1, t) < 1) first = t; return false; });
            return first;
        }
        Assert.True(double.IsNaN(Covered(null)));
        Assert.False(double.IsNaN(Covered("Encroaching Ground")));
    }

    // Whether a gas cloud is still there after an explosive grenade in it, and when it is gone.
    static (bool Lit, double Ends) CloudUnderFire(string? support)
    {
        var s = Equipped("Gas Grenade", support, ["Explosive Grenade"], Still(225, 200, Many));
        double t = 1, came = 0;
        void Throw(byte slot, double until)
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 25, 0), t);
            s.Handle(Release, t + 0.02);
            for (t += 0.03; t < until; t += Frame) { s.Tick(t); if (came == 0 && s.GasClouds(t).Count > 0) came = t; }
        }
        Throw(0, 3.5);
        Assert.Single(s.GasClouds(t));
        // It is among the scene's effects.
        Assert.Single(System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("effects", t).Result.Data).EnumerateArray(), e => e.GetProperty("kind").GetString() == "toxic_cloud");
        int before = s.MonsterLife(0);
        Throw(1, 7);
        Assert.True(s.MonsterLife(0) < before - 1);
        bool lit = s.GasClouds(t).Count == 0;
        for (; t < 40 && s.GasClouds(t).Count > 0; t += Frame) s.Tick(t);
        return (lit, t - came);
    }

    [Fact]
    public void Persistent_Ground_II_keeps_a_gas_cloud_from_a_detonator_until_it_expires()
    {
        if (!HitSupports) return;
        double seconds = GemNamed("Gas Grenade").At(20)!.Combat!.Sets!.Max(l => l.Stats.GetValueOrDefault("base_skill_effect_duration")) / 1000.0;
        if (seconds == 0) seconds = GemNamed("Gas Grenade").Effect.Sets!.Max(l => l.Stats.GetValueOrDefault("base_skill_effect_duration")) / 1000.0;
        Assert.True(CloudUnderFire(null).Lit);
        Assert.True(CloudUnderFire("Persistent Ground I").Lit);
        var kept = CloudUnderFire("Persistent Ground II");
        Assert.False(kept.Lit);
        Assert.Equal(seconds * 1.5, kept.Ends, 0.1);
        SupportProof.Of("Persistent Ground II", "ground_effects_cannot_trigger");
    }

    [Fact]
    public void Encroaching_Ground_grows_surfaces_by_a_tenth_a_second_up_to_a_half()
    {
        if (!HitSupports) return;
        var plain = WarpGround(null).Radius;
        var with = WarpGround("Encroaching Ground").Radius;
        double radius = plain(0).Radius;
        Assert.Equal(radius, plain(7).Radius);
        var (first, early, late) = (with(0), with(1), with(4));
        Assert.Equal(1, first.Radius / radius, 2);
        Assert.Equal(0.1 * (early.At - first.At), (early.Radius - first.Radius) / radius, 4);
        Assert.Equal(0.1 * (late.At - first.At), (late.Radius - first.Radius) / radius, 4);
        Assert.Equal((1.5, 1.5), (with(5.1).Radius / radius, with(7.5).Radius / radius));

        // A cloud that grows by itself: 20 % a second, times the support's 10 %, is 32 %; and at most 80 % times 50 %, 170 %.
        var m = SupportsPoe2.Modifiers(GemNamed("Gas Arrow"), [(GemNamed("Encroaching Ground"), 1)]);
        Assert.Equal((0.32, 1.7), InstanceSessionPoe2.GroundGrowth(m, 20, 80));
        SupportProof.Of("Encroaching Ground", "support_ground_effect_radius_+%_final_per_second", "support_ground_effect_radius_+%_final_per_second_max");
    }
}
