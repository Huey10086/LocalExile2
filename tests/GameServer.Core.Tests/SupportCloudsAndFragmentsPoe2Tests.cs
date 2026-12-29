using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Scattered Fragments, Toxic Residue and Morgana's Tempest on a storm used on oneself.
public class SupportCloudsAndFragmentsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    static double Poison(InstanceSessionPoe2 s, int i, double now)
    {
        double most = 0;
        foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!)
            if ((int)Member(d, "Monster") == i && ((string)Member(d, "Key")).StartsWith("poison:") && now < (double)Member(d, "Until")) most = Math.Max(most, (double)Member(d, "PerSecond"));
        return most;
    }

    static void Shoot(InstanceSessionPoe2 s, byte slot, int monster, double at, double until)
    {
        var c = s.MonsterCell(monster, at);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(slot), s.MonsterId(monster), c.X, c.Y), at);
        s.Handle(Release, at + 0.02);
        for (double t = at + 0.03; t < until; t += Frame) s.Tick(t);
    }

    // "Fragments to be ejected with highly variable angle and speed to spread over a wider area": evenly 1 to 35 cells without it, with it 1 and
    // a normal distribution round 0.71 x 89 with a deviation of 89 / 3.
    [Fact]
    public void Scattered_Fragments_fly_far_and_unevenly()
    {
        if (!HitSupports) return;
        double[] Far(string? support)
        {
            var far = new List<double>();
            for (int seed = 0; seed < 25; seed++)
            {
                var s = Equipped("Escape Shot", support, [], Still(230, 200, Many));
                s.DebuffRandom = new Random(seed);
                (int X, int Y) from = (200, 200);       // the arrow strikes where the player stood
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1);
                s.Handle(Release, 1.02);
                for (double t = 1.03; t < 3 && s.WaitingFragments == 0; t += Frame) s.Tick(t);
                foreach (object group in (System.Collections.IEnumerable)Hidden(s, "_fragments")!)
                    far.AddRange(((List<(int X, int Y)>)Member(group, "Cells")).Select(c => Math.Sqrt((c.X - from.X) * (c.X - from.X) + (c.Y - from.Y) * (c.Y - from.Y))));
            }
            return [.. far];
        }
        var (plain, with) = (Far(null), Far("Scattered Fragments"));
        double Spread(double[] v) => Math.Sqrt(v.Average(x => (x - v.Average()) * (x - v.Average())));
        output.WriteLine($"{plain.Length}: {plain.Min():0} to {plain.Max():0}, {plain.Average():0.0} +- {Spread(plain):0.0} -> {with.Length}: {with.Min():0} to {with.Max():0}, {with.Average():0.0} +- {Spread(with):0.0}");
        Assert.True(plain.Length >= 75);
        Assert.Equal(plain.Length, with.Length);
        Assert.InRange(plain.Max(), 25, 40);
        Assert.InRange(with.Average(), 63.9 - 9, 63.9 + 9);
        Assert.InRange(Spread(with), 29.7 - 7, 29.7 + 7);
        Assert.True(with.Max() > 90);                    // the distribution has no bound
        SupportProof.Of("Scattered Fragments", "skill_fragments_use_normal_distribution", "skill_fragment_min_firing_distance_override", "skill_fragment_max_firing_distance_override");
    }

    // "Apply a Poison coating to Projectiles fired by you ... that pass through the cloud. Coated Projectiles Poison on Hit", with 15% more effect.
    [Fact]
    public void Toxic_Residue_coats_the_projectiles_that_pass_the_cloud()
    {
        if (!HitSupports) return;
        // The cloud stands round the first, beside the way; the second is behind it, the third on the other side of the player.
        double On(string? support, int target, double at, bool poisons = false)
        {
            var s = Equipped("Gas Arrow", support, ["Lightning Arrow"], Still(228, 209, Many), Still(262, 200, Many), Still(160, 200, Many));
            if (poisons) s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
            Shoot(s, 0, 0, 1, 2.5);
            Assert.NotEmpty(s.GasClouds(2.5));
            for (double t = 2.5; t < at; t += Frame) s.Tick(t);
            Assert.Equal(0, Poison(s, target, at));
            Shoot(s, 1, target, at, at + 1.5);
            return Poison(s, target, at + 1.5);
        }
        double coated = On("Toxic Residue", 1, 2.6), always = On(null, 1, 2.6, poisons: true);
        output.WriteLine($"{always:0.00} -> {coated:0.00}");
        Assert.True(always > 0);
        Assert.Equal(always * 1.15, coated, always * 0.01);
        Assert.Equal(0, On(null, 1, 2.6));
        Assert.Equal(0, On("Toxic Residue", 2, 2.6));    // it passed no cloud
        Assert.Equal(0, On("Toxic Residue", 1, 30));     // the cloud is gone
        SupportProof.Of("Toxic Residue", "support_poison_gas_clouds_applies_residue_to_projectile", "support_toxic_residue_poison_effect_+%_final");
    }

    // The stronger poison is the coated projectile's: the cloud bites as it does without the support.
    [Fact]
    public void Toxic_Residue_leaves_the_clouds_own_poison_as_it_is()
    {
        if (!HitSupports) return;
        int Bitten(string? support)
        {
            var s = Equipped("Gas Arrow", support, [], Still(228, 209, Many));
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1000;
            Shoot(s, 0, 0, 1, 2.5);
            int before = s.MonsterLife(0);
            for (double t = 2.5; t < 4; t += Frame) s.Tick(t);
            return before - s.MonsterLife(0);
        }
        int plain = Bitten(null);
        Assert.True(plain > 100);
        Assert.InRange(Bitten("Toxic Residue"), plain - 2, plain + 2);
    }

    // "... or your Allies": a minion's shot from one side of the cloud to the other, and one beside it.
    [Fact]
    public void Toxic_Residue_coats_an_allys_shot()
    {
        if (!HitSupports) return;
        var s = Equipped("Gas Arrow", "Toxic Residue", ["Skeletal Sniper"], Still(222, 200, Many), Still(262, 200, Many));
        s.BonusSpirit = 2000;
        Shoot(s, 0, 0, 1, 2.5);
        var minion = ((System.Collections.IEnumerable)Hidden(s, "_minions")!).Cast<object>().FirstOrDefault(m => (bool)Member(m, "Ranged"));
        Assert.NotNull(minion);
        Assert.Equal(15, WornStats.Call(s, "ShotCoat", minion, (205, 200), (262, 200), 2.5));
        Assert.Null(WornStats.Call(s, "ShotCoat", minion, (205, 260), (262, 260), 2.5));
        int Poisoned(int? coat)
        {
            WornStats.Set(s, "_coat", coat!);
            _ = ((List<byte[]>)WornStats.Call(s, "AllyAilments", minion, 1, new DamagePoe2(1000, 0, 0, 0, 0), new DamagePoe2(1000, 0, 0, 0, 0), 2.5)!).Count;
            WornStats.Set(s, "_coat", null!);
            return (int)Math.Round(Poison(s, 1, 2.6));
        }
        Assert.Equal(0, Poisoned(null));
        Assert.Equal((int)Math.Round(1000 * Poe2AilmentConstants.PoisonPercentPerMinute / 100 / 60 * 1.15), Poisoned(15));
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("Morgana's Tempest", 230)]
    [InlineData("Advancing Storm", 230)]
    public void Morganas_Tempest_lets_Mana_Tempest_be_aimed(string? support, int x)
    {
        if (!HitSupports) return;
        var s = Equipped("Mana Tempest", support, [], Still(260, 200, Many));
        s.Handle(PresetWorldPoe2.UseAt(First, 30, 0), 1);
        s.Handle(Release, 1.02);
        for (double t = 1.03; t < 4 && Hidden(s, "_tempest") is null; t += Frame) s.Tick(t);
        Assert.Equal((x, 200), ((int, int))Member(Hidden(s, "_tempest")!, "Centre"));
        if (support is not null) SupportProof.Of(support, "self_targeted_storm_skills_target_a_location_instead");
    }

    // The charge's two steps, and the end's first: each a shockwave.
    [Fact]
    public void Stomping_Ground_shakes_with_each_step_of_Gathering_Storm()
    {
        if (!HitSupports || !PresetWorldPoe2.Clips.HasSteps) return;
        List<double> Hits(string? support, double held)
        {
            var s = Equipped("Gathering Storm", support, [], Still(190, 212, Many));
            s.PlayerClips = PresetWorldPoe2.Clips;
            var at = new List<double>();
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(First, 60, 0), 1);
            for (double t = 1.01; t < 6; t += 0.01)
            {
                if (t >= held && t - 0.01 < held) s.Handle(Release, t);
                s.Tick(t);
                if (s.MonsterLife(0) < life) at.Add(t);
                life = s.MonsterLife(0);
            }
            return at;
        }
        var none = Hits(null, 3);
        var (whole, cut) = (Hits("Stomping Ground", 3), Hits("Stomping Ground", 1.02));
        output.WriteLine($"{string.Join(" ", none)} : {string.Join(" ", whole.Select(t => t.ToString("0.00")))} / {string.Join(" ", cut.Select(t => t.ToString("0.00")))}");
        Assert.Single(none);                             // the dash passes it too
        Assert.Equal([1.21, 1.49, 3.21, 3.44], whole.Select(t => Math.Round(t, 2)));      // two steps of the charge, one of the end before the dash
        Assert.Equal(1.21, cut[0], 0.02);
        Assert.DoesNotContain(cut, t => Math.Abs(t - 1.49) < 0.03);       // let go before the second step
    }

    // What its Decay is for: Soul Extraction takes it away and deals more.
    [Fact]
    public void Decaying_Hex_feeds_Soul_Extraction()
    {
        if (!HitSupports) return;
        (double Decay, int Taken) Of(string? support)
        {
            var s = Equipped("Enfeeble", support, ["Soul Extraction"], Still(220, 200, Many));
            s.Handle(PresetWorldPoe2.UseAt(First, 20, 0), 0.7);
            s.Handle(Release, 0.72);
            for (double t = 0.73; t < 9.5; t += Frame) s.Tick(t);
            double there = s.MonsterDecay(0);
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 220, 200), 9.5);
            for (double t = 9.5; t < 11.5; t += Frame) s.Tick(t);
            return (there - s.MonsterDecay(0), life - s.MonsterLife(0));
        }
        var (plain, with) = (Of(null), Of("Decaying Hex"));
        output.WriteLine($"{plain} {with}");
        Assert.Equal(0, plain.Decay);
        Assert.True(with.Decay > 0 && plain.Taken > 0);
        Assert.True(with.Taken > plain.Taken * 1.5);
    }
}
