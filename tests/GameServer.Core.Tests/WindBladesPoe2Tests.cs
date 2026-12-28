using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Wind Blades, Dismember I and II, Sharpened Blades (InstanceSessionPoe2.WindBlades.cs).
public class WindBladesPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    static string Sword => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 3 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    // Rapid Assault or the like with a bladed weapon, its first support Wind Blades, the second under test.
    static InstanceSessionPoe2 Bladed(string[] supports, Poe2Monster[] monsters, int level = 20)
    {
        List<SavedGem> gems = [new(GemNamed("Earthrend").Hash, level, 0), .. supports.Select((s, k) => new SavedGem(GemNamed(s).Hash, 1, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Earthrend")), gems, monsters, new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        s.Arrange("wear", 0.01, Sword);
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        return s;
    }

    static void Cut(InstanceSessionPoe2 s, int i, int physical, double at) =>
        WornStats.Call(s, "InflictWindBlades", i, (double)physical, First, s.GemModifiers(First), at, 0);

    [Fact]
    public void Wind_Blades_store_a_fifth_of_the_physical_hit_and_strike_two_seconds_after_the_last()
    {
        if (!HitSupports) return;
        var s = Bladed(["Wind Blades"], [Still(215, 200, Many)]);
        UseFirst(s, 1, 1.9);
        int hit = Many - s.MonsterLife(0);
        var stored = s.MonsterWindBlades(0);
        Assert.True(hit > 0);
        Assert.NotEmpty(stored);
        Assert.All(stored, b => Assert.True(b > 0));
        Assert.Empty(Bladed([], [Still(215, 200, Many)]).MonsterWindBlades(0));

        var t = Bladed(["Wind Blades"], [Still(215, 200, Many)]);
        for (int k = 0; k < 12; k++) Cut(t, 0, 1000, 1 + 0.1 * k);
        Assert.Equal(Enumerable.Repeat(200.0, 10), t.MonsterWindBlades(0));        // "A maximum of 10"
        Cut(t, 0, 5000, 2.2);
        Assert.Equal(1000.0, t.MonsterWindBlades(0).Max());
        int had = t.MonsterLife(0);
        To(t, 2.21, 4.1);
        Assert.Equal(had, t.MonsterLife(0));                                       // the last one reset the delay
        // One after another, 130 ms apart, each against the armour by itself.
        List<(double At, int Lost)> strikes = [];
        for (double at = 4.11, left = had; at < 6; at += 0.01)
        {
            t.Tick(at);
            if (t.MonsterLife(0) is var now && now != left) (strikes, left) = ([.. strikes, (at, (int)left - now)], now);
        }
        Assert.Equal(10, strikes.Count);
        Assert.InRange(strikes[9].At - strikes[0].At, 9 * 0.13 - 0.0101, 9 * 0.13 + 0.0101);
        double Taken(double stored) => (double)WornStats.Call(t, "PhysicalHitTaken", 0, stored, 4.2)!;
        Assert.All(strikes.Take(9), b => Assert.Equal(Taken(200), b.Lost, 0.51));
        Assert.Equal(Taken(1000), strikes[9].Lost, 0.51);
        Assert.Empty(t.MonsterWindBlades(0));
        SupportProof.Of("Wind Blades", "apply_x_wind_blade_stacks_on_hit");
    }

    [Theory]
    [InlineData("Dismember I", MonsterRarity.Normal, 1)]
    [InlineData("Dismember I", MonsterRarity.Magic, 2)]
    [InlineData("Dismember I", MonsterRarity.Rare, 3)]
    [InlineData("Dismember I", MonsterRarity.Unique, 4)]
    [InlineData("Dismember II", MonsterRarity.Normal, 1)]
    public void Dismember_carves_flesh_from_the_dismembered(string support, MonsterRarity rarity, int chunks)
    {
        if (!HitSupports) return;
        int Fight(string? with)
        {
            var s = Bladed(with is null ? ["Wind Blades"] : ["Wind Blades", with], [Still(215, 200, 100, rarity), Still(215, 201, Many)]);
            s.TriggerRandom = new Middle(0.5);                                    // the second level's 10 % for each blade not
            Cut(s, 0, 100_000, 1);
            To(s, 1.01, 2.9);
            Assert.True(s.MonsterLife(0) > 0);
            To(s, 2.9, 3.2);
            Assert.Equal(0, s.MonsterLife(0));
            return s.FragmentsWaiting.Count(f => f.Effect == "TriggeredSupportDismemberPlayer");
        }
        Assert.Equal(0, Fight(null));
        Assert.Equal(chunks, Fight(support));
        SupportProof.Of("Dismember I", "support_%_chance_trigger_flesh_chunks_on_slice");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Flesh_chunks_deal_their_share_of_the_weapons_damage_after_a_second_and_a_half(int level)
    {
        if (!HitSupports) return;
        // As many monsters as fill the ground round the dismembered, so that the one chunk lands on some.
        Poe2Monster[] foes = [Still(215, 200, 100), .. Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(y => Still(215 + 10 * x, 200 + 10 * y, Many)))];
        int[] Fight(string? with)
        {
            var s = Bladed(with is null ? ["Wind Blades"] : ["Wind Blades", with], foes, level);
            Cut(s, 0, 100_000, 1);
            To(s, 1.01, 4.4);
            Assert.Equal(0, s.MonsterLife(0));
            var early = Losses(s, foes.Length).Skip(1).ToArray();
            Assert.All(early, l => Assert.Equal(0, l));
            To(s, 4.4, 5);
            return [.. Losses(s, foes.Length).Skip(1)];
        }
        Assert.All(Fight(null), l => Assert.Equal(0, l));
        var lost = Fight("Dismember I").Where(l => l > 0).ToList();
        Assert.NotEmpty(lost);
        var plain = Bladed([], [Still(215, 200, Many)], level);
        UseFirst(plain, 1, 1.4);
        double strike = (Many - plain.MonsterLife(0)) / Share(GemNamed("Earthrend"), level);
        output.WriteLine($"{lost[0]}, a whole weapon hit {strike}");
        Assert.All(lost, l => Assert.InRange(l / strike, Share(Effect("TriggeredSupportDismemberPlayer"), level) * 0.9, Share(Effect("TriggeredSupportDismemberPlayer"), level) * 1.1));
    }

    [Fact]
    public void Dismember_II_also_carves_from_an_activating_blade()
    {
        if (!HitSupports) return;
        int Fight(string with)
        {
            var s = Bladed(["Wind Blades", with], [Still(215, 200, Many)]);
            s.TriggerRandom = new Middle(0.0001);
            Cut(s, 0, 100, 1);
            To(s, 1.01, 3.2);
            int before = s.MonsterLife(0);
            To(s, 3.2, 6);
            return before - s.MonsterLife(0);
        }
        Assert.Equal(0, Fight("Dismember I"));
        Assert.True(Fight("Dismember II") > 0);
        SupportProof.Of("Dismember II", "support_%_chance_trigger_flesh_chunks_on_slice", "support_%_chance_trigger_flesh_chunks_on_windblade_stack_hit");
    }

    [Fact]
    public void Sharpened_Blades_gains_physical_damage_for_each_dismembered_up_to_three()
    {
        if (!HitSupports) return;
        List<int> Fight(string[] supports)
        {
            var s = Bladed(supports, [.. Enumerable.Range(0, 4).Select(k => Still(215 + 5 * k, 200, 100))]);
            List<int> gain = [];
            for (int k = 0; k < 4; k++)
            {
                Cut(s, k, 100_000, 1 + 2.2 * k);
                To(s, 1.01 + 2.2 * k, 3.15 + 2.2 * k);
                Assert.Equal(0, s.MonsterLife(k));
                gain.Add(s.CombatStats(3.15 + 2.2 * k).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical"));
            }
            To(s, 9.75, 18);
            gain.Add(s.CombatStats(18).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical"));
            return gain;
        }
        Assert.Equal([0, 0, 0, 0, 0], Fight(["Wind Blades"]));
        Assert.Equal([10, 20, 30, 30, 0], Fight(["Wind Blades", "Sharpened Blades"]));       // 8 s
        SupportProof.Of("Sharpened Blades", "sharpened_blades_gain_%_of_damage_as_physical_on_slicing", "sharpened_blades_duration_ms", "sharpened_blades_max_stacks");
    }
}
