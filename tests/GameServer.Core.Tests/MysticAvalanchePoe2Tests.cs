using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class MysticAvalanchePoe2Tests : SkillSurveyKitPoe2
{
    // The ring is beyond the central hit even with Spell Echo's area increase, and within
    // reach of two opposite cascades regardless of the random axis of this particular cast.
    const int Count = 24;
    static Poe2Monster[] Pack(int x) => [Still(x + 2, 200, Many), .. Enumerable.Range(0, Count)
        .Select(k => Still(x + (int)Math.Round(55 * Math.Cos(k * Math.Tau / Count)),
            200 + (int)Math.Round(55 * Math.Sin(k * Math.Tau / Count)), Many))];

    static void CheckSides(HashSet<int> hit)
    {
        Assert.NotEmpty(hit);
        Assert.True(hit.Count < Count);
        Assert.Contains(hit, k => hit.Contains((k + Count / 2) % Count));
    }

    [Theory]
    [InlineData(null, true, 0)]
    [InlineData("Spell Echo", false, 0)]
    [InlineData("Spell Echo", true, 1)]
    [InlineData("Zarokh's Refrain", true, 3)]
    public void Only_the_final_echo_adds_a_pair_of_cascades(string? support, bool notable, int finalEcho)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled("Ice Nova", support, 1, Pack(200)));
        if (notable) s.BonusPlayerStats[InstanceSessionPoe2.FinalEchoCascades] = 1;
        s.Handle(PresetWorldPoe2.UseAt(First, 1, 0), 0.5);
        s.Handle(Release, 0.52);
        double? first = null;
        var hit = new HashSet<int>();
        for (double t = 0.53; t < 5; t += Frame)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < Many) first ??= t;
            for (int k = 0; k < Count; k++)
            {
                if (s.MonsterLife(k + 1) >= Many || !hit.Add(k)) continue;
                Assert.NotNull(first);
                Assert.InRange(Math.Abs(t - first.Value - finalEcho * 0.5), 0, 2 * Frame);     // with the last echo itself
            }
        }
        Assert.NotNull(first);
        if (finalEcho == 0) Assert.Empty(hit);
        else CheckSides(hit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_non_fire_curse_can_echo_from_chance_and_cascade_at_its_own_radius(bool notable)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled("Enfeeble", null, 1, Pack(220)));
        s.BonusPlayerStats[InstanceSessionPoe2.EchoChance] = 100;
        if (notable) s.BonusPlayerStats[InstanceSessionPoe2.FinalEchoCascades] = 1;
        SkillsWestWorldPoe2.Use(s, 1, 6, 20);
        Assert.True(s.MonsterDamageMore(0, 6) < 1);
        var hit = Enumerable.Range(0, Count).Where(k => s.MonsterDamageMore(k + 1, 6) < 1).ToHashSet();
        if (notable) CheckSides(hit);
        else Assert.Empty(hit);
    }
}
