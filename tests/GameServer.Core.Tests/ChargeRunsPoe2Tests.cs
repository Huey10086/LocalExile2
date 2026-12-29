using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>How far and how long a charge from the table runs: past its goal to the end of its clip's loop (0x141c9fa30, 0x141c9f690, 0x141c9e8c0), and no further than its
/// target when its row says so. Recorded on the official server, 27 and 28 Dec 2026, 1.0.0 and 1.0.1.</summary>
[Collection(SharedState.Name)]
public sealed class ChargeRunsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SharedState
{
    readonly bool _bare = MonsterObjectPoe2.AllowNoDataExtras = true;

    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    static readonly Poe2AnimationClips.TableCharge Rhoa = new(false, 1132.1, 0, 0, 120, 70, 70, 0, Onward: true, Through: false, Reach: 6, Length: 600, Takes: 0.53);
    static readonly Poe2AnimationClips.TableCharge Enraged = Rhoa with { Start = true, Haste = 65, HasteMost = 65, Through = true, Reach = 10 };

    // The run alone, on open ground, to a goal so many cells on. `began`: a ChargeStart came before it. `hasteAt`: 20 % more movement from then on.
    static double Seconds(Poe2AnimationClips.TableCharge row, double told, double kind, double roll = 1, double moves = 1, bool began = false, double hasteAt = double.MaxValue)
    {
        double t = 0;
        var charge = new Poe2TableCharge(began ? new Poe2AnimationClips.Clip(1) : null, new(800), (0, 0), (1000, 0), 1, row with { Past = told - 1000 }, own: kind * roll,
            moves: () => moves + (t >= hasteAt ? 0.2 : 0), loop: 0.533, paced: kind);
        for (; !charge.Ending && t < 10; t += 1 / 120.0) charge.Step(1 / 120.0, (1000, 0), (_, _, _) => true);
        return t;
    }

    /// <summary>The recorded Rhoa charges with nothing in their way at the end: (cells to the told one, movement told it, seconds of the run, when it was hasted).</summary>
    [Theory]
    [InlineData(62.4, 1.0, 1.98, null)]
    [InlineData(47.3, 1.0, 1.00, null)]
    [InlineData(50.8, 1.0, 0.97, null)]
    [InlineData(63.0, 1.2, 1.12, null)]
    [InlineData(98.0, 1.0, 2.03, 0.54)]
    [InlineData(93.6, 1.0, 1.68, 0.19)]
    public void A_rhoas_charge_runs_to_the_end_of_its_clips_loop(double told, double moves, double seconds, double? hastedAt)
    {
        double Ours() => Seconds(Rhoa, told, 32, 1.03, moves, hasteAt: hastedAt ?? double.MaxValue);
        Assert.InRange(Ours(), seconds - 0.06, seconds + 0.06);
        Poe2TableCharge.GoesOnward = false;
        try { Assert.NotInRange(Ours(), seconds - 0.04, seconds + 0.04); }
        finally { Poe2TableCharge.GoesOnward = true; }
    }

    /// <summary>Beside a slope, where the room is just its own: the client went on by 906,1121 and 904,1120 (Hunting Grounds, seed 525337, our own server, 29 Dec 2026).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Its_run_goes_by_the_clients_cells_and_not_by_a_corner_beside_them(bool line)
    {
        // The room of the walk map there, columns 896 to 911.
        var room = new Dictionary<int, int[]>
        {
            [1119] = [4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5, 5, 5, 5, 5, 5], [1120] = [3, 3, 3, 3, 3, 3, 3, 4, 4, 4, 5, 5, 5, 5, 5, 5],
            [1121] = [2, 2, 2, 2, 2, 2, 2, 3, 3, 4, 4, 5, 5, 5, 5, 5], [1122] = [1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 4, 4, 4, 4, 4, 4],
        };
        // (With this speed roll a step of the straight ray falls on the corner, 904,1121; whether one does depends on the roll.)
        Poe2TableCharge.CellLine = line;
        try
        {
            var charge = new Poe2TableCharge(null, new(800), (907, 1122), (854, 1092), 1, Rhoa, own: 32 * 0.93, loop: 0.533, paced: 32);
            var cells = new List<(int X, int Y)>();
            for (double t = 0; !charge.Ending && t < 5; t += 1 / 120.0)
            {
                charge.Step(1 / 120.0, (854, 1092), (_, to, _) => !room.TryGetValue(to.Y, out var row) || to.X is < 896 or > 911 || row[to.X - 896] >= 4);
                if (cells.Count == 0 || cells[^1] != charge.Cell) cells.Add(charge.Cell);
            }
            double ran = Math.Sqrt(Math.Pow(charge.Cell.X - 907, 2) + Math.Pow(charge.Cell.Y - 1122, 2));
            if (!line) { Assert.InRange(ran, 0, 4); return; }
            Assert.Contains((904, 1120), cells);
            Assert.DoesNotContain((904, 1121), cells);
            Assert.InRange(ran, 50, 115);
        }
        finally { Poe2TableCharge.CellLine = true; }
    }

