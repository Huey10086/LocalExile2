using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>
/// A direction pressed while an action plays that is not performed while walking (client 0x1422210a0; InstanceSessionPoe2.HeldSkills.cs):
/// against the direction held when the action began it ends the action, the glide of its clip with it, at once or at the end of its lock
/// window; every other one leaves it. Seen in the real client on 2026-12-27: Sunder's glide dropped 70 ms after its start, while the
/// server carried the player on, up to 36 cells apart. With the real game data.
/// </summary>
public class HeldAgainstActionPoe2Tests
{
    static readonly (int X, int Y) East = (180, 0), West = (-180, 0), North = (0, 180), NorthEast = (127, 127), NorthWest = (-127, 127), None = (0, 0);

    static byte[] Move((int X, int Y) way, (int X, int Y) cell)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { way.X, way.Y, cell.X, cell.Y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    // He walks the first way, uses the skill at second 1 at a place 40 cells east, and presses the second way
    // `after` seconds into it. The client reports where the server has him: what is asked is whether the server lets the action go.
    static (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Echo, (int X, int Y) Start) Use(string id, (int X, int Y) first, (int X, int Y)? second, double after)
    {
        var s = InFight(id, 20, 1);
        s.WalkRecords = false;      // the client that tells its cell with a new key only (HeldAgainstActionRecordsPoe2Tests: the other one)
        s.QueuePlayerActions = true;
        if (first != None) s.Handle(Move(first, s.PlayerCellAt(0.95)), 0.95);
        if (first != None) s.Handle(Move(first, s.PlayerCellAt(0.96)), 0.96);
        var start = s.PlayerCellAt(1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        IReadOnlyList<byte[]> echo = [];
        for (int k = 1; k <= (int)Math.Round(after * 100); k++) s.Tick(1 + k * 0.01);
        s.Handle(Release, 1 + after);
        if (second is { } way) echo = s.Handle(Move(way, s.PlayerCellAt(1 + after)), 1 + after);
        return (s, echo, start);
    }

    static bool Acts(InstanceSessionPoe2 s, double t) => (bool)Call(s, "PlayerActionInProgress", t)!;
    static bool Glides(InstanceSessionPoe2 s) => Field(s, "_backflip") is not null;

    [Fact]
    public void A_key_against_the_one_held_at_the_start_ends_Sunder_and_its_glide_at_once()
    {
        if (!Ready) return;
        foreach (var (first, second) in new[] { (East, West), (NorthEast, (-127, -127)), (West, East), (North, (0, -180)), (East, NorthWest) })
        {
            var (s, _, _) = Use("SunderPlayer", first, second, 0.06);
            Assert.False(Acts(s, 1.07), $"{first} then {second}: the action plays on");
            Assert.False(Glides(s), $"{first} then {second}: the glide goes on");
            // He walks the new way again.
            var at = s.PlayerCellAt(1.07);
            var on = s.PlayerCellAt(1.2);
            Assert.True((on.X - at.X) * second.Item1 + (on.Y - at.Y) * second.Item2 > 0, $"{first} then {second}: he stands");
        }
    }

    [Fact]
    public void A_key_with_the_one_held_at_the_start_or_the_same_one_or_none_leaves_the_glide()
    {
        if (!Ready) return;
        // How far the whole glide goes, with no key touched.
        int whole = Glided(None, null);
        Assert.True(whole >= 8, $"he glides {whole} cells");
        // The aim lies east. What counts is the way held, not the aim: from west to north-west he looks away from it all the while.
        foreach (var (first, second) in new (( int, int), (int, int)?)[] { (East, NorthEast), (West, NorthWest), (East, North), (North, West), (East, null), (West, null), (None, null) })
        {
            var (s, _, _) = Use("SunderPlayer", first, second, 0.06);
            Assert.True(Acts(s, 1.07), $"{first} then {second}: the action ended");
            Assert.True(Glides(s), $"{first} then {second}: the glide ended");
            Assert.InRange(Glided(first, second), whole - 1, whole + 1);
        }

        static int Glided((int, int) first, (int, int)? second)
        {
            var (s, _, start) = Use("SunderPlayer", first, second, 0.06);
            double t = 1.06;
            while (Glides(s) && t < 3) s.Tick(t += 0.01);
            return s.PlayerCellAt(t).X - start.X;
        }
    }

    [Fact]
    public void Where_he_stood_at_the_start_the_way_he_faces_counts()
    {
        if (!Ready) return;
        Assert.True(Acts(Use("SunderPlayer", None, East, 0.06).Session, 1.07));
        Assert.False(Acts(Use("SunderPlayer", None, West, 0.06).Session, 1.07));
    }

    [Fact]
    public void Pressed_within_the_lock_window_it_ends_the_action_when_the_window_ends()
    {
        if (!Ready) return;
        var (began, _, _) = Use("EarthshatterPlayer", East, null, 0.02);
        var (from, to) = ((double From, double To)[])Call(began, "ActionLocks", Field(began, "_playerAction")!)! is [var window] ? window : default;
        Assert.True(to > from, "no lock window");
        double End((int X, int Y)? second, double after)
        {
            var (s, _, _) = Use("EarthshatterPlayer", East, second, after);
            double t = 1 + after;
            while (Acts(s, t) && t < 4) s.Tick(t += 0.005);
            return t - 1;
        }
        double inside = Math.Round((from + to) / 2, 2), whole = End(null, inside);
        Assert.True(whole > to + 0.02, $"the action lasts {whole:0.000} s, its window ends at {to:0.000}");
        Assert.Equal(whole, End(NorthEast, inside), 3);
        Assert.InRange(End(West, inside), to, to + 0.011);
    }

    // The server makes the step itself, to a place beyond the gem's 50 cells and the hands'.
    [Fact]
    public void The_server_makes_the_step_of_a_slam()
    {
        if (!Ready) return;
        var s = InFight("EarthshatterPlayer", 20, 1);
        s.QueuePlayerActions = s.ClipMoves = true;
        var from = s.PlayerCellAt(1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 72, 0), 1);
        for (double t = 1.01; t < 1.5; t += 0.01) s.Tick(t);
        Assert.True(s.PlayerCellAt(1.5).X - from.X >= 5);
    }

    [Fact]
    public void Shrouds_dash_goes_straight_to_its_place()
    {
        if (!Ready) return;
        var s = InFight("ShroudPlayer", 20, 1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        for (double t = 1; t < 2; t += 0.01) s.Tick(t);
        Assert.Equal((240, 200), s.PlayerCellAt(2));
    }

    [Fact]
    public void Just_past_a_right_angle_the_action_ends()
    {
        if (!Ready) return;
        (int X, int Y) past = (-31, 177);       // 10 degrees
        Assert.False(Acts(Use("SunderPlayer", East, past, 0.06).Session, 1.07));
        // The echo names his cell, whatever the angle.
        foreach (var way in new[] { North, NorthEast, past })
        {
            var (s, echo, _) = Use("SunderPlayer", East, way, 0.06);
            var m = echo.Single(b => b[0] == 0 && b[1] == InstanceMovementPoe2.DirectionMoveEchoId);
            int at = 13;
            var v = new int[4];
            for (int i = 0; i < 4; i++) Assert.True(InstanceMovementPoe2.TryReadCompactInt(m, ref at, out v[i]));
            Assert.Equal(s.PlayerCellAt(1.06), (v[2], v[3]));
        }
    }
}
