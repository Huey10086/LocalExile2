using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The supports of the Deadeye preset (Data/Presets/lightning-deadeye.json) whose effect is not a plain amount, each in a
// fight with and without it. Deliberation's slower walk is in DeadeyeSkillsPoe2Tests: the client walks by the skill's record.
public class SupportDeadeyePoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Maim_slows_what_the_attack_hits()
    {
        if (!HitSupports) return;
        double Slow(string? support) { var s = Equipped("Mace Strike", support, []); Hit(s, 0.5); return s.MonsterMaimed(0, 2.5); }
        Assert.Equal(1, Slow(null), 3);
        Assert.Equal(0.7, Slow("Maim"), 3);
        SupportProof.Of("Maim", "maim_on_hit_%");
    }

    [Fact]
    public void Knockback_pushes_what_the_skill_hits_forty_percent_farther()
    {
        if (!HitSupports) return;
        double Pushed(string? support)
        {
            var s = Equipped("Mace Strike", support, []);
            var from = s.MonsterCell(0, 0.5);
            Hit(s, 0.5);
            To(s, 3.6, 4.6);
            var to = s.MonsterCell(0, 4.6);
            return Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
        }
        Assert.Equal(0, Pushed(null), 1);
        Assert.InRange(Pushed("Knockback"), Poe2Knockback.Cells(40) - 1.5, Poe2Knockback.Cells(40) + 1.5);
        SupportProof.Of("Knockback", "global_knockback", "support_arms_length_knockback_distance_+%_final");
    }

    // The support's 40 % more and the player's increase: 5.6 cells become 8.4 with 50.
    [Fact]
    public void An_increased_knockback_distance_pushes_farther()
    {
        if (!HitSupports) return;
        double Pushed(int value)
        {
            var s = Equipped("Mace Strike", "Knockback", []);
            s.BonusPlayerStats["knockback_distance_+%"] = value;
            var from = s.MonsterCell(0, 0.5);
            Hit(s, 0.5);
            To(s, 3.6, 4.6);
            var to = s.MonsterCell(0, 4.6);
            return Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
        }
        foreach (int value in new[] { 50, 150 })
            Assert.InRange(Pushed(value), Poe2Knockback.Cells((int)(140 * (1 + value / 100.0)) - 100) - 1.5, Poe2Knockback.Cells((int)(140 * (1 + value / 100.0)) - 100) + 1.5);
    }

    [Theory]
    [InlineData("Ice Nova", "Elemental Focus")]
    [InlineData("Ice Shot", "Elemental Confluence")]
    public void A_support_leaves_no_elemental_ailment(string skill, string name)
    {
        if (!HitSupports) return;
        bool Chilled(string? support, int life)
        {
            var s = Equipped(skill, support, [], Still(205, 200, life));
            Hit(s, 0.5);
            return s.MonsterLife(0) > 0 && s.BuffsOn(s.MonsterId(0)).Any(b => b.Contains("chill", StringComparison.OrdinalIgnoreCase) || b.Contains("freez", StringComparison.OrdinalIgnoreCase));
        }
        int middling = Enumerable.Range(1, 60).Select(k => k * (skill == "Ice Nova" ? 1_000 : 100)).FirstOrDefault(l => Chilled(null, l));
        Assert.NotEqual(0, middling);
        Assert.False(Chilled(name, middling));
        SupportProof.Of(name, "cannot_inflict_elemental_ailments");
    }

    [Theory]
    [InlineData("Living Lightning I")]
    [InlineData("Living Lightning II")]
    public void Living_Lightning_comes_with_a_lightning_hit(string support)
    {
        if (!HitSupports) return;
        int Summoned(string? with, string skill = "Arc")
        {
            var s = Equipped(skill, with, []);
            Hit(s, 0.5);
            To(s, 3.6, 4);
            return s.MinionIds.Count(id => s.MinionVariety(id) == InstanceSessionPoe2.LivingLightningVariety);
        }
        Assert.Equal(0, Summoned(null));
        Assert.True(Summoned(support) > 0);
        Assert.Equal(0, Summoned(support, "Ice Nova"));   // no lightning damage
        SupportProof.Of(support, "supported_skill_triggers_living_lightning_on_dealing_lightning_damage");
    }

    // GrantedEffects 9352 to 9355: an attack's lightning throws an attack with the weapon, a spell's a spell of its own damage. The spell's row
    // has its 9 % in the column of the attacks' critical chance alone, which the client gives no spell (1.0.1: 0x1421d8453, 0x1421d846d).
    [Theory]
    [InlineData("Living Lightning I", "LivingLightningZapSpell")]
    [InlineData("Living Lightning II", "LivingLightningZapSpellTwo")]
    public void A_spells_Living_Lightning_throws_a_spell_with_its_own_damage(string support, string bolt)
    {
        if (!HitSupports) return;
        (int Least, int Most) own = Effect(bolt).At(20)!.Combat!.Sets![0].Damage["lightning"];
        Assert.Equal((3, 58), own);
        foreach (var (chance, range, damage) in new[] { ("never", "low", own.Least), ("never", "high", own.Most), ("sure", "high", own.Most) })
        {
            var s = Equipped("Arc:20", support, [], Still(205, 200, Many), Still(209, 200, Many), Still(213, 200, Many), Still(217, 200, Many), Still(221, 200, Many));
            Assert.True(s.Arrange("dice", 0.4, chance, range).Result.Ok);
            List<(double At, string By, uint On, int Lost)> hits = [];
            List<string> criticals = [];
            double now = 0.5;
            string part = "";
            s.MonsterTrace = l =>
            {
                var w = l.Split(' ');
                if (w[0] == "lab-part") part = w[^1];
                if (w[0] != "lab-hit" || !w[3].StartsWith("LivingLightning", StringComparison.Ordinal)) return;
                var life = w[^1].Split("->");
                hits.Add((now, w[3], uint.Parse(w[1]), int.Parse(life[0]) - int.Parse(life[1])));
                criticals.Add(part);
            };
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), now);
            s.Handle(Release, 0.52);
            HashSet<uint> made = [];
            for (now = 0.53; now < 12; now += Frame) { s.Tick(now); made.UnionWith(s.MinionIds.Where(id => s.MinionVariety(id) == InstanceSessionPoe2.LivingLightningVariety)); }
            Assert.NotEmpty(hits);
            Assert.All(hits, h => Assert.Equal(bolt, h.By));
            if (chance == "never") Assert.All(hits, h => Assert.Equal(damage, h.Lost));      // else shocked targets take more
            Assert.All(criticals, c => Assert.Equal("0", c));
            // Three bolts each, a target and three more; its own hits call no further one.
            Assert.True(made.Count * 3 * 4 == hits.Count, $"{range}: {made.Count} out; {string.Join(" ", hits.Select(h => $"{h.At:0.00}:{h.On}:{h.Lost}"))}");
        }
    }

    // An arrow at the first monster, two more where a fork's arrows go: what each lost.
    static int[] ForkFight(string skill, string? support)
    {
        var s = Equipped(skill, support, [], Still(215, 200, Many), Still(227, 212, Many), Still(227, 188, Many));
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 215, 200), 0.5);
        s.Handle(Release, 0.52);
        var lost = new int[3];
        for (double t = 0.53; t < 3 && lost.Any(l => l == 0); t += Frame)
        {
            s.Tick(t);
            for (int i = 0; i < 3; i++) if (lost[i] == 0) lost[i] = Many - s.MonsterLife(i);
        }
        return lost;
    }

    [Theory]
    [InlineData("Snipe")]
    [InlineData("Ice Shot")]
    [InlineData("Essence Drain")]
    public void Fork_makes_two_projectiles_of_one_with_less_damage(string skill)
    {
        if (!HitSupports) return;
        var (plain, forked) = (ForkFight(skill, null), ForkFight(skill, "Fork"));
        Assert.True(plain[0] > 0);
        Assert.Equal((0, 0), (plain[1], plain[2]));
        Assert.Equal(plain[0], forked[0]);
        Assert.Equal(0.7, forked[1] / (double)forked[0], 2);
        Assert.Equal(0.7, forked[2] / (double)forked[0], 2);
        SupportProof.Of("Fork", "projectiles_fork", "support_fork_forked_projectile_damage_+%_final");
    }

    [Theory]
    [InlineData("Lightning Arrow", "Multishot I", 2)]
    [InlineData("Lightning Arrow", "Multishot II", 2)]
    [InlineData("Lightning Rod", "Multishot II", 2)]
    [InlineData("Electrocuting Arrow", "Multishot II", 2)]
    public void Multishot_fires_more_projectiles(string skill, string support, int more)
    {
        if (!HitSupports) return;
        int Fired(string? with)
        {
            var s = Equipped(skill, with, [], Still(300, 300, Many));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 60, 0), 0.5);
            s.Handle(Release, 0.52);
            int most = 0;
            for (double t = 0.53; t < 2.5; t += Frame)
            {
                s.Tick(t);
                // In flight, or on their way to where they come down.
                most = Math.Max(most, ((System.Collections.ICollection)Hidden(s, "_skillProjectiles")!).Count);
                most = Math.Max(most, ((System.Collections.IEnumerable)Hidden(s, "_skillHits")!).Cast<object>().Select(h => h.GetType().GetProperty("Centre")!.GetValue(h)).Distinct().Count());
            }
            return most;
        }
        int plain = Fired(null);
        Assert.True(plain > 0);
        Assert.Equal(plain + more, Fired(support));
        SupportProof.Of(support, "number_of_additional_projectiles");
    }

    [Fact]
    public void Eternal_Mark_outlives_its_first_activation()
    {
        if (!HitSupports) return;
        bool Left(string? support)
        {
            var s = Equipped("Voltaic Mark", support, [], Still(225, 200, Many));
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 225, 200), 0.5);
            To(s, 0.5, 2);
            Assert.Contains("VoltaicMarkPlayer", s.MonsterDebuffs(0, 2));
            WornStats.Call(s, "OnElectrocuted", 0, 2.0);   // what activates it
            Assert.Contains("voltaic_mark_damage_buff", s.BuffsOn(s.PlayerId));
            bool left = s.MonsterDebuffs(0, 2).Contains("VoltaicMarkPlayer");
            WornStats.Call(s, "OnElectrocuted", 0, 2.5);
            Assert.DoesNotContain("VoltaicMarkPlayer", s.MonsterDebuffs(0, 2.5));   // only the first time
            return left;
        }
        Assert.False(Left(null));
        Assert.True(Left("Eternal Mark"));
        SupportProof.Of("Eternal Mark", "marks_avoid_consumption_when_first_activated");
    }
}
