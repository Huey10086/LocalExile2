using System.Buffers.Binary;
using System.Globalization;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>When a boss attacks: the cooldown is the skill's, wherever a script names the skill; the numbers are the data's; and a step of the
/// fight that the data gives neither a cooldown nor an end is no attack to pick at random.</summary>
[Collection(SharedState.Name)]
public sealed class BossCadencePoe2Tests : SharedState
{
    const string Id = "Metadata/Monsters/Test/Steps";
    const int X = 400, Y = 400;
    static readonly Poe2Monsters.LevelStats Level = new(10, 100, 10, 10, 10, 10, 10);
    static readonly Poe2Monsters.LevelStats[] Levels = [.. Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10))];
    static readonly PlayerObjectPoe2 Player = new(GridX: X, GridY: Y, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)));

    static Poe2Monster Made(string id, Poe2Bosses.Boss? boss, Poe2Monsters.Variety v, int x, bool dormant = false)
    {
        var attack = new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1);
        return new(id, 1, 10, new MonsterObjectPoe2(x, Y, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: boss is null ? null : Poe2Bosses.SkillsFor(boss, 10, attack)),
            v with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, Level, attack) { Dormant = dormant };
    }

    sealed record Use(double At, string Skill, ushort Sequence = 0);

    // The boss's own actions, his life falling evenly to `left` of it.
    static List<Use> Fight(InstanceSessionPoe2 s, Poe2Bosses.Boss boss, double seconds, double left = 1)
    {
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var all = new List<Use>();
        uint me = s.MonsterId(0);
        int step = (int)(100_000 * (1 - left) / seconds);
        void Read(double t, IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.ActionStartedId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != me) continue;
                uint k = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)), n = k - ActorSkillsPoe2.FirstSkillId;
                all.Add(new(t, k >= ActorSkillsPoe2.FirstSkillId && n < boss.Skills.Count ? boss.Skills[(int)n].Id : $"0x{k:x}", BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 3))));
            }
        }
        for (int n = 0; n <= seconds * 20; n++)
        {
            double t = n * 0.05;
            Read(t, s.Tick(t));
            if (step > 0 && n % 20 == 19) Read(t, s.DamageMonsterQuietly(0, step, t));
        }
        return all;
    }

    static InstanceSessionPoe2 World(Poe2Bosses table, BossScriptPoe2 script, int away = 10)
    {
        var v = new Poe2Monsters.Variety(Id, 1, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 60);
        var s = new InstanceSessionPoe2(Player with { GridX = X - away }, monsters: [Made(Id, table.Find(Id), v, X)], random: new Random(1)) { BossTable = table };
        s.OverrideBoss(Id, script);
        return s;
    }

    static Poe2Bosses Table(params (string Effect, string Active)[] skills) => Poe2Bosses.Parse("{\"bosses\":[{\"id\":\"" + Id + "\",\"row\":1,\"name\":\"Steps\",\"areas\":[{\"area\":\"G1_2\",\"level\":2}],\"skills\":["
        + string.Join(",", skills.Select((k, n) => $"{{\"effect\":{7000 + n},\"id\":\"{k.Effect}\",\"active\":\"{k.Active}\",\"castMs\":1000,\"levels\":[[1,1,1]]}}")) + "]}]}");

    // The King's record in short: a bolt without a cooldown, the effigy every 25 s and the ritual, whose start the client voices.
    [Theory]
    [InlineData("EASVoodooKingSummonEffigy", "GSVoodooKingRitual", "geometry_spell_channelled", 25)]
    [InlineData("EASVQCBloodWaves", "GAVQCBloodWavesVampDash", "geometry_attack_channelled", 45)]
    public void A_step_without_a_cooldown_follows_the_move_it_belongs_to(string first, string step, string active, int cooldown)
    {
        Poe2BossesLate.Skill Skill(string effect, string a, int ms = 0, bool hits = false) => new(effect, 1, a, "Spell", "clip", 1000, 500, ms, 0,
            [new Poe2BossesLate.StatSet(effect, 1, 0, hits ? new() { ["physical"] = [0.6, 0.9] } : null)]);
        var boss = new Poe2BossesLate.Boss(Id, 1, "Steps", [new("RitualLeagueBoss", "Steps", 80, "league")], AttackDistance: [5, 16],
            Skills: [Skill("MPSBolt", "monster_projectile_spell", hits: true), Skill(first, "empty_action_spell", cooldown * 1000), Skill(step, active)]);
        var table = Table(("MPSBolt", "monster_projectile_spell"), (first, "empty_action_spell"), (step, active));
        var uses = Fight(World(table, InstanceSessionPoe2.LateScript(boss, Levels)), table.Find(Id)!, 150);
        var steps = Enumerable.Range(0, uses.Count).Where(k => uses[k].Skill == step).ToList();
        Assert.True(steps.Count >= 150 / cooldown - 1, $"{steps.Count} steps");
        Assert.All(steps, k => Assert.Equal(first, uses[k - 1].Skill));
        Assert.True(uses.Count(u => u.Skill == "MPSBolt") > 20);
    }

    // Doryani's constant lightning is the clip with which his floating mech comes back (stance4 of his .act alone), so nothing he does on foot.
    [Theory]
    [InlineData("GSPrisonerKneel", "take_a_knee_start_01")]
    [InlineData("GSDoryaniHumanBossConstantLightning", "mech_return_start_01")]
    public void A_step_that_the_fight_starts_is_no_attack(string effect, string clip)
    {
        var step = new Poe2BossesLate.Skill(effect, 1, "geometry_spell_channelled", "ChannelUnleash", clip, null, null, 0, 0, [new Poe2BossesLate.StatSet(effect, 1, 0)]);
        var boss = new Poe2BossesLate.Boss(Id, 1, "Steps", [new("G4_5_2", "Steps", 47, "act4")], Skills: [step]);
        Assert.Equal(0, Poe2BossesLate.Weight(Poe2BossesLate.Moves(boss)[0]));
    }

    // Jamanra's dash (8 s) is written once for each of his phases, alike or not: the second is the same skill.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(2, false)]      // the phase begins with the skill itself
    public void A_cooldown_outlasts_the_change_of_the_phase(int weight, bool twice)
    {
        BossMovePoe2 Slam(int w) => BossMovePoe2.Circle("Slam", 10, 0.5, weight: w, cooldown: 60) with { ActionSeconds = 1 };
        BossMovePoe2 Other() => BossMovePoe2.Circle("Other", 10, 0.5) with { ActionSeconds = 1 };
        var table = Table(("Slam", "execute_geal"), ("Other", "execute_geal"));
        var uses = Fight(World(table, new BossScriptPoe2
        {
            Phases = [new("one") { Moves = twice ? [Slam(1), Other()] : [Other()] }, new("two", 0.5) { EnterEffect = twice ? null : "Slam", EnterSeconds = 1, Moves = [Slam(weight), Other()] }],
        }), table.Find(Id)!, 55, left: 0.1);
        Assert.Single(uses, u => u.Skill == "Slam");
        Assert.True(uses.Count(u => u.Skill == "Other") > 20);
    }

    static readonly Poe2VoiceLines Lines = Poe2VoiceLines.Parse("""
        {"varieties":{"Metadata/Monsters/Test/Steps":{"effects":{
          "Loud":{"line":"LoudRandom","ms":5000,"longest":5000,"priority":1,"chance":100},"Late":{"ms":4000,"longest":2000,"priority":1,"chance":100},
          "Turn":{"ms":9000,"longest":9000,"priority":3,"chance":100},"Never":{"ms":9000,"longest":9000,"priority":1,"chance":0},"Rare":{"ms":5000,"longest":5000,"priority":1,"chance":17}}}}}
        """);

    // How often a line stops the running one on the client (0x1418cf470: the same priority or a higher one), each by the chance it plays with.
    static double Stopped(InstanceSessionPoe2 s, IEnumerable<Use> uses)
    {
        double stopped = 0;
        var running = new List<(double Until, int Priority, double Share)>();
        foreach (var use in uses)
        {
            if (s.VoiceOf(0, use.Skill, use.Sequence) is not { } line) continue;
            double from = use.At + line.From / 1000.0, share = line.Chance / 100.0;
            running.RemoveAll(o => o.Until <= from + 0.051);       // (a use is seen at the tick after it)
            foreach (var other in running.Where(o => o.Priority > line.Priority)) share *= 1 - other.Share;
            for (int n = 0; n < running.Count; n++)
            {
                var r = running[n];
                if (r.Priority > line.Priority) continue;
                stopped += r.Share * share;
                running[n] = r with { Share = r.Share * (1 - share) };
            }
            running.Add((from + line.Longest / 1000.0, line.Priority, share));
        }
        return stopped;
    }

    static (InstanceSessionPoe2 Session, List<Use> Uses) Speaking(bool pause, string[] skills, double seconds = 120, double left = 1, BossPhasePoe2? next = null, List<string>? log = null)
    {
        var table = Table([.. skills.Append("Turn").Select(k => (k, "execute_geal"))]);
        var moves = skills.Select(k => BossMovePoe2.Circle(k, 10, 0.5) with { ActionSeconds = 1 }).ToList();
        var s = World(table, new BossScriptPoe2 { Phases = next is null ? [new("one") { Moves = moves }] : [new("one") { Moves = moves }, next with { Moves = moves }] });
        (s.VoiceLines, s.BossVoicePause, s.BossVoiceLog) = (Lines, pause, log is null ? null : log.Add);
        return (s, Fight(s, table.Find(Id)!, seconds, left));
    }

    [Fact]
    public void An_attack_with_a_line_waits_for_the_running_line_and_one_without_does_not()
    {
        var (before, cut) = Speaking(false, ["Loud", "Late", "Quiet", "Never"]);
        Assert.True(Stopped(before, cut) > 10);
        var (after, uses) = Speaking(true, ["Loud", "Late", "Quiet", "Never"]);
        Assert.Equal(0, Stopped(after, uses));
        // The silent ones fill the time: he goes on striking, the random part comes on top of the second each takes.
        var gaps = uses.Zip(uses.Skip(1), (a, b) => b.At - a.At).ToList();
        Assert.All(gaps, g => Assert.InRange(g, 1 - 1e-6, 1 + 0.5 + InstanceSessionPoe2.BossPauseRandomSeconds + 0.1));
        Assert.True(gaps.Max() - gaps.Min() > 0.2);
        Assert.Contains(uses, u => u.Skill == "Loud");
        Assert.Contains(uses, u => u.Skill == "Never");
        Assert.Equal(uses, Speaking(true, ["Loud", "Late", "Quiet", "Never"]).Uses);
    }

    [Fact]
    public void One_who_has_only_attacks_with_a_line_waits_for_each_to_end()
    {
        var (s, uses) = Speaking(true, ["Loud"]);
        Assert.Equal(0, Stopped(s, uses));
        Assert.All(uses.Zip(uses.Skip(1), (a, b) => b.At - a.At), g => Assert.InRange(g, 5 - 0.051, 5 + InstanceSessionPoe2.BossPauseRandomSeconds + 0.4));
        Assert.True(uses.Count > 18, $"{uses.Count}");
    }

    // Count Geonor's blows speak one time in six: nothing waits for that, but a blow that may speak waits for a line that does run.
    [Fact]
    public void A_line_that_seldom_plays_holds_nobody_up()
    {
        var rare = Speaking(true, ["Rare"]).Uses;
        Assert.All(rare.Zip(rare.Skip(1), (a, b) => b.At - a.At), g => Assert.InRange(g, 1 - 1e-6, 2));
        var uses = Speaking(true, ["Loud", "Rare"]).Uses;
        Assert.All(uses.Zip(uses.Skip(1)).Where(p => p.First.Skill == "Loud"), p => Assert.True(p.Second.At - p.First.At > 5 - 0.051));
    }

    // The lab's chains read these two lines of the Gateway's log.
    [Fact]
    public void A_line_and_an_attack_it_holds_back_are_written_for_the_lab()
    {
        var log = new List<string>();
        var (s, uses) = Speaking(true, ["Loud"], log: log);
        string id = $"0x{s.MonsterId(0):x}";
        var begun = log.Where(l => l.StartsWith("boss-voice ", StringComparison.Ordinal)).ToList();
        Assert.Equal(uses.Select(u => $"boss-voice {id} Loud seq={u.Sequence} line=LoudRandom from=0 length=5000 chance=100 wait="), begun.Select(l => l[..(l.IndexOf("wait=", StringComparison.Ordinal) + 5)]));
        var waits = begun.Select(l => int.Parse(l[(l.LastIndexOf('=') + 1)..])).ToList();
        Assert.Equal(0, waits[0]);
        Assert.All(waits.Skip(1), w => Assert.InRange(w, 3900, 4900));      // (a second of its own, five of the line)
        var held = log.Where(l => l.StartsWith("boss-voice-held ", StringComparison.Ordinal)).ToList();
        Assert.All(held, l => Assert.Matches($"^boss-voice-held {id} Loud left=[0-9]+$", l));
        Assert.InRange(held.Count, uses.Count - 1, uses.Count);             // (once for each line, not at every tick)
        log.Clear();
        Speaking(true, ["Never"], log: log);
        Assert.Empty(log);
    }

    // His phase changes at half his life, in the middle of a line: the change comes at once, and as its line has the higher priority the client
    // refuses those of his attacks meanwhile, so they wait for nothing.
    [Fact]
    public void A_change_of_the_phase_waits_for_no_line()
    {
        var (_, uses) = Speaking(true, ["Loud"], 60, 0.1, new("two", 0.5) { EnterEffect = "Turn", EnterSeconds = 1 });
        int at = uses.FindIndex(u => u.Skill == "Turn");
        Assert.InRange(uses[at].At - uses[at - 1].At, 0, 4);
        Assert.InRange(uses[at + 1].At - uses[at].At, 1 - 1e-6, 2);
    }

    [Fact]
    public void He_walks_to_her_while_his_line_runs()
    {
        var table = Table(("Loud", "execute_geal"), ("Turn", "execute_geal"));
        var s = World(table, new BossScriptPoe2 { Phases = [new("one") { Moves = [BossMovePoe2.Circle("Loud", 40, 0.5) with { ActionSeconds = 1 }] }] }, away: 30);
        (s.VoiceLines, s.BossVoicePause) = (Lines, true);
        var uses = Fight(s, table.Find(Id)!, 4);
        Assert.Single(uses);
        Assert.True(Math.Abs(s.MonsterCell(0, 4).X - (X - 30)) < 15, $"{s.MonsterCell(0, 4)}");
    }

    static string? Data()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    [Fact]
    public void A_script_has_the_cooldown_of_the_data()
    {
        if (Data() is not { } data) return;
        var wrong = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var boss in Poe2Bosses.Load(Path.Combine(data, "bosses.json")).All)
            foreach (var move in InstanceSessionPoe2.BossScripts.Find(boss.Id)?.Phases.SelectMany(p => p.Moves) ?? [])
                if (boss.Skills.FirstOrDefault(k => k.Id == move.Effect) is { CooldownMs: > 0 } skill && Math.Abs(skill.CooldownMs / 1000.0 - move.CooldownSeconds) > 1e-6)
                    wrong.Add($"{boss.Name}: {move.Effect} {move.CooldownSeconds} s, the data {skill.CooldownMs / 1000.0} s");
        Assert.Empty(wrong);
    }

    // Every boss's fight written down, one line per skill: its uses in 240 s while his life falls to 2 %, and in 120 s of each phase alone.
    [Fact]
    public void Every_boss_fights_and_is_written_down()
    {
        if (Data() is not { } data || Environment.GetEnvironmentVariable("Game_POE2_BOSS_CADENCE") is not { Length: > 0 } to) return;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string In(string file) => Path.Combine(data, file);
        var (clips, table, late) = (Poe2AnimationClips.Load(In("animation-clips.json")), Poe2Bosses.Load(In("bosses.json")), Poe2BossesLate.Load(In("bosses-late.json")));
        var kinds = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (File.Exists(In(name))) foreach (var (id, v) in Poe2Monsters.Load(In(name))) kinds.TryAdd(id, v);
        int seed = int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_BOSS_CADENCE_SEED"), out int given) ? given : 1;
        string only = Environment.GetEnvironmentVariable("Game_POE2_BOSS_CADENCE_ONLY") ?? "";
        using var o = new StreamWriter(to);
        foreach (var boss in table.All.Where(b => b.Id.Contains(only, StringComparison.OrdinalIgnoreCase)))
        {
            if (!kinds.TryGetValue(boss.Id, out var kind)) { o.WriteLine($"{boss.Id}\tno variety"); continue; }
            var (script, by) = InstanceSessionPoe2.BossScripts.Find(boss.Id) is { } own ? (own, "own")
                : late.TryGetValue(boss.Id, out var record) && InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, Levels)) is var made
                    && made.Phases.Any(p => p.Moves.Count > 0) ? (made, "late") : (BossScriptPoe2.FromData(boss), "data");
            var runs = script.Phases.Select(p => (p.Name, Script: script with { Phases = [new BossPhasePoe2("one") { Moves = p.Moves }], OnAggro = null, Intro = null, NextVariety = null }, Seconds: 120.0, Left: 1.0))
                .Prepend(("fight", script with { NextVariety = null }, 240.0, 0.02));
            foreach (var (name, plays, seconds, left) in runs)
            {
                string line = $"{boss.Id}\t{boss.Name}\t{by}\t{name}";
                try
                {
                    var adds = script.Adds.Where(a => kinds.ContainsKey(a.Variety)).SelectMany(a => Enumerable.Repeat(a.Variety, Math.Min(a.Count, 12))).Select(a => Made(a, null, kinds[a], X, true));
                    var s = new InstanceSessionPoe2(Player with { GridX = X - 15 }, monsters: [Made(boss.Id, boss, kind, X), .. adds], random: new Random(seed))
                        { AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = table, VoiceLines = Poe2VoiceLines.Load(In("voice-lines.json")) };
                    s.OverrideBoss(boss.Id, plays);
                    var uses = Fight(s, boss, seconds, left);
                    var moves = plays.Phases.SelectMany(p => p.Moves).Where(m => m.Effect is not null).Select(m => m.Effect!).Distinct().ToList();
                    o.WriteLine($"{line}\t{uses.Count * 60 / seconds:0.0}\t{Stopped(s, uses) * 60 / seconds:0.00}\t" + string.Join(" ", moves.Union(uses.Select(u => u.Skill)).Select(e =>
                    {
                        var at = uses.Where(u => u.Skill == e).Select(u => u.At).ToList();
                        return $"{e}{(s.VoiceOf(0, e) is { } line ? $"[{line.From}+{line.Longest}{(line.Chance < 100 ? $",{line.Chance}%" : "")}]" : "")}={at.Count}/{(at.Count > 1 ? at.Zip(at.Skip(1), (a, b) => b - a).Min() : 0):0.0}";
                    })));
                }
                catch (Exception e) { o.WriteLine($"{line}\tERROR {(e.InnerException ?? e).GetType().Name} {(e.InnerException ?? e).Message.Split('\n')[0]}"); }
            }
        }
    }
}
