using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>Every boss with a phase or a next form, brought from phase to phase by hits that would kill him: he is held at each threshold,
/// enters every phase in its order and takes up nothing of the phase before. Skipped without the generated data (data/poe2). What each change
/// does is written to the file that Game_POE2_BOSS_PHASES names (the table over all bosses).</summary>
[Collection(SharedState.Name)]
// (BossTapers = false: these scenes count the life each hit leaves, or kill in one blow, within a fight's first six seconds; the taper has its own tests, BossSharedPoe2Tests.)
public class BossPhaseChangesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const int X = 400, Y = 400, Life = 100_000, Deadly = 50_000_000;
    const double Step = 0.05;

    sealed record Did(double At, string What);

    sealed record Change(string Form, int Phase, string Name, double Below, double HeldSeconds, string? HeldBy, double? UnhurtSeconds, bool Entered,
        IReadOnlyList<Did> Actions, IReadOnlyList<string> OldMoves, IReadOnlyList<double> HitsBeforeTheFirstAction, IReadOnlyList<string> Messages, int LifeAfter);

    sealed record PhaseRow(string Name, double Below, IReadOnlyList<string?> Moves, IReadOnlyList<string> States, string? EnterEffect, string? EnterBasicAction,
        double EnterSeconds, double UntargetableSeconds, bool Ballista, bool OnEnter, bool Change);

    sealed record Row(string Boss, string Script, string? Next, bool BesideNext, bool CannotDie, IReadOnlyList<string> Adds, IReadOnlyList<PhaseRow> Phases,
        IReadOnlyList<Change> Changes);

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    sealed class World(string data)
    {
        string In(string file) => Path.Combine(data, file);
        public readonly Poe2AnimationClips Clips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json"));
        public readonly Poe2Bosses Table = TablesPoe2.Bosses(Path.Combine(data, "bosses.json"));
        readonly IReadOnlyDictionary<string, Poe2BossesLate.Boss> _late = TablesPoe2.Late(Path.Combine(data, "bosses-late.json"));
        readonly List<Poe2Monsters.LevelStats> _levels = [.. Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10))];
        Dictionary<string, Poe2Monsters.Variety>? _kinds;

        public Dictionary<string, Poe2Monsters.Variety> Kinds => _kinds ??= Load();

        Dictionary<string, Poe2Monsters.Variety> Load()
        {
            var kinds = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
                if (File.Exists(In(name)))
                    foreach (var (id, v) in TablesPoe2.Varieties(In(name))) kinds.TryAdd(id, v);
            return kinds;
        }

        public (BossScriptPoe2 Script, string By) ScriptOf(Poe2Bosses.Boss boss) => InstanceSessionPoe2.BossScripts.Find(boss.Id) is { } own
            ? (own, _late.ContainsKey(boss.Id) && own.Phases.Count > 0 && Poe2BossesLate.PhasesOf(_late[boss.Id]).Count > 0 ? "late" : "own")
            : _late.TryGetValue(boss.Id, out var record) && InstanceSessionPoe2.LikeCampaign(InstanceSessionPoe2.BossScripts, record, InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, _levels))) is var made
                && made.Phases.Any(p => p.Moves.Count > 0) ? (made, "late") : (BossScriptPoe2.FromData(boss), "data");

        public List<(Poe2Bosses.Boss Boss, BossScriptPoe2 Script)> Forms(Poe2Bosses.Boss first)
        {
            var forms = new List<(Poe2Bosses.Boss Boss, BossScriptPoe2 Script)>();
            for (var boss = first; boss is not null && Kinds.ContainsKey(boss.Id) && forms.All(f => f.Boss.Id != boss.Id);
                boss = forms[^1].Script.NextVariety is { } next ? Table.Find(next) : null)
                forms.Add((boss, ScriptOf(boss).Script));
            return forms;
        }

        public Poe2Monster Made(string id, int x, bool dormant)
        {
            var kind = Kinds[id];
            var attack = new Poe2Monsters.Attack(1000, 1000, 1000, kind.MaximumAttackDistance, 1, 1);
            var states = kind.SharedStates is { Length: > 0 } own ? own : ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"];
            return new(id, 1, 10, new MonsterObjectPoe2(x, Y, Life, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
                Skills: Table.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 10, attack) : null),
                kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents }, _levels[9], attack) { Dormant = dormant };
        }

        public InstanceSessionPoe2 Session(List<(Poe2Bosses.Boss Boss, BossScriptPoe2 Script)> forms, int seed, bool together = false)
        {
            var monsters = forms.Select((f, n) => Made(f.Boss.Id, X, n > 0 && !together)).ToList();
            monsters.AddRange(forms.SelectMany(f => f.Script.Adds).Where(a => Kinds.ContainsKey(a.Variety) && forms.All(f => f.Boss.Id != a.Variety))
                .SelectMany(a => Enumerable.Repeat(a.Variety, Math.Min(a.Count, 6))).Select(a => Made(a, X, true)));
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: X - 10, GridY: Y, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: monsters, random: new Random(seed)) { BossTapers = false, AreaPushes = false, AnimationClips = Clips, MonsterSkillsEnabled = true, BossTable = Table, GroundEffectsEnabled = true };
            foreach (var (boss, script) in forms) s.OverrideBoss(boss.Id, script);
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
    }

    static string Name(Poe2Bosses.Boss boss, uint id) =>
        id >= ActorSkillsPoe2.FirstSkillId && id - ActorSkillsPoe2.FirstSkillId < boss.Skills.Count ? boss.Skills[(int)(id - ActorSkillsPoe2.FirstSkillId)].Id
        : BossBasicActionsPoe2.Hash16.FirstOrDefault(h => ActorSkillsPoe2.BasicActionId(h.Value) == id).Key ?? $"0x{id:x}";

    // The action the message starts for the i-th monster, or null.
    static string? Action(byte[] m, int i, Poe2Bosses.Boss boss) =>
        BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1001 + i
            ? Name(boss, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7))) : null;

    static void Hit(InstanceSessionPoe2 s, int i, int damage, double t) { foreach (var _ in s.DamageMonsterQuietly(i, damage, t)) { } }

    static List<Change> Play(World world, List<(Poe2Bosses.Boss Boss, BossScriptPoe2 Script)> forms, int seed, List<string> failures)
    {
        var s = world.Session(forms, seed);
        var changes = new List<Change>();
        double t = 0;
        IReadOnlyList<byte[]> Tick() { var sent = s.Tick(t).ToList(); t += Step; return sent; }
        for (int i = 0; i < forms.Count; i++)
        {
            var (boss, script) = forms[i];
            string who = boss.Id[(boss.Id.LastIndexOf('/') + 1)..];
            double woke = double.NaN, unhurtTo = double.NaN;
            void Arrives()
            {
                if (s.IsDormant(i)) return;
                if (double.IsNaN(woke)) woke = t;
                if (s.BossUnhurt(i, t)) unhurtTo = t;
            }
            for (double to = t + 30; t < to && (s.IsDormant(i) || !s.BossFighting(i)); Arrives()) Tick();
            if (s.IsDormant(i) || !s.BossFighting(i)) { failures.Add($"{who}: does not begin to fight"); break; }
            // How long the form cannot be hurt as it arrives (0: at once).
            double came = t;
            double? hurt = null;
            for (; t < came + 60 && hurt is null; Tick())
            {
                Arrives();
                int before = s.MonsterLife(i);
                Hit(s, i, 1, t);
                if (s.MonsterLife(i) < before) hurt = Math.Round(t - came, 2);
            }
            if (hurt is null) failures.Add($"{who}: cannot be hurt a minute after he came");
            double rises = double.IsNaN(unhurtTo) ? 0 : Math.Round(unhurtTo + Step - woke, 2);
            changes.Add(new(who, 0, script.Phases.Count > 0 ? script.Phases[0].Name : "", 1, 0, null, rises, true, [], [], [], [], s.MonsterLife(i)));
            for (int p = 1; p < script.Phases.Count; p++)
            {
                var phase = script.Phases[p];
                if (phase.PartnerDies is not null) break;     // (its own test)
                // The worst moment for the wait: an action has just begun.
                string? held = null;
                for (double to = t + 12; t < to && held is null;) foreach (var m in Tick()) held = Action(m, i, boss) ?? held;
                for (double to = t + 30; t < to && s.BossUnhurt(i, t);) Tick();      // (Diamora's intermission is longer than the 12 s looked at)
                int floor = (int)Math.Ceiling(phase.EnterBelow * Life), hold = Math.Max(1, floor);
                if (s.BossPhase(i) != p - 1) { failures.Add($"{who}: phase {s.BossPhase(i)} before the hit to phase {p}"); break; }
                s.SetMonsterLife(i, Math.Min(Life, floor + Life / 50));
                double at = t;
                if (!phase.IsChange)
                {
                    // A step holds nobody.
                    Hit(s, i, Life / 50 + 1, t);
                    if (s.MonsterLife(i) != floor - 1) failures.Add($"{who}: a hit over the step {phase.Name} ({phase.EnterBelow}) leaves {s.MonsterLife(i)}, not {floor - 1}");
                    hold = s.MonsterLife(i);
                }
                else Hit(s, i, Deadly, t);
                if (phase.IsChange && phase.HoldAtThreshold && s.MonsterLife(i) != hold) failures.Add($"{who}: a deadly hit above {phase.Name} ({phase.EnterBelow}) leaves {s.MonsterLife(i)}, not {hold}");
                if (phase.IsChange) Hit(s, i, Deadly, t);
                if (phase.HoldAtThreshold && s.MonsterLife(i) != hold) failures.Add($"{who}: a second hit takes him past {phase.Name}");
                IReadOnlyList<byte[]> sent = [];
                for (; t < at + 60 && s.BossPhase(i) < p;) sent = Tick();
                bool entered = s.BossPhase(i) == p;
                if (!entered) { failures.Add($"{who}: does not enter {phase.Name} ({phase.EnterBelow}) in 60 s"); }
                double begun = t - Step;
                // (A leap or a charge ends first: the Rathbreaker's, 2.7 s, is the longest. Before a change with a clip of its own every action does, as
                // long as its clip in the client: the Beast's slam, 6.7 s, is the longest.)
                bool ownClip = phase.EnterEffect is not null || BossBasicActionsPoe2.ForPhase(boss.Id, phase, world.Clips.VarietyOf(boss.Id)?.Stance) is not null;
                double most = ownClip && boss.Skills.FirstOrDefault(k => k.Id == held) is { Animation: { } key } played
                    ? Math.Max(4, Math.Max(world.Clips.KeyLengthMs(boss.Id, key) ?? 0, played.CastMs) / 1000.0 + 0.5) : 4;
                if (phase.IsChange && begun - at > most) failures.Add($"{who}: is held {begun - at:0.0} s at {phase.Name} by {held}");
                var (actions, old, hits, messages) = (new List<Did>(), new List<string>(), new List<double>(), new List<string>());
                bool over = script.NextVariety is not null && p == script.Phases.Count - 1 && !script.FightsBesideNext;
                double? unhurt = null;
                int player = s.PlayerLife;
                bool acted = false;
                while (entered && t < begun + 12)
                {
                    foreach (var m in sent)
                    {
                        if (Action(m, i, boss) is { } act)
                        {
                            actions.Add(new(Math.Round(t - Step - begun, 2), act));
                            if (phase.Moves.All(x => (x.Effect ?? x.Name) != act) && act != phase.EnterEffect && !act.StartsWith("ChangeToStance", StringComparison.Ordinal)
                                && script.Phases.Take(p).Any(q => q.Moves.Any(x => x.Effect == act))) old.Add(act);
                            acted |= act != phase.EnterEffect && phase.Moves.Any(x => x.Effect == act);
                        }
                        ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                        if (id is 0x2f7 or 0x2fa or 0x2f9 && t - Step - begun < 6) messages.Add($"{t - Step - begun:0.00} 0x{id:x} {BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) - 0x1001}");
                    }
                    if (!acted && s.PlayerLife < player) hits.Add(Math.Round(t - Step - begun, 2));
                    player = s.PlayerLife;
                    if (over && !s.IsDormant(i + 1)) break;
                    int before = s.MonsterLife(i);
                    if (unhurt is null && before > 2)
                    {
                        Hit(s, i, 1, t);
                        if (s.MonsterLife(i) < before) unhurt = Math.Round(t - begun, 2);
                    }
                    sent = Tick();
                }
                if (old.Count > 0) failures.Add($"{who}: in {phase.Name} he uses {string.Join(", ", old.Distinct())} of the phase before");
                changes.Add(new(who, p, phase.Name, phase.EnterBelow, Math.Round(begun - at, 2), held, unhurt, entered, actions, old, hits, [.. messages.Take(12)], s.MonsterLife(i)));
                if (!entered) return changes;
            }
            if (i + 1 >= forms.Count) break;
            if (!s.IsDormant(i + 1)) continue;
            // The next form comes with the death of this one.
            for (double to = t + 60; t < to && s.IsDormant(i + 1);) { Hit(s, i, Deadly, t); Tick(); }
            if (s.IsDormant(i + 1)) { failures.Add($"{who}: {forms[i + 1].Boss.Id} does not come"); break; }
        }
        // The last form dies of a hit past its last threshold.
        if (failures.Count == 0 && forms.Count > 0)
        {
            int last = forms.Count - 1;
            for (double to = t + 60; t < to && s.MonsterLife(last) > 1;) { Hit(s, last, Deadly, t); Tick(); }
            if (s.MonsterLife(last) > 1) failures.Add($"{forms[last].Boss.Id}: cannot be killed in his last phase");
        }
        return changes;
    }

    [Fact]
    public void No_hit_skips_a_phase_of_any_boss_and_no_move_of_the_phase_before_goes_on()
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        string? to = Environment.GetEnvironmentVariable("Game_POE2_BOSS_PHASES");
        var rows = new List<Row>();
        var failures = new List<string>();
        int played = 0;
        foreach (var boss in world.Table.All)
        {
            var (script, by) = world.ScriptOf(boss);
            var changes = new List<Change>();
            if (world.Kinds.ContainsKey(boss.Id) && (script.Phases.Count > 1 || script.NextVariety is not null))
            {
                played++;
                foreach (int seed in to is null ? [1] : (int[])[1, 2, 3])
                {
                    var own = new List<string>();
                    changes.AddRange(Play(world, world.Forms(boss), seed, own));
                    failures.AddRange(own.Select(f => $"{boss.Id} (seed {seed}): {f}"));
                }
            }
            rows.Add(new(boss.Id, by, script.NextVariety, script.FightsBesideNext, script.CannotDie, [.. script.Adds.Select(a => $"{a.Variety} x{a.Count}")],
                [.. script.Phases.Select((p, n) => new PhaseRow(p.Name, p.EnterBelow, [.. p.Moves.Select(m => m.Effect ?? m.Name)], [.. p.States.Select(x => $"{x.State}={x.Value}")],
                    p.EnterEffect, BossBasicActionsPoe2.ForPhase(boss.Id, p, world.Clips.VarietyOf(boss.Id)?.Stance), p.EnterSeconds, p.UntargetableSeconds, p.NeedsBallista,
                    p.OnEnter is not null, p.IsChange))], changes));
        }
        if (to is { Length: > 0 }) File.WriteAllText(to, JsonSerializer.Serialize(new { Rows = rows, Failures = failures }));
        Assert.True(played > 40, $"only {played} bosses with phases");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(60)));
    }

    // A deadly hit on a boss with his full life: he stops at the first real change of his fight, else he dies of it.
    [Fact]
    public void A_deadly_hit_from_full_life_stops_at_the_first_real_change_and_at_no_step()
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var failures = new List<string>();
        int stopped = 0, died = 0;
        foreach (var boss in world.Table.All.Where(b => world.Kinds.ContainsKey(b.Id)))
        {
            var forms = world.Forms(boss);
            var script = forms[0].Script;
            var s = world.Session(forms, 1);
            double t = 0;
            for (; t < 90 && (!s.BossFighting(0) || s.BossUnhurt(0, t)); t += Step) s.Tick(t).ToList();
            if (!s.BossFighting(0) || s.BossUnhurt(0, t)) { failures.Add($"{boss.Id}: cannot be hurt in 90 s"); continue; }
            s.SetMonsterLife(0, Life);
            Hit(s, 0, Deadly, t);
            int left = s.MonsterLife(0);
            if (script.Phases.Skip(1).FirstOrDefault(p => p.IsChange && p.HoldAtThreshold && p.PartnerDies is null) is { } change)
            {
                stopped++;
                int hold = Math.Max(1, (int)Math.Ceiling(change.EnterBelow * Life));
                if (left != hold) failures.Add($"{boss.Id}: {left} left, not the {hold} of {change.Name}");
            }
            else if (script.CannotDie ? left != 1 : left > 0) failures.Add($"{boss.Id}: {left} left of one with no change");
            else died++;
        }
        Assert.True(stopped > 25 && died > 100, $"{stopped} stopped, {died} died");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(60)));
    }

    // Real play: blow after blow from his full life, small ones (2 % of it) or each more than all he has. His life never lies below a
    // real change he has not entered, and he goes through every one of them in order.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blow_after_blow_every_boss_goes_through_each_of_his_real_changes(bool great)
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var failures = new List<string>();
        int bosses = 0, entered = 0;
        foreach (var boss in world.Table.All.Where(b => world.Kinds.ContainsKey(b.Id)))
        {
            var forms = world.Forms(boss);
            var phases = forms[0].Script.Phases;
            // (The Prisoner's kneel needs a bolt of the arena's ballistas; a partner's death is no share of his life.)
            var changes = Enumerable.Range(1, Math.Max(0, phases.Count - 1)).TakeWhile(p => !phases[p].NeedsBallista)
                .Where(p => phases[p].IsChange && phases[p].HoldAtThreshold && phases[p].PartnerDies is null).ToList();
            if (changes.Count == 0) continue;
            bosses++;
            var s = world.Session(forms, 1);
            var seen = new HashSet<int>();
            double next = 0;
            for (double t = 0; t < 400 && seen.Count < changes.Count; t += Step)
            {
                s.Tick(t).ToList();
                if (s.IsDormant(0) || !s.BossFighting(0)) { if (t > 90) break; continue; }
                if (t >= next) { next = t + 0.36; Hit(s, 0, great ? Deadly : Life / 50, t); }
                int phase = s.BossPhase(0);
                foreach (int p in changes.Where(p => p <= phase)) seen.Add(p);
                if (changes.Where(p => p > phase).Cast<int?>().FirstOrDefault() is not { } ahead) continue;
                int hold = Math.Max(1, (int)Math.Ceiling(phases[ahead].EnterBelow * Life));
                if (s.MonsterLife(0) >= hold) continue;
                failures.Add($"{boss.Id}: {s.MonsterLife(0)} left in phase {phase}, below the {hold} of {phases[ahead].Name}");
                break;
            }
            entered += seen.Count;
            if (seen.Count < changes.Count) failures.Add($"{boss.Id}: entered {string.Join(", ", seen)} of {string.Join(", ", changes)}");
        }
        Assert.True(bosses > 25 && entered >= bosses, $"{bosses} bosses, {entered} changes");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(60)));
    }

    // Two bosses of one fight: nothing changes at any share of the survivor's life, and all of it when the other one dies. The Sentinels are whole again 10 s later.
    [Theory]
    [InlineData("Metadata/Monsters/MastodonBoss/MastodonBoss", "Metadata/Monsters/BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBoss", false)]
    [InlineData("Metadata/Monsters/BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBoss", "Metadata/Monsters/MastodonBoss/MastodonBoss", false)]
    [InlineData("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBoss__", "Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBoss__", true)]
    [InlineData("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBoss__", "Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBoss__", true)]
    [InlineData("Metadata/Monsters/Conquerors/Bosses/SentinelMaceConquerorsBossEndGame", "Metadata/Monsters/Conquerors/Bosses/SentinelUnarmedConquerorsBossEndGame", true)]
    [InlineData("Metadata/Monsters/Conquerors/Bosses/SentinelUnarmedConquerorsBossEndGame", "Metadata/Monsters/Conquerors/Bosses/SentinelMaceConquerorsBossEndGame", true)]
    public void The_death_of_one_boss_of_two_changes_the_other(string survivor, string other, bool heals)
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var s = world.Session([.. new[] { survivor, other }.Select(id => world.Table.Find(id)!).Select(b => (b, world.ScriptOf(b).Script))], 1, together: true);
        double t = 0;
        void Run(double seconds, Func<bool>? until = null) { for (double to = t + seconds; t < to && until?.Invoke() != true; t += Step) s.Tick(t).ToList(); }
        Run(60, () => s.BossFighting(0) && s.BossFighting(1) && !s.BossUnhurt(0, t) && !s.BossUnhurt(1, t));
        Assert.True(s.BossFighting(0) && s.BossFighting(1));
        Hit(s, 0, Life * 9 / 10, t);
        Run(20);
        Assert.Equal((0, Life / 10), (s.BossPhase(0), s.MonsterLife(0)));
        Hit(s, 1, Deadly, t);
        Assert.Equal(0, s.MonsterLife(1));
        Run(30, () => s.BossPhase(0) == 1);
        Assert.Equal(1, s.BossPhase(0));
        Run(9.5);
        Assert.Equal(Life / 10, s.MonsterLife(0));
        Run(1);
        Assert.Equal(heals ? Life : Life / 10, s.MonsterLife(0));
        Hit(s, 0, Deadly, t);
        Assert.Equal(0, s.MonsterLife(0));
    }

    // LEAGUE-07: killing both Sigbert and Godwin in one tick starts no survivor change, and a reset brings both back.
    [Fact]
    public void Sigbert_and_Godwin_both_dead_in_one_tick_starts_no_change_and_reset_brings_both_back()
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        string[] pair = [
            "Metadata/Monsters/Conquerors/Bosses/SentinelMaceConquerorsBossEndGame",
            "Metadata/Monsters/Conquerors/Bosses/SentinelUnarmedConquerorsBossEndGame",
        ];

        // 1. Both killed in the same tick: neither transitions to phase 1 or plays its enrage.
        var bothDead = world.Session([.. pair.Select(id => world.Table.Find(id)!).Select(b => (b, world.ScriptOf(b).Script))], 1, together: true);
        double t = 0;
        for (; t < 60 && !(bothDead.BossFighting(0) && bothDead.BossFighting(1) && !bothDead.BossUnhurt(0, t) && !bothDead.BossUnhurt(1, t)); t += Step)
            bothDead.Tick(t).ToList();
        Assert.True(bothDead.BossFighting(0) && bothDead.BossFighting(1));
        Hit(bothDead, 0, Deadly, t);
        Hit(bothDead, 1, Deadly, t);
        Assert.Equal((0, 0), (bothDead.MonsterLife(0), bothDead.MonsterLife(1)));
        var b0 = world.Table.Find(pair[0])!;
        var b1 = world.Table.Find(pair[1])!;
        for (double to = t + 15; t < to; t += Step)
        {
            foreach (var m in bothDead.Tick(t))
            {
                Assert.NotEqual("EAAMarakethSentinelMaceBossEnrage", Action(m, 0, b0));
                Assert.NotEqual("EAAMarakethSentinelUnarmedBossEnrage", Action(m, 1, b1));
            }
        }
        Assert.Equal((0, 0), (bothDead.BossPhase(0), bothDead.BossPhase(1)));

        // 2. Arena reset brings both damaged bosses back to full life and phase 0.
        var reset = world.Session([.. pair.Select(id => world.Table.Find(id)!).Select(b => (b, world.ScriptOf(b).Script))], 1, together: true);
        double rt = 0;
        for (; rt < 60 && !(reset.BossFighting(0) && reset.BossFighting(1) && !reset.BossUnhurt(0, rt) && !reset.BossUnhurt(1, rt)); rt += Step)
            reset.Tick(rt).ToList();
        Hit(reset, 0, Life / 2, rt);
        Hit(reset, 1, Life / 2, rt);
        Assert.Equal((Life / 2, Life / 2), (reset.MonsterLife(0), reset.MonsterLife(1)));
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ResetBosses",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(reset, [rt])!).ToList();
        Assert.False(reset.BossFighting(0));
        Assert.False(reset.BossFighting(1));
        Assert.Equal((Life, Life), (reset.MonsterLife(0), reset.MonsterLife(1)));
        Assert.Equal((0, 0), (reset.BossPhase(0), reset.BossPhase(1)));

        // 3. Gothic campaign/standalone variants of Sigbert and Godwin also resolve their partner phase rules.
        foreach (string id in new[]
        {
            "Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBossGothic",
            "Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBossGothic",
        })
        {
            var phase = Assert.Single(Poe2BossesLate.PhasesOf(new Poe2BossesLate.Boss(id, 0, id, [])));
            Assert.NotNull(phase.Partner);
        }
    }

    // The map copy of a campaign boss with an own script goes through his phases, with its own moves.
    [Theory]
    [InlineData("CrowBell/CrowBellBossMap_", new[] { 1, .85, .5 })]
    [InlineData("MastodonBoss/MastodonBossMAP", new[] { 1.0, 0 })]
    public void A_map_copy_has_the_phases_of_the_campaign_s_boss(string id, double[] shares)
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var script = world.ScriptOf(world.Table.Find("Metadata/Monsters/" + id)!).Script;
        Assert.Equal(shares, script.Phases.Select(p => p.EnterBelow));
        Assert.All(script.Phases, p => Assert.NotEmpty(p.Moves));
        if (shares.Length != 3) return;
        Assert.DoesNotContain(script.Phases[0].Moves, m => m.Effect!.StartsWith("CrowbellBell", StringComparison.Ordinal) || m.Effect.EndsWith("Enraged", StringComparison.Ordinal));
        Assert.Contains(script.Phases[1].Moves, m => m.Effect == "CrowbellMeleeComboEnraged");
        Assert.Contains(script.Phases[2].Moves, m => m.Effect == "CrowbellMeleeBellSwipe");
    }

    // Balbala hides at the edge from 90 % on; found, or after 25 s, she slams the ground under herself and fights on.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Balbala_hides_at_the_edge_and_slams_as_she_is_found(bool seeks)
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var boss = world.Table.Find("Metadata/Monsters/Balbala/Balbala")!;
        var s = world.Session([(boss, world.ScriptOf(boss).Script)], 1);
        double t = 0;
        for (; t < 60 && (!s.BossFighting(0) || s.BossUnhurt(0, t)); t += Step) Assert.DoesNotContain(s.Tick(t).ToList(), m => Action(m, 0, boss) == InstanceSessionPoe2.BalbalaVanishes);
        Hit(s, 0, Life / 5, t);
        double gone = double.NaN, slam = double.NaN, burst = double.NaN;
        (int X, int Y) place = default;
        var after = new List<string>();
        var states = new List<string>();
        for (double to = t + 200; t < to && !(t > slam + 20); t += Step)
        {
            if (seeks && t > gone + 1.5 && double.IsNaN(slam))
            {
                var at = s.PlayerCellAt(t);
                s.Handle(HeldSkillsPoe2Tests.Move(Math.Sign(place.X - at.X), Math.Sign(place.Y - at.Y)), t);
            }
            foreach (var m in s.Tick(t).ToList())
            {
                if (Action(m, 0, boss) is { } act)
                {
                    if (act == InstanceSessionPoe2.BalbalaVanishes && double.IsNaN(gone)) gone = t;
                    else if (act == InstanceSessionPoe2.BalbalaFound) slam = t;
                    else if (!double.IsNaN(gone)) (double.IsNaN(slam) ? states : after).Add(act);
                }
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == 0x1f9 && double.IsNaN(burst) && t > slam) burst = t;
            }
            if (t > gone + 1.1 && place == default) place = s.MonsterCell(0, t);
        }
        Assert.Equal(["ChangeToStance4"], states);
        Assert.True(Math.Sqrt(Math.Pow(place.X - X, 2) + Math.Pow(place.Y - Y, 2)) is > 36 and < 44, $"{place}");
        if (seeks) Assert.InRange(slam - gone, 1.2, 15); else Assert.InRange(slam - gone, 25.9, 26.5);
        Assert.InRange(burst - slam, 0.9, 1.05);
        Assert.Equal("ChangeToStance1", after[0]);
        Assert.True(after.Count > 1 && !after.Contains(InstanceSessionPoe2.BalbalaVanishes), string.Join(", ", after));
    }

    // The Putrid Wolf's fog circle: by time, whatever his life; he cannot be hurt in it, dashes after each of the poem's six lines, and leaps back in.
    [Fact]
    public void The_wolf_s_fog_circle_comes_by_time_with_a_dash_after_each_line()
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var boss = world.Table.Find(Act1BossScripts.PutridWolf)!;
        var s = world.Session([(boss, world.ScriptOf(boss).Script)], 1);
        double t = 0, first = double.NaN, howl = double.NaN, second = double.NaN, leap = double.NaN;
        var dashes = new List<double>();
        var blows = new List<double>();
        var unhurt = new List<double>();
        for (; t < 200 && double.IsNaN(second); t += Step)
        {
            foreach (var m in s.Tick(t).ToList())
            {
                if (Action(m, 0, boss) is { } act)
                {
                    if (act == Act1BossScripts.FogFade) { if (double.IsNaN(howl)) howl = t; else second = t; }
                    if (act == Act1BossScripts.FogLeap && double.IsNaN(leap)) leap = t;
                }
                if (t > howl + 6 && t < howl + 30.5 && BinaryPrimitives.ReadUInt16BigEndian(m) == 0x1f9) dashes.Add(t - howl);
                if (t > howl + 6 && t < howl + 30.5 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionHitId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1001) blows.Add(t - howl);
            }
            if (double.IsNaN(first) && s.BossFighting(0)) first = t;
            if (t > howl && t < howl + 40 && s.BossUnhurt(0, t)) unhurt.Add(t - howl);
        }
        Assert.InRange(howl - first, 20, 30);
        Assert.True(dashes.Count == 6, $"dashes at {string.Join(", ", dashes.Select(p => p.ToString("0.00")))}");
        // (Who stands in it is struck by him once a dash and by nothing else of his; the wolves strike for themselves.)
        Assert.True(blows.Count == 6 && blows.Zip(dashes).All(p => p.First - p.Second is >= 0 and <= 1.15), $"blows {string.Join(" ", blows)}; dashes {string.Join(" ", dashes)}");
        Assert.InRange(dashes[0], 9.2, 9.6);
        Assert.InRange(dashes[^1] - dashes[0], 19.8, 20.2);
        Assert.InRange(unhurt[0], 4.5, 4.8);
        Assert.InRange(unhurt[^1], 30.2, 30.5);
        Assert.InRange(leap - howl, 30.3, 31.5);
        Assert.InRange(second - howl, 80, 90);
    }

    // The cocoon of the Beast's second form: three rings and the burst, each shown, no hit gets in until then, and he fights on in his first stance after it.
    [Fact]
    public void The_beast_s_cocoon_lets_nothing_in_until_it_bursts()
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var boss = world.Table.Find(InstanceSessionPoe2.BeastTwo)!;
        var s = world.Session([(boss, world.ScriptOf(boss).Script)], 1);
        double t = 0;
        for (; t < 60 && (!s.BossFighting(0) || s.BossUnhurt(0, t)); t += Step)
            Assert.DoesNotContain(s.Tick(t).ToList(), m => Action(m, 0, boss) == InstanceSessionPoe2.BeastCocoon);
        int full = s.MonsterLife(0);
        Hit(s, 0, Deadly, t);
        Assert.True(s.MonsterLife(0) == Life / 2, $"{s.MonsterLife(0)} left of {full}, phase {s.BossPhase(0)}, at {t:0.00}, fights {s.BossFighting(0)}, unhurt {s.BossUnhurt(0, t)}");
        double from = double.NaN, hurt = double.NaN;
        var after = new List<string>();
        var parts = new List<double>();
        for (double to = t + 60; t < to && (double.IsNaN(from) || t < from + 30); t += Step)
            foreach (var m in s.Tick(t).ToList())
            {
                if (Action(m, 0, boss) is { } act) { if (act == InstanceSessionPoe2.BeastCocoon) from = t; else if (!double.IsNaN(from)) after.Add(act); }
                if (!double.IsNaN(from) && t < from + 17 && BinaryPrimitives.ReadUInt16BigEndian(m) == 0x1f9) parts.Add(t - from);
                if (double.IsNaN(from) || !double.IsNaN(hurt)) continue;
                int before = s.MonsterLife(0);
                Hit(s, 0, 1, t);
                if (s.MonsterLife(0) < before) hurt = t - from;
            }
        Assert.InRange(hurt, 15.4, 23);     // (looked at with each message only)
        Assert.True(parts.Count == 4, $"parts at {string.Join(", ", parts.Select(p => p.ToString("0.00")))}; then {string.Join(", ", after)}; hurt {hurt}");
        Assert.InRange(parts[0], 6.9, 7.1);
        Assert.True(after[0] == "ChangeToStance1", string.Join(", ", after));
        Assert.True(after.Count > 1 && after.Skip(1).All(a => a != InstanceSessionPoe2.BeastCocoon), string.Join(", ", after));
    }

    // One action after the other, as long as each one's clip. Recorded 2026-12-27 (our client): the Miller's change ran 2.51 s, his charge was sent 1.03 s after it, and the client never began it. Every
    // boss whose stance change has a clip (but the change to stance 1, which is his entrance): nothing else of his is sent before that clip is over (but what is told together with it).
    // (By the Miller's script from the guides: as recorded he changes no stance.)
    [Fact]
    public void No_action_is_sent_before_the_clip_of_a_stance_change_is_over()
    {
        bool recorded = MillerRecordedPoe2.Enabled;
        MillerRecordedPoe2.Enabled = false;
        InstanceSessionPoe2.RebuildBossScripts();
        try { NoActionBeforeTheEndOfAChange(); }
        finally
        {
            MillerRecordedPoe2.Enabled = recorded;
            InstanceSessionPoe2.RebuildBossScripts();
        }
    }

    static void NoActionBeforeTheEndOfAChange()
    {
        if (Root() is not { } data) return;
        var world = new World(data);
        var failures = new List<string>();
        var timed = new HashSet<string>();
        foreach (var first in world.Table.All)
        {
            var forms = world.Forms(first);
            if (forms.Count == 0 || !forms.Any(f => f.Script.Phases.Skip(1).Any(p => p.EnterEffect is not null || BossBasicActionsPoe2.ForPhase(f.Boss.Id, p, null) is not null))) continue;
            var s = world.Session([forms[0]], 1);
            var (boss, script) = forms[0];
            double t = 0;
            (string Name, double At, double Over)? change = null;
            void Tick()
            {
                foreach (var m in s.Tick(t).ToList())
                {
                    if (Action(m, 0, boss) is not { } name) continue;
                    if (change is { } c && t > c.At && t < c.Over - 1e-6) failures.Add($"{boss.Id}: {name} {t - c.At:0.00} s after {c.Name}, which takes {c.Over - c.At:0.00} s");
                    string? key = name.StartsWith("ChangeToStance", StringComparison.Ordinal) ? name
                        : boss.Skills.FirstOrDefault(k => k.Id == name)?.Active is { } active && active.StartsWith("change_to_stance", StringComparison.Ordinal) ? "ChangeToStance" + active[16..] : null;
                    if (key is null && boss.Skills.FirstOrDefault(k => k.Id == name) is { Animation: { } plays } used && used.Flags.Contains("action_attack_or_cast_time_uses_animation_length")) key = plays;
                    if (key is null or "ChangeToStance1" || world.Clips.KeyLengthMs(s.Stanced(0, key), key) is not { } ms) continue;
                    change = (name, t, t + ms / 1000.0);
                    timed.Add(boss.Id);
                }
                t += Step;
            }
            for (; t < 40 && !s.BossFighting(0);) Tick();
            for (double to = t + 40; t < to && s.BossUnhurt(0, t);) Tick();
            for (int p = 1; p < script.Phases.Count && s.BossFighting(0); p++)
            {
                Hit(s, 0, Deadly, t);
                change = null;      // the next phase cuts what he does (Viper's rain of 18 s; A_change_cuts_his_action_short)
                for (double to = t + 12; t < to;) Tick();
            }
        }
        Assert.True(failures.Count == 0, string.Join('\n', failures.Distinct()));
        Assert.Contains(Act1BossScripts.Miller, timed);
    }

    const string Beast = "Metadata/Monsters/Test/PhaseBeast";

    // The change comes while he strikes: his swing is cut, its blow does not land, and he changes at once. With the switch off he strikes first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_change_cuts_his_action_short_and_a_step_lets_him_finish_it(bool flow)
    {
        var strike = BossMovePoe2.Circle("Strike", radiusCells: 100, delaySeconds: 2, cooldown: 100) with { ActionSeconds = 4, DamageMore = 1 };
        foreach (bool change in (bool[])[true, false])
        {
            var kind = new Poe2Monsters.Variety(Beast, 1, MonsterObjectPoe2.BaseComponents, MaximumAttackDistance: 9, MovementSpeed: 5, MaxAgroRange: 1000);
            var attack = new Poe2Monsters.Attack(1000, 1000, 1000, 9, 1, 1);
            var beast = new Poe2Monster(Beast, 1, 10, new MonsterObjectPoe2(X, Y, Life, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"]), kind, new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), attack);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: X - 5, GridY: Y, Life: 1_000_000), monsters: [beast], random: new Random(1)) { BossTapers = false, AreaPushes = false, PhaseFlow = flow };
            s.OverrideBoss(Beast, new BossScriptPoe2
            {
                Phases = [new("one") { Moves = [strike] }, new("two", 0.5) { OnEnter = change ? (b, now) => { b.Busy(now + 1); return []; } : null }],
            });
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            double t = 0;
            bool begun = false;
            for (; t < 20 && !begun; t += Step) begun = s.Tick(t).Any(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId);
            Assert.True(begun);
            int player = s.PlayerLife;
            double at = t += 1;
            Hit(s, 0, Life * 3 / 4, t);
            Assert.Equal(change || !flow ? Life / 2 : Life / 4, s.MonsterLife(0));
            for (; t < at + 6 && s.BossPhase(0) < 1; t += Step) s.Tick(t).ToList();
            Assert.Equal(1, s.BossPhase(0));
            if (flow && change) Assert.True(t - at < 0.2, $"changes after {t - at} s");
            else Assert.True(t - at > 2, $"changes after {t - at} s");
            for (; t < at + 6; t += Step) s.Tick(t).ToList();
            Assert.Equal(flow && change, s.PlayerLife == player);
        }
    }

    // The attacks a campaign boss gains as he is hurt (shares from a guide, BossAttackStepsPoe2): none before its share, and some of them after it.
    [Fact]
    public void A_boss_uses_an_attack_from_its_share_of_his_life_on_and_not_before()
    {
        if (Root() is not { } data) return;
        Assert.True(BossAttackStepsPoe2.Enabled);
        var world = new World(data);
        var wrong = new List<string>();
        foreach (var steps in BossAttackStepsPoe2.All.GroupBy(a => a.Variety))
        {
            if (world.Table.All.FirstOrDefault(b => b.Id.EndsWith("/" + steps.Key) && world.Kinds.ContainsKey(b.Id)) is not { } boss) { wrong.Add($"{steps.Key}: no such boss"); continue; }
            var forms = world.Forms(boss);
            var script = forms[0].Script;
            foreach (var (_, effect, share) in steps)
            {
                if (!script.Phases.Any(p => p.Moves.Any(m => m.Effect == effect))) wrong.Add($"{steps.Key}: no move {effect}");
                if (share is <= 0 or >= 1) wrong.Add($"{steps.Key}: {effect} at {share}");
            }
            // Something to do from the start.
            if (!script.Phases[0].Moves.Any(m => m.Weight > 0 && BossAttackStepsPoe2.Of(boss.Id, m.Effect) >= 1)) wrong.Add($"{steps.Key}: no attack left at full life");
            var early = new HashSet<string>();
            var late = new HashSet<string>();
            InstanceSessionPoe2? s = null;
            for (int seed = 1; seed <= 4 && late.Count == 0; seed++)
            {
                s = world.Session([.. forms.Select(f => (f.Boss, BossAttackStepsPoe2.Apply(f.Boss.Id, f.Script)!))], seed);
                double t = 0;
                int least = (int)(steps.Min(a => a.Share) * Life) - 1000;
                for (; t < 150 && s.MonsterAliveInWorld(0); t += Step)
                {
                    // Full life for a minute, then down in small hits to below the last of his shares.
                    if (t > 60 && s.MonsterLife(0) > least) Hit(s, 0, 500, t);
                    int life = s.MonsterLife(0);
                    foreach (var m in s.Tick(t).ToList())
                    {
                        if (Action(m, 0, boss) is not { } did || steps.FirstOrDefault(a => a.Effect == did) is not { Effect: not null } step) continue;
                        if (life > step.Share * Life + 1) early.Add($"{did} at {100.0 * life / Life:0}"); else late.Add(did);
                    }
                }
            }
            if (early.Count > 0) wrong.Add($"{steps.Key} too early: {string.Join(", ", early)}");
            // (A move the client has no animation for is not in what he plays.)
            if (late.Count == 0 && s!.ScriptFor(boss.Id)!.Phases.Any(p => p.Moves.Any(m => m.OpensBelow < 1))) wrong.Add($"{steps.Key}: none of its later attacks in four fights, life {s.MonsterLife(0)}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));

        Assert.Equal(0.65, BossAttackStepsPoe2.Of("Metadata/Monsters/BlackJaw/BlackJaw", "DTTBlackJawLeap"));
        Assert.Equal(1, BossAttackStepsPoe2.Of("Metadata/Monsters/BlackJaw/BlackJaw", "MeleeAtAnimationSpeedFire"));
    }
}
