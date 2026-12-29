using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Monsters chase by their attack order, as recorded on the official server (28 Dec 2026, 1.0.1): in the frame in which they notice her, again
/// every 6 frames, each number two on, and the blow begins in the frame in which the client's own range test first holds.</summary>
[Collection(SharedState.Name)]
public sealed class ChaseOrdersPoe2Tests : SharedState
{
    public ChaseOrdersPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    const uint Swing = 0x102;

    sealed record Order(int K, uint Id, uint Skill, ushort N, ushort Flags, uint? Target, (int X, int Y) At, (int X, int Y) To, byte Last);

    static Order? Read(byte[] m, int k)
    {
        if (BinaryPrimitives.ReadUInt16BigEndian(m) is not (InstanceSkillsPoe2.ActionStartedId)) return null;
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13));
        int at = 15;
        uint? target = null;
        if ((flags & 0x80) != 0) { target = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(15)); at += 4; }
        int Next() => InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int v) ? v : throw new InvalidDataException();
        (int X, int Y) from = (Next(), Next()), to = (Next(), Next());
        return new(k, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at)),
            BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at + 4)), flags, target, from, to, m[at + 6]);
    }

    static Poe2Monster Made(int x, int y, int speed = 40, int size = 3, int reach = 7, int most = 200, int pushiness = 0) =>
        new("Metadata/Monsters/Test/Hound", 1736, 2, new MonsterObjectPoe2(x, y, 100_000, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety("Metadata/Monsters/Test/Hound", 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: reach,
                MovementSpeed: speed, MaxAgroRange: most, ObjectSize: size, Pushiness: pushiness), null, new Poe2Monsters.Attack(1, 1, 1000, reach, 21391, 26777));

    static InstanceSessionPoe2 World((int X, int Y) her, IReadOnlyList<Poe2Monster> monsters, Func<int, int, bool>? open = null, uint life = 1_000_000_000)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: her.X, GridY: her.Y, Life: life, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkable: open ?? ((_, _) => true), monsters: monsters, random: new Random(1)) { BossTable = Poe2Bosses.Empty, AnimationClips = Poe2AnimationClips.Empty, ChaseByOrder = true };
        s.WalkArea = new Poe2Pathfinder.Area(700, 700, (x, y) => open?.Invoke(x, y) != false ? 255 : 0);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    /// <summary>The client's side by its own rules (PORTING-POE2.md, "The client's walk-in range test"): it asks the range test in every frame, walks by the
    /// search with that range to where the target is now, and looks for its way again at every order and 0.25 s after the last search.</summary>
    sealed class Client(double x, double y, Poe2Monster m, Poe2Pathfinder.Area area, Func<(int X, int Y), (int X, int Y), (int X, int Y)?> line)
    {
        public double X = x, Y = y;
        public Order? Waits;
        public bool Walks;
        public double BusyUntil;
        IReadOnlyList<(int X, int Y)> _path = [];
        double _searched;
        int _corner;
        // Recorded: the last cell whose middle it has reached.
        (int X, int Y) _last = ((int)x, (int)y);
        public (int X, int Y) Cell => _corner < _path.Count ? Poe2WalkCell.Reached(_last, _path[_corner], X, Y) : _last;

        public void Take(Order o, (int X, int Y) her, double now) { Waits = o; if (now >= BusyUntil) Search(her, now); }

        // Whether its blow begins in this frame.
        public bool Begins((int X, int Y) her, double now)
        {
            if (Waits is not { Target: not null } || now < BusyUntil) return false;
            var (self, body) = (m.Variety!.Body, Poe2ClientReach.Player);
            if (!Poe2ClientReach.InRange(Cell, her, 0, Poe2ClientReach.MeleeMaximumDistance(m.Attack!.Reach, 0, self, body), self, body, lineBlockedAt: line)) return false;
            (_last, Waits, Walks, _path, BusyUntil) = (Cell, null, false, [], now + 1);
            (X, Y) = _last;     // recorded: 66 % of 891 stand on their cell's middle after it (the rest: not explained)
            return true;
        }

        public void Step((int X, int Y) her, double now)
        {
            if (Waits is null || now < BusyUntil) return;
            if (now - _searched >= 0.25 - 1e-9) Search(her, now);
            double left = m.Variety!.MovementSpeed * Frame;
            for (; _corner < _path.Count && left > 1e-9;)
            {
                double dx = _path[_corner].X - X, dy = _path[_corner].Y - Y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d > left) { (X, Y) = (X + dx * left / d, Y + dy * left / d); return; }
                (X, Y, left) = (_path[_corner].X, _path[_corner].Y, left - d);
                _last = _path[_corner++];
            }
        }

        void Search((int X, int Y) her, double now)
        {
            var body = m.Variety!.Body;
            int max = Poe2ClientReach.MeleeMaximumDistance(m.Attack!.Reach, 0, body, Poe2ClientReach.Player);
            _last = Cell;
            _path = Poe2Pathfinder.Find(area, _last, her, body.ObjectSize, body.Size, [new(her.X, her.Y, Poe2ClientReach.Player.Size)], within: (X, Y),
                range: new(0, max - 1, Poe2ClientReach.Player.TargetingSize, line)).Waypoints;
            (_corner, _searched) = (1, now);
        }
    }

    sealed record Seen(List<Order> Orders, List<int> Begun, List<int> InClient, double FarthestApart);

    static Seen Play(InstanceSessionPoe2 s, Poe2Monster m, Func<int, (int X, int Y)> way, int frames, Func<int, int, bool>? open = null)
    {
        (int X, int Y)? Line((int X, int Y) a, (int X, int Y) b)
        {
            foreach (var c in Poe2Projectiles.LineCells(a, b)) if (open?.Invoke(c.X, c.Y) == false) return c;
            return null;
        }
        var client = new Client(m.Object.GridX, m.Object.GridY, m, s.WalkArea!, Line);
        var (orders, begun, shown) = (new List<Order>(), new List<int>(), new List<int>());
        double apart = 0;
        for (int k = 0; k < frames; k++)
        {
            double now = k * Frame;
            var her = way(k);
            s.Walk.Place(her.X, her.Y, now);
            client.Step(her, now);
            foreach (var told in s.Tick(now))
            {
                if (told.Length < 6 || BinaryPrimitives.ReadUInt32BigEndian(told.AsSpan(2)) != s.MonsterId(0)) continue;
                if (Read(told, k) is { } o) { orders.Add(o); client.Take(o, her, now); }
                if (BinaryPrimitives.ReadUInt16BigEndian(told) == InstanceSkillsPoe2.ActionBeginsId) begun.Add(k);
            }
            if (client.Begins(her, now)) shown.Add(k);
            var p = s.MonsterPosition(0, now);
            apart = Math.Max(apart, Math.Sqrt(Math.Pow(p.X - client.X, 2) + Math.Pow(p.Y - client.Y, 2)));
        }
        return new(orders, begun, shown, apart);
    }

    static (int X, int Y) Away(int k) => (340 + (int)(37 * k * Frame), 300);

    [Fact]
    public void It_is_told_its_attack_every_six_frames_with_the_number_two_on()
    {
        var m = Made(300, 300);
        var s = World((340, 300), [m]);
        var seen = Play(s, m, Away, 90);

        Assert.True(seen.Orders.Count > 10);
        Assert.All(seen.Orders, o => Assert.Equal((Swing, (ushort)0x80, (uint?)s.PlayerId, (byte)0xff), (o.Skill, o.Flags, o.Target, o.Last)));
        Assert.All(seen.Orders.Zip(seen.Orders.Skip(1)), p => { Assert.Equal(6, p.Second.K - p.First.K); Assert.Equal(p.First.N + 2, p.Second.N); });
        Assert.All(seen.Orders, o => Assert.Equal(Away(o.K), o.To));
        Assert.Empty(seen.Begun);
    }

    /// <summary>Recorded on the official server (28 Dec 2026): one that has no way is told again in every frame, however many they are and also when nothing moves.
    /// Else its client, which may find a way, goes off by itself until the next order.</summary>
    [Fact]
    public void Those_without_a_way_are_told_in_every_frame()
    {
        // Ten, each walled in on the one cell it stands on, and she stands outside. (After half a second they are led round the walls: not asked here.)
        static bool Open(int x, int y) => !(x is >= 200 and < 420 && y is >= 200 and < 222) || (x - 200) % 22 == 12 && y == 211;
        var pack = Enumerable.Range(0, 10).Select(i => Made(212 + 22 * i, 211)).ToList();
        var s = World((310, 270), pack, Open);
        var told = new List<Order>();
        for (int k = 0; k < 40; k++) told.AddRange(s.Tick(k * Frame).Select(m => Read(m, k)).OfType<Order>().Where(o => o.Flags == 0x80));
        for (int i = 0; i < pack.Count; i++)
        {
            var own = told.Where(o => o.Id == s.MonsterId(i)).Take(10).ToList();
            Assert.Equal(Enumerable.Range(own[0].K, 10), own.Select(o => o.K));
            Assert.All(own, o => Assert.Equal((pack[i].Object.GridX, pack[i].Object.GridY), o.At));
            Assert.All(own.Zip(own.Skip(1)), p => Assert.Equal((ushort)(p.First.N + 2), p.Second.N));
        }
    }

    /// <summary>Recorded: the first order at its regular place in the monster's update, those told again while it has no way at phase 9, step 1.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_without_a_way_is_told_again_at_its_own_phase(bool on)
    {
        InstanceSessionPoe2.OrderAgainPhase = on;
        try
        {
            var m = Made(212, 211);
            var s = World((212, 270), [m], (x, y) => !(x is >= 200 and < 224 && y is >= 200 and < 222) || (x, y) == (212, 211));
            List<(byte Phase, ushort Step)> told = [];
            for (int k = 0; k < 40 && told.Count < 6; k++)
                foreach (byte[] x in s.Tick(k * Frame))
                    if (Read(x, k) is { Flags: 0x80 }) told.Add((x[10], BinaryPrimitives.ReadUInt16BigEndian(x.AsSpan(11))));
            Assert.Equal(6, told.Count);
            Assert.Equal(((byte)0x0a, (ushort)0), told[0]);
            Assert.All(told.Skip(1), x => Assert.Equal(on ? ((byte)9, (ushort)1) : ((byte)0x0a, (ushort)0), x));
        }
        finally { InstanceSessionPoe2.OrderAgainPhase = true; }
    }

    public static TheoryData<string> Ways => ["stands", "away", "circle", "past", "corner"];

    /// <summary>The proof asked for: in every case the blow begins on the server in the frame in which the client begins it.</summary>
    [Theory, MemberData(nameof(Ways))]
    public void The_blow_begins_in_the_frame_in_which_the_client_begins_it(string way)
    {
        // The corner: a wall between them with its end at y 330.
        Func<int, int, bool>? open = way == "corner" ? (x, y) => !(x is >= 315 and <= 318 && y is > 200 and < 330) : null;
        // Twice her speed: at one and a half times it, its way always ends where she was a frame ago, and it never comes into range, here and in the client alike. The 60
        // rests on this model alone: whether the official server's catch her is not recorded (1.6 s of such a chase in all).
        var m = Made(300, 300, speed: way == "away" ? 60 : 40);
        (int X, int Y) At(int k) => way switch
        {
            "away" => (330 + (int)(30 * k * Frame), 300),
            "circle" => ((int)Math.Round(340 + 17.5 * Math.Cos(k * Frame * 2)), (int)Math.Round(300 + 17.5 * Math.Sin(k * Frame * 2))),
            "past" => (340 - (int)(37 * k * Frame), 312),
            _ => (340, 300),
        };
        var seen = Play(World(At(0), [m], open), m, At, 300, open);

        Assert.NotEmpty(seen.Begun);
        Assert.Equal(seen.InClient, seen.Begun);
        Assert.True(seen.FarthestApart < 1, $"{seen.FarthestApart}");
    }

    /// <summary>Recorded: what a monster decides is told as part of its own update of the frame, not before all objects (cause 0, the players' own uses).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Its_orders_and_their_begin_belong_to_its_own_update(bool own)
    {
        InstanceSessionPoe2.OrdersInOwnUpdate = own;
        try
        {
            var m = Made(300, 300);
            var s = World((320, 300), [m]);
            List<(int K, ushort Id, uint Object, uint Cause, byte Phase, ushort Step)> told = [];
            for (int k = 0; k < 120; k++)
                foreach (byte[] x in s.Tick(k * Frame))
                    if (BinaryPrimitives.ReadUInt16BigEndian(x) is InstanceSkillsPoe2.ActionStartedId or InstanceSkillsPoe2.ActionBeginsId)
                        told.Add((k, BinaryPrimitives.ReadUInt16BigEndian(x), BinaryPrimitives.ReadUInt32BigEndian(x.AsSpan(2)), BinaryPrimitives.ReadUInt32BigEndian(x.AsSpan(6)), x[10], BinaryPrimitives.ReadUInt16BigEndian(x.AsSpan(11))));
            var orders = told.Where(x => x.Id == InstanceSkillsPoe2.ActionStartedId).ToList();
            var begins = told.Where(x => x.Id == InstanceSkillsPoe2.ActionBeginsId).ToList();
            Assert.True(orders.Count > 1 && begins.Count > 1);
            Assert.DoesNotContain(told, x => x.Object == s.PlayerId);
            Assert.All(orders, x => Assert.Equal((own ? x.Object : 0, own ? (byte)0x0a : (byte)0, (ushort)0), (x.Cause, x.Phase, x.Step)));
            Assert.All(begins, x => Assert.Equal((own ? x.Object : 0, own && orders.Any(o => o.K == x.K) ? (byte)0x0a : (byte)0, own ? (ushort)9 : (ushort)0), (x.Cause, x.Phase, x.Step)));
            Assert.Contains(begins, x => orders.Any(o => o.K == x.K));
            Assert.Contains(begins, x => orders.All(o => o.K != x.K));
        }
        finally { InstanceSessionPoe2.OrdersInOwnUpdate = true; }
    }

    [Fact]
    public void While_it_strikes_no_order_comes_and_the_next_one_as_its_clip_ends()
    {
        var m = Made(300, 300);
        var seen = Play(World((320, 300), [m]), m, _ => (320, 300), 120);

        Assert.True(seen.Begun.Count >= 2);
        for (int n = 1; n < seen.Begun.Count; n++)
        {
            var between = seen.Orders.Where(o => o.K > seen.Begun[n - 1] && o.K <= seen.Begun[n]).ToList();
            Assert.Equal(seen.Begun[n], Assert.Single(between).K);      // (a second's swing; at its end she is still in range)
            Assert.InRange(seen.Begun[n] - seen.Begun[n - 1], 30, 32);
        }
    }

    [Fact]
    public void One_that_is_not_hurt_lets_her_go_beyond_its_range()
    {
        var m = Made(300, 300, speed: 20, most: 60);
        var seen = Play(World((340, 300), [m]), m, k => (Math.Min(690, 340 + (int)(50 * k * Frame)), 300), 300);

        int beyond = Enumerable.Range(0, 300).First(k => 50 * k * Frame + 40 - 20 * k * Frame > 60);
        var attacks = seen.Orders.Where(o => o.Target is not null).ToList();
        Assert.InRange(attacks[^1].K, beyond - 6, beyond + 45);
        var stands = seen.Orders.First(o => o.Target is null);
        Assert.Equal((InstanceSessionPoe2.MoveSkillId, (ushort)0, stands.At), (stands.Skill, stands.Flags, stands.To));
    }

    /// <summary>Recorded: a male Pict with axes runs at her in its second stance, and is in the first again in the frame in which its blow or a flinch begins.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_axe_pict_runs_at_her_and_strikes_on_its_feet(bool runs)
    {
        const string Id = "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxe";
        InstanceSessionPoe2.RunsAtHer = runs;
        try
        {
            var plain = Made(300, 300, speed: 13);
            var s = World((400, 300), [plain with { VarietyId = Id, Variety = plain.Variety! with { Id = Id } }]);
            s.MonsterSpeeds = Poe2MonsterSpeeds.Load(PresetWorldPoe2.Table("monster-speeds.json"));
            s.RollsSpeed(0, 1);
            var told = new List<(int K, int Stance)>();
            var orders = new List<Order>();
            var begun = new List<int>();
            void Look(IEnumerable<byte[]> messages, int k)
            {
                foreach (var m in messages)
                    switch (BinaryPrimitives.ReadUInt16BigEndian(m))
                    {
                        case InstanceSkillsPoe2.SetStanceId: told.Add((k, m[^1] + 1)); break;
                        case InstanceSkillsPoe2.ActionBeginsId: begun.Add(k); break;
                        case InstanceSkillsPoe2.ActionStartedId: orders.Add(Read(m, k)!); break;
                    }
            }
            const int Flinch = 45;
            for (int k = 0; k < 300 && begun.Count < 1; k++)
            {
                if (k == Flinch) Look(s.HoldLightly(0, k * Frame), k);
                Look(s.Tick(k * Frame), k);
            }
            int first = orders.First(o => o.Target is not null).K, blow = Assert.Single(begun);
            if (!runs) { Assert.Empty(told); return; }
            Assert.Equal([2, 1, 2, 1], told.Select(t => t.Stance));
            Assert.InRange(told[0].K, first, first + 1);
            Assert.Contains(orders, o => o.K == told[0].K);
            Assert.Equal(Flinch, told[1].K);
            Assert.InRange(told[2].K, Flinch + 15, Flinch + 24);
            Assert.Equal(blow, told[3].K);
            // 100 cells in all less her reach: about 13 cells a second would take seven seconds and more.
            Assert.InRange(blow * Frame, 2, 4);
        }
        finally { InstanceSessionPoe2.RunsAtHer = true; }
    }

    /// <summary>Recorded: a hurt one goes on beyond its range for 10 s after it last lost life, then it turns away (28 Dec: 10.0 s still followed, 11.2 s not).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_hurt_one_lets_her_go_ten_seconds_after_its_last_wound(bool letsGo)
    {
        InstanceSessionPoe2.HurtGivesUp = letsGo;
        try
        {
            const double Wound = 1;
            var s = World((340, 300), [Made(300, 300, speed: 20, most: 60)]);
            s.SightRange = false;       // she runs farther than she sees, where it would stand still (SightPoe2Tests): only when it gives up is looked at here
            double last = 0;
            for (int k = 0; k * Frame < 20; k++)
            {
                double now = k * Frame;
                s.Walk.Place(Math.Min(690, 340 + (int)(50 * now)), 300, now);
                if (k == (int)(Wound / Frame)) s.SetMonsterLife(0, 99_000);
                foreach (var m in s.Tick(now)) if (Read(m, k) is { Target: not null }) last = now;
            }
            if (letsGo) Assert.InRange(last - Wound, 10, 11.2); else Assert.True(last > 19, $"{last}");
        }
        finally { InstanceSessionPoe2.HurtGivesUp = true; }
    }

    /// <summary>Recorded: a flinch brings a new order in the same frame, again every 6 frames with the same number, and that one walks when it is over.</summary>
    [Fact]
    public void Through_a_flinch_the_same_order_is_told_again()
    {
        var m = Made(300, 300);
        var s = World((400, 300), [m]);
        for (int k = 0; k < 10; k++) s.Tick(k * Frame);
        var from = s.MonsterCell(0, 9 * Frame);
        var hit = s.HoldLightly(0, 9 * Frame).Select(x => Read(x, 9)).OfType<Order>().ToList();
        double until = s.MonsterStunnedUntil(0);
        Assert.InRange(until - 9 * Frame, 0.2, 1);
        var first = Assert.Single(hit);
        var during = new List<Order>();
        int f = 10;
        for (; f * Frame < until; f++)
        {
            during.AddRange(s.Tick(f * Frame).Select(x => Read(x, f)).OfType<Order>());
            Assert.Equal(from, s.MonsterCell(0, f * Frame));
        }
        Assert.NotEmpty(during);
        Assert.All(during, o => { Assert.Equal(first.N, o.N); Assert.Equal(0, (o.K - 9) % 6); });
        var after = new List<Order>();
        for (int e = f + 12; f < e; f++) after.AddRange(s.Tick(f * Frame).Select(x => Read(x, f)).OfType<Order>());
        Assert.Equal(first.N + 2, after[0].N);
        Assert.True(s.MonsterCell(0, (f - 1) * Frame).X > from.X + 8);
    }

    [Fact]
    public void When_she_dies_the_ones_on_their_way_are_told_to_stand()
    {
        var m = Made(300, 300);
        var s = World((400, 300), [m]);
        for (int k = 0; k < 10; k++) s.Tick(k * Frame);
        s._playerLife = 0;
        var stand = Assert.Single(s.Tick(10 * Frame).Select(x => Read(x, 10)).OfType<Order>());
        Assert.Equal((InstanceSessionPoe2.MoveSkillId, stand.At), (stand.Skill, stand.To));
        Assert.Empty(s.Tick(16 * Frame).Select(x => Read(x, 16)).OfType<Order>());
    }

    [Fact]
    public void One_that_shoots_walks_into_its_range_by_a_Move_order_to_a_fixed_cell()
    {
        var hound = Made(300, 300);
        var archer = hound with { Attack = null, Ranged = new Poe2Monsters.Attack(1, 1, 1000, 50, 21391, 26777) };
        var s = World((400, 300), [archer]);
        var orders = new List<Order>();
        for (int k = 0; k < 90 && !orders.Any(o => o.Skill != InstanceSessionPoe2.MoveSkillId); k++) orders.AddRange(s.Tick(k * Frame).Select(x => Read(x, k)).OfType<Order>());
        Assert.Equal(InstanceSessionPoe2.MoveSkillId, orders[0].Skill);
        Assert.Null(orders[0].Target);
        Assert.True(orders.Count <= 8, $"{orders.Count}");      // (one a decision at most)
        Assert.InRange(400 - orders[^1].At.X, 1, 50);
    }

    [Fact]
    public void Turned_off_it_walks_by_direction_moves()
    {
        var m = Made(300, 300);
        var s = World((340, 300), [m]);
        s.ChaseByOrder = false;
        var seen = Play(s, m, Away, 60);
        Assert.Empty(seen.Orders);
        Assert.Empty(seen.Begun);
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "clock_gettime")]
    static extern int ClockGetTime(int clock, [System.Runtime.InteropServices.Out] long[] secondsAndNanoseconds);

    // The processor time this thread has used (CLOCK_THREAD_CPUTIME_ID).
    static readonly long[] _threadTime = new long[2];

    static double ThreadMilliseconds() => OperatingSystem.IsWindows() ? ThreadCycles() / CyclesAMillisecond.Value
        : ClockGetTime(3, _threadTime) == 0 ? _threadTime[0] * 1000.0 + _threadTime[1] / 1e6 : throw new InvalidOperationException("no thread clock");

    [System.Runtime.InteropServices.DllImport("kernel32")]
    static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);

    // (Windows tells a thread's time in steps of 16 ms, its cycles exactly. -2: this thread.)
    static double ThreadCycles() => QueryThreadCycleTime(-2, out ulong cycles) ? cycles : throw new InvalidOperationException("no thread clock");

    // The cycles of a millisecond in which nothing else ran: the most of fifty.
    static readonly Lazy<double> CyclesAMillisecond = new(() => Enumerable.Range(0, 50).Max(_ =>
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        double cycles = ThreadCycles();
        while (System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds < 1) { }
        return (ThreadCycles() - cycles) / System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }));

    /// <summary>One that is hemmed in goes without a search: every message of 170 of them stays the same, tick for tick.</summary>
    [Fact]
    public void Those_hemmed_in_are_told_the_same_without_a_search()
    {
        List<string> Told(bool unsearched)
        {
            InstanceSessionPoe2.HemmedInUnsearched = unsearched;
            try
            {
                var s = World((400, 300), [.. Enumerable.Range(0, 170).Select(i => Made(240 + i % 17 * 8, 220 + i / 17 * 8, pushiness: i % 10 == 0 ? 70 : 40))]);
                var told = new List<string>();
                for (int k = 0; k < 600; k++)
                {
                    double now = k * Frame;
                    s.Walk.Place((int)Math.Round(400 + 40 * Math.Cos(now)), (int)Math.Round(300 + 40 * Math.Sin(now)), now);
                    told.AddRange(s.Tick(now).Select(m => $"{k} {Convert.ToHexString(m)}"));
                }
                return told;
            }
            finally { InstanceSessionPoe2.HemmedInUnsearched = true; }
        }
        var (searched, not) = (Told(false), Told(true));
        Assert.True(searched.Count > 20000);
        Assert.Equal(searched, not);
    }

    /// <summary>170 of them: messages a second and the longest and the mean tick (LE2_CHASE_COST names a file for the numbers). By orders the round is played
    /// four times, each time with the same work in the same tick: the least time of a tick is what the work takes, the rest is the machine's other programs.
    /// Judged is the processor time of this thread, which does not count the time others ran.</summary>
    [Fact]
    public void A_hundred_and_seventy_cost_little()
    {
        // (LE2_CHASE_TICKS: a line a tick: its ms, messages, kB made, the garbage collections of each age, their pause, and a sum of the messages' bytes.)
        var each = Environment.GetEnvironmentVariable("LE2_CHASE_TICKS") is { Length: > 0 } ? new List<string>() : null;
        string Run(bool orders, out List<double> ticks)
        {
        var pack = Enumerable.Range(0, 170).Select(i => Made(240 + i % 17 * 8, 220 + i / 17 * 8, pushiness: i % 10 == 0 ? 70 : 40)).ToList();   // every tenth shoves the others aside
        var s = World((400, 300), pack);
        s.ChaseByOrder = orders;
        var times = new List<double>();
        var work = new List<double>();
        int sent = 0;
        for (int k = 0; k < 600; k++)
        {
            double now = k * Frame;
            s.Walk.Place((int)Math.Round(400 + 40 * Math.Cos(now)), (int)Math.Round(300 + 40 * Math.Sin(now)), now);
            var (bytes, young, middling, old, paused) = (GC.GetAllocatedBytesForCurrentThread(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            double own = ThreadMilliseconds();
            var messages = s.Tick(now);
            int told = messages.Count;
            own = ThreadMilliseconds() - own;
            double took = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            sent += told;
            times.Add(took);
            work.Add(own);
            each?.Add(FormattableString.Invariant($"{(orders ? "orders" : "moves")} {k} {took:0.00} {told} {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} {GC.CollectionCount(0) - young} {GC.CollectionCount(1) - middling} {GC.CollectionCount(2) - old} {(GC.GetTotalPauseDuration() - paused).TotalMilliseconds:0.00} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(messages.SelectMany(m => m).ToArray()), 0, 6)}"));
        }
        ticks = work;
        times.RemoveRange(0, 60);
        times.Sort();
        return FormattableString.Invariant($"messages a second {sent / (600 * Frame):0}, tick mean {times.Average():0.0} ms, middle {times[times.Count / 2]:0.0}, 99 % {times[times.Count * 99 / 100]:0.0}, longest {times[^1]:0.0}");
        }
        string before = Run(false, out _), told = $"{before} | by orders: {Run(true, out var first)}";
        var least = first;
        for (int n = 0; n < 3; n++) { Run(true, out var again); least = [.. least.Zip(again, Math.Min)]; }
        var sorted = least.Skip(60).Order().ToList();
        double tick = sorted[sorted.Count * 99 / 100];
        told += FormattableString.Invariant($" | the work alone: middle {sorted[sorted.Count / 2]:0.0} ms, 99 % {tick:0.0}, longest {sorted[^1]:0.0}");
        if (Environment.GetEnvironmentVariable("LE2_CHASE_COST") is { Length: > 0 } path) File.WriteAllText(path, told + "\n");
        if (each is not null) File.WriteAllLines(Environment.GetEnvironmentVariable("LE2_CHASE_TICKS")!, each);
        // The bound is the server's beat of 33 ms: a tick that takes longer comes late, and movement stutters. Half of it for one thread's work leaves room for a machine
        // that is busy: the same work measured 12.0 ms (99 %) on a loaded server and 5.9 to 6.4 ms on a quiet one (29 Dec 2026, a pack in which nobody shoves); with every tenth a shover 7.2 ms by the new cell, 8.2 by the old one.
        Assert.True(tick < Frame * 1000 / 2, told);
    }

    // Seen in the lab (28 Dec): it struck, she was put ten cells away and stood there, and it did nothing more for 18 s: the time of its blow had counted
    // as a chase that brings it nowhere, so it waited behind others that were not there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_that_has_just_struck_comes_after_her_again(bool byOrder)
    {
        var s = World((200, 200), [Made(212, 200, speed: 11, size: 4), Made(600, 600, most: 5)]);
        s.ChaseByOrder = byOrder;
        int struck = 0, again = 0;
        double put = double.NaN;
        for (int k = 0; k * Frame < 14; k++)
        {
            double now = k * Frame;
            if (struck == 1 && double.IsNaN(put)) { put = now; var at = s.MonsterCell(0, now); s.Walk.Place(at.X - 10, at.Y, now); }
            foreach (var m in s.Tick(now))
                if (Read(m, k) is { Skill: Swing } o && o.Id == s.MonsterId(0) && (o.Flags != 0x80 || o.Last != 0xff)
                    || BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionBeginsId) { if (double.IsNaN(put)) struck++; else again++; }
        }
        Assert.Equal(1, struck);
        Assert.True(again >= 5, $"{again} blows after she was put away");
    }
}
