using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The same chases in rooms with walls, pillars and doors, the strikes of the fast monsters one by one, and those who walk with the player.
public sealed partial class ChaseCadencePoe2Tests
{
    /// <summary>A walk grid in the client's values (how many cells it is to the nearest wall, 5 at most; 0: closed) and a round through it.</summary>
    internal sealed class Room
    {
        public readonly byte[] Cells;
        public readonly int Width, Height;
        public readonly (int X, int Y)[] Way;
        readonly double[] _length;

        public Room(int width, int height, Func<int, int, bool> open, (int X, int Y)[] stops)
        {
            (Width, Height, Cells) = (width, height, new byte[width * height]);
            bool Free(int x, int y) => x > 0 && y > 0 && x < width - 1 && y < height - 1 && open(x, y);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (!Free(x, y)) continue;
                    double near = 5;
                    for (int dy = -5; dy <= 5; dy++) for (int dx = -5; dx <= 5; dx++) if (!Free(x + dx, y + dy)) near = Math.Min(near, Math.Sqrt(dx * dx + dy * dy));
                    Cells[y * width + x] = (byte)Math.Round(near);
                }
            Way = Round(stops);
            _length = Lengths();
        }

        public Room(byte[] cells, int width, int height, (int X, int Y)[] stops)
        {
            (Cells, Width, Height) = (cells, width, height);
            Way = Round(stops);
            _length = Lengths();
        }

        (int X, int Y)[] Round((int X, int Y)[] stops) =>
            [.. stops.SelectMany((from, k) => GridPath.Route((x, y) => Value(x, y) >= 3, from, stops[(k + 1) % stops.Length], 0, 200_000).SkipLast(1))];

        double[] Lengths()
        {
            var sums = new double[Way.Length + 1];
            for (int k = 0; k < Way.Length; k++)
                sums[k + 1] = sums[k] + Math.Sqrt(Math.Pow(Way[(k + 1) % Way.Length].X - Way[k].X, 2) + Math.Pow(Way[(k + 1) % Way.Length].Y - Way[k].Y, 2));
            return sums;
        }

