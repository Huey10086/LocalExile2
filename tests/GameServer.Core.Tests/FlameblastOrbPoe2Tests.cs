using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>"Flameblast can target a Solar Orb to be centred on the Orb instead of your location" (InstanceSessionPoe2.FlameblastOrb.cs), and walls
/// aimed close by.</summary>
public class FlameblastOrbPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    const int Big = 100_000_000;

    // A Solar Orb 60 cells east of the player, out; `began` is when it appeared.
    static InstanceSessionPoe2 WithOrb(int level, out double began, params Poe2Monster[] monsters)
    {
        var s = Fight("FlameblastPlayer", level, monsters, CharacterClass.Sorceress, [], "SolarOrbPlayer");
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 60, 0), 1);
        s.Handle(Release, 1.02);
        for (began = 1.03; s.SpellOrbs.Count == 0 && began < 4; began += 0.01) s.Tick(began);
        Assert.Equal([(260, 200)], s.SpellOrbs);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_bursts_round_the_orb_it_is_aimed_at(int level)
    {
        if (!Ready) return;
        (double Orb, double Player) Burst(int dx, int dy)
        {
            var s = WithOrb(level, out double began, Still(262, 200, Big, level: 1), Still(203, 200, Big, level: 1));
            s.Handle(PresetWorldPoe2.UseAt(Slot(0), dx, dy), began + 0.2);
            Run(s, began + 0.21, began + 1.2);
            var before = (Lost(s, 0, Big), Lost(s, 1, Big));
            s.Handle(Release, began + 1.2);
            Run(s, began + 1.21, began + 1.3);
            return (Lost(s, 0, Big) - before.Item1, Lost(s, 1, Big) - before.Item2);
        }
        var (orb, player) = Burst(60, 0);
        Assert.True(orb > 0);
        Assert.Equal(0, player);
        var (away, own) = Burst(-60, 0);
        Assert.Equal(0, away);
        Assert.Equal(orb, own);
        // Within 24 cells of the aim moved by (-5, -5).
        foreach (var (dx, on) in new[] { (89, true), (90, false), (41, true), (40, false) }) Assert.Equal(on, Burst(dx, 5).Orb > 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_orb_stands_still_while_it_is_channelled_on(int level)
    {
        if (!Ready) return;
        const double Period = 1.4;
        // The monster is in the orb's reach; what it loses at the release is the burst.
        (List<double> Pulses, double End) Watch(double? from, double hold)
        {
            var s = WithOrb(level, out double began, Still(270, 200, Big, level: 1));
            var pulses = new List<double>();
            double lost = Lost(s, 0, Big), end = 0;
            bool started = false, released = false;
            for (double t = 0.01; t < 20 && end == 0; t += 0.01)
            {
                if (from is double f && !started && t >= f) { started = true; s.Handle(PresetWorldPoe2.UseAt(Slot(0), 60, 0), began + t); Assert.Equal((260, 200), s.FlameblastOrb); }
                if (from is double g && !released && t >= g + hold)
                {
                    released = true;
                    s.Handle(Release, began + t);
                    Assert.Null(s.FlameblastOrb);
                    Assert.True(Lost(s, 0, Big) > lost);
                    lost = Lost(s, 0, Big);
                }
                s.Tick(began + t);
                if (Lost(s, 0, Big) > lost) { pulses.Add(t); lost = Lost(s, 0, Big); }
                if (s.SpellOrbs.Count == 0) end = t;
            }
            output.WriteLine($"level {level} from {from}: {string.Join(" ", pulses.Select(p => p.ToString("0.00")))}, end {end:0.00}");
            return (pulses, end);
        }
        void Near(IEnumerable<double> expected, List<double> found)
        {
            var e = expected.ToList();
            Assert.Equal(e.Count, found.Count);
            foreach (var (a, b) in e.Zip(found)) Assert.InRange(b, a - 0.04, a + 0.04);
        }
        var plain = Watch(null, 0);
        Near(Enumerable.Range(1, 7).Select(n => n * Period), plain.Pulses);
        Assert.InRange(plain.End, 9.96, 10.04);
        // Held from 2.0 to 5.0: the pulse due at 2.8 comes a period after the release, 0.6 s of the orb's time later, and the orb lives so
        // much shorter: 9.4 s of its own, and the 3 s it stood.
        var held = Watch(2, 3);
        Near([Period, .. Enumerable.Range(1, 5).Select(n => 5 + n * Period)], held.Pulses);
        Assert.InRange(held.End, 12.36, 12.44);
    }

    // 0x1417273f0: further from the orb than the action's range and 10 cells, the channel ends, with its burst round the orb.
    [Fact]
    public void It_ends_when_the_player_is_too_far_from_the_orb()
    {
        if (!Ready) return;
        var s = WithOrb(1, out double began, Still(262, 200, Big, level: 1));
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 60, 0), began + 0.2);
        Run(s, began + 0.21, began + 1.2);
        double before = Lost(s, 0, Big);
        Assert.NotNull(s.FlameblastOrb);
        Assert.Equal(0, before);
        s.Arrange("tp", began + 1.2, (262 - (int)Poe2Spells.ActionRange - 14).ToString(), "200");
        Run(s, began + 1.21, began + 1.3);
        Assert.Null(s.FlameblastOrb);
        Assert.True(Lost(s, 0, Big) > 0);
    }

    // The client's least distance is in the aim it sends (console_cast_on_self_custom_range, read by its input code only).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_flame_wall_stands_where_it_is_aimed_close_by(int level)
    {
        if (!Ready) return;
        double Burnt(int dx, int at)
        {
            var s = Fight("FlameWallPlayer", level, [Still(200 + at, 200, Big, level: 1)], CharacterClass.Sorceress, []);
            Use(s, 1, 4, dx);
            return Lost(s, 0, Big);
        }
        Assert.True(Burnt(7, 7) > 0);
        Assert.True(Burnt(20, 20) > 0);
        Assert.Equal(0, Burnt(7, 20));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_frost_wall_stands_where_it_is_aimed_close_by(int level)
    {
        if (!Ready) return;
        var s = Fight("FrostWallPlayer", level, [Still(300, 300, level: 1)], CharacterClass.Sorceress, []);
        Use(s, 1, 2.5, 7);
        Assert.NotEmpty(s.FrostWallCrystals);
        Assert.InRange(s.FrostWallCrystals.Average(c => c.Cell.X), 205.5, 208.5);
    }
}
