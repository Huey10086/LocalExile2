using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>From how far a monster or boss starts a shaped attack (PORTING-POE2.md, "From how far a shaped attack starts"): one rule for all,
/// run over every attack of the game's data.</summary>
[Collection(SharedState.Name)]
public partial class StartDistancePoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const int X = 400, Y = 400;     // the attacker; the player stands to its left

    // Every roll 0: a cooldown move is ready at once.
    sealed class Zero() : SteadyRandom(0)
    {
        public override double NextDouble() => 0;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "monster-skills.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    static readonly PlayerObjectPoe2 Player = new(GridX: X, GridY: Y, Life: 500_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)));

    sealed record Attack(string Name, uint SkillId, int Least, int Most, double Within, Func<int, InstanceSessionPoe2> At, bool Boss = false, bool Bounded = true)
    {
        /// <summary>The farthest the client lets the aimed cell be: the hand's distance - 1 for an attack at the ground, else a spell's 120.</summary>
        public int Client { get; init; } = 120;
        /// <summary>The farthest the server starts it from: its own range, or the place where the monster stops to walk when that is farther.</summary>
        public double Stands { get; init; } = Most;
        /// <summary>Whose it is, the animation it asks for, and what it is, for the table of the blows' times (MonsterBlowTimesPoe2Tests.cs).</summary>
        public string Variety { get; init; } = "";
        public string? Key { get; init; }
        public string Kind { get; init; } = "";
    }

    // (`special`: one without a cooldown is not left to the dice against the plain swing.)
    // Every attack with a shape the client strikes in, or (`shaped` false) every other move with a skill of its own.
    static IEnumerable<Attack> All(string data, bool shaped = true, bool special = false)
    {
        string In(string file) => Path.Combine(data, file);
        var (skills, clips, bosses) = (TablesPoe2.Skills(In("monster-skills.json")), TablesPoe2.Clips(In("animation-clips.json")), TablesPoe2.Bosses(In("bosses.json")));
        InstanceSessionPoe2 Session(Poe2Monster m, int d) => new(Player with { GridX = X - d }, monsters: [m], random: new Zero())
            { AreaPushes = false, AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = bosses, IntroClipMoves = false };     // (he stays where the test measures from)
        // (The scripts of bosses-late.json for whose action fires a part that strikes at every contact: the Vermin Lord's roll.)
        var late = TablesPoe2.Late(In("bosses-late.json"));
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        BossScriptPoe2? Late(string id) => late.TryGetValue(id, out var record) && InstanceSessionPoe2.LateScript(record, levels) is var made
            && made.Phases.SelectMany(p => p.Moves).Any(FiresBlows) ? made : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, known) in File.Exists(In(file)) ? TablesPoe2.Varieties(In(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                if (!seen.Add(id)) continue;
                var v = known with { MovementSpeed = 0, MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                var attack = new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1);
                var bare = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(X, Y, 100_000, MonsterObjectPoe2.BaseComponents), v,
                    new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), attack);
                int least = v.Body.Size + Poe2ClientReach.Player.Size;
                double reach = Poe2ClientReach.Reach(Poe2ClientReach.MeleeMaximumDistance(v.MaximumAttackDistance, 0, v.Body, Poe2ClientReach.Player), v.Body, Poe2ClientReach.Player);
                if (bosses.Find(id) is { } boss)
                {
                    // (A boss without a script starts no part of another move, a skill without an Animation. The rule must hold for their shapes too,
                    // so here each counts as a move of its own.)
                    var script = InstanceSessionPoe2.BossScripts.Find(id) ?? Late(id) ?? BossScriptPoe2.FromData(boss with { Skills = [.. boss.Skills.Select(k => k with { Animation = k.Animation ?? "" })] });
                    bool walks = known.MovementSpeed > 0 && !script.Immobile;
                    var monster = bare with { Variety = v with { MovementSpeed = known.MovementSpeed }, Object = new MonsterObjectPoe2(X, Y, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(boss, 10, attack)) };
                    foreach (var move in script.Phases.SelectMany(p => p.Moves).DistinctBy(m => (m.Effect, m.MinCells, m.MaxCells, m.Aim)))
                    {
                        string? strikes = FiresBlows(move) ? move.HitEffect : move.Effect;
                        if (boss.Skills.FirstOrDefault(k => k.Id == strikes) is not { } skill
                            || shaped != (!move.BodyMove && (move.OwnShape || move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line) && skill.GeometryShape is not null)) continue;
                        var alone = new BossMovePoe2(move.Name) { Effect = move.Effect, HitEffect = move.HitEffect, Shape = move.Shape, Aim = move.Aim, RadiusCells = move.RadiusCells, AngleDegrees = move.AngleDegrees,
                            WidthCells = move.WidthCells, DelaySeconds = move.DelaySeconds, ActionSeconds = move.ActionSeconds, MinCells = move.MinCells, MaxCells = move.MaxCells, CooldownSeconds = 1000,
                            BodyMove = move.BodyMove, Variety = move.Variety, Count = move.Count, OwnShape = move.OwnShape, Use = move.OwnShape ? move.Use : null };
                        // (The hand's maximum - 1 for an attack at the ground: Miller 14, so 13.)
                        bool ground = walks && move.Aim == BossAim.Target && (skill.Active.StartsWith("geometry_attack", StringComparison.Ordinal) || skill.Active.StartsWith("empty_action_attack", StringComparison.Ordinal));
                        int most = (int)Math.Min(double.IsPositiveInfinity(move.MaxCells) ? special && !ground ? 120 : reach : move.MaxCells, 200);
                        if (ground) most = Math.Min(most, v.MaximumAttackDistance + skill.KnownDistance() - 1);
                        yield return new($"{boss.Name}:{strikes}", boss.SkillId(move.Effect!)!.Value,
                            ground ? Math.Min(most, Math.Max(1, v.MinimumAttackDistance - 1)) : Math.Max(least, (int)Math.Ceiling(move.MinCells)), most, most, d =>
                            {
                                var s = Session(monster, d);
                                s.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [alone] }] });
                                return s;
                            }, Boss: true) { Variety = id, Key = boss.Skills.FirstOrDefault(k => k.Id == move.Effect)?.Animation, Kind = KindOf(move, skill), Client = ground ? v.MaximumAttackDistance + skill.KnownDistance() - 1 : 120,
                                Stands = ground ? Touching(v.MaximumAttackDistance + skill.KnownDistance() - 1, least) : Math.Max(most, known.MovementSpeed > 0 ? reach : 0) };     // (`alone` does not say that it stands still)
                    }
                }
                else if (skills.Find(id) is { } entry && Poe2MonsterSkills.Build(entry, bare) is { } kit)
                    foreach (var move in kit.Moves)
                    {
                        if (shaped != move is { Kind: MonsterMoveKind.Area, Geometry: not null, Released: null, Damage.Max: > 0 } || move.Generic) continue;
                        // (Its swing under its own skill, as the server attaches it: not to be taken for the move.)
                        uint swing = kit.MeleeSkillId ?? attack.SkillId;
                        var monster = bare with { Attack = attack with { SkillId = swing }, Kit = kit with { Moves = [move with { CooldownSeconds = 1000, Basic = move.Basic && !special }], KeepsDistance = false } };
                        double most = !move.FromReach ? move.MaxCells : v.MaximumAttackDistance + move.MaxCells - 1;
                        yield return new($"{id.Split('/')[^1]}:{move.Effect}", move.SkillId,
                            move.FromReach ? Math.Max(1, v.MinimumAttackDistance - 1) : Math.Max(least, (int)Math.Ceiling(move.MinCells)), (int)most, most, d => Session(monster, d), Bounded: !kit.Immobile && swing != move.SkillId)
                            { Variety = id, Key = move.Animation ?? "Melee", Kind = KindOf(move), Client = move.FromReach ? (int)most : 120, Stands = Touching(most, least) };
                    }
            }
    }

    // (Where the two bodies touch at most 3 cells outside of its distance it starts from there, one cell for the rounding, and aims short.)
    static double Touching(double most, int touch) => most < touch + 1 && touch - most <= 3 ? touch + 1 : most;

    static bool FiresBlows(BossMovePoe2 move) => move.Shape == BossShape.Circle && move.HitEffect is { } part && part != move.Effect && Poe2GeometryAttack.StrikesEach(part);

    // Whether it starts the attack at a player d cells ahead, and whether that hits him, who stays.
    // From: how far from the player it stood; Aimed: how far from it the action's message says the aimed cell is.
    static (bool Starts, bool Hits, double From, double Aimed) Try(Attack a, int d, bool toTheEnd)
    {
        var s = a.At(d);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int life = s.PlayerLife;
        bool starts = false;
        double from = 0, aimed = 0;
        Span<int> cell = stackalloc int[4];
        for (double t = 0; t < (starts ? 12 : a.Boss ? 6 : 0.2); t += 0.05)       // (its first decision: a walk into its distance is not a start; a boss, which cannot walk here, comes on first)
        {
            var sent = s.Tick(t);
            // (An attack order it still walks for is no start: it begins with its 0x1ca.)
            if (sent.FirstOrDefault(m => Starts(m, a.SkillId) && ((m[14] & 0x80) == 0 || m[^1] != InstanceSessionPoe2.OrderLast || sent.Any(b => b[0] == 1 && b[1] == InstanceSkillsPoe2.ActionBeginsId - 0x100))) is { } action && !starts)
            {
                int at = 15 + ((action[14] & 0x80) != 0 ? 4 : 0);       // id, u32, u32, u8, u16, u16 flags, the target's id with bit 0x80
                foreach (ref int part in cell) Assert.True(InstanceMovementPoe2.TryReadCompactInt(action, ref at, out part));
                aimed = Math.Sqrt((double)(cell[0] - cell[2]) * (cell[0] - cell[2]) + (double)(cell[1] - cell[3]) * (cell[1] - cell[3]));
                starts = true;
                var (x, y) = s.MonsterCell(0, t);
                from = Math.Sqrt((x - (X - d)) * (x - (X - d)) + (y - Y) * (y - Y));
            }
            if (starts && !toTheEnd) return (true, false, from, aimed);
            if (s.PlayerLife < life) return (starts, true, from, aimed);
        }
        return (starts, false, from, aimed);
    }

    /// <summary>What the 1.0 client itself said of a slam at the ground in the lab's log of 2026-12-26 ("inrange", squared cells to the aimed
    /// cell), by the varieties' distances: Bramble Hulk 7 to 13, so 6 to 12 cells (36 to 144); Death Knight 5 to 14: 4 to 13 (16 to 169);
    /// Burdened Wretch 9 to 18: 8 to 17 (64 to 289).</summary>
    [Theory]
    [InlineData(7, 13, 10, 10, false)]     // 200
    [InlineData(7, 13, 8, 8, true)]        // 128
    [InlineData(7, 13, 6, 10, true)]       // 136
    [InlineData(7, 13, 1, 5, false)]       // 26
    [InlineData(7, 13, 0, 6, true)]        // 36
    [InlineData(5, 14, 7, 12, false)]      // 193
    [InlineData(5, 14, 6, 11, true)]       // 157
    [InlineData(9, 18, 9, 14, true)]       // 277
    [InlineData(9, 18, 3, 6, false)]       // 45
    [InlineData(9, 18, 0, 8, true)]        // 64
    public void The_clients_own_answers_are_the_rule_for_a_slam(int minimum, int maximum, int dx, int dy, bool starts) =>
        Assert.Equal(starts, Poe2ClientReach.GroundInRange((X, Y), (X + dx, Y - dy), maximum, minimumDistance: minimum));

    /// <summary>The lab's Hulk: his slam reaches 30 cells, but the client starts it from 12 at most and from 6 at least, and he stood at 14.
    /// He walks there first; from the message on the clip and the server's hit clock run together.</summary>
    [Theory]
    [InlineData(14)]     // the swing's reach: too far for the slam
    [InlineData(4)]      // too near
    [InlineData(9)]      // right as he stands
    public void The_Bramble_Hulk_walks_to_where_his_slam_starts_before_he_slams(int cells)
    {
        if (Slammer(Hulk, "BrambleHulkSlam", (X, Y)) is not var (hulk, slam)) return;
        Assert.Equal((7, 13), (hulk.Variety!.MinimumAttackDistance, hulk.Variety.MaximumAttackDistance));
        var s = Slams([hulk], (X - cells, Y));
        double? started = null;
        for (double t = 0; t < 4 && started is null; t += 0.05) if (s.Tick(t).Any(m => Starts(m, slam))) started = t;
        Assert.NotNull(started);
        if (cells == 9) Assert.True(started <= 0.3); else Assert.True(started > 0.05);
        var (x, y) = s.MonsterCell(0, started.Value);
        double from = Math.Sqrt((x - (X - cells)) * (x - (X - cells)) + (y - Y) * (y - Y));
        Assert.InRange(from, 6, 12);
        int life = s.PlayerLife;
        for (double t = started.Value; t < started + 4 && s.PlayerLife == life; t += 0.02) foreach (var _ in s.Tick(t)) { }
        Assert.True(s.PlayerLife < life, "the slam did not hit");
    }

    const string Hulk = "Metadata/Monsters/BrambleHulk/BrambleHulk1", Wretch = "Metadata/Monsters/Wretches/StatueWretch";

    // A monster of the data with one slam of its kit alone (and its plain swing, if it has one), and the slam's skill id.
    static (Poe2Monster Monster, uint Slam)? Slammer(string id, string effect, (int X, int Y) at)
    {
        if (Root() is not { } data) return null;
        var v = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"))[id];
        var bare = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(at.X, at.Y, 100_000, MonsterObjectPoe2.BaseComponents), v,
            new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1));
        var kit = Poe2MonsterSkills.Build(TablesPoe2.Skills(Path.Combine(data, "monster-skills.json")).Find(id)!, bare)!;
        var slam = kit.Moves.First(m => m.Effect == effect);
        return (bare with { Kit = kit with { Moves = [slam] } }, slam.SkillId);
    }

    static InstanceSessionPoe2 Slams(IReadOnlyList<Poe2Monster> monsters, (int X, int Y) player, Func<int, int, bool>? walkable = null)
    {
        var s = new InstanceSessionPoe2(Player with { GridX = player.X, GridY = player.Y }, monsters: monsters, random: new Zero(), walkable: walkable)
            { AreaPushes = false, AnimationClips = TablesPoe2.Clips(Path.Combine(Root()!, "animation-clips.json")), MonsterSkillsEnabled = true };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static bool IsAction(byte[] m) => m[0] == InstanceSkillsPoe2.ActionStartedId >> 8 && m[1] == (InstanceSkillsPoe2.ActionStartedId & 0xff);

    static bool Starts(byte[] m, uint skill)
    {
        byte[] id = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(id, skill);
        return IsAction(m) && m.AsSpan().IndexOf(id) >= 0;
    }

    /// <summary>The lab's second place: 14 cells away and no way nearer. The client played nothing there and the player was hit all the same.
    /// Now the slam is not started; the Hulk takes his plain swing, which reaches that far.</summary>
    [Fact]
    public void Without_a_way_to_its_distance_a_slam_is_not_started_and_the_monster_swings()
    {
        if (Slammer(Hulk, "BrambleHulkSlam", (X, Y)) is not var (hulk, slam)) return;
        var s = Slams([hulk], (X - 14, Y), (x, y) => (x, y) == (X, Y) || x <= X - 13);
        bool swung = false;
        for (double t = 0; t < 10; t += 0.05)
            foreach (var m in s.Tick(t))
            {
                Assert.False(Starts(m, slam), "the slam was started");
                swung |= IsAction(m);
            }
        Assert.True(swung, "it stood there and did nothing");
    }

    /// <summary>A slam names no target, so the client starts it on a clear line only, also where the two bodies touch (0x1421feeb0).</summary>
    [Theory]
    [InlineData(Hulk, "BrambleHulkSlam")]
    [InlineData(Wretch, "BurdenedWretchSlam")]
    public void A_slam_does_not_start_through_a_wall_however_near(string id, string effect)
    {
        if (Slammer(id, effect, (100, 100)) is not var (monster, slam)) return;
        const int W = 200;
        var clips = TablesPoe2.Clips(Path.Combine(Root()!, "animation-clips.json"));
        int open = 0;
        for (int d = 6; d <= 18; d++)
            foreach (bool wall in new[] { false, true })
            {
                int at = 100 - d / 2;
                bool Open(int x, int y) => !(wall && x == at);
                var cells = new byte[W * W];
                for (int y = 0; y < W; y++) for (int x = 0; x < W; x++) cells[y * W + x] = (byte)(Open(x, y) ? 5 : 0);
                var s = new InstanceSessionPoe2(Player with { GridX = 100 - d, GridY = 100 }, monsters: [monster], random: new Zero(), walkable: Open)
                { AreaPushes = false,
                    AnimationClips = clips, MonsterSkillsEnabled = true, MonsterStartLine = true,
                    WalkArea = Poe2Pathfinder.Area.FromGrid(cells, W, W), ShotGrid = (cells, W, W),
                };
                s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
                bool started = false;
                // (An order names its target, flag 0x80, and starts nothing by itself; what was ordered begins with 0x1ca.)
                bool ordered = false;
                for (double t = 0; t < 3; t += 0.05)
                    foreach (var m in s.Tick(t))
                    {
                        if (IsAction(m)) ordered = Starts(m, slam) && (m[14] & 0x80) != 0;
                        started |= Starts(m, slam) && !ordered || ordered && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionBeginsId;
                    }
                if (wall) Assert.False(started, $"through the wall from {d} cells");
                else if (started) open++;
            }
        Assert.True(open >= 5, $"{open}");
    }

    /// <summary>One whose slam is all it has: the Burdened Wretch (9 to 18), 19 cells away behind a gap. No action and no damage; once the way
    /// is open it comes and slams.</summary>
    [Fact]
    public void Without_a_way_a_monster_with_nothing_but_its_slam_waits_and_goes_on_when_there_is_one()
    {
        if (Slammer(Wretch, "BurdenedWretchSlam", (X, Y)) is not var (wretch, slam)) return;
        bool open = false;
        var s = Slams([wretch], (X - 19, Y), (x, y) => open || (x, y) == (X, Y) || x <= X - 18);
        int life = s.PlayerLife;
        double t = 0;
        for (; t < 6; t += 0.05) Assert.DoesNotContain(s.Tick(t), IsAction);
        Assert.Equal(life, s.PlayerLife);
        open = true;
        bool slams = false;
        for (; t < 16; t += 0.05) slams |= s.Tick(t).Any(m => Starts(m, slam));
        Assert.True(slams, "it did not go on");
        Assert.True(s.PlayerLife < life, "its slam did not hit");
    }

    /// <summary>A boss walks as the Hulk does. The Swollen Miller's slam is 45 cells long and his script uses it from as far, but his hand's
    /// maximum is 14, so the client starts it from 13 while it is not told the slam's own 45 (BossDistance). With no way there he does not start it
    /// and nobody is hit. Told, he starts it from where he stands (recorded once on the official server, 27 Dec, 1.0.1: from 25 to 53 cells).</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void The_Swollen_Miller_walks_to_where_his_slam_starts(bool way, bool told)
    {
        bool before = Poe2SkillRecordStats.BossDistance;
        Poe2SkillRecordStats.BossDistance = told;
        try { MillerSlams(way, told); }
        finally { Poe2SkillRecordStats.BossDistance = before; }
    }

    static void MillerSlams(bool way, bool told)
    {
        if (Root() is not { } data) return;
        var table = TablesPoe2.Bosses(Path.Combine(data, "bosses.json"));
        var varieties = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"));
        string id = varieties.Keys.First(k => k.EndsWith("/SwollenMillerBoss", StringComparison.Ordinal));
        var (v, boss) = (varieties[id], table.Find(id)!);
        Assert.Equal(14, v.MaximumAttackDistance);
        var attack = new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1);
        var miller = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(X, Y, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(boss, 10, attack)), v, new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), attack);
        var slam = InstanceSessionPoe2.BossScripts.Find(id)!.Phases.SelectMany(p => p.Moves).First(m => m.Effect == "SwollenMillerSlam");
        var s = new InstanceSessionPoe2(Player with { GridX = X - 35 }, monsters: [miller], random: new Zero(), walkable: way ? null : (x, _) => x >= X - 3 || x <= X - 32)
            { AreaPushes = false, AnimationClips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")), MonsterSkillsEnabled = true, BossTable = table };
        s.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [slam with { CooldownSeconds = 1000 }] }] });
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int life = s.PlayerLife;
        double? started = null;
        double t = 0;
        for (; t < 20 && started is null; t += 0.05) if (s.Tick(t).Any(m => Starts(m, boss.SkillId("SwollenMillerSlam")!.Value))) started = t;
        Assert.Equal(way || told, started is not null);
        if (started is not double at) { Assert.Equal(life, s.PlayerLife); return; }
        var (x, y) = s.MonsterCell(0, at);
        Assert.InRange(Math.Sqrt((x - (X - 35)) * (x - (X - 35)) + (y - Y) * (y - Y)), told ? 34 : v.MinimumAttackDistance - 1, told ? 35 : 13);
        Assert.Equal(life, s.PlayerLife);
        for (; t < at + 5 && s.PlayerLife == life; t += 0.02) foreach (var _ in s.Tick(t)) { }
        Assert.True(s.PlayerLife < life, "the slam did not hit");
    }

    /// <summary>What a monster with its whole kit does in five minutes beside the player, with the start distance and without: the walk to the
    /// slam's distance must not change how often it slams against how often it swings. (The game's data has no weights for that choice: a
    /// ready move with a cooldown goes first, which is the server's rule.) The Hulk's slam has a cooldown of 5 s and a try to walk lasts 1.5 s
    /// at most, so he keeps at least 5 / 6.5 of his slams. The Wretch has no swing: only his pace can change. `follows`: every 3 s the player
    /// steps to 4 cells from the monster again, nearer than either starts a slam.</summary>
    [Theory]
    [InlineData(Hulk, "BrambleHulkSlam", 4, false)]
    [InlineData(Hulk, "BrambleHulkSlam", 9, false)]
    [InlineData(Hulk, "BrambleHulkSlam", 14, false)]
    [InlineData(Hulk, "BrambleHulkSlam", 4, true)]
    [InlineData(Wretch, "BurdenedWretchSlam", 4, false)]
    [InlineData(Wretch, "BurdenedWretchSlam", 12, false)]
    [InlineData(Wretch, "BurdenedWretchSlam", 4, true)]
    public void A_monster_beside_the_player_slams_as_often_as_without_the_walk(string id, string effect, int cells, bool follows)
    {
        if (Slammer(id, effect, (X, Y)) is null) return;
        bool was = Poe2GeometryAttack.StartDistance;
        try
        {
            Poe2GeometryAttack.StartDistance = false;
            var before = FiveMinutes(id, effect, cells, follows);
            Poe2GeometryAttack.StartDistance = true;
            var after = FiveMinutes(id, effect, cells, follows);
            string line = $"{effect} from {cells}{(follows ? ", followed" : "")}: before {Text(before)}; after {Text(after)}";
            if (Environment.GetEnvironmentVariable("LE2_SHARE_REPORT") is { Length: > 0 } file) File.AppendAllText(file, line + "\n");
            Assert.True(before.GetValueOrDefault(effect) > 0, line);
            Assert.True(after.GetValueOrDefault(effect) >= before[effect] * 5 / 6.5, line);
            double Share(Dictionary<string, int> n) => (double)n[effect] / n.Values.Sum();
            Assert.True(Math.Abs(Share(after) - Share(before)) <= 0.1, line);
        }
        finally { Poe2GeometryAttack.StartDistance = was; }
    }

    static string Text(Dictionary<string, int> n) => string.Join(", ", n.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} {p.Value}"));

    // How often it began each action in 300 s; "swing" is what is none of its kit's moves.
    static Dictionary<string, int> FiveMinutes(string id, string effect, int cells, bool follows)
    {
        var monster = Slammer(id, effect, (X, Y))!.Value.Monster;
        var kit = Poe2MonsterSkills.Build(TablesPoe2.Skills(Path.Combine(Root()!, "monster-skills.json")).Find(id)!, monster with { Kit = null })!;
        var s = new InstanceSessionPoe2(Player with { GridX = X - cells, Life = 500_000_000 }, monsters: [monster with { Kit = kit }], random: new Random(1))
            { AreaPushes = false, AnimationClips = TablesPoe2.Clips(Path.Combine(Root()!, "animation-clips.json")), MonsterSkillsEnabled = true };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int step = 0; step < 6000; step++)
        {
            double t = step * 0.05;
            if (follows && step % 60 == 0 && step > 0) { var (x, y) = s.MonsterCell(0, t); s.Walk.Place(x - 4, y, t); }
            foreach (var m in s.Tick(t).Where(m => IsAction(m) && !Starts(m, InstanceSessionPoe2.MoveSkillId)))
            {
                string name = kit.Moves.FirstOrDefault(k => !k.Generic && Starts(m, k.SkillId))?.Effect ?? "swing";
                counts[name] = counts.GetValueOrDefault(name) + 1;
            }
        }
        Assert.True(s.PlayerLife > 0, "the player died");
        return counts;
    }

    /// <summary>The Hulk's second slam is the one his leap sets off: he does not pick it, the client still gets its record (five skills), and his
    /// slam with the cooldown stays a move.</summary>
    [Fact]
    public void The_slam_of_a_leaps_landing_is_not_picked()
    {
        if (Slammer(Hulk, "BrambleHulkSlam", (X, Y)) is not var (hulk, _)) return;
        MonsterKit Kit() => Poe2MonsterSkills.Build(TablesPoe2.Skills(Path.Combine(Root()!, "monster-skills.json")).Find(Hulk)!, hulk with { Kit = null })!;
        Assert.DoesNotContain(Kit().Moves, m => m.Effect == "BrambleHulkSlamTriggered");
        Assert.Contains(Kit().Moves, m => m.Effect == "BrambleHulkSlam");
        Assert.Contains(Kit().Records, r => r.Id == 0x106);
        bool was = Poe2MonsterSkills.LeapLandings;
        try
        {
            Poe2MonsterSkills.LeapLandings = false;
            Assert.Contains(Kit().Moves, m => m.Effect == "BrambleHulkSlamTriggered");
        }
        finally { Poe2MonsterSkills.LeapLandings = was; }
    }

    /// <summary>Six Hulks round a player who stands: each comes to its place and attacks, and none walks to and fro.</summary>
    [Fact]
    public void A_pack_does_not_push_itself_to_and_fro_for_its_slams()
    {
        const int count = 6;
        if (Slammer(Hulk, "BrambleHulkSlam", (X, Y)) is null) return;
        var pack = Enumerable.Range(0, count).Select(n => n * Math.PI / 6)      // half a circle, so that they crowd: 30 degrees apart
            .Select(a => Slammer(Hulk, "BrambleHulkSlam", (X + (int)Math.Round(26 * Math.Cos(a)), Y + (int)Math.Round(26 * Math.Sin(a))))!.Value).ToList();
        var s = Slams([.. pack.Select(p => p.Monster)], (X, Y));
        var (from, sign, turns) = (new double[count], new int[count], new int[count]);
        double Away(int i, double t) { var (x, y) = s.MonsterCell(i, t); return Math.Sqrt((x - X) * (x - X) + (y - Y) * (y - Y)); }
        for (int i = 0; i < count; i++) from[i] = Away(i, 0);
        int slams = 0;
        for (double t = 0; t < 20; t += 0.05)
        {
            slams += s.Tick(t).Count(m => Starts(m, pack[0].Slam));
            for (int i = 0; i < count; i++)
                if (Away(i, t) is var now && Math.Abs(now - from[i]) >= 2)      // (two cells: more than the rounding)
                {
                    int to = Math.Sign(now - from[i]);
                    if (sign[i] != 0 && to != sign[i]) turns[i]++;
                    (from[i], sign[i]) = (now, to);
                }
        }
        Assert.True(slams >= count, $"{slams} slams in 20 s");
        Assert.All(turns, n => Assert.InRange(n, 0, 1));
    }

    static bool StartsWithoutTheRule(Attack a, IEnumerable<int> tried)
    {
        Poe2GeometryAttack.StartDistance = false;
        try { return tried.Any(d => Try(a, d, false).Starts); }
        finally { Poe2GeometryAttack.StartDistance = true; }
    }

    /// <summary>The same promise for the moves without a shape (swings, shots, leaps, summons): the start-distance rule takes none of them out of a
    /// fight. What starts without it at one of four distances starts with it too.</summary>
    [Theory]
    [InParts(9)]
    public void Every_other_move_that_starts_without_the_rule_starts_with_it(int part, int parts)
    {
        if (Root() is not { } data) return;
        var lost = new SortedSet<string>(StringComparer.Ordinal);
        int measured = 0, start = 0;
        foreach (var a in InPartsAttribute.Of(All(data, shaped: false), part, parts))
        {
            measured++;
            var tried = new[] { a.Least, (a.Least + a.Most) / 2, a.Most, a.Most + 1 }.Where(d => d >= a.Least).Distinct().ToList();
            if (tried.Any(d => Try(a, d, false).Starts)) { start++; continue; }
            if (StartsWithoutTheRule(a, tried)) lost.Add($"{a.Name}[{a.Least}-{a.Most}]");
        }
        if (InPartsAttribute.Together(nameof(Every_other_move_that_starts_without_the_rule_starts_with_it), part, parts, start) is { } all) Assert.True(all[0] > 1000, $"{all[0]} start");
        Assert.True(lost.Count == 0, "no longer started at all: " + string.Join(' ', lost));
    }

    // What one use takes from a player d cells ahead until `seconds` after its start; `aside`: he is far away from the first blow on.
    static int Taken(Attack a, int d, double seconds, bool aside = false)
    {
        var s = a.At(d);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double started = double.PositiveInfinity;
        int life = s.PlayerLife;
        for (double t = 0; t < 6 || t < started + seconds && started < 6; t += 0.01)
        {
            if (t > started + seconds) break;
            if (s.Tick(t).Any(m => Starts(m, a.SkillId)) && double.IsInfinity(started)) (started, life) = (t, s.PlayerLife);
            if (aside && s.PlayerLife < life) s.Walk.Place(X - 150, Y, t);
        }
        return double.IsInfinity(started) ? 0 : life - s.PlayerLife;
    }

    // Whether it starts the attack at a player d cells ahead at all: a boss may change its stance first, which takes up to 25 s.
    static bool Begins(Attack a, int d)
    {
        var s = a.At(d);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        for (double t = 0; t < 25; t += 0.05)
            if (s.Tick(t).Any(m => Starts(m, a.SkillId))) return true;
        return false;
    }

    // What the player does after the first blow.
    public enum Then { Stays, WalksOut, Rolls, TheMonsterDies, Dies }

    // The blows of one use at a player d cells ahead until `seconds` after its start: when, and how much life. (A boss may change its stance first.)
    // `stands`: where he stands from its start on, or from `after` seconds after it.
    static List<(double At, int Life)> Blows(Attack a, int d, double seconds, Then then = Then.Stays, (int X, int Y)? stands = null, double after = 0)
    {
        var s = a.At(d);
        string effect = a.Name[(a.Name.LastIndexOf(':') + 1)..];
        var rolled = Poe2HitTypes.Physical with { Dodged = true };
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits>(), new Dictionary<string, Poe2HitTypes.Hit> { [effect] = rolled });
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double started = double.PositiveInfinity;
        int life = s.PlayerLife;
        var blows = new List<(double, int)>();
        for (double t = 0; t < 25 || started < 25; t += 0.01)
        {
            if (t > started + seconds) break;
            if (stands is { } place && t > started + after) { s.Walk.Place(place.X, place.Y, t); stands = null; }
            if (double.IsInfinity(started) && s.Tick(t).Any(m => Starts(m, a.SkillId)))
            {
                (started, life) = (t, s.PlayerLife);
                if (stands is { } from && after == 0) { s.Walk.Place(from.X, from.Y, t); stands = null; }
            }
            else if (started <= t) s.Tick(t);
            if (s.PlayerLife >= life) continue;
            if (double.IsInfinity(started)) { life = s.PlayerLife; continue; }      // (something else of it)
            blows.Add((t - started, life - s.PlayerLife));
            if (blows.Count == 1)
            {
                if (then == Then.WalksOut) s.Walk.Place(X - 250, Y + 150, t);
                if (then == Then.Rolls) { s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, X - d - 30, Y), t); Assert.True(s.Rolling(t), a.Name); }
                if (then == Then.TheMonsterDies) WornStats.SetMonsterLife(s, 0, 0);
                if (then == Then.Dies) WornStats.Set(s, "_playerLife", 1);
            }
            life = s.PlayerLife;
        }
        return blows;
    }

    /// <summary>Blows at every contact (<see cref="Poe2GeometryAttack.StrikesEach"/>): the number of contacts and the last one's time are the
    /// clip's (animation-clips.json). A player who stays takes blows of one size, never more than there are contacts, and of the breaths that do not
    /// sweep every one (`fewest` to `standing`, at the best distance it is used from: the contacts whose shape, worked out by hand from its row, holds who stands straight ahead). Who is out of it after the
    /// first takes no more, nor does he from a dead one; a roll avoids those of its window; a dead player takes none. Without the switch it is one.</summary>
    [Theory]
    [InlineData("GASharkBossBurrowedBite", 2, 1.025, 2, 2)]
    [InlineData("GAFallenGodHexblastSlam", 2, 1.313, 2, 2)]
    [InlineData("GAFallenGodHexblastSlamChaos", 2, 1.313, 2, 2)]
    // Circles of 5 + 3, each from where the clip has carried it by then: it hops 11 cells back in whole cells, the last one reached only when it is
    // gone (the bosses' rule, recorded for them, inferred here). At 11 cells one cell decides over two of the blows: 4 with Game_POE2_MONSTER_CLIP_RULE=0.
    [InlineData("GABreachEliteFallenLunarisMonsterMeleeFlurry", 6, 1.736, 2, 2)]
    [InlineData("GAGemlingBossSlipAttackLeft", 13, 1.2, 12, 12)]
    [InlineData("GAGemlingBossSlipAttackRight", 13, 1.2, 11, 11)]
    [InlineData("GAMarakethSentinelMaceBossMultiSlam", 5, 7.001, 3, 3)]
    [InlineData("GARatKingRollingSlam", 27, 2.591, 27, 27)]
    [InlineData("GSTitanBossMegaBlast", 11, 6.8, 11, 11)]                     // 90 degrees, 150 cells
    [InlineData("GSSirenBossWaterJet", 4, 1.604, 4, 4)]                       // 15 wide, 130 long, from 9 cells ahead
    [InlineData("GSGeneticsScientistFemaleCascadeBlast", 12, 5.93, 12, 12)]   // 15 wide, 160 long
    [InlineData("GSDoomBossColdVomit", 49, 12.1, 49, 49)]                     // 30 degrees, 70 cells
    [InlineData("GSBloodFeverDrunkVomit", 5, 3.25, 5, 5)]                     // 25 degrees, 22 cells
    [InlineData("GSIgnagdukFlamethrower", 32, 4.55, 1, 5)]                    // Ignagduk and Brakka play spike_cascade_left_01, one contact; Ignatia and Elvara fire_wave_01
    [InlineData("GSDoryaniHumanBossFlamethrower", 26, 1.314, 4, 5)]
    [InlineData("GSDoryaniCrabFlamethrower", 65, 2.65, 0, 6)]                 // from 30 cells round the claw on: nobody within 30
    [InlineData("GSDoryaniCrabFlamethrower90Right", 59, 2.674, 0, 0)]         // turned a quarter aside of whom it is aimed at
    [InlineData("GSDoryaniCrabFrostLaser", 64, 2.175, 14, 16)]
    [InlineData("GSDoryaniCrabFrostLaser90Left", 56, 2.375, 0, 0)]
    [InlineData("GSDoryaniCrabDiscoLazer", 169, 6.22, 16, 19)]
    [InlineData("GSChimeraWetlandsBossFireSpray", 44, 2.754, 2, 5)]
    public void Each_contact_is_a_blow_of_its_own(string effect, int contacts, double last, int fewest, int standing)
    {
        if (Root() is not { } data) return;
        var attacks = All(data, special: true).Where(a => a.Name.EndsWith(":" + effect, StringComparison.Ordinal)).ToList();
        // (Some of a boss's doubles have the attack and never start it, with or without the switch.)
        attacks = [.. attacks.Where(a => Begins(a, a.Most) || Begins(a, (a.Least + a.Most) / 2))];
        Assert.NotEmpty(attacks);
        bool was = Poe2GeometryAttack.SeveralContacts;
        double end = last + 0.6;      // (the shape grows for up to 0.3 s after its contact)
        var report = new List<string>();
        try
        {
            Poe2GeometryAttack.SeveralContacts = true;
            foreach (var a in attacks)
            {
                var at = Enumerable.Range(0, 1 + (a.Most - a.Least) / 6).Select(k => a.Least + 6 * k).Append(a.Most).Distinct()
                    .Select(d => (At: d, Blows: Blows(a, d, end))).ToList();
                report.Add($"{a.Name} {string.Join(' ', at.Select(x => $"{x.At}:{x.Blows.Count}"))} {(at.SelectMany(x => x.Blows).Select(b => b.Life).DefaultIfEmpty().Min())}");
                Assert.All(at, x => Assert.InRange(x.Blows.Count, 0, contacts));
                var (d, most) = at.MaxBy(x => x.Blows.Count);
                // (The hits of Siro and Netor come from where the slip has them, 9 cells aside at the first contact and 53 at the last: past who stands in front.)
                bool passes = a.Boss && effect.StartsWith("GAGemlingBossSlipAttack", StringComparison.Ordinal);
                Assert.True(passes ? most.Count == 0 : most.Count >= fewest && most.Count <= standing, $"{report[^1]}: not {fewest} to {standing}");
                if (most.Count < 2) continue;
                Assert.Single(most.Select(b => b.Life).Distinct());
                Assert.Single(Blows(a, d, end, Then.WalksOut));
                Assert.Single(Blows(a, d, end, Then.TheMonsterDies));
                Assert.Equal([most[0].Life, 1], Blows(a, d, end, Then.Dies).Select(b => b.Life));
                var rolling = Blows(a, d, end, Then.Rolls);
                Assert.DoesNotContain(rolling.Skip(1), b => b.At < rolling[0].At + InstanceSessionPoe2.DodgeWindow - 0.02);
                Poe2GeometryAttack.SeveralContacts = false;
                Assert.InRange(Blows(a, d, end).Count, 0, 1);
                Poe2GeometryAttack.SeveralContacts = true;
            }
        }
        finally
        {
            Poe2GeometryAttack.SeveralContacts = was;
            if (Environment.GetEnvironmentVariable("LE2_BLOWS_REPORT") is { Length: > 0 } file) File.AppendAllLines(file, report);
        }
    }

    /// <summary>Who stands still in a breath that sweeps, at three places of its arc. A boss turns only in the target updates of its clip
    /// (recorded for others, build 27491293): Ignatia's fire_wave_01 has one from 1.182 to 2.744 s, at 180 degrees a second and faster, and breathes from 3.0 to 4.55 s. Who has gone aside as
    /// it began is straight ahead of her by then, and who goes aside after it (`after`, seconds) is not followed: the breath goes its own way. The others' clips have none. `aside`: degrees
    /// from straight ahead as it begins, + to its model's +x side. The figures: the contacts whose shape (from its first point through its second, or the other way;
    /// the row's length, width and arc) holds him there, worked out apart from the server with both points and him in whole cells, as the client's direction is (0x141c353b0); a
    /// laser's rectangle starts at its cell's middle and the player's square is measured from his cell's corner (0x1419ab070), half a cell apart.</summary>
    [Theory]
    [InlineData("GSDoryaniCrabDiscoLazer", 6.22, 40, "0:17-17 60:21-21 120:31-31")]
    [InlineData("Ignatia, the Flame-Sworn:GSIgnagdukFlamethrower", 4.55, 20, "-20:4-4 0:3-3 20:4-4")]
    [InlineData("Ignatia, the Flame-Sworn:GSIgnagdukFlamethrower", 4.55, 20, "-20:4-4 0:3-3 20:5-5", 2.8)]
    [InlineData("GSDoryaniHumanBossFlamethrower", 1.314, 20, "-20:6-6 0:5-5 60:4-4")]
    [InlineData("GSDoryaniCrabFlamethrower", 2.65, 60, "-20:10-10 0:7-7 20:3-3")]
    [InlineData("GSDoryaniCrabFlamethrower90Right", 2.674, 60, "-120:23-23 -80:4-4 0:0-0")]
    [InlineData("GSDoryaniCrabFrostLaser", 2.175, 60, "-20:19-19 0:16-16 20:10-10")]
    [InlineData("GSDoryaniCrabFrostLaser90Left", 2.375, 40, "60:19-19 80:18-18 120:11-11")]
    [InlineData("GSChimeraWetlandsBossFireSpray", 2.754, 40, "-40:5-5 -20:5-5 20:0-0")]
    public void A_sweeping_breath_takes_who_stands_in_it_as_often_as_it_passes(string effect, double last, int cells, string places, double after = 0)
    {
        if (Root() is not { } data) return;
        bool was = Poe2GeometryAttack.SeveralContacts;
        var report = new List<string>();
        try
        {
            Poe2GeometryAttack.SeveralContacts = true;
            var a = All(data, special: true).First(a => (":" + a.Name).EndsWith(":" + effect, StringComparison.Ordinal) && Begins(a, a.Most));
            foreach (string place in places.Split(' '))
            {
                double aside = int.Parse(place.Split(':')[0]) * Math.PI / 180;
                // (It faces -x, towards the player it is aimed at; its model's +x side is then -y.)
                var at = (X - (int)Math.Round(cells * Math.Cos(aside)), Y - (int)Math.Round(cells * Math.Sin(aside)));
                int blows = Blows(a, a.Most, last + 0.6, stands: at, after: after).Count;
                report.Add($"{a.Name} {cells} cells {place}: {blows}");
            }
            Assert.All(report.Zip(places.Split(' ')), x =>
            {
                var range = x.Second.Split(':')[1].Split('-').Select(int.Parse).ToArray();
                Assert.True(int.Parse(x.First[(x.First.LastIndexOf(' ') + 1)..]) is int n && n >= range[0] && n <= range[1], x.First);
            });
        }
        finally
        {
            Poe2GeometryAttack.SeveralContacts = was;
            if (Environment.GetEnvironmentVariable("LE2_BLOWS_REPORT") is { Length: > 0 } file) File.AppendAllLines(file, report);
        }
    }

    /// <summary>The 169 contacts of the disco laser cost the server a small part of the 6.2 seconds they last.</summary>
    [Fact]
    public void The_laser_of_169_contacts_is_no_load()
    {
        if (Root() is not { } data) return;
        var laser = All(data).First(a => a.Name.EndsWith(":GSDoryaniCrabDiscoLazer", StringComparison.Ordinal));
        Blows(laser, 40, 6.3);      // (warm)
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int blows = Blows(laser, 40, 6.3).Count;
        clock.Stop();
        if (Environment.GetEnvironmentVariable("LE2_BLOWS_REPORT") is { Length: > 0 } file) File.AppendAllLines(file, [$"laser: {blows} blows, {clock.ElapsedMilliseconds} ms"]);
        Assert.True(clock.ElapsedMilliseconds < 1500, $"{clock.ElapsedMilliseconds} ms");
    }

    /// <summary>The Hulk's leap sets his second slam off as he lands: 125 % of his 1000 is 1250 more than the leap takes by itself.</summary>
    [Fact]
    public void A_Hulks_leap_slams_where_it_lands()
    {
        if (Root() is null) return;
        int Leap(bool landings)
        {
            bool was = Poe2MonsterSkills.LeapLandings;
            try
            {
                Poe2MonsterSkills.LeapLandings = landings;
                var (hulk, leap) = Slammer(Hulk, "BrambleHulkSlamLeap", (X, Y))!.Value;
                return Taken(new("leap", leap, 0, 0, 0, d => Slams([hulk], (X - d, Y))), 25, 1.1);
            }
            finally { Poe2MonsterSkills.LeapLandings = was; }
        }
        Assert.Equal(Leap(false) + 1250, Leap(true));
    }

    // Two parts of another action (Jamanra's second beam, Tavakai's sunder) that name no animation. The clip their class asks for has no
    // contact event and carries the boss on, so that a shape at his own cell begins past who stays. Only All() starts them as moves of
    // their own; No_boss_starts_a_part_that_begins_past_who_stays keeps it so.
    static readonly string[] PartsPastWhoStays = ["GSPerennialKingBigBeamIntro", "GSKaruiCaptainBossJadeSunderWave"];

    // The bosses' shapes that take nobody who stays where he is, from no distance: rings round the player or the boss with a safe middle
    // (Aurelian's donuts, the Beast's blasts, the slams of the Frozen One's kind, the shock waves after a first slam), and three placed by
    // something else than the aim (Fissure, Blood Slammer, the King's ritual). They start as they did before the rule.
    static readonly string[] HitsNobodyWhoStays =
    [
        "GAGemlingBossSlipAttackLeft", "GAGemlingBossSlipAttackRight",     // Siro: past him, see above
        "GAFallenKnightShieldCatch",                                       // It That Was Tul: his clip runs 38 cells through who stands there, and strikes on from its end
        "ExecutionerGATriggered2", "ExecutionerGATriggered3", "GAArchitectBossBloodSlammerSlam", "GAArenaBeastBossFissureDamage",
        "GAFrozenOneCascadeSlam", "GATwilightOrderGuardBossAxeShockwave2", "GATwilightOrderGuardBossAxeShockwave3", "GAWhirlingBladeTickDamageWide",
        "GSBreachHandMageEnergyEruption", "GSCorruptionProcessorChaosSlam", "GSCorruptionProcessorChaosSlamReverse",
        "GSTheBeastPhase2ManifestCorruptionColdBlast", "GSTheBeastPhase2ManifestCorruptionLightningBlast", "GSTwilightOverlordDonutSlam",
        "GSTwilightOverlordLightningDonut", "GSVoodooKingRitual",
        .. PartsPastWhoStays,
    ];

    [Fact]
    public void No_boss_starts_a_part_that_begins_past_who_stays()
    {
        if (Root() is not { } data) return;
        var late = TablesPoe2.Late(Path.Combine(data, "bosses-late.json"));
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var bosses = TablesPoe2.Bosses(Path.Combine(data, "bosses.json"));
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (string id in File.Exists(Path.Combine(data, file)) ? TablesPoe2.Varieties(Path.Combine(data, file)).Keys : [])
            {
                if (bosses.Find(id) is not { } boss || !boss.Skills.Any(s => PartsPastWhoStays.Contains(s.Id))) continue;
                found.UnionWith(boss.Skills.Select(s => s.Id).Intersect(PartsPastWhoStays));
                BossScriptPoe2?[] scripts = [InstanceSessionPoe2.BossScripts.Find(id), BossScriptPoe2.FromData(boss),
                    late.TryGetValue(id, out var record) ? InstanceSessionPoe2.LateScript(record, levels) : null];
                Assert.All(scripts.OfType<BossScriptPoe2>().SelectMany(s => s.Phases).SelectMany(p => p.Moves),
                    m => Assert.DoesNotContain(m.Effect, PartsPastWhoStays));
            }
        Assert.Equal(PartsPastWhoStays.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InParts(26)]
    public void Every_shaped_attack_starts_where_it_reaches_and_one_step_farther_does_not(int part, int parts)
    {
        if (Root() is not { } data) return;
        var (never, misses, hole, stuck) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal),
            new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        var (far, lost, nobody) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        int measured = 0;
        string? file = Environment.GetEnvironmentVariable("LE2_START_REPORT") is { Length: > 0 } named ? named : null;
        if (file is not null && part > 0) return;        // the first part writes the whole
        foreach (var a in InPartsAttribute.Of(All(data), part, parts, whole: file is not null))
        {
            measured++;
            var tried = !a.Boss ? Enumerable.Range(a.Least, Math.Max(1, a.Most - a.Least + 4)) : new[] { a.Least, (a.Least + a.Most) / 2, a.Most, a.Most + 1 }.Where(d => d >= a.Least).Distinct();
            var starts = tried.Select(d => (At: d, Try: Try(a, d, false))).Where(x => x.Try.Starts).ToList();
            // (A boss that starts it from none of the four may do so from between them: a ring reaches a few cells only.)
            bool? without = null;                        // both ask for it below, and the fight has no dice: played once
            if (a.Boss && starts.Count == 0 && (without = StartsWithoutTheRule(a, tried)) == true)
                starts = [.. Enumerable.Range(a.Least, Math.Max(1, a.Most - a.Least + 1)).Except(tried).Select(d => (At: d, Try: Try(a, d, false))).Where(x => x.Try.Starts)];
            var from = starts.Select(x => x.At).ToList();
            if (a.Bounded) far.UnionWith(starts.Where(x => x.Try.Aimed > a.Client).Select(x => FormattableString.Invariant($"{a.Name}@{x.At}:aimed {x.Try.Aimed:0.0}>{a.Client}")));
            if (a.Bounded) far.UnionWith(starts.Where(x => x.Try.From > a.Stands).Select(x => FormattableString.Invariant($"{a.Name}@{x.At}:{x.Try.From:0.0}>{a.Stands}")));
            if (from.Count == 0)
            {
                never.Add($"{a.Name}[{a.Least}-{a.Most}]");
                // A part that another action sets off, or a boss still in its intro: then it does not start without the rule either.
                if (without ?? StartsWithoutTheRule(a, tried)) lost.Add($"{a.Name}[{a.Least}-{a.Most}]");
                continue;
            }
            // (A shape that takes nobody who stays, from no distance at all: a ring with the player in its safe middle.)
            var hits = new Dictionary<int, bool>();
            bool Hits(int d) => hits.TryGetValue(d, out bool known) ? known : hits[d] = Try(a, d, true).Hits;
            if (from.All(d => !Hits(d))) nobody.Add(a.Name);
            else foreach (int d in new[] { from[0], from[^1] }.Distinct())
                if (!Hits(d)) misses.Add($"{a.Name}@{d}");
            if (from[0] > a.Least) hole.Add($"{a.Name}[{a.Least}<{from[0]}-{from[^1]}/{a.Most}]");
            if (from[^1] < (int)a.Within) stuck.Add($"{a.Name}[{from[^1]}<{(int)a.Within}/{a.Most}]");
        }
        // The pale crawler's explosion (13 cells) went off only from beyond its swing's reach, also 13, where it hit nobody; now it only swings.
        lost.RemoveWhere(x => x.StartsWith("PaleCrawler_:GSPaleCrawlerExplode", StringComparison.Ordinal));
        // The head bomb's beam ends at 6 cells and the bodies touch at 8: it never started; where they touch its shape takes nobody.
        lost.RemoveWhere(x => x.StartsWith("HeadBombDoryanisDream:EASHeadBombBeam", StringComparison.Ordinal));
        string report = ($"{measured} measured\nNOBODY {nobody.Count}: {string.Join(' ', nobody)}\nNEVER {never.Count}: {string.Join(' ', never)}\nMISSES {misses.Count}: {string.Join(' ', misses)}\nLOST {lost.Count}: {string.Join(' ', lost)}\nFAR {far.Count}: {string.Join(' ', far)}\nHOLE {hole.Count}: {string.Join(' ', hole)}\nSHORT {stuck.Count}: {string.Join(' ', stuck)}");
        if (file is not null) File.WriteAllText(file, report);
        // (Without the attacks the client has no animation for, which nobody starts: Poe2ActionStart.)
        if ((file is not null ? [measured] : InPartsAttribute.Together(nameof(Every_shaped_attack_starts_where_it_reaches_and_one_step_farther_does_not), part, parts, measured)) is { } all)
            Assert.True(all[0] > 900, $"{all[0]} measured");
        Assert.True(misses.Count == 0, "started, and does not hit who stays: " + string.Join(' ', misses));
        Assert.True(far.Count == 0, "started from farther than the client does: " + string.Join(' ', far));
        Assert.All(nobody, x => Assert.Contains(x.Split(':')[^1], HitsNobodyWhoStays));
        Assert.True(lost.Count == 0, "no longer started at all: " + string.Join(' ', lost));
    }
}
