using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillSurveyKitPoe2;

namespace GameServer.Core.Tests;

/// <summary>Poison Spores (InstanceSessionPoe2.ToxicDomain.cs, AttachSpore): a plant skill's hit attaches a Toxic Pustule to the enemy. The player stands
/// at (200, 200).</summary>
public class GemsKnownSporesPoe2Tests
{
    const string Spores = "Poison Spores", Effect = "TriggeredPoisonSporesPustulePlayer";

    static double Run(InstanceSessionPoe2 s, double from, double until, Func<bool>? end = null)
    {
        double t = from;
        for (; t < until && end?.Invoke() != true; t += 0.02) s.Tick(t);
        return t;
    }

    // An enemy struck at 0.5 and one beside it, which the shot does not reach: when the pustule came.
    static (InstanceSessionPoe2 S, double At) Struck(string? support, string skill = "Vine Arrow")
    {
        var s = Equipped(skill, support, [], Still(215, 200, Many), Still(215, 206, Many));
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 215, 200), 0.5);
        s.Handle(Release, 0.52);
        return (s, Run(s, 0.53, 4, () => s.Pustules.Count > 0));
    }

    [Fact]
    public void A_plant_skills_hit_attaches_one_that_bursts_after_its_time()
    {
        if (!HitSupports) return;
        Assert.Empty(Struck(null).S.Pustules);
        Assert.Empty(Struck(Spores, "Lightning Arrow").S.Pustules);     // no plant
        var (s, at) = Struck(Spores);
        var one = Assert.Single(s.Pustules);
        Assert.Contains(one.Cell, new[] { (s.MonsterCell(0, at).X, s.MonsterCell(0, at).Y), (s.MonsterCell(1, at).X, s.MonsterCell(1, at).Y) });
        double time = PresetWorldPoe2.Gems.Triggered(Effect)!.Effect.Sets![0].Stats["base_skill_detonation_time"] / 1000.0;
        double burst = Run(s, at, at + time + 2, () => s.Pustules.Count == 0);
        Assert.InRange(burst - at, 1, time + 0.1);
        SupportProof.Of(Spores, "trigger_poison_spore_pustule");
    }

    // "Damage the enemy takes from Poison while the Pustule is attached will cause it to Detonate faster": what counts is the enemy's poison.
    [Fact]
    public void The_enemys_poison_makes_it_burst_sooner()
    {
        if (!HitSupports) return;
        double Lasts(double perSecond)
        {
            var (s, at) = Struck(Spores);
            Assert.Single(s.Pustules);
            int on = s.Pustules[0].Cell == (s.MonsterCell(0, at).X, s.MonsterCell(0, at).Y) ? 0 : 1;
            if (perSecond > 0) s.PoisonMonster(on, perSecond, 30, at);
            return Run(s, at, at + 20, () => s.Pustules.Count == 0) - at;
        }
        double bare = Lasts(0), poisoned = Lasts(500);
        Assert.True(poisoned < bare * 0.7, $"{poisoned} against {bare}");
    }

    // Its cooldown of a second is the skill's; an enemy that has one gets no other.
    [Fact]
    public void An_enemy_has_no_more_than_one()
    {
        if (!HitSupports) return;
        var (s, at) = Struck(Spores);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 215, 200), at + 1.2);
        s.Handle(Release, at + 1.22);
        for (double t = at + 1.23; t < at + 3; t += 0.02)
        {
            s.Tick(t);
            Assert.True(s.Pustules.GroupBy(p => p.Cell).All(g => g.Count() == 1));
        }
    }
}
