using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Primal Strikes (InstanceSessionPoe2.StagStrikes.cs): its three attacks, the stags, the shock and the Exposure.</summary>
public class SkillsEastStagStrikesPoe2Tests
{
    const string Primal = "PrimalStrikesPlayer";

    static double PartEnd(InstanceSessionPoe2 s) => (((uint, int, double End)?)Field(s, "_comboStrike"))!.Value.End;

    /// <summary>The sequence up to a part (0 to 2) on monster 0, which is shocked for that part when asked to be; the losses
    /// from the part's use on, and when its own hit landed.</summary>
    internal static (List<Loss> Lost, double Hit) Part(InstanceSessionPoe2 s, int part, bool shocked, int monsters, Action? before = null)
    {
        double t = 1;
        var lost = new List<Loss>();
        for (int k = 0; k <= part; k++)
        {
            var c = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), c.X, c.Y), t);
            s.Handle(Convert.FromHexString("01AC00"), t);
            Assert.Equal(k, s.ComboPart);
            if (k == part) { if (shocked) Shock(s, 0, t + 3); before?.Invoke(); }
            double end = k == part ? t + 3 : PartEnd(s) + 0.01;
            var lives = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
            for (; t < end; t += 0.005)
            {
                s.Tick(t);
                for (int i = 0; i < monsters; i++)
                    if ((int)s.MonsterLife(i) is var left && left != lives[i]) { if (k == part) lost.Add(new(t, i, lives[i] - left)); lives[i] = left; }
            }
        }
        return (lost, lost.First(l => l.Monster == 0).At);
    }

    static double Way(int cells) => InstanceSessionPoe2.StagSeconds * cells / InstanceSessionPoe2.AreaCells(86);

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(20, 0)]
    [InlineData(20, 1)]
    public void The_first_two_attacks_send_one_stag_from_a_shocked_enemy_and_refresh_its_shock(int level, int part)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Fight(int seed) => InFight(Primal, level, seed, Still(206, 200), Still(240, 200), Still(240, 230));
        Assert.DoesNotContain(Part(Fight(1), part, shocked: false, 3).Lost, l => l.Monster != 0);
        var s = Fight(1);
        var (lost, hit) = Part(s, part, shocked: true, 3);
        Assert.InRange(ShockUntil(s, 0) - hit, 7.9, 8.1);
        var far = Assert.Single(lost, l => l.Monster == 1);
        Assert.InRange(far.At - hit, Way(40) - 0.02, Way(40) + 0.03);
        Assert.DoesNotContain(lost, l => l.Monster == 2);                       // beside the one stag's way
        double ratio = Share(Primal, level, 3) / Share(Primal, level, 0);
        double stag = Mean(k => Part(Fight(k), part, true, 3).Lost.First(l => l.Monster == 1).Life), stab = Mean(k => Part(Fight(k), part, false, 3).Lost.First(l => l.Monster == 0).Life);
        Assert.InRange(stag / stab, ratio * 0.93, ratio * 1.07);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_third_attack_strikes_all_round_and_inflicts_Exposure(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Fight() => InFight(Primal, level, 1, Still(206, 200), Still(200, 208), Still(194, 203));   // the swipe is 359 degrees: none exactly behind
        Assert.DoesNotContain(Part(Fight(), 0, false, 3).Lost, l => l.Monster != 0);
        var s = Fight();
        var (lost, hit) = Part(s, 2, false, 3);
        Assert.Equal([0, 1, 2], lost.Select(l => l.Monster).Order());
        double share = Share(Primal, level, 2) / Share(Primal, level, 0);
        double third = Mean(k => Part(InFight(Primal, level, k, Still(206, 200)), 2, false, 1).Lost[0].Life), one = Mean(k => Part(InFight(Primal, level, k, Still(206, 200)), 0, false, 1).Lost[0].Life);
        Assert.InRange(third / one, share * 0.92, share * 1.08);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
        {
            Assert.Equal(Data(Primal, level, 2, "all_exposure_on_hit_magnitude"), s.MonsterExposure(1, type, hit + 3.9));
            Assert.Equal(0, s.MonsterExposure(1, type, hit + 4.1));
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void The_strike_that_beats_a_boss_neither_refreshes_his_shock_nor_exposes_him(int part, bool beaten)
    {
        if (!Ready) return;
        var s = BossBeatenPoe2Tests.Boss(InFight(Primal, 20, 1, Still(206, 200)), beaten: false);
        double hit = Part(s, part, shocked: part == 0, 1, () => { if (beaten) SetLife(s, 0, 5); }).Hit;
        bool laid = part == 0 ? ShockUntil(s, 0) - hit > 7.9 : s.MonsterExposure(0, Poe2DamageType.Fire, hit + 0.5) > 0;
        Assert.Equal((beaten, !beaten), (s.MonsterLife(0) == 1, laid));
    }

    // "chance on Consuming a Shock on an Enemy to reapply it".
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shock_consumed_by_the_strike_that_beats_a_boss_is_not_laid_on_him_again(bool beaten)
    {
        if (!Ready) return;
        var s = BossBeatenPoe2Tests.Boss(InFight(Primal, 20, 1, Still(206, 200)), beaten: false);
        s.BonusPlayerStats["reapply_enemy_shock_on_consuming_enemy_shock_chance_%"] = 100;
        double hit = Part(s, 2, true, 1, () => { Call(s, "ShockWith", 0, 0.2, 4.0, 0u, 1.0); if (beaten) SetLife(s, 0, 5); }).Hit;
        Assert.Equal((beaten, !beaten), (s.MonsterLife(0) == 1, ShockUntil(s, 0) - hit > 3.9));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_third_attack_consumes_shock_for_a_stampede_of_six(int level)
    {
        if (!Ready) return;
        // In the ways of the first pair, of the second and of the third; and one beyond them.
        InstanceSessionPoe2 Fight(int seed) => InFight(Primal, level, seed, Still(206, 200), Still(240, 200), Still(240, 235), Still(240, 262), Still(240, 275));
        Assert.DoesNotContain(Part(Fight(1), 2, false, 5).Lost, l => l.Monster != 0);
        var s = Fight(1);
        var (lost, hit) = Part(s, 2, true, 5);
        Assert.True(ShockUntil(s, 0) <= hit + 0.01);
        double At(int i) => Assert.Single(lost, l => l.Monster == i).At - hit;
        Assert.InRange(At(1), Way(40) - 0.02, Way(40) + 0.03);
        Assert.InRange(At(2), Way(40) + 0.13, Way(40) + 0.18);
        Assert.InRange(At(3), Way(40) + 0.28, Way(40) + 0.33);
        Assert.DoesNotContain(lost, l => l.Monster == 4);
        double ratio = 1.5 * Share(Primal, level, 3) / Share(Primal, level, 0);
        double stag = Mean(k => Part(Fight(k), 2, true, 5).Lost.First(l => l.Monster == 1).Life), stab = Mean(k => Part(Fight(k), 0, false, 5).Lost.First(l => l.Monster == 0).Life);
        Assert.InRange(stag / stab, ratio * 0.93, ratio * 1.07);
    }
}
