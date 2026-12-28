using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>The cell a client puts in its 0x63 against the server's own estimate (InstanceSessionPoe2.ClientTrailSeconds).</summary>
public sealed class WalkTrailPoe2Tests
{
    static InstanceSessionPoe2 InWorld()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static byte[] Move(int dx, int dy, int x, int y)
    {
        var move = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int value in new[] { dx, dy, x, y }) InstanceProtocol.CompactInt(move, value);
        return move.U8(0).ToArray();
    }

    [Fact]
    public void A_turn_reported_from_a_frame_ago_is_walked_from_where_the_player_is_now()
    {
        // The lab's jumps of 3 cells (2026-12-24): the echo put the turn on the reported cell's line, and the client, already
        // further on, was drawn aside onto it.
        var session = InWorld();
        session.Handle(Move(180, 0, 0, 0), 0);
        var here = session.Walk.Cell(1);
        Assert.Equal((237, 200), here);

        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(0x1000, 0, 180, 237, 200), session.Handle(Move(0, 180, 234, 200), 1).Single());
        Assert.Equal((237, 237), session.Walk.Cell(2));
    }

    [Theory]
    [InlineData(230, 200)]   // further back than the trail
    [InlineData(239, 200)]   // ahead
    [InlineData(235, 203)]   // beside the way
    public void A_cell_off_the_way_just_walked_is_the_client_s_place(int x, int y)
    {
        var session = InWorld();
        session.Handle(Move(180, 0, 0, 0), 0);
        Assert.Equal((237, 200), session.Walk.Cell(1));

        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(0x1000, 0, 180, x, y), session.Handle(Move(0, 180, x, y), 1).Single());
    }

    [Fact]
    public void The_trail_goes_round_a_corner_and_ends_with_a_new_place()
    {
        var walk = new DirectionWalk(200, 200);
        walk.Turn(1, 0, 0);
        walk.Turn(0, 1, 1);
        Assert.True(walk.Passed(235, 200, 0.1, 1.04));
        Assert.False(walk.Passed(235, 200, 0.1, 1.5));
        Assert.False(walk.Passed(250, 200, 0.1, 1.5));
    }
}
