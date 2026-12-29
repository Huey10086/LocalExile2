using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What can come between a click on a stair and its arrival (InstanceSessionPoe2.InArea.cs): the player's own ice on
/// the landing, and a walk order after the click.</summary>
public class InAreaStairClicksPoe2Tests
{
    static readonly (int X, int Y) Stair = (200, 200), Partner = (400, 400);

    static InstanceSessionPoe2 World(int x)
    {
        var manor = Poe2Areas.ById("G1_15")!;
        AreaTransitionObjectPoe2[] exits =
            [new(Stair.X, Stair.Y, manor.Hash, InAreaTarget: Partner), new(Partner.X, Partner.Y, manor.Hash, InAreaTarget: Stair)];
        var s = new InstanceSessionPoe2(new(x, 200, 100), area: manor, exits: exits, walkable: (_, _) => true)
        {
            WalkArea = new Poe2Pathfinder.Area(512, 512, (_, _) => 255),
        };
        s.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        s.Tick(0);
        return s;
    }

    static void Click(InstanceSessionPoe2 s, double now) =>
        Assert.NotEmpty(s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}{Stair.X:X8}{Stair.Y:X8}"), now));

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<byte[]>();
        for (double t = from; t < to; t += 0.02) sent.AddRange(s.Tick(t));
        return sent;
    }

    // A crystal of the player's Frost Wall, without the generated gem data.
    static void Ice(InstanceSessionPoe2 s, (int X, int Y) cell, double until)
    {
        var type = typeof(InstanceSessionPoe2).GetNestedType("IceSegment", BindingFlags.NonPublic)!;
        ((IList)WornStats.Get(s, "_iceWall")!).Add(Activator.CreateInstance(type, null, cell, 0.0, until, 100.0));
    }

    // The player's walk passes his own crystals, so one on the partner's cell does not keep him from it either.
    [Theory]
    [InlineData(140)]
    [InlineData(190)]
    public void The_players_ice_on_the_landing_does_not_stop_a_stair(int x)
    {
        var s = World(x);
        Ice(s, Partner, 60);
        Click(s, 0.1);
        var sent = Run(s, 0.12, 5);
        Assert.Equal(Partner, Assert.Single(s.InAreaTaken).To);
        Assert.Equal(Partner, s.Walk.Cell(5));
        Assert.Single(sent, m => m.SequenceEqual(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, Partner.X, Partner.Y)));
        Assert.Single(s.FrostWallCrystals);

        // He walks off through it, and back over its cell.
        foreach (int to in new[] { 30, -60 })
        {
            double t = to > 0 ? 5 : 8;
            var here = s.Walk.Cell(t);
            s.Handle(Convert.FromHexString($"01A500200029090400FF00{to:X8}00000000"), t);
            s.Handle(Convert.FromHexString("01AD002000290900"), t + 0.03);
            Run(s, t + 0.05, t + 3);
            Assert.InRange(s.Walk.Cell(t + 3).X, here.X + to - 1, here.X + to + 1);
        }
    }

    // Live on 1.0.1: 70 ms after a click on a stair the client sent a press of the move button on open ground, and let it go 32 ms later.
    // The later order counts: he walks there, past the stair too, and takes it only with the next click.
    [Theory]
    [InlineData(-68)]
    [InlineData(36)]
    public void A_walk_order_after_the_click_ends_the_way_to_the_stair(int dx)
    {
        var s = World(263);
        Click(s, 0.1);
        Run(s, 0.12, 0.17);
        int from = s.Walk.Cell(0.17).X;
        s.Handle(Convert.FromHexString($"01A500200029090400FF00{dx:X8}00000000"), 0.17);
        s.Handle(Convert.FromHexString("01AD002000290900"), 0.202);
        Run(s, 0.22, 6);
        Assert.Empty(s.InAreaTaken);
        Assert.InRange(s.Walk.Cell(6).X, from + dx - 1, from + dx + 1);

        Click(s, 6.1);
        Run(s, 6.12, 12);
        Assert.Equal(Partner, Assert.Single(s.InAreaTaken).To);
    }
}
