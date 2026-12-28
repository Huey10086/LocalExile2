using System.Buffers.Binary;
using System.Globalization;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Whole boss fights against a player who stands and one who circles him, each skill's uses and how many of them hit, with a boss's aim
/// fixed at the start and following his clip (InstanceSessionPoe2.BossAim.cs). Written to LE2_BOSS_CIRCLE for the bosses whose id contains one of
/// LE2_BOSS_CIRCLE_ONLY (comma separated); without it nothing runs.</summary>
[Collection(SharedState.Name)]
public sealed class BossCircleSurveyPoe2Tests : SharedState
{
    const int X = 400, Y = 400;
    const double Radius = 20, Speed = 47, Seconds = 240;     // the lab's circling fights: 20 cells away, 46 to 51 cells a second
    static readonly Poe2Monsters.LevelStats Level = new(65, 100_000_000, 100, 10, 1000, 10, 10);
    static readonly Poe2Monsters.LevelStats[] Levels = [.. Enumerable.Range(1, 100).Select(l => Level with { Level = l })];

    [Fact]
    public void A_boss_s_actions_that_hit_a_standing_and_a_circling_player()
    {
        if (Environment.GetEnvironmentVariable("LE2_BOSS_CIRCLE") is not { Length: > 0 } to) return;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var (clips, table) = (Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")), Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json")));
        var late = Poe2BossesLate.Load(PresetWorldPoe2.Table("bosses-late.json"));
        var kinds = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (File.Exists(PresetWorldPoe2.Table(name))) foreach (var (id, v) in Poe2Monsters.Load(PresetWorldPoe2.Table(name))) kinds.TryAdd(id, v);
        string[] only = (Environment.GetEnvironmentVariable("LE2_BOSS_CIRCLE_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        using var o = new StreamWriter(to);
        foreach (var boss in table.All.Where(b => only.Any(w => b.Id.EndsWith(w, StringComparison.OrdinalIgnoreCase))))
        {
            if (!kinds.TryGetValue(boss.Id, out var kind)) { o.WriteLine($"{boss.Id}\tno variety"); continue; }
            var script = InstanceSessionPoe2.BossScripts.Find(boss.Id) ?? (late.TryGetValue(boss.Id, out var record)
                ? InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, Levels)) : BossScriptPoe2.FromData(boss));
            script = script with { Phases = [new BossPhasePoe2("one") { Moves = [.. script.Phases.SelectMany(p => p.Moves).DistinctBy(m => m.Effect ?? m.Name)] }],
                OnAggro = null, Intro = null, NextVariety = null };
            var runs = new Dictionary<string, (int Uses, int Hits)[]>();
            bool was = InstanceSessionPoe2.BossAimFollows;
            try
            {
                for (int n = 0; n < 3; n++)
                {
                    InstanceSessionPoe2.BossAimFollows = n != 1;
                    foreach (var (skill, uses, hits) in Fight(boss, kind, script, clips, table, circling: n > 0))
                    {
                        if (!runs.TryGetValue(skill, out var row)) runs[skill] = row = new (int, int)[3];
                        row[n] = (uses, hits);
                    }
                }
            }
            finally { InstanceSessionPoe2.BossAimFollows = was; }
            o.WriteLine($"## {boss.Id}\t{boss.Name}\tstanding\tcircling, aim kept\tcircling, aim follows");
            foreach (var (skill, row) in runs.OrderBy(r => r.Key, StringComparer.Ordinal).Prepend(new("all", [.. Enumerable.Range(0, 3)
                .Select(n => (runs.Values.Sum(r => r[n].Uses), runs.Values.Sum(r => r[n].Hits)))])))
                o.WriteLine($"{skill}\t" + string.Join("\t", row.Select(r => $"{r.Hits} of {r.Uses}")));
        }
    }

    // An action hits when the player loses life before the next one starts.
    static List<(string Skill, int Uses, int Hits)> Fight(Poe2Bosses.Boss boss, Poe2Monsters.Variety kind, BossScriptPoe2 script, Poe2AnimationClips clips, Poe2Bosses table, bool circling)
    {
        var attack = Poe2Monsters.AttackOf(kind, Level);
        var monster = new Poe2Monster(boss.Id, 1, 65, new MonsterObjectPoe2(X, Y, 100_000_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(boss, 65, attack)),
            kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, Level, attack);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: X - (int)Radius, GridY: Y, Life: 2_000_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1))
            { AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = table };
        s.OverrideBoss(boss.Id, script);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        uint me = s.MonsterId(0);
        var all = new List<(string Skill, bool Hit)>();
        for (int n = 0; n < Seconds * 30; n++)
        {
            double t = n / 30.0, a = Math.PI + Speed * t / Radius;
            if (circling)
            {
                var at = s.MonsterCell(0, t);
                s.Walk.Place(at.X + (int)Math.Round(Math.Cos(a) * Radius), at.Y + (int)Math.Round(Math.Sin(a) * Radius), t);
            }
            int life = s.PlayerLife;
            var sent = s.Tick(t);
            if (s.PlayerLife < life && all.Count > 0) all[^1] = (all[^1].Skill, true);
            foreach (byte[] m in sent)
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.ActionStartedId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != me) continue;
                uint k = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) - ActorSkillsPoe2.FirstSkillId;
                all.Add((k < boss.Skills.Count ? boss.Skills[(int)k].Id : $"skill {k}", false));
            }
        }
        return [.. all.GroupBy(x => x.Skill).Select(g => (g.Key, g.Count(), g.Count(x => x.Hit)))];
    }
}
