using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>
/// HeldAgainstActionPoe2Tests with a client that sends walk records (InstanceSessionPoe2.WalkRecords.cs): what its cells say of a dash,
/// a glide, a slam's step and of an action it has ended or never begun. With the real game data.
/// </summary>
public class HeldAgainstActionRecordsPoe2Tests
{
    static readonly (int X, int Y) East = (180, 0), North = (0, 180), NorthEast = (127, 127), NorthWest = (-127, 127), None = (0, 0);

    static byte[] Move((int X, int Y) way, (int X, int Y) cell)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { way.X, way.Y, cell.X, cell.Y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    // He walks the first way by the client's records, uses the skill at second 1 at a place 40 cells east, and presses the second way
    // `after` seconds into it. The client reports where the server has him: what is asked is whether the server lets the action go.
    static (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Echo, (int X, int Y) Start) Use(string id, (int X, int Y) first, (int X, int Y)? second, double after, bool records = true)
    {
        var s = InFight(id, 20, 1);
        s.Walk.ByRecords = s.WalkRecords = records;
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
    public void A_dash_goes_where_the_client_says()
    {
        if (!Ready) return;
        double began = 0;
        InstanceSessionPoe2 Dashing()
        {
            var s = InFight("ShroudPlayer", 20, 1);
            s.Walk.ByRecords = s.WalkRecords = s.QueuePlayerActions = true;
            s.Handle(Move(East, s.PlayerCellAt(0.95)), 0.95);
            s.Handle(Move(East, s.PlayerCellAt(0.96)), 0.96);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
            double t = 1;
            while (!Glides(s) && t < 2)
            {
                // Nothing holds the walk before the dash begins, so the client, whose key is held, reports on.
                Assert.True(s.Walk.PausedUntil <= t, "the use holds the walk");
                s.Tick(t += 0.005);
                if (!Glides(s)) s.Handle(Move(East, s.PlayerCellAt(t)), t);
            }
            Assert.True(Glides(s), "no dash");
            began = t;
            return s;
        }
        // It stands three cells beside the start, then makes the whole way at the very end.
        var s = Dashing();
        var from = s.PlayerCellAt(began);
        var to = ((int X, int Y))Part(Field(s, "_backflip")!, "To");
        double end = (double)Part(Field(s, "_backflip")!, "End");
        (int X, int Y) aside = (from.X, from.Y + 3), at = (to.X, to.Y + 1);
        for (double t = began + 0.01; t < end + 0.03; t += 0.015)
        {
            s.Tick(t);
            s.Handle(Move(East, aside), t);
            Assert.Equal(aside, s.PlayerCellAt(t));
        }
        s.Handle(Move(East, at), end + 0.06);
        Assert.Equal(at, s.PlayerCellAt(end + 0.06));
        // Its free place may be another than the server's, anywhere within the search's 12 cells of the goal.
        s = Dashing();
        s.Handle(Move(East, (from.X + 48, from.Y + 9)), began + 0.05);
        Assert.Equal((from.X + 48, from.Y + 9), s.PlayerCellAt(began + 0.05));
        // Off the way it is not believed.
        s = Dashing();
        s.Handle(Move(East, (from.X + 10, from.Y + 40)), began + 0.02);
        Assert.NotEqual((from.X + 10, from.Y + 40), s.PlayerCellAt(began + 0.02));
        // The key let go on the way: no record tells more, and the server takes him to the end.
        s = Dashing();
        s.Handle(Move(East, aside), began + 0.02);
        for (double t = began + 0.03; t < end + 0.1; t += 0.01) s.Tick(t);
        Assert.Equal(to, s.PlayerCellAt(end + 0.1));
        // Without a key the straight line, as before.
        s = InFight("ShroudPlayer", 20, 1);
        s.Walk.ByRecords = s.WalkRecords = true;
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        for (double t = 1; t < 2; t += 0.01) s.Tick(t);
        Assert.Equal((240, 200), s.PlayerCellAt(2));
    }

    // Whatever the server has decided, a client that walks off has ended its action: its records say so.
    [Fact]
    public void A_client_that_walks_off_has_ended_its_action()
    {
        if (!Ready) return;
        // Held east, then north 60 ms into the slam: by the angle it stays. `pace`: cells a second the client goes north from 0.1 s on.
        static (bool Acts, double Most) After(string id, double pace)
        {
            var (s, _, _) = Use(id, East, North, 0.06);
            var from = s.PlayerCellAt(1.06);
            double most = 0;
            for (double t = 1.07; t < 1.25; t += 1 / 60.0)
            {
                s.Tick(t);
                var at = (from.X, from.Y + (int)Math.Round(pace * Math.Max(0, t - 1.1)));
                s.Handle(Move(North, at), t);
                if (pace > 0) most = Math.Max(most, Math.Abs(s.PlayerCellAt(t).Y - at.Item2));
            }
            return (Acts(s, 1.25), most);
        }
        double walk = InFight("EarthshatterPlayer", 20, 1).Walk.Speed;
        var gone = After("EarthshatterPlayer", walk);
        Assert.False(gone.Acts);
        Assert.InRange(gone.Most, 0, 5);
        Assert.True(After("EarthshatterPlayer", 0).Acts, "a client that stands has not");
        Assert.True(After("EarthshatterPlayer", walk / 4).Acts, "nor one pushed aside");
        Assert.True(After("SunderPlayer", 0).Acts);
    }

    // The client's cells change some 30 times a second, with several records to each, and it may walk beside the way the slam's step has. Within
    // the way's slack he is followed and the action plays on; once he is clear of it, it is over, well before its own end.
    [Fact]
    public void A_client_that_walks_off_beside_the_way_is_followed_and_ends_it_when_clear_of_it()
    {
        if (!Ready) return;
        var (s, _, _) = Use("EarthshatterPlayer", North, East, 0.06);
        var from = s.PlayerCellAt(1.06);
        double pace = s.Walk.Speed, ended = 0, whole = s.Walk.PausedUntil;
        for (int k = 1; 1.06 + k * 0.01 < whole; k++)
        {
            double t = 1.06 + k * 0.01;
            s.Tick(t);
            (int X, int Y) at = (from.X + (int)Math.Round(pace * 0.03 * (k / 3)), from.Y + Math.Min(7, k / 3));      // out of the way to the north, then along with it
            s.Handle(Move(East, at), t);
            var here = s.PlayerCellAt(t);
            Assert.True(Math.Max(Math.Abs(here.X - at.X), Math.Abs(here.Y - at.Y)) <= 3, $"{t:0.00}: {here} against {at}");
            if (ended == 0 && !Acts(s, t)) ended = t;
        }
        Assert.True(ended > 1.1 && ended < whole - 0.1, $"ended at {ended:0.000} of {whole:0.000}");
    }

    // Just past a right angle to the way held the server keeps the action and the client may have dropped it: then it walks back along the glide,
    // within the way's slack all the while. No action goes back on its own way, so it is over before the blow.
    [Fact]
    public void A_client_that_walks_back_along_the_glide_has_ended_it()
    {
        if (!Ready) return;
        (int X, int Y) back = (-160, 105);
        var (s, _, _) = Use("SunderPlayer", NorthEast, back, 0.06);
        Assert.True(Acts(s, 1.06), "this near to a right angle the records decide");
        var from = s.PlayerCellAt(1.06);
        double pace = s.Walk.Speed / Math.Sqrt(160 * 160 + 105 * 105), ended = 0;
        for (double t = 1.07; t < 1.3; t += 1 / 60.0)
        {
            s.Tick(t);
            double gone = Math.Max(0, t - 1.09) * pace;
            s.Handle(Move(back, (from.X + (int)Math.Round(back.X * gone), from.Y + (int)Math.Round(back.Y * gone))), t);
            if (ended == 0 && !Acts(s, t)) ended = t;
        }
        Assert.InRange(ended, 1.1, 1.21);
    }

    // The lab's Titan on 2026-12-27: walking (-127, -127) she used Sunder at a monster 14 cells back and 19 aside. The client took the use, dropped
    // it and walked on, a cell each way every 33 ms, under the same key. The server held her for 0.33 s, 16 cells, and struck from where it had her.
    // The other film: the client heard of its Sunder 0.1 s late, walked on until then, and played it.
    [Theory]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0.1)]
    [InlineData(0.0)]
    public void A_use_the_client_never_began_is_over_and_one_it_began_late_is_not(double begins)
    {
        if (!Ready) return;
        (int X, int Y) key = (-127, -127), aim = (-14, 19);
        var s = InFight("SunderPlayer", 20, 1);
        s.Walk.ByRecords = s.WalkRecords = true;
        s.QueuePlayerActions = true;
        s.Handle(Move(key, s.PlayerCellAt(0.95)), 0.95);
        s.Handle(Move(key, s.PlayerCellAt(0.96)), 0.96);
        var from = s.PlayerCellAt(1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, aim.X, aim.Y), 1);
        s.Handle(Release, 1);
        Assert.True(Acts(s, 1.001), "the server began it");
        double pace = s.Walk.Speed / Math.Sqrt(2), ended = 0, most = 0;
        for (int k = 1; k <= 20; k++)
        {
            double t = 1 + k / 60.0, walked = Math.Min(t - 1, begins) * pace;
            s.Tick(t);
            (int X, int Y) at = (from.X - (int)(walked + 0.5), from.Y - (int)(walked + 0.5));
            if (t - 1 > begins) at = s.PlayerCellAt(t);     // the client plays it: where the server has her
            s.Handle(Move(key, at), t);
            var here = s.PlayerCellAt(t);
            most = Math.Max(most, Math.Sqrt((here.X - at.X) * (here.X - at.X) + (here.Y - at.Y) * (here.Y - at.Y)));
            if (ended == 0 && !Acts(s, t)) ended = t - 1;
        }
        if (double.IsInfinity(begins))
        {
            Assert.InRange(ended, 0.15, 0.24);       // before the blow, 0.28 s in
            Assert.InRange(most, 0, 9);
        }
        else Assert.Equal(0, ended);
    }

    // One record that is late, or names a cell far off, ends nothing.
    [Fact]
    public void One_odd_record_ends_no_action()
    {
        if (!Ready) return;
        var (s, _, _) = Use("EarthshatterPlayer", East, North, 0.06);
        var from = s.PlayerCellAt(1.06);
        for (int k = 1; k < 12; k++)
        {
            s.Tick(1.06 + k * 0.016);
            s.Handle(Move(North, k == 6 ? (from.X, from.Y + 9) : from), 1.06 + k * 0.016);
            Assert.True(Acts(s, 1.06 + k * 0.016), $"ended by record {k}");
        }
    }

    // Where on its own way he is, the client says: ahead of the server's glide, behind it, or standing before its end. None of it ends the action.
    [Fact]
    public void A_glide_goes_where_the_client_has_it()
    {
        if (!Ready) return;
        var (own, _, _) = Use("SunderPlayer", East, null, 0.02);
        var glide = new List<(int X, int Y)>();
        for (int k = 1; k < 45; k++) { own.Tick(1.02 + k * 0.0125); glide.Add(own.PlayerCellAt(1.02 + k * 0.0125)); }
        Assert.True(glide[^1].X - glide[0].X >= 5);
        foreach (int ahead in new[] { 2, 0, -4, -100 })
        {
            var (s, _, _) = Use("SunderPlayer", East, null, 0.02);
            for (int k = 1; k < 45; k++)
            {
                double t = 1.02 + k * 0.0125;
                var at = glide[Math.Clamp(k - 1 + ahead, 0, glide.Count - 1)];
                s.Tick(t);
                s.Handle(Move(East, at), t);
                Assert.True(Acts(s, t), $"{ahead}: ended {t - 1:0.000} s in");
                if (s.Walk.PausedUntil > t && k > 12) Assert.InRange(Math.Abs(s.PlayerCellAt(t).X - at.X), 0, 1);
            }
        }
    }

    // The client makes no step towards an aim that lies behind the way held (0x14233435e), and asks that of its own cell and its bent direction:
    // near a right angle it goes either way, so its cells count.
    [Fact]
    public void The_step_of_a_slam_is_the_clients_to_say()
    {
        if (!Ready) return;
        // Held north-west, aimed at so many cells (dx, dy) from where the server has him; the client stands `ahead` cells further on, and steps or not.
        static void Same((int X, int Y) aim, int ahead, bool steps)
        {
            var s = InFight("EarthshatterPlayer", 20, 1);
            s.Walk.ByRecords = s.WalkRecords = s.QueuePlayerActions = s.ClipMoves = true;
            s.Handle(Move(NorthWest, s.PlayerCellAt(0.95)), 0.95);
            s.Handle(Move(NorthWest, s.PlayerCellAt(0.96)), 0.96);
            var from = s.PlayerCellAt(1);
            s.Handle(PresetWorldPoe2.UseAt(Skill, aim.X, aim.Y), 1);
            s.Handle(Move(NorthWest, from), 1.005);      // sent before the client began its action
            for (int k = 1; k < 30; k++)
            {
                double gone = steps ? 0.35 * Math.Min(k, 20) / Math.Sqrt(aim.X * aim.X + aim.Y * aim.Y) : 0;
                var at = (X: from.X - ahead + (int)Math.Round(aim.X * gone), Y: from.Y + ahead + (int)Math.Round(aim.Y * gone));
                s.Tick(1.005 + k * 0.01);
                s.Handle(Move(NorthWest, at), 1.008 + k * 0.01);
                var here = s.PlayerCellAt(1.008 + k * 0.01);
                Assert.True(Math.Max(Math.Abs(here.X - at.X), Math.Abs(here.Y - at.Y)) <= 1, $"aim {aim}, {ahead} ahead, steps {steps}, {k}: {here} against {at}");
            }
        }
        foreach (var aim in new[] { (-50, -50), (-48, -50), (-31, -62), (-62, -31) })
            foreach (int ahead in new[] { -1, 0, 1 })
            {
                Same(aim, ahead, true);
                Same(aim, ahead, false);
            }
    }

    // A client that sends none of its cells while it stands (no key is held) gets the server's own step, to a place beyond the gem's 50 cells and the hands'.
    [Fact]
    public void Without_records_the_server_makes_the_step()
    {
        if (!Ready) return;
        var s = InFight("EarthshatterPlayer", 20, 1);
        s.Walk.ByRecords = s.WalkRecords = s.QueuePlayerActions = s.ClipMoves = true;
        var from = s.PlayerCellAt(1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 72, 0), 1);
        for (double t = 1.01; t < 1.5; t += 0.01) s.Tick(t);
        Assert.True(s.PlayerCellAt(1.5).X - from.X >= 5);
    }

    // The client's pause in the middle of it: the way and the pause after a cancel are still there when it goes on (InstanceSessionPoe2.Pause.cs).
    [Fact]
    public void A_pause_moves_the_own_way_on()
    {
        if (!Ready) return;
        var (s, _, _) = Use("SunderPlayer", East, null, 0.06);
        double Until() => ((ValueTuple<(int, int), (int, int), double, double>)Field(s, "_ownWay")!).Item3;
        double before = Until();
        Assert.InRange(before, 1.1, 3);
        PauseTimersPoe2Tests.Pause(s, 1.07, 6.07);
        Assert.Equal((before, 1.07), (Until(), Math.Round(s.GameTime(6.07), 6)));
        var at = s.PlayerCellAt(s.GameTime(6.08));
        s.Handle(Move(East, (at.X + 2, at.Y)), 6.08);
        Assert.Equal((at.X + 2, at.Y), s.PlayerCellAt(s.GameTime(6.08)));
    }

    static object Part(object of, string name) => of.GetType().GetProperty(name)!.GetValue(of)!;

    [Fact]
    public void Just_past_a_right_angle_the_records_decide_and_without_them_the_angle()
    {
        if (!Ready) return;
        (int X, int Y) past = (-31, 177);       // 10 degrees
        Assert.True(Acts(Use("SunderPlayer", East, past, 0.06).Session, 1.07));
        Assert.False(Acts(Use("SunderPlayer", East, past, 0.06, records: false).Session, 1.07));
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
