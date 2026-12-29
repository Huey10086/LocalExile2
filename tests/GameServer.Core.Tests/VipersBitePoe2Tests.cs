using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Viper's Bite: Necrotic Poison from the regular one, and the serpent a heavily poisoned enemy lures.</summary>
public class VipersBitePoe2Tests : SkillSurveyKitPoe2
{
    static bool Ready => PresetWorldPoe2.Ready;

    // Stabs the first at 0.5 s, `share` of whose ailment threshold its poison of 30 s is to deal.
    static (InstanceSessionPoe2 S, List<double> Bites) Stab(double share, params Poe2Monster[] monsters)
    {
        var s = Equipped("Viper's Bite:20", null, [], monsters);
        if (share > 0) s.PoisonMonster(0, s.MonsterAilmentThreshold(0) * share / 30, 30, 0.4);
        s.Tick(0.45);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 0.5);
        s.Handle(Release, 0.52);
        var bites = new List<double>();
        for (double t = 0.53, had = s.MonsterLife(1); t < 3; t += Frame)
        {
            s.Tick(t);
            if (had - s.MonsterLife(1) is var lost && lost > 50 && !s.MonsterDots(1).Any(d => d.PerSecond * Frame >= lost - 1)) bites.Add(t);
            had = s.MonsterLife(1);
        }
        return (s, bites);
    }

    static int Kinds(InstanceSessionPoe2 s, int i, string key) => s.MonsterDots(i).Count(d => d.Key.StartsWith(key));

    // "Inflicting Necrotic Poison with total predicted damage of at least 10% of target's Ailment Threshold lures a serpent".
    [Fact]
    public void A_heavily_poisoned_target_lures_a_serpent_that_bites_twice()
    {
        if (!Ready) return;
        // The second stands out of the stab's reach but within the serpent's 1.8 metres of the first.
        var (s, bites) = Stab(0.2, Still(205, 200, Many), Still(219, 200, Many));
        Assert.Equal(2, bites.Count);
        Assert.InRange(bites[1] - bites[0], 0.15, 0.25);
        Assert.True(Kinds(s, 0, "poison:") == 0 && Kinds(s, 0, InstanceSessionPoe2.GasPoison) == 1);
        Assert.Equal(2, Kinds(s, 1, "plague:"));   // a Necrotic Poison of each bite
    }

    // "Serpent gains 5% more area of effect for each enemy it has killed in this area": the client is told, as it draws it.
    [Fact]
    public void The_serpent_grows_with_each_enemy_it_kills()
    {
        if (!Ready) return;
        int Grown(InstanceSessionPoe2 s) => s.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).SkillStats!.FirstOrDefault(k => k.Key == InstanceSessionPoe2.SerpentAreaKey).Value;
        var (s, _) = Stab(0.2, Still(205, 200, Many), Still(219, 200, Many), Still(205, 214, 1), Still(207, 213, 1));
        Assert.Equal(10, Grown(s));
        Assert.Equal(0, Grown(Stab(0, Still(205, 200, Many), Still(219, 200, Many), Still(205, 214, 1)).S));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.05)]
    public void A_lightly_poisoned_target_lures_none(double share)
    {
        if (!Ready) return;
        var (s, bites) = Stab(share, Still(205, 200, Many), Still(219, 200, Many));
        Assert.Empty(bites);
        Assert.True(s.MonsterLife(0) < Many);
        Assert.Equal(share > 0 ? 1 : 0, Kinds(s, 0, InstanceSessionPoe2.GasPoison));   // transformed all the same
    }
}
