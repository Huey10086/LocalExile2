using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Supercharged Slam (InstanceSessionPoe2.WarriorCharge.cs). The player stands at (200, 200).</summary>
public class WarriorChargePoe2Tests
{
    const string Slam = "SuperchargedSlamPlayer";
    const double AttackTime = 0.85;     // its own: "This Skill has its own Attack time"
    const int Row = 80;

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // Enemies in a row, a cell apart: how far each impact reached, and what it took from the first.
    static List<(double At, int Far, double Life)> Impacts(int level, int quality, double hold, int speed = 0)
    {
        var s = Fight(Slam, level, quality, [.. Enumerable.Range(0, Row).Select(k => Still(206 + k, 200))]);
        if (speed != 0) s.BonusPlayerStats["attack_speed_+%"] = speed;
        return [.. Hits(s, 1, 6, Row, aim: (10, 0), hold: hold).GroupBy(h => Math.Round(h.At, 3)).OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Max(h => h.Monster), g.Where(h => h.Monster == 0).Sum(h => h.Life)))];
    }

    [Theory]
    [InlineData(1, 0, 0.05, 1)]       // let go at once: it channels for a second
    [InlineData(20, 0, 0.05, 1)]
    [InlineData(1, 0, 1.5, 2)]
    [InlineData(20, 0, 1.5, 2)]
    [InlineData(1, 0, 3, 3)]
    [InlineData(20, 0, 3, 3)]
    [InlineData(1, 20, 3, 4)]         // the quality's stage
    [InlineData(20, 20, 3, 4)]
    public void Each_stage_is_more_damage_and_one_more_aftershock_wider_than_the_last(int level, int quality, double hold, int stages)
    {
        if (!Ready) return;
        var hits = Impacts(level, quality, hold);
        Assert.Equal(1 + stages, hits.Count);
        double released = 1 + (hold < 1 ? 1 : hold < 2 ? hold : (stages - 0.5) * AttackTime);     // full, it lets go by itself
        Assert.InRange(hits[0].At, released + 0.38, released + 0.43);
        for (int k = 1; k <= stages; k++)
        {
            Assert.InRange(hits[k].At - hits[k - 1].At, 0.23, 0.27);
            double wider = InstanceSessionPoe2.AreaCells(k == 1 ? 12 : 4);
            Assert.InRange(hits[k].Far - hits[k - 1].Far, wider - 1, wider + 1);
            Near(hits[0].Life, hits[k].Life);
        }
        double one = Impacts(level, 0, 0.05)[0].Life;
        Near(one * (1 + 0.4 * stages) / 1.4, hits[0].Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_attack_time_cannot_be_modified(int level)
    {
        if (!Ready) return;
        Assert.Equal(Impacts(level, 0, 3).Select(h => h.At), Impacts(level, 0, 3, speed: 100).Select(h => h.At));
    }
}
