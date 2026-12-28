using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rain of Steel (InstanceSessionPoe2.RainOfSteel.cs) with the real game data, at the first and last level.</summary>
public class RainOfSteelPoe2Tests
{
    [Fact]
    public void The_swords_fall_in_the_wedge_nearest_first()
    {
        for (ushort sequence = 0x8001; sequence < 0x8040; sequence++)
        {
            var cells = RainOfSteelPoe2.Cells((200, 200), (250, 200), 15, 90, 30, 40, sequence, 0x1000);
            Assert.Equal(15, cells.Count);
            // The tip 45 cells short of the aim, 90 long, 30 wide at the tip and 2 tan(20°) wider with each cell.
            Assert.All(cells, c =>
            {
                Assert.InRange(c.X, 205, 295);
                Assert.True(Math.Abs(c.Y - 200) <= 15 + (c.X - 205) * Math.Tan(Math.PI / 9) + 1);
            });
            Assert.Equal(cells.OrderBy(c => c.X).Select(c => c.X), cells.Select(c => c.X));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fifteen_swords_hit_and_leave_fifteen_blades(int level)
    {
        if (!Ready) return;
        // A crowd over the wedge, and one behind the player.
        var crowd = Enumerable.Range(0, 24).Select(k => Still(212 + 12 * (k % 6), 176 + 16 * (k / 6))).Append(Still(180, 200)).ToArray();
        var s = Fight("RainOfSteelPlayer", level, crowd, CharacterClass.Duelist);
        Use(s, 1, 3, 40);
        Assert.Empty(s.BuriedBlades);   // no Glory yet
        s.FillGlory(3);
        Use(s, 3, 5.5, 40);
        Assert.Equal(15, s.BuriedBlades.Count);
        Assert.True(Enumerable.Range(0, 24).Count(i => Lost(s, i) > 0) >= 8);
        Assert.Equal(0, Lost(s, 24));
        Assert.Equal(0, s.GloryOf("RainOfSteelPlayer"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void They_come_down_over_half_a_second_at_the_gems_attack_speed(int level)
    {
        if (!Ready) return;
        var s = Fight("RainOfSteelPlayer", level, [], CharacterClass.Duelist);
        s.FillGlory(1);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1);
        double first = 0, last = 0;
        for (double t = 1; t < 4; t += 1 / 120.0)
        {
            s.Tick(t);
            if (first == 0 && s.BuriedBlades.Count > 0) first = t;
            if (last == 0 && s.BuriedBlades.Count == 15) last = t;
        }
        // 14 of 15 parts of 0.5 s, over the rain's speed: the gem's own attack speed, nothing else being there (Poe2RainFall).
        double seconds = 0.5 * 14 / 15 / (1 + Gem("RainOfSteelPlayer").At(level)!.Combat!.AttackSpeed / 100.0);
        Assert.InRange(last - first, seconds - 0.02, seconds + 0.02);
    }
}
