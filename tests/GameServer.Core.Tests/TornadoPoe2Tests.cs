using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>"Create a storm that sucks in enemies and deals Physical damage over time. A Tornado that overlaps an Elemental Ground Surface absorbs that
/// surface's Debuff, applying it to enemies inside the Tornado and causing the Tornado to deal extra damage of that element."</summary>
public class TornadoPoe2Tests
{
    const string Tornado = "TornadoPlayer";
    const int Much = 1_000_000_000;

    // A thousand times the damage, so that whole numbers say enough.
    static InstanceSessionPoe2 World(int level, int quality, params Poe2Monster[] monsters)
    {
        var s = WarriorWorldPoe2.Fight(Tornado, level, quality, monsters);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        s.GroundEffectsEnabled = true;
        return s;
    }

    static Poe2Monster Heavy(int x, int y, int pushiness) => Still(x, y, Much) with
    {
        Variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], Pushiness: pushiness),
    };

    static double PerSecond(InstanceSessionPoe2 s, int i, double from, double until)
    {
        double life = s.MonsterLife(i);
        Run(s, from, until);
        return (life - s.MonsterLife(i)) / (until - from) / 1000;
    }

    // 272 physical damage a minute at the first level, 13148 at the last, within 3 metres.
    [Theory]
    [Trait("Confirms", Tornado)]
    [InlineData(1, 272)]
    [InlineData(20, 13_148)]
    public void It_hurts_who_stands_in_it(int level, int perMinute)
    {
        if (!Ready) return;
        var s = World(level, 0, Heavy(220, 200, 200), Heavy(245, 200, 200), Heavy(255, 200, 200));
        Use(s, 1, 3, 20);
        double at = s.MonsterLife(1);
        Assert.Equal(perMinute / 60.0, PerSecond(s, 0, 3, 7), perMinute / 60.0 * 0.05);
        Assert.True(s.MonsterLife(1) < at);
        Assert.Equal(Much, (double)s.MonsterLife(2));
    }

    // Eight seconds, and a tenth more for each percent of quality.
    [Theory]
    [Trait("Confirms", Tornado)]
    [InlineData(1, 0, 8)]
    [InlineData(20, 0, 8)]
    [InlineData(20, 20, 10)]
    public void It_stays_for_its_duration(int level, int quality, double seconds)
    {
        if (!Ready) return;
        var s = World(level, quality, Heavy(220, 200, 200));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 20, 0), 1);
        s.Handle(Release, 1.02);        // one cast: a held key makes the next tornado
        double from = 0, until = 0;
        for (double t = 1.03; t < 14; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            if (s.SpellGroundEffects == 0) continue;
            if (from == 0) from = t;
            until = t;
        }
        Assert.InRange(until - from, seconds - 0.3, seconds + 0.3);
    }

    // The new one takes the old one's place.
    [Fact]
    [Trait("Confirms", Tornado)]
    public void There_is_one()
    {
        if (!Ready) return;
        var s = World(20, 0, Heavy(220, 200, 200), Heavy(200, 260, 200));
        Use(s, 1, 3, 20);
        Use(s, 3, 5, 0, 60);
        Assert.Equal(1, s.SpellGroundEffects);
        double first = s.MonsterLife(0), second = s.MonsterLife(1);
        Run(s, 5, 6);
        Assert.Equal(first, (double)s.MonsterLife(0));
        Assert.True(s.MonsterLife(1) < second);
    }

    // 12 % of the way each 0.05 s in whole cells, so to within 8 cells; the pushier the less, at 45 not at all, and nothing out of its reach.
    [Theory]
    [Trait("Confirms", Tornado)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_sucks_enemies_in(int level)
    {
        if (!Ready) return;
        var s = World(level, 0, Heavy(245, 200, 0), Heavy(220, 224, 15), Heavy(220, 176, 45), Heavy(200, 235, 0));
        Use(s, 1, 6, 20);
        double Off(int i) { var c = s.MonsterCell(i, 6); return Math.Sqrt(Math.Pow(c.X - 220, 2) + Math.Pow(c.Y - 200, 2)); }
        Assert.InRange(Off(0), 7, 9);
        Assert.InRange(Off(1), 11, 13);        // two thirds of the pull: a whole cell from 12.5 cells on
        Assert.Equal((220, 176), s.MonsterCell(2, 6));
        Assert.Equal((200, 235), s.MonsterCell(3, 6));
        Assert.Equal(3, InstanceSessionPoe2.TornadoPull(25.5, 0, 45, 12));
        Assert.Equal(1, InstanceSessionPoe2.TornadoPull(25.5, 30, 45, 12));
        Assert.Equal(0, InstanceSessionPoe2.TornadoPull(8, 0, 45, 12));
    }

    // Who is in it walks 30 % slower.
    [Fact]
    [Trait("Confirms", Tornado)]
    public void It_slows_who_is_in_it()
    {
        if (!Ready) return;
        var s = World(20, 0, Heavy(220, 210, 200), Heavy(200, 240, 200));
        Use(s, 1, 3, 20);
        Assert.Equal(0.7, s.MonsterMoveSpeed(0, 3), 3);
        Assert.Equal(1, s.MonsterMoveSpeed(1, 3), 3);
        Run(s, 3, 12);
        Assert.Equal(1, s.MonsterMoveSpeed(0, 12), 3);
    }

    // Ground that it overlaps: its debuff on everyone inside, also off that ground and after its end, and 363 damage of its element a minute at the
    // first level, 17530 at the last, beside the physical.
    [Theory]
    [Trait("Confirms", Tornado)]
    [InlineData(1, "ChilledGround", 272 + 363)]
    [InlineData(20, "ChilledGround", 13_148 + 17_530)]
    [InlineData(1, "ShockedGround", 272 + 363)]
    [InlineData(20, "ShockedGround", 13_148 + 17_530)]
    [InlineData(20, "IgnitedGround", 13_148 + 17_530)]
    [InlineData(20, "CausticCloud", 13_148)]
    public void It_absorbs_elemental_ground(int level, string ground, int perMinute)
    {
        if (!Ready) return;
        var s = World(level, 0, Heavy(205, 200, 200));
        s.LayGround(new GroundSpecPoe2(ground, 0, (245, 200), 8, 3, Hostile: false, Key: "test"), 0.5);
        Use(s, 1, 4, 20);
        Assert.Empty(s.GroundEffectsNow);
        Assert.Equal(ground == "CausticCloud" ? [] : [ground], s.TornadosAbsorbed[0]);
        double shock = ground == "ShockedGround" ? 1 + InstanceSessionPoe2.GroundShockMore : 1;
        Assert.Equal(perMinute / 60.0 * shock, PerSecond(s, 0, 4, 7), perMinute / 60.0 * 0.05);
        Assert.Equal(ground == "ChilledGround", s.MonsterActionSpeed(0, 7) < 1);
    }

    // Each kind once, and a tornado that overlaps none absorbs none.
    [Fact]
    [Trait("Confirms", Tornado)]
    public void It_absorbs_each_kind_once()
    {
        if (!Ready) return;
        var s = World(20, 0, Heavy(205, 200, 200));
        foreach (var (type, x) in new[] { ("ChilledGround", 245), ("ChilledGround", 220), ("ShockedGround", 220), ("IgnitedGround", 290) })
            s.LayGround(new GroundSpecPoe2(type, 0, (x, 200), 8, 20, Hostile: false, Key: $"{type}{x}"), 0.5);
        Use(s, 1, 4, 20);
        Assert.Equal(["ChilledGround", "ShockedGround"], s.TornadosAbsorbed[0].Order());
    }
}
