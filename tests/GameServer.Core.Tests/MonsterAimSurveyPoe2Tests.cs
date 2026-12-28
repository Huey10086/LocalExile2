using System.Globalization;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every shot, shell and area of the data's ordinary monsters whose clip takes the aim along (InstanceSessionPoe2.MonsterAim.cs), with the
/// switch off and on: what a minute of it alone does to a player who stands and to one who circles the monster at 30 cells a second (ours).
/// LE2_AIM_REPORT writes the table.</summary>
[Collection(SharedState.Name)]
public sealed class MonsterAimSurveyPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public MonsterAimSurveyPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => (MonsterObjectPoe2.AllowNoDataExtras, InstanceSessionPoe2.MonsterAimFollows) = (_extras, false);

    const int X = 400, Y = 400;
    const double Seconds = 60, Speed = 30;

    // How often he is hit; whether an action named him. "first": only until the monster has acted. The switch is the whole process's: Each sets it.
    static (int Hits, bool Named) Run(Poe2Monster m, Poe2AnimationClips clips, double cells, bool circling, bool first = false)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: X - (int)cells, GridY: Y, Life: 500_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [m], random: new Random(1))
            { AnimationClips = clips, MonsterSkillsEnabled = true };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        int hits = 0;
        bool named = false;
        for (int k = 0; k < Seconds * 30; k++)
        {
            double t = k / 30.0, a = Math.PI + (circling ? Speed * t / cells : 0);
            if (circling) s.Walk.Place(X + (int)Math.Round(Math.Cos(a) * cells), Y + (int)Math.Round(Math.Sin(a) * cells), t);
            s.PlaceMonster(0, (X, Y), t);
            int life = s.PlayerLife;
            foreach (byte[] b in s.Tick(t))
                if (b[0] == 0x01 && b[1] == 0xc8)
                {
                    named |= (b[14] & 0x80) != 0;
                    if (first) return (0, named);
                }
            if (s.PlayerLife < life) hits++;
        }
        return (hits, named);
    }

    // The same run of every one of these, side by side, with the switch as given for all of them.
    static T[] Each<T>(IReadOnlyList<(string Line, double Cells, Poe2Monster Monster)> of, bool on, Func<Poe2Monster, double, T> run)
    {
        InstanceSessionPoe2.MonsterAimFollows = on;
        var results = new T[of.Count];
        Parallel.For(0, of.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => results[i] = run(of[i].Monster, of[i].Cells));
        return results;
    }

    [Fact]
    public void A_monster_that_turns_to_its_target_hits_a_circling_player_no_less()
    {
        if (!File.Exists(PresetWorldPoe2.Table("monster-skills.json")) || !File.Exists(PresetWorldPoe2.Table("animation-clips.json"))) return;
        var skills = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json"));
        var clips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        var level = new Poe2Monsters.LevelStats(30, 100_000, 100, 10, 1000, 10, 10);
        var all = new List<(string Line, double Cells, Poe2Monster Monster)>();
        int moves = 0, melee = 0;
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, known) in File.Exists(PresetWorldPoe2.Table(file)) ? Poe2Monsters.Load(PresetWorldPoe2.Table(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                var v = known with { MovementSpeed = 0, MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                var bare = new Poe2Monster(id, 1, 30, new MonsterObjectPoe2(X, Y, 100_000, MonsterObjectPoe2.BaseComponents), v, level, Poe2Monsters.AttackOf(v, level),
                    Poe2Monsters.RangedOf(v, level));
                void Try(string name, string kind, double cells, Poe2Monster monster) =>
                    all.Add((string.Create(CultureInfo.InvariantCulture, $"{id}\t{known.Name}\t{name}\t{kind}\t{cells:0.0}"), cells, monster));
                if (skills.Find(id) is { } entry && Poe2MonsterSkills.Build(entry, bare) is { } kit)
                    foreach (var move in kit.Moves)
                    {
                        if (move.Kind == MonsterMoveKind.Melee && Aims(move.Animation ?? "Melee")) melee++;
                        if (move.Kind is not (MonsterMoveKind.Projectile or MonsterMoveKind.Mortar or MonsterMoveKind.Area) || move.RoundItself) continue;
                        moves++;
                        double near = v.Body.Size + 3 + 1, cells = move.FromReach ? near + Math.Max(0, v.MaximumAttackDistance + move.MaxCells - 1) * 0.6
                            : Math.Max(near, (Math.Max(move.MinCells, 0) + Math.Min(move.MaxCells, 60)) / 2);
                        Try(move.Effect, move.Kind.ToString(), cells, bare with { Ranged = null, Kit = kit with { Moves = [move], KeepsDistance = false } });
                    }
                else if (bare.Ranged is { } ranged)
                {
                    moves++;
                    Try("(throw)", "Throw", Math.Min(ranged.Reach, 60) * 0.6, bare);
                }
                bool Aims(string key) => clips.PlayedClip(id, key, 1, null, 0) is { Clip: { Aims: { Length: > 0 } aims } clip }
                    && aims[0][0] < (clip.Trail is [.., var last] ? last : clip.Events?.GetValueOrDefault("contact")?.Max() ?? 0);
            }
        var named = Each(all, true, (m, cells) => Run(m, clips, cells, false, first: true).Named);
        var acts = all.Where((_, i) => named[i]).ToList();
        var standingOff = Each(acts, false, (m, cells) => Run(m, clips, cells, false).Hits);
        var circlingOff = Each(acts, false, (m, cells) => Run(m, clips, cells, true).Hits);
        var standingOn = Each(acts, true, (m, cells) => Run(m, clips, cells, false).Hits);
        var circlingOn = Each(acts, true, (m, cells) => Run(m, clips, cells, true).Hits);
        var rows = acts.Select((a, i) => (a.Line, Hits: (int[])[standingOff[i], standingOn[i], circlingOff[i], circlingOn[i]])).ToList();
        int Sum(int n) => rows.Sum(r => r.Hits[n]);
        string summary = $"{rows.Count} of {moves} moves; melee moves {melee}; hits a minute standing {Sum(0)} -> {Sum(1)}, circling {Sum(2)} -> {Sum(3)}";
        if (Environment.GetEnvironmentVariable("LE2_AIM_REPORT") is { Length: > 0 } path)
            File.WriteAllLines(path, rows.Select(r => r.Line + "\t" + string.Join("\t", r.Hits)).Prepend(summary));
        if (rows.Count == 0) return;                                        // (an animation-clips.json without "aims")
        Assert.True(Sum(3) > Sum(2) && Math.Abs(Sum(1) - Sum(0)) <= 0.02 * Sum(0), summary);
    }
}
