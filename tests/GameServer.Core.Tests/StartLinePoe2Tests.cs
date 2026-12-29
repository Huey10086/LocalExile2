using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>No action through a wall that the client would not start there (PORTING-POE2.md, "An action starts on a clear line"): every move of every
/// monster's kit and the bosses' moves aimed ahead of them, on open ground and behind a wall that ends 30 cells to either side.</summary>
[Collection(SharedState.Name)]
public class StartLinePoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const int W = 240, WallX = 110, Thick = 3, PlayerX = 100, Row = 120, HalfWall = 30;

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "monster-skills.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    enum Ground { Open, Wall, Shut }

    static bool Closed(Ground ground, int x, int y) => x < 3 || y < 3 || x >= W - 3 || y >= W - 3
        || ground != Ground.Open && x is >= WallX and < WallX + Thick && (ground == Ground.Shut || Math.Abs(y - Row) <= HalfWall);

    static readonly Dictionary<Ground, byte[]> Grids = Enum.GetValues<Ground>().ToDictionary(g => g, g =>
    {
        var cells = new byte[W * W];
        for (int y = 0; y < W; y++) for (int x = 0; x < W; x++) cells[y * W + x] = (byte)(Closed(g, x, y) ? 0 : 5);
        return cells;
    });

    static readonly Dictionary<Ground, Poe2Pathfinder.Area> Areas = Grids.ToDictionary(g => g.Key, g => Poe2Pathfinder.Area.FromGrid(g.Value, W, W));

    static InstanceSessionPoe2 Session(Poe2Monster monster, Ground ground, bool asks, Poe2AnimationClips clips, Poe2Bosses? bosses = null, int player = PlayerX) =>
        new(new PlayerObjectPoe2(GridX: player, GridY: Row, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(1), walkable: (x, y) => !Closed(ground, x, y))
        {
            AnimationClips = clips, MonsterSkillsEnabled = true, MonsterStartLine = asks, BossTable = bosses ?? Poe2Bosses.Empty,
            WalkArea = Areas[ground], ShotGrid = (Grids[ground], W, W),
        };

    readonly record struct Begun(double At, uint Skill, bool Named, (int X, int Y) From, (int X, int Y) Aim)
    {
        /// <summary>Whether a wall lies between, and the aimed cell is not in it.</summary>
        public bool Through(Ground ground)
        {
            if (Closed(ground, Aim.X, Aim.Y)) return false;
            int far = Math.Max(Math.Abs(Aim.X - From.X), Math.Abs(Aim.Y - From.Y)), shut = 0;
            for (int k = 1; k < far; k++)
                if (Closed(ground, From.X + (int)Math.Round((Aim.X - From.X) * k / (double)far), From.Y + (int)Math.Round((Aim.Y - From.Y) * k / (double)far))) shut++;
            return shut > 1;        // (one cell at a corner is the rounding)
        }
    }

    static List<Begun> Run(InstanceSessionPoe2 s, double seconds, Func<Begun, bool>? until = null)
    {
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var begun = new List<Begun>();
        Begun? walks = null;        // a swing's order it still walks for
        for (int step = 0; step < seconds * 20; step++)
            foreach (var m in s.Tick(step * 0.05))
            {
                if (m[0] == InstanceSkillsPoe2.ActionBeginsId >> 8 && m[1] == (InstanceSkillsPoe2.ActionBeginsId & 0xff) && walks is { } order)
                {
                    walks = null;
                    begun.Add(order with { At = step * 0.05, From = s.MonsterCell(0, step * 0.05) });
                    if (until?.Invoke(begun[^1]) == true) return begun;
                }
                if (m.Length < 20 || m[0] != InstanceSkillsPoe2.ActionStartedId >> 8 || m[1] != (InstanceSkillsPoe2.ActionStartedId & 0xff)) continue;
                bool named = (m[14] & 0x80) != 0;
                int q = named ? 19 : 15;
                var c = new int[4];
                for (int k = 0; k < 4; k++) Assert.True(InstanceMovementPoe2.TryReadCompactInt(m, ref q, out c[k]));
                var told = new Begun(step * 0.05, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q)), named, (c[0], c[1]), (c[2], c[3]));
                if (told.Skill == InstanceSessionPoe2.MoveSkillId) continue;
                if (BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) == InstanceSessionPoe2.AttackOrderFlags) { walks = told; continue; }
                begun.Add(told);
                if (until?.Invoke(begun[^1]) == true) return begun;
            }
        return begun;
    }

    /// <summary>The server's list is the client's table (its action classes that ask never are the stance changes and DeathFromAbove).</summary>
    [Fact]
    public void Which_skills_need_no_line_is_the_clients_table()
    {
        if (Root() is not { } data || NoLine(data) is not { } free) return;
        using var skills = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "client-tables", "ActiveSkills.json")));
        foreach (string id in skills.RootElement.EnumerateArray().Select(a => a.GetProperty("Id").GetString()!))
            if (!id.StartsWith("change_to_stance", StringComparison.Ordinal)) Assert.True(Poe2StartLine.Asks(id, null) != free.Contains(id), id);
        Assert.False(Poe2StartLine.Asks("melee", [Poe2StartLine.NoLineFlag]));
        Assert.True(Poe2StartLine.Asks("leap_slam", [Poe2StartLine.NoLineFlag]));
    }

    /// <summary>The client reads the flag from the skill's record only: a skill that has it in the data must send it (the Crowbell's blow at his shut gate).</summary>
    [Fact]
    public void A_skill_that_needs_no_line_says_so_in_its_record()
    {
        uint key = Poe2SkillStatKeys.ByName[Poe2StartLine.NoLineFlag];
        Assert.Equal([(key, 1)], Poe2SkillRecordStats.For("empty_action_spell", null, ["skill_cannot_be_stunned", Poe2StartLine.NoLineFlag]));
        Assert.Empty(Poe2SkillRecordStats.For("empty_action_spell", null, ["skill_cannot_be_stunned"]));
        bool before = Poe2SkillRecordStats.NoLineStat;
        Poe2SkillRecordStats.NoLineStat = false;
        try { Assert.Empty(Poe2SkillRecordStats.For("empty_action_spell", null, [Poe2StartLine.NoLineFlag])); }
        finally { Poe2SkillRecordStats.NoLineStat = before; }
    }

    // ActiveSkills whose target types hold 8, but not those of the three classes that ask always (LeapSlam, WolfLeapAttack, MoltenCrash).
    static HashSet<string>? NoLine(string data)
    {
        string Table(string name) => Path.Combine(data, "client-tables", name + ".json");
        if (!File.Exists(Table("ActiveSkills")) || !File.Exists(Table("ActionTypes"))) return null;
        using var types = JsonDocument.Parse(File.ReadAllText(Table("ActionTypes")));
        using var skills = JsonDocument.Parse(File.ReadAllText(Table("ActiveSkills")));
        var names = types.RootElement.EnumerateArray().Select(t => t.GetProperty("Id").GetString()).ToList();
        return [.. skills.RootElement.EnumerateArray().Where(a => a.GetProperty("ActiveSkillTargetTypes").EnumerateArray().Any(t => t.GetInt32() == 8)
            && a.GetProperty("ActionType") is { ValueKind: JsonValueKind.Number } type && names[type.GetInt32()] is not ("LeapSlam" or "WolfLeapAttack" or "MoltenCrash"))
            .Select(a => a.GetProperty("Id").GetString()!)];
    }

    // Every monster with a kit, 24 cells from the player, that can walk. Free: the skills the client asks no line for.
    static IEnumerable<(string Id, Poe2Monster Monster, MonsterKit Kit, HashSet<uint> Free)> Kits(string data)
    {
        string In(string file) => Path.Combine(data, file);
        var (skills, bosses) = (TablesPoe2.Skills(In("monster-skills.json")), TablesPoe2.Bosses(In("bosses.json")));
        var noLine = NoLine(data) ?? [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, known) in File.Exists(In(file)) ? TablesPoe2.Varieties(In(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                if (!seen.Add(id) || bosses.Find(id) is not null || known.MovementSpeed <= 0 || skills.Find(id) is not { } entry) continue;
                var v = known with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                var bare = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(PlayerX + 24, Row, 100_000, MonsterObjectPoe2.BaseComponents), v,
                    new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1));
                if (Poe2MonsterSkills.Build(entry, bare) is not { Immobile: false } kit) continue;
                var free = kit.Moves.Where(m => entry.Skills.First(s => s.Id == m.Effect) is var s
                    && (noLine.Contains(s.Active) || s.Flags?.Contains("skill_no_los_required") == true)).Select(m => m.SkillId).ToHashSet();
                yield return (id, bare with { Attack = bare.Attack! with { SkillId = kit.MeleeSkillId ?? bare.Attack.SkillId } }, kit, free);
            }
    }

    // One of each kind of kit: the same moves at the same distances, the same body and speed.
    static IEnumerable<(string Id, Poe2Monster Monster, MonsterKit Kit, HashSet<uint> Free)> Alike(string data) =>
        Kits(data).DistinctBy(k => $"{string.Join(',', k.Kit.Moves.Select(m => $"{m.Effect} {m.MaxCells}"))}|{k.Monster.Variety!.MaximumAttackDistance}|{k.Monster.Variety.Body}|{k.Monster.Variety.MovementSpeed}|{k.Kit.KeepsDistance}");

    /// <summary>Each move used from range alone: what starts on open ground starts behind the wall too, from where the line to its aim is
    /// open, and not before, or from where it comes to stand it would not start on open ground either. (A summon without monsters to wake, a corpse's explosion without corpses and a healing without anyone hurt start in neither.)</summary>
    [Fact]
    public void Every_monster_walks_round_a_wall_and_then_starts_each_of_its_moves()
    {
        if (Root() is not { } data) return;
        var clips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json"));
        int moves = 0, far = 0;
        List<string> through = [], silent = [];
        foreach (var (id, monster, kit, free) in Alike(data))
            foreach (var move in kit.Moves.Where(m => !m.Generic && !m.FromReach && m.Kind is not (MonsterMoveKind.Dash or MonsterMoveKind.Projectile)))
            {
                var alone = monster with { Kit = kit with { Moves = [move with { CooldownSeconds = 1, Basic = false }] } };
                bool Is(Begun b) => b.Skill == move.SkillId;
                if (!Run(Session(alone, Ground.Open, true, clips), 20, Is).Any(Is)) continue;
                moves++;
                var s = Session(alone, Ground.Wall, true, clips);
                var begun = Run(s, 60, Is);
                string name = $"{id.Split('/')[^1]}:{move.Effect}({move.Kind})";
                if (!begun.Any(Is))
                {
                    // (One that keeps its distance stops at its longest shot's range, where a shorter move does not reach: so it does on open ground too.)
                    var (x, y) = s.MonsterCell(0, 60);
                    // (From that very cell: a rounded distance put one that stands 30.08 cells off at 30, where a move of 30 cells does start.)
                    var there = alone with { Object = alone.Object with { GridX = x, GridY = y } };
                    if (Closed(Ground.Wall, x, y) || new Begun(0, 0, false, (x, y), (PlayerX, Row)).Through(Ground.Wall) || Run(Session(there, Ground.Open, true, clips), 60, Is).Any(Is))
                        silent.Add($"{name} at ({x}, {y})");
                    else far++;
                }
                else if (!free.Contains(move.SkillId) && begun.Any(b => Is(b) && b.Through(Ground.Wall))) through.Add(name);
            }
        Assert.True(moves > 100, $"{moves}");
        Assert.True(through.Count + silent.Count == 0, $"of {moves}, {far} too far: {through.Count} through the wall, {silent.Count} never: {string.Join(' ', through.Take(20))} | {string.Join(' ', silent.Take(40))}");
    }

    /// <summary>Whole kits for a minute: on open ground each does the same with the rule as without; behind the wall none starts an action through it,
    /// and none stands there for good.</summary>
    [Theory]
    [InParts(6)]
    public void A_whole_kit_does_the_same_on_open_ground_and_nothing_through_a_wall(int part, int parts)
    {
        if (Root() is not { } data) return;
        var clips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json"));
        List<string> other = [], through = [], idle = [];
        int kits = 0, before = 0;
        // (LE2_LINE_REPORT: a file for every kit's counts; then all are run, else each tenth and the Spiked Ray, whose shot ends 4 cells beyond its swing: it came round the wall and stood there; that takes under a minute.)
        string? report = Environment.GetEnvironmentVariable("LE2_LINE_REPORT") is { Length: > 0 } to ? to : null;
        if (report is not null && part > 0) return;        // the first part writes the whole
        foreach (var (id, monster, kit, free) in InPartsAttribute.Of(Kits(data).Where((k, n) => report is not null || n % 10 == 0 || k.Id.EndsWith("/ElectricStingray_", StringComparison.Ordinal)),
            part, parts, whole: report is not null))
        {
            kits++;
            var one = monster with { Kit = kit };
            string name = id.Split('/')[^1];
            var open = Run(Session(one, Ground.Open, true, clips), 60);
            if (!open.SequenceEqual(Run(Session(one, Ground.Open, false, clips), 60))) other.Add(name);
            bool Crosses(Begun b) => !b.Named && !free.Contains(b.Skill) && b.Through(Ground.Wall);
            if (Run(Session(one, Ground.Wall, false, clips), 60).Any(Crosses)) before++;
            var behind = Run(Session(one, Ground.Wall, true, clips), 60);
            if (behind.Where(Crosses).Select(b => kit.Moves.FirstOrDefault(m => m.SkillId == b.Skill)?.Effect ?? "swing").Distinct().ToList() is { Count: > 0 } what)
                through.Add($"{name}:{string.Join('+', what)}");
            if (behind.Count == 0 && open.Count > 0) idle.Add(name);
            Dictionary<string, int> Counts(List<Begun> all) => all.GroupBy(b => kit.Moves.FirstOrDefault(m => m.SkillId == b.Skill)?.Effect ?? "swing").ToDictionary(g => g.Key, g => g.Count());
            if (report is not null) File.AppendAllText(report, JsonSerializer.Serialize(new { id, open = Counts(open), wall = Counts(behind), through = Counts([.. behind.Where(Crosses)]) }) + "\n");
        }
        if ((report is not null ? [kits] : InPartsAttribute.Together(nameof(A_whole_kit_does_the_same_on_open_ground_and_nothing_through_a_wall), part, parts, kits)) is { } all) Assert.True(all[0] > 100, $"{all[0]}");
        Assert.True(other.Count + through.Count + idle.Count == 0, $"of {kits} ({before} through the wall without the rule): {other.Count} other on open ground, {through.Count} through, {idle.Count} idle: "
            + $"{string.Join(' ', other.Take(20))} | {string.Join(' ', through.Take(20))} | {string.Join(' ', idle.Take(20))}");
    }

    /// <summary>What the client asks no line for (target type 8, skill_no_los_required) starts through a wall without a way round.</summary>
    [Fact]
    public void A_move_that_needs_no_line_starts_through_a_wall()
    {
        if (Root() is not { } data || NoLine(data) is null) return;
        var clips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json"));
        int tried = 0;
        var missing = new List<string>();
        foreach (var (id, monster, kit, free) in Kits(data))
            // (A shot stops at the wall all the same: the server does not pick one there.)
            foreach (var move in kit.Moves.Where(m => free.Contains(m.SkillId) && m.Kind is not (MonsterMoveKind.Dash or MonsterMoveKind.Projectile)))
            {
                // (One used from its reach is near enough on the other side of the wall already.)
                var near = monster with { Object = monster.Object with { GridX = WallX + Thick + 1 } };
                var alone = near with { Kit = kit with { Moves = [move with { CooldownSeconds = 1, Basic = false }] } };
                bool Is(Begun b) => b.Skill == move.SkillId;
                var open = Run(Session(alone, Ground.Open, true, clips), 5, Is);
                if (!open.Any(Is) || open[^1].From.X <= WallX + Thick) continue;
                tried++;
                if (!Run(Session(alone, Ground.Shut, true, clips), 5, Is).Any(Is)) missing.Add($"{id.Split('/')[^1]}:{move.Effect}");
            }
        Assert.True(tried > 0 && missing.Count == 0, $"of {tried} not started: {string.Join(' ', missing)}");
    }

    /// <summary>The bosses' moves aimed ahead of them, each alone: through no wall, still after the way round it, and with the player's back to it.</summary>
    [Fact]
    public void A_boss_aims_ahead_of_itself_on_a_clear_line_only()
    {
        if (Root() is not { } data) return;
        string In(string file) => Path.Combine(data, file);
        var (clips, bosses) = (TablesPoe2.Clips(In("animation-clips.json")), TablesPoe2.Bosses(In("bosses.json")));
        var varieties = TablesPoe2.Varieties(In("monster-varieties.json"));
        var attackOf = (Poe2Monsters.Variety v) => new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1);
        var wrong = new List<string>();
        int tried = 0;
        foreach (var (id, known) in varieties)
        {
            if (bosses.Find(id) is not { } boss || InstanceSessionPoe2.BossScripts.Find(id) is not { Immobile: false } script || known.MovementSpeed <= 0) continue;
            foreach (var move in script.Phases.SelectMany(p => p.Moves).Where(m => m is { Aim: BossAim.Ahead, BodyMove: false }).DistinctBy(m => m.Effect))
            {
                var v = known with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                List<Begun> Fight(Ground ground, int boss0, int player)
                {
                    var monster = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(boss0, Row, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                        SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(boss, 10, attackOf(v))), v,
                        new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), attackOf(v));
                    var s = Session(monster, ground, true, clips, bosses, player);
                    s.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { Weight = 1, OpensBelow = 1 }] }] });     // (weight 0: a move of the fixed opening alone)
                    return [.. Run(s, 60).Where(b => b.Skill == boss.SkillId(move.Effect!))];
                }
                tried++;
                string name = $"{boss.Name}:{move.Effect}";
                if (Fight(Ground.Open, PlayerX + 24, PlayerX) is not { Count: > 0 } open) { wrong.Add($"{name} not at all"); continue; }
                var behind = Fight(Ground.Wall, PlayerX + 24, PlayerX);
                if (behind.Any(b => b.Through(Ground.Wall))) wrong.Add($"{name} through the wall from {behind.First(b => b.Through(Ground.Wall)).From}");
                if (behind.Count == 0) wrong.Add($"{name} not after the way round");
                // He stands on the player's side, she with her back to a wall that he cannot walk round.
                var back = Fight(Ground.Shut, WallX - 30, WallX - 2);
                if (back.Any(b => b.Through(Ground.Shut))) wrong.Add($"{name} aimed past the wall at {back.First(b => b.Through(Ground.Shut)).Aim}");
                if (back.Count * 2 < open.Count) wrong.Add($"{name} with her back to the wall {back.Count}, else {open.Count}");
            }
        }
        Assert.True(tried > 0 && wrong.Count == 0, $"of {tried}: {string.Join("; ", wrong)}");
    }
}
