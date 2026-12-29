using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Monsters that have not noticed her wander about their place, slowly, and notice her from their variety's MinAgroRange (InstanceSessionPoe2.Wander.cs).</summary>
public class WanderPoe2Tests
{
    static InstanceSessionPoe2 Session(int cells, Func<int, int, bool>? walkable, int least = 40, string id = "Metadata/Monsters/Test", MonsterKit? kit = null)
    {
        var kind = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1, MonsterObjectPoe2.BaseComponents, MovementSpeed: 20, MaxAgroRange: 105, MinAgroRange: least, MaximumAttackDistance: 6);
        return new(new PlayerObjectPoe2(GridX: 1000 - cells, GridY: 1000, Life: 100_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [new(id, 1, 3, new MonsterObjectPoe2(1000, 1000, 1000, MonsterObjectPoe2.BaseComponents), kind,
                Attack: new Poe2Monsters.Attack(1, 1, 1000, 6, 1, 1)) { Kit = kit }], walkable: walkable, random: new Random(7));
    }

    static (List<(double At, double X, double Y)> Way, List<byte[]> Sent) Run(InstanceSessionPoe2 s, double seconds)
    {
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var way = new List<(double, double, double)>();
        var sent = new List<byte[]>();
        for (double t = 0; t < seconds; t += 0.05)
        {
            sent.AddRange(s.Tick(t));
            var (x, y) = s.MonsterPosition(0, t);
            way.Add((t, x, y));
        }
        return (way, sent);
    }

    [Fact]
    public void Far_from_her_it_takes_short_slow_walks_about_its_place()
    {
        var s = Session(80, (_, _) => true);
        var (way, sent) = Run(s, 200);
        Assert.All(way, w => Assert.InRange(Math.Sqrt((w.X - 1000) * (w.X - 1000) + (w.Y - 1000) * (w.Y - 1000)), 0, 18));
        var steps = way.Zip(way.Skip(1), (a, b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) / (b.At - a.At)).ToList();
        Assert.InRange(steps.Where(v => v > 5).Average(), 12, 15);     // 0.7 of 20
        int walks = steps.Zip(steps.Skip(1), (a, b) => a < 0.1 && b > 1 ? 1 : 0).Sum();
        Assert.InRange(walks, 15, 45);                                 // one in about 7 s
        var told = sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0))
            .Select(GearSpiritPoe2Tests.StatsOf).Where(x => x.ContainsKey(0xed)).ToList();
        Assert.Equal(-3000, Assert.Single(told)[0xed]);
    }

    // Recorded, 1,341 walks: none under 4 cells, where the client may stay standing.
    [Fact]
    public void None_is_shorter_than_the_recorded_ones()
    {
        var s = Session(80, (_, _) => true);
        var (way, _) = Run(s, 1500);
        var stands = new List<(double X, double Y)>();
        foreach (var (a, b) in way.Zip(way.Skip(1))) if ((a.X, a.Y) == (b.X, b.Y) && (stands.Count == 0 || stands[^1] != (a.X, a.Y))) stands.Add((a.X, a.Y));
        Assert.InRange(stands.Count, 60, 400);
        Assert.All(stands.Zip(stands.Skip(1)), p => Assert.True(Math.Sqrt(Math.Pow(p.First.X - p.Second.X, 2) + Math.Pow(p.First.Y - p.Second.Y, 2)) >= 4));
    }

    // Recorded: kinds whose Pathfinding is immobile (20) and the bloom serpents in the ground begin none.
    [Fact]
    public void Those_that_keep_their_place_do_not_wander()
    {
        var kit = new MonsterKit("Metadata/Monsters/Test", true, null, false, false, 0, [], [], [], null, null);
        Assert.Single(Run(Session(80, (_, _) => true, kit: kit), 200).Way.Select(w => (w.X, w.Y)).Distinct());
        Assert.Single(Run(Session(80, (_, _) => true, id: "Metadata/Monsters/SnakeFlowerMan/BloomSerpentEmerge1"), 200).Way.Select(w => (w.X, w.Y)).Distinct());
    }

    [Theory]
    [InlineData(38, true)]
    [InlineData(80, false)]     // within MaxAgroRange, 105
    public void It_notices_her_from_its_least_range(int cells, bool comes)
    {
        var s = Session(cells, (_, _) => true);
        var (way, _) = Run(s, 6);
        Assert.Equal(comes, way.Any(w => w.X < 1000 - 19));
    }

    [Fact]
    public void One_that_wandered_chases_her_at_its_whole_speed()
    {
        var s = Session(60, (_, _) => true, least: 30);
        Run(s, 60);
        Assert.Equal(InstanceSessionPoe2.WanderSpeed, s.MonsterMoveSpeed(0, 60), 3);
        ((DirectionWalk)typeof(InstanceSessionPoe2).GetProperty("Walk", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!).Place(975, 1000, 60);
        for (double t = 60; t < 61; t += 0.05) s.Tick(t).ToList();
        Assert.Equal(1, s.MonsterMoveSpeed(0, 61), 3);
    }

    [Fact]
    public void It_does_not_walk_into_walls()
    {
        var (way, _) = Run(Session(80, (x, _) => x <= 1003), 200);
        Assert.All(way, w => Assert.True(w.X < 1004));
        Assert.Contains(way, w => w.X < 995);
    }
}
