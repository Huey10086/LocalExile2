using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Bosses against the one recording of the official server (27 Dec 2026, 1.0.1; one fight each): what they do, from where, with what pauses, and
/// from which share of their life. (The Devourer: DevourerRecordedPoe2Tests.)</summary>
[Collection(SharedState.Name)]
public class BossesRecordedPoe2Tests : IDisposable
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
        (int X, int Y)[]? corpses = null)
    {
        if (Data() is not { } data) return null;
        string In(string file) => Path.Combine(data, file);
        var (clips, table, kinds) = (Poe2AnimationClips.Load(In("animation-clips.json")), Poe2Bosses.Load(In("bosses.json")), Poe2Monsters.Load(In("monster-varieties.json")));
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
            monsters: monsters, random: new Random(seed)) { AnimationClips = clips, BossTable = table, MonsterSkillsEnabled = true, VoiceLines = Poe2VoiceLines.Empty };
        s.OverrideBoss(id, script with { Intro = script.Intro! with { TriggerCells = 1000 }, Arena = null });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var life = (Array)typeof(InstanceSessionPoe2).GetField("_monsterLife", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        var walk = (DirectionWalk)typeof(InstanceSessionPoe2).GetProperty("Walk", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(s)!;
        object state = ((System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_bosses", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!)[0]!;
        var seen = new Seen([], [], []);
        double her = s.PlayerLife;
        for (double t = 0; t < seconds; t += 0.02)
        {
            double share = from + (until - from) * t / seconds;
            life.SetValue(Convert.ChangeType((int)(100_000 * share), life.GetType().GetElementType()!), 0);
            // (As a hit that takes him over the threshold of a phase does.)
            for (int next = Get<int>(state, "Phase") + 1; next < script.Phases.Count && share <= script.Phases[next].EnterBelow; next = script.Phases.Count) Set(state, "PendingPhase", next);
            if (keepsAway) walk.Place(s.MonsterCell(0, t).X - cells, 400, t);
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
            if (s.PlayerLife < her) seen.Hurt.Add(t);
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
        var kind = Poe2Monsters.Load(Path.Combine(data, "monster-varieties.json"))[id];
        var level = new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10);
        var monster = new Poe2Monster(id, 1, 3, new MonsterObjectPoe2(400, 400, 1000, MonsterObjectPoe2.BaseComponents), kind with { MaxAgroRange = 1, MinAgroRange = 1 }, level, new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 300, GridY: 400, Life: 1000), monsters: [monster]) { AnimationClips = Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json")) };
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
    public void The_Miller_engages_and_charges_enraged_from_three_fifths_of_his_life(int seed)
    {
        MillerRecordedPoe2.Enabled = true;
        if (Fight(Act1BossScripts.Miller, Act1BossScripts.MillerScript, 120, 45, seed, until: 0.1, keepsAway: true) is not { } seen) return;
        string all = All(seen);
        Assert.True(seen.Acts[0].Skill == "SwollenMillerEmptyActionEngage", all);
        Assert.True(seen.Acts[1].At - seen.Acts[0].At > 1.95, all);      // (then at once, or he runs after her for a melee: she keeps away)
        Assert.All(seen.Acts.Where(a => a.Skill == "TCSwollenMillerCharge"), a => Assert.True(a.Life > 0.59, all));
        Assert.All(seen.Acts.Where(a => a.Skill == "TCSwollenMillerChargeEnraged"), a => Assert.InRange(a.Life, 0, 0.61));
        foreach (string skill in new[] { "TCSwollenMillerCharge", "TCSwollenMillerChargeEnraged", "SwollenMillerSlam", "GTSwollenMillerZombieSummon" })
            Assert.True(seen.Acts.Any(a => a.Skill == skill), skill + "\n" + all);
        // The slam from where she stands, as far as 58 cells: he does not walk up to her first.
        Assert.True(seen.Acts.Any(a => a.Skill == "SwollenMillerSlam" && a.Cells > 40), all);
        Assert.All(seen.Acts.Where(a => a.Skill == "SwollenMillerSlam"), a => Assert.InRange(a.Cells, 0, 58));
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
        // No clip of his is longer than the raising's 2.5, the combo's 3.7 and a charge's 4.4 s.
        Assert.All(seen.Acts.Zip(seen.Acts.Skip(1)), p => Assert.True(p.Second.At - p.First.At < 5.5, $"{p.First} {p.Second}"));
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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Rust_King_takes_turns_and_raises_his_army_twice(int seed)
    {
        if (!RustKingRecordedPoe2.Enabled || Fight(Act1BossScripts.RustKing, Act1BossScripts.RustKingScript, 92, 12, seed, until: 0.02) is not { } seen) return;
        string all = All(seen);
        var army = seen.Acts.Where(a => a.Skill == "RustKingBossSummonSkeletonsGT").ToList();
        Assert.True(army.Count == 2, all);
        Assert.InRange(army[0].Life, 0.5, 0.66);
        Assert.InRange(army[1].Life, 0.15, 0.29);
        foreach (string turn in new[] { "RustKingMeleeClawSwipe", "RustKingMeleeWeaponSlash" })
        {
            Assert.DoesNotContain(seen.Acts.Zip(seen.Acts.Skip(1)), p => p.First.Skill == turn && p.Second.Skill == turn);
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
        var kind = Poe2Monsters.Load(Path.Combine(data, "monster-varieties.json"))[id];
        var level = new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10);
        var monster = new Poe2Monster(id, 1, 3, new MonsterObjectPoe2(400, 400, 1000, MonsterObjectPoe2.BaseComponents), kind, level, null);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 400, Life: 1000), monsters: [monster]) { AnimationClips = Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json")) };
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