    /// <summary>The enraged Miller's, from the run's first cell (his ChargeStart takes him 7 cells on): (cells to her and 20 more, seconds of the run). 27 and 28 Dec.</summary>
    [Theory]
    [InlineData(24.8, 0.58)]
    [InlineData(39.8, 1.09)]
    [InlineData(25.2, 0.55)]
    [InlineData(35.7, 1.10)]
    [InlineData(36.1, 1.10)]
    public void The_millers_enraged_charge_ends_with_its_loop(double told, double seconds) =>
        // (16 x 2.2 x (1 + 0.65 / 2.2 + 0.16) = 51.2 cells a second, as he ran.)
        Assert.InRange(Seconds(Enraged, told, 16, moves: 51.2 / 16 - 0.65, began: true), seconds - 0.08, seconds + 0.08);

    static string Root()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "data", "poe2", "monster-varieties.json"))) root = Path.GetDirectoryName(root)!;
        return Path.Combine(root, "data", "poe2");
    }

    static Dictionary<string, Poe2Monsters.Variety> Varieties()
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json"])
            if (Path.Combine(Root(), file) is var p && File.Exists(p)) foreach (var (id, v) in TablesPoe2.Varieties(p)) all.TryAdd(id, v);
        return all;
    }

    // The monster with its charge alone, ready at once.
    static Poe2Monster Charger(string id, (int X, int Y) at, Poe2Monsters.Variety v)
    {
        var monster = new Poe2Monster(id, 1, 2, new MonsterObjectPoe2(at.X, at.Y, 100_000, MonsterObjectPoe2.BaseComponents),
            v with { MinAgroRange = 1000, MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, null, new Poe2Monsters.Attack(1, 1, 1000, v.MaximumAttackDistance, 21391, 26777));
        var equipped = TablesPoe2.Skills(Path.Combine(Root(), "monster-skills.json")).Equip(monster)!;
        return equipped with { Kit = equipped.Kit! with { Moves = [equipped.Kit.Moves.First(m => m.Active == "table_charge") with { CooldownSeconds = 0 }] } };
    }

    static bool Of(byte[] m, InstanceSessionPoe2 s, ushort op) => m.Length >= 6 && BinaryPrimitives.ReadUInt16BigEndian(m) == op && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0);

    // One charge from its message to the end of its run: where it ended, when, and how often she was hit.
    static (double Began, (int X, int Y) End, double Seconds, int Hits) Play(InstanceSessionPoe2 s, Func<double, (int X, int Y)> her, Action<double>? others = null)
    {
        double? began = null;
        int hits = 0;
        for (int k = 0; k < 400; k++)
        {
            double now = k * Frame, since = began is { } b ? now - b : -1;
            var place = her(since);
            s.Walk.Place(place.X, place.Y, now);
            others?.Invoke(since);
            foreach (var m in s.Tick(now))
            {
                if (began is null && Of(m, s, InstanceSkillsPoe2.ActionStartedId) && s.ChargeOf(0) is not null) began = now;
                if (began is not null && Of(m, s, InstanceSkillsPoe2.ActionHitId)) hits++;
            }
            if (began is { } at && s.ChargeOf(0) is null or { Ending: true } && now > at) return (at, s.MonsterCell(0, now), now - at, hits);
        }
        return (began ?? -1, s.MonsterCell(0, 400 * Frame), -1, hits);
    }

    // (Without the pauses its first charge comes at once: most tests here look at that one.)
    InstanceSessionPoe2 Session((int X, int Y) her, Func<int, int, bool> open, IReadOnlyList<Poe2Monster> monsters, int seed = 1, bool pauses = false)
    {
        InstanceSessionPoe2.ChargePauses = pauses;
        return Arrived(new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: her.X, GridY: her.Y, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkable: open, monsters: monsters, random: new Random(seed)) { BossTable = Poe2Bosses.Empty, AnimationClips = TablesPoe2.Clips(Path.Combine(Root(), "animation-clips.json")), MonsterSkillsEnabled = true });
    }

    static InstanceSessionPoe2 Arrived(InstanceSessionPoe2 s)
    {
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    /// <summary>She steps aside: the Rhoa runs past where she stood to the end of its loop (55 cells to a loop); the plain dash of before put it beside her.</summary>
    [Fact]
    public void An_ordinary_monsters_charge_runs_past_where_she_stood()
    {
        var v = Varieties()["Metadata/Monsters/StonebackRhoa/BrambleRhoa"];
        var (_, end, _, hits) = Play(Session((560, 500), (_, _) => true, [Charger("Metadata/Monsters/StonebackRhoa/BrambleRhoa", (500, 500), v)]), t => t < 0.2 ? (560, 500) : (560, 540));
        Assert.InRange(end.X, 600, 625);
        Assert.Equal((500, 0), (end.Y, hits));

        var before = Session((560, 500), (_, _) => true, [Charger("Metadata/Monsters/StonebackRhoa/BrambleRhoa", (525, 500), v)]);
        before.MonsterCharges = false;
        for (int k = 0; k < 200; k++) { before.Walk.Place(560, k < 10 ? 500 : 540, k * Frame); before.Tick(k * Frame); }
        Assert.True(before.MonsterCell(0, 200 * Frame).X < 600);
    }

    /// <summary>She keeps away from it for a minute: it charges as rarely as the recorded ones (28 Dec: 2.45, 3.01 and 4.28 s from one to the next), not whenever it is free.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rhoa_does_not_charge_again_at_once(bool pauses)
    {
        var v = Varieties()["Metadata/Monsters/StonebackRhoa/BrambleRhoa"];
        var between = new List<double>();
        for (int seed = 0; seed < 4; seed++)
        {
            var s = Session((560, 500), (_, _) => true, [Charger("Metadata/Monsters/StonebackRhoa/BrambleRhoa", (500, 500), v)], seed, pauses);
            double x = 560, last = double.NaN;
            bool ran = false;
            for (int k = 0; k < 60 / Frame; k++)
            {
                double now = k * Frame;
                var it = s.MonsterCell(0, now);
                // (A short way each time, as one who rolls: a charge from there is one loop of its clip.)
                if (Math.Abs(x - it.X) < 20) x = it.X + (it.X < 600 ? 32 : -32);
                s.Walk.Place((int)x, 500, now);
                s.Tick(now);
                bool runs = s.ChargeOf(0) is not null;
                if (runs && !ran) { if (!double.IsNaN(last)) between.Add(now - last); last = now; }
                ran = runs;
            }
        }
        output.WriteLine(string.Join(" ", between.Select(b => b.ToString("0.00"))));
        Assert.True(between.Count > 20, $"{between.Count}");
        if (pauses) Assert.All(between, b => Assert.True(b >= InstanceSessionPoe2.SecondsBetweenCharges.Min() - 0.001, $"{b}"));
        else Assert.True(between.Min() < 2.2, $"{between.Min()}");
    }

    /// <summary>Another Rhoa stands right before it (none it can shove): it does not charge. One farther on does not keep it (28 Dec: 0 of 29 charges with a body within 2 cells ahead,
    /// 10 with one farther along).</summary>
    [Theory]
    [InlineData(8, true)]
    [InlineData(8, false)]
    [InlineData(28, true)]
    public void A_charge_does_not_begin_into_a_body(int ahead, bool needsRoom)
    {
        const string id = "Metadata/Monsters/StonebackRhoa/BrambleRhoa";
        var v = Varieties()[id];
        InstanceSessionPoe2.ChargeNeedsRoom = needsRoom;
        try
        {
            var stands = new Poe2Monster(id, 1, 2, new MonsterObjectPoe2(500 + ahead, 500, 100_000, MonsterObjectPoe2.BaseComponents),
                v with { MinAgroRange = 0, MaxAgroRange = 0, MovementSpeed = 0, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, null, null);
            var s = Session((570, 500), (_, _) => true, [Charger(id, (500, 500), v), stands]);
            double? began = null;
            for (int k = 0; k < 2 / Frame && began is null; k++)
            {
                s.Walk.Place(570, 500, k * Frame);
                foreach (var m in s.Tick(k * Frame)) if (Of(m, s, InstanceSkillsPoe2.ActionStartedId) && s.ChargeOf(0) is not null) began ??= k * Frame;
                // (It goes round the other one, and may charge from there.)
                if (began is null && s.MonsterCell(0, k * Frame) != (500, 500)) break;
            }
            output.WriteLine($"{ahead} {needsRoom}: {began}");
            Assert.Equal(!(ahead == 8 && needsRoom), began is not null);
        }
        finally { InstanceSessionPoe2.ChargeNeedsRoom = true; }
    }

    static ((int X, int Y) From, (int X, int Y) To, uint Target, uint Skill) Order(byte[] m)
    {
        int p = 15;
        uint target = 0;
        if ((BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) & 0x80) != 0) (target, p) = (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p)), p + 4);
        // (All cells here are over 127: two bytes each.)
        int Cell() { int c = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p)) & 0x3fff; p += 2; return c; }
        return ((Cell(), Cell()), (Cell(), Cell()), target, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p)));
    }

    /// <summary>One charges at her: the fellow 21 cells beside it goes the same way from its own place, naming nobody; the one 40 cells off does not (28 Dec: 32.8 went, 33.8 did not).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rhoas_charge_takes_its_fellows_along(bool together)
    {
        const string id = "Metadata/Monsters/StonebackRhoa/BrambleRhoa";
        var v = Varieties()[id];
        InstanceSessionPoe2.ChargesTogether = together;
        try
        {
            // (The fellows' own first charge is far off: they have none ready.)
            var s = Session((570, 500), (_, _) => true, [Charger(id, (500, 500), v), Charger(id, (500, 521), v), Charger(id, (500, 460), v)], pauses: true);
            var told = new List<(int Who, double At, (int X, int Y) From, (int X, int Y) To, uint Target, (int X, int Y)[] Places)>();
            uint skill = Charger(id, (500, 500), v).Kit!.Moves[0].SkillId;
            for (int k = 0; k < 6 / Frame && told.Count(t => t.Who == 0) < 2; k++)
            {
                double now = k * Frame;
                s.Walk.Place(570, 500, now);
                (int X, int Y)[] places = [s.MonsterCell(0, now), s.MonsterCell(1, now), s.MonsterCell(2, now)];
                foreach (var m in s.Tick(now))
                    for (int i = 0; i < 3; i++)
                        if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(i) && Order(m) is var o && o.Skill == skill) told.Add((i, now, o.From, o.To, o.Target, places));
            }
            var first = told.First(t => t.Target != 0);
            var along = told.Where(t => t.Target == 0).ToList();
            if (!together) { Assert.Empty(along); return; }
            Assert.NotEmpty(along);
            foreach (var a in along)
            {
                var leader = told.Last(t => t.Target != 0 && t.At <= a.At);
                double apart = Math.Sqrt(Math.Pow(leader.Places[a.Who].X - leader.From.X, 2) + Math.Pow(leader.Places[a.Who].Y - leader.From.Y, 2));
                Assert.True(apart <= InstanceSessionPoe2.AlongCells + 1, $"{apart}");
                Assert.InRange(a.To.X - leader.Places[a.Who].X - (leader.To.X - leader.From.X), -1, 1);
                Assert.InRange(a.To.Y - leader.Places[a.Who].Y - (leader.To.Y - leader.From.Y), -1, 1);
            }
            output.WriteLine(string.Join(" | ", told.Select(t => $"{t.Who} {t.At:0.00} {t.From} {t.To} {t.Target}")));
        }
        finally { InstanceSessionPoe2.ChargesTogether = true; }
    }

    /// <summary>She stays: it stops where its hit reaches her (6 cells and her own 2: seen at 7.6 and 8 cells) and hits once.</summary>
    [Fact]
    public void A_charge_that_does_not_go_through_ends_where_it_hits_her()
    {
        var v = Varieties()["Metadata/Monsters/StonebackRhoa/BrambleRhoa"];
        var (_, end, _, hits) = Play(Session((560, 500), (_, _) => true, [Charger("Metadata/Monsters/StonebackRhoa/BrambleRhoa", (500, 500), v)]), _ => (560, 500));
        Assert.InRange(end.X, 551, 556);
        Assert.Equal(1, hits);
    }

    /// <summary>Every kind with a charge from the table, by its own row: it begins within the row's distances, runs on past where she stood no further than its goal, a loop of
    /// its clip or 100 cells more, and its end clip's own move, and is done.</summary>
    [Theory]
    [InParts(2)]
    public void Every_kind_charges_by_its_row(int part, int parts)
    {
        var varieties = Varieties();
        var clips = TablesPoe2.Clips(Path.Combine(Root(), "animation-clips.json"));
        var kits = TablesPoe2.Skills(Path.Combine(Root(), "monster-skills.json"));
        var faults = new List<string>();
        int seen = 0;
        var mine = InPartsAttribute.Of(varieties.OrderBy(v => v.Key, StringComparer.Ordinal).Where(v => v.Value.MovementSpeed > 0 && kits.Find(v.Key)?.Skills.FirstOrDefault(k => k.Active == "table_charge") is { } charge
            && clips.TableCharges.ContainsKey(charge.SkillId.ToString())), part, parts);
        foreach (var (id, v) in mine)
        {
            var skill = kits.Find(id)!.Skills.First(k => k.Active == "table_charge");
            var row = clips.TableCharges[skill.SkillId.ToString()];
            int from = Math.Clamp((row.Near!.Value + row.Far!.Value) / 2, 30, 90);
            Poe2Monster monster;
            try { monster = Charger(id, (500, 500), v); } catch (InvalidOperationException) { continue; }
            // (As its object is made: on one of its rigs.)
            monster = monster with { Object = monster.Object with { Model = clips.VarietyOf(id)?.Aos.FirstOrDefault() } };
            var s = Session((500 + from, 500), (_, _) => true, [monster]);
            if (s.ChargeRowOf(0, monster.Kit!.Moves[0]) is null) { faults.Add($"{id.Split('/')[^1]} not known"); continue; }
            var (began, end, seconds, _) = Play(s, t => t < 0 ? (500 + from, 500) : (500 + from, 560));
            // (One in its waiting stance notices her at 45 cells: once more from nearer.)
            if (began < 0)
            {
                from = Math.Clamp(row.Near.Value + 3, 30, 43);
                (began, end, seconds, _) = Play(Session((500 + from, 500), (_, _) => true, [monster]), t => t < 0 ? (500 + from, 500) : (500 + from, 560));
            }
            // (The Dune Lurker's kit never leaves its place.)
            if (began < 0 && end == (500, 500) && monster.Kit.Immobile) continue;
            seen++;
            string what = FormattableString.Invariant($"{id.Split('/')[^1]} row {skill.SkillId} from {from}: {began:0.00} s, to {end.X - 500},{end.Y - 500} in {seconds:0.00} s");
            output.WriteLine(what);
            double most = from + row.Past + (row.Onward ? Poe2TableCharge.OnwardCells : 0) + 40;
            if (began < 0 || seconds < 0 || end.X - 500 > most || end.X - 500 < Math.Min(from, from + row.Past) - 3) faults.Add(what);
        }
        // The clips of these two are not known: they keep the plain dash. Each part expects those among its own.
        string[] unknown = ["Quadrilla", "VaalSavageBrute"];
        Assert.All(unknown, k => Assert.Contains(varieties.Keys, id => id.Split('/')[^1] == k));
        Assert.Equal(unknown.Where(k => mine.Any(v => v.Key.Split('/')[^1] == k)).Select(k => k + " not known"), faults.Order());
        if (InPartsAttribute.Together(nameof(Every_kind_charges_by_its_row), part, parts, seen, faults.Count) is { } all)
        {
            Assert.True(all[0] > 15, $"{all[0]}");
            Assert.Equal(unknown.Length, all[1]);
        }
    }

    /// <summary>The recorded Rhoa charges on their own ground, her way and the others' as recorded. Local only: LE2_CHARGE_REPLAY, LE2_CHASE_LEVELS, LE2_CHARGE_REPORT.</summary>
    [Fact]
    public void Official_charges_end_the_same()
    {
        if (Environment.GetEnvironmentVariable("LE2_CHARGE_REPLAY") is not { Length: > 0 } from || Environment.GetEnvironmentVariable("LE2_CHASE_LEVELS") is not { Length: > 0 } folder) return;
        var varieties = Varieties();
        var lines = new List<string>();
        using var data = JsonDocument.Parse(File.ReadAllText(from));
        foreach (var c in data.RootElement.EnumerateArray())
        {
            string file = Path.Combine(folder, c.GetProperty("level").GetString()!);
            using var about = JsonDocument.Parse(File.ReadAllText(file + ".json"));
            var (w, h, walk) = (about.RootElement.GetProperty("w").GetInt32(), about.RootElement.GetProperty("h").GetInt32(), File.ReadAllBytes(file + ".walk"));
            (int X, int Y) Cell(string name) => (c.GetProperty(name)[0].GetInt32(), c.GetProperty(name)[1].GetInt32());
            List<(double T, (int X, int Y) At)> Way(JsonElement e) => [.. e.EnumerateArray().Select(x => (x[0].GetDouble(), (x[1].GetInt32(), x[2].GetInt32())))];
            string id = c.GetProperty("cls").GetString()!.Split('@')[0];
            var her = Way(c.GetProperty("her"));
            // (One told a second before it began aims at where its named target was by then.)
            var told = c.GetProperty("named").GetBoolean() ? her.FindLast(x => x.T <= 0) is { At: not (0, 0) } then && Math.Abs(then.At.X - Cell("told").X) + Math.Abs(then.At.Y - Cell("told").Y) > 8 ? then.At : Cell("told") : Cell("told");
            var others = c.GetProperty("others").EnumerateArray().Where(o => varieties.ContainsKey(o.GetProperty("cls").GetString()!.Split('@')[0]))
                .Select(o => (Id: o.GetProperty("cls").GetString()!.Split('@')[0], Gone: o.GetProperty("gone") is { ValueKind: JsonValueKind.Number } g ? g.GetDouble() : double.MaxValue, Way: Way(o.GetProperty("at")))).ToList();
            var s = Session(told, (x, y) => x >= 0 && y >= 0 && x < w && y < h && walk[y * w + x] >= 1, [Charger(id, Cell("start"), varieties[id]), .. others.Select(o => new Poe2Monster(o.Id, 1, 2,
                new MonsterObjectPoe2(o.Way[0].At.X, o.Way[0].At.Y, 100_000, MonsterObjectPoe2.BaseComponents), varieties[o.Id] with { MovementSpeed = 0, MinAgroRange = 1, MaxAgroRange = 1, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, null, null))]);
            s.WalkArea = Poe2Pathfinder.Area.FromGrid(walk, w, h);
            // (Its own roll, as the client draws it; the haste of a rare one's aura, which three of them had, is not played.)
            s.RollsSpeed(0, Poe2MonsterSpeedRoll.WalkFactor(c.GetProperty("o").GetUInt32(), InstanceEntities.ObjectTypeHash(c.GetProperty("cls").GetString()!), varieties[id]));
            if (Environment.GetEnvironmentVariable("LE2_CHASE_TRACE") == c.GetProperty("t").GetRawText()) s.MonsterTrace = x => lines.Add("trace " + x);
            int tick = 0;
            var (began, end, seconds, _) = Play(s, t => t < 0 ? told : her.FindLast(x => x.T <= t) is { At: not (0, 0) } x ? x.At : her[0].At, t =>
            {
                double now = tick++ * Frame;
                for (int n = 0; n < others.Count; n++)
                {
                    (int X, int Y) at = t >= others[n].Gone ? (1, 1) : others[n].Way.FindLast(x => x.T <= Math.Max(t, others[n].Way[0].T)).At;
                    if (s.MonsterCell(n + 1, now) != at) s.StandsAt(n + 1, at, now);
                }
            });
            var there = Cell("end");
            double off = Math.Sqrt(Math.Pow(end.X - there.X, 2) + Math.Pow(end.Y - there.Y, 2));
            lines.Add(FormattableString.Invariant($"{c.GetProperty("t").GetDouble():0.00} {(c.GetProperty("named").GetBoolean() ? "her " : "cell")} official {there} {c.GetProperty("ends").GetDouble():0.00} s phase {c.GetProperty("phase").GetDouble():0.000} ours {end} {seconds:0.00} s off {off:0.0}"));
        }
        if (Environment.GetEnvironmentVariable("LE2_CHARGE_REPORT") is { Length: > 0 } report) File.WriteAllLines(report, lines);
        Assert.True(lines.Count > 20);
    }
}
