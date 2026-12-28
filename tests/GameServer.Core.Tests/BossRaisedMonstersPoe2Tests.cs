using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>The triggers whose part summons, on the bosses' map copies as in the campaign: one use raises a monster at each of the row's waves
/// (InstanceSessionPoe2.LateSummons); a bone cage's pieces stand, do nothing and are gone after a while.</summary>
[Collection(SharedState.Name)]
public class BossRaisedMonstersPoe2Tests
{
    const string Walls = "Metadata/Monsters/WifeMonster/";

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    sealed record Fight(int Raised, int Gone, int Again, bool Hurt, int Waves, BossScriptPoe2 Script);

    // The boss has the one move; the player stands 25 cells off. What the use raises in 6 s, what of it is removed in the 15 s from its start, and
    // what a second use raises.
    static Fight? Use(string id, string effect, double cooldown = 1000)
    {
        if (Root() is not { } data) return null;
        string In(string file) => Path.Combine(data, file);
        var table = Poe2Bosses.Load(In("bosses.json"));
        var boss = table.Find(id)!;
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var script = InstanceSessionPoe2.BossScripts.Find(id) ?? InstanceSessionPoe2.LateScript(Poe2BossesLate.Load(In("bosses-late.json"))[id], levels);
        var move = script.Phases.SelectMany(p => p.Moves).First(m => m.Effect == effect) with { CooldownSeconds = cooldown, OpensBelow = 1, FollowUp = null, MinCells = 0, MaxCells = 100 };
        var kinds = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (File.Exists(In(name)))
                foreach (var (v, kind) in Poe2Monsters.Load(In(name))) kinds.TryAdd(v, kind);
        Poe2Monster Made(string variety, bool dormant)
        {
            var kind = kinds[variety];
            var attack = new Poe2Monsters.Attack(1000, 1000, 1000, kind.MaximumAttackDistance, 5, 5);
            return new(variety, 1, 10, new MonsterObjectPoe2(400, 400, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: variety == id ? Poe2Bosses.SkillsFor(boss, 10, attack) : null),
                kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, levels[9], attack) { Dormant = dormant };
        }
        var adds = script.Adds.SelectMany(a => Enumerable.Repeat(a.Variety, a.Count)).Select(a => Made(a, true)).ToList();
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 375, GridY: 400, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Made(id, false), .. adds], random: new Random(1)) { AnimationClips = Poe2AnimationClips.Load(In("animation-clips.json")), BossTable = table };
        s.OverrideBoss(id, script with { Phases = [new BossPhasePoe2("one") { Moves = [move] }], OnAggro = null, Intro = null });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var ours = Enumerable.Range(1, adds.Count).Select(k => s.MonsterId(k)).ToHashSet();
        var starts = new List<double>();
        var (raised, gone, again) = (0, 0, 0);
        var (life, hurt) = (s.PlayerLife, false);
        for (double t = 0; t < (starts.Count == 0 ? 20 : starts[0] + 28); t += 0.05)
        {
            foreach (var m in s.Tick(t))
            {
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (type == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0)
                    && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == boss.SkillId(effect)) starts.Add(t);
            }
            int up = Enumerable.Range(1, adds.Count).Count(k => s.MonsterAliveInWorld(k));
            if (starts.Count == 1 && t < starts[0] + 6) raised = Math.Max(raised, up);
            if (starts.Count == 1 && t < starts[0] + 15) gone = Math.Max(gone, raised - up);
            if (starts.Count > 1) again = Math.Max(again, up);
            hurt |= s.PlayerLife < life && starts.Count == 1 && t < starts[0] + 15;
            life = s.PlayerLife;
        }
        Assert.True(starts.Count > 0, $"{effect} never started");
        var row = boss.Skills.First(x => x.Id == effect).Trigger!;
        Assert.StartsWith("summon", boss.Skills.First(x => x.Effect == row.Effect).Active);
        return new(raised, gone, again, hurt, row.Waves, script);
    }

    [Theory]
    [InlineData("SwollenMiller/SwollenMillerBossMAP", "GTSwollenMillerZombieSummon", 10)]
    [InlineData("Hags/UrchinHagBossMap", "GTCarrionCroneWolfSummon", 5)]
    [InlineData("RustKing/TheRustKingBossMAP", "RustKingBossSummonSkeletonsGT", 17)]
    [InlineData("TwigMonsters/DredgeFiendShamanBossMap", "GTDredgeFiendShamanBossZombieLeft", 5)]
    [InlineData("TwigMonsters/DredgeFiendShamanBossMap", "GTDredgeFiendShamanBossZombieRight", 5)]
    [InlineData("TwigMonsters/DredgeFiendShamanBossMap", "GTDredgeFiendShamanBossZombieWall", 6)]
    [InlineData("TwigMonsters/DredgeFiendShamanBossMap", "GTDredgeFiendShamanBossZombieBullrush", 6)]
    [InlineData("TwigMonsters/DredgeFiendShamanBossMap", "GTDredgeFiendShamanBossZombieCircleOffensive", 6)]
    [InlineData("TwigMonsters/DredgeFiendShamanBossMap", "GTDredgeFiendShamanBossZombieCircleDefensive", 6)]
    public void A_map_boss_raises_one_at_each_wave(string boss, string effect, int count)
    {
        if (Use("Metadata/Monsters/" + boss, effect) is not { } fight) return;
        Assert.Equal(count, fight.Waves);
        Assert.Equal(count, fight.Raised);
        Assert.Equal(0, fight.Gone);
    }

    [Theory]
    [InlineData("WifeMonster", "GTWifeMonsterBoneWall", "WifeMonsterBoneWall")]
    [InlineData("WifeMonsterMap_", "GTWifeMonsterBoneWall", "WifeMonsterBoneWall")]
    [InlineData("VampireQueenBossMAP_", "GTVampireQueenBoneWall", "VampireQueenBoneWall")]
    public void A_bone_cage_stands_and_goes(string boss, string effect, string wall)
    {
        if (Use(Walls + boss, effect, cooldown: 20) is not { } fight) return;
        Assert.Equal(38, fight.Waves);
        Assert.Equal((38, 38), (fight.Raised, fight.Gone));
        Assert.Contains((Walls + wall, 38), fight.Script.Adds);
        Assert.Equal(38, fight.Again);
        if (boss != "WifeMonster") Assert.False(fight.Hurt);     // the pieces strike nobody (Asinia's storm does)
    }
}
