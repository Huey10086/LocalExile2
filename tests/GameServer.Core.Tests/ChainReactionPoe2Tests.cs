using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Chain Reaction: the traps that go off as the player leaves Stealth, one after the other.</summary>
public class ChainReactionPoe2Tests : SkillSurveyKitPoe2
{
    // Three traps thrown to three sides, each beside an enemy of its own, and what the first hit takes from each of these.
    // `near`: how far the enemy stands from its trap (within 16 cells it sets the trap off).
    static double[] ThreeTraps(string trap, string? support, bool hidden, int near, bool detonate)
    {
        (int X, int Y)[] sides = [(1, 0), (0, 1), (-1, 0)];
        var s = Equipped(trap, support, detonate ? ["Detonate"] : [], [.. sides.Select(d => Still(200 + d.X * (55 + near), 200 + d.Y * (55 + near), Many))]);
        s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap13Endgame");
        // No cooldown recovers in Stealth, and entering it gives each trap one use back: Fire Trap, of two uses, is thrown twice before.
        int before = detonate ? 2 : 0;
        var taken = new double[3];
        var had = Enumerable.Range(0, 3).Select(s.MonsterLife).ToArray();
        double t = 1;
        void Run(double until)
        {
            for (; t < until; t += Frame)
            {
                s.Tick(t);
                for (int i = 0; i < 3; i++) if (taken[i] == 0) taken[i] = had[i] - s.MonsterLife(i);
            }
        }
        for (int k = 0; k < 3; k++)
        {
            var (x, y) = sides[k];
            if (hidden && k == before) s.EnterStealth(t - 0.01).Count();
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), x * 55, y * 55), t);
            s.Handle(Release, t + 0.02);
            t += 0.03;
            Run(t + 4);     // Fire Trap has two uses, one back after 6 s
        }
        Run(t + 1.5);
        Assert.Equal(hidden, s.InStealth);
        if (hidden || near > 16) { Assert.Equal(3, s.Traps.Count); Assert.All(taken, x => Assert.Equal(0, x)); }
        if (detonate)
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 5, 0), t);
            s.Handle(Release, t + 0.02);
            t += 0.03;
        }
        else if (hidden) s.BreakStealth(t).Count();
        Run(t + 3);
        Assert.False(s.InStealth);
        Assert.Empty(s.Traps);
        Assert.All(taken, x => Assert.True(x > 50, $"{x}"));
        return taken;
    }

    // "25% less Trap Damage", and "10% more Damage for each previous Trap Triggered when leaving Stealth", in the order thrown: by the
    // enemies on them when Stealth ends, or by a Detonate from Stealth. Out of Stealth none has a previous one.
    [Theory]
    [InlineData("Shrapnel Trap", true, 0, false)]
    [InlineData("Shrapnel Trap", false, 0, false)]
    [InlineData("Fire Trap", true, 18, true)]
    [InlineData("Fire Trap", false, 18, true)]
    public void Chain_Reaction_raises_each_trap_that_goes_off_when_Stealth_ends(string trap, bool hidden, int near, bool detonate)
    {
        if (!HitSupports) return;
        var bare = ThreeTraps(trap, null, hidden, near, detonate);
        var chained = ThreeTraps(trap, "Chain Reaction", hidden, near, detonate);
        for (int k = 0; k < 3; k++)
        {
            double expected = 0.75 * (hidden ? 1 + 0.1 * k : 1);
            Assert.InRange(chained[k], bare[k] * expected - 1, bare[k] * expected + 1);     // whole points
        }
        if (hidden) SupportProof.Of("Chain Reaction", "support_chain_reaction_damage_+%_final", "support_chain_reaction_damage_+%_final_per_trap_in_stealth_trigger_sequence");
    }
}
