using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Casters with a bolt free of cooldown cast it from afar and swing only at arm's length (Poe2MonsterSkills.CasterBolts), with the real data.</summary>
[Collection(SharedState.Name)]
public sealed class CasterBoltsPoe2Tests(ITestOutputHelper output) : IDisposable
{
    readonly bool _bolts = Poe2MonsterSkills.CasterBolts;
    public void Dispose() => Poe2MonsterSkills.CasterBolts = _bolts;

    const string Lightning = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonCasterLightning", Fire = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonCasterFire";
    static readonly Poe2Monsters.LevelStats Level = new(9, 100_000, 19.02, 10, 1000, 10, 10);
    static readonly string[] Files = ["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json", "monster-varieties-strongbox.json"];

    static Poe2Monster Of(string id, Poe2Monsters.Variety v, int speed) => new(id, v.Row, 9, new MonsterObjectPoe2(200, 200, 500, MonsterObjectPoe2.BaseComponents),
        v with { MovementSpeed = speed, MinAgroRange = 105, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, Level, Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level));

    // What a caster does in ten seconds to a player so many cells off: the bolts it lets go, the hits he takes, and those of them that are a bolt's.
    static (int Bolts, int Hits, int BoltHits) Fight(string id, int cells, double? aside = null, int speed = 0)
    {
        var v = Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json"))[id];
        var caster = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).Equip(Of(id, v, speed))!;
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200 + cells, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [caster], random: new Random(1))
        {
            HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")),
            AnimationClips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")), MonsterSkillsEnabled = true,
        };
        int bolts = 0, hits = 0, boltHits = 0;
        s.MonsterVolleyReleased = (_, flights) => bolts += flights.Count;
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var life = typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (double t = 0; t < 10; t += 0.02)
        {
            // He never stands where the last bolt was aimed at.
            if (aside is { } every && t % every < 0.02) SkillSurveyKitPoe2.PutPlayer(s, 200 + cells, 200 + 12 * ((int)(t / every) % 2), t);
            int before = (int)life.GetValue(s)!;
            foreach (byte[] b in s.Tick(t))
                if (b[0] == 0x01 && b[1] == 0xcd && (b[15] & 0x20) != 0) boltHits++;
            if ((int)life.GetValue(s)! < before) hits++;
        }
        return (bolts, hits, boltHits);
    }

    [Theory]
    [InlineData(Lightning)]
    [InlineData(Fire)]
    public void From_afar_only_its_bolts_hit(string id)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var (bolts, hits, boltHits) = Fight(id, 30);
        output.WriteLine($"{bolts} bolts, {hits} hits, {boltHits} of bolts");
        Assert.True(bolts >= 3 && hits >= 1 && hits <= bolts && boltHits == hits, $"{bolts} bolts, {hits} hits, {boltHits} of bolts");
    }

    [Theory]
    [InlineData(Lightning)]
    [InlineData(Fire)]
    public void Beyond_its_bolts_range_nothing_hits(string id)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        // 100 cells less 30 % are 70, and the client's test allows two more. It cannot walk here (it creeps a cell a second), so it waits.
        Assert.Equal((0, 0, 0), Fight(id, 90));
        // On its feet it comes nearer first and casts then.
        var (bolts, hits, boltHits) = Fight(id, 90, speed: 11);
        Assert.True(bolts >= 1 && boltHits == hits, $"{bolts} bolts, {hits} hits, {boltHits} of bolts");
    }

    [Fact]
    public void At_arms_length_it_swings()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var (bolts, hits, _) = Fight(Lightning, 6);
        Assert.True(bolts == 0 && hits >= 3, $"{bolts} bolts, {hits} hits");
    }

    [Fact]
    public void Of_all_monsters_only_casters_with_a_free_bolt_change()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var skills = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json"));
        var (all, changed, wrong) = (0, new SortedDictionary<string, string>(StringComparer.Ordinal), new List<string>());
        foreach (string file in Files)
            foreach (var (id, v) in Poe2Monsters.Load(PresetWorldPoe2.Table(file)))
            {
                if (skills.Find(id) is not { } entry) continue;
                Poe2MonsterSkills.CasterBolts = false;
                var before = skills.Equip(Of(id, v, v.MovementSpeed));
                Poe2MonsterSkills.CasterBolts = true;
                var after = skills.Equip(Of(id, v, v.MovementSpeed));
                all++;
                if (before?.Attack?.Reach == after?.Attack?.Reach) continue;
                changed[id] = $"{v.Name} {before!.Attack!.Reach} -> {after!.Attack!.Reach}, {string.Join(" ", entry.Tags ?? [])}, {after.Kit!.Moves.First(m => m is { Basic: true, Spell: true, Kind: MonsterMoveKind.Projectile }).Effect}";
                if (after.Attack.Reach != Poe2MonsterSkills.CasterSwingCells || entry.Has("melee") || !entry.Has("caster")
                    || after.Kit.Moves.Any(m => m is { Kind: MonsterMoveKind.Projectile, Spell: false })) wrong.Add(id);
                // Nothing else of it changes: the moves, what the client is told, whether it keeps its distance.
                if (!before.Kit!.Moves.Select(m => m.Effect).SequenceEqual(after.Kit.Moves.Select(m => m.Effect)) || before.Kit.KeepsDistance != after.Kit.KeepsDistance
                    || before.Kit.Records.Count != after.Kit.Records.Count) wrong.Add(id + " differs otherwise");
            }
        output.WriteLine($"{changed.Count} of {all}");
        foreach (var (id, how) in changed) output.WriteLine($"{id.Split('/')[^1]}: {how}");
        Assert.Empty(wrong);
        Assert.Contains(Lightning, changed.Keys);
        Assert.Contains(Fire, changed.Keys);
        foreach (string left in (string[])["RisenArbalest__", "RustedSoldierBow", "RustedSoldierCrossbow", "GraveSkeletonBow", "GraveSkeletonUnarmed", "BrambleBurrower"])
            Assert.DoesNotContain(changed.Keys, id => id.EndsWith("/" + left, StringComparison.Ordinal));
        Assert.True(changed.Count == 31, $"{changed.Count} kinds change");
    }
}
