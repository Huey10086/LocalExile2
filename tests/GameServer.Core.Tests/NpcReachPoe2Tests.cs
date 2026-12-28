using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The walk up to an NPC.</summary>
public class NpcReachPoe2Tests
{
    const string Folder = "Metadata/NPC/Four_Act1/";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static ServerObjectPoe2 Npc(string name, int x, params (string Name, int Value)[] states) => new(Folder + name, x, 200,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
        SharedStates: [.. states.Select(s => s.Value)]) { StateDefaults = [.. states.Select(s => (s.Name, s.Value))] };

    // With a gamepad the client talks from 30 cells and the sizes away instead of 13 (0x141c35e40), an object's own mouse distance left out.
    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    public void A_gamepad_player_talks_from_farther_away(int mouseDistance)
    {
        if (!Poe2Build.Is101) return;
        double Stop(byte device)
        {
            var npc = Npc("Una", 300) with { Interaction = new(4, mouseDistance) };
            var session = new InstanceSessionPoe2(new(200, 200, 100), walkSpeed: 10, serverObjects: [npc], area: Poe2Areas.ById("G1_town")) { ClientDevice = device };
            session.Handle(AreaGenerated, 0);
            return 300 - WalkUp(session).Cells[^1].X;
        }
        double size = 4, own = Poe2ClientReach.Player.Size;
        Assert.InRange(Stop(PlayerInputPoe2.Gamepad) - (size + own + 30), -2, 2 * size + 2);
        Assert.InRange(Stop(1) - (Math.Max(size + 13, mouseDistance) + own), -2, 2 * size + 2);
    }

    static InstanceSessionPoe2 Session(Func<int, int, bool>? open, ServerObjectPoe2 npc)
    {
        var session = new InstanceSessionPoe2(new(200, 200, 100), walkSpeed: 10, walkable: open, serverObjects: [npc], area: Poe2Areas.ById("G1_town"));
        if (open is not null) session.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => open(x, y) ? 255 : 0);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    // Walks up to the NPC; the cells the estimate goes through and when the dialogue opens.
    static (List<(int X, int Y)> Cells, double Time) WalkUp(InstanceSessionPoe2 session)
    {
        uint npc = session.ServerObjectId(0);
        session.Handle(Click(npc), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        var cells = new List<(int X, int Y)>();
        for (double t = 0; t < 30; t += 0.05)
        {
            session.Tick(t);
            if (session.TalkingTo == npc) return ([.. cells, session.Walk.Cell(t)], t);
            cells.Add(SceneSetup.CellOnTheWay(session, t));
        }
        throw new Xunit.Sdk.XunitException("no dialogue opened");
    }

    static double Distance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void The_walk_up_to_an_npc_goes_round_a_wall()
    {
        // A wall across the straight way, open 20 cells to the north.
        static bool Open(int x, int y) => x is < 215 or > 217 || y < 180;
        var (cells, time) = WalkUp(Session(Open, Npc("Una", 235)));

        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"in the wall at {c}"));
        var una = Npc("Una", 235);
        Assert.True(Poe2ClientReach.InRange(cells[^1], (235, 200), 0, Poe2ClientReach.InteractionMaximum(una.InteractionSize, una.InteractionDistance),
            Poe2ClientReach.Player, Poe2ClientReach.Body.Monster(una.InteractionSize), needsLineOfSight: false), $"out of range at {cells[^1]}");
        Assert.True(cells[^1].X > 217, $"still behind the wall at {cells[^1]}");
        Assert.InRange(time, 3, 5);   // 32 cells round the wall at 10 a second, not the straight 13
    }

    [Fact]
    public void An_npc_behind_a_wall_within_reach_is_walked_round_to()
    {
        static bool Open(int x, int y) => x != 205 || y < 190;
        var (cells, _) = WalkUp(Session(Open, Npc("Una", 210)));

        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"in the wall at {c}"));
        Assert.NotEqual((200, 200), cells[^1]);
    }

    [Fact]
    public void A_notice_that_hangs_in_a_wall_is_read_from_the_ground_before_it()
    {
        // The notice 20 cells inside the wall: no cell is in reach with a clear line, so the walk ends at the wall.
        static bool Open(int x, int y) => x < 230;
        var (cells, _) = WalkUp(Session(Open, Npc("ClearfellPosting1", 250)));

        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"in the wall at {c}"));
        // The path search's own fallback cell, not always the very nearest one.
        Assert.Equal(229, cells[^1].X);
        Assert.InRange(cells[^1].Y, 190, 210);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void On_a_way_that_bends_the_estimate_keeps_the_walk_speed(int seconds)
    {
        // A corridor 45 cells east, then diagonally: a diagonal step is as many cells as a straight one, but longer.
        static bool Open(int x, int y) => x < 245 ? Math.Abs(y - 200) <= 1 : Math.Abs(x - 245 - (y - 200)) <= 2;
        var session = Session(Open, Npc("Una", 295) with { GridY = 250 });
        session.Handle(Click(session.ServerObjectId(0)), 0);

        var read = SceneSetup.CellOnTheWay(session, seconds);
        session.Handle(WalkEast, seconds);
        var at = session.Walk.Cell(seconds);
        Assert.Equal(read, at);
        // Still before the bend, so the straight distance is the way walked.
        Assert.InRange(Distance((200, 200), at), 10 * seconds - 1, 10 * seconds + 1);
    }

    [Fact]
    public void A_move_on_the_way_round_leaves_the_player_on_the_way()
    {
        static bool Open(int x, int y) => x is < 215 or > 217 || y < 180;
        var session = Session(Open, Npc("Una", 235));
        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Handle(WalkEast, 2);

        var at = session.Walk.Cell(2);
        Assert.True(Open(at.X, at.Y) && at.Y < 195, $"at {at}");
        session.Tick(20);
        Assert.Equal(0u, session.TalkingTo);
    }
}
