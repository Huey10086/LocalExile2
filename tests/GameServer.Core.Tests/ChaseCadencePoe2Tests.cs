using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A monster that follows a moving player walks on from leg to leg: each stop begins the client's walk clip anew (seen on
/// 2026-12-27: Jamanra and Rathbreaker stuttered behind a circling player). The client's side here is the rule of its records: it walks to
/// the order's cell plus the direction, there on in the same direction at once, and stands only after a stop.</summary>
[Collection(SharedState.Name)]
public sealed partial class ChaseCadencePoe2Tests : SharedState
{
    public ChaseCadencePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    const double Tick = 1 / 30.0;
    static readonly byte[] ActionId = InstanceSkillsPoe2.ActionStarted(1, 0, 0, 0, 0, 0, 0)[..2];
    static readonly byte[] TeleportId = InstanceMovementPoe2.Teleport(1, 0, 0)[..2], GlideId = InstanceMovementPoe2.MoveTo(1, 0, 0, 1)[..2];
    static readonly Regex Move = new(@"^move (\d+) (-?\d+),(-?\d+) at (-?\d+),(-?\d+) .* speed ([\d.]+) in", RegexOptions.Compiled);

    // Rounds as in the lab's films: 50 cells a second, 17.5 cells from the middle.
    static (int X, int Y) Circle(double t) => ((int)Math.Round(300 + 17.5 * Math.Cos(t * 50 / 17.5)), (int)Math.Round(300 + 17.5 * Math.Sin(t * 50 / 17.5)));

    // One monster's object on the client; `way` is its search where the walk has none of its own (who follows the player: the server does not
    // simulate their client).
    sealed class Shown(double x, double y, MonsterWalk walk, Func<(int X, int Y), (int X, int Y), IReadOnlyList<(int X, int Y)>>? way = null)
    {
        IReadOnlyList<(int X, int Y)> _path = [];
        int _corner;
        double _searched;
        // An action's own clip may move it, which is another matter: it goes on from the server's place.
        public bool Acts;

        public double X = x, Y = y, Speed;
        (int X, int Y) _dir, _aim;
        public bool Walks;
        public int Starts;
        bool _walked;

        public void Order(int dx, int dy, int x, int y, double speed, double now)
        {
            (Speed, _fixed) = (speed, false);
            Acts = false;
            Walks = (dx, dy) != (0, 0);
            if (!Walks) return;
            _aim = (x + Floor(dx), y + Floor(dy));
            _dir = (_aim.X - (int)Math.Round(X), _aim.Y - (int)Math.Round(Y));
            if (_dir == (0, 0)) _dir = (Floor(dx), Floor(dy));
            Search(now);
        }

        // A Move order to a cell, or the way to whom an attack order names while she is out of its range.
        public void To((int X, int Y) aim, double speed, double now)
        {
            (Speed, Walks, _aim, _dir, _fixed) = (speed, aim != ((int)Math.Round(X), (int)Math.Round(Y)), aim, (0, 0), true);
            Search(now);
        }

        bool _fixed;

        static int Floor(int d) => (int)MathF.Floor(d * MonsterWalk.UnitsToCells);

        void Search(double now)
        {
            (int X, int Y) at = ((int)Math.Round(X), (int)Math.Round(Y));
            (_path, _corner, _searched) = (walk.ClientPath?.Invoke(now, at, _aim) ?? way?.Invoke(at, _aim) ?? [at, _aim], 1, now);
        }

        // `refused`: whether a step from one cell into another leads into her body, which the client asks for every cell it enters.
        public void Step(double now, Func<(int X, int Y), (int X, int Y), bool> refused)
        {
            var (x0, y0) = (X, Y);
            Walk(now);
            (int X, int Y) was = ((int)Math.Round(x0), (int)Math.Round(y0)), cell = ((int)Math.Round(X), (int)Math.Round(Y));
            if (cell == was || !refused(was, cell)) return;
            (X, Y, _path) = (x0, y0, []);       // it stands there until its next search
        }

