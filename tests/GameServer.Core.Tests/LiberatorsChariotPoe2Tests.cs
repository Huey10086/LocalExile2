using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Knight's Glorious Entrance, "Grants Skill: Liberator's Chariot" (InstanceSessionPoe2.LiberatorsChariot.cs). The player stands at
/// (200, 200) and rides from half a second after the use on.</summary>
public class LiberatorsChariotPoe2Tests
{
    const string Chariot = "MountedChargePlayer", Buff = "mounted_charge", Banner = "kansei_drift_banner";
    const double Rides = 1.5, Ahead = 275 * 23 / 250.0;

    static readonly byte[] EndsAction = [0x01, 0xcc], Starts = [0x01, 0xc8], Steers = [0x01, 0xcb], Event = [0x03, 0x0e];

    static InstanceSessionPoe2 World(int level, Func<int, int, bool>? open, params Poe2Monster[] monsters)
    {
        var s = Fight(Chariot, level, monsters, wear: [Base(5)]);
        s.WalkArea = new Poe2Pathfinder.Area(900, 460, (x, y) => open is null || open(x, y) ? 255 : 0);
        s.FillGlory(0.5);
        return s;
    }

    sealed record Seen(List<(double At, int X, int Y)> Places, List<(double At, byte[] Message)> Sent, List<(double At, int Monster, double Life)> Hits)
    {
        public (int X, int Y) Place(double at) { var p = Places.Last(p => p.At <= at + 1e-6); return (p.X, p.Y); }
        public List<double> Of(byte[] kind) => [.. Sent.Where(m => m.Message.AsSpan().StartsWith(kind)).Select(m => m.At)];
    }

    static Seen Play(InstanceSessionPoe2 s, double until, int monsters = 0, double release = double.NaN, Action<double>? each = null, (int X, int Y)? aim = null)
    {
        var seen = new Seen([], [], []);
        double[] life = [.. Enumerable.Range(0, monsters).Select(i => (double)s.MonsterLife(i))];
        void Take(double t, IEnumerable<byte[]> sent)
        {
            seen.Sent.AddRange(sent.Select(m => (t, m)));
            for (int i = 0; i < monsters; i++)
            {
                if (s.MonsterLife(i) < life[i]) seen.Hits.Add((t, i, life[i] - s.MonsterLife(i)));
                life[i] = s.MonsterLife(i);
            }
        }
        var (x, y) = aim ?? (600, 0);
        Take(1, s.Handle(PresetWorldPoe2.UseAt(Slot(), x, y), 1));
        for (double t = 1.01; t < until; t += 0.01)
        {
            if (t >= release) { Take(t, s.Handle(Release, t)); release = double.NaN; }
            each?.Invoke(t);
            Take(t, s.Tick(t));
            var at = s.Walk.Cell(t);
            seen.Places.Add((t, at.X, at.Y));
        }
        return seen;
    }

    static double Pace(InstanceSessionPoe2 s, int increased) => DirectionWalk.DefaultSpeed * (10000 + s.CurrentSheet().MovementPermyriadWith(increased)) / 10000.0;

    // 30 % more of his increased movement speed from the skill and 10 % from its banner.
    [Fact]
    public void He_rides_at_his_movement_speed_until_let_go()
    {
        if (!Ready) return;
        var s = World(1, null);
        double pace = Pace(s, 40);
        var seen = Play(s, 5, release: 4);
        Assert.Single(seen.Of(Starts));
        Assert.Equal(200, seen.Place(Rides - 0.02).X);
        Assert.InRange(seen.Place(3.5).X - seen.Place(2.5).X, pace - 1.5, pace + 1.5);
        Assert.InRange(Assert.Single(seen.Of(EndsAction)), 4, 4.07);
        Assert.Empty(seen.Of(Event));
        Assert.Equal(seen.Place(4.1), seen.Place(4.9));
        Assert.False(s.RidesChariot);
        Assert.Equal(0, s.GloryOf(Chariot));
    }

