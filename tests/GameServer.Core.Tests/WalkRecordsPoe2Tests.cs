using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

using Result = InstanceSessionPoe2.WalkRecordResult;

/// <summary>The walk contract (PORTING-POE2.md, "The held walk as a contract"): a client that repeats its direction with its own cell
/// says where the player is; the server takes each record whole or not at all.</summary>
public sealed class WalkRecordsPoe2Tests
{
    const double Speed = 36.7, Frame = 1 / 60.0;

    static InstanceSessionPoe2 InWorld(Func<int, int, bool>? open = null, bool records = true, int[]? sizes = null, bool known = true, params (int X, int Y)[] monsters)
    {
        open ??= (_, _) => true;
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 70, ObjectSize: 5);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkSpeed: Speed, walkable: open,
            monsters: [.. monsters.Select((m, k) => new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(m.X, m.Y, 20, MonsterObjectPoe2.BaseComponents),
                variety with { ObjectSize = sizes?[k] ?? 5 }, null, new Poe2Monsters.Attack(5, 5, 2000, 7, 21391, 26777)))]) { WalkRecords = records, PlayerBodiesEnabled = true, SearchesRoundWalls = true, WalkArea = new(460, 460, (x, y) => open(x, y) ? 255 : 0) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Walk.ByRecords = known && records;      // the client has shown on an earlier key that it repeats
        return session;
    }

    // Every message of the direction in turn: (second, whether it names a cell). Whether the server then takes the client for the patched one.
    static bool Trusted(bool useBetween, params (double At, bool Cell)[] sent)
    {
        var session = InWorld(known: false);
        for (int k = 0; k < sent.Length; k++)
        {
            if (useBetween && k == 2) session.Handle(Use(0x10000000, 240, 200), sent[k].At);
            session.Handle(Move(180, 0, sent[k].Cell ? session.Walk.Peek(sent[k].At).Cell : (0, 0)), sent[k].At);
        }
        return session.Walk.ByRecords;
    }

    [Fact]
    public void Only_a_client_that_repeats_a_held_direction_again_and_again_leads_the_walk()
    {
        Assert.True(Trusted(false, (0, true), (0.008, true), (0.016, true), (0.024, true)));
        Assert.True(Trusted(false, (0, true), (0.033, true), (0.033, true), (0.066, true)));           // as the beat hands them on
        Assert.False(Trusted(false, (0, true), (0.758, true)));                                         // the official client's one
        Assert.True(Trusted(false, (0, true), (1 / 15.0, true), (2 / 15.0, true), (3 / 15.0, true)));  // 15 frames a second
        Assert.False(Trusted(false, (0, true), (0.2, true), (0.4, true), (0.6, true), (0.8, true)));
        Assert.False(Trusted(false, (0, false), (0.008, false), (0.016, false), (0.024, false)));       // it names no cell
        Assert.False(Trusted(true, (0, true), (0.008, true), (0.016, true), (0.024, true)));
        // Until then each is a direction pressed, with its echo.
        var session = InWorld(known: false);
        for (int k = 0; k < 3; k++) Assert.Single(session.Handle(Move(180, 0, (200, 200)), k * 0.008));
        Assert.Empty(session.Handle(Move(180, 0, (200, 200)), 0.024));
    }

    // The reports of a held key end in the middle of it: she goes on from the last of them, no further and no less than a client's walk that never sent one.
    [Fact]
    public void When_the_reports_of_a_held_direction_stay_away_the_server_walks_her()
    {
        var session = InWorld();
        double x = Start(session, 0.5), last = 0.5 - 0.5 % Frame;
        for (double t = 0.51; t < 1.5; t += 0.03) session.Tick(t);
        Assert.Equal(x + Speed * (1.5 - last), session.Walk.Cell(1.5).X + 0.5, 1.5);
        // They come again and count again, without an echo.
        int refused = session.WalkRecordsRefused;
        Assert.Empty(session.Handle(Move(180, 0, (session.Walk.Cell(1.5).X - 2, 201)), 1.51));
        Assert.Equal((refused, 201), (session.WalkRecordsRefused, session.Walk.Cell(1.51).Y));
        var at = session.Walk.Cell(1.51);
        session.Tick(1.55);
        Assert.Equal(at, session.Walk.Cell(1.56));
    }

    [Fact]
    public void One_slow_frame_changes_nothing()
    {
        var session = InWorld();
        double x = Start(session, 0.5);
        var at = session.Walk.Cell(0.5);
        for (double t = 0.51; t < 0.58; t += 0.01) session.Tick(t);
        Assert.Equal(at, session.Walk.Cell(0.58));                                                     // 80 ms: she waits for the client
        Assert.Empty(session.Handle(Move(180, 0, ((int)(x + Speed * 0.08), 200)), 0.585));
        Assert.Equal(((int)(x + Speed * 0.08), 200), session.Walk.Cell(0.585));
    }

    // A client that sends a direction once, in a session in which records came before (a rehearsal's; one whose patch was lost).
    [Fact]
    public void A_direction_sent_once_after_records_is_walked()
    {
        InstanceSessionPoe2 once = InWorld(), plain = InWorld(records: false);
        foreach (var s in new[] { once, plain })
        {
            s.Handle(Move(0, 180, (200, 200)), 0);
            for (int k = 1; k <= 33; k++) s.Tick(k * 0.03);
        }
        Assert.InRange(Math.Abs(once.Walk.Cell(1).Y - plain.Walk.Cell(1).Y), 0, 1);
        Assert.True(once.Walk.Cell(1).Y > 230);
        // Let go, she stands where the plain one does.
        foreach (var s in new[] { once, plain }) { s.Handle(Move(0, 0, s.Walk.Cell(1)), 1); s.Tick(1.5); }
        Assert.InRange(Math.Abs(once.Walk.Cell(1.5).Y - plain.Walk.Cell(1.5).Y), 0, 1);
    }

    // An action holds her and the client is silent in it: she is not walked on in the middle, and after its end the wait begins anew.
    [Fact]
    public void Silence_in_an_action_that_holds_her_is_none()
    {
        double now = 0;
        var walk = new DirectionWalk(200, 200, Speed) { Clock = () => now, ByRecords = true };
        walk.Turn(180, 0, 0);
        walk.PauseUntil(1);
        foreach (double t in new[] { 0.3, 0.9, 1.0, 1.05 }) Assert.Equal((200, 200), walk.Cell(now = t));
        Assert.InRange(walk.Cell(now = 1.5).X, 200 + (int)(Speed * 0.5) - 1, 200 + (int)(Speed * 0.5) + 1);
    }

    // Ten metres are a hundred cells however she tells of them.
    [Fact]
    public void The_way_walked_by_records_counts_as_a_walk()
    {
        var session = InWorld();
        double before = session.Walk.Moved;
        Start(session, 1);
        Assert.InRange(session.Walk.Moved - before, Speed - 2, Speed + 2);
    }

    static byte[] Move(int dx, int dy, (int X, int Y) cell)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { dx, dy, cell.X, cell.Y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    static byte[] Use(uint skill, int x, int y) =>
        new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(skill).U16(0x0400).U8(0xff).U8(0).U32((uint)x).U32((uint)y).ToArray();

    static List<InstanceSessionPoe2.WalkRecord> Watch(InstanceSessionPoe2 session)
    {
        var seen = new List<InstanceSessionPoe2.WalkRecord>();
        session.WalkRecordSeen = seen.Add;
        return seen;
    }

    // She walks east from x at `speed` and reports each frame; the server ticks between. Returns where she is.
    static double Walk(InstanceSessionPoe2 session, double x, double from, double to, double speed = Speed)
    {
        double at = x;
        for (int k = 1; from + k * Frame <= to; k++)
        {
            double t = from + k * Frame;
            at = x + speed * k * Frame;
            session.Tick(t - Frame / 2);
            session.Handle(Move(180, 0, ((int)Math.Floor(at), 200)), t);
        }
        return at;
    }

    static double Start(InstanceSessionPoe2 session, double until)
    {
        session.Handle(Move(180, 0, (200, 200)), 0);
        return Walk(session, 200.5, 0, until);
    }

    [Fact]
    public void A_repeat_is_in_force_at_once_and_gets_no_echo()
    {
        var session = InWorld();
        var seen = Watch(session);
        Assert.Single(session.Handle(Move(180, 0, (200, 200)), 0));          // the start keeps its echo
        Assert.Empty(session.Handle(Move(180, 0, (201, 200)), 0.03));
        Assert.Equal((201, 200), session.Walk.Cell(0.03));
        session.Tick(0.05);
        Assert.Equal((201, 200), session.Walk.Cell(0.06));                   // no walk of the server's own between two records
        Assert.True(session.Walk.Walking);
        Assert.Equal((1.0, 0.0), session.Walk.Direction);
        // Her own way round something, which no search of the server's found.
        Assert.Empty(session.Handle(Move(180, 0, (202, 201)), 0.07));
        Assert.Equal((202, 201), session.Walk.Cell(0.07));
        Assert.All(seen, r => Assert.Equal(Result.Taken, r.Result));
        Assert.Single(session.Handle(Move(0, 0, (203, 201)), 0.09));
        Assert.Equal((203, 201), session.Walk.Cell(1));
        Assert.False(session.Walk.Walking);
    }

    // She walks for a second and lets the key go. The client's cell changes only every `step` seconds, so the stop names an old one, and it
    // walks on until it has run the frame with the answer. Returns the server's cell half a second later and the client's.
    static (InstanceSessionPoe2 Session, double Client, (int X, int Y) Named, IReadOnlyList<byte[]> Answer) LetGo(double step, Func<int, int, bool>? open = null, double pace = Speed)
    {
        var session = InWorld(open);
        session.Handle(Move(180, 0, (200, 200)), 0);
        (int X, int Y) Cell(double t) => ((int)Math.Floor(200.5 + pace * Math.Floor(t / step + 1e-9) * step), 200);
        for (int k = 1; k < 60; k++) session.Handle(Move(180, 0, Cell(k * Frame)), k * Frame);
        double end = 1 - 1e-4;                                                // the cell that is about to change
        return (session, 200.5 + pace * (end + InstanceSessionPoe2.FrameMs / 1000.0), Cell(end), session.Handle(Move(0, 0, Cell(end)), end));
    }

    // Seen in the lab: 40 of 620 shots began over 5 cells beside her, 39 of them where she had let the key go 70 to 90 ms before.
    [Theory]
    [InlineData(1 / 60.0)]
    [InlineData(0.05)]
    [InlineData(0.1)]
    public void After_a_stop_she_stands_where_the_client_ends_her_walk(double step)
    {
        var (session, client, named, answer) = LetGo(step);
        session.Tick(1.5);
        Assert.Equal(client, session.Walk.Cell(1.5).X + 0.5, 1.0);
        Assert.Equal(200, session.Walk.Cell(1.5).Y);
        Assert.False(session.Walk.Walking);
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(session.PlayerId, 0, 0, named.X, named.Y, false), Assert.Single(answer));
        // The next key names her own cell, and that counts.
        int refused = session.WalkRecordsRefused;
        session.Handle(Move(0, 180, ((int)client + 1, 200)), 1.6);
        Assert.Equal(((int)client + 1, 200), session.Walk.Cell(1.6));
        Assert.Equal(refused, session.WalkRecordsRefused);
    }

    [Fact]
    public void After_a_stop_she_goes_no_further_than_her_pace_and_the_ground_allow()
    {
        var (slow, client, _, _) = LetGo(0.05, pace: Speed / 4);
        Assert.Equal(client, slow.Walk.Cell(1.5).X + 0.5, 1.0);
        var (stands, _, there, _) = LetGo(0.05, pace: 0);                     // the key held against a body
        Assert.Equal(there, stands.Walk.Cell(1.5));
        int wall = LetGo(0.1).Named.X + 2;
        Assert.Equal((wall - 1, 200), LetGo(0.1, (x, _) => x < wall).Session.Walk.Cell(1.5));
    }

    [Fact]
    public void With_the_switch_off_or_a_client_that_does_not_repeat_the_walk_is_todays()
    {
        var off = InWorld(records: false);
        off.Handle(Move(180, 0, (200, 200)), 0);
        Assert.Single(off.Handle(Move(180, 0, (203, 200)), 0.1));
        var on = InWorld();
        off = InWorld(records: false);
        foreach (var s in new[] { on, off })
        {
            s.Handle(Move(180, 0, (200, 200)), 0);
            for (double t = 0.03; t < 1; t += 0.03) s.Tick(t);
        }
        Assert.Equal(off.Walk.Cell(1), on.Walk.Cell(1));
        Assert.True(on.Walk.Cell(1).X > 230);
    }

    [Fact]
    public void A_walk_at_her_speed_is_never_refused_and_a_faster_one_is()
    {
        var session = InWorld();
        double x = Start(session, 5);
        Assert.Equal(0, session.WalkRecordsRefused);
        Assert.Equal((int)Math.Floor(x), session.Walk.Cell(5).X);
        Walk(session, x, 5, 7, Speed * 1.5);
        Assert.True(session.WalkRecordsRefused > 10, $"{session.WalkRecordsRefused}");
    }

    // ---- Any direction, any frame rate: her cells alone say how far she went (WayOn). ----

    static readonly (double X, double Y)[] Offsets = [(0.5, 0.5), (0.5, 0.2), (0.01, 0.99), (0.13, 0.71)];
    static readonly double[] Turns = [.. Enumerable.Range(0, 24).Select(k => k * 15.0), 22.5, 45.001, 1, 89];

    // A client that walks freely over the plain and reports its cell each frame.
    sealed class Client(InstanceSessionPoe2 session, double x, double y, double t, double fps)
    {
        public double X = x, Y = y, T = t, Allowed = session.Walk.Speed;
        public int Sent, Longest;
        int _run;
        (int, int) _way;

        // With the key of that way held for so long, at that speed.
        public Client Go(double degrees, double seconds, double speed, Func<double, double>? late = null)
        {
            var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
            var way = ((int)Math.Round(cos * 1000), (int)Math.Round(sin * 1000));
            if (way != _way) Tell(T);
            _way = way;
            double from = T;
            for (int k = 1; k <= Math.Round(seconds * fps); k++)
            {
                T = from + k / fps;
                (X, Y) = (X + cos * speed / fps, Y + sin * speed / fps);
                int refused = session.WalkRecordsRefused;
                Tell(late?.Invoke(T) ?? T);
                Sent++;
                Longest = Math.Max(Longest, _run = session.WalkRecordsRefused > refused ? _run + 1 : 0);
            }
            return this;

            void Tell(double at)
            {
                session.Walk.SetSpeed(Allowed, at);      // a message sets it back to the character's
                session.Handle(Move(way.Item1, way.Item2, Cell), at);
            }
        }

        public (int X, int Y) Cell => ((int)Math.Floor(X + 1e-9), (int)Math.Floor(Y + 1e-9));
    }

    static InstanceSessionPoe2 Plain(double speed)
    {
        var session = InWorld();
        session.Walk.SetSpeed(speed, 0);
        return session;
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(144)]
    public void At_exactly_her_speed_no_direction_refuses_a_record(int fps)
    {
        foreach (double speed in new[] { 9.0, 20, Speed, 51, 80 })
            foreach (double turn in Turns)
                foreach (var (ox, oy) in Offsets)
                {
                    var session = Plain(speed);
                    var client = new Client(session, 200 + ox, 200 + oy, 0, fps).Go(turn, 3, speed);
                    Assert.True(session.WalkRecordsRefused == 0, $"{session.WalkRecordsRefused} of {client.Sent} at {turn} degrees, speed {speed}, from {ox}, {oy}");
                    Assert.Equal(client.Cell, session.Walk.Cell(client.T));
                }
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(144)]
    public void Turns_and_zigzags_at_her_speed_refuse_nothing(int fps)
    {
        foreach (double leg in new[] { 0.1, 0.25, 0.5 })
            foreach (double turn in Turns)
                foreach (double bend in new[] { 45.0, 90, 135, 180 })
                {
                    var session = Plain(Speed);
                    var client = new Client(session, 200.5, 200.2, 0, fps);
                    for (int k = 0; k < 12; k++) client.Go(turn + (k % 2) * bend, leg, Speed);
                    Assert.True(session.WalkRecordsRefused == 0, $"{session.WalkRecordsRefused} of {client.Sent} at {turn} degrees, bend {bend}, {leg} s each");
                }
    }

    // Shares measured by simulation; the least that must stay refused lies a little below them.
    [Theory]
    [InlineData(1.1, 0.05)]
    [InlineData(1.25, 0.18)]
    [InlineData(2, 0.9)]
    public void A_client_faster_than_her_speed_is_held_in_every_direction(double times, double least)
    {
        foreach (int fps in new[] { 30, 60, 120, 144 })
            foreach (double turn in Turns)
            {
                var session = Plain(Speed);
                var client = new Client(session, 200.5, 200.2, 0, fps).Go(turn, 8, Speed * times);
                Assert.True(session.WalkRecordsRefused >= least * client.Sent, $"{session.WalkRecordsRefused} of {client.Sent} at {turn} degrees, {fps} a second");
            }
    }

    [Theory]
    [InlineData(1.1, 1.0)]
    [InlineData(1.25, 0.3)]
    [InlineData(2, 0.1)]
    public void A_faster_client_is_held_on_a_zigzag(double times, double leg)
    {
        foreach (int fps in new[] { 30, 60, 120, 144 })
            foreach (double turn in Turns)
            {
                var session = Plain(Speed);
                var client = new Client(session, 200.5, 200.2, 0, fps);
                for (int k = 0; k * leg < 10; k++) client.Go(turn + (k % 2) * 120, leg, Speed * times);
                Assert.True(session.WalkRecordsRefused >= 5, $"{session.WalkRecordsRefused} of {client.Sent} at {turn} degrees, {fps} a second");
            }
    }

    // Bursts at twice her speed between walks at her speed, which make up for nothing.
    [Fact]
    public void Short_bursts_are_held()
    {
        foreach (int fps in new[] { 30, 60, 120, 144 })
            foreach (double turn in Turns)
            {
                var session = Plain(Speed);
                var client = new Client(session, 200.5, 200.2, 0, fps);
                for (int k = 0; k < 10; k++) client.Go(turn, 0.1, Speed * 2).Go(turn, 0.2, Speed);
                Assert.True(session.WalkRecordsRefused >= 5, $"{session.WalkRecordsRefused} of {client.Sent} at {turn} degrees, {fps} a second");
            }
    }

    public enum Before { Standing, Slow, Teleport, Push }

    // What comes before gives no room to be faster afterwards, and refuses nothing at her speed.
    [Theory]
    [InlineData(Before.Standing)]
    [InlineData(Before.Slow)]
    [InlineData(Before.Teleport)]
    [InlineData(Before.Push)]
    public void After_a_stand_a_slow_a_teleport_or_a_push_her_speed_counts_as_before(Before what)
    {
        foreach (int fps in new[] { 30, 60, 120, 144 })
            foreach (double turn in Turns)
                foreach (var (times, least) in new[] { (1.0, 0.0), (1.1, 0.03), (1.25, 0.14), (2, 0.85) })
                {
                    var session = Plain(Speed);
                    var client = new Client(session, 200.5, 200.2, 0, fps).Go(turn, 1, Speed);
                    double speed = Speed;
                    switch (what)
                    {
                        case Before.Standing: client.Go(turn, 2, 0); break;            // the key held against something
                        case Before.Slow: client.Allowed = speed = Speed / 2; break;
                        case Before.Teleport:
                            session.Walk.Place(300, 300, client.T);
                            (client.X, client.Y) = (300.5, 300.5);
                            break;
                        case Before.Push:
                            var (px, py) = (client.Cell.X + 6, client.Cell.Y - 3);
                            session.Walk.SetCell(px, py, client.T);
                            (client.X, client.Y) = (px + 0.5, py + 0.5);
                            break;
                    }
                    int sent = client.Sent;
                    client.Go(turn, what == Before.Slow ? 8 : 4, speed * times);
                    string all = $"{session.WalkRecordsRefused} of {client.Sent - sent} at {turn} degrees, {fps} a second, {times} times";
                    if (times == 1) Assert.True(session.WalkRecordsRefused == 0, all);
                    else Assert.True(session.WalkRecordsRefused >= least * (client.Sent - sent), all);
                }
    }

    // One record in ten waits 0.08 s and the ones behind it come with it.
    [Fact]
    public void Late_and_bunched_records_are_taken_in_every_direction()
    {
        foreach (int fps in new[] { 30, 60, 120, 144 })
            foreach (double turn in Turns)
            {
                var session = Plain(Speed);
                var client = new Client(session, 200.5, 200.2, 0, fps);
                client.Go(turn, 4, Speed, late: t => t % 0.8 < 0.08 && t > 0.8 ? Math.Floor(t / 0.8) * 0.8 + 0.08 : t);
                Assert.True(session.WalkRecordsRefused == 0, $"{session.WalkRecordsRefused} of {client.Sent} at {turn} degrees, {fps} a second");
            }
    }

    // One step no walk makes stays refused, on a diagonal as along an axis.
    [Fact]
    public void One_jump_too_far_is_refused_in_every_direction()
    {
        foreach (double turn in Turns)
        {
            var session = Plain(Speed);
            var client = new Client(session, 200.5, 200.2, 0, 60).Go(turn, 1, Speed);
            var (sin, cos) = Math.SinCos(turn * Math.PI / 180);
            (client.X, client.Y) = (client.X + 9 * cos, client.Y + 9 * sin);
            client.Go(turn, 1 / 60.0, Speed);
            Assert.Equal(1, session.WalkRecordsRefused);
        }
    }

    // Records that waited behind a long tick all arrive at its end.
    [Fact]
    public void Records_that_arrive_together_are_taken()
    {
        var session = InWorld();
        double x = Start(session, 1);
        for (int k = 1; k <= 6; k++) session.Handle(Move(180, 0, ((int)Math.Floor(x + Speed * k * Frame), 200)), 1.1);
        Assert.Equal(0, session.WalkRecordsRefused);
        Assert.Equal((int)Math.Floor(x + Speed * 0.1), session.Walk.Cell(1.1).X);
    }

    [Fact]
    public void After_a_hitch_the_first_record_is_taken()
    {
        var session = InWorld();
        double x = Start(session, 1);
        for (double t = 1.03; t < 3; t += 0.033) session.Tick(t);
        x += Speed * 2;
        Assert.InRange(session.Walk.Cell(3).X, x - 3, x + 1);                // no record for two seconds: the server walked her meanwhile
        Assert.True(session.Walk.Walking);
        session.Handle(Move(180, 0, ((int)Math.Floor(x), 200)), 3);
        Assert.Equal((int)Math.Floor(x), session.Walk.Cell(3).X);
        Walk(session, x, 3, 4);
        Assert.Equal(0, session.WalkRecordsRefused);
    }

    [Fact]
    public void A_refusal_does_not_lock_her_out()
    {
        var session = InWorld();
        double x = Start(session, 1);
        var seen = Watch(session);
        x += 20;                                                             // 20 cells in one frame: too far
        Walk(session, x, 1, 2);
        Assert.Equal(Result.Far, seen[0].Result);
        Assert.InRange(seen.Count(r => r.Result == Result.Far), 1, 34);      // 20 cells at her speed: 0.55 s
        Assert.Equal(Result.Taken, seen[^1].Result);
        Assert.Equal((int)Math.Floor(x + Speed), session.Walk.Cell(2).X, 1.0);
    }

    // The server's walk goes on at the way 20 cells long while she stands: the allowance grows with the time.
    [Fact]
    public void The_allowed_distance_grows_until_the_same_cell_is_taken()
    {
        var session = InWorld();
        double x = Start(session, 1);
        var far = ((int)Math.Floor(x) + 20, 200);
        double taken = 0;
        for (double t = 1 + Frame; t < 3 && taken == 0; t += Frame)
        {
            session.Handle(Move(180, 0, far), t);
            if (session.Walk.Cell(t) == far) taken = t;
        }
        // At twice the speed from the first refusal on, less what was left over.
        Assert.InRange(taken - 1, (20 - Math.Sqrt(2)) / Speed / 2 - InstanceSessionPoe2.ClientTrailSeconds, 20 / Speed / 2 + 2 * Frame);
    }

    [Fact]
    public void A_wall_refuses_a_monster_in_the_way_does_not()
    {
        var session = InWorld((x, _) => x < 210, monsters: (206, 200));
        session.Handle(Move(180, 0, (200, 200)), 0);
        for (int k = 1; k <= 9; k++) session.Handle(Move(180, 0, (200 + k, 200)), k * 0.03);
        Assert.Equal(0, session.WalkRecordsRefused);
        var seen = Watch(session);
        session.Handle(Move(180, 0, (210, 200)), 0.3);
        Assert.Equal(Result.Wall, Assert.Single(seen).Result);
        Assert.Equal((209, 200), session.Walk.Cell(0.3));
    }

    [Fact]
    public void Through_a_dodge_roll_the_rolls_own_way_counts_and_the_walk_goes_on_after_it()
    {
        var session = InWorld();
        double x = Start(session, 1);
        var seen = Watch(session);
        session.Handle(Use(Poe2StartingSkills.DodgeRollId, 1, 0), 1);
        Assert.True(session.Rolling(1.01));
        double t = 1.02;
        for (; session.Rolling(t); t += Frame)
        {
            session.Tick(t);
            if (session.Rolling(t)) session.Handle(Move(180, 0, session.Walk.Cell(t)), t);
        }
        Assert.NotEmpty(seen);
        Assert.All(seen, r => Assert.Equal(Result.Held, r.Result));
        x = session.Walk.Cell(t).X + 0.5;
        Assert.True(x > 200.5 + Speed + 20, $"{x}");
        double end = Walk(session, x, t, t + 1);
        Assert.Equal(0, session.WalkRecordsRefused);
        Assert.Equal((int)Math.Floor(end), session.Walk.Cell(t + 1).X, 1.0);
    }

    // Seen in the lab: after a roll through a pack with the key let go in it, shots began 3 cells beside her on average, one 8. The client has
    // the monsters a few cells beside the server's, so it rolls round them another way; and the cells it names are of a moment ago.
    [Theory]
    [InlineData(214, 197, 214, 203)]
    [InlineData(214, 203, 214, 197)]
    [InlineData(216, 198, 260, 260)]
    [InlineData(260, 260, 216, 202)]
    public void Through_a_roll_the_server_goes_round_the_monsters_as_the_client_does(int clientX, int clientY, int serverX, int serverY)
    {
        var client = InWorld(monsters: (clientX, clientY));
        var server = InWorld(monsters: (serverX, serverY));
        foreach (var s in new[] { client, server }) s.Handle(Move(180, 0, (200, 200)), 0);
        foreach (var s in new[] { client, server }) s.Handle(Use(Poe2StartingSkills.DodgeRollId, 1, 0), 0.001);
        double most = 0;
        var both = new List<string>();
        for (int k = 1; k <= 45; k++)
        {
            double t = 0.001 + k * Frame;
            client.Tick(t); server.Tick(t);
            var named = client.Walk.Cell(t - Frame);                          // the cell of its last update
            if (k < 28) server.Handle(Move(180, 0, named), t);
            if (k == 28) server.Handle(Move(0, 0, named), t);                 // the key let go
            var (a, b) = (client.Walk.Cell(t), server.Walk.Cell(t));
            both.Add($"{k}: client {a} server {b}");
            if (k >= 28) most = Math.Max(most, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)));
        }
        Assert.True(client.Rolling(0.7) && server.Rolling(0.7));
        Assert.True(most <= 2.5, string.Join("\n", both));
    }

    // Seen in the lab (2026-12-27, 14:00:56): something stood in the client's way that was elsewhere on the server. She stayed 10 cells from where the roll had begun,
    // its clip going on and the key still held for 0.2 s; the server rolled on, 18 cells further, and the shot after it began there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_the_client_stands_in_a_roll_the_server_stands_too(bool goesOn)
    {
        var session = InWorld();
        session.Handle(Move(180, 0, (200, 200)), 0);
        session.Handle(Use(Poe2StartingSkills.DodgeRollId, 1, 0), 0.001);
        for (int k = 1; k <= 18; k++)
        {
            double t = 0.001 + k * Frame;
            session.Tick(t);
            session.Handle(Move(180, 0, (Math.Min(210, session.Walk.Cell(t).X), 200)), t);
        }
        Assert.Equal((210, 200), session.Walk.Cell(0.31));
        if (goesOn)
        {
            // The way is free again: he rolls on with what the clip still has: 295 of its 500 units are gone, 19 of the 46 cells are left.
            session.Handle(Move(180, 0, (212, 200)), 0.31);
            Assert.True(session.RollEnd!.Value.X is >= 229 and <= 233, $"{session.RollEnd}");
            return;
        }
        session.Handle(Move(0, 0, (210, 200)), 0.31);
        for (double t = 0.33; t < 1.2; t += Frame) session.Tick(t);
        Assert.False(session.Rolling(1.2));
        Assert.Equal((210, 200), session.Walk.Cell(1.2));
    }

    // No record carries him further than the roll does, or over a wall.
    [Fact]
    public void In_a_roll_a_cell_further_than_it_goes_or_behind_a_wall_does_not_count()
    {
        var (honest, far, wall) = (InWorld(), InWorld(), InWorld((_, y) => y < 206));
        foreach (var s in new[] { honest, far, wall }) { s.Handle(Move(180, 0, (200, 200)), 0); s.Handle(Use(Poe2StartingSkills.DodgeRollId, 1, 0), 0.001); }
        for (int k = 1; k <= 30; k++)
        {
            double t = 0.001 + k * Frame;
            foreach (var s in new[] { honest, far, wall }) s.Tick(t);
            var at = honest.Walk.Cell(t);
            far.Handle(Move(180, 0, (at.X + 40, at.Y)), t);
            wall.Handle(Move(180, 0, (at.X, 210)), t);
        }
        Assert.Equal(honest.Walk.Cell(0.6), far.Walk.Cell(0.6));
        Assert.Equal(honest.Walk.Cell(0.6), wall.Walk.Cell(0.6));
    }

    [Fact]
    public void A_teleport_holds_against_her_old_cell_and_the_held_walk_goes_on()
    {
        var session = InWorld();
        double x = Start(session, 1);
        session.Walk.Place(320, 200, 1);
        session.Handle(Move(180, 0, ((int)Math.Floor(x), 200)), 1.01);       // sent before she knew
        Assert.Equal((320, 200), session.Walk.Cell(1.01));
        Assert.Equal(1, session.WalkRecordsRefused);
        double end = Walk(session, 320.5, 1.02, 2);
        Assert.Equal(1, session.WalkRecordsRefused);
        Assert.Equal((int)Math.Floor(end), session.Walk.Cell(2).X);
        Assert.True(session.Walk.Walking);
    }

    // The client learns of a new speed a message later, so its first records still come at the old one.
    [Theory]
    [InlineData(1.5)]
    [InlineData(0.5)]
    public void A_change_of_speed_refuses_nothing(double factor)
    {
        var session = InWorld();
        double x = Start(session, 1);
        for (int k = 1; k <= 40; k++)
        {
            session.Walk.SetSpeed(Speed * factor, 1 + k * Frame);            // a message sets it back to the character's
            x += Speed * (k <= 3 ? 1 : factor) * Frame;
            session.Handle(Move(180, 0, ((int)Math.Floor(x), 200)), 1 + k * Frame);
        }
        Assert.Equal(0, session.WalkRecordsRefused);
        Assert.Equal((int)Math.Floor(x), session.Walk.Cell(1 + 40 * Frame).X);
    }

    // A repeat must not do what a new direction does: end the attack in progress.
    [Fact]
    public void A_repeat_does_not_cancel_her_attack()
    {
        int Hits(bool repeats)
        {
            var session = InWorld(monsters: (206, 200));
            session.Handle(Move(180, 0, (200, 200)), 0);
            session.Handle(Move(180, 0, (200, 200)), 0.01);
            var attack = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)).First(s => AttackPoe2.Of(s) is not null);
            session.Handle(Use(attack.Id, 6, 0), 0.02);
            int life = session.MonsterLife(0);
            for (double t = 0.04; t < 1.5; t += Frame)
            {
                session.Tick(t);
                if (repeats) session.Handle(Move(180, 0, session.Walk.Cell(t)), t);
            }
            return life - session.MonsterLife(0);
        }
        Assert.True(Hits(false) > 0);
        Assert.True(Hits(true) > 0);
    }

    // Monsters come at her and hit her as she walks by records, as they do on the server's own walk.
    [Fact]
    public void Monsters_chase_and_reach_a_player_who_walks_by_records()
    {
        (int Life, double Far) After(bool records)
        {
            var session = InWorld(records: records, monsters: [(250, 215), (250, 185)]);
            session.Handle(Move(180, 0, (200, 200)), 0);
            double x = 200.5;
            for (int k = 1; k <= 60 * 5; k++)
            {
                double t = k * Frame;
                if (k <= 90) x += Speed * Frame;
                if (records && k <= 90) session.Handle(Move(180, 0, ((int)Math.Floor(x), 200)), t);
                if (k == 90) session.Handle(Move(0, 0, ((int)Math.Floor(x), 200)), t);
                session.Tick(t);
            }
            var (a, her) = (session.MonsterCell(0, 5), session.Walk.Cell(5));
            return (session.PlayerLife, Math.Sqrt(Math.Pow(a.X - her.X, 2) + Math.Pow(a.Y - her.Y, 2)));
        }
        var (own, reported) = (After(false), After(true));
        Assert.True(own.Life < 1000 && reported.Life < 1000, $"{own} {reported}");
        Assert.InRange(reported.Far - own.Far, -3, 3);
    }

    // Who looks ahead sees her walk on; who asks for now gets her record.
    [Fact]
    public void Looking_ahead_sees_a_walking_player()
    {
        double now = 0;
        var walk = new DirectionWalk(200, 200, Speed) { Clock = () => now };
        walk.Turn(180, 0, 0);
        walk.ByRecords = true;
        walk.RecordSeen(now = 0.5);
        Assert.Equal((200, 200), walk.Peek(0.5).Cell);
        Assert.Equal(200 + (int)(0.5 + Speed * 0.5), walk.Peek(1).Cell.X);
        Assert.True(walk.Peek(1).Walking);
        Assert.Equal((200, 200), walk.Cell(0.5));
    }

    [Fact]
    public void Tailwind_grows_and_quickens_a_walk_by_records()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(100_000_000, (260, 200));
        s.WalkRecords = true;
        double before = s.Walk.Speed, x = 200.5;
        s.Handle(Move(180, 0, (200, 200)), 1);
        s.Handle(Move(180, 0, (200, 200)), 1.01);
        for (int k = 1; k <= 120; k++)
        {
            double t = 1.01 + k * Frame;
            if (k % 40 == 1) s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Lightning Arrow"), s.MonsterId(0), 260, 200), t - 0.001);
            s.Tick(t - 0.0005);
            bool stands = t < s.Walk.PausedUntil;
            if (!stands) x += s.Walk.Speed * (s.Walk.Pace is null ? 1 : 0.5) * Frame;
            s.Handle(Move(180, 0, ((int)Math.Floor(x), 200)), t);
        }
        Assert.True(s.Tailwind > 0);
        Assert.True(s.Walk.Speed > before);
        Assert.Equal(0, s.WalkRecordsRefused);
        Assert.True(s.Walk.Walking);
    }

    // The lab's walk of 2026-12-26 11:11:40 with the monsters where the server had them (moved to this map, their own sizes); the
    // client had them up to 13 cells elsewhere and walked on for 470 cells. By a search of its own the server cannot know that,
    // with the search round walls or without it. Her records do.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closed_in_by_the_servers_monsters_only_her_records_take_her_on(bool roundWalls)
    {
        (int X, int Y) After(bool records)
        {
            var session = InWorld(records: records, sizes: [5, 4, 5, 3, 4], monsters: [(199, 213), (188, 212), (188, 207), (200, 225), (212, 211)]);
            session.SearchesRoundWalls = roundWalls;
            session.Handle(Move(0, 180, (200, 200)), 0);
            for (int k = 1; k <= 120; k++)
            {
                if (records) session.Handle(Move(0, 180, (200, 200 + (int)(Speed * k * Frame))), k * Frame);
                else session.Walk.Cell(k * Frame);
            }
            return session.Walk.Cell(2);
        }
        var own = After(false);
        Assert.True(own.Y < 212, $"{own}");
        Assert.Equal((200, 200 + (int)(Speed * 2)), After(true));
    }

    // ---- With the answers in the beat (InstanceSessionPoe2.AnswersInBeat): the client runs a frame when the beat ends it, and all it sent since is answered together. ----

    // She walks as `way` says (cells after k frames run, in the client), key down for `beats`, then let go. Two pictures to a beat, so each record comes twice.
    static List<((int X, int Y) Server, (int X, int Y) Client)> InBeats(InstanceSessionPoe2 session, Func<int, (int X, int Y)> way, int beats, int after = 10)
    {
        const double Beat = InstanceSessionPoe2.FrameMs / 1000.0;
        var cells = new List<((int X, int Y), (int X, int Y))>();
        int run = 0;
        for (int k = 0; k <= beats + after; k++)
        {
            double t = k * Beat;
            for (int n = 0; n < (k == 0 ? 1 : 2) && k < beats; n++) session.AnswerInBeat(Move(0, 180, way(run)), t);
            if (k == beats) session.AnswerInBeat(Move(0, 0, way(run)), t);
            session.Tick(t);
            cells.Add((session.Walk.Cell(t), way(run)));
            if (k <= beats) run++;              // the frame this beat ends, the one with the stop's echo too
        }
        cells.Add((session.Walk.Cell((beats + after) * Beat), way(run)));
        return cells;
    }

    static readonly (int X, int Y)[] Ring = [(199, 213), (188, 212), (188, 207), (200, 225), (212, 211), (210, 200), (189, 200), (200, 189)];

    // Seen in the game, 29 Dec: a ring of monsters stood here and had run on with her in the client; without her records she stood in it for 7 s, 240 cells apart.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_a_ring_only_the_server_has_she_is_where_the_client_says(bool standingInOne)
    {
        var session = InWorld(monsters: standingInOne ? [(200, 205), .. Ring] : Ring);
        var cells = InBeats(session, k => (200, 200 + (int)(0.5 + Speed * k * 0.033)), 210);
        Assert.All(cells, c => Assert.Equal(c.Client.X, c.Server.X));
        Assert.All(cells, c => Assert.InRange(c.Client.Y - c.Server.Y, -1, 1));
        Assert.Equal(0, session.WalkRecordsRefused);
        Assert.True(session.Walk.Cell(8).Y > 430);
    }

    // And the other way round: something holds her in the client that is not here.
    [Fact]
    public void Held_in_the_client_alone_she_stands_here_too_and_nobody_sees_her_ahead()
    {
        var session = InWorld();
        var cells = InBeats(session, k => (200, 200 + (int)(0.5 + Speed * Math.Min(k, 30) * 0.033)), 90);
        Assert.All(cells, c => Assert.InRange(c.Client.Y - c.Server.Y, -1, 1));
        Assert.Equal(cells[^1].Client, cells[^1].Server);                        // no step after the stop either
        Assert.Equal(0, session.WalkRecordsRefused);

        session = InWorld();
        for (int k = 0; k <= 60; k++) session.AnswerInBeat(Move(0, 180, (200, 200 + (int)(0.5 + Speed * Math.Min(k, 30) * 0.033))), k * 0.033);
        Assert.True(session.Walk.StandsByRecords);
        session.AnswerInBeat(Move(0, 180, (200, 238)), 61 * 0.033);              // free again
        Assert.False(session.Walk.StandsByRecords);
    }

    [Fact]
    public void Looking_ahead_sees_one_standing_whose_records_stand()
    {
        double now = 0;
        var walk = new DirectionWalk(200, 200, Speed) { Clock = () => now, ByRecords = true };
        walk.Turn(180, 0, 0);
        walk.StandsByRecords = true;
        walk.RecordSeen(now = 0.5);
        Assert.Equal((200, 200), walk.Peek(1).Cell);
        walk.Turn(0, 180, 0.5);                                                  // a new key: she tries again
        Assert.True(walk.Peek(1).Cell.Y > 210);
    }
}