        void Walk(double now)
        {
            if (Walks && !_walked) Starts++;
            _walked = Walks;
            if (!Walks) return;
            if (now - _searched >= MonsterWalk.RepathSeconds) { if (!_fixed) _aim = ((int)Math.Round(X) + _dir.X, (int)Math.Round(Y) + _dir.Y); Search(now); }
            for (double left = Speed * Tick; left > 1e-6;)
            {
                if (_corner >= _path.Count)
                {
                    // At its aim it goes on in the same direction at once; at the end of a way that does not lead there it stands.
                    if (_path.Count == 0 || _path[^1] != _aim || _dir == (0, 0)) return;
                    _aim = (_aim.X + _dir.X, _aim.Y + _dir.Y);
                    Search(now);
                    if (_path.Count < 2) return;
                }
                var to = _path[_corner];
                double dx = to.X - X, dy = to.Y - Y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d > left) { (X, Y) = (X + dx * left / d, Y + dy * left / d); return; }
                (X, Y) = to;
                _corner++;
                left -= d;
            }
        }
    }

    // Held: the longest time one of them stood out of reach of her; Behind: the mean distance to her; Hits: how often she lost life;
    // StoodFar: the share of the time in which one stood out of reach of her; Walked: the cells one went in a second.
    internal sealed record Told(double Stops, double Starts, double Messages, double Far, double Actions, double Nearest, double FirstAction,
        double Held = 0, double Behind = 0, double Hits = 0, double StoodFar = 0, double Walked = 0);

    // An action as it starts: whose, from which cell, at which, her cell, where the client has him, the skill.
    sealed record Strike(double Now, int I, (int X, int Y) At, (int X, int Y) Aim, (int X, int Y) Her, (double X, double Y) Shown, uint Skill);

    static Told Follow(InstanceSessionPoe2 s, Func<double, (int X, int Y)> player, double seconds, int monsters = 1, double from = 2, Action<Strike>? strikes = null, Action<string>? line = null) =>
        Follow(s, player, seconds, [.. Enumerable.Range(0, monsters).Select(i => (s.MonsterId(i), s.MonsterWalkOf(i), s.BodySizeOf(i)))], from, strikes, line: line);

    // Who: object id, walk, and the size of a body that hers keeps out (0: one she walks through).
    internal static Told Follow(InstanceSessionPoe2 s, Func<double, (int X, int Y)> player, double seconds, IReadOnlyList<(uint Id, MonsterWalk Walk, int Size)> who, double from,
        object? strikes = null, double begin = 0, Func<(int X, int Y), (int X, int Y), IReadOnlyList<(int X, int Y)>>? way = null, Action<string>? line = null)
    {
        int monsters = who.Count;
        bool monster = who.Count > 0 && who[0].Size > 0;
        var shown = who.Select(w => { var p = w.Walk.Position(begin); return new Shown(p.X, p.Y, w.Walk, way); }).ToArray();
        var orders = new List<(uint Id, int Dx, int Dy, int X, int Y, double Speed)>();
        double clock = begin;
        s.MonsterTrace = told =>
        {
            line?.Invoke(FormattableString.Invariant($"{clock:0.00}  {told}"));
            if (Move.Match(told) is not { Success: true } m) return;
            int N(int g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
            orders.Add(((uint)N(1), N(2), N(3), N(4), N(5), double.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture)));
        };
        var ids = Enumerable.Range(0, monsters).ToDictionary(i => who[i].Id, i => i);
        if (monster) s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var stands = new ((double X, double Y) At, double Since)[monsters];
        double held = 0, behind = 0, walked = 0;
        int stood = 0;
        var was = new (double X, double Y)?[monsters];
        int hits = 0, life = s.PlayerLife;
        int stops = 0, sent = 0, far = 0, looks = 0, actions = 0, before = 0;
        double nearest = double.MaxValue, first = double.PositiveInfinity;
        for (int k = 0; k * Tick < seconds; k++)
        {
            double now = begin + k * Tick;
            clock = now;
            var at = player(now);
            s.Walk.Place(at.X, at.Y, now);
            var messages = s.Tick(now);
            var her = new Poe2Pathfinder.Body(at.X, at.Y, Poe2ClientReach.Player.Size);
            long Off((int X, int Y) c) => (long)(c.X - at.X) * (c.X - at.X) + (long)(c.Y - at.Y) * (c.Y - at.Y);
            for (int i = 0; i < monsters; i++)
                shown[i].Step(now, (a, b) => who[i].Size > 0 && Poe2Bodies.Blocks(b, who[i].Size, her) && (!Poe2Bodies.Blocks(a, who[i].Size, her) || Off(b) < Off(a)));
            if (s.PlayerLife < life && now >= from) hits++;
            life = s.PlayerLife;
            if (now < from) before = shown.Sum(c => c.Starts);
            foreach (var o in orders)
            {
                if (!ids.TryGetValue(o.Id, out int i)) continue;
                shown[i].Order(o.Dx, o.Dy, o.X, o.Y, o.Speed, now);
                if (now < from) continue;
                sent++;
                if ((o.Dx, o.Dy) == (0, 0)) stops++;
            }
            orders.Clear();
            foreach (var m in messages)
            {
                if (m.Length < 6 || !ids.TryGetValue(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), out int i)) continue;
                var head = m.AsSpan(0, 2);
                if (head.SequenceEqual(ActionId) && strikes is Action<Strike> told) told(Read(m, now, i, at, (shown[i].X, shown[i].Y)));
                if (head.SequenceEqual(ActionId)) { stands[i].Since = now; if (now >= from) actions++; first = Math.Min(first, now); (shown[i].Walks, shown[i].Acts) = (false, true); }
                if (head.SequenceEqual(TeleportId) || head.SequenceEqual(GlideId)) (shown[i].X, shown[i].Y) = who[i].Walk.Position(now);
            }
            for (int i = 0; i < monsters; i++) if (shown[i].Acts) (shown[i].X, shown[i].Y) = who[i].Walk.Position(now);
            if (now < from) continue;
            for (int i = 0; i < monsters; i++)
            {
                var p = who[i].Walk.Position(now);
                double off = Math.Sqrt(Math.Pow(p.X - at.X, 2) + Math.Pow(p.Y - at.Y, 2));
                behind += off;
                double step = was[i] is { } old ? Math.Sqrt(Math.Pow(p.X - old.X, 2) + Math.Pow(p.Y - old.Y, 2)) : 0;
                walked += step;
                if (was[i] is not null && step < 0.15 && off >= HeldCells) stood++;     // (4.5 cells a second)
                was[i] = p;
                if (stands[i].Since == 0 || off < HeldCells || Math.Abs(p.X - stands[i].At.X) + Math.Abs(p.Y - stands[i].At.Y) > 2) stands[i] = (p, now);
                held = Math.Max(held, now - stands[i].Since);
                looks++;
                if (Math.Sqrt(Math.Pow(p.X - shown[i].X, 2) + Math.Pow(p.Y - shown[i].Y, 2)) > 5) far++;
                nearest = Math.Min(nearest, off);
                line?.Invoke(FormattableString.Invariant($"{now:0.00} {i} her {at.X},{at.Y} he {p.X:0.0},{p.Y:0.0} client {shown[i].X:0.0},{shown[i].Y:0.0}"));
            }
        }
        double span = (begin + seconds - from) * monsters;
        return new(stops / span, (shown.Sum(c => c.Starts) - before) / span, sent / span, looks == 0 ? 0 : (double)far / looks, actions, nearest, first, held, looks == 0 ? 0 : behind / looks, hits, looks == 0 ? 0 : (double)stood / looks, walked / span);
    }

    // Farther from her than this one who stands does not wait for a strike.
    const double HeldCells = 25;

    static Strike Read(byte[] m, double now, int i, (int X, int Y) her, (double X, double Y) shown)
    {
        int at = 15;    // the id, the object header and the flags
        if ((m[14] & 0x80) != 0) at += 4;
        int Next() => InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int v) ? v : throw new InvalidDataException();
        (int X, int Y) from = (Next(), Next()), aim = (Next(), Next());
        return new(now, i, from, aim, her, shown, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at)));
    }

    static InstanceSessionPoe2 World(bool join, IReadOnlyList<Poe2Monster> monsters, Poe2Bosses? table = null, Poe2AnimationClips? clips = null, Room? room = null, int seed = 1)
    {
        var (x, y) = room?.Way[0] ?? (317, 300);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: y, Life: 1_000_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: room is null ? (_, _) => true : room.Open, monsters: monsters, random: new Random(seed))
            { MonsterSkillsEnabled = true, ChaseByOrder = false, ChaseLegsJoin = join, WideWay = join, BossTable = table ?? Poe2Bosses.Empty, AnimationClips = clips ?? Poe2AnimationClips.Empty,
                MonsterStartLine = room is not null, ShotGrid = room is null ? null : (room.Cells, room.Width, room.Height) };
        s.WalkArea = room is null ? new Poe2Pathfinder.Area(700, 700, (_, _) => 255) : Poe2Pathfinder.Area.FromGrid(room.Cells, room.Width, room.Height);
        return s;
    }

    static Poe2Monster Made(string id, double speed, int reach, int x, int y, int size = 5)
    {
        var v = new Poe2Monsters.Variety(id, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: reach,
            MovementSpeed: (int)speed, MaxAgroRange: 200, ObjectSize: size);
        return new(id, 1736, 2, new MonsterObjectPoe2(x, y, 100_000, MonsterObjectPoe2.BaseComponents), v, null, new Poe2Monsters.Attack(1, 1, 1000, reach, 21391, 26777));
    }

    // A boss who has nothing to strike with: Jamanra's and Rathbreaker's speeds.
    static InstanceSessionPoe2 Follower(bool join, double speed)
    {
        const string Id = "Metadata/Monsters/Test/Follower";
        var s = World(join, [Made(Id, speed, 10, 300, 300)]);
        s.OverrideBoss(Id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        return s;
    }

    [Theory]
    [InlineData(39)]
    [InlineData(45)]
    public void A_boss_that_follows_a_circling_player_does_not_stop_at_every_leg(double speed)
    {
        var before = Follow(Follower(false, speed), Circle, 20);
        var now = Follow(Follower(true, speed), Circle, 20);

        Assert.True(before.Stops > 1.5, $"{before}");
        Assert.True(now.Stops < 1, $"{now}");
        Assert.True(now.Starts < 1, $"{now}");
        Assert.True(now.Messages <= before.Messages + 0.5, $"{before} {now}");
        Assert.True(now.Far < 0.02, $"{now}");
        Assert.True(now.Nearest > 5, $"{now}");
    }

    [Fact]
    public void One_who_reaches_a_player_who_stops_stands_where_he_would_strike()
    {
        // She runs for two seconds and stands.
        (int X, int Y) Way(double t) => (317 + (int)(30 * Math.Min(t, 2)), 300);
        var (old, s) = (Follower(false, 45), Follower(true, 45));
        Follow(old, Way, 6);
        var told = Follow(s, Way, 6, from: 4);

        Assert.Equal(0, told.Messages);
        double Stands(InstanceSessionPoe2 w) => w.MonsterPosition(0, 6) is var p ? Math.Sqrt(Math.Pow(p.X - 377, 2) + Math.Pow(p.Y - 300, 2)) : 0;
        Assert.InRange(Stands(s), 9, Stands(old) + 1);
    }

    /// <summary>A strike told at the very edge of the reach is one that the client first walks into, after her: the lab's Rathbreaker struck five cells
    /// from where the server had him (2026-12-27, 13:00:24 and 13:00:48).</summary>
    [Theory]
    [InlineData(41), InlineData(45), InlineData(60)]
    public void A_monster_that_comes_running_strikes_from_a_cell_within_its_reach(int speed)
    {
        var strikes = new List<Strike>();
        var v = Made("Metadata/Monsters/Test/Hound", speed, 7, 185, 300, 3);
        (int X, int Y) Away(double t) => (200 + (int)(37 * t), 300);
        Follow(World(true, [v]), Away, 15, from: 0, strikes: strikes.Add);
        Assert.NotEmpty(strikes);
        var body = v.Variety!.Body;
        int reach = Poe2ClientReach.Reach(Poe2ClientReach.MeleeMaximumDistance(v.Attack!.Reach, 0, body, Poe2ClientReach.Player), body, Poe2ClientReach.Player);
        Assert.All(strikes, x => Assert.True(x.Her.X + 1 - (x.At.X - 1) <= reach, $"{x} {reach}"));
    }

    [Fact]
    public void A_monster_that_runs_after_a_player_strikes_without_a_stop_on_the_way()
    {
        (int X, int Y) Away(double t) => (200 + (int)(37 * t), 300);
        var old = Follow(World(false, [Made("Metadata/Monsters/Test/Hound", 45, 7, 185, 300, 3)]), Away, 10, from: 0);
        var now = Follow(World(true, [Made("Metadata/Monsters/Test/Hound", 45, 7, 185, 300, 3)]), Away, 10, from: 0);

        Assert.True(now.Actions > 0, $"{now}");
        Assert.True(now.FirstAction <= old.FirstAction + 0.3, $"{old} {now}");
        Assert.True(now.Stops <= now.Actions / 10.0 + 0.01, $"{old} {now}");      // a stop only for a strike
    }

    static readonly Lazy<Dictionary<string, Poe2Monsters.Variety>> Varieties = new(() => new[] { "", "-later", "-endgame" }
        .SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table($"monster-varieties{f}.json"))).GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First().Value));

    // The mean of each kind of monster over the rows of all parts (InPartsAttribute.Together), for the part that ends last; for the others none.
    static List<(string Kind, Told Old, Told New)> Means(string test, int part, int parts, bool whole, IEnumerable<(string Kind, Told Old, Told New)> rows)
    {
        string[] kinds = ["boss", "ordinary", "rare", "pack"];
        double[] Of(Told t) => [t.Stops, t.Starts, t.Messages, t.Far, t.Actions, t.Nearest, t.FirstAction, t.Held, t.Behind, t.Hits, t.StoodFar, t.Walked];
        int each = 1 + 2 * Of(new(0, 0, 0, 0, 0, 0, 0)).Length;
        var mine = new double[kinds.Length * each];
        foreach (var (kind, old, now) in rows)
        {
            int at = Array.IndexOf(kinds, kind) * each;
            Assert.True(at >= 0, kind);
            foreach (double v in (double[])[1, .. Of(old), .. Of(now)]) mine[at++] += v;
        }
        if ((whole ? mine : InPartsAttribute.Together(test, part, parts, mine)) is not { } sums) return [];
        Told Mean(double[] of, int from, double n) => new(of[from] / n, of[from + 1] / n, of[from + 2] / n, of[from + 3] / n, of[from + 4] / n, of[from + 5] / n, of[from + 6] / n,
            of[from + 7] / n, of[from + 8] / n, of[from + 9] / n, of[from + 10] / n, of[from + 11] / n);
        var means = kinds.Select((kind, k) => (Kind: kind, At: k * each)).Where(k => sums[k.At] > 0)
            .Select(k => (k.Kind, Mean(sums, k.At + 1, sums[k.At]), Mean(sums, k.At + 1 + each / 2, sums[k.At]))).ToList();
        Assert.NotEmpty(means);
        return means;
    }

    /// <summary>The rule for all: every boss that walks, and a sample of the other monsters, ordinary, rare and in a pack of six, with the
    /// real data, behind a circling player. LE2_CHASE_OUT names a file for the table.</summary>
    [Theory]
    [InParts(6)]
    public void No_monster_stops_and_starts_again_and_again_behind_a_circling_player(int part, int parts)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        string? path = Environment.GetEnvironmentVariable("LE2_CHASE_OUT") is { Length: > 0 } named ? named : null;
        if (path is not null && part > 0) return;        // the first part writes the whole
        var (clips, table) = (Clips.Value, Table.Value);
        var cases = new List<(string Kind, Poe2Monsters.Variety V)>();
        int n = 0;
        foreach (var v in Varieties.Value.Values.Where(v => v.MovementSpeed > 0).OrderBy(v => v.Id, StringComparer.Ordinal))
        {
            if (Script(v.Id) is { Immobile: false }) cases.Add(("boss", v));
            else if (Script(v.Id) is null && Poe2Monsters.AttackOf(v, Level) is not null && ++n % 12 == 0)
                cases.AddRange([("ordinary", v), ("rare", v), ("pack", v)]);
        }
        var rows = new ConcurrentBag<(string Kind, string Id, double Speed, Told Old, Told New)>();
        var failed = new ConcurrentBag<string>();
        Parallel.ForEach(InPartsAttribute.Of(cases, part, parts, whole: path is not null), new ParallelOptions { MaxDegreeOfParallelism = 6 }, c =>
        {
            Told Run(bool join)
            {
                int many = c.Kind == "pack" ? 6 : 1;
                var s = World(join, [.. Enumerable.Range(0, many).Select(i => Real(c.V, 300 + i % 3 * 12 - (many > 1 ? 12 : 0), 300 + i / 3 * 12, c.Kind == "rare" ? MonsterRarity.Rare : MonsterRarity.Normal))], table, clips);
                if (c.Kind == "boss") s.OverrideBoss(c.V.Id, Script(c.V.Id)!);
                return Follow(s, Circle, 20, many, 3);
            }
            try { rows.Add((c.Kind, c.V.Id, c.V.MovementSpeed, Run(false), Run(true))); }
            catch (Exception e) { failed.Add($"{c.Kind} {c.V.Id}: {e}"); }
        });
        string Row(string kind, string id, double speed, Told a, Told b) => FormattableString.Invariant(
            $"{kind}\t{id}\t{speed:0.#}\t{a.Stops:0.00}\t{b.Stops:0.00}\t{a.Starts:0.00}\t{b.Starts:0.00}\t{a.Messages:0.00}\t{b.Messages:0.00}\t{a.Far:0.000}\t{b.Far:0.000}\t{a.Actions}\t{b.Actions}\t{a.Nearest:0.0}\t{b.Nearest:0.0}");
        if (path is not null)
            File.WriteAllLines(path, ["kind\tid\tspeed\tstops\tnow\tstarts\tnow\tmessages\tnow\tfar\tnow\tactions\tnow\tnearest\tnow",
                .. rows.OrderBy(r => r.Kind).ThenByDescending(r => r.New.Starts).Select(r => Row(r.Kind, r.Id, r.Speed, r.Old, r.New)), .. failed]);
        Assert.True(failed.IsEmpty, string.Join("\n", failed));
        foreach (var kind in Means(nameof(No_monster_stops_and_starts_again_and_again_behind_a_circling_player), part, parts, path is not null, rows.Select(r => (r.Kind, r.Old, r.New))))
        {
            double Mean(Func<Told, double> of, bool now) => of(now ? kind.New : kind.Old);
            string told = FormattableString.Invariant($"{kind.Kind}: starts {Mean(t => t.Starts, false):0.00} to {Mean(t => t.Starts, true):0.00}, messages {Mean(t => t.Messages, false):0.00} to {Mean(t => t.Messages, true):0.00}, far {Mean(t => t.Far, false):0.000} to {Mean(t => t.Far, true):0.000}, actions {Mean(t => t.Actions, false):0.0} to {Mean(t => t.Actions, true):0.0}");
            Assert.True(Mean(t => t.Starts, true) <= Mean(t => t.Starts, false), told);
            Assert.True(Mean(t => t.Messages, true) <= Mean(t => t.Messages, false) * 1.2 + 0.1, told);
            Assert.True(Mean(t => t.Far, true) <= Mean(t => t.Far, false) + 0.01, told);
            Assert.True(Mean(t => t.Actions, true) >= Mean(t => t.Actions, false) * 0.85, told);
        }
    }
}
