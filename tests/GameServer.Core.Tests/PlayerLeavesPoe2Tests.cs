using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Over the game's data: no attack of a monster or boss strikes a player who has gone 600 cells away since it began. A range
/// looked at only at the start, or a target kept by its id, would.</summary>
[Collection(SharedState.Name)]
public class PlayerLeavesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static bool Ready => PresetWorldPoe2.Ready && Poe2AnimationClips.Enabled;

    static string Data(string file)
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", file))) root = Path.GetDirectoryName(root)!;
        return Path.Combine(root, "data", "poe2", file);
    }

    // Whether the monster acted, and the seconds from its first action to a hit after the player had gone (`leaves` seconds after it), or null.
    static (bool Acted, double? Struck) Play(InstanceSessionPoe2 s, (int X, int Y) monster, double leaves = 0.1)
    {
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double start = double.NaN;
        bool gone = false;
        for (int k = 0; k < 200; k++)
        {
            double t = k * 0.05;
            if (double.IsNaN(start) && t > 4) return (false, null);
            if (!double.IsNaN(start) && t - start > 6) break;
            s.PlaceMonster(0, monster, t);
            foreach (var m in s.Tick(t))
            {
                if (m[0] != 0x01) continue;
                if (m[1] == 0xc8 && double.IsNaN(start)) start = t;
                if (m[1] == 0xcd && gone) return (true, t - start);
            }
            if (!gone && t - start >= leaves) { s.Walk.Place(200, 800, t); gone = true; }
        }
        return (true, null);
    }

    [Fact]
    public void No_monster_strikes_who_is_no_longer_there()
    {
        if (!Ready) return;
        var (skills, clips) = (TablesPoe2.Skills(Data("monster-skills.json")), TablesPoe2.Clips(Data("animation-clips.json")));
        var seen = new HashSet<(string, string?)>();
        var struck = new SortedSet<string>(StringComparer.Ordinal);
        int acted = 0;
        foreach (string file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, v) in File.Exists(Data(file)) ? TablesPoe2.Varieties(Data(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                if (skills.Find(id) is not { } entry) continue;
                var bare = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(0, 0, 100_000, MonsterObjectPoe2.BaseComponents), v with { MovementSpeed = 0 },
                    new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(100, 100, 1000, v.MaximumAttackDistance, 1, 1));
                if (Poe2MonsterSkills.Build(entry, bare) is not { } kit) continue;
                foreach (var move in kit.Moves.Where(m => m.Damage.Max > 0))
                {
                    if (!seen.Add((move.Effect, move.Animation))) continue;
                    int x = 200 + (int)Math.Max(move.MinCells + 1, v.Body.Size + 4);
                    var m = bare with { Object = bare.Object with { GridX = x, GridY = 200 }, Kit = kit with { Moves = [move] } };
                    var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100_000_000), monsters: [m], random: new Random(1))
                        { AnimationClips = clips, MonsterSkillsEnabled = true };
                    var (did, at) = Play(s, (x, 200));
                    if (did) acted++;
                    if (at is { } late) struck.Add($"{move.Effect} ({move.Kind}, {id.Split('/')[^1]}) {late:0.00}");
                }
            }
        Assert.True(acted > 300, $"{acted} attacks seen");
        Assert.True(struck.Count == 0, $"{struck.Count} of {acted}: " + string.Join("; ", struck));
    }

    [Fact]
    public void No_boss_strikes_who_is_no_longer_there()
    {
        if (!Ready) return;
        var (table, clips) = (TablesPoe2.Bosses(Data("bosses.json")), TablesPoe2.Clips(Data("animation-clips.json")));
        var struck = new SortedSet<string>(StringComparer.Ordinal);
        int acted = 0;
        foreach (string id in JsonNode.Parse(File.ReadAllText(Data("bosses.json")))!["bosses"]!.AsArray().Select(b => (string)b!["id"]!).Distinct())
        {
            if (table.Find(id) is not { } boss || InstanceSessionPoe2.BossScripts.Find(id) is not { } script) continue;
            foreach (var move in script.Phases.SelectMany(p => p.Moves).DistinctBy(m => m.Name))
            {
                int x = 200 + (int)Math.Max(move.MinCells + 1, 12);
                var v = new Poe2Monsters.Variety(id, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                    SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], AttackSpeed: 1500, MaximumAttackDistance: 10,
                    MovementSpeed: 0, ObjectSize: 3, MaxAgroRange: 200, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
                var attack = new Poe2Monsters.Attack(1000, 1000, 1500, 10, 500, 600);
                var monster = new Poe2Monster(id, 1, 5, new MonsterObjectPoe2(x, 200, 100_000, v.Components, SharedStates: v.SharedStates!,
                    Skills: Poe2Bosses.SkillsFor(boss, 5, attack)), v, new Poe2Monsters.LevelStats(5, 40, 10, 10, 0, 0, 0), attack);
                (bool, double?) Fight(double leaves)
                {
                    var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100_000_000,
                        Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(3)) { BossTable = table, AnimationClips = clips };
                    s.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 1000 }] }] });
                    return Play(s, (x, 200), leaves);
                }
                var (did, at) = Fight(0.1);
                // The client works a leap's end out as it leaves the ground (0x141b0dfd0; this clip at 1.066 s), from its target's cell
                // then, without a farthest distance for this one: who has gone before that is leapt after, who goes later is not struck.
                if (at is not null && move is { BodyMove: true, Aim: BossAim.Target }) at = Fight(1.2).Item2;
                // Iktab's storm goes along with its target: the clip's target update takes the aim to it at once from 2.20 to 4.69 s, its bones come
                // from 2.33 s on. Who goes after its blow is not struck.
                if (at is not null && move.Effect == "GTBoneStormSingle") at = Fight(2.4).Item2;
                if (did) acted++;
                if (at is { } late) struck.Add($"{boss.Name}:{move.Name} {late:0.00}");
            }
        }
        Assert.True(acted > 150, $"{acted} moves seen");
        Assert.True(struck.Count == 0, $"{struck.Count} of {acted}: " + string.Join("; ", struck));
    }
}