    [Fact]
    public void Without_its_Glory_he_stays()
    {
        if (!Ready) return;
        var s = Fight(Chariot, 1, [], wear: [Base(5)]);
        var seen = Play(s, 3);
        Assert.Equal((200, 200), seen.Place(2.9));
        Assert.Empty(seen.Of(Starts));
    }

    // Each enemy he comes to is hit once, for the share of its first set; it cannot be hit from further away than the area.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_enemy_on_his_way_is_hit_once(int level)
    {
        if (!Ready) return;
        double reach = InstanceSessionPoe2.AreaCells(24);
        var s = World(level, null, Still(260, 200), Still(270, 210), Still(260, 200 + (int)reach + 8));
        var seen = Play(s, 5, 3);
        var hits = seen.Hits.Where(h => h.Monster < 2).ToList();
        Assert.Equal([0, 1], hits.Select(h => h.Monster).Order());
        Assert.DoesNotContain(seen.Hits, h => h.Monster == 2);
        var first = hits.First(h => h.Monster == 0);
        Assert.InRange(260 - seen.Place(first.At).X, reach - 4, reach + 4);
        double mean = WeaponMean(Base(5)) * Share(level, 0);
        Assert.All(hits, h => Assert.InRange(h.Life, mean * 0.6, mean * 1.4));
    }

    static double Share(int level, int set) => 1 + Gem(Chariot).At(level)!.Combat!.Sets![set].Multiplier / 10000.0;

    // A wall ahead: 275 units before it the chariot explodes there. Who stands at the wall 18 cells beside his way is in the
    // explosion's area of 24 cells and out of the ride's own, as wide round him.
    [Fact]
    public void It_explodes_where_it_crashes()
    {
        if (!Ready) return;
        var s = World(1, (x, _) => x < 300, Still(299, 218), Still(298, 160));
        var seen = Play(s, 6, 2);
        double end = Assert.Single(seen.Of(EndsAction));
        Assert.Equal(end, Assert.Single(seen.Of(Event)));
        Assert.InRange(300 - seen.Place(end).X, Ahead - 2, Ahead + 1);
        var hit = Assert.Single(seen.Hits);
        Assert.Equal((0, end), (hit.Monster, hit.At));
        double mean = WeaponMean(Base(5)) * Share(1, 1);
        Assert.InRange(hit.Life, mean * 0.6, mean * 1.4);
        // The action itself (clone 0), told to explode.
        Assert.Equal(1, seen.Sent.First(m => m.Message.AsSpan().StartsWith(Event)).Message[^1]);
    }

    // Let go with an enemy near the chariot it explodes too; with nobody there it does not.
    [Theory]
    [InlineData(12, true)]
    [InlineData(60, false)]
    public void Let_go_near_an_enemy_it_explodes(int beyond, bool near)
    {
        if (!Ready) return;
        double release = 2.5;
        var probe = Play(World(1, null), release + 0.1, release: release);
        int x = probe.Place(release + 0.09).X + (int)Ahead + beyond - 4;
        var s = World(1, null, Still(x, 200));
        var seen = Play(s, 4, 1, release: release);
        Assert.Equal(near ? 1 : 0, seen.Hits.Count);
        Assert.Empty(seen.Of(Event));       // the client finds it out itself
    }

    static byte[] Aim(int x, int y) => Convert.FromHexString("01A800" + x.ToString("X8") + y.ToString("X8") + Slot().ToString("X8"));

    // A quarter of a circle takes a second.
    [Fact]
    public void He_turns_ninety_degrees_a_second()
    {
        if (!Ready) return;
        var s = World(1, null);
        bool asked = false;
        var seen = Play(s, 4.5, each: t =>
        {
            if (asked || t < 2) return;
            asked = true;
            Assert.Single(s.Handle(Aim(0, 220), t), m => m.AsSpan().StartsWith(Steers));
        });
        var (a, b) = (seen.Place(2.4), seen.Place(2.6));
        Assert.InRange(Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI, 35, 55);
        (a, b) = (seen.Place(3.3), seen.Place(4.3));
        Assert.InRange(Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI, 82, 105);
        Assert.Single(seen.Of(Starts));
    }

