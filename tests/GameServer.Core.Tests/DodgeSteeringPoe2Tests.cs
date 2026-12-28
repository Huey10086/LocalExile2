using GameServer.Core.World;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

public class DodgeSteeringPoe2Tests
{
    static InstanceSessionPoe2 RollEast(Func<int, int, bool>? walkable = null, bool moving = true,
        IReadOnlyList<ServerObjectPoe2>? objects = null, bool wasd = false)
    {
        var skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: skills),
            walkable: walkable, serverObjects: objects);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        if (wasd) session.Handle([0, 0x62, 0, 1], 0);
        if (moving) session.Handle(Move(180, 0), 0);
        session.Handle(Convert.FromHexString("01A500000001030400FF000000001000000000"), 0);
        session.Handle(Convert.FromHexString("02E60000"), 0.1);   // tap, no sprint
        return session;
    }

    static byte[] Move(int dx, int dy, int x = 0, int y = 0)
    {
        var writer = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int value in new[] { dx, dy, x, y }) InstanceProtocol.CompactInt(writer, value);
        return writer.U8(0).ToArray();
    }

    [Theory]
    [InlineData(0, 180)]
    [InlineData(127, 127)]
    [InlineData(-180, 0)]
    [InlineData(0, 0)]
    public void A_key_changed_or_let_go_in_a_roll_does_not_change_it_and_counts_from_its_end_on(int dx, int dy)
    {
        var session = RollEast();
        var echo = session.Handle(Move(dx, dy), 0.5);
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(0x1000, dx, dy, 235, 200), echo.Single());
        var end = session.RollEnd!.Value;
        Assert.Equal((246, 200), end);
        Assert.True(session.Rolling(0.95));
        session.Tick(1);
        Assert.False(session.Rolling(1));
        Assert.Equal(end, session.Walk.Cell(1));
        Assert.Equal((end.X + (dx, dy) switch { (127, _) => 26, (-180, _) => -37, _ => 0 }, end.Y + (dx, dy) switch { (127, _) => 26, (0, 180) => 37, _ => 0 }), session.Walk.Cell(2));
    }

    // WASD (C→S 0x62 mode 1): the client turns the roll to the keys held, back the way it came too, for the distance it has left.
    [Theory]
    [InlineData(true, 0, 180, 235, 211)]
    [InlineData(true, -180, 0, 224, 200)]
    [InlineData(false, 0, 180, 235, 211)]       // also one from standing
    public void With_wasd_the_rest_of_a_roll_goes_the_way_of_the_keys(bool moving, int dx, int dy, int x, int y)
    {
        var session = RollEast(moving: moving, wasd: true);
        session.Handle(Move(dx, dy), 0.5);
        Assert.Equal((x, y), session.RollEnd);
        Assert.True(session.Rolling(0.95));
        session.Tick(1);
        Assert.False(session.Rolling(1));
        Assert.Equal((x, y), session.Walk.Cell(1));
    }

    // The stick turns it likewise.
    [Fact]
    public void With_a_gamepad_the_rest_of_a_roll_goes_the_way_of_the_stick()
    {
        if (!Protocol.Poe2Build.Is101) return;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)))) { ClientDevice = PlayerInputPoe2.Gamepad };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Handle(Move(180, 0), 0);
        var sent = session.Handle(Convert.FromHexString("01A500000001030400FF000000001000000000"), 0);
        Assert.Contains(sent, m => m.AsSpan().IndexOf(new BlobWriter().Stats([(InstanceSessionPoe2.RollFollowsKeysStat, 1)]).ToArray().AsSpan(1)) >= 0);
        session.Handle(Move(0, 180), 0.5);
        Assert.Equal((235, 211), session.RollEnd);
    }

    [Fact]
    public void With_wasd_letting_go_of_the_keys_keeps_the_way_and_turning_wins_no_distance()
    {
        var session = RollEast(wasd: true);
        session.Handle(Move(0, 0), 0.3);
        Assert.Equal((246, 200), session.RollEnd);
        double cells = 0;
        var at = session.Walk.Cell(0.3);
        for (int i = 0; i < 14; i++)
        {
            double now = 0.3 + (i + 1) * 0.05;
            session.Handle(i % 2 == 0 ? Move(0, 180) : Move(180, 0), now);
            var to = session.Walk.Cell(now);
            cells += Math.Abs(to.X - at.X) + Math.Abs(to.Y - at.Y);
            at = to;
        }
        session.Tick(1);
        Assert.InRange(cells, 0, 46 - 25 + 2);     // a roll has gone some 25 of its 46 cells after 0.3 s
        Assert.False(session.Rolling(1));
    }

    [Fact]
    public void A_wasd_roll_turned_into_a_wall_does_not_cross_it()
    {
        var session = RollEast((_, y) => y != 205, wasd: true);
        session.Handle(Move(0, 180), 0.5);
        session.Tick(1);
        Assert.InRange(session.Walk.Cell(1).Y, 200, 204);
    }

    // The stat the game's own roll has (dynamic_target_updating_prioritises_movement_vector) goes out before the first roll with
    // WASD, and is taken back with click-to-move.
    [Fact]
    public void The_client_is_told_that_the_keys_steer_only_with_wasd()
    {
        var skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: skills));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        IReadOnlyList<byte[]> Roll(double now) => session.Handle(Convert.FromHexString("01A500000001030400FF000000001000000000"), now);
        byte[] Record(bool steers) => InstanceGemsPoe2.ActorSkills(session.PlayerId, [skills.First(s => s.Id == Poe2StartingSkills.DodgeRollId) with
            { Stats = [.. InstanceSessionPoe2.DodgeRollRecordStats.Concat(steers ? [(InstanceSessionPoe2.RollFollowsKeysStat, 1)] : Array.Empty<(uint, int)>()).OrderBy(s => s.Item1)] }]);

        Assert.Single(Roll(0));
        session.Handle([0, 0x62, 0, 1], 1.5);
        var first = Roll(2);
        Assert.Equal((2, Convert.ToHexString(Record(true))), (first.Count, Convert.ToHexString(first[0])));
        Assert.Single(Roll(4));
        session.Handle([0, 0x62, 0, 0], 5.5);
        Assert.Equal(Convert.ToHexString(Record(false)), Convert.ToHexString(Roll(6)[0]));
    }

    // The client lets a skill cut a roll from its lock window's end on (0.8 of the clip), a walk never.
    [Fact]
    public void A_shot_or_a_punch_in_a_roll_waits_for_its_lock_window_and_starts_where_the_roll_is()
    {
        if (!SkillsWestWorldPoe2.Ready) return;     // the lock window is the game data's
        var session = RollEast();
        session.PlayerClips = PresetWorldPoe2.Clips;
        session.Handle(Move(0, 0), 0.3);
        Assert.DoesNotContain(session.Handle(PresetWorldPoe2.UseAt(PunchOf(session), 5, 0), 0.6), Starts);
        var end = session.RollEnd;
        for (double t = 0.62; t < 0.79; t += 0.02) Assert.DoesNotContain(session.Tick(t), Starts);
        Assert.Equal((end, true), (session.RollEnd, session.Rolling(0.79)));
        var before = session.Walk.Cell(0.79);
        var sent = new List<byte[]>();
        for (double t = 0.8; t < 0.9 && !sent.Any(m => Starts(m)); t += 0.02) sent.AddRange(session.Tick(t));
        Assert.Contains(sent, Starts);
        Assert.InRange(session.Walk.Cell(0.9).X - before.X, 0, 3);
        Assert.Equal(200, session.Walk.Cell(0.9).Y);
    }

    static bool Starts(byte[] m) => m.Length > 2 && (m[0] << 8 | m[1]) == InstanceSkillsPoe2.ActionStartedId;

    static uint PunchOf(InstanceSessionPoe2 session) => Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))[0].Id;

    [Fact]
    public void Stop_and_repeated_keys_do_not_refresh_the_roll_or_its_distance()
    {
        var session = RollEast();
        // The client's cell of a frame ago, one behind on the way rolled: the roll keeps its own place.
        session.Handle(Move(0, -180, 234, 200), 0.5);
        Assert.Equal((235, 200), session.Walk.Cell(0.5));
        var end = session.RollEnd;
        Assert.Equal((246, 200), end);
        session.Handle(Move(0, -180), 0.6);
        session.Handle(Move(-180, 0), 0.7);
        session.Handle(Move(0, 0), 0.8);
        Assert.Equal(end, session.RollEnd);
        session.Tick(1);
        Assert.False(session.Rolling(1));
        Assert.Equal(end, session.Walk.Cell(2));
    }

    [Fact]
    public void Stationary_and_non_keyboard_rolls_keep_their_aim()
    {
        var stationary = RollEast(moving: false);
        stationary.Handle(Move(0, 180), 0.5);
        Assert.Equal((246, 200), stationary.RollEnd);
        var moving = RollEast();
        moving.Handle(Move(75, 163), 0.5);
        Assert.Equal((246, 200), moving.RollEnd);
    }

    [Fact]
    public void Turning_and_client_cell_reports_cannot_cross_a_thin_wall()
    {
        var session = RollEast((_, y) => y != 205);
        session.Handle(Move(0, 180, 235, 206), 0.5);
        Assert.Equal((235, 200), session.Walk.Cell(0.5));
        Assert.Equal((246, 200), session.RollEnd);
        session.Handle(Move(0, 0), 0.6);
        session.Tick(1);
        Assert.Equal((246, 200), session.Walk.Cell(1));
    }

    [Fact]
    public void A_walking_client_s_reported_cell_is_not_taken_in_a_wall()
    {
        var skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: skills),
            walkable: (x, _) => x < 210);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);

        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(0x1000, 180, 0, 200, 200), session.Handle(Move(180, 0, 212, 200), 0).Single());
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(0x1000, 0, 180, 205, 201), session.Handle(Move(0, 180, 205, 201), 0).Single());
    }

    [Fact]
    public void The_checkpoint_footprint_stops_a_roll_where_it_stops_a_walk()
    {
        var session = RollEast(objects: [new ServerObjectPoe2(ServerObjectPoe2.CheckpointPath, 220, 200, ["Positioned"])]);
        int last = InstanceSessionPoe2.CheckpointsBlockWalk ? 219 - InstanceSessionPoe2.CheckpointFootprint : 246;
        Assert.Equal((last, 200), session.RollEnd);
    }

    [Fact]
    public void A_diagonal_roll_passes_between_two_blocked_cells_as_the_client_s_line_does()
    {
        // The client cuts a roll's end by a line over the cells that does not look beside a diagonal step (0x141edfe30).
        var session = RollEast((x, y) => (x, y) is not ((201, 200) or (200, 201)), moving: false);
        session.Tick(1);
        session.Handle(Move(127, 127), 1);
        session.Handle(Convert.FromHexString("01A500000001030400FF000000001000000000"), 1);
        Assert.Equal((233, 233), session.RollEnd);
    }

    [Fact]
    public void A_click_made_in_a_roll_walks_round_the_wall_from_where_the_roll_ended()
    {
        bool Open(int x, int y) => x != 260 || y is < 190 or > 215;
        var session = RollEast(Open);
        session.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => Open(x, y) ? 255 : 0);
        session.Handle(Move(0, 180), 0.3);
        session.Handle(Convert.FromHexString($"01A500200029090400FF00{45:X8}{0:X8}"), 0.5);
        session.Handle(Convert.FromHexString("01AD002000290900"), 0.55);
        (int X, int Y) last = session.Walk.Cell(0.55);
        for (double t = 0.58; t < 6; t += 0.02)
        {
            session.Tick(t);
            var cell = session.Walk.Cell(t);
            Assert.True(Open(cell.X, cell.Y), $"in the wall at {cell}");
            Assert.True(Math.Max(Math.Abs(cell.X - last.X), Math.Abs(cell.Y - last.Y)) <= 3, $"a jump from {last} to {cell} at {t}");
            last = cell;
        }
        Assert.True(last.X > 262 && !session.Walk.Walking, last.ToString());
    }
}
