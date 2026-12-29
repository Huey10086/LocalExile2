using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class ClickMovePoe2Tests
{
    static InstanceSessionPoe2 Start(Func<int, int, bool>? open = null)
    {
        var s = new InstanceSessionPoe2(new(200, 200, 100), walkSpeed: 10, walkable: open);
        if (open != null) s.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => open(x, y) ? 255 : 0);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    static byte[] Click(int x, int y) => Convert.FromHexString($"01A500200029090400FF00{x:X8}{y:X8}");

    [Fact]
    public void Click_walks_to_the_cell_even_after_release_and_stops_once()
    {
        var s = Start();
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 109, 0, 200, 200), Assert.Single(s.Handle(Click(10, 0), 0)));
        s.Handle(Convert.FromHexString("01AD002000290900"), .05);
        Assert.Equal((205, 200), s.Walk.Cell(.5));
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 0, 0, 210, 200), Assert.Single(s.Tick(1.25)));
        Assert.Empty(s.Tick(3));
        Assert.Equal((210, 200), s.Walk.Cell(3));
    }

    // The patched client repeats a held direction only (patch_walk_record.py): a walk by mouse has none, so the server walks it as ever,
    // a click and a button held alike, also after a walk by records.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_walk_by_mouse_is_the_servers_also_for_a_client_that_sends_records(bool letGo)
    {
        InstanceSessionPoe2 plain = Start(), patched = Start();
        patched.Walk.ByRecords = true;
        foreach (var s in new[] { plain, patched })
        {
            s.Handle(Click(20, 0), 0);
            if (letGo) s.Handle(Convert.FromHexString("01AD002000290900"), .05);
        }
        for (int k = 2; k <= 30; k++)
        {
            plain.Tick(k * 0.033);
            patched.Tick(k * 0.033);
            Assert.Equal(plain.Walk.Cell(k * 0.033), patched.Walk.Cell(k * 0.033));
        }
        Assert.True(patched.Walk.Cell(1).X >= 209);
    }

    [Fact]
    public void A_delayed_direction_report_does_not_rewind_an_active_click()
    {
        var s = Start();
        s.Handle(Click(40, 0), 0);
        var input = Convert.FromHexString("00630080B40080C880C800");
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 180, 0, 210, 200),
            Assert.Single(s.Handle(input, 1)));
        Assert.Equal((220, 200), s.Walk.Cell(2));
    }

    [Fact]
    public void New_click_redirects_and_keyboard_takes_over()
    {
        var s = Start();
        s.Handle(Click(10, 0), 0);
        s.Handle(Click(0, -10), .5);
        Assert.Equal((205, 195), s.Walk.Cell(1));
        s.Handle(Convert.FromHexString("00630080B400000000"), 1);
        Assert.Empty(s.Tick(3));
        Assert.Equal((225, 195), s.Walk.Cell(3));
    }

    [Fact]
    public void Move_is_selectable_on_login_and_survives_rejoin_in_the_left_mouse_slot()
    {
        IReadOnlyList<int>? saved = null;
        var ready = Convert.FromHexString("009A003533F5D53A64F181");
        var s = new InstanceSessionPoe2(new(200, 200, 100), onSkillSlots: slots => saved = slots);
        Assert.Contains(s.Handle(ready, 0), m => m.SequenceEqual(GamepadSkillBarPoe2Tests.UnarmedList([])));
        var bind = s.Handle(Convert.FromHexString("005C000020002909"), .1);
        Assert.Equal(InstanceProtocolPoe2.SkillList([(0x20002909, 1)], merge: true), Assert.Single(bind));
        Assert.NotNull(saved);
        var joined = new InstanceSessionPoe2(new(200, 200, 100), skillSlots: saved);
        Assert.Contains(joined.Handle(ready, 0), m => m.SequenceEqual(GamepadSkillBarPoe2Tests.UnarmedList([], moveBound: true)));
        Assert.Equal(InstanceProtocolPoe2.SkillList([(0x20002909, 0)], merge: true),
            Assert.Single(joined.Handle(Convert.FromHexString("005C000000000000"), 1)));
    }

    [Theory]
    [InlineData("01AD002000290900")]
    [InlineData("01AC00")]
    public void Held_cursor_redirects_until_release(string release)
    {
        var s = Start();
        s.Handle(Click(10, 0), 0);
        s.Handle(Convert.FromHexString("01A900000000CD000000D220002909"), .5);
        s.Handle(Convert.FromHexString(release), .55);
        s.Handle(Convert.FromHexString("01A800000000140000000020002909"), .6);
        s.Tick(2);
        Assert.Equal((205, 210), s.Walk.Cell(2));
    }

    [Fact]
    public void A_long_click_refreshes_the_client_target_before_it_runs_out()
    {
        var s = Start();
        s.Handle(Click(40, 0), 0);
        Assert.Empty(s.Tick(.5));
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 180, 0, 208, 200), Assert.Single(s.Tick(.8)));
        Assert.Empty(s.Tick(.81));
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 0, 0, 240, 200), Assert.Single(s.Tick(4)));
    }

    [Fact]
    public void A_new_wall_stops_the_walk_instead_of_running_in_place()
    {
        bool blocked = false;
        var s = Start((x, _) => !blocked || x < 203);
        s.Handle(Click(40, 0), 0);
        blocked = true;
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 0, 0, 202, 200), Assert.Single(s.Tick(.4)));
        Assert.False(s.Walk.Walking);
        Assert.Empty(s.Tick(.5));
        s.Handle(Click(-5, 0), .6);
        s.Tick(1.2);
        Assert.Equal((197, 200), s.Walk.Cell(1.2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_short_click_around_a_long_wall_only_uses_a_complete_detour(bool sealedWall)
    {
        bool Open(int x, int y) => x != 205 || (!sealedWall && y >= 220);
        var s = Start(Open);
        var area = new Poe2Pathfinder.Area(460, 460, (x, y) => Open(x, y) ? 255 : 0);
        var first = Poe2Pathfinder.Find(area, (200, 200), (210, 200), 0, Poe2ClientReach.Player.Size, monster: false, player: true);
        Assert.False(first.Reached);
        s.Handle(Click(10, 0), 0);
        s.Handle(Convert.FromHexString("01AD002000290900"), .05);
        for (int k = 1; k <= 160; k++)
        {
            s.Tick(k * .05);
            var p = s.Walk.Cell(k * .05);
            Assert.True(Open(p.X, p.Y));
        }
        Assert.Equal(sealedWall ? first.End((200, 200)) : (210, 200), s.Walk.Cell(8));
    }

    [Fact]
    public void Route_goes_around_a_wall()
    {
        var s = Start((x, y) => x != 210 || y > 205);
        s.Handle(Click(20, 0), 0);
        for (int i = 1; i <= 150; i++)
        {
            s.Tick(i / 30.0);
            var cell = s.Walk.Cell(i / 30.0);
            Assert.True(cell.X != 210 || cell.Y > 205);
        }
        Assert.Equal((220, 200), s.Walk.Cell(5));
    }

    [Fact]
    public void A_redirected_click_let_go_before_the_turn_keeps_its_last_place()
    {
        var s = Start((x, y) => x != 210 || y > 205);
        s.Handle(Click(20, 0), 0);
        s.Tick(.2);
        var at = s.Walk.Cell(.4);
        s.Handle(Convert.FromHexString($"01A900{218:X8}{190:X8}20002909"), .4);   // the cursor to (218, 190)
        s.Handle(Convert.FromHexString("01AD002000290900"), .45);
        s.Handle(Convert.FromHexString("01A800000000140000000020002909"), .5);                    // too late
        var sent = new List<byte[]>();
        for (double t = .5; t < 12; t += 1 / 30.0)
        {
            sent.AddRange(s.Tick(t));
            var cell = s.Walk.Cell(t);
            Assert.True(cell.X != 210 || cell.Y > 205);
        }
        Assert.Equal((218, 190), s.Walk.Cell(12));
        Assert.Single(sent, m => m.SequenceEqual(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 0, 0, 218, 190)));
        Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceMovementPoe2.DirectionMoveEcho(s.PlayerId, 0, 0, 220, 200)));
    }
}
