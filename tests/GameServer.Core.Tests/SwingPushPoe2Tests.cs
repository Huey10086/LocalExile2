using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A monster's swing takes along whom it has struck (Poe2SwingPush, push_targets of its damage pattern), with the real monsters and clips. The courses are
/// those of the player's client in films of our own server, 29 Dec 2026, 1.0.1, which the server knew nothing of: she stood, the blow hit, and in 0.1 s she was there.</summary>
[Collection(SharedState.Name)]
public sealed class SwingPushPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras, _push = Poe2SwingPush.Enabled;
    public SwingPushPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => (MonsterObjectPoe2.AllowNoDataExtras, Poe2SwingPush.Enabled) = (_extras, _push);

    const string Hulk = "Metadata/Monsters/BrambleHulk/BrambleHulk1", Miller = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss", RustKing = "TheRustKingBoss";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
        new[] { "monster-varieties.json", "monster-varieties-later.json" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table(f))).DistinctBy(v => v.Key).ToDictionary());
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);
    static bool Ready => SkillsWestWorldPoe2.Ready;

    static Poe2Monsters.Variety Of(string id) => Varieties.Value.TryGetValue(id, out var v) ? v : Varieties.Value.First(x => x.Key.EndsWith("/" + id, StringComparison.Ordinal)).Value;
    static Poe2AnimationClips.Pattern[] Patterns(Poe2Monsters.Variety v, string clip) => Clips.Value.PatternsOf(v.Id, clip);

    // His cell, the cell he aimed at, hers, and the cell her client had her in afterwards. Her own cell within the cell is not known to the rule, which hits the
    // Hulk's four by 0, 1, 1 and 2.8 cells; without it the server had her some ten cells away. (Bosses take five steps at most.)
    [Theory]
    [InlineData(Hulk, "attack_01", "Left", 492, 1522, 494, 1536, 494, 1536, 485, 1530)]
    [InlineData(Hulk, "attack_01", "Left", 458, 1556, 458, 1571, 459, 1571, 450, 1566)]
    [InlineData(Hulk, "attack_02", "Right", 904, 1109, 918, 1109, 918, 1109, 915, 1101)]
    [InlineData(Hulk, "attack_02", "Right", 1047, 1060, 1058, 1053, 1057, 1054, 1050, 1050)]
    [InlineData(Miller, "attack_02", "Right", 1198, 1189, 1212, 1185, 1211, 1185, 1209, 1181)]
    [InlineData(RustKing, "combo_01", "Right", 259, 793, 246, 792, 247, 792, 246, 797)]
    [InlineData(RustKing, "attack_01", "Right", 258, 793, 246, 792, 246, 797, 249, 802)]
    // Recorded on the official server, 28 Dec, 1.0.1 (she aimed or walked slowly at the time).
    [InlineData(RustKing, "attack_01", "Right", 1198, 1088, 1212, 1079, 1213, 1085, 1212, 1080)]
    [InlineData(RustKing, "attack_02", "Left", 1198, 1088, 1212, 1087, 1212, 1094, 1209, 1099)]
    [InlineData(Miller, "attack_03", "Left", 1209, 513, 1221, 513, 1213, 525, 1207, 529)]
    // 27 Dec: she stood; his combo's second sweep. (The first took her two steps along the rule's way, of the five it has: not explained.)
    [InlineData(RustKing, "combo_01", "Right", 615, 660, 625, 666, 622, 669, 626, 665)]
    public void A_swing_puts_her_where_her_client_had_her(string id, string clip, string direction, int x, int y, int aimX, int aimY, int herX, int herY, int endX, int endY)
    {
        if (!Ready) return;
        var v = Of(id);
        var p = Patterns(v, clip).First(q => q.Push is not null && q.Direction == direction);
        var facing = Poe2AnimationClock.SwingFacing((aimX - x, aimY - y), v.MaximumAttackDistance);
        var course = Poe2SwingPush.Course(p, (herX, herY), (x, y), facing, Poe2ClientReach.Player.Size, 1, new(v.ModelSizeMultiplier / 100.0, v.Body.Size, Poe2ClientReach.Player),
            Poe2SwingPush.Limit(p), (_, _) => true);

        Assert.NotEmpty(course);
        double off = Math.Sqrt(Math.Pow(course[^1].X - endX, 2) + Math.Pow(course[^1].Y - endY, 2));
        Assert.True(off < 2.9, $"{course[^1]} against {endX},{endY}");
    }

    // The Husband's combo in our own game, 29 Dec, 1.0.1: which of its sweeps, the hit's angle (each hit knocks back too), her cell and his at the hit, and where her
    // client had her afterwards. The swing goes on from the knockback's end. He is taken as turned to her; the other blows of the fight ask for his real facing.
    [Theory]
    [InlineData(0, 60, 259, 778, 249, 778, 259, 783)]
    [InlineData(3, 50, 294, 779, 279, 781, 298, 783)]
    [InlineData(0, 6, 257, 759, 254, 772, 262, 759)]
    [InlineData(1, 11, 268, 752, 261, 760, 269, 748)]       // out of the sweep from there: the knockback alone
    [InlineData(2, 64, 269, 786, 261, 783, 273, 781)]
    public void A_swing_goes_on_from_the_end_of_the_hits_knockback(int sweep, int angle, int herX, int herY, int x, int y, int endX, int endY)
    {
        if (!Ready) return;
        var v = Of("HusbandMonster/HusbandMonster");
        var (dx, dy) = Poe2Knockback.Offset((byte)angle, 0, Poe2Shove.PlayerPushiness);
        (int X, int Y) knocked = (herX + dx, herY + dy);
        var p = Patterns(v, "combo_01")[sweep];
        var course = Poe2SwingPush.Course(p, knocked, (x, y), (herX - x, herY - y), Poe2ClientReach.Player.Size, 1,
            new(v.ModelSizeMultiplier / 100.0, v.Body.Size, Poe2ClientReach.Player), Poe2SwingPush.Limit(p), (_, _) => true);
        Assert.Equal((endX, endY), course.Count == 0 ? knocked : course[^1]);
    }

    static object State(InstanceSessionPoe2 s) => ((IList)typeof(InstanceSessionPoe2).GetField("_monsterStates", Any)!.GetValue(s)!)[0]!;

    // Our own film of 29 Dec: eight blows of a Hulk (her object 4096, his action's sequence). Her client let the two with the lowest start pass by (no push), all six
    // others took her along or began to. The second of the two came within 3.33 s of others, so its start says nothing by itself.
    [Theory]
    [InlineData(32772, 38)] [InlineData(32775, 59)] [InlineData(32778, 80)] [InlineData(32780, 94)] [InlineData(32779, 87)] [InlineData(32787, 43)]
    [InlineData(32783, 15)]
    public void Her_client_starts_her_evasion_with_a_number_of_the_blow(int sequence, int start) =>
        Assert.Equal(start, EvasionEntropy.ClientStart(4096, (ushort)sequence));

    // The first blow of a Hulk against a player with much evasion: its sequence and what became of it.
    static (string Result, int Start, int Chance) FirstBlow(int seed, int addedEvasion)
    {
        var v = Of(Hulk);
        var m = new Poe2Monster(Hulk, 1736, 30, new MonsterObjectPoe2(300, 300, 100_000, v.Components), v, Level, Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 313, GridY: 300, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [m], random: new Random(1)) { HitTypes = HitTypes.Value, AnimationClips = Clips.Value, CombatRules = true, CombatRandom = new Random(seed) };
        s.BonusPlayerStats["base_evasion_rating"] = addedEvasion;
        string? blow = null;
        s.MonsterTrace = line => { if (line.StartsWith("blow ", StringComparison.Ordinal) && line.Contains("inside=1", StringComparison.Ordinal)) blow ??= line; };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        for (double t = 0.1; t < 12 && blow is null; t += 1 / 30.0) _ = s.Tick(t).Count;
        Assert.NotNull(blow);
        string Field(string name) => blow!.Split(' ').First(f => f.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..];
        double evasion = s.PlayerEvasion(12);
        return (Field("result"), EvasionEntropy.ClientStart(s.PlayerId, ushort.Parse(Field("seq"))), (int)(100 * (1 - 0.95 * evasion / (evasion + 4.0 * Level.Accuracy))));
    }

    [Theory]
    [InlineData(500, "hit")]
    [InlineData(4_000, "evaded")]
    public void Whether_a_blow_lands_is_no_chance_of_the_server_s_own(int addedEvasion, string result)
    {
        if (!Ready) return;
        foreach (int seed in Enumerable.Range(1, 40))
        {
            var blow = FirstBlow(seed, addedEvasion);
            Assert.Equal(result, blow.Start + blow.Chance >= 100 ? "hit" : "evaded");
            Assert.Equal(result, blow.Result);
        }
    }

    // The trainer's "deathless" lets every blow land; her client, which knows nothing of it, evades some all the same and is not taken along by those.
    // A Hulk fifteen cells from a player who stands, with rock from `wall` on (cells east of her); one blow. Where she was before and after it.
    static ((int X, int Y) Before, (int X, int Y) After, bool Hit) OneBlow(bool pushes, bool areaPushes = true, Func<int, int, bool>? closed = null, bool knocks = false, List<string>? told = null)
    {
        Poe2SwingPush.Enabled = pushes;
        var v = Of(Hulk);
        var m = new Poe2Monster(Hulk, 1736, 30, new MonsterObjectPoe2(300, 300, 100_000, v.Components), v, Level, Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level));
        m = m with { Kit = Poe2MonsterSkills.Build(Kits.Value.Find(Hulk), m) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 313, GridY: 300, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [m], random: new Random(1), walkable: (x, y) => closed?.Invoke(x, y) != true) { HitTypes = HitTypes.Value, AnimationClips = Clips.Value, MonsterClipMovesOn = true, PlayerBodiesEnabled = true, AreaPushes = areaPushes };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (x, y) => closed?.Invoke(x, y) == true ? 0 : 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        double at = 0;
        if (told is not null)
            s.MonsterTrace = line =>
            {
                if (knocks && told.Count == 0 && line.StartsWith("blow ", StringComparison.Ordinal) && line.Contains("inside=1", StringComparison.Ordinal))
                {
                    told.Add(line);
                    WornStats.Call(s, "PushPlayer", 0, InstanceSkillsPoe2.HitAngle(10, 0), (short)0, at);
                }
                if (line.Contains("push", StringComparison.Ordinal)) told.Add(line);
            };
        var life = typeof(InstanceSessionPoe2).GetField("_playerLife", Any)!;
        int full = (int)life.GetValue(s)!;
        for (double t = 0.1; t < 12; t += 1 / 30.0)
        {
            var before = s.PlayerCellAt(at = t);
            _ = s.Tick(t).Count;
            if ((int)life.GetValue(s)! == full) continue;
            State(s).GetType().GetField("NextDecision", Any)!.SetValue(State(s), 1000.0);
            for (double u = t + 1 / 30.0; u < t + 0.4; u += 1 / 30.0) _ = s.Tick(u).Count;
            return (before, s.PlayerCellAt(t + 0.4), true);
        }
        return (default, default, false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_a_knockback_the_swing_takes_her_from_its_end(bool on)
    {
        if (!Ready) return;
        bool was = InstanceSessionPoe2.SwingEndsKnockback;
        InstanceSessionPoe2.SwingEndsKnockback = on;
        try
        {
            var told = new List<string>();
            var (_, after, hit) = OneBlow(pushes: true, knocks: true, told: told);
            string all = string.Join(" | ", told);
            Assert.True(hit, all);
            string knock = Assert.Single(told, l => l.StartsWith("lab-push", StringComparison.Ordinal));
            string end = knock.Split(" to ")[1].Split(' ')[0];
            var swing = told.FirstOrDefault(l => l.StartsWith("lab-swing-push", StringComparison.Ordinal));
            if (on) Assert.Contains($" from {end} ", swing ?? all);
            else Assert.Equal(end, $"{after.X},{after.Y}");
            if (on) Assert.NotEqual(end, $"{after.X},{after.Y}");
        }
        finally { InstanceSessionPoe2.SwingEndsKnockback = was; }
    }

    [Fact]
    public void A_hulk_s_blow_takes_her_along_on_the_server_too()
    {
        if (!Ready) return;
        var (before, after, hit) = OneBlow(pushes: true);
        Assert.True(hit);
        double gone = Math.Sqrt(Math.Pow(after.X - before.X, 2) + Math.Pow(after.Y - before.Y, 2));
        Assert.InRange(gone, 6, 13);

        (before, after, hit) = OneBlow(pushes: false);
        Assert.True(hit);
        Assert.Equal(before, after);
    }

    [Fact]
    public void Not_in_an_area_whose_bodies_do_not_push()
    {
        if (!Ready) return;
        var (before, after, hit) = OneBlow(pushes: true, areaPushes: false);
        Assert.True(hit);
        Assert.Equal(before, after);
    }

    [Fact]
    public void Rock_stops_it()
    {
        if (!Ready) return;
        var (before, after, hit) = OneBlow(pushes: true, closed: (_, y) => Math.Abs(y - 300) > 2);
        Assert.True(hit);
        Assert.InRange(Math.Abs(after.Y - before.Y), 0, 2);
    }

    static object? Field(object of, string name) => of.GetType().GetField(name, Any)!.GetValue(of);
    static void Set(object of, string name, object value) => of.GetType().GetField(name, Any)!.SetValue(of, value);
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] given)
    {
        var method = typeof(InstanceSessionPoe2).GetMethod(name, Any)!;
        return method.Invoke(s, [.. method.GetParameters().Select((p, i) => i < given.Length ? given[i] : p.DefaultValue)]);
    }

    // A Hulk, a player far off and a minion of hers before him that does nothing by itself; its variety has the given pushiness and evasion.
    static (InstanceSessionPoe2 Session, object Minion, Func<double, (int X, int Y)> At) WithMinion(int pushiness, int evasionRatio = 0)
    {
        var v = Of(Hulk);
        var m = new Poe2Monster(Hulk, 1736, 30, new MonsterObjectPoe2(300, 300, 100_000, v.Components), v, Level, Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level));
        m = m with { Kit = Poe2MonsterSkills.Build(Kits.Value.Find(Hulk), m) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 345, GridY: 300, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [m], random: new Random(1), walkable: (_, _) => true) { HitTypes = HitTypes.Value, AnimationClips = Clips.Value, MonsterClipMovesOn = true, MonsterBodiesEnabled = true, AreaPushes = true, CombatRules = true };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        var kind = Varieties.Value.First(x => x.Key.EndsWith("/RustedSoldierOneHandSword", StringComparison.Ordinal)).Value with { Pushiness = pushiness, EvasionRatio = evasionRatio };
        var type = new Poe2Monster(kind.Id, 1736, 30, new MonsterObjectPoe2(313, 300, 1_000_000, kind.Components), kind, Level, Poe2Monsters.AttackOf(kind, Level), Poe2Monsters.RangedOf(kind, Level));
        _ = ((IEnumerable<byte[]>)Call(s, "SpawnMinion", type, (313, 300), double.PositiveInfinity, 0u, 0, 0.05)!).Count();
        object minion = ((IList)Field(s, "_minions")!)[0]!;
        Set(minion, "FreeAt", 1000.0);
        Set(minion, "NextDecision", 1000.0);
        return (s, minion, t => ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", Any)!.Invoke(null, [minion, t])!);
    }

    // The client pushes whomever the swing has struck, and a minion by the pushiness of its kind: none, or as much as the swing's, and it stays (0x1421066c0).
    [Theory]
    [InlineData(30, true, true)]
    [InlineData(30, false, false)]
    [InlineData(0, true, false)]
    [InlineData(255, true, false)]
    public void A_minion_he_strikes_goes_along_too(int pushiness, bool pushes, bool goes)
    {
        if (!Ready) return;
        Poe2SwingPush.Enabled = pushes;
        var (s, minion, at) = WithMinion(pushiness);
        int full = (int)Field(minion, "Life")!;
        double t = 0.1;
        for (; t < 12 && (int)Field(minion, "Life")! == full; t += 1 / 30.0) _ = s.Tick(t).Count;
        Assert.True((int)Field(minion, "Life")! < full);
        Set(State(s), "NextDecision", 1000.0);
        for (double u = t; u < t + 0.4; u += 1 / 30.0) _ = s.Tick(u).Count;
        var end = at(t + 0.4);
        double gone = Math.Sqrt(Math.Pow(end.X - 313, 2) + Math.Pow(end.Y - 300, 2));
        if (goes) Assert.InRange(gone, 6, 13);
        else Assert.Equal(0, gone);
    }

    // The client counts the evasion of a minion as that of the player, from its own object's number and the action's.
    [Fact]
    public void A_minion_evades_the_blows_its_client_has_it_evade()
    {
        if (!Ready) return;
        var (s, minion, at) = WithMinion(30, evasionRatio: 400);
        uint id = (uint)Field(minion, "Id")!;
        double evasion = (double)Call(s, "AllyEvasion", minion, 1.0)!;
        int chance = (int)(100 * Poe2OffenceCalc.HitChance(Level.Accuracy, (int)Math.Round(evasion, MidpointRounding.AwayFromZero), againstPlayer: true));
        Assert.InRange(chance, 20, 90);
        var (landed, evaded) = (0, 0);
        for (int n = 0; n < 60; n++)
        {
            double now = 1 + 4 * n;       // each starts a count
            ushort sequence = (ushort)(32768 + 7 * n);
            Set(State(s), "SwingFrom", at(now));
            int before = (int)Field(minion, "Life")!;
            _ = ((IEnumerable<byte[]>)Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(1000, 1000, 1000, 7, 0, 0) { Sequence = sequence }, id, now)!).Count();
            bool hit = (int)Field(minion, "Life")! < before;
            Assert.Equal(EvasionEntropy.ClientStart(id, sequence) + chance >= 100, hit);
            if (hit) landed++; else evaded++;
        }
        Assert.True(landed > 0 && evaded > 0);
    }
}