    // Its banner goes with him and stays for ten seconds where the ride ended.
    [Fact]
    public void The_banner_goes_along_and_stays_behind()
    {
        if (!Ready) return;
        var s = World(1, null);
        int speed = s.CurrentSheet().MovementPermyriad;
        double pace = Pace(s, 10);
        var at = new List<(int X, int Y)>();
        var seen = Play(s, 4.2, release: 4, each: t => { if (s.BannerOf(Chariot) is { } b) at.Add(b.Cell); if (t is > 2 and < 3.9) Assert.True(s.HasBuff(s.PlayerId, Buff, t) && s.HasBuff(s.PlayerId, Banner, t)); });
        Assert.True(at.Max(c => c.X) > 280);
        var stands = s.BannerOf(Chariot)!.Value;
        Assert.Equal(seen.Place(4.15), stands.Cell);
        Assert.InRange(stands.Until, 13.99, 14.1);
        Assert.Equal(InstanceSessionPoe2.AreaCells(45), stands.Radius, 3);
        Assert.False(s.HasBuff(s.PlayerId, Buff, 4.2));
        Assert.True(s.HasBuff(s.PlayerId, Banner, 4.2));
        Assert.Equal(pace, s.Walk.Speed, 1);
        Run(s, 4.2, 14.3);
        Assert.Null(s.BannerOf(Chariot));
        Assert.False(s.HasBuff(s.PlayerId, Banner, 14.3));
        Assert.Equal(speed, s.CurrentSheet().MovementPermyriad);
    }

    // Another skill ends the ride: nothing of it goes on, its banner stands.
    [Fact]
    public void Another_skill_ends_the_ride()
    {
        if (!Ready) return;
        var s = Fight(Chariot, 1, [], wear: [Base(5)], others: ["EarthquakePlayer"]);
        s.FillGlory(0.5);
        Play(s, 3);
        Assert.True(s.RidesChariot);
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 5, 0), 3);
        Run(s, 3.01, 3.4);
        Assert.False(s.RidesChariot);
        Assert.False(s.HasBuff(s.PlayerId, Buff, 3.4));
        Assert.NotNull(s.BannerOf(Chariot));
        var at = s.Walk.Cell(3.4);
        Run(s, 3.4, 5);
        Assert.InRange(s.Walk.Cell(5).X - at.X, 0, 3);
    }

    // "Cultural" banners' cooldowns recover twice as fast while he rides: a runemark every 0.4 s beside the first five, then every 0.8 s.
    [Fact]
    public void His_Standard_works_twice_as_fast_while_he_rides()
    {
        if (!Ready) return;
        int Made(double release)
        {
            var s = Fight(Chariot, 1, [], wear: [Base(5)], others: ["CulturalBannerKalguurPlayer"]);
            s.GroundEffectsEnabled = true;
            s.FillGlory(0.5);
            Play(s, Rides + 4.05, release: release);
            return s.Runemarks.Count;
        }
        Assert.InRange(Made(double.NaN), 5 + 9, 5 + 10);
        Assert.InRange(Made(1.1), 5 + 4, 5 + 5);
    }

    // 432 mana a minute.
    [Fact]
    public void It_costs_mana_as_long_as_it_goes_on()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Paying()
        {
            var w = World(1, null);
            w.Arrange("mana", 0.6, "off");
            w.Tick(0.9).ToList();
            w.SetPools(life: w.PlayerLife, mana: 100);
            return w;
        }
        var (s, idle) = (Paying(), Paying());
        Play(s, 3.5);
        for (double t = 1.01; t < 3.5; t += 0.01) idle.Tick(t).ToList();
        Assert.InRange(idle.PlayerMana - s.PlayerMana, 432 / 60.0 * 2.5 - 2, 432 / 60.0 * 2.5 + 2);
    }
}
