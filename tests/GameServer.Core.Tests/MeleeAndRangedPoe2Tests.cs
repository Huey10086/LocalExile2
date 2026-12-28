using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Monsters that are "melee" and "ranged" at once with nothing but cooldown shots (<see cref="Poe2MonsterSkills.MeleeClosesIn"/>),
/// on the real tables: they walk up and swing between their shots; every other monster keeps its way.</summary>
[Collection(SharedState.Name)]
public class MeleeAndRangedPoe2Tests(ITestOutputHelper output) : IDisposable
{
    readonly (bool Rule, bool Extras) _before = (Poe2MonsterSkills.MeleeClosesIn, MonsterObjectPoe2.AllowNoDataExtras);
    public void Dispose() => (Poe2MonsterSkills.MeleeClosesIn, MonsterObjectPoe2.AllowNoDataExtras) = _before;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Axeman = "Metadata/Monsters/VaalMonsters/Living/VaalAxeThrower_", Guard = "Metadata/Monsters/BloodBathers/BloodBatherFlail/BloodBatherFlail",
        Legionnaire = "Metadata/Monsters/VaalMonsters/ViperLegionnaire/ViperLegionnaireClaw_",
        Soldier = "Metadata/Monsters/LeagueExpeditionNew/MercurialArmour/MercurialArmourAxeShield", Imp = "Metadata/Monsters/Urchins/SlingUrchin1";

