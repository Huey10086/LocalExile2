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
    [InlineData(2.5, 2.5)]
    [InlineData(4, 1.88 + 1)]      // "Channelling ends 1 second after reaching maximum Stages"
    public void It_strikes_once_at_the_contact_after_it_is_let_go(double hold, double letGo)
    {
        if (!Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var hits = Released(hold, 8);
        Assert.Equal(hold > letGo ? 2 : 1, hits.Count);     // the key still down channels anew
        Assert.InRange(hits[0].At, 1 + letGo + 0.24 * End - 0.01, 1 + letGo + 0.24 * End + 0.04);
    }

    static InstanceSessionPoe2 Coated(string? coating, double hold, out List<(double At, int Monster, double Life)> hits, params (int X, int Y)[] at) => Coated(coating, hold, out hits, out _, at);

    static InstanceSessionPoe2 Coated(string? coating, double hold, out List<(double At, int Monster, double Life)> hits, out int stood, params (int X, int Y)[] at)
    {
        var s = Fight(Cut, 1, 0, [.. at.Select(c => Still(c.X, c.Y))]);
        s.GroundEffectsEnabled = true;
        if (coating is not null) foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "ApplyBuff", s.PlayerId, coating, double.PositiveInfinity, 0.5)!) { }
        Hits(s, 1, 1 + hold, at.Length, aim: (10, 0), hold: 99);
        stood = s.Walk.Cell(1 + hold).X;
        s.Handle(Release, 1 + hold);
        hits = Hits(s, 1 + hold, 1 + hold + 2.5, at.Length);
        return s;
    }

    // Set 3: 1.2 s, each 0.15 s, 12 % of the weapon's damage where the blow has 92 %; as many stages.
    [Theory]
    [InlineData(1.0)]
    [InlineData(3.0)]
    public void From_sand_stance_a_wall_of_wind_stands_along_its_line(double hold)
    {
        if (!Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        Coated(null, hold, out var plain, (220, 200), (220, 225));
        Assert.Single(plain);
        Coated("coated_in_sand", hold, out var sand, (220, 200), (220, 225));
        Assert.All(sand, h => Assert.Equal(0, h.Monster));      // no wider than the blow
        // The first comes with the blow.
        double each = sand.Skip(1).Average(h => h.Life);
        Assert.Equal(8, sand.Count);
        Assert.InRange(each / plain[0].Life, 0.12 / 0.92 * 0.8, 0.12 / 0.92 * 1.2);
        Assert.InRange(sand[^1].At - sand[0].At, 7 * 0.15 - 0.05, 7 * 0.15 + 0.12);
    }

    // World_cutter.geal: the first pool 15 ahead, each 2 x 10 x 65 % further. The line is 17 cells longer with each stage.
    [Fact]
    public void From_blood_stance_it_lays_blood_ground_along_its_line()
    {
        if (!Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        // As far from where the channel's clip has carried him when he lets go.
        double[] Pools(string? coating, double hold)
        {
            var s = Coated(coating, hold, out _, out int stood, (390, 390));
            return [.. s.GroundEffectsNow.Where(g => g.Type == "Blood").Select(g => g.Centre.X - stood).Order()];
        }
        Assert.Empty(Pools(null, 3));
        double[] one = Pools("coated_in_blood", 1), three = Pools("coated_in_blood", 3);
        Assert.True(one.Length > 0 && three.Length >= one.Length + 2, $"{one.Length} and {three.Length}");
        Assert.Equal(Enumerable.Range(0, three.Length).Select(k => 15.0 + 13 * k), three);

        // 181 physical damage a minute at its first level, for 8 seconds, on what stands beside the blow's line.
        var s = Coated("coated_in_blood", 1, out var hits, (215, 208));
        Assert.True(hits.Count > 5, "no damage over time");
        Assert.True(s.MonsterOnBloodGround(0, 4));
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
