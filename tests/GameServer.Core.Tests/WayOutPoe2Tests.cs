using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The client's way out (<see cref="InstanceSessionPoe2.MonsterWayOut"/>): a pursuer that stands inside another's body walks on through it; one that stands
/// clear enters none, also when it could push the other aside and there is no room.</summary>
public sealed class WayOutPoe2Tests
{
    const int W = 12 * 23;

    static double Apart((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static Poe2Monster Of(int x, int y, int speed = 30, int size = 3, int push = 0, bool strikes = true) =>
        new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2, new MonsterObjectPoe2(x, y, 100_000, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1500, MaximumAttackDistance: 7, MovementSpeed: speed,
                MaxAgroRange: 400, ObjectSize: size, Pushiness: push), null, strikes ? new Poe2Monsters.Attack(10, 10, 1500, 7, 21391, 26777) : null);

    static InstanceSessionPoe2 World((int X, int Y) her, bool wayOut, Func<int, int, bool>? open, params Poe2Monster[] pack)
    {
        bool Open(int x, int y) => x is >= 0 and < W && y is >= 0 and < W && (open?.Invoke(x, y) ?? true);
        var cells = new byte[W * W];
        for (int k = 0; k < cells.Length; k++) cells[k] = (byte)(Open(k % W, k / W) ? 5 : 0);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: her.X, GridY: her.Y, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))),
            walkable: Open, monsters: pack) { MonsterBodiesEnabled = true, MonsterWayOut = wayOut, ChaseByOrder = true, WalkArea = Poe2Pathfinder.Area.FromGrid(cells, W, W) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    [Fact]
    public void It_is_on_by_default() => Assert.True(new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 80, GridY: 46, Life: 5800)).MonsterWayOut);

    [Theory]
    [InlineData(5, 0)]
    [InlineData(4, 2)]
    [InlineData(5, -3)]
    public void One_inside_a_body_walks_on(int dx, int dy)
    {
        double Arrives(bool wayOut)
        {
            var s = World((130, 90), wayOut, null, Of(40, 90), Of(90, 90, strikes: false));
            double t = 0;
            for (; t < 1; t += 0.033) s.Tick(t);
            s.StandsAt(0, (90 - dx, 90 - dy), t);
            for (double from = t; t < from + 6; t += 0.033)
            {
                s.Tick(t);
                if (Apart(s.MonsterCell(0, t), (130, 90)) < 16) return t - from;
            }
            return double.MaxValue;
        }
        Assert.True(Arrives(true) < 3);
        Assert.True(Arrives(false) > 5);
    }

    [Fact]
    public void A_shove_without_room_lets_nobody_in()
    {
        // The other fills the corridor's end: the heavier one comes up to it and could put it aside, but there is only wall.
        var s = World((130, 90), true, (x, y) => x < 82 && Math.Abs(y - 90) <= 4 || x > 110, Of(40, 90, push: 60), Of(77, 90, push: 20, strikes: false));
        double nearest = double.MaxValue;
        for (double t = 0; t < 5; t += 0.033)
        {
            s.Tick(t);
            nearest = Math.Min(nearest, Apart(s.MonsterCell(0, t), s.MonsterCell(1, t)));
        }
        Assert.InRange(nearest, 6, 14);
    }
}
