using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Protocol.Login;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The King in the Mists against the one recording of his fight on the official server (28 Dec 2026, 1.0.1).</summary>
[Collection(SharedState.Name)]
public class KingRecordedPoe2Tests : IDisposable
{
    readonly bool _before = KingRecordedPoe2.Enabled;
    public KingRecordedPoe2Tests() => KingRecordedPoe2.Enabled = true;
    public void Dispose() => KingRecordedPoe2.Enabled = _before;

    const BindingFlags Inner = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string King = Act1BossScripts.KingInTheMists, Tree = Act1BossScripts.KingInTheMistsTreant;

    sealed record Sent(double At, int Id, uint Object, string? Skill, byte[] Bytes);

    static string? Data()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    static BossScriptPoe2 Script(string id) => Act1BossScripts.All.First(a => a.Keys.Contains(id)).Script;

    // His fight on open ground, she `cells` from where he starts. `each` runs before every tick.
    static (InstanceSessionPoe2 S, List<Sent> All)? Fight(double seconds, int cells = 20, Action<InstanceSessionPoe2, double, Action<double>>? each = null, bool ground = true, bool asleep = false)
    {
        if (Data() is not { } data) return null;
        string In(string file) => Path.Combine(data, file);
        var (table, kinds) = (TablesPoe2.Bosses(In("bosses.json")), TablesPoe2.Varieties(In("monster-varieties.json")));
        var level = new Poe2Monsters.LevelStats(11, 100, 10, 10, 10, 10, 10);
        Poe2Monster Made(string id, bool dormant)
        {
            var kind = kinds[id];
            var attack = new Poe2Monsters.Attack(10, 10, 1000, kind.MaximumAttackDistance, 1, 1);
            return new(id, 1, 11, new MonsterObjectPoe2(400, 400, 3567, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "light", "disable_life_bar", "first_aggro", "dead", "emerge"], Skills: table.Find(id) is { } b ? Poe2Bosses.SkillsFor(b, 11, attack) : null),
                kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, level, attack) { Dormant = dormant };
        }
        var monsters = new List<Poe2Monster> { Made(King, asleep), Made(Tree, true) };
        if (kinds.ContainsKey(Act1BossScripts.KingEffigy)) monsters.AddRange([Made(Act1BossScripts.KingEffigy, true), Made(Act1BossScripts.KingEffigy, true)]);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - cells, GridY: 400, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(7))
            { AnimationClips = TablesPoe2.Clips(In("animation-clips.json")), Buffs = File.Exists(In("buffs.json")) ? Poe2Buffs.Load(In("buffs.json")) : Poe2Buffs.Empty, BossTable = table, MonsterSkillsEnabled = true, VoiceLines = Poe2VoiceLines.Empty, GroundEffectsEnabled = ground, GroundObjects = ground };
        s.OverrideBoss(King, Script(King) with { Intro = Script(King).Intro! with { TriggerCells = 1000 }, Arena = null });
        s.OverrideBoss(Tree, Script(Tree) with { Arena = null });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var life = (Array)typeof(InstanceSessionPoe2).GetField("_monsterLife", Inner)!.GetValue(s)!;
        object state = ((System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_bosses", Inner)!.GetValue(s)!)[0]!;
        void Life(double share)
        {
            life.SetValue(Convert.ChangeType((int)(3567 * share), life.GetType().GetElementType()!), 0);
            if (share <= 0.25) state.GetType().GetField("PendingPhase", Inner)!.SetValue(state, 1);
        }
        var all = new List<Sent>();
        for (double t = 0; t < seconds; t += 0.02)
        {
            each?.Invoke(s, t, Life);
            foreach (var m in s.Tick(t))
            {
                if (m.Length < 6) continue;
                int id = BinaryPrimitives.ReadUInt16BigEndian(m);
                uint who = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
                string? skill = null;
                var boss = who == s.MonsterId(0) ? table.Find(King) : who == s.MonsterId(1) ? table.Find(Tree) : null;
                if (boss is not null && id is InstanceSkillsPoe2.ActionStartedId or InstanceSkillsPoe2.TriggeredActionId)
                {
                    int at = id == InstanceSkillsPoe2.TriggeredActionId ? 13 : m.Length - 7;
                    int k = (int)(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at)) - ActorSkillsPoe2.FirstSkillId);
                    if (k >= 0 && k < boss.Skills.Count) skill = boss.Skills[k].Id;
                }
                all.Add(new(t, id, who, skill, m));
            }
        }
        return (s, all);
    }

    static string Told(IEnumerable<Sent> all) => string.Join("\n", all.Where(m => m.Skill is not null).Select(m => $"{m.At:0.00} {m.Id:x} {m.Skill}"));
    static List<Sent> Acts(IEnumerable<Sent> all) => [.. all.Where(m => m.Id == InstanceSkillsPoe2.ActionStartedId && m.Skill is not null and not "CTS1BossFightStart")];
    static List<Sent> Parts(IEnumerable<Sent> all, string skill) => [.. all.Where(m => m.Id == InstanceSkillsPoe2.TriggeredActionId && m.Skill == skill)];

    [Fact]
    public void He_uses_his_moves_in_the_recorded_order()
    {
        if (Fight(36) is not { } f) return;
        var acts = Acts(f.All).Select(a => a.Skill!).ToList();
        var order = Script(King).Phases[0].Order;
        Assert.True(acts.Count >= 10, Told(f.All));
        Assert.True(order.Take(10).SequenceEqual(acts.Take(10)), Told(f.All));
    }

    [Fact]
    public void Blood_comes_every_five_seconds_half_a_second_after_the_beam()
    {
        if (Fight(24) is not { } f) return;
        var pools = Parts(f.All, "CGEVoodooKing2CorrptedBloodDegen").Select(p => p.At).ToList();
        uint beamType = InstanceEntities.ObjectTypeHash(ServerBeamPoe2.TypePath);
        var beams = f.All.Where(m => m.Id == 0x2f7 && m.Bytes.Length > 40 && Convert.ToHexString(m.Bytes).Contains(beamType.ToString("X8"))).Select(m => m.At).ToList();
        Assert.True(pools.Count >= 4, Told(f.All));
        for (int k = 1; k < pools.Count; k++) Assert.InRange(pools[k] - pools[k - 1], 4.95, 5.05);
        Assert.True(beams.Count >= pools.Count);
        for (int k = 0; k < pools.Count; k++) Assert.InRange(pools[k] - beams[k], 0.45, 0.55);
    }

    // Recorded: his creation at 5134.025, the tapering buff at 5134.671 with the end of the start clip; nothing of it with the start action.
    [Fact]
    public void His_start_has_its_clip_before_the_tapering_buff_and_the_life_bar()
    {
        if (Fight(3) is not { } f || !File.Exists(Path.Combine(Data()!, "buffs.json"))) return;
        uint king = f.S.MonsterId(0);
        var start = f.All.First(m => m.Id == 0x1c8 && m.Object == king);
        var taper = Assert.Single(f.All, m => m.Id == 0x1eb && m.Object == king && m.Bytes.AsSpan().IndexOf(new byte[] { 0x0b, 0xa4 }) >= 0);
        Assert.InRange(taper.At - start.At, 0.63, 0.7);
        Assert.InRange(f.All.Where(m => m.Id == 0x1c8 && m.Object == king).ElementAt(1).At - start.At, 0.6, 0.7);
    }

    // His .ot draws him only with emerge 1: he has it as he is created, asleep in the level or not, and it is never told later.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void He_is_created_drawn_and_his_light_comes_as_the_start_clip_ends(bool asleep)
    {
        if (Fight(3, asleep: asleep) is not { } f) return;
        object boss = ((System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_bosses", Inner)!.GetValue(f.S)!)[0]!;
        var initial = (MonsterObjectPoe2)boss.GetType().GetField("Initial")!.GetValue(boss)!;
        Assert.Equal(1, initial.State("emerge"));
        Assert.Equal(0, initial.State("light"));
        var now = (MonsterObjectPoe2)boss.GetType().GetField("Object")!.GetValue(boss)!;
        Assert.Equal((1, 1, 1), (now.State("emerge"), now.State("light"), now.State("boss_life_bar")));
        Assert.Contains(f.All, m => m.Id == 0x1c8 && m.Object == f.S.MonsterId(0));
    }

    [Fact]
    public void The_change_waits_for_his_action_and_the_tree_acts_when_he_has_gone()
    {
        bool hurt = false;
        double at = 0;
        if (Fight(34, each: (_, t, life) => { if (!hurt && t >= 5.5) { hurt = true; at = t; life(0.25); } }) is not { } f) return;
        var acts = Acts(f.All);
        var change = Assert.Single(acts, a => a.Skill == "EASVoodooKingBecomeATree");
        var before = acts.Last(a => a.At < change.At);
        // Nothing begins between the threshold and the change, and the action before it has its time.
        Assert.True(before.At <= at, Told(f.All));
        Assert.True(change.At - before.At > 1.0, $"{before.Skill} {before.At} cut at {change.At}");
        uint king = f.S.MonsterId(0), tree = f.S.MonsterId(1);
        var made = Assert.Single(f.All, m => m.Id == 0x2f7 && m.Object == tree);
        Assert.Equal(change.At, made.At, 2);
        var gone = Assert.Single(f.All, m => m.Id == 0x2fa && m.Object == king);
        Assert.InRange(gone.At - change.At, 10.4, 10.52);
        var first = acts.First(a => a.Object == tree && a.Skill?.StartsWith("GA") == true);
        // The client showed a grown tree that stood still: it has to be told to rise, from its creation on, and its slam follows the rise at once.
        var rise = f.All.First(m => m.Id == 0x1c8 && m.Object == tree);
        Assert.Equal(made.At, rise.At, 2);
        Assert.NotSame(first, rise);
        Assert.InRange(first.At - change.At, 10.45, 10.65);
        Assert.Equal("GAVoodooKingVineSlam", first.Skill);
        Assert.NotEmpty(Parts(f.All, "GTVoodooKingSwarmPulse"));
    }

    // Two rests of the tree in the recording, both walks to her: 9 cells before a slam, 24 before a shot.
    [Fact]
    public void The_tree_walks_to_her_for_its_slam_and_its_shots()
    {
        bool hurt = false;
        if (Fight(45, 60, (_, t, life) => { if (!hurt && t >= 1) { hurt = true; life(0.25); } }) is not { } f) return;
        uint tree = f.S.MonsterId(1);
        var acts = Acts(f.All).Where(a => a.Object == tree).ToList();
        Assert.Equal("GAVoodooKingVineSlam", acts[0].Skill);
        Assert.Contains(acts, a => a.Skill == "MPSVoodooKing3SpellProjectile");
        var walk = f.All.First(m => m.Id == InstanceMovementPoe2.DirectionMoveEchoId && m.Object == tree && m.At < acts[0].At);
        // 60 cells less the 12 he came nearer in his first cascade, to 28: 20 cells at 18 a second.
        Assert.InRange(acts[0].At - walk.At, 20 / 18.0 - 0.1, 20 / 18.0 + 0.15);
        Assert.InRange(Math.Abs(f.S.MonsterCell(1, 45).X - 340), 20, 28);
        // From there on it has no rest: one action begins as the one before it ends.
        Assert.All(acts.Skip(1).Zip(acts.Skip(2)), p => Assert.InRange(p.Second.At - p.First.At, 1.5, 4.9));
        // Without it the slam is left out as long as she stays away.
        InstanceSessionPoe2.WalksToMoves = hurt = false;
        try
        {
            f = Fight(45, 60, (_, t, life) => { if (!hurt && t >= 1) { hurt = true; life(0.25); } })!.Value;
            Assert.DoesNotContain(f.All, m => m.Object == tree && m.Skill == "GAVoodooKingVineSlam");
        }
        finally { InstanceSessionPoe2.WalksToMoves = true; }
    }

    static byte[] Move(int dx, int dy, (int X, int Y) cell)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { dx, dy, cell.X, cell.Y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_hex_imprisons_her_only_when_she_moves(bool moves)
    {
        bool held = false;
        int step = 0;
        if (Fight(34, each: (s, t, _) =>
        {
            held |= s.PlayerImprisoned(t);
            // Her own steps, back and forth.
            if (moves && ++step % 50 == 0 && !s.PlayerImprisoned(t)) s.Handle(Move(step / 50 % 2 == 0 ? 1 : -1, 0, s.Walk.Cell(t)), t);
        }) is not { } f) return;
        Assert.Contains(Acts(f.All), a => a.Skill == "EASVoodooKingHexNoMovementAllowed");
        Assert.True(moves == held, $"held {held}\n{Told(f.All)}");
        Assert.Equal(moves, Parts(f.All, "VoodooKingPunishment").Count > 0);
    }

    // His Punishment in the middle of her roll: the roll stands for the 3 s and its rest comes after them (the real client, 29 Dec, 1.0.1: three rolls).
    [Fact]
    public void The_hex_holds_her_roll_and_the_rest_comes_after_it()
    {
        double began = -1, last = -1, marked = -1;
        (int X, int Y) held = default, after = default;
        var moved = new List<(double At, (int X, int Y) Cell)>();
        bool rolling = false, rolled = false;
        if (Fight(12, each: (s, t, _) =>
        {
            if (began < 0 && s.PlayerImprisoned(t)) { (began, held, rolling) = (t, s.Walk.Cell(t), s.Rolling(t)); }
            if (began >= 0)
            {
                if (s.PlayerImprisoned(t)) moved.Add((t, s.Walk.Cell(t)));
                else if (s.Rolling(t)) (last, after) = (t, s.Walk.Cell(t));
                return;
            }
            if (marked < 0 && t >= 4) { marked = t; WornStats.Call(s, "MarkForPunishment", 0, (1, 1), t); }
            if (rolled || marked < 0 || t < marked + InstanceSessionPoe2.PunishmentLooksAfter - 0.3) return;
            rolled = true;
            s.Handle(Convert.FromHexString("01A500000001030400FF000000001000000007"), t);
        }) is not { } f) return;
        Assert.True(began > 0 && rolling, $"began {began} rolling {rolling}");
        Assert.All(moved, m => Assert.InRange(Math.Max(Math.Abs(m.Cell.X - held.X), Math.Abs(m.Cell.Y - held.Y)), 0, 1));
        Assert.True(last > began + InstanceSessionPoe2.ImprisonedSeconds, $"no rest of the roll after {began}");
        Assert.True(Math.Abs(after.X - held.X) + Math.Abs(after.Y - held.Y) > 3, $"{held} {after}");
    }

    [Fact]
    public void A_cascade_is_five_bursts_from_where_he_strikes()
    {
        if (Fight(4) is not { } f) return;
        var small = Parts(f.All, "GAVoodooKingVineCascadeSmall");
        var big = Assert.Single(Parts(f.All, "GAVoodooKingVineCascadeBig"));
        Assert.Equal(4, small.Count);
        Assert.InRange(big.At - small[0].At, 0.36, 0.44);
        foreach (var part in small) Assert.Equal(0x2281, BinaryPrimitives.ReadUInt16BigEndian(part.Bytes.AsSpan(19)));
    }

    // Recorded once, 28 Dec, 1.0.1: the ball hangs where she stood at the order (9 cells from him), takes her cell 3.109 s after it, leaves at 3.217 s and was there after
    // 1.5 s, 43.4 cells off. Our client, 29 Dec: with her 53 cells away it hangs 32 from him, and flies 20.2 cells in 1.08 s; chilled in between it leaves later. It leaves five spore pods within 0.5 s, which burst 13.4 to 14.2 s after they were made.
    [Fact]
    public void The_bug_bomb_lands_where_she_was_at_three_seconds_and_leaves_five_pods()
    {
        if (BombFight(double.PositiveInfinity) is not { } ordered) return;
        BombFight(ordered + 0.1);   // the same fight, but she walks from then on
    }

    [Fact]
    public void The_bug_bomb_hangs_no_farther_than_his_clip_throws_it()
    {
        if (BombFight(double.PositiveInfinity) is not { } ordered) return;
        BombFight(double.PositiveInfinity, farFrom: ordered - 0.1);
    }

    [Fact]
    public void The_bug_bomb_waits_for_a_clip_slowed_in_the_middle()
    {
        if (BombFight(double.PositiveInfinity) is not { } ordered) return;
        BombFight(double.PositiveInfinity, slowedFrom: ordered + 1.85);
    }

    [Fact]
    public void The_flight_of_the_bomb_is_that_of_both_known()
    {
        Assert.InRange(Act1BossScripts.BombFlight(43.4), 1.46, 1.54);
        Assert.InRange(Act1BossScripts.BombFlight(20.2), 1.05, 1.12);
    }

    // When the tree ordered the bomb.
    static double? BombFight(double walksFrom, double farFrom = double.PositiveInfinity, double slowedFrom = double.PositiveInfinity)
    {
        bool hurt = false, moves = !double.IsInfinity(walksFrom);
        int step = 0;
        double pace = 1;
        bool put = false;
        var places = new List<(double At, (int X, int Y) Cell)>();
        var trees = new List<(double At, (int X, int Y) Cell)>();
        var cellOf = typeof(InstanceSessionPoe2).GetMethod("MonsterCell", Inner, [typeof(int), typeof(double)])!;
        if (Fight(52, each: (s, t, life) =>
        {
            if (t >= farFrom && !put)
            {
                put = true;
                var stands = ((int X, int Y))cellOf.Invoke(s, [1, t])!;
                s.Walk.Place(stands.X - 53, stands.Y, t);
            }
            if (t >= slowedFrom) { ((Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_heartOfIce", Inner)!.GetValue(s)!)[1] = 0.5; pace = s.MonsterActionSpeed(1, t); }
            trees.Add((t, ((int, int))cellOf.Invoke(s, [1, t])!));
            if (!hurt && t >= 1) { hurt = true; life(0.25); }
            if (t >= walksFrom && step++ % 50 == 0) s.Handle(Move(0, 1, s.Walk.Cell(t)), t);
            places.Add((t, s.Walk.Cell(t)));
        }) is not { } f) return null;
        (int X, int Y) Her(double t) => places.MinBy(p => Math.Abs(p.At - t)).Cell;
        var bomb = Acts(f.All).First(a => a.Skill == "GPSVoodooKingBugBomb");
        var lands = Parts(f.All, "GSVoodooKingBugBombImpact")[0];
        var (from, to) = (Her(bomb.At), Her(bomb.At + 3.109));
        var tree = trees.MinBy(p => Math.Abs(p.At - bomb.At)).Cell;
        static double Between((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        if (put) Assert.True(Between(tree, from) > 40, $"{Between(tree, from)} cells from the tree");
        double thrown = Math.Min(1, 31.9 / Between(tree, from));
        double far = Between(((int)Math.Round(tree.X + (from.X - tree.X) * thrown), (int)Math.Round(tree.Y + (from.Y - tree.Y) * thrown)), to);
        if (moves) Assert.True(far > 10, $"{far} cells");
        double leaves = 3.217;
        if (bomb.At + leaves > slowedFrom)
        {
            Assert.InRange(pace, 0.3, 0.95);
            double before = slowedFrom - bomb.At;
            leaves = before + (leaves - before) / pace;
        }
        double due = leaves + Math.Sqrt(far * far + 34.7 * 34.7) / 36.8;
        Assert.InRange(lands.At - bomb.At, due - 0.12, due + 0.12);
        var pods = Parts(f.All, "SOVoodooKingExplodingPod").Where(p => p.At < lands.At + 2).ToList();
        Assert.Equal(5, pods.Count);
        Assert.InRange(pods[0].At - lands.At, 0.13, 0.25);
        Assert.InRange(pods[^1].At - lands.At, 0.36, 0.5);
        var born = f.All.Where(m => m.Id == 0x2f7 && m.At >= lands.At && m.At < lands.At + 0.6 && m.Object != f.S.PlayerId).ToList();
        // The pods are all of one type (the four bytes after the creation's head); something else may be born in the same moment.
        static string Type(Sent m) => Convert.ToHexString(m.Bytes.AsSpan(13, 4));
        var made = born.Where(m => Type(m) == Type(born[0])).ToList();
        Assert.True(made.Count == 5, $"{made.Count} pods of {string.Join(", ", born.Select(m => $"{Type(m)} {m.At - lands.At:0.00}"))}");
        var bursts = Parts(f.All, "GSVoodooKingSporeExplode").Where(p => p.At < lands.At + 16).ToList();
        Assert.Equal(5, bursts.Count);
        Assert.InRange(bursts[0].At - pods[0].At, 13.3, 14.8);
        return bomb.At;
    }

    [Fact]
    public void A_part_carries_the_official_flags_and_an_empty_block()
    {
        var with = InstanceSkillsPoe2.TriggeredAction(7, 0x40000010, 3, 10, 20, 0x81, block: true);
        var without = InstanceSkillsPoe2.TriggeredAction(7, 0x40000010, 3, 10, 20, 0x81);
        Assert.Equal(0x281, BinaryPrimitives.ReadUInt16BigEndian(with.AsSpan(19)));
        Assert.Equal(0x81, BinaryPrimitives.ReadUInt16BigEndian(without.AsSpan(19)));
        Assert.Equal(without.Length + 2, with.Length);
    }
}
