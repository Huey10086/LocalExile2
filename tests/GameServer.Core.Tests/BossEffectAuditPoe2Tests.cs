using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>The server half of the table of the bosses' attacks and what is seen of them (scripts/re/poe2/boss_effect_audit.py is the client
/// half): every move of every boss of data/poe2/bosses.json, played alone with the real clips against a player who stands still. Written to
/// the file that Game_POE2_BOSS_AUDIT names.</summary>
[Collection(SharedState.Name)]
public class BossEffectAuditPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const int X = 400, Y = 400;
    const double Step = 0.05;

    sealed class Zero() : SteadyRandom(0)
    {
        public override double NextDouble() => 0;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    sealed class Seeded() : SteadyRandom(1);

    static readonly PlayerObjectPoe2 Player = new(GridX: X, GridY: Y, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)));

    sealed record Sent(double At, string Kind, string? Skill);

    sealed record Row(string Boss, string Script, string Phase, string? Move, string? HitEffect, string Shape, bool BodyMove, double Cooldown, bool Starts,
        double Distance, IReadOnlyList<Sent> Messages, IReadOnlyList<double> Hits, double? Length = null);

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    static List<Row> Audit(string data, List<Fight> fights, Func<string, bool>? only = null, Func<Poe2Bosses.Boss, BossMovePoe2, bool>? moves = null)
    {
        string In(string file) => Path.Combine(data, file);
        var (clips, table, late) = (TablesPoe2.Clips(In("animation-clips.json")), TablesPoe2.Bosses(In("bosses.json")), TablesPoe2.Late(In("bosses-late.json")));
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var kinds = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (File.Exists(In(name)))
                foreach (var (id, v) in TablesPoe2.Varieties(In(name))) kinds.TryAdd(id, v);
        var rows = new List<Row>();
        foreach (var boss in table.All.Where(b => only?.Invoke(b.Id) != false))
        {
            if (!kinds.TryGetValue(boss.Id, out var kind)) { rows.Add(new(boss.Id, "no variety", "", null, null, "", false, 0, false, 0, [], [])); continue; }
            var (script, by) = InstanceSessionPoe2.BossScripts.Find(boss.Id) is { } own ? (own, "own")
                : late.TryGetValue(boss.Id, out var record) && InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, levels)) is var made
                    && made.Phases.Any(p => p.Moves.Count > 0) ? (made, "late") : (BossScriptPoe2.FromData(boss), "data");
            var attack = new Poe2Monsters.Attack(1000, 1000, 1000, kind.MaximumAttackDistance, 1, 1);
            Poe2Monster Made(string id, Poe2Monsters.Variety v, int x, bool dormant) => new(id, 1, 10, new MonsterObjectPoe2(x, Y, 100_000,
                [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"],
                Skills: id == boss.Id ? Poe2Bosses.SkillsFor(boss, 10, attack) : null), v with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null },
                levels[9], attack) { Dormant = dormant };
            var adds = script.Adds.Where(a => kinds.ContainsKey(a.Variety)).SelectMany(a => Enumerable.Repeat(a.Variety, Math.Min(a.Count, 12)))
                .Select(a => Made(a, kinds[a], X, true)).ToList();
            var whole = new InstanceSessionPoe2(Player with { GridX = X - 10, Life = 500_000_000 }, monsters: [Made(boss.Id, kind, X, false), .. adds], random: new Seeded())
                { AreaPushes = false, AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = table, GroundEffectsEnabled = true };
            whole.OverrideBoss(boss.Id, script);
            if (moves is null) fights.Add(Minutes(whole, boss));
            foreach (var phase in script.Phases)
                foreach (var move in phase.Moves.Where(m => moves?.Invoke(boss, m) != false))
                {
                    var alone = move with { CooldownSeconds = 1000, FollowUp = null, Where = null };
                    int most = (int)Math.Min(double.IsPositiveInfinity(move.MaxCells) ? 40 : move.MaxCells, 60), least = Math.Max(3, (int)Math.Ceiling(move.MinCells));
                    Row? best = null;
                    foreach (int d in ((int[])[Math.Max(least, most / 2), least + 1, Math.Max(least, most - 1), 12, 20]).Distinct())
                    {
                        var s = new InstanceSessionPoe2(Player with { GridX = X - d }, monsters: [Made(boss.Id, kind, X, false), .. adds], random: new Zero())
                            { AreaPushes = false, AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = table, GroundEffectsEnabled = true };
                        s.OverrideBoss(boss.Id, script with { Phases = [new BossPhasePoe2("one") { Moves = [alone] }], OnAggro = null, Intro = null });
                        var row = Play(s, boss, alone, phase.Name, by, d);
                        if (best is null || row.Starts && !best.Starts || row.Hits.Count > 0 && best.Hits.Count == 0) best = row;
                        if (best.Hits.Count > 0) break;
                    }
                    rows.Add(best! with { Cooldown = move.CooldownSeconds, Length = boss.Skills.FirstOrDefault(k => k.Id == move.Effect) is { } used && used.Played is { } key
                        ? clips.ActionSeconds(boss.Id, key, 1, null, used.CastMs / 1000.0) : null });
                }
        }
        return rows;
    }

    static Row Play(InstanceSessionPoe2 s, Poe2Bosses.Boss boss, BossMovePoe2 move, string phase, string by, int d)
    {
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var (sent, hits) = (new List<Sent>(), new List<double>());
        uint? skill = move.Effect is { } e ? boss.SkillId(e) : null;
        double start = -1;
        int life = s.PlayerLife;
        string? Name(uint id) => id >= ActorSkillsPoe2.FirstSkillId && id - ActorSkillsPoe2.FirstSkillId < boss.Skills.Count ? boss.Skills[(int)(id - ActorSkillsPoe2.FirstSkillId)].Id : $"0x{id:x}";
        // (An entrance takes up to 14 s and may carry the boss 90 cells away, as the Queen of Filth's: then he walks back first.)
        for (double t = 0; t < (start < 0 ? 60 : start + 12); t += Step)
        {
            foreach (var m in s.Tick(t))
            {
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                double at = Math.Round(t - Math.Max(0, start), 2);
                if (start < 0 && id != InstanceSkillsPoe2.ActionStartedId) continue;
                if (id == InstanceSkillsPoe2.ActionStartedId)
                {
                    uint k = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7));
                    if (start < 0 && (skill is null || k == skill)) (start, at) = (t, 0);
                    if (start >= 0) sent.Add(new(at, "action", Name(k)));
                }
                else if (id == InstanceSkillsPoe2.TriggeredActionId) sent.Add(new(at, "triggered", Name(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)))));
                else if (id == InstanceSkillsPoe2.ActionHitId) sent.Add(new(at, "hit", null));
                else if (start >= 0 && id is not (0x1cf or 0x1d0)) sent.Add(new(at, $"0x{id:x}", null));
            }
            if (s.PlayerLife < life && start >= 0) hits.Add(Math.Round(t - start, 2));
            life = s.PlayerLife;
        }
        return new(boss.Id, by, phase, move.Effect, move.HitEffect, move.Shape.ToString(), move.BodyMove, 0, start >= 0, d,
            [.. sent.GroupBy(x => (x.Kind, x.Skill)).SelectMany(g => g.Take(4)).OrderBy(x => x.At)], hits);
    }

    /// <param name="Hits">The boss's own hits, and those that name no striker.</param>
    /// <param name="Summoned">The hits of the monsters he called. Nobody kills them here, so they all strike on to the end.</param>
    sealed record Fight(string Boss, int Hits, double Seconds, IReadOnlyDictionary<string, int> Moves, int Summoned);

    // Two minutes of the boss's own fight (its first phase, whole life) against a player who stands still ten cells away.
    static Fight Minutes(InstanceSessionPoe2 s, Poe2Bosses.Boss boss)
    {
        const double seconds = 120;
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        const uint first = 0x1001;   // the boss's object id; those of his summons follow it
        var (hits, summoned, life, moves) = (0, 0, s.PlayerLife, new Dictionary<string, int>());
        for (double t = 0; t < seconds; t += Step)
        {
            var (his, theirs) = (false, 0);
            foreach (var m in s.Tick(t))
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionHitId)
                    if (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) > first) theirs++; else his = true;
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == first && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) - ActorSkillsPoe2.FirstSkillId is var k && k < boss.Skills.Count)
                    moves[boss.Skills[(int)k].Id] = moves.GetValueOrDefault(boss.Skills[(int)k].Id) + 1;
            }
            if (s.PlayerLife < life) { summoned += theirs; if (his || theirs == 0) hits++; }
            life = s.PlayerLife;
        }
        return new(boss.Id, hits, seconds, moves, summoned);
    }

    // Each move alone against a player who stands still, with the switch off and on. (Whether it hits from any of the tried distances, not from each.)
    [Theory]
    [InParts(15)]
    public void No_move_that_hits_a_standing_player_misses_with_its_part_shown(int part, int parts)
    {
        if (Root() is not { } data) return;
        // (Only the moves that the switch changes: those with a part, another skill's hit, or an object.)
        static bool Changed(Poe2Bosses.Boss boss, BossMovePoe2 move) => BossShownPartsPoe2.Of(boss, move) is not null || move.HitEffect is { } hit && hit != move.Effect
            || boss.Skills.Any(k => k.Id == move.Effect && k.Spawn is not null);
        // (The bosses are dealt out.)
        var mine = InPartsAttribute.Of(TablesPoe2.Bosses(Path.Combine(data, "bosses.json")).All.Select(b => b.Id), part, parts).ToHashSet(StringComparer.Ordinal);
        var (steps, shown) = (BossAttackStepsPoe2.Enabled, BossShownPartsPoe2.Enabled);
        List<Row> Played(bool on) { BossShownPartsPoe2.Enabled = on; return Audit(data, [], only: mine.Contains, moves: Changed); }
        try
        {
            BossAttackStepsPoe2.Enabled = false;
            var (off, with) = (Played(false), Played(true));
            Assert.Equal(off.Select(r => (r.Boss, r.Phase, r.Move)), with.Select(r => (r.Boss, r.Phase, r.Move)));
            if (InPartsAttribute.Together(nameof(No_move_that_hits_a_standing_player_misses_with_its_part_shown), part, parts, off.Count(r => r.Hits.Count > 0), off.Count) is { } all)
                Assert.True(all[0] > 100, $"{all[0]} of {all[1]} moves hit");
            var lost = off.Zip(with).Where(p => p.First.Hits.Count > 0 && p.Second.Hits.Count == 0).Select(p => $"{p.First.Boss} {p.First.Phase} {p.First.Move}").ToList();
            Assert.True(lost.Count == 0, $"{lost.Count} lost: {string.Join("; ", lost)}");
        }
        finally { (BossAttackStepsPoe2.Enabled, BossShownPartsPoe2.Enabled) = (steps, shown); }
    }

    // The Putrid Wolf's fog brings wolves whose attack has the same id as his first skill: 374 hits in two minutes were counted as his, 52 are.
    [Fact]
    public void The_hits_of_the_summoned_are_not_counted_as_the_boss_s()
    {
        if (Root() is not { } data) return;
        var fights = new List<Fight>();
        Audit(data, fights, only: id => id == Act1BossScripts.PutridWolf);
        var fight = Assert.Single(fights);
        Assert.InRange(fight.Hits, 30, 80);
        Assert.True(fight.Summoned > fight.Hits, $"his {fight.Hits}, the wolves' {fight.Summoned}");
        Assert.InRange(fight.Moves["MAASBaronBossSword"], 1, 40);
    }

    [Fact]
    public void Every_move_of_every_boss_is_played_and_written_down()
    {
        if (Root() is not { } data || Environment.GetEnvironmentVariable("Game_POE2_BOSS_AUDIT") is not { Length: > 0 } to) return;
        var fights = new List<Fight>();
        // (He is never hurt here: with the shares of his life at which attacks begin, those would be missing.)
        bool steps = BossAttackStepsPoe2.Enabled;
        BossAttackStepsPoe2.Enabled = false;
        List<Row> rows;
        try { rows = Audit(data, fights); }
        finally { BossAttackStepsPoe2.Enabled = steps; }
        File.WriteAllText(to, JsonSerializer.Serialize(new { Rows = rows, Fights = fights }));
        Assert.NotEmpty(rows);
    }
}