    static readonly string[] Files = ["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"];
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Files.Where(f => File.Exists(PresetWorldPoe2.Table(f))))
            foreach (var (id, v) in Poe2Monsters.Load(PresetWorldPoe2.Table(file))) all.TryAdd(id, v);
        return Poe2MonsterWeapons.Load(PresetWorldPoe2.Table("monster-weapons.json")).Attach(all);
    });
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));
    static bool Ready => PresetWorldPoe2.Ready && File.Exists(PresetWorldPoe2.Table("monster-varieties-later.json"));

    static Poe2Monster? Monster(string id, bool rule, byte level = 45, int x = 230)
    {
        (Poe2MonsterSkills.MeleeClosesIn, MonsterObjectPoe2.AllowNoDataExtras) = (rule, true);
        return Poe2Monsters.InArea([new(id, null, null, x, 200, 0)], Varieties.Value, level, Levels.Value, []).Select(m => Kits.Value.Equip(m)).FirstOrDefault();
    }

    // A minute beside a player who stands still: the life he loses, and how near the monster ends.
    static (int Damage, double Apart) Minute(string id, bool rule, int seed)
    {
        const int Life = 1_000_000_000;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: Life, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Monster(id, rule)!], random: new Random(seed)) { MonsterSkillsEnabled = true, AnimationClips = Clips.Value };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int lost = 0, life = session.PlayerLife;
        for (double t = 0; t < 60; t += 0.05)
        {
            session.Tick(t);
            if (session.PlayerLife < life) lost += life - session.PlayerLife;
            life = session.PlayerLife;
        }
        var (x, y) = session.MonsterCell(0, 60);
        return (lost, Math.Sqrt(Math.Pow(x - 200, 2) + Math.Pow(y - 200, 2)));
    }

    [Theory]
    [InlineData(Axeman)]
    [InlineData(Guard)]
    [InlineData(Soldier)]
    [InlineData("Metadata/Monsters/FallenGods/FallenGodsCrawler")]
    [InlineData("Metadata/Monsters/VaalMonsters/Living/VaalAxeThrowerBloodied")]
    public void It_walks_up_and_swings_between_its_shots(string id)
    {
        if (!Ready) return;
        int before = 0, after = 0;
        for (int seed = 1; seed <= 5; seed++)
        {
            var (off, far) = Minute(id, false, seed);
            var (on, near) = Minute(id, true, seed);
            (before, after) = (before + off, after + on);
            Assert.True(near < far, $"seed {seed}: {near:0} cells away with the rule, {far:0} without");
        }
        output.WriteLine($"{id}: {before / 5} damage a minute before, {after / 5} after (level 45, five seeds)");
        Assert.True(after > before);
    }

    // A wall between the two, open at one end: he walks round it, never through it, and swings.
    [Fact]
    public void The_Axeman_walks_round_a_wall_to_swing()
    {
        if (!Ready) return;
        static bool Open(int x, int y) => x is > 100 and < 300 && y is > 100 and < 300 && !(x is >= 213 and <= 217 && y < 230);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Monster(Axeman, true)!], random: new Random(1), walkable: Open) { MonsterSkillsEnabled = true, AnimationClips = Clips.Value };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double near = double.MaxValue;
        for (double t = 0; t < 60; t += 0.05)
        {
            session.Tick(t);
            var (x, y) = session.MonsterCell(0, t);
            Assert.True(Open(x, y), $"in the wall at {x}, {y}");
            near = Math.Min(near, Math.Sqrt(Math.Pow(x - 200, 2) + Math.Pow(y - 200, 2)));
        }
        output.WriteLine($"nearest {near:0.0} cells, life lost {1_000_000_000 - session.PlayerLife}");
        Assert.InRange(near, 0, 13);
        Assert.True(session.PlayerLife < 1_000_000_000);
    }

    // The Legionnaire dashes and teleports in anyway: the rule changes little for him.
    [Fact]
    public void One_that_dashes_in_swings_with_or_without_it()
    {
        if (!Ready) return;
        int before = 0, after = 0;
        for (int seed = 1; seed <= 5; seed++) (before, after) = (before + Minute(Legionnaire, false, seed).Damage, after + Minute(Legionnaire, true, seed).Damage);
        output.WriteLine($"{Legionnaire}: {before / 5} damage a minute before, {after / 5} after (level 45, five seeds)");
        Assert.True(before > 0 && after > 0);
    }

    // The Vulture's shot ends a cell short of where its swing starts: walking up must not cost it the shot.
    [Fact]
    public void The_Vulture_still_shoots_from_where_it_swings()
    {
        if (!Ready) return;
        const string Vulture = "Metadata/Monsters/VultureRegurgitator/VultureRegurgitator_";
        uint shot = Monster(Vulture, true)!.Kit!.Moves.Single(m => m.Effect == "VultureRegurgitatorMortar").SkillId;
        int before = 0, after = 0;
        for (int seed = 1; seed <= 5; seed++) (before, after) = (before + Minute(Vulture, false, seed).Damage, after + Minute(Vulture, true, seed).Damage);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Monster(Vulture, true)!], random: new Random(1)) { MonsterSkillsEnabled = true, AnimationClips = Clips.Value };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int shots = 0;
        for (double t = 0; t < 60; t += 0.05)
            shots += session.Tick(t).Count(m => m.Length > 9 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId
                && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == shot);
        output.WriteLine($"{Vulture}: {before / 5} damage a minute before, {after / 5} after (level 45, five seeds), {shots} shots");
        Assert.True(shots > 10, $"{shots} shots");
    }

    [Fact]
    public void A_monster_with_an_everyday_shot_keeps_its_distance()
    {
        if (!Ready) return;
        Assert.True(Monster(Imp, true)!.Kit!.KeepsDistance);
        Assert.True(Monster(Axeman, false)!.Kit!.KeepsDistance);
        Assert.False(Monster(Axeman, true)!.Kit!.KeepsDistance);
    }

    [Fact]
    public void These_monsters_change()
    {
        if (!Ready) return;
        var changed = Varieties.Value.Keys.Where(id => Monster(id, false)?.Kit?.KeepsDistance is true && Monster(id, true)?.Kit?.KeepsDistance is false).Order(StringComparer.Ordinal).ToList();
        foreach (string id in changed)
            output.WriteLine($"CHANGED {id} | {Varieties.Value[id].Name} | {string.Join(", ", Monster(id, true)!.Kit!.Moves.Select(m => $"{m.Effect} {m.Kind} {m.CooldownSeconds}"))}");
        Assert.Contains(Axeman, changed);
        Assert.DoesNotContain(Imp, changed);
        Assert.DoesNotContain("Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1", changed);     // immobile
        // (And the same Guard as the rooms place him, at his prayer, in data that has him.)
        Assert.Equal(7, changed.Count(id => id != Guard + "Praying__"));
        // Every one has its melee attack, and no shot without a cooldown.
        Assert.All(changed, id => Assert.Contains(Monster(id, true)!.Kit!.Moves, m => m.Generic));
        Assert.All(changed, id => Assert.DoesNotContain(Monster(id, true)!.Kit!.Moves, m => m.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar && m.CooldownSeconds <= 0));
    }
}
