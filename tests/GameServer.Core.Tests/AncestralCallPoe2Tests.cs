using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ancestral Call: "Supported Skills are Ancestrally Boosted once every {0} seconds" (InstanceSessionPoe2.BaseImplicits.cs).</summary>
public class AncestralCallPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    [Theory]
    [InlineData(null, 0)]
    [InlineData("SupportAncestralCallPlayer", 5)]
    [InlineData("SupportAncestralCallPlayerTwo", 3)]
    public void Two_spirits_echo_the_strike_once_every_few_seconds(string? support, double every)
    {
        if (!Ready) return;
        // Out of the strike's own reach, within the spirits'.
        var s = Supported(["BoneshatterPlayer"], support, 1, 1, Still(204, 200), Still(204, 220), Still(204, 180), Still(204, 224));
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.5);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));   // each hit rolls its damage by itself
        double boosted = double.NaN;
        for (double t = 1; t < 12; t += 1.6)
        {
            int[] had = [.. Enumerable.Range(0, 4).Select(i => (int)s.MonsterLife(i))];
            Use(s, t, t + 1.5, target: 0);
            int[] lost = [.. Enumerable.Range(0, 4).Select(i => had[i] - (int)s.MonsterLife(i))];
            bool now = support is not null && !(t < boosted + every);
            if (now) boosted = t;
            Assert.True(lost[0] > 0, $"{t}");
            Assert.True(lost[3] == 0, "a third spirit");
            foreach (int i in new[] { 1, 2 })
                if (now) Assert.InRange(lost[i] / (double)lost[0], 0.45, 0.55);
                else Assert.Equal(0, lost[i]);
        }
        if (support is not null) SupportProof.Of(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == support).Name, "ancestral_call_spirit_strike_interval_ms", "support_ancestral_call_strike_is_ancestral_boosted");
    }

    // Skill type CannotSpiritStrike, which Ancestral Call excludes. Another boost (Ancestral Cry's "next Attack") takes them all.
    [Theory]
    [InlineData("BoneshatterPlayer", true)]
    [InlineData("SiphoningStrikePlayer", false)]
    [InlineData("BloodHuntPlayer", false)]
    [InlineData("ElementalSiphonPlayer", false)]
    [InlineData("TasaliosChargePlayer", false)]
    [InlineData("SkewerPlayer", false)]
    public void No_spirit_echoes_a_skill_that_cannot_spirit_strike(string skill, bool echoed)
    {
        if (!Ready) return;
        Assert.Equal(!echoed, Gem(skill).Is("CannotSpiritStrike"));
        var s = InFight(skill, 1, 1, Still(204, 200), Still(204, 220), Still(204, 180));
        WornStats.Set(s, "_nextBoostedUntil", 100.0);
        Use(s, 1, 3, target: 0);
        int[] lost = [.. Enumerable.Range(0, 3).Select(i => Many - (int)s.MonsterLife(i))];
        Assert.True(lost[0] > 0 && (lost[1] > 0, lost[2] > 0) == (echoed, echoed), string.Join(",", lost));
    }

    // Ancestral Cry's own spirits, which strike the same enemy.
    [Theory]
    [InlineData("BoneshatterPlayer", 3)]
    [InlineData("SiphoningStrikePlayer", 1)]
    [InlineData("SkewerPlayer", 1)]
    public void Nor_do_those_of_Ancestral_Cry(string skill, int hits)
    {
        if (!Ready) return;
        var s = InFight([skill, "AncestralCryPlayer"], 1, 1, Still(204, 200));
        s.FillGlory(1);
        Use(s, 1, 4, skill: InstanceGemsPoe2.GemSkillId(1));
        Assert.True(s.KaomUntil(4) > 4, "she does not embody Kaom");
        int before = (int)s.MonsterLife(0), landed = 0;
        s.MonsterTrace = l => { if (l.StartsWith("lab-hit ") && l.Contains($" by {skill} ")) landed++; };
        Use(s, 4, 6, target: 0);
        Assert.True(landed == hits && s.MonsterLife(0) < before, $"{landed} hits");
    }

    // Ancestral Crescendo: the final strike of the sequence has the two spirits, no other strike of it.
    [Theory]
    [InlineData(null)]
    [InlineData("SupportCrescendoPlayerThree")]
    public void Ancestral_Crescendo_boosts_the_final_strike_alone(string? support)
    {
        if (!Ready) return;
        var s = Supported(["IceStrikePlayer"], support, 1, 1, Still(204, 200), Still(204, 225), Still(204, 175));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.5);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        double t = 1;
        var seen = new List<(int Part, bool Echoed)>();
        for (int k = 0; k < 9; k++)
        {
            int[] had = [.. Enumerable.Range(0, 3).Select(i => (int)s.MonsterLife(i))];
            var c = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), c.X, c.Y), t);
            var (_, part, end) = (((uint, int, double)?)Field(s, "_comboStrike"))!.Value;
            s.Handle(Release, t + 0.005);
            for (double at = t + 0.01; at < end; at += 0.005) s.Tick(at);
            t = end + 0.01;
            s.Tick(t);
            Assert.True(s.MonsterLife(0) < had[0], $"{k}");
            bool one = s.MonsterLife(1) < had[1], two = s.MonsterLife(2) < had[2];
            Assert.Equal(one, two);
            seen.Add((part, one));
        }
        int last = seen.Max(x => x.Part);
        Assert.True(last > 0);
        Assert.All(seen, x => Assert.Equal(support is not null && x.Part == last, x.Echoed));
        if (support is not null) SupportProof.Of("Ancestral Crescendo", "final_strike_is_ancestrally_boosted");
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("SupportAncestralCallPlayerTwo", 3)]
    public void A_boosted_Tempest_Bell_comes_with_two_more(string? support, int bells)
    {
        if (!Ready) return;
        var s = Supported(["TempestBellPlayer"], support, 20, 1, Still(210, 200));
        s.BonusPlayerStats["bell_limit_+"] = 2;
        GiveCombo(s, SkillAt(0), 4, 0.9);
        Use(s, 1, 3);
        Assert.Equal(bells, s.StandingObjects.Count(o => o.Bell));
    }
}
