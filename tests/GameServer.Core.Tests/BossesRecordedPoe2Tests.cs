using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Bosses against the one recording of the official server (27 Dec 2026, 1.0.1; one fight each): what they do, from where, with what pauses, and
/// from which share of their life. (The Devourer: DevourerRecordedPoe2Tests.)</summary>
[Collection(SharedState.Name)]
public partial class BossesRecordedPoe2Tests : IDisposable
{
    readonly (bool Miller, bool Beira) _before = (MillerRecordedPoe2.Enabled, BeiraRecordedPoe2.Enabled);
    public void Dispose() => (MillerRecordedPoe2.Enabled, BeiraRecordedPoe2.Enabled) = _before;

    sealed record Act(double At, string Skill, double Cells, double Life);
    sealed record Seen(List<Act> Acts, List<double> Hurt, List<double> Gaps);

    static string? Data()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    static double Apart((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // A fight on open ground with a player who stays `cells` off where he starts, or keeps that distance; his life falls evenly to `until`. Null without the data.
    static Seen? Fight(string id, BossScriptPoe2 script, double seconds, int cells, int seed, double from = 1, double until = 1, bool keepsAway = false, double stunAfter = double.NaN, Action<InstanceSessionPoe2, Seen, double>? look = null, Action<double, byte[]>? message = null,
        (int X, int Y)[]? corpses = null, double tick = 0.02, Func<Seen, double, double>? lifeAt = null, IReadOnlyList<Poe2Areas.PlacedObject>? markers = null, Func<double, (int X, int Y)>? walks = null)
    {
        if (Data() is not { } data) return null;
        string In(string file) => Path.Combine(data, file);
        var (clips, table, kinds) = (TablesPoe2.Clips(In("animation-clips.json")), TablesPoe2.Bosses(In("bosses.json")), TablesPoe2.Varieties(In("monster-varieties.json")));
        var level = new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10);
        Poe2Monster Made(string made, bool dormant)
        {
            var kind = kinds[made];
            var attack = new Poe2Monsters.Attack(10, 10, 1000, kind.MaximumAttackDistance, 1, 1);
            return new(made, 1, 3, new MonsterObjectPoe2(400, 400, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", "intro", "raising_wolves", "move_daemon"], Skills: table.Find(made) is { } b ? Poe2Bosses.SkillsFor(b, 3, attack) : null),
                kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, level, attack) { Dormant = dormant };
        }
        var boss = table.Find(id)!;
        List<Poe2Monster> monsters = [Made(id, false), .. script.Adds.Where(a => kinds.ContainsKey(a.Variety)).SelectMany(a => Enumerable.Repeat(a.Variety, a.Count)).Select(v => Made(v, true)),
            .. (corpses ?? []).Select(c => Made(Act1BossScripts.BeiraWolf, false)).Zip(corpses ?? [], (m, c) => m with { Object = m.Object with { GridX = c.X, GridY = c.Y, Dead = true } })];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - cells, GridY: 400, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(seed)) { AnimationClips = clips, BossTable = table, MonsterSkillsEnabled = true, VoiceLines = Poe2VoiceLines.Empty, BossMarkers = markers ?? [] };
        s.OverrideBoss(id, script with { Intro = script.Intro! with { TriggerCells = 1000 }, Arena = null });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var life = (Array)typeof(InstanceSessionPoe2).GetField("_monsterLife", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        var walk = (DirectionWalk)typeof(InstanceSessionPoe2).GetProperty("Walk", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(s)!;
        object state = ((System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_bosses", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!)[0]!;
        var seen = new Seen([], [], []);
        double her = s.PlayerLife;
        var full = typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s);
        for (double t = 0; t < seconds; t += tick)
        {
            double share = lifeAt?.Invoke(seen, t) ?? from + (until - from) * t / seconds;
            life.SetValue(Convert.ChangeType((int)(100_000 * share), life.GetType().GetElementType()!), 0);
            // (As a hit that takes him over the threshold of a phase does.)
            for (int next = Get<int>(state, "Phase") + 1; next < script.Phases.Count && share <= script.Phases[next].EnterBelow; next = script.Phases.Count) Set(state, "PendingPhase", next);
            if (keepsAway) walk.Place(s.MonsterCell(0, t).X - cells, 400, t);
            if (walks?.Invoke(t) is { } step) walk.Place(step.X, step.Y, t);
            foreach (var m in s.Tick(t))
            {
                message?.Invoke(t, m);
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0)
                    && (int)(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) - ActorSkillsPoe2.FirstSkillId) is >= 0 and var k && k < boss.Skills.Count)
                    seen.Acts.Add(new(t, boss.Skills[k].Id, Apart(s.MonsterCell(0, t), s.PlayerCellAt(t)), share));
            }
            // (A heavy stun so long after each of his actions began.)
            if (seen.Acts.Count > 0 && !double.IsNaN(stunAfter) && t - seen.Acts[^1].At is var since && since >= stunAfter && since < stunAfter + 0.02)
                foreach (var _ in (IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("HoldStunned", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, StunPoe2.Outcome.Heavy, t])!) { }
            if (s.PlayerLife < her)
            {
                seen.Hurt.Add(t);
                // (She is healed after each hit: a boss whose player is dead does nothing more.)
                if (s.PlayerLife > 0) typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(s, full);
            }
            her = s.PlayerLife;
            look?.Invoke(s, seen, t);
        }
        return seen;
    }

    // Recorded: a heavy stun's clip carries him backwards along his facing, whoever stunned him: towards the player when he faces away from her.
    [Theory]
    [InlineData(Act1BossScripts.Miller, 8.0, false)]
    [InlineData(Act1BossScripts.Miller, 8.0, true)]
    [InlineData(Act1BossScripts.Beira, 18.4, false)]
    [InlineData(Act1BossScripts.RustKing, 0.0, false)]
    public void A_heavy_stun_carries_him_as_far_as_its_clip(string id, double cells, bool away)
    {
        if (Data() is not { } data) return;
        var kind = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"))[id];
        var level = new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10);
        var monster = new Poe2Monster(id, 1, 3, new MonsterObjectPoe2(400, 400, 1000, MonsterObjectPoe2.BaseComponents), kind with { MaxAgroRange = 1, MinAgroRange = 1 }, level, new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 300, GridY: 400, Life: 1000), monsters: [monster]) { AnimationClips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        foreach (var _ in s.Tick(0)) { }
        const BindingFlags Inner = BindingFlags.Instance | BindingFlags.NonPublic;
        double length = (double)typeof(InstanceSessionPoe2).GetMethod("HeavyStunLength", Inner)!.Invoke(s, [0])!;
        var from = s.MonsterCell(0, 1);
        typeof(InstanceSessionPoe2).GetMethod("CarriedByStun", Inner)!.Invoke(s, [0, (away ? 1.0 : -1.0, 0.0), length, 1.0]);
        for (double t = 1; t < 1.2 + length; t += 0.02) foreach (var _ in s.Tick(t)) { }
        var to = s.MonsterCell(0, 1.2 + length);
        // One cell of the grid: the Miller's clip ends 8.7 cells off, here 9, in the client 8 (its ways are some 3 % shorter; why is open). The settle after it evens that out.
        Assert.InRange(Apart(from, to), cells - 1, cells + 1);
        if (cells > 0) Assert.Equal(away ? -1 : 1, Math.Sign(to.X - from.X));
    }

