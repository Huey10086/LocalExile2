using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Storm Wave and Wave of Frost (InstanceSessionPoe2.AttackForms.cs) at their first and last gem level.</summary>
public class SkillsEastWavesPoe2Tests
{
    const string Storm = "StormWavePlayer", Frost = "WaveOfFrostPlayer";

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Storm_Wave_strikes_along_its_fissure_alone(int level)
    {
        if (!Ready) return;
        double length = InstanceSessionPoe2.AreaCells(Data(Storm, level, 0, "active_skill_base_area_of_effect_radius")), wide = InstanceSessionPoe2.AreaCells(Data(Storm, level, 0, "active_skill_base_secondary_area_of_effect_radius"));
        int end = (int)length, side = (int)wide;
        var s = InFight(Storm, level, 1, Still(206, 200), Still(200 + end - 2, 200), Still(200 + end / 2, 200 + side - 1),
            Still(200 + end / 2, 200 + side + 12), Still(200 + end + side + 12, 200), Still(200 - side - 12, 200));
        var lost = Use(s, 1, 3, monsters: 6);
        Assert.Equal([0, 1, 2], lost.Select(l => l.Monster).Distinct().Order());
    }

    [Fact]
    public void Storm_Wave_deals_its_levels_share()
    {
        if (Ready) DealsItsShare(Storm, 0, (level, k) => Use(InFight(Storm, level, k, Still(215, 200)), 1, 3, monsters: 1)[0].Life);
    }

    static void PrimeFreeze(InstanceSessionPoe2 s, int i, double now)
    {
        s.StunBar = true;
        var bar = new InstanceSessionPoe2.Bar();
        double full = (double)Call(s, "MonsterBarThreshold", i)!;
        Assert.False(bar.Add(full * 0.9, full, now));
        ((Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_freezeBars")!)[i] = bar;
        Assert.True(s.MonsterPrimedForFreeze(i, now + 0.5));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wave_of_Frost_freezes_primed_enemies_at_once(int level)
    {
        if (!Ready) return;
        var s = InFight(Frost, level, 1, Still(210, 200), Still(215, 206));
        PrimeFreeze(s, 0, 1);
        var lost = Use(s, 1, 3, monsters: 2);
        Assert.Equal([0, 1], lost.Select(l => l.Monster).Distinct().Order());
        double at = lost.First(l => l.Monster == 0).At;
        Assert.True(s.IsMonsterFrozen(0, at + 0.1));
        Assert.False(s.IsMonsterFrozen(1, at + 0.1));
    }

    [Fact]
    public void Wave_of_Frost_deals_its_levels_share()
    {
        if (Ready) DealsItsShare(Frost, 0, (level, k) => Use(InFight(Frost, level, k, Still(210, 200)), 1, 3, monsters: 1)[0].Life);
    }
}