        public int Value(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? 0 : Cells[y * Width + x];
        public bool Open(int x, int y) => Value(x, y) > 0;

        // Where one is who runs the round at `speed` from the time `from`, and stands from `until` on.
        public (int X, int Y) At(double t, double speed, double from = 0, double until = double.PositiveInfinity)
        {
            double way = Math.Max(0, Math.Min(t, until) - from) * speed % _length[^1];
            int k = Array.BinarySearch(_length, way);
            if (k < 0) k = ~k - 1;
            var (a, b) = (Way[k % Way.Length], Way[(k + 1) % Way.Length]);
            double share = k + 1 < _length.Length ? (way - _length[k]) / (_length[k + 1] - _length[k]) : 0;
            return ((int)Math.Round(a.X + (b.X - a.X) * share), (int)Math.Round(a.Y + (b.Y - a.Y) * share));
        }

        // Own of this test, not the server's: every cell the straight line touches, sampled ten times a cell.
        public bool Clear((double X, double Y) a, (double X, double Y) b)
        {
            int n = (int)Math.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)) * 10) + 1;
            for (int k = 0; k <= n; k++)
            {
                double x = a.X + (b.X - a.X) * k / n, y = a.Y + (b.Y - a.Y) * k / n;
                (int X, int Y) cell = ((int)Math.Round(x), (int)Math.Round(y));
                // (One whose corner it only grazes is no wall between them: the client's line goes from cell to cell past it.)
                if (!Open(cell.X, cell.Y) && Math.Sqrt(Math.Pow(x - cell.X, 2) + Math.Pow(y - cell.Y, 2)) < 0.42) return false;
            }
            return true;
        }
    }

    // Three rooms in a row and a corridor behind them: doors 17, 9, 13 and 15 cells wide, pillars in the first and the third room.
    // LE2_CHASE_MAP names another map (its size, the round's stops, the rows), such as the piece of a real area that the lab wrote down.
    static readonly Lazy<Room> Rooms = new(() => Environment.GetEnvironmentVariable("LE2_CHASE_MAP") is { Length: > 0 } map ? Read(map) : new(253, 161, (x, y) =>     // whole tiles of 23 cells, as every area
        x < 240 &&
        !(x is >= 100 and <= 104 && y < 124 && y is < 70 or > 86) && !(x is >= 160 and <= 164 && y < 124 && y is < 30 or > 38)
        && !(y is >= 124 and <= 128 && x is not (>= 40 and <= 54 or >= 191 and <= 203))
        && !(x is >= 66 and <= 74 && y is >= 40 and <= 48) && !(x is >= 66 and <= 74 && y is >= 84 and <= 92) && !(x is >= 190 and <= 198 && y is >= 60 and <= 68),
        [(50, 60), (102, 78), (130, 60), (162, 34), (205, 75), (197, 126), (190, 142), (55, 142), (47, 126)]));

    static Room Read(string path)
    {
        var lines = File.ReadAllLines(path);
        int[] size = [.. lines[0].Split(' ').Select(int.Parse)];
        return new([.. lines.Skip(2).SelectMany(l => l.Trim()).Select(c => (byte)(c - '0'))], size[0], size[1],
            [.. lines[1].Trim().Split(' ').Select(p => p.Split(',')).Select(p => (int.Parse(p[0]), int.Parse(p[1])))]);
    }

    const double RunSpeed = DirectionWalk.DefaultSpeed;

    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Lazy<Poe2Bosses> Table = new(() => Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json")));
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<BossRegistryPoe2> Late = new(() =>
    {
        var late = new BossRegistryPoe2();
        InstanceSessionPoe2.RegisterLate(late, Poe2BossesLate.Load(PresetWorldPoe2.Table("bosses-late.json")));
        return late;
    });
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);

    static BossScriptPoe2? Script(string id) =>
        InstanceSessionPoe2.BossScripts.Find(id) ?? Late.Value.Find(id) ?? (Table.Value.Find(id) is { } b ? BossScriptPoe2.FromData(b) : null);

    static Poe2Monster Real(Poe2Monsters.Variety v, int x, int y, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var attack = Poe2Monsters.AttackOf(v, Level);
        var m = new Poe2Monster(v.Id, v.Row, 38, new MonsterObjectPoe2(x, y, 100_000, v.Components, SharedStates: v.SharedStates,
            Skills: Table.Value.Find(v.Id) is { } boss ? Poe2Bosses.SkillsFor(boss, 38, attack) : null) { Rarity = rarity }, v, Level, attack, Poe2Monsters.RangedOf(v, Level));
        // (One without a skill of its own, a totem, stays as it is, as on the server.)
        return Script(v.Id) is null ? Kits.Value.Equip(m, clips: Clips.Value) ?? m : m;
    }

    // One of the data, or six of it, behind her on the round through the rooms: she runs 26 s and then stands for four.
    static Told InRooms(string kind, Poe2Monsters.Variety v, bool join, Room room, double speed, Action<Strike>? strikes = null, Action<string>? line = null)
    {
        int many = kind == "pack" ? 6 : 1;
        var (x, y) = room.Way[0];
        var s = World(join, [.. Enumerable.Range(0, many).Select(i => Real(v, x - 14 - i % 3 * 12, y - (many > 1 ? 6 : 0) + i / 3 * 12))], Table.Value, Clips.Value, room);
        if (kind == "boss") s.OverrideBoss(v.Id, Script(v.Id)!);
        return Follow(s, t => room.At(t, speed, 0.5, 26), 30, many, 3, strikes, line);
    }

    /// <summary>One who is held stands far from her, and goes less far: that is compared for all. The mean distance to her is compared only for one
    /// alone. Her way is a round, on which one slower than she who stands meets her again sooner than one who runs after her, and in a pack a single
    /// cell at the first leap decides who gets through a door first: over twelve starts the packs' mean changed by -0.6 to 1.4 cells, while they stood
    /// far from her 16 % of the time instead of 24 % and went 19 cells a second instead of 17, at every start. LE2_CHASE_ROOMS names a file for the table.</summary>
    [Theory]
    [InParts(8)]
    public void Nobody_is_held_at_a_door_or_a_corner_longer_than_before(int part, int parts)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        string? path = Environment.GetEnvironmentVariable("LE2_CHASE_ROOMS") is { Length: > 0 } named ? named : null;
        if (path is not null && part > 0) return;        // the first part writes the whole
        var cases = new List<(string Kind, Poe2Monsters.Variety V)>();
        int n = 0, b = 0;
        foreach (var v in Varieties.Value.Values.Where(v => v.MovementSpeed > 0).OrderBy(v => v.Id, StringComparer.Ordinal))
        {
            if (Script(v.Id) is { Immobile: false }) { if (++b % 3 == 0 || v.Id.Contains("Jamanra") || v.Id.Contains("Rathbreaker")) cases.Add(("boss", v)); }
            else if (Script(v.Id) is null && Poe2Monsters.AttackOf(v, Level) is not null && ++n % 12 == 0) cases.AddRange([("ordinary", v), .. n % 36 == 0 ? new[] { ("pack", v) } : []]);
        }
        var rows = new ConcurrentBag<(string Kind, Poe2Monsters.Variety V, Told Old, Told New)>();
        var failed = new ConcurrentBag<string>();
        Parallel.ForEach(InPartsAttribute.Of(cases, part, parts, whole: path is not null), new ParallelOptions { MaxDegreeOfParallelism = 6 }, c =>
        {
            try { rows.Add((c.Kind, c.V, InRooms(c.Kind, c.V, false, Rooms.Value, RunSpeed), InRooms(c.Kind, c.V, true, Rooms.Value, RunSpeed))); }
            catch (Exception e) { failed.Add($"{c.Kind} {c.V.Id}: {e}"); }
        });
        if (path is not null)
            File.WriteAllLines(path, ["kind\tid\tspeed\tsize\tstops\tnow\tstarts\tnow\tmessages\tnow\tfar\tnow\tactions\tnow\theld\tnow\tbehind\tnow\thits\tnow\tstood\tnow\twalked\tnow",
                .. rows.OrderBy(r => r.Kind).ThenByDescending(r => r.New.Held).Select(r => FormattableString.Invariant(
                    $"{r.Kind}\t{r.V.Id}\t{r.V.MovementSpeed}\t{r.V.ObjectSize}\t{r.Old.Stops:0.00}\t{r.New.Stops:0.00}\t{r.Old.Starts:0.00}\t{r.New.Starts:0.00}\t{r.Old.Messages:0.00}\t{r.New.Messages:0.00}\t{r.Old.Far:0.000}\t{r.New.Far:0.000}\t{r.Old.Actions}\t{r.New.Actions}\t{r.Old.Held:0.0}\t{r.New.Held:0.0}\t{r.Old.Behind:0.0}\t{r.New.Behind:0.0}\t{r.Old.Hits}\t{r.New.Hits}\t{r.Old.StoodFar:0.000}\t{r.New.StoodFar:0.000}\t{r.Old.Walked:0.0}\t{r.New.Walked:0.0}")), .. failed]);
        Assert.True(failed.IsEmpty, string.Join("\n", failed));
        foreach (var kind in Means(nameof(Nobody_is_held_at_a_door_or_a_corner_longer_than_before), part, parts, path is not null, rows.Select(r => (r.Kind, r.Old, r.New))))
        {
            double Mean(Func<Told, double> of, bool now) => of(now ? kind.New : kind.Old);
            string told = string.Join(", ", new (string, Func<Told, double>)[] { ("starts", t => t.Starts), ("messages", t => t.Messages), ("far", t => t.Far), ("held", t => t.Held), ("behind", t => t.Behind), ("stood far", t => t.StoodFar), ("walked", t => t.Walked) }
                .Select(p => FormattableString.Invariant($"{kind.Kind} {p.Item1} {Mean(p.Item2, false):0.000} to {Mean(p.Item2, true):0.000}")));
            Assert.True(Mean(t => t.Starts, true) <= Mean(t => t.Starts, false), told);
            Assert.True(Mean(t => t.Far, true) <= Mean(t => t.Far, false) + 0.01, told);
            Assert.True(Mean(t => t.Held, true) <= Mean(t => t.Held, false) + 0.1, told);
            Assert.True(Mean(t => t.StoodFar, true) <= Mean(t => t.StoodFar, false), told);
            Assert.True(Mean(t => t.Walked, true) >= Mean(t => t.Walked, false), told);
            // (A boss who strikes out of his walk acts one time in six more often in the same time, and hits her more: he is that much farther behind who runs on.)
            if (kind.Kind != "pack") Assert.True(Mean(t => t.Behind, true) <= Mean(t => t.Behind, false) + (kind.Kind == "boss" ? 4 : 1), told);
        }
    }

    // Those who struck far more often once they went on from leg to leg.
    public static readonly object[][] Fast = [.. new[] { "Mutewind/MutewindWomanDualSwordGrim", "PlagueSwarm/PlagueSwarm", "LeagueRitual/DemonFaction/DemonRatWILDWOOD",
        "VaalMonsters/Zealots/VaalZealotKnifestickChaosPatrol", "SkeletonProwler/SkeletonProwlerWet_", "PrimordialMonsters/PrimordialHound", "VaalMonsters/Zealots/VaalZealotDaggersChaosPatrol" }.Select(n => new object[] { n })];

    /// <summary>Each strike of a fast monster at her, round in the open and through the rooms, by this test's own measure: she is in the client's
    /// reach from the cell he strikes from, at the moment he strikes, and no wall is between them. LE2_CHASE_STRIKES names a file for the strikes.</summary>
    [Theory]
    [MemberData(nameof(Fast))]
    public void Each_strike_of_a_fast_monster_starts_in_reach_of_her_and_on_a_clear_line(string name)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var v = Varieties.Value["Metadata/Monsters/" + name];
        var lines = new List<string>();
        foreach (var (place, join) in new[] { ("circle", false), ("circle", true), ("rooms", false), ("rooms", true) })
        {
            var strikes = new List<Strike>();
            var m = Real(v, 300, 300);
            var told = place == "rooms" ? InRooms("ordinary", v, join, Rooms.Value, RunSpeed, strikes.Add)
                : Follow(World(join, [m], Table.Value, Clips.Value), Circle, 20, 1, 3, strikes.Add);
            var body = v.Body;
            foreach (var x in strikes)
            {
                if (x.Aim == x.At) continue;     // no strike: a basic action, by which one that waits in a stance gets up
                var move = m.Kit?.Moves.FirstOrDefault(k => k.SkillId == x.Skill && !k.Generic);
                double Off((double X, double Y) a) => Math.Sqrt(Math.Pow(a.X - x.Her.X, 2) + Math.Pow(a.Y - x.Her.Y, 2));
                int reach = Poe2ClientReach.Reach(Poe2ClientReach.MeleeMaximumDistance(m.Attack!.Reach, 0, body, Poe2ClientReach.Player), body, Poe2ClientReach.Player);
                double most = move is null || move.FromReach ? reach + (move?.MaxCells ?? 0) : move.MaxCells;
                bool clear = place == "circle" || Rooms.Value.Clear(x.At, x.Her);
                lines.Add(FormattableString.Invariant(
                    $"{name}\t{place}\t{(join ? "now" : "before")}\t{x.Now:0.00}\t{move?.Effect ?? "swing"}\t{Off(x.At):0.0}\t{most:0.0}\t{Off(x.Shown):0.0}\t{(clear ? "clear" : "wall")}\t{x.Aim == x.Her}\t{told.Actions}\t{told.Hits}"));
                Assert.True(Off(x.At) <= most + (move is null ? 0.01 : 0.75), lines[^1]);     // (a move measures from between the cells)
                Assert.True(clear, lines[^1]);
            }
        }
        if (Environment.GetEnvironmentVariable("LE2_CHASE_STRIKES") is { Length: > 0 } path) lock (Fast) File.AppendAllLines(path, lines);
    }

    /// <summary>Monster 4098 of the lab's evening at the corner of a wall (2026-12-27, 10:08:16.8): its search ended three cells from its aim.
    /// The aim lies on ground too narrow for its size, so the way ends beside it, and the bodies of two neighbours end it two cells sooner still. The
    /// client's monster stood one cell further on, so its aim was another cell, wide enough, and it reached that.</summary>
    [Fact]
    public void Neighbours_at_a_corner_end_a_monsters_way_sooner()
    {
        // Open to the left of the wall and below it: the wall begins at (99, 96).
        var area = new Poe2Pathfinder.Area(300, 300, (x, y) =>
            Math.Round(Math.Sqrt(Math.Pow(Math.Max(99 - x, 0), 2) + Math.Pow(Math.Max(96 - y, 0), 2))) is var d && d >= 5 ? 255 : (int)d);
        (int X, int Y) End((int X, int Y) from, (int X, int Y) aim, params Poe2Pathfinder.Body[] bodies) =>
            Poe2Pathfinder.Find(area, from, aim, 3, 5, bodies).Waypoints is { Count: > 0 } way ? way[^1] : from;

        Assert.Equal(2, area.Walk(97, 95));
        var ends = (End((94, 100), (97, 95)),
            End((94, 100), (97, 95), new(102, 91, 4), new(84, 97, 5)),      // its two neighbours, as the server had them: 4157 on its dash and 4160
            End((95, 99), (97, 93)));                                           // the client's own search in its record
        Assert.True(ends == ((96, 94), (95, 97), (97, 93)), $"{ends}");
    }

    /// <summary>A film of the lab walked once more (LE2_CHASE_REPLAY: areas and, for each move told, the client's own places then and 0.225 s later):
    /// how far from there the client's walk by its code ends, with and without the way out of a body or of narrow ground.</summary>
    [Fact]
    public void A_film_can_be_walked_once_more()
    {
        if (Environment.GetEnvironmentVariable("LE2_CHASE_REPLAY") is not { Length: > 0 } path) return;
        Poe2Pathfinder.Area? area = null;
        var lines = new List<string>();
        foreach (var line in File.ReadLines(path))
        {
            var f = line.Split('\t');
            if (f[0] == "GRID")
            {
                int w = int.Parse(f[2]), h = int.Parse(f[3]);
                var bits = new System.Collections.BitArray(Convert.FromBase64String(f[4]));
                area = new(w, h, (x, y) =>
                {
                    double near = 5;
                    for (int dy = -5; dy <= 5; dy++)
                        for (int dx = -5; dx <= 5; dx++)
                            if (x + dx < 0 || y + dy < 0 || x + dx >= w || y + dy >= h || !bits[(y + dy) * w + x + dx]) near = Math.Min(near, Math.Sqrt(dx * dx + dy * dy));
                    return near >= 5 ? 255 : (int)Math.Round(near);
                }, 12);
                continue;
            }
            double D(int k) => double.Parse(f[k], System.Globalization.CultureInfo.InvariantCulture);
            int walls = int.Parse(f[2]), size = int.Parse(f[3]);
            (int X, int Y) from = (int.Parse(f[4]), int.Parse(f[5])), aim = (int.Parse(f[6]), int.Parse(f[7]));
            List<Poe2Pathfinder.Body> all = [.. f[11].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(b => b.Split(',')).Select(b => new Poe2Pathfinder.Body(int.Parse(b[0]), int.Parse(b[1]), int.Parse(b[2])))];
            bool narrow = area!.Walk(from.X, from.Y) <= walls, inside = Poe2Bodies.Blocked(from, size, all);
            var off = new List<double>();
            foreach (bool wayOut in new[] { false, true })
            {
                var bodies = wayOut ? all : [.. all.Where(b => !Poe2Bodies.Blocks(from, size, b))];
                var found = Poe2Pathfinder.Find(area, from, aim, walls, size, bodies, fallback: (a, s, g, sz, bs, b, coarse) => Poe2Pathfinder.Older(a, s, g, sz, bs, b, coarse, 100));
                var walked = Poe2Bodies.WalkUntilBlocked(found.Waypoints, size, bodies, wayOut && (narrow || inside));
                double left = D(8) * 0.225;
                (double X, double Y) at = from;
                foreach (var p in walked.Skip(1))
                {
                    double leg = Math.Sqrt(Math.Pow(p.X - at.X, 2) + Math.Pow(p.Y - at.Y, 2)), part = leg <= left ? 1 : left / leg;
                    at = (at.X + (p.X - at.X) * part, at.Y + (p.Y - at.Y) * part);
                    left -= leg * part;
                    if (part < 1) break;
                }
                off.Add(Math.Sqrt(Math.Pow(at.X + 0.5 - D(9), 2) + Math.Pow(at.Y + 0.5 - D(10), 2)));
            }
            lines.Add(FormattableString.Invariant($"{f[0]}\t{f[1]}\t{(narrow ? "narrow" : inside ? "inside" : "free")}\t{(area.Walk(aim.X, aim.Y) <= walls ? "aim narrow" : Poe2Bodies.Blocked(aim, size, all) ? "aim in body" : "aim free")}\t{off[0]:0.0}\t{off[1]:0.0}\t{from}\t{aim}\t{size}"));
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("LE2_CHASE_REPLAYED")!, lines);
    }

    /// <summary>For a look at one chase through the rooms: LE2_CHASE_TRACE names the file, LE2_CHASE_WHO the monsters (kind:id, ; between them).</summary>
    [Fact]
    public void A_chase_through_the_rooms_can_be_written_down()
    {
        if (!SkillsWestWorldPoe2.Ready || Environment.GetEnvironmentVariable("LE2_CHASE_TRACE") is not { Length: > 0 } path) return;
        var lines = new List<string>();
        foreach (var one in (Environment.GetEnvironmentVariable("LE2_CHASE_WHO") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            foreach (bool join in new[] { false, true })
            {
                var (kind, id) = (one[..one.IndexOf(':')], one[(one.IndexOf(':') + 1)..]);
                lines.Add($"== {one} {(join ? "now" : "before")}");
                if (kind == "minion") MinionsFollow(join, int.Parse(id), 1, Rooms.Value, RunSpeed, lines.Add);
                else InRooms(kind, Varieties.Value["Metadata/Monsters/" + id], join, Rooms.Value, RunSpeed, line: lines.Add);
            }
        File.WriteAllLines(path, lines);
    }

    // ---- Those who walk with her ----

    const string Sceptre = "SummonSkeletalWarriorsPlayer", Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";

    static InstanceSessionPoe2 WithMinions(bool join, int speed, int size, Room? room)
    {
        var gem = new Poe2Gems.Gem("Metadata/Items/Gem/Warriors", 4370, Sceptre, 4370, 4370, 4370, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(4370, Sceptre, 4370, Sceptre, Sceptre, Minion: true), [new(1, 3503, [4231], new Poe2Gems.Combat(0, 0, [], MinionLevel: 2, Spirit: 60)
            {
                Stats = new Dictionary<string, int> { ["skill_desired_initial_amount"] = 2, ["first_X_minions_have_0_base_spirit_reservation"] = 2 },
            })]);
        var table = new Poe2Gems([gem], []);
        int[] gems = [Poe2Gems.Encode(gem.Row, 1, 0)];
        var (x, y) = room?.Way[0] ?? Circle(0);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: y, Life: 5000, Mana: 200, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            walkable: room is null ? null : room.Open, gems: gems, gemTable: table, random: new Random(1))
            { MinionOf = (_, level) => Made(Warrior, speed, 6, 0, 0, size) with { Level = level }, BuffMessage = (_, _, _) => null, ChaseLegsJoin = join, WideWay = join };
        if (room is not null) s.WalkArea = Poe2Pathfinder.Area.FromGrid(room.Cells, room.Width, room.Height);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        for (double t = 0; t < 2; t += Tick) s.Tick(t);
        return s;
    }

    static Told MinionsFollow(bool join, int speed, int size, Room? room, double herSpeed, Action<string>? line = null)
    {
        var s = WithMinions(join, speed, size, room);
        Assert.Equal(2, s.MinionIds.Count);
        Func<(int X, int Y), (int X, int Y), IReadOnlyList<(int X, int Y)>>? way = room is null ? null
            : (from, aim) => Poe2Pathfinder.Find(s.WalkArea!, from, aim, size, size, monster: true).Waypoints;
        return Follow(s, t => room?.At(t, herSpeed, 2) ?? (herSpeed == 50 ? Circle(t - 2) : Circle((t - 2) * herSpeed / 50)), 24, [.. s.MinionIds.Select(id => (id, s.FollowerWalkOf(id), 0))], 5, begin: 2, way: way, line: line);
    }

    /// <summary>The player's minions behind her, at the speeds the data has for them (37, 42, 45, 50 and 90). LE2_CHASE_MINIONS names a file.</summary>
    [Fact]
    public void Minions_go_on_from_leg_to_leg_behind_a_running_player()
    {
        var lines = new List<string> { "place\therSpeed\tspeed\tstops\tnow\tstarts\tnow\tmessages\tnow\tfar\tnow\tbehind\tnow\theld\tnow" };
        var pairs = new List<(Told Old, Told New)>();
        foreach (var (place, room, her) in new (string, Room?, double)[] { ("circle", null, 50), ("circle", null, RunSpeed), ("rooms", Rooms.Value, RunSpeed), ("rooms", Rooms.Value, 50) })
            foreach (int speed in new[] { 37, 42, 45, 50, 90 })
            {
                var (a, b) = (MinionsFollow(false, speed, 1, room, her), MinionsFollow(true, speed, 1, room, her));
                pairs.Add((a, b));
                lines.Add(FormattableString.Invariant($"{place}\t{her}\t{speed}\t{a.Stops:0.00}\t{b.Stops:0.00}\t{a.Starts:0.00}\t{b.Starts:0.00}\t{a.Messages:0.00}\t{b.Messages:0.00}\t{a.Far:0.000}\t{b.Far:0.000}\t{a.Behind:0.0}\t{b.Behind:0.0}\t{a.Held:0.0}\t{b.Held:0.0}"));
            }
        if (Environment.GetEnvironmentVariable("LE2_CHASE_MINIONS") is { Length: > 0 } path) File.WriteAllLines(path, lines);
        string told = string.Join('\n', lines);
        Assert.True(pairs.Average(p => p.New.Starts) <= pairs.Average(p => p.Old.Starts), told);
        Assert.True(pairs.Average(p => p.New.Far) <= pairs.Average(p => p.Old.Far) + 0.01, told);
        Assert.True(pairs.Average(p => p.New.Behind) <= pairs.Average(p => p.Old.Behind) + 1, told);
    }
}