    // Seen in our client (29 Dec, 1.0.1): three heavy stuns carried a practice target 9.4 cells each; the server left it where it stood.
    [Fact]
    public void A_heavy_stun_carries_a_monster_that_never_attacks()
    {
        if (Data() is not { } data) return;
        const string Id = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonUnarmed";
        var kind = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"))[Id];
        var monster = new Poe2Monster(Id, 1, 3, new MonsterObjectPoe2(400, 400, 1000, MonsterObjectPoe2.BaseComponents), kind, new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10), null);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 300, GridY: 400, Life: 1000), monsters: [monster]) { AnimationClips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        foreach (var _ in s.Tick(0)) { }
        const BindingFlags Inner = BindingFlags.Instance | BindingFlags.NonPublic;
        double length = (double)typeof(InstanceSessionPoe2).GetMethod("HeavyStunLength", Inner)!.Invoke(s, [0])!;
        var from = s.MonsterCell(0, 1);
        typeof(InstanceSessionPoe2).GetMethod("CarriedByStun", Inner)!.Invoke(s, [0, (-1.0, 0.0), length, 1.0]);
        for (double t = 1; t < 1.2 + length; t += 0.02) foreach (var _ in s.Tick(t)) { }
        Assert.InRange(Apart(from, s.MonsterCell(0, 1.2 + length)), 8.4, 10.4);
    }

    // Recorded: 5.33 and 5.37 s for a clip of 4 s, as his data's -25 % says.
    [Fact]
    public void The_Rust_Kings_hurricane_takes_a_third_longer()
    {
        if (!File.Exists(ItemWorldPoe2.Table("monster-speeds.json"))) return;
        var before = Poe2MonsterSpeeds.Default;
        try
        {
            Poe2MonsterSpeeds.Default = Poe2MonsterSpeeds.Load(ItemWorldPoe2.Table("monster-speeds.json"));
            var move = Act1BossScripts.RustKingScript.Phases[0].Moves.First(m => m.Effect == "RustKingHurricaneProjectile");
            var script = Act1BossScripts.RustKingScript with { Rest = _ => 0, Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 0 }] }] };
            if (Fight(Act1BossScripts.RustKing, script, 20, 12, 1) is not { } seen) return;
            var at = seen.Acts.Where(a => a.Skill == "RustKingHurricaneProjectile").Select(a => a.At).ToList();
            Assert.True(at.Count > 1, All(seen));
            Assert.InRange(at[1] - at[0], 5.3, 5.45);
        }
        finally { Poe2MonsterSpeeds.Default = before; }
    }

    // Recorded (27 and 28 Dec, 1.0.1): a spike is one object of 5.0 to 5.3 s, made with its first clip standing still. What it is told at 2 and 4 s is inferred.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Beiras_spike_is_one_object_from_its_sign_to_its_end(bool one)
    {
        const string Spike = "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceSpike";
        bool before = Act1BossScripts.SpikeOneObject;
        try
        {
            Act1BossScripts.SpikeOneObject = one;
            var move = Act1BossScripts.BeiraScript.Phases.SelectMany(p => p.Moves).First(m => m.Effect == "GTCarrionCroneIceSpikeField") with { OpensBelow = 1, CooldownSeconds = 1000 };
            var (made, gone, told) = (new Dictionary<uint, double>(), new Dictionary<uint, double>(), new List<(double At, uint Id, string Bytes)>());
            byte[] type = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(type, InstanceEntities.ObjectTypeHash(Spike));
            if (Fight(Act1BossScripts.Beira, Act1BossScripts.BeiraScript with { Phases = [new BossPhasePoe2("one") { Moves = [move] }] }, 20, 20, 1, message: (t, m) =>
            {
                uint who = m.Length < 6 ? 0 : BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
                switch (BinaryPrimitives.ReadUInt16BigEndian(m))
                {
                    case 0x2f7 when m.AsSpan(13, 4).SequenceEqual(type): made[who] = t; break;
                    case 0x2fa when made.ContainsKey(who): gone[who] = t; break;
                    case ChestObjectPoe2.ClipId: told.Add((t, who, Convert.ToHexString(m.AsSpan(13)))); break;
                }
            }) is null) return;
            Assert.NotEmpty(made);
            if (!one) { Assert.Empty(told); return; }
            foreach (var (id, at) in made.Where(p => gone.ContainsKey(p.Key)))
            {
                Assert.InRange(gone[id] - at, 4.95, 5.3);
                Assert.Equal(["033F800000", "00000000013F800000"], told.Where(x => x.Id == id).Select(x => x.Bytes));
                Assert.InRange(told.First(x => x.Id == id).At - at, 1.98, 2.05);
            }
            Assert.NotEmpty(gone);
        }
        finally { Act1BossScripts.SpikeOneObject = before; }
    }

    // Recorded: every action of a boss that followed a walk began out of that walk (37 of 37), and the Miller chose his melees from up to 67 cells.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Miller_runs_to_his_melees_and_strikes_out_of_the_run(int seed)
    {
        MillerRecordedPoe2.Enabled = true;
        double stopped = double.NaN; var stood = new List<double>(); bool walks = false;
        if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 120, 45, seed, message: (t, m) =>
        {
            if (m.Length < 16 || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != 0x1001) return;     // (his alone)
            int id = BinaryPrimitives.ReadUInt16BigEndian(m);
            if (id == 0x64) { bool stop = m[13] == 0 && m[14] == 0; if (stop && walks) stopped = t; else if (!stop) stopped = double.NaN; walks = !stop; }
            else if (id == InstanceSkillsPoe2.ActionStartedId) { if (!double.IsNaN(stopped)) stood.Add(t - stopped); (stopped, walks) = (double.NaN, false); }
        }, look: (s, _, t) => { if ((int)Math.Round(t / 0.02) % 250 == 0) s.Walk.SetCell(s.MonsterCell(0, t).X - 45, 400, t); }) is not { } seen) return;
        Assert.Contains(seen.Acts, a => a.Skill.Contains("Melee"));
        Assert.True(stood.Count > 3 && stood.Count(s => s > 0.05) <= stood.Count / 10, string.Join(" ", stood.Select(s => s.ToString("0.00"))) + "\n" + All(seen));
    }

    // Recorded: his ways take 35 cells a second from his first call of the Drowned on, 16 before.
    [Fact]
    public void The_Miller_runs_once_he_has_called_the_Drowned()
    {
        MillerRecordedPoe2.Enabled = true;
        var script = Act1BossScripts.MillerScript;
        var call = script.Phases[1].Moves.First(m => m.Effect == "GTSwollenMillerZombieSummon");
        if (Fight(Act1BossScripts.Miller, script with { Phases = [new BossPhasePoe2("one") { Moves = [call] }] }, 12, 30, 1, look: (s, seen, t) =>
            Assert.True((s.StanceOf(0) == "stance2") == (seen.Acts.FirstOrDefault(a => a.Skill == call.Effect) is { } made && t >= made.At), $"{t:f2} {All(seen)}")) is not { } acts) return;
        Assert.Contains(acts.Acts, a => a.Skill == call.Effect);
    }

    // The client drops a boss's action when a heavy stun meets it; its blow must not come after all (the Rust King's slash and claw beside her).
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0.2)]
    public void A_heavy_stun_ends_his_action_and_its_blow(double after)
    {
        var script = Act1BossScripts.RustKingScript with { Phases = [new BossPhasePoe2("one") { Moves = [.. Act1BossScripts.RustKingScript.Phases[0].Moves.Where(m => m.Effect is "RustKingMeleeClawSwipe" or "RustKingMeleeWeaponSlash")] }] };
        if (Fight(Act1BossScripts.RustKing, script, 20, 9, 1, stunAfter: after) is not { } seen) return;
        Assert.True(seen.Acts.Count > 3, All(seen));
        if (double.IsNaN(after)) Assert.NotEmpty(seen.Hurt); else Assert.Empty(seen.Hurt);
    }

    static MemberInfo Member(object of, string name) => of.GetType().GetMember(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
    static T Get<T>(object of, string name) => (T)(Member(of, name) is PropertyInfo p ? p.GetValue(of) : ((FieldInfo)Member(of, name)).GetValue(of))!;
    static void Set(object of, string name, object value) { if (Member(of, name) is PropertyInfo p) p.SetValue(of, value); else ((FieldInfo)Member(of, name)).SetValue(of, value); }

    static string All(Seen s) => string.Join("\n", s.Acts.Select(a => $"{a.At:0.00} {a.Skill} {a.Cells:0} {a.Life:0.00}"));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Miller_engages_and_charges_enraged_from_his_first_call_on(int seed)
    {
        MillerRecordedPoe2.Enabled = true;
        if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 120, 45, seed, until: 0.1, keepsAway: true) is not { } seen) return;
        string all = All(seen);
        Assert.True(seen.Acts[0].Skill == "SwollenMillerEmptyActionEngage", all);
        Assert.True(seen.Acts[1].At - seen.Acts[0].At > 1.95, all);      // (then at once, or he runs after her for a melee: she keeps away)
        Assert.All(seen.Acts.Where(a => a.Skill == "TCSwollenMillerCharge"), a => Assert.True(a.Life > 0.79, all));
        Assert.All(seen.Acts.Where(a => a.Skill == "TCSwollenMillerChargeEnraged"), a => Assert.InRange(a.Life, 0, 0.80));
        // The call comes as the first action below four fifths (recorded: at 77.0 and 78.4 %).
        Assert.True(seen.Acts.First(a => a.Skill == "GTSwollenMillerZombieSummon").Life is >= 0.74 and <= 0.80, all);
        Assert.True(seen.Acts.First(a => a.Skill == "TCSwollenMillerChargeEnraged").At > seen.Acts.First(a => a.Skill == "GTSwollenMillerZombieSummon").At, all);
        foreach (string skill in new[] { "TCSwollenMillerCharge", "TCSwollenMillerChargeEnraged", "SwollenMillerSlam", "GTSwollenMillerZombieSummon" })
            Assert.True(seen.Acts.Any(a => a.Skill == skill), skill + "\n" + all);
        // The slam from where she stands, as far as 58 cells: he does not walk up to her first.
        Assert.True(seen.Acts.Any(a => a.Skill == "SwollenMillerSlam" && a.Cells > 40), all);
        Assert.All(seen.Acts.Where(a => a.Skill == "SwollenMillerSlam"), a => Assert.InRange(a.Cells, 0, 58));
    }

    // Recorded, four of four in two fights: the call is the first action that begins below each threshold.
    [Theory]
    [InlineData(12, false, 1)]
    [InlineData(12, false, 13)]
    [InlineData(45, true, 1)]
    [InlineData(45, true, 13)]
    public void The_Millers_call_is_his_next_action_below_each_threshold(int cells, bool keepsAway, int first)
    {
        MillerRecordedPoe2.Enabled = true;
        var wrong = new List<string>();
        for (int seed = first; seed < first + 12; seed++)
        {
            if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 60, cells, seed, from: 0.99, until: 0.05, keepsAway: keepsAway) is not { } seen) return;
            foreach (double below in new[] { 0.80, 0.37 })
                if (seen.Acts.FirstOrDefault(a => a.Life <= below && a.Skill != "ChangeToStance2Immediate") is { Skill: not "GTSwollenMillerZombieSummon" } other)
                    wrong.Add($"seed {seed}, below {below}: {other.Skill} at {other.At:0.00}, life {other.Life:0.000}, {other.Cells:0} cells");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // Recorded, 27 and 28 Dec, 1.0.1: ten Drowned a call, of four kinds; each call of ours is one of the two recorded for it, kind by kind in its order.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Millers_calls_bring_the_recorded_Drowned(bool on)
    {
        if (Data() is not { } data) return;
        var kinds = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"));
        Assert.All(Act1BossScripts.MillerScript.Adds, a => Assert.True(kinds.ContainsKey(a.Variety), $"{data}: monster-varieties.json is older than the code: no {a.Variety}"));
        MillerRecordedPoe2.Enabled = true;
        bool before = Act1BossScripts.MillerDrownedKinds;
        var taken = new HashSet<(int Call, int Order)>();
        try
        {
            Act1BossScripts.MillerDrownedKinds = on;
            for (int seed = 1; seed <= 8; seed++)
            {
                List<string> came = [];
                var up = new HashSet<int>();
                System.Collections.IList? all = null;
                if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 60, 12, seed, from: 0.99, until: 0.05, look: (s, _, _) =>
                {
                    all ??= (System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_monsters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
                    for (int k = 1; k < all.Count; k++) if (!s.IsDormant(k) && up.Add(k)) came.Add(((Poe2Monster)all[k]!).VarietyId);
                }) is null) return;
                Assert.Equal(20, came.Count);
                for (int call = 0; call < 2; call++)
                {
                    var ten = came.Skip(10 * call).Take(10).ToArray();
                    int order = Array.FindIndex(Act1BossScripts.MillerRecordedCalls[call], o => o.SequenceEqual(ten));
                    if (on) Assert.True(order >= 0, $"seed {seed}, call {call + 1}: {string.Join(", ", ten.Select(v => v[(v.LastIndexOf('/') + 1)..]))}");
                    else Assert.All(ten, v => Assert.Equal(Act1BossScripts.MillerDrowned, v));
                    taken.Add((call, order));
                }
            }
        }
        finally { Act1BossScripts.MillerDrownedKinds = before; }
        if (on) Assert.Equal(4, taken.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Miller_hits_who_stands_and_goes_from_clip_to_clip(int seed)
    {
        MillerRecordedPoe2.Enabled = true;
        if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 120, 12, seed) is not { } seen) return;
        string all = All(seen);
        var close = seen.Acts.Where(a => a.Skill.Contains("Melee")).GroupBy(a => a.Skill).ToDictionary(g => g.Key, g => g.Count());
        Assert.True(close.GetValueOrDefault("SwollenMillerMeleeCombo2") < close.GetValueOrDefault("SwollenMillerMeleeSlap"), all);
        Assert.True(close.ContainsKey("SwollenMillerMeleeTrampleCombo") && close.ContainsKey("SwollenMillerMeleeBackhand"), all);
        Assert.True(seen.Hurt.Count > 25, seen.Hurt.Count + "\n" + all);
        // No clip of his is longer than the raising's 2.5, the combo's 3.7 and a charge's 4.4 s; a charge that put her aside may leave him a second's walk.
        Assert.All(seen.Acts.Zip(seen.Acts.Skip(1)), p => Assert.True(p.Second.At - p.First.At < (p.First.Skill.Contains("Charge") ? 6 : 5.5), $"{p.First} {p.Second}"));
    }

    // The pause between a clip's end and the next action's start: officially 0.04 s for all but a few. (0.27 s before: he was brought to his own cell after every action.)
    [Theory]
    [InlineData("SwollenMillerMeleeSlap", 1.48)]
    [InlineData("SwollenMillerMeleeBackhand", 1.48)]
    public void A_clip_that_moves_nobody_is_followed_at_once(string skill, double clip)
    {
        MillerRecordedPoe2.Enabled = true;
        if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 120, 12, 1) is not { } seen) return;
        var after = seen.Acts.Zip(seen.Acts.Skip(1)).Where(p => p.First.Skill == skill).Select(p => p.Second.At - p.First.At).Order().ToList();
        Assert.True(after.Count > 3, All(seen));
        Assert.True(after[after.Count / 2] < clip + 0.1, string.Join(" ", after.Select(a => a.ToString("0.00"))) + "\n" + All(seen));
    }

    // Recorded: 0.00 to 0.03 s between two of his actions, also over a threshold. A phase that only adds moves costs him no turn.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_phase_that_only_adds_moves_leaves_no_pause(int seed)
    {
        BossMovePoe2[] swipe = [BossMovePoe2.Melee("RustKingMeleeClawSwipe")];
        var script = Act1BossScripts.RustKingScript with { Rest = _ => 0, Phases = [new BossPhasePoe2("one") { Moves = swipe }, .. new[] { 0.8, 0.6, 0.4, 0.2 }.Select(below => new BossPhasePoe2("on", EnterBelow: below) { Moves = swipe })] };
        if (Fight(Act1BossScripts.RustKing, script, 30, 9, seed, from: 0.99, until: 0.01) is not { } seen) return;
        var acts = seen.Acts.Where(a => a.Skill == "RustKingMeleeClawSwipe").ToList();
        Assert.True(acts.Count > 15, $"{acts.Count}");
        Assert.All(acts.Zip(acts.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, 1.25, 1.39));
    }

    // Recorded on the official server, both fights: below 65 % and below 28 % his army is the very next action once the running one, or his heavy stun, is over.
    [Theory]
    [InlineData(12, false)]
    [InlineData(55, true)]
    public void The_Rust_Kings_army_is_his_next_action_below_each_threshold(int cells, bool keepsAway)
    {
        if (!RustKingRecordedPoe2.Enabled) return;
        var wrong = new List<string>();
        for (int seed = 1; seed <= 12; seed++)
        {
            if (Fight(Act1BossScripts.RustKing, Act1BossScripts.RustKingScript, 45, cells, seed, from: 0.99, until: 0.05, keepsAway: keepsAway) is not { } seen) return;
            foreach (double below in new[] { 0.65, 0.28 })
                if (seen.Acts.FirstOrDefault(a => a.Life <= below) is { Skill: not "RustKingBossSummonSkeletonsGT" } first)
                    wrong.Add($"seed {seed}, below {below}: {first.Skill} at {first.At:0.00}, life {first.Life:0.000}, {first.Cells:0} cells; before: {seen.Acts.LastOrDefault(a => a.At < first.At)?.Skill}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // Recorded in two fights: from 25 to 38 cells the claw cascade, five of the six times it was ready there, first at 67.5 % life; his swords first at 94.7 %.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Rust_King_chooses_by_her_distance_and_rains_swords_early(int seed)
    {
        if (!RustKingRecordedPoe2.Enabled) return;
        if (Fight(Act1BossScripts.RustKing, Act1BossScripts.RustKingScript, 40, 32, seed, from: 0.99, until: 0.7, keepsAway: true) is not { } far) return;
        Assert.Contains(far.Acts, a => a is { Skill: "RustKingClawCascadeEAA", Life: > 0.7, Cells: >= 24 and <= 41 });
        var near = Fight(Act1BossScripts.RustKing, Act1BossScripts.RustKingScript, 20, 12, seed, from: 0.99, until: 0.91)!;
        Assert.Contains(near.Acts, a => a is { Skill: "RustKingSwordRainEAA", Life: > 0.9 });
    }

    // Recorded: one enraged or plain charge or a slam whenever either was ready from beyond 25 cells, but once in ten.
    [Fact]
    public void The_Miller_charges_or_slams_from_afar()
    {
        MillerRecordedPoe2.Enabled = true;
        int all = 0, far = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 8, 50, seed) is not { } seen) return;
            all++;
            if (seen.Acts.SkipWhile(a => a.Skill == "SwollenMillerEmptyActionEngage").First().Skill is "SwollenMillerSlam" or "TCSwollenMillerCharge") far++;
        }
        Assert.True(far >= 10, $"{far} of {all}");
    }

    // Recorded, 28 Dec, two rains: nine swords in a row before him, 16 to 23 cells from him, 1.34 to 1.61 s after his start; six hit her at 20 cells, one when the nearest
    // was 13 cells from her. (Over the six rains of 27 Dec: 3, 0, 5, 5, 3, 0 hits.)
    [Theory]
    [InlineData(18)]
    [InlineData(4)]
    [InlineData(35)]
    public void The_Rust_Kings_nine_swords_fall_in_a_row_before_him(int cells)
    {
        var rain = Act1BossScripts.RustKingScript.Phases[0].Moves.First(m => m.Effect == "RustKingSwordRainEAA");
        var script = Act1BossScripts.RustKingScript with { Rest = _ => 0, Phases = [new BossPhasePoe2("one") { Moves = [rain] }] };
        List<(double At, double FromHim, double FromHer)> swords = [];
        InstanceSessionPoe2? fight = null;
        if (Fight(Act1BossScripts.RustKing, script, 30, cells, 1, look: (s, _, _) => fight = s, message: (t, m) =>
        {
            if (fight is null || BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.TriggeredAtEventId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != fight.MonsterId(0)) return;
            var (x, y) = (BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 4)) & 0x3fff, BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 2)) & 0x3fff);
            swords.Add((t, Apart((x, y), fight.MonsterCell(0, t)), Apart((x, y), fight.PlayerCellAt(t))));
        }) is not { } seen) return;
        var rains = seen.Acts.Where(a => a.Skill == "RustKingSwordRainEAA" && a.At < 27).ToList();
        Assert.True(rains.Count > 1, All(seen));
        foreach (var a in rains)
        {
            var fell = swords.Where(s => s.At > a.At && s.At < a.At + 2.5).ToList();
            string all = string.Join(" ", fell.Select(s => $"{s.At - a.At:0.00}:{s.FromHim:0.0}/{s.FromHer:0.0}")) + " from " + a.Cells;
            Assert.True(fell.Count == 9, all);
            Assert.True(fell.All(s => s.At - a.At is > 1.32 and < 1.66 && s.FromHim is > 14 and < 25), all);
            int hits = seen.Hurt.Count(h => h > a.At + 1.3 && h < a.At + 1.7);
            // Recorded: each sword up to 10.8 cells from her hit, the farthest that did was at 13.2.
            Assert.True(hits >= fell.Count(s => s.FromHer <= 10.8) && hits <= fell.Count(s => s.FromHer <= 13.2), hits + " hits; " + all);
        }
    }

    // Recorded, 28 Dec: his facing held through all nine swords, 277 and 261 degrees, where the clip's face event (0.314 to 0.978 s, 100 degrees a second) had turned him.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Rust_King_turns_to_her_before_his_swords_fall(bool on)
    {
        if (Data() is not { } data) return;
        Assert.True(File.ReadAllText(Path.Combine(data, "animation-clips.json")).Contains("\"faces\"", StringComparison.Ordinal),
            $"{data}: animation-clips.json is older than the code (no \"faces\": scripts/re/poe2/animation_clips.py writes them); without them no clip turns him.");
        var rain = Act1BossScripts.RustKingScript.Phases[0].Moves.First(m => m.Effect == "RustKingSwordRainEAA");
        var script = Act1BossScripts.RustKingScript with { Rest = _ => 0, Phases = [new BossPhasePoe2("one") { Moves = [rain] }] };
        // Round him, 18 cells off, 30 degrees a second.
        static double Angle(double t) => Math.PI + t * Math.PI / 6;
        static (int, int) Round(double t) => (400 + (int)Math.Round(18 * Math.Cos(Angle(t))), 400 + (int)Math.Round(18 * Math.Sin(Angle(t))));
        var before = InstanceSessionPoe2.ClipFaces;
        List<(double At, double Way)> middle = [];
        Dictionary<double, (int X, int Y)> stood = [];
        InstanceSessionPoe2? fight = null;
        try
        {
            InstanceSessionPoe2.ClipFaces = on;
            if (Fight(Act1BossScripts.RustKing, script, 30, 18, 1, walks: Round, look: (s, _, _) => fight = s, message: (t, m) =>
            {
                if (fight is not null && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == fight.MonsterId(0)) stood[t] = fight.MonsterCell(0, t);
                if (fight is null || BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.TriggeredAtEventId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != fight.MonsterId(0)) return;
                var him = fight.MonsterCell(0, t);
                middle.Add((t, Math.Atan2((BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 2)) & 0x3fff) - him.Y, (BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 4)) & 0x3fff) - him.X)));
            }) is not { } seen) return;
            var rains = seen.Acts.Where(a => a.Skill == "RustKingSwordRainEAA" && a.At < 27).ToList();
            Assert.True(rains.Count > 1, All(seen));
            foreach (var a in rains)
            {
                var fell = middle.Where(s => s.At > a.At && s.At < a.At + 2.5).ToList();
                Assert.Equal(9, fell.Count);
                // The fifth stands 2 degrees off his facing, on a whole cell 15 off him (3 more): from where he stood, to where she was then.
                double Off(double when)
                {
                    var (him, her) = (stood[a.At], Round(when));
                    return Math.Abs(Math.IEEERemainder(fell[4].Way - Math.Atan2(her.Item2 - him.Y, her.Item1 - him.X), 2 * Math.PI)) * 180 / Math.PI;
                }
                Assert.True(Off(a.At + (on ? 0.978 : 0)) < 9 && Off(a.At + (on ? 0 : 0.978)) > 15, $"start {Off(a.At):0}, turned {Off(a.At + 0.978):0} degrees at {a.At:0.00}\n{All(seen)}");
            }
        }
        finally { InstanceSessionPoe2.ClipFaces = before; }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Rust_King_takes_turns_and_raises_his_army_twice(int seed)
    {
        // (She stays where she stands: his swings would take her about, SwingPushPoe2Tests. The rain's count below has his skeletons' blows in it: before they
        // come one sword of the nine hits her, with or without the push.)
        bool push = Poe2SwingPush.Enabled;
        Poe2SwingPush.Enabled = false;
        var fought = RustKingRecordedPoe2.Enabled ? Fight(Act1BossScripts.RustKing, Act1BossScripts.RustKingScript, 92, 12, seed, until: 0.02) : null;
        Poe2SwingPush.Enabled = push;
        if (fought is not { } seen) return;
        string all = All(seen);
        var army = seen.Acts.Where(a => a.Skill == "RustKingBossSummonSkeletonsGT").ToList();
        Assert.True(army.Count == 2, all);
        Assert.InRange(army[0].Life, 0.5, 0.66);
        Assert.InRange(army[1].Life, 0.15, 0.29);
        foreach (string turn in new[] { "RustKingMeleeClawSwipe", "RustKingMeleeWeaponSlash" })
        {
            // (Recorded: one of twelve such pairs was of one kind.)
            var next = seen.Acts.Zip(seen.Acts.Skip(1)).Where(p => p.First.Skill == turn && p.Second.Skill.StartsWith("RustKingMelee", StringComparison.Ordinal)).ToList();
            Assert.True(next.Count(p => p.Second.Skill == turn) * 4 <= next.Count, all);
            var after = seen.Acts.Zip(seen.Acts.Skip(1)).Where(p => p.First.Skill == turn).Select(p => p.Second.At - p.First.At).Order().ToList();
            Assert.True(after[after.Count / 2] < 1.31 + 0.1, turn + " " + string.Join(" ", after.Select(a => a.ToString("0.00"))) + "\n" + all);
        }
        // His rain: some of the nine swords, 1.34 to 1.61 s after its start; his combo's two sweeps.
        var rains = seen.Acts.Where(a => a.Skill == "RustKingSwordRainEAA").Select(a => seen.Hurt.Where(h => h > a.At + 1.2 && h < a.At + 1.75).Select(h => h - a.At).ToList()).ToList();
        Assert.True(rains.Count > 3 && rains.Any(r => r.Count is >= 3 and <= 9), string.Join("|", rains.Select(r => string.Join(" ", r.Select(h => h.ToString("0.00"))))) + "\n" + all);
        var combos = seen.Acts.Where(a => a.Skill == "RustKingMeleeCombo").Select(a => seen.Hurt.Where(h => h > a.At + 0.5 && h < a.At + 2.5).Select(h => h - a.At).ToList()).ToList();
        Assert.True(combos.Any(c => c.Count == 2 && Math.Abs(c[0] - 1.36) < 0.2 && Math.Abs(c[1] - 1.76) < 0.2), string.Join("|", combos.Select(r => string.Join(" ", r.Select(h => h.ToString("0.00"))))) + "\n" + all);
    }

    [Theory]
    [InlineData(Act1BossScripts.Miller, 2.6)]
    [InlineData(Act1BossScripts.Beira, 5.333)]
    [InlineData(Act1BossScripts.RustKing, 5.133)]
    public void A_heavy_stun_lasts_as_long_as_its_clip(string id, double seconds)
    {
        if (Data() is not { } data) return;
        var kind = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"))[id];
        var level = new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10);
        var monster = new Poe2Monster(id, 1, 3, new MonsterObjectPoe2(400, 400, 1000, MonsterObjectPoe2.BaseComponents), kind, level, null);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 400, Life: 1000), monsters: [monster]) { AnimationClips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")) };
        double length = (double)typeof(InstanceSessionPoe2).GetMethod("HeavyStunLength", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0])!;
        Assert.Equal(seconds, length, 0.01);
    }

    [Fact]
    public void Without_the_switch_the_Miller_is_the_guides()
    {
        MillerRecordedPoe2.Enabled = false;
        Assert.Equal(0.5, Act1BossScripts.MillerScript.Phases[1].EnterBelow);
        Assert.Equal("ChangeToStance2", Act1BossScripts.MillerScript.Phases[1].EnterBasicAction);
        Assert.Null(Act1BossScripts.MillerScript.Rest);
        MillerRecordedPoe2.Enabled = true;
        Assert.Null(Act1BossScripts.MillerScript.Phases[1].EnterBasicAction);
    }

    [Theory]
    [InlineData(1, 45)]
    [InlineData(2, 30)]
    [InlineData(3, 78)]
    public void Beira_stands_and_casts_one_spell_after_the_other(int seed, int cells)
    {
        BeiraRecordedPoe2.Enabled = true;
        if (Fight(Act1BossScripts.Beira, Act1BossScripts.BeiraScript, 200, cells, seed, until: 0.1) is not { } seen) return;
        string all = All(seen);
        Assert.All(seen.Acts, a => Assert.True(Math.Abs(a.Cells - cells) < 1.5, "she walked: " + a));
        var count = seen.Acts.GroupBy(a => a.Skill).ToDictionary(g => g.Key, g => g.Count());
        Assert.True(count.Values.Max() == count.GetValueOrDefault("HagBossIceSpearBarrage"), all);
        foreach (var (skill, below, most) in new[] { ("GTCarrionCroneWolfSummon", 0.87, 200), ("GTCarrionCroneIceSpikeField", 0.81, 45), ("GTCarrionCroneFrostWaves", 0.81, 50) })
        {
            Assert.All(seen.Acts.Where(a => a.Skill == skill), a => Assert.True(a.Life <= below + 0.01, a + "\n" + all));
            if (cells <= most) Assert.True(count.ContainsKey(skill), skill + "\n" + all);
        }
        // No spell of hers takes longer than the wolves' 4.24 s; the next one follows it at once.
        Assert.All(seen.Acts.Zip(seen.Acts.Skip(1)), p => Assert.True(p.Second.At - p.First.At < 4.6, $"{p.First} {p.Second}"));
        Assert.True(seen.Hurt.Count > 10, seen.Hurt.Count + "\n" + all);
    }

    // Recorded, she not rolling: the Miller never nearer than 10.7 and 9.3 cells (his own attacks' ways counted), the Rust King 11.5 and 8.8.
    [Theory]
    [InlineData(Act1BossScripts.Miller, 45, 1)]
    [InlineData(Act1BossScripts.Miller, 45, 2)]
    [InlineData(Act1BossScripts.RustKing, 45, 1)]
    [InlineData(Act1BossScripts.RustKing, 45, 2)]
    public void No_boss_comes_into_a_player_who_stands(string id, int cells, int seed)
    {
        MillerRecordedPoe2.Enabled = true;
        double least = double.PositiveInfinity, at = 0, nearest = 0;
        var script = id == Act1BossScripts.Miller ? Act1BossScripts.MillerScript : Act1BossScripts.RustKingScript;
        if (Fight(id, script, 90, cells, seed, until: 0.1, look: (s, _, t) =>
            {
                double d = Apart(s.MonsterCell(0, t), s.PlayerCellAt(t));
                if (d < least) (least, at) = (d, t);
                nearest = d;
            }) is not { } seen) return;
        Assert.True(least >= 8.7, $"{least:0.0} cells at {at:0.00}\n" + All(seen));
        Assert.True(least < 20, $"he never came: {least:0.0}, at the end {nearest:0.0}");
    }

    // The combo's clip strikes the ground at 3.76 s 31 cells ahead of him (radius 20) and at 3.91 s 54 cells ahead.
    [Fact]
    public void The_Rust_Kings_combo_ends_with_blows_on_the_ground()
    {
        if (!RustKingRecordedPoe2.Enabled) return;
        var combo = Act1BossScripts.RustKingScript.Phases[0].Moves.First(m => m.Effect == "RustKingMeleeCombo") with { CooldownSeconds = 100 };
        if (Fight(Act1BossScripts.RustKing, Act1BossScripts.RustKingScript with { Phases = [new BossPhasePoe2("one") { Moves = [combo] }] }, 12, 15, 1) is not { } seen) return;
        double at = Assert.Single(seen.Acts, a => a.Skill == "RustKingMeleeCombo").At;
        Assert.Contains(seen.Hurt, h => h - at is > 3.7 and < 3.85);
    }

    // His cells of that charge as recorded, one look each (28 Dec, 1.0.1), and hers at its start; she ended on 1198,503. Pushed straight away she would have ended six cells from there.
    [Theory]
    [InlineData(2, 0, 1)]
    [InlineData(0, 4.5, 7)]
    public void The_recorded_charge_puts_her_where_she_was(int direction, double least, double most)
    {
        (int X, int Y)[] his = [(1204, 520), (1204, 519), (1205, 518), (1206, 517), (1206, 516), (1207, 514), (1208, 513), (1209, 511), (1209, 510), (1210, 508), (1211, 507), (1212, 505), (1213, 504), (1214, 502)];
        (int X, int Y) she = (1204, 508), he = his[0];
        foreach (var look in his[1..])
            foreach (var cell in Poe2Projectiles.LineCells(he, look))
            {
                if (cell == he) continue;
                var aside = Poe2Shove.Aside(new(0, he, 8, 80), cell, [new(1, she, Poe2ClientReach.Player.Size, Poe2Shove.PlayerPushiness)], new(direction, (30, -56)))!;
                if (aside.Count > 0) she = aside[0].Cell;
                he = cell;
            }
        Assert.InRange(Apart(she, (1198, 503)), least, most);
    }

    // Only a charge's run has a direction of its own, and the Miller's is in the client's table.
    [Fact]
    public void The_Millers_row_pushes_sideways()
    {
        if (Data() is not { } data) return;
        var rows = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")).TableCharges;
        Assert.Equal((2, 0), (rows["34"].Push, rows["11"].Push));
    }

    // Recorded once (28 Dec, 1.0.1): his charge met her 32 degrees off his way; she slid aside, 8 cells from there, and he went by to 33 cells behind her. Of eleven charges
    // no other touched her. The real client did the same with ours, while our server took her along to the end, 33 cells: here she stands right in his way.
    [Theory]
    [InlineData("TCSwollenMillerCharge", 22, true)]
    [InlineData("TCSwollenMillerCharge", 30, true)]
    [InlineData("TCSwollenMillerChargeEnraged", 22, true)]
    [InlineData("TCSwollenMillerChargeEnraged", 30, true)]
    [InlineData("TCSwollenMillerCharge", 22, false)]
    public void The_Millers_charge_puts_her_aside_and_does_not_take_her_along(string charge, int cells, bool byRow)
    {
        bool was = InstanceSessionPoe2.ChargePushDirection;
        try
        {
            // (Without both rules, as it was: away from the cell he steps onto she comes off his way after some 30 cells.)
            InstanceSessionPoe2.ChargePushDirection = InstanceSessionPoe2.ShovesFromNewCell = byRow;
            var script = Act1BossScripts.MillerScript;
            var move = script.Phases.SelectMany(p => p.Moves).First(m => m.Effect == charge);
            (int X, int Y)? stood = null;
            var way = new List<string>();
            double began = double.NaN, pushed = 0, apart = 0, past = 0;
            if (Fight(Act1BossScripts.Miller, script with { Phases = [new BossPhasePoe2("one") { Moves = [move] }] }, 10, cells, 1, tick: 1 / 30.0, look: (s, seen, t) =>
            {
                // Recorded: 51 cells a second (nine charges). His script's stances, which this scene has not, bring him there; without them it is 30.
                s.MonsterSpeedScale = 1.7;
                if (seen.Acts.FirstOrDefault(a => a.Skill == charge) is not { } act || t > act.At + 2.4) return;
                (began, stood) = (act.At, stood ?? s.PlayerCellAt(t));
                var (he, she) = (s.MonsterCell(0, t), s.PlayerCellAt(t));
                (pushed, apart, past) = (Apart(stood.Value, she), Apart(he, she), she.X - he.X);
                way.Add($"{t - began:0.00} he {he} she {she}");
            }) is null) return;
            string all = string.Join('\n', way);
            Assert.False(double.IsNaN(began), "no charge");
            // (Dead ahead she is on his way for longer than the recorded 32 degrees off it: 17 cells, and he is past her.)
            if (byRow) Assert.True(pushed is > 2 and < 20 && past > 10, all);
            else Assert.True(pushed > 20 && apart < 16, all);      // (to where his run ends: with his clip's loop, past his goal)
        }
        finally { (InstanceSessionPoe2.ChargePushDirection, InstanceSessionPoe2.ShovesFromNewCell) = (was, true); }
    }

    // Recorded in two fights each: how far she was when a walk of his ended and the blow began (whole cells). Miller: backhand 11 to 13 (five), slap 15 (two), trample 15 to 17 (five);
    // Rust King: slash and claw 17 to 19 (eleven). The stop is the blow's own reach, no distance of the boss.
    [Theory]
    [InlineData(Act1BossScripts.Miller, "SwollenMillerMeleeBackhand", 11, 13)]
    [InlineData(Act1BossScripts.Miller, "SwollenMillerMeleeSlap", 15, 15)]
    [InlineData(Act1BossScripts.Miller, "SwollenMillerMeleeTrampleCombo", 15, 17)]
    [InlineData(Act1BossScripts.RustKing, "RustKingMeleeWeaponSlash", 17, 19)]
    [InlineData(Act1BossScripts.RustKing, "RustKingMeleeClawSwipe", 17, 19)]
    public void A_walk_ends_where_the_blow_reaches(string id, string blow, int least, int most)
    {
        MillerRecordedPoe2.Enabled = true;
        var script = id == Act1BossScripts.Miller ? Act1BossScripts.MillerScript : Act1BossScripts.RustKingScript;
        var move = script.Phases[0].Moves.First(m => m.Effect == blow);
        if (Fight(id, script with { Phases = [new BossPhasePoe2("one") { Moves = [move] }] }, 12, 45, 1) is not { } seen) return;
        var first = seen.Acts.First(a => a.Skill == blow);
        Assert.True(Math.Round(first.Cells) >= least && Math.Round(first.Cells) <= most, All(seen));
    }

    // Recorded: the wolves were her first action below 87 % in both fights, and one action late the second time they were ready.
    [Fact]
    public void Beira_calls_her_wolves_as_soon_as_she_may()
    {
        BeiraRecordedPoe2.Enabled = true;
        int first = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            if (Fight(Act1BossScripts.Beira, Act1BossScripts.BeiraScript, 14, 45, seed, from: 0.9, until: 0.82) is not { } seen) return;
            if (seen.Acts.FirstOrDefault(a => a.Life < 0.869)?.Skill == "GTCarrionCroneWolfSummon") first++;
        }
        Assert.True(first >= 7, first + " of 12");
    }

    // Recorded: of the dead wolves within 50 cells of the player up to two burst, 2.61 to 2.63 s after her action; none farther off.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 2)]
    public void Beira_bursts_two_of_the_corpses_near_the_player(int near, int burst)
    {
        BeiraRecordedPoe2.Enabled = true;
        var move = Act1BossScripts.BeiraScript.Phases[0].Moves.First(m => m.Effect == "EGCarrionCroneCorpseDetonate");
        var script = Act1BossScripts.BeiraScript with { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 100 }] }] };
        List<double> gone = [], shown = [];
        byte[] effect = new GameServer.Core.Protocol.Login.LoginWriter().U32(InstanceEntities.ObjectTypeHash(InstanceSessionPoe2.ReleasedEffectType)).ToArray();
        (int X, int Y)[] wolves = [.. Enumerable.Range(0, near).Select(k => (355, 390 + 5 * k)), (420, 400), (340, 455)];   // the player is at 355,400
        if (Fight(Act1BossScripts.Beira, script, 12, 45, 1, corpses: wolves, message: (t, m) =>
            {
                if (m[0] == 2 && m[1] == 0xfa) gone.Add(t);
                if (m[0] == 2 && m[1] == 0xf7 && m.AsSpan().IndexOf(effect) >= 0) shown.Add(t);
            }) is not { } seen) return;
        double act = Assert.Single(seen.Acts, a => a.Skill == "EGCarrionCroneCorpseDetonate").At;
        // On each a ball for 2 s, then the burst for 2 s.
        Assert.Equal(burst, shown.Count(t => t - act is > 0.55 and < 0.68));
        Assert.Equal(burst, shown.Count(t => t - act is > 2.55 and < 2.68));
        Assert.Equal(2 * burst, shown.Count);
        Assert.Equal(2 * burst, gone.Count(t => t - act is > 2.55 and < 2.72));      // the corpse and the ball
        Assert.Equal(burst, gone.Count(t => t - act is > 4.55 and < 4.72));
        Assert.Equal(3 * burst, gone.Count);
        Assert.True(seen.Hurt.Count > 0);
    }

    [Fact]
    public void Beira_needs_a_corpse_near_the_player_to_burst()
    {
        BeiraRecordedPoe2.Enabled = true;
        if (Fight(Act1BossScripts.Beira, Act1BossScripts.BeiraScript, 60, 45, 1, corpses: [(420, 400)]) is { } seen) Assert.DoesNotContain(seen.Acts, a => a.Skill == "EGCarrionCroneCorpseDetonate");
    }

    [Fact]
    public void Without_the_switch_Beira_is_the_guides()
    {
        BeiraRecordedPoe2.Enabled = false;
        Assert.Equal([1.0, 0.8], Act1BossScripts.BeiraScript.Phases.Select(p => p.EnterBelow));
        BeiraRecordedPoe2.Enabled = true;
        Assert.Equal([1.0, 0.87, 0.81], Act1BossScripts.BeiraScript.Phases.Select(p => p.EnterBelow));
    }

    // The client's Actor reads a death behind its fourteen bytes when there is no life (0x14253019a): row 6 Death, its first clip, over.
    [Fact]
    public void A_monster_that_lies_there_dead_carries_its_death()
    {
        var alive = new MonsterObjectPoe2(400, 400, 100, MonsterObjectPoe2.BaseComponents);
        byte[] a = alive.Blob(), d = (alive with { Dead = true }).Blob();
        byte[] death = [6, 0, 0, 0, 0, 0x80, 0x7f];
        Assert.Equal(a.Length + death.Length, d.Length);
        int at = d.AsSpan().LastIndexOf(death);
        Assert.True(at > 0);
        // Taken out, only the life differs.
        byte[] rest = [.. d[..at], .. d[(at + death.Length)..]];
        Assert.Equal(1, rest.Zip(a).Count(p => p.First != p.Second));
    }

}
