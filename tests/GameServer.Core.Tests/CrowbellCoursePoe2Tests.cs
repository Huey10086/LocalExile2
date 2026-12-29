using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Crowbell's way through his three arenas against two fights recorded on the official server (28 Dec, 1.0.1): the markers he runs along, the
/// times between his steps, the gates and what he takes meanwhile. The places are the room's; walls stand at the two gates only.</summary>
[Collection(SharedState.Name)]
public class CrowbellCoursePoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Resurrect = [InstanceCombatPoe2.ResurrectId >> 8, InstanceCombatPoe2.ResurrectId & 0xff, 0, 0];
    const int Width = 1400, Height = 620, Life = 100_000;
    const double Step = 1 / 30.0;

    static readonly (int X, int Y)[] First = [(1250, 272), (1232, 311), (1224, 284), (1220, 296), (1202, 292), (1182, 298), (1164, 309), (1141, 320), (1116, 319),
        (1093, 308), (1078, 290), (1061, 277), (1037, 274), (1011, 275), (976, 275), (947, 276), (918, 275), (883, 275), (1241, 342)];
    static readonly (int X, int Y)[] Second = [(816, 276), (781, 286), (759, 299), (749, 326), (749, 351), (744, 375), (736, 393), (719, 405), (698, 409), (667, 410),
        (632, 414), (614, 426), (601, 446), (594, 469)];
    static readonly (int X, int Y) AtTheGate = (854, 275), AtTheBell = (879, 291), Final = (589, 392), Home = (1240, 290);

    static Poe2CrowbellArena Arena => new((848, 275), (951, 272), (871, 275), Final, AtTheGate, AtTheBell, (842, 275), First, Second);

    static List<(int X, int Y)> Run((int X, int Y) from, IReadOnlyList<(int X, int Y)> path, (int X, int Y) goal)
    {
        List<(int X, int Y)> run = [Poe2CrowbellArena.Start(path, from)];
        while (run[^1] != goal && run.Count < 40) run.Add(Poe2CrowbellArena.Next(path, run[^1], goal));
        return run;
    }

    [Fact]
    public void He_runs_along_the_markers_as_recorded()
    {
        (int X, int Y)[] rest = [(1202, 292), (1182, 298), (1164, 309), (1141, 320), (1116, 319), (1093, 308), (1078, 290), (1061, 277), (1037, 274), (1011, 275), (976, 275),
            (947, 276), (918, 275), (883, 275), AtTheGate];
        Assert.Equal([(1232, 311), (1220, 296), .. rest], Run((1237, 301), First, AtTheGate));
        Assert.Equal([(1250, 272), (1224, 284), .. rest], Run((1237, 275), First, AtTheGate));
        Assert.Equal(Second, Run((854, 275), Second, Arena.End));
    }

    sealed class Fight
    {
        static string? Data()
        {
            string root = AppContext.BaseDirectory;
            while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
            return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
        }

        public readonly InstanceSessionPoe2 Session;
        public readonly List<(double At, string What)> Seen = [];
        readonly byte[] _cells = [.. Enumerable.Repeat((byte)5, Width * Height)];
        readonly Poe2Bosses.Boss _boss;
        public double Now;
        public IReadOnlyList<Poe2Bosses.Skill> Skills => _boss.Skills;

        public static Fight? Begin(bool arena = true, bool area = false) => Data() is { } data ? new(data, arena, area) : null;

        Fight(string data, bool arena, bool area)
        {
            string In(string file) => Path.Combine(data, file);
            var (table, kind) = (Poe2Bosses.Load(In("bosses.json")), Poe2Monsters.Load(In("monster-varieties.json"))[Act1BossScripts.Crowbell]);
            _boss = table.Find(Act1BossScripts.Crowbell)!;
            var attack = new Poe2Monsters.Attack(10, 10, 1000, kind.MaximumAttackDistance, 1, 1);
            var boss = new Poe2Monster(Act1BossScripts.Crowbell, 1, 10, new MonsterObjectPoe2(Home.X, Home.Y, Life, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: kind.SharedStates, Skills: Poe2Bosses.SkillsFor(_boss, 10, attack)), kind with { Components = MonsterObjectPoe2.BaseComponents },
                new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), attack);
            ServerObjectPoe2 Part(string type, int x, string? state, int value, params string[] more) => new(type, x, 275, [.. (string[])["Positioned", "BaseEvents", "Animated"], .. more],
                SharedStates: state is null ? null : [value]) { StateDefaults = state is null ? [] : [(state, value)] };
            var objects = Poe2CrowbellArena.Served([Part(Poe2CrowbellArena.Gate1, 848, "open", 0, "StateMachine", "TriggerableBlockage"),
                Part(Poe2CrowbellArena.Gate2, 951, "open", 1, "StateMachine", "TriggerableBlockage"), Part(Poe2CrowbellArena.Bell, 879, "bellgrab", 0, "StateMachine"),
                Part(Poe2CrowbellArena.RootDoor, 560, null, 0, "Transitionable", "TriggerableBlockage")], dead: false);
            Poe2DoorGround[] grounds = [.. objects.Where(o => o.Shut).Select(o => Poe2DoorGround.Close(o.TypePath, [_cells], () =>
            {
                for (int y = 0; y < Height; y++) Array.Clear(_cells, y * Width + o.GridX - 2, 5);
            }))];
            Session = new(new PlayerObjectPoe2(GridX: 700, GridY: 275, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [boss], walkable: (x, y) => _cells[y * Width + x] != 0, serverObjects: Poe2CrowbellArena.OutIsOpen(objects, grounds), random: new Random(7),
                area: area ? Poe2Areas.ById("G1_11") : null)
            {
                AreaPushes = false, AnimationClips = Poe2AnimationClips.Load(In("animation-clips.json")), BossTable = table, MonsterSkillsEnabled = true,
                VoiceLines = Poe2VoiceLines.Load(In("voice-lines.json")), DoorGrounds = grounds, CrowbellArena = arena ? Arena : null,
            };
            Session.WalkArea = Poe2Pathfinder.Area.FromGrid(_cells, Width, Height);
            foreach (var m in Session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds)) NoteBorn(m);
        }

        /// <summary>A wall round a marker of his way.</summary>
        public void Fence((int X, int Y) at, int cells)
        {
            for (int y = at.Y - cells; y <= at.Y + cells; y++) Array.Clear(_cells, y * Width + at.X - cells, 2 * cells + 1);
        }

        public bool Shut(int x) => _cells[275 * Width + x] == 0;
        public (int X, int Y) Boss => Session.MonsterCell(0, Now);
        public void Stand((int X, int Y) at) => Session.Walk.Place(at.X, at.Y, Now);
        public int Hit(int damage) { int before = Session.MonsterLife(0); foreach (var _ in Session.DamageMonsterQuietly(0, damage, Now)) { } return before - Session.MonsterLife(0); }

        public bool Until(Func<bool> done, double most)
        {
            for (double to = Now + most; Now < to; Now += Step)
            {
                if (done()) return true;
                foreach (var m in Session.Tick(Now)) Note(m);
            }
            return done();
        }

        public double Reaches(string step, double most)
        {
            double from = Now;
            Assert.True(Until(() => Session.CrowbellDoes == step, most), $"{step} not in {most} s: {Session.CrowbellDoes} at {Boss}");
            return Now - from;
        }

        /// <summary>His movement stats as the client has them (0x1d3), and every message with his state machine (0x2f9) by its time.</summary>
        public readonly Dictionary<uint, int> Told = [];
        public readonly List<double> States = [];
        public byte[]? Rise, Born;
        /// <summary>The action speed the client was told, by time.</summary>
        public readonly List<(double At, double Pace)> Paces = [];

        /// <summary>When a clip of this length that began then ends on the client, at the speeds it was told.</summary>
        public double Ends(double began, double clip)
        {
            double pace = Paces.LastOrDefault(p => p.At <= began + 1e-6, (0, 1)).Pace, at = began;
            foreach (var (when, next) in Paces.Where(p => p.At > began + 1e-6))
            {
                if (clip <= (when - at) * pace) break;
                (clip, at, pace) = (clip - (when - at) * pace, when, next);
            }
            return at + clip / pace;
        }

        /// <summary>When an attack of his began (0x1ca, or an order with the old flag that begins at once), and his direction moves (0x64).</summary>
        /// <summary>His orders, their begins and his stances: what he does, the message, and when in the frame it acts (whose update, phase, step).</summary>
        public readonly List<(string? Does, ushort Kind, uint Cause, int Phase, int Step)> Orders = [];
        public readonly List<double> Begun = [], Steps = [];
        /// <summary>His creations and removals, buffs and stances once he was there: what he does and the message.</summary>
        public readonly List<(string? Does, byte[] Message)> Objects = [];

        void NoteBorn(byte[] m)
        {
            if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceProtocolPoe2.CreateObjectId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1001) Born ??= m;
        }

        void Note(byte[] m)
        {
            NoteBorn(m);
            ushort kind = BinaryPrimitives.ReadUInt16BigEndian(m);
            if (m.Length >= 6 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1001) Objects.Add((Session.CrowbellDoes, m));
            if (m.Length > 6 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1001)
            {
                if (kind == InstanceCombatPoe2.StatsUpdateId) foreach (var (key, value) in GearSpiritPoe2Tests.StatsOf(m))
                {
                    Told[key] = value;
                    if (key == InstanceSessionPoe2.ActionSpeedStat) Paces.Add((Now, 1 + value / 100.0));
                }
                if (kind == InstanceSkillsPoe2.ActionBeginsId) Begun.Add(Now);
                if (kind is InstanceSkillsPoe2.ActionStartedId or InstanceSkillsPoe2.ActionBeginsId or InstanceSkillsPoe2.SetStanceId)
                    Orders.Add((Session.CrowbellDoes, kind, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(6)), m[10], BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(11))));
                if (kind == BinaryPrimitives.ReadUInt16BigEndian(InstanceMovementPoe2.DirectionMoveEcho(0, 0, 0, 0, 0))) Steps.Add(Now);
                if (kind == InstanceProgressionPoe2.ComponentUpdateId) States.Add(Now);
                if (kind == InstanceSkillsPoe2.ActionStartedId && (BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) & 0x400) != 0) Begun.Add(Now);
                if (kind == InstanceSkillsPoe2.ActionStartedId && Rise is null && Session.CrowbellDoes == "Rises") Rise = m;
            }
            if (BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.ActionStartedId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != 0x1001) return;
            uint id = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7));
            Seen.Add((Now, id >= ActorSkillsPoe2.FirstSkillId && id - ActorSkillsPoe2.FirstSkillId < _boss.Skills.Count ? _boss.Skills[(int)(id - ActorSkillsPoe2.FirstSkillId)].Id
                : id == ActorSkillsPoe2.BasicActionId(InstanceSessionPoe2.MoveActionId) ? "Move"
                : BossBasicActionsPoe2.Hash16.FirstOrDefault(h => ActorSkillsPoe2.BasicActionId(h.Value) == id).Key ?? $"0x{id:x}"));
        }

        public int State(int o, string name) => Session.ServerObjects[o].State(name) ?? -1;

        /// <summary>From her arrival to the first change's end: he bangs on the gate.</summary>
        public void ToTheGate()
        {
            Until(() => false, 0.2);
            Stand((1000, 275));
            Until(() => false, 0.2);
            Stand((1200, 290));
            Reaches("First", 6);
            Hit(Life);
            Reaches("Bangs", 25);
        }

        public void ToTheDoor()
        {
            ToTheGate();
            Stand((900, 275));
            Reaches("Second", 4);
            Hit(Life);
            Reaches("BreaksDoor", 25);
        }
    }

    // Two hidden buffs at once: the fight's start (monster_damage_taken_+%_final_from_buff_from_ot) and the change (monster_damage_taken_lerp_+%_final_*). Two stats,
    // each a "final" one, so two factors. (By the stats: no recorded change fell into a fight's first six seconds.)
    [Fact]
    public void A_change_within_the_first_six_seconds_takes_both_shares_of_a_hit()
    {
        if (Fight.Begin() is not { } f) return;
        f.Until(() => false, 0.2);
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("First", 6);
        f.Hit(Life);
        Assert.True(f.Until(() => f.Session.CrowbellDoes != "First", 1));
        double start = f.Session.BossTaper(0, f.Now);
        Assert.InRange(start, 0.25, 0.9);
        Assert.InRange(f.Hit(10_000), 10_000 * start * 0.2 - 2, 10_000 * start * 0.2 + 2);
    }

    [Fact]
    public void He_goes_through_all_three_arenas()
    {
        if (Fight.Begin() is not { } f) return;
        var s = f.Session;
        // Both gates are shut; the first opens at her coming (148 cells), and shuts behind her as the second opens (50 cells).
        Assert.True(f.Shut(848) && f.Shut(951) && !f.Shut(560));
        f.Until(() => false, 0.2);
        Assert.False(f.Shut(848));
        Assert.Equal((1, 1), (f.State(0, "open"), f.State(1, "open")));
        Assert.Equal(0, f.Hit(1000));
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        Assert.True(f.Shut(848) && !f.Shut(951));
        Assert.Equal((2, 2), (f.State(0, "open"), f.State(1, "open")));
        Assert.Equal("Waits", s.CrowbellDoes);

        // He rises at 48 cells for 4.03 s.
        f.Stand((1200, 290));
        f.Reaches("Rises", 0.5);
        Assert.InRange(f.Reaches("First", 6), 3.95, 4.15);
        f.Until(() => f.Seen.Any(a => a.What.StartsWith("Crowbell", StringComparison.Ordinal)), 5);

        f.Until(() => false, 6);        // past the first 6 s after he stands, in which every boss takes less
        // One hit takes him to 80 % at most; he ends his attack, roars 2.0 s and runs 47.5 cells a second.
        f.Hit(Life);
        Assert.Equal(80_000, s.MonsterLife(0));
        f.Reaches("Roars", 5);
        Assert.InRange(f.Hit(1000), 199, 201);
        Assert.InRange(f.Reaches("RunsToGate", 4), 1.95, 2.1);
        var (from, began, orders) = (f.Boss, f.Now, f.Seen.Count);
        f.Until(() => f.Boss.X < 1000, 15);
        double way = 0;
        List<(int X, int Y)> markers = [from, .. Run(from, First, AtTheGate).TakeWhile(m => m.X > 1000), f.Boss];
        for (int n = 1; n < markers.Count; n++) way += Math.Sqrt(Math.Pow(markers[n].X - markers[n - 1].X, 2) + Math.Pow(markers[n].Y - markers[n - 1].Y, 2));
        Assert.InRange(way / (f.Now - began), 43, 52);
        double each = (f.Now - began) / f.Seen.Skip(orders).Count(a => a.What == "Move");
        Assert.InRange(each, 0.19, 0.24);
        f.Reaches("Bangs", 8);
        Assert.InRange(f.Boss.X, 850, 858);

        // He bangs until she comes, however long, and nothing hurts him.
        Assert.Equal(0, f.Hit(Life));
        f.Until(() => false, 20);
        Assert.Equal("Bangs", s.CrowbellDoes);
        f.Stand((900, 275));
        f.Reaches("Rages", 0.2);
        Assert.True(f.Shut(951));
        Assert.InRange(f.Reaches("Second", 4), 1.95, 2.15);

        // 45 %: he calms, takes the bell and breaks the first gate.
        f.Hit(Life);
        Assert.Equal(35_000, s.MonsterLife(0));
        f.Reaches("TakesBell", 15);
        Assert.False(f.Shut(951));
        Assert.Equal(1, f.State(2, "bellgrab"));
        double grabs = f.Now;
        f.Until(() => f.State(2, "bellgrab") == 2, 4);
        Assert.InRange(f.Now - grabs, 1.65, 1.76);
        f.Reaches("BreaksDoor", 8);
        double breaks = f.Now;
        f.Until(() => false, Step);
        Assert.Contains(f.Begun, t => t > breaks - 2 * Step);              // as at his rise
        f.Until(() => !f.Shut(848), 4);
        Assert.InRange(f.Now - breaks, 0.82, 0.93);
        Assert.Equal(3, f.State(0, "open"));

        // He runs to the last arena, hides, and fights when she comes: the way out is shut until he falls.
        f.Reaches("Hides", 15);
        f.Until(() => false, 3);
        Assert.Equal((0, "Hides"), (f.Hit(1000), s.CrowbellDoes));
        f.Stand((600, 410));
        f.Reaches("Third", 0.2);
        Assert.True(f.Shut(560));
        Assert.Equal(2, s.ServerObjects[3].TransitionState);
        f.Hit(Life);
        f.Until(() => false, 0.2);
        Assert.True(s.MonsterDead(0));
        Assert.False(f.Shut(560));
    }

    [Fact]
    public void Each_arena_has_its_own_attacks_and_he_never_leaps_or_charges()
    {
        if (Fight.Begin() is not { } f) return;
        string[] Uses(double seconds)
        {
            int from = f.Seen.Count;
            f.Until(() => false, seconds);
            return [.. f.Seen.Skip(from).Select(a => a.What).Where(w => w.StartsWith("Crowbell", StringComparison.Ordinal)).Distinct()];
        }
        f.Until(() => false, 0.2);
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("First", 6);
        var first = Uses(60);
        f.Hit(Life);
        f.Reaches("Bangs", 25);
        f.Stand((900, 275));
        f.Reaches("Second", 4);
        var second = Uses(60);
        f.Hit(Life);
        f.Reaches("Hides", 40);
        f.Stand((600, 410));
        f.Reaches("Third", 5);
        var third = Uses(90);
        Assert.Empty(first.Except(["CrowbellMeleeSlash", "CrowbellMeleeSwipe", "CrowbellMeleeCombo", "CrowbellDoubleSlamEAA"]));
        Assert.Empty(second.Except(["CrowbellMeleeSwipeEnraged", "CrowbellMeleeSlashEnraged", "CrowbellMeleeComboEnraged", "CrowbellSlamWaveEAA", "CrowbellDoubleSlamEAAEnraged"]));
        Assert.Empty(third.Except(["CrowbellMeleeBellSwipe", "CrowbellMeleeBellCombo", "CrowbellBellSlamEAA", "CrowbellBellWhirlEAA"]));
        Assert.True(first.Length == 4 && second.Length == 5 && third.Length == 4, $"{string.Join(" ", first)}; {string.Join(" ", second)}; {string.Join(" ", third)}");
    }

    /// <summary>His run is 47.6 cells a second on the client too (38 x 1.25, stat 237 = 2500): a slow that ends as he begins to change must not take it
    /// from him. (Seen in our client, 29 Dec: he ran 37 there, and jumped 68 cells to where the server had him.)</summary>
    [Fact]
    public void The_client_runs_as_fast_as_the_server_after_a_slow()
    {
        if (Fight.Begin() is not { } f) return;
        f.Until(() => false, 0.2);
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("First", 6);
        SpeedToldPoe2Tests.Slow(f.Session, "chill", f.Now);
        f.Until(() => false, 0.5);
        Assert.True(f.Told.GetValueOrDefault(237u) < 0 || f.Told.GetValueOrDefault(InstanceSessionPoe2.ActionSpeedStat) < 0, "not slowed");
        f.Hit(Life);
        f.Reaches("RunsToGate", 12);
        for (int n = 0; n < 20; n++)
        {
            f.Until(() => false, 0.2);
            Assert.Equal("RunsToGate", f.Session.CrowbellDoes);
            Assert.Equal((2500, 0), (f.Told.GetValueOrDefault(237u), f.Told.GetValueOrDefault(InstanceSessionPoe2.ActionSpeedStat)));
        }
        f.Reaches("Bangs", 12);
        f.Stand((900, 275));
        f.Reaches("Second", 4);
        f.Until(() => false, 0.3);
        Assert.Equal(0, f.Told.GetValueOrDefault(237u));
    }

    /// <summary>He comes out of the ground as recorded: the order aims at himself (flags 0x880) and has its number, and no state is told before its end.
    /// (Seen in our client, 29 Dec: with flags 0x408 and the bar's state behind it he stood in his next idle at once.)</summary>
    // Read by the recorder as the official client had just made him: the eight stats of hidden_monster are his from the start.
    [Fact]
    public void His_object_is_created_with_the_stats_of_a_hidden_monster()
    {
        if (Fight.Begin() is not { } f) return;
        f.Until(() => f.Born is not null, 1);
        Assert.All((uint[])[136, 715, 869, 1175, 5959, 6818, 6819, 17885], key =>
        {
            var pair = new BlobWriter().Stats([(key, 1)]).ToArray()[1..];      // (without the count)
            Assert.True(f.Born!.AsSpan().IndexOf(pair) >= 0, $"stat {key}");
        });
    }

    // Recorded: 0x1eb with buff 2980 came 4.03 s after the order to rise, in the frame of his first attack's order.
    [Fact]
    public void His_first_seconds_buff_begins_as_he_stands_and_not_as_he_rises()
    {
        if (Fight.Begin() is not { } f) return;
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("Rises", 0.5);
        f.Until(() => false, 1);
        Assert.Equal("Rises", f.Session.CrowbellDoes);
        Assert.Equal(1, f.Session.BossTaper(0, f.Now));      // not begun
        f.Reaches("First", 4);
        Assert.InRange(f.Session.BossTaper(0, f.Now), RecordedBossesPoe2.TaperFrom, RecordedBossesPoe2.TaperFrom + 0.05);
    }

    // Recorded on the official server, 28 Dec, 1.0.1: 4443.466 and 4443.500 (rise and stance), 4584.878 (the blow at the gate).
    [Fact]
    public void His_rise_and_his_blow_at_the_gate_act_within_his_own_update()
    {
        using var _ = new Ordered();
        if (Fight.Begin() is not { } f) return;
        f.ToTheDoor();
        f.Until(() => false, 2 * Step);
        Assert.Equal([(InstanceSkillsPoe2.ActionStartedId, 0x1001u, 0x10, 0), (InstanceSkillsPoe2.ActionBeginsId, 0x1001u, 0x10, 6), (InstanceSkillsPoe2.SetStanceId, 0x1001u, 0x09, 2)],
            f.Orders.Where(o => o.Does == "Rises").Take(3).Select(o => (o.Kind, o.Cause, o.Phase, o.Step)));
        Assert.Equal([(InstanceSkillsPoe2.ActionStartedId, 0x1001u, 0x0a, 0), (InstanceSkillsPoe2.ActionBeginsId, 0x1001u, 0x0a, 9)],
            f.Orders.Where(o => o.Does == "BreaksDoor").TakeLast(2).Select(o => (o.Kind, o.Cause, o.Phase, o.Step)));
    }

    // The recorded order instead of the object made anew.
    private sealed class Ordered : IDisposable
    {
        private readonly bool _before = Poe2CrowbellArena.RebornRising;
        public Ordered() => Poe2CrowbellArena.RebornRising = false;
        public void Dispose() => Poe2CrowbellArena.RebornRising = _before;
    }

    // Our client ends the ordered rise in the frame it begins in, and plays one an object is created in (the King, the Executioner's helpers).
    [Fact]
    public void He_is_made_anew_in_the_middle_of_his_rise()
    {
        if (Fight.Begin() is not { } f) return;
        f.Until(() => false, 0.2);
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("Rises", 0.5);
        f.Until(() => false, 3 * Step);
        ushort Kind(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
        var sent = f.Objects.Where(o => o.Does == "Rises").Select(o => o.Message).ToList();
        Assert.DoesNotContain(sent, m => Kind(m) is InstanceSkillsPoe2.ActionStartedId or InstanceSkillsPoe2.ActionBeginsId);
        int gone = sent.FindIndex(m => Kind(m) == Kind(InstanceProtocolPoe2.RemoveObject(0x1001))), made = sent.FindIndex(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId);
        int hidden = sent.FindIndex(m => Kind(m) == Kind(InstanceBuffsPoe2.AddBuff(0x1001, 1, 152))), stance = sent.FindIndex(m => Kind(m) == InstanceSkillsPoe2.SetStanceId);
        Assert.True(gone >= 0 && gone < made && made < stance && stance < hidden, $"{gone} {made} {hidden} {stance}");

        // Recorded: nothing of the object in the frame it is made in; his heading is in the record. (Ours still tells every monster's weapon records apart: MonsterCreated.)
        Assert.Equal(gone + 1, made);
        Assert.All(sent[(made + 1)..stance], m => Assert.Equal(InstanceSkillsPoe2.WeaponRecordsId, Kind(m)));
        Assert.DoesNotContain(sent, m => Kind(m) == InstanceMovementPoe2.OrientationId);
        int heading = sent[made].AsSpan().IndexOf((byte[])[0xe4, 0xcb, 0x96, 0x40]);
        Assert.True(heading > 0, "no heading");

        // The same object as she found, but for the action it is in: its skill and its number, aimed at himself.
        var (first, again) = (Assert.IsType<byte[]>(f.Born), sent[made]);
        Assert.True(again.Length > first.Length, $"{again.Length} {first.Length}");
        byte[] skill = new byte[4], self = [0x01, 0x10, 0, 0];
        BinaryPrimitives.WriteUInt32LittleEndian(skill, BossBasicActionsPoe2.SkillId("ChangeToStance1Immediate")!.Value);
        int at = again.AsSpan().IndexOf(skill);
        Assert.True(at > 0 && first.AsSpan().IndexOf(skill) < 0, "no action");
        Assert.Equal(self, again.AsSpan(at + 10, 4).ToArray());
        // (Up to there three things differ: the object's length, his heading and the flag that an action follows.)
        var other = Enumerable.Range(0, at).Where(k => first[k] != again[k] && (k < heading || k >= heading + 4)).Select(k => (At: k, By: first[k] ^ again[k])).ToList();
        Assert.True(other.Count(o => o.At > 20) == 1 && other[^1].By == 0x10, string.Join(' ', other));

        // Seen and hit from the end of his rise, as recorded.
        f.Reaches("First", 6);
        f.Until(() => false, 0.1);
        Assert.True(f.Hit(100) > 0);
    }

    // Recorded on the official server, 28 Dec, 1.0.1, his third fight: 4556.462 (he waits in the ground), 4580.950 (the bell), 4596.430 (before the last arena).
    [Fact]
    public void He_is_turned_as_recorded()
    {
        if (Fight.Begin() is not { } f) return;
        f.ToTheDoor();
        f.Reaches("Hides", 40);
        f.Until(() => false, 2 * Step);
        var turned = f.Objects.Where(o => BinaryPrimitives.ReadUInt16BigEndian(o.Message) == InstanceMovementPoe2.OrientationId).Select(o => (o.Does,
            When: (o.Message[10], BinaryPrimitives.ReadUInt16BigEndian(o.Message.AsSpan(11))), Angle: BinaryPrimitives.ReadUInt32BigEndian(o.Message.AsSpan(13)), Locked: o.Message[17])).ToList();
        Assert.Equal(("Waits", ((byte)9, (ushort)3), 0x4096cbe4u, (byte)0), turned[0]);
        Assert.Contains(("TakesBell", ((byte)0, (ushort)8), 0x40490fdbu, (byte)0), turned);
        Assert.Equal(("Hides", ((byte)10, (ushort)0)), (turned[^1].Does, turned[^1].When));
        Assert.DoesNotContain(turned, t => t.Does == "Rises");     // made anew, he has it in his record
    }

    // The gate is shut while he strikes at it: his client asks for a clear line unless the skill's record says it needs none.
    [Fact]
    public void The_blow_at_the_gate_tells_that_it_needs_no_clear_line()
    {
        if (Fight.Begin() is not { } f) return;
        uint key = Poe2SkillStatKeys.ByName["skill_no_los_required"];
        var skills = f.Skills;
        Assert.Contains((key, 1), skills.Single(s => s.Id == "CrowbellSmashDoor").RecordStats());
        Assert.DoesNotContain(skills.Single(s => s.Id == "CrowbellMeleeSlash").RecordStats(), s => s.Key == key);
    }

    [Fact]
    public void He_rises_with_the_recorded_order_and_no_state_before_its_end()
    {
        using var _ = new Ordered();
        if (Fight.Begin() is not { } f) return;
        f.Until(() => false, 0.2);
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("Rises", 0.5);
        double began = f.Now - Step;
        f.Reaches("First", 6);
        f.Until(() => false, 0.1);
        var rise = Assert.IsType<byte[]>(f.Rise);
        Assert.Equal(0x880, BinaryPrimitives.ReadUInt16BigEndian(rise.AsSpan(13)));
        Assert.Equal(0x1001u, BinaryPrimitives.ReadUInt32BigEndian(rise.AsSpan(15)));
        Assert.NotEqual(0xffff, BinaryPrimitives.ReadUInt16BigEndian(rise.AsSpan(rise.Length - 3)));
        Assert.Contains(f.Begun, t => t >= began && t < began + 0.1);     // 0x1ca with it: an order without one waits (seen: 4 s idle)
        Assert.DoesNotContain(f.States, t => t >= began && t < began + 3.9);
        Assert.Contains(f.States, t => t >= began + 3.9);
    }

    // The clips' lengths as both clients played them.
    static readonly Dictionary<string, double> Clips = new()
    {
        ["CrowbellMeleeSlash"] = 1.833, ["CrowbellMeleeSwipe"] = 1.833, ["CrowbellMeleeCombo"] = 2.5, ["CrowbellDoubleSlamEAA"] = 2.333, ["CrowbellMeleeSlashEnraged"] = 1.833,
        ["CrowbellMeleeSwipeEnraged"] = 1.833, ["CrowbellMeleeComboEnraged"] = 2.5, ["CrowbellSlamWaveEAA"] = 2, ["CrowbellDoubleSlamEAAEnraged"] = 4.5,
        ["CrowbellMeleeBellSwipe"] = 1.833, ["CrowbellMeleeBellCombo"] = 4, ["CrowbellBellSlamEAA"] = 4, ["CrowbellBellWhirlEAA"] = 4,
    };

    /// <summary>He never stands between two attacks (0.00 s in all 44 rests of three fights): as one clip ends the next attack is ordered, beside her and
    /// from afar, and again every 6 frames while he walks. No direction move is sent.</summary>
    [Theory]
    [InlineData(14, false)]
    [InlineData(45, false)]
    [InlineData(14, true)]
    public void The_next_attack_is_ordered_as_the_last_one_ends(int cells, bool chills)
    {
        if (Fight.Begin() is not { } f) return;
        f.Session.ChaseByOrder = true;
        List<string> late = [];
        void Watch(double seconds, int middle)
        {
            f.Until(() => false, 1);
            var (began, seen, steps) = (f.Begun.Count, f.Seen.Count, f.Steps.Count);
            int away = 0;
            double chilled = 0;
            for (double to = f.Now + seconds; f.Now < to;)
            {
                f.Until(() => false, Step);
                if (chills && f.Now > chilled) { SpeedToldPoe2Tests.Slow(f.Session, "chill", f.Now); chilled = f.Now + 3.1; }      // 2 s of every 3.1
                if (f.Begun.Count > began + away && cells > 20) { away++; f.Stand((f.Boss.X + (f.Boss.X < middle ? cells : -cells), f.Boss.Y)); }
            }
            Assert.Equal(steps, f.Steps.Count);
            var orders = f.Seen.Skip(seen).Where(a => Clips.ContainsKey(a.What)).ToList();
            foreach (double begins in f.Begun.Skip(began))
            {
                if (orders.LastOrDefault(o => o.At <= begins + 1e-6) is not { What: { } what } own || orders.FirstOrDefault(o => o.At > begins + 1e-6) is not { What: not null } next) continue;
                double rest = next.At - f.Ends(begins, Clips[what]);
                if (rest is < -0.05 or > 0.05) late.Add($"{what} at {begins:0.00}: {rest:0.000}");
            }
            Assert.True(f.Begun.Count - began > seconds / 6, $"{f.Begun.Count - began} attacks in {seconds} s, {f.Session.CrowbellDoes} at {f.Boss}: {string.Join(" ", f.Seen.TakeLast(6))}");
        }
        f.Until(() => false, 0.2);
        f.Stand((1000, 275));
        f.Until(() => false, 0.2);
        f.Stand((1200, 290));
        f.Reaches("First", 6);
        f.Stand((f.Boss.X - 14, f.Boss.Y));
        Watch(40, 1200);
        f.Hit(Life);
        f.Reaches("Bangs", 25);
        f.Stand((900, 275));
        f.Reaches("Second", 4);
        f.Stand((f.Boss.X + 14, f.Boss.Y));
        Watch(40, 900);
        f.Hit(Life);
        f.Reaches("Hides", 40);
        f.Stand((600, 410));
        f.Reaches("Third", 5);
        f.Stand((f.Boss.X - 14, f.Boss.Y));
        Watch(40, 660);
        Assert.True(late.Count == 0, string.Join("; ", late));
    }

    [Fact]
    public void After_her_death_he_waits_in_the_first_arena_again()
    {
        if (Fight.Begin() is not { } f) return;
        f.ToTheDoor();
        f.Until(() => !f.Shut(848), 4);
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(f.Session, 0);
        f.Until(() => false, 1);
        f.Session.Handle(Resurrect, f.Now);
        Assert.Equal("Waits", f.Session.CrowbellDoes);
        Assert.Equal((Home, Life), (f.Boss, f.Session.MonsterLife(0)));
        Assert.True(f.Shut(848) && f.Shut(951) && !f.Shut(560));
        Assert.Equal((0, 1, 0), (f.State(0, "open"), f.State(1, "open"), f.State(2, "bellgrab")));
        f.ToTheGate();
    }

    [Fact]
    public void A_marker_he_cannot_come_to_does_not_hold_him()
    {
        if (Fight.Begin() is not { } f) return;
        f.Fence((1093, 308), 14);
        f.ToTheGate();
        Assert.InRange(f.Boss.X, 850, 858);
    }

    /// <summary>She is in his first arena without having come by the gates (a portal she left there): his way out must not be shut.</summary>
    [Fact]
    public void His_run_opens_the_gate_she_did_not_come_through()
    {
        if (Fight.Begin() is not { } f) return;
        f.Stand((1290, 290));
        f.Until(() => false, 0.5);
        Assert.True(f.Shut(848) && f.Shut(951));
        f.Stand((1200, 290));
        f.Reaches("First", 6);
        f.Hit(Life);
        f.Reaches("Bangs", 25);
        Assert.InRange(f.Boss.X, 850, 858);
        Assert.False(f.Shut(951));
    }

    [Fact]
    public void Without_the_arenas_he_fights_on_one_spot()
    {
        if (Fight.Begin(arena: false) is not { } f) return;
        Assert.Null(f.Session.CrowbellDoes);
        f.Stand((1200, 290));
        Assert.True(f.Until(() => f.Session.BossFighting(0), 5));
    }
}
