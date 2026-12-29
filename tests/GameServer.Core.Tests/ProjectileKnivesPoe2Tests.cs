using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Thrown daggers that act on poison: Cobra Lash and Pestilent Volley.</summary>
public class ProjectileKnivesPoe2Tests : SkillSurveyKitPoe2
{
    static bool Ready => PresetWorldPoe2.Ready;

    static InstanceSessionPoe2 Thrown(string skill, bool poisoned, params Poe2Monster[] monsters)
    {
        var s = Equipped($"{skill}:20", null, [], monsters);
        if (poisoned) s.PoisonMonster(0, 1000, 30, 0.4);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, 0), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, 4);
        return s;
    }

    static readonly Poe2Monster[] Eight = [Still(207, 200, Many), Still(212, 206, Many), Still(218, 200, Many), Still(212, 193, Many),
        Still(222, 208, Many), Still(226, 197, Many), Still(220, 190, Many), Still(231, 204, Many)];

    // "+6 Chains after Poisoned Hit": the first target and six more; the eighth is not reached.
    [Fact]
    public void Cobra_Lash_chains_six_times_from_a_poisoned_target()
    {
        if (!Ready) return;
        var s = Thrown("Cobra Lash", true, Eight);
        Assert.True(s.MonsterLife(0) < Many);
        Assert.Equal(7, Enumerable.Range(0, 8).Count(i => s.MonsterDots(i).Any(d => d.Key.StartsWith("poison:"))));
        Assert.True(Enumerable.Range(0, 8).Count(i => s.MonsterLife(i) < Many) == 7);
    }

    // It never poisons by itself and does not chain from a target that is not poisoned.
    [Fact]
    public void Cobra_Lash_strikes_one_target_that_is_not_poisoned()
    {
        if (!Ready) return;
        var s = Thrown("Cobra Lash", false, Eight);
        Assert.Equal([0], Enumerable.Range(0, 8).Where(i => s.MonsterLife(i) < Many));
        Assert.DoesNotContain(s.MonsterDots(0), d => d.Key.StartsWith("poison"));
    }

    // "Knives lodged in a Poisoned enemy": 0.6 s after they lodge, wider, and with a cloud that has the strongest poison.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pestilent_Volley_explodes_late_and_wider_in_a_poisoned_target(bool poisoned)
    {
        if (!Ready) return;
        var s = Equipped("Pestilent Volley:20", null, [], Still(207, 200, Many), Still(217, 200, Many));
        if (poisoned) { s.PoisonMonster(0, 1000, 30, 0.4); }
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 7, 0), 0.5);
        s.Handle(Release, 0.52);
        double hit = 0, wide = 0;
        for (double t = 0.53; t < 3; t += Frame)
        {
            s.Tick(t);
            if (hit == 0 && (poisoned ? s.MonsterLife(0) < Many - 1000 * (t - 0.4) - 1 : s.MonsterLife(0) < Many)) hit = t;
            if (wide == 0 && s.GasClouds(t).Count > 0) wide = t;
        }
        Assert.True(hit > 0);
        Assert.Equal(poisoned, wide > 0);
        var far = s.MonsterDots(1).Where(d => d.Key.StartsWith(InstanceSessionPoe2.GasPoison)).ToList();
        if (!poisoned) { Assert.Empty(far); Assert.Equal(Many, s.MonsterLife(1)); return; }
        Assert.InRange(wide - hit, 0.6 - 2 * Frame, 0.6 + 2 * Frame);
        Assert.Equal(1000, Assert.Single(far).PerSecond, 3);
        Assert.True(s.MonsterLife(1) < Many);
    }

    // With no one else near it chains into the open, within a quarter turn of its way and each time another.
    [Fact]
    public void A_chain_to_nowhere_turns_within_a_quarter_turn()
    {
        var turns = Enumerable.Range(1, 200).Select(k => ProjectileContinuationPoe2.Fixed(chains: 1).RandomTurn((ushort)k, 2, 7)).ToList();
        Assert.All(turns, t => Assert.InRange(t, -Math.PI / 2 - 1e-6, Math.PI / 2 + 1e-6));
        Assert.True(turns.Min() < -1.4 && turns.Max() > 1.4 && turns.Distinct().Count() > 150);
        var one = ProjectileContinuationPoe2.Fixed(chains: 1);
        Assert.Equal(ProjectileContinuationPoe2.Step.Stop, one.Next(hasChainTarget: false));
        one.AnyWay = true;
        Assert.Equal(ProjectileContinuationPoe2.Step.Chain, one.Next(hasChainTarget: false));
        Assert.Equal((0, 1), (one.ChainsLeft, one.ChainsMade));
    }
}

/// <summary>What Wing Blast does to an enemy that is Primed for Stun.</summary>
public class WingBlastPoe2Tests : SkillSurveyKitPoe2
{
    // The one Primed is stunned heavily and sends a shockwave out: whom the blast does not reach is hit by it alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_primed_enemy_sends_out_a_shockwave(bool primed)
    {
        if (!PresetWorldPoe2.Ready) return;
        double Behind(MonsterRarity rarity, out int charges)
        {
            // The blast comes no further than 60: the second stands behind the first's end, within its shockwave.
            var s = Equipped("Wing Blast:20", null, [], Still(250, 200, Many, rarity), Still(266, 200, Many));
            if (primed) SkillsMonkWorldPoe2.Prime(s, 0, 0.4);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 2);
            Assert.True(s.MonsterLife(0) < Many);
            charges = s.Charges(ChargeTypePoe2.Power, 2);
            return Many - s.MonsterLife(1);
        }
        double normal = Behind(MonsterRarity.Normal, out _), unique = Behind(MonsterRarity.Unique, out int gained);
        if (!primed) { Assert.Equal((0, 0, 0), (normal, unique, gained)); return; }
        Assert.True(normal > 0);
        Assert.True(gained > 0);   // 15% "Surpassing", for each of a Unique's Monster Power
        Assert.InRange(unique / normal, 1.35, 1.65);   // "50% more damage with Hits for Shockwaves originating from a Unique enemy"
    }
}
