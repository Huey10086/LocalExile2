using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Supports that arm the player for the next spells, attacks or hits, and Subjugation (InstanceSessionPoe2.SupportCharges.cs).
public class SupportArmedUsesPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Charged Sparks", 1, 4)]
    [InlineData("Charged Sparks", 20, 9)]
    [InlineData("Polar Sparks", 1, 4)]
    [InlineData("Polar Sparks", 20, 9)]
    public void A_power_charge_makes_the_next_three_spells_trigger_sparks(string support, int level, int sparks)
    {
        if (!HitSupports) return;
        uint spell = InstanceGemsPoe2.GemSkillId(1);
        // One aimed at, and a ring for the sparks that wander.
        Poe2Monster[] foes = [Still(215, 200, Many), .. Enumerable.Range(0, 12).Select(k => Still((int)(200 + 25 * Math.Cos((k + 0.5) * Math.Tau / 12)), (int)(200 + 25 * Math.Sin((k + 0.5) * Math.Tau / 12)), Many))];
        (int Lost, List<int> Left, List<int> Flown) Fight(string? with, ChargeTypePoe2 type = ChargeTypePoe2.Power)
        {
            var s = Equipped($"Siphoning Strike:{level}", with, ["Frostbolt"], foes);
            Generate(s, type, 0.6);
            List<int> left = [s.ArmedUses.Spells], flown = [];
            for (int k = 0; k < 4; k++)
            {
                var before = s.LastSparks;
                double at = 1 + 3 * k;
                s.Handle(PresetWorldPoe2.UseOn(spell, s.MonsterId(0), 215, 200), at);
                s.Handle(Release, at + 0.02);
                To(s, at + 0.03, at + 2.9);
                left.Add(s.ArmedUses.Spells);
                flown.Add(ReferenceEquals(before, s.LastSparks) ? 0 : s.LastSparks.Count);
            }
            return (Losses(s, foes.Length).Sum(), left, flown);
        }
        var plain = Fight(null);
        var armed = Fight(support);
        output.WriteLine($"{plain.Lost} -> {armed.Lost}; left {string.Join(",", armed.Left)}; flown {string.Join(",", armed.Flown)}");
        Assert.Equal([0, 0, 0, 0, 0], plain.Left);
        Assert.Equal([3, 2, 1, 0, 0], armed.Left);
        Assert.Equal([sparks, sparks, sparks, 0], armed.Flown);
        Assert.True(armed.Lost > plain.Lost);
        Assert.Equal(0, Fight(support, ChargeTypePoe2.Frenzy).Left[0]);      // a Power Charge only
        SupportProof.Of(support, "support_on_power_charge_gain_next_X_spells_trigger_charged_spark_on_use");
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 6)]
    public void A_frenzy_charge_makes_the_next_attack_call_moonbeams(int level, int beams)
    {
        if (!HitSupports) return;
        // One beside the player, six round it, all within 6 metres; one 9 metres away.
        Poe2Monster[] foes = [Still(205, 200, Many), .. Enumerable.Range(0, 6).Select(k => Still((int)(200 + 46 * Math.Cos(k * Math.Tau / 6)), (int)(200 + 46 * Math.Sin(k * Math.Tau / 6)), Many)), Still(290, 200, Many)];
        (int[] Lost, int Left) Fight(string? with, int uses = 1, double apart = 1.5)
        {
            var s = Equipped($"Boneshatter:{level}", with, [], foes);
            for (int u = 0; u < uses; u++)
            {
                Generate(s, ChargeTypePoe2.Frenzy, 0.6 + u * apart);
                UseFirst(s, 1 + u * apart, 1 + (u + 1) * apart);
            }
            To(s, 1 + uses * apart, 5 + uses * apart);
            return (Losses(s, foes.Length), s.ArmedUses.Attacks);
        }
        var plain = Fight(null);
        var moon = Fight("Lunar Bombardment");
        output.WriteLine($"{string.Join(",", plain.Lost)} -> {string.Join(",", moon.Lost)}");
        var more = moon.Lost.Zip(plain.Lost, (m, p) => m - p).ToArray();
        Assert.Equal(beams, more.Count(m => m > 0));
        Assert.True(more[0] > 0);                                            // the one attacked
        Assert.Equal(0, more[7]);
        double beam = plain.Lost[0] * Share(Effect("TriggeredLunarBombardmentPlayer"), level) / Share(GemNamed("Boneshatter"), level);
        Assert.All(more.Where(m => m > 0), m => Assert.InRange(m / beam, 0.95, 1.05));
        Assert.Equal(0, moon.Left);
        Assert.Equal(1, Fight("Lunar Bombardment", 2, 1.2).Left);            // a cooldown of 2 s: the second stays
        Assert.Equal(0, Fight("Lunar Bombardment", 2, 2.5).Left);
        SupportProof.Of("Lunar Bombardment", "support_on_frenzy_charge_gain_next_X_attacks_trigger_empowered_moonbeam_on_use");
    }

    [Theory]
    [InlineData("Barbs I", 4)]
    [InlineData("Barbs II", 6)]
    public void Barbs_deals_the_thorns_damage_on_the_next_hits_after_a_retaliation(string support, int hits)
    {
        if (!HitSupports) return;
        int[] Fight(string? with, bool retaliate, bool thorns = true)
        {
            var s = Equipped("Mace Strike", with, [], Still(205, 200, Many), Still(205, 230, Many));
            s.HitStats = true;
            if (thorns) Tell(s, Thorns);
            if (retaliate) WornStats.Call(s, "Retaliate", 1, 0.6);
            var lost = new List<int>();
            for (int k = 0; k < hits + 1; k++)
            {
                int had = s.MonsterLife(0);
                UseFirst(s, 1 + 2 * k, 2.9 + 2 * k);
                lost.Add(had - s.MonsterLife(0));
            }
            return [.. lost];
        }
        var plain = Fight(null, true);
        var barbs = Fight(support, true);
        output.WriteLine($"{string.Join(",", plain)} -> {string.Join(",", barbs)}");
        Assert.All(barbs.Take(hits).Zip(plain), p => Assert.Equal(1000, p.First - p.Second));
        Assert.Equal(plain[hits], barbs[hits]);
        Assert.Equal(plain, Fight(support, false));
        Assert.Equal(Fight(null, true, thorns: false), Fight(support, true, thorns: false));
        SupportProof.Of(support, "deal_thorns_damage_on_hit_for_X_hits_after_thorns_trigger");
    }

    // The scene's blow is answered as a monster's own, and what the answer arms works on while nothing can hurt her.
    [Fact]
    public void A_blow_is_answered_with_Thorns_and_arms_Quill_Burst()
    {
        if (!HitSupports) return;
        var s = Equipped("Mace Strike", "Quill Burst", [], Still(205, 200, Many), Still(217, 200, Many));
        s.HitStats = true;
        Tell(s, Thorns);
        Assert.True(s.Arrange("life", 0.55, "on").Result.Ok);
        Assert.True(s.Arrange("hurt", 0.6, "10").Result.Ok);
        Assert.Equal(1000, Many - s.MonsterLife(0));
        int had = s.MonsterLife(1);
        UseFirst(s, 1, 2.9);
        Assert.InRange(had - s.MonsterLife(1), 1000, 1999);
    }

    [Fact]
    public void Quill_Burst_deals_the_thorns_damage_round_the_struck_target_three_times()
    {
        if (!HitSupports) return;
        (int[] Lost, List<int> Each) Fight(string? with, bool retaliate)
        {
            // 1.5 metres round the first: the second is within, the third is not.
            var s = Equipped("Mace Strike", with, [], Still(205, 200, Many), Still(217, 200, Many), Still(232, 200, Many));
            s.HitStats = true;
            Tell(s, Thorns);
            if (retaliate) WornStats.Call(s, "Retaliate", 2, 0.6);
            int far = s.MonsterLife(2);
            var each = new List<int>();
            for (int k = 0; k < 4; k++)
            {
                int had = s.MonsterLife(1);
                UseFirst(s, 1 + 2 * k, 2.9 + 2 * k);
                each.Add(had - s.MonsterLife(1));
            }
            return ([Many - s.MonsterLife(0), far - s.MonsterLife(2)], each);
        }
        var plain = Fight(null, true);
        var quill = Fight("Quill Burst", true);
        output.WriteLine($"{string.Join(",", plain.Each)} -> {string.Join(",", quill.Each)}");
        Assert.Equal([1000, 1000, 1000, 0], quill.Each.Zip(plain.Each, (q, p) => q - p));
        Assert.Equal(plain.Lost, quill.Lost);
        Assert.Equal(plain.Each, Fight("Quill Burst", false).Each);
        SupportProof.Of("Quill Burst", "trigger_spiked_gauntlets_for_X_hits_after_thorns_trigger");
    }

    [Theory]
    [InlineData(4_000, 8)]
    [InlineData(10_000, 20)]
    [InlineData(40_000, 50)]        // "up to a maximum of 50%"
    public void Subjugation_exposes_the_monsters_within_the_banner(int armour, int percent)
    {
        if (!HitSupports) return;
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public;
        InstanceSessionPoe2 Planted(string? with)
        {
            var s = Equipped("War Banner", with, [], Still(210, 200, Many), Still(200, 320, Many));
            Tell(s, ("base_physical_damage_reduction_rating", armour - (int)s.PlayerArmour(0.5)));
            object rule = ((IEnumerable)typeof(InstanceSessionPoe2).GetField("HandRules", Any)!.GetValue(null)!).Cast<object>().First();
            object glory = WornStats.Call(s, "HeldGlory", rule)!;
            glory.GetType().GetField("Amount", Any)?.SetValue(glory, 100.0);
            glory.GetType().GetProperty("Amount", Any)?.SetValue(glory, 100.0);
            WornStats.Call(s, "PlantBanner", rule, InstanceGemsPoe2.GemSkillId(0), 0.6);
            To(s, 0.61, 1);
            return s;
        }
        var plain = Planted(null);
        var with = Planted("Subjugation");
        output.WriteLine($"armour {with.PlayerArmour(1)}: {with.MonsterExposure(0, Poe2DamageType.Fire, 1)}");
        Assert.InRange(with.PlayerArmour(1), armour * 0.99, armour * 1.01);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
        {
            Assert.Equal(0, plain.MonsterExposure(0, type, 1));
            Assert.InRange(with.MonsterExposure(0, type, 1), percent - 1, percent);
            Assert.Equal(0, with.MonsterExposure(1, type, 1));               // outside
        }
        // Over a pause it is still known as the banner's own, and goes with the banner.
        var paused = Planted("Subjugation");
        PauseTimersPoe2Tests.Pause(paused, 1, 31);
        To(paused, 31.01, 31.2);
        Assert.InRange(paused.MonsterExposure(0, Poe2DamageType.Fire, paused.GameTime(31.2)), percent - 1, percent);
        WornStats.Set(paused, "_banner", null!);
        To(paused, 31.21, 31.4);
        Assert.Equal(0, paused.MonsterExposure(0, Poe2DamageType.Fire, paused.GameTime(31.4)));
        // The banner's end is the Exposure's.
        To(with, 1, 60);
        Assert.Equal(0, with.MonsterExposure(0, Poe2DamageType.Fire, 60));
        SupportProof.Of("Subjugation", "support_tempered_valour_banner_applies_%_elemental_exposure_per_1000_armour");
    }

    [Fact]
    public void The_supports_that_arm_take_the_skills_their_text_names()
    {
        if (!HitSupports) return;
        bool Takes(string skill, string support) => SupportsPoe2.Taken(GemNamed(skill), [(GemNamed(support), 1)]).Any();
        foreach (string s in new[] { "Charged Sparks", "Polar Sparks", "Lunar Bombardment" }) Assert.Equal((true, false), (Takes("Siphoning Strike", s), Takes("Mace Strike", s)));
        foreach (string s in new[] { "Barbs I", "Barbs II", "Quill Burst" }) Assert.Equal((true, false), (Takes("Mace Strike", s), Takes("Frostbolt", s)));
        Assert.Equal((true, false), (Takes("War Banner", "Subjugation"), Takes("Mace Strike", "Subjugation")));
    }
}
