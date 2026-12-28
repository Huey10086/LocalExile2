using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Worldcutter (InstanceSessionPoe2.Worldcutter.cs): one channel, whose release is the blow. The player stands at (200, 200).</summary>
public class WorldcutterPoe2Tests
{
    const string Cut = "WorldcutterPlayer";
    const double AttackTime = 2.666, End = 0.37 * AttackTime;      // its own time, and what of it the release lasts

    static List<(double At, int Monster, double Life)> Released(double hold, params int[] cells) =>
        [.. Hits(Fight(Cut, 1, 0, [.. cells.Select(c => Still(200 + c, 200))]), 1, 8, cells.Length, aim: (10, 0), hold: hold)];

    // "charge" at 552, 1218 and 1880 of the clip's 2666 ms; the shortest channel is 0.1 s and 21 % of the attack's time.
    [Theory]
    [InlineData(0.05, 0.66)]
    [InlineData(1, 1)]
    [InlineData(1.5, 1.5)]
    [InlineData(5, 5)]
    public void It_strikes_once_at_the_contact_after_it_is_let_go(double hold, double letGo)
    {
        if (!Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var hits = Released(hold, 8);
        Assert.Single(hits);
        Assert.InRange(hits[0].At, 1 + letGo + 0.24 * End - 0.01, 1 + letGo + 0.24 * End + 0.04);
    }

    [Fact]
    public void Each_further_stage_is_more_damage_and_each_stage_a_longer_line()
    {
        if (!Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        int[] row = [.. Enumerable.Range(8, 90)];
        var stages = new[] { 1.0, 1.5, 3 }.Select(hold => Released(hold, row)).ToList();
        double Life(int k) => stages[k].Single(h => h.Monster == 0).Life;
        Assert.InRange(Life(1) / Life(0), 2.45, 2.55);      // world_cutter_damage_+%_final_per_additional_stage 150
        Assert.InRange(Life(2) / Life(0), 3.9, 4.1);
        int Far(int k) => stages[k].Max(h => h.Monster);
        Assert.InRange(Far(1) - Far(0), 15, 19);            // world_cutter_melee_range_+_per_stage 17
        Assert.InRange(Far(2) - Far(1), 15, 19);
    }
}
