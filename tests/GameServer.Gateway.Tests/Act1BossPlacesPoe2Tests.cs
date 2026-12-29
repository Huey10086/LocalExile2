using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Where the levels of the installed 1.0 bundles put the Rust King (G1_5) and the Rotten Druid (G1_6).</summary>
[Collection("Private campaign")]
public sealed partial class Act1BossPlacesPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    static double Distance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    static Poe2Areas.PlacedObject[] Bosses(string area, ServerLevelsPoe2.AreaData layout, List<string> log)
    {
        var table = Poe2Bosses.Load(Stage(Poe2Bosses.DefaultPath));
        var spots = table.SpotsOf(area, layout.Bosses, layout.Objects!, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
        return [.. table.Place(area, layout.Objects!, spots, new HashSet<string>(), log.Add).Skip(layout.Objects!.Count)];
    }

    [LocalWorldFact]
    public void A_rust_king_waits_beside_each_obelisk()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_5", seed));
            var log = new List<string>();
            var kings = Bosses("G1_5", layout, log);
            var obelisks = layout.Objects!.Where(o => o.Type == Poe2QuestObjects.Obelisk).ToList();
            Assert.True(kings.Length == 3 && obelisks.Count == 3, $"seed {seed}: {kings.Length} kings, {obelisks.Count} obelisks; {string.Join("; ", log)}");
            Assert.Equal(3, kings.Select(k => k.Placement).Distinct().Count());
            Assert.All(kings, k => Assert.True(layout.Walkable!(k.X, k.Y), $"seed {seed}: ({k.X}, {k.Y})"));
            // Each obelisk's nearest king is its own.
            Assert.Equal(3, obelisks.Select(o => kings.MinBy(k => Distance((k.X, k.Y), (o.X, o.Y)))!.Placement).Distinct().Count());
            Assert.All(obelisks, o => Assert.InRange(kings.Min(k => Distance((k.X, k.Y), (o.X, o.Y))), 0, 80));
        }
    }

    // The Mud Burrow's wall golems hang on its tiles: no room line places them.
    [LocalWorldFact]
    public void A_golem_waits_at_each_spawner_of_the_mud_burrows_walls()
    {
        for (uint seed = 1; seed <= 5; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_3", seed));
            Assert.NotEmpty(layout.TileSpawners);
            var golems = Program.Poe2WithSpawned("test", "G1_3", [], layout.TileSpawners, 4);
            Assert.Equal(layout.TileSpawners.Select(s => (s.X, s.Y)), golems.Select(m => (m.Object.GridX, m.Object.GridY)));
            Assert.All(golems, m => Assert.Equal(Poe2RoomSpawners.MudGolem, m.VarietyId));
        }
    }

    // Those of Keth, the Lost City and the Buried Shrines, from the client's TableMonsterSpawners.
    [LocalWorldTheory]
    [InlineData("G2_4_1", Poe2RoomSpawners.SmallScarabSpawner, 2)]
    [InlineData("G2_4_2", Poe2RoomSpawners.SmallScarabSpawner, 2)]
    [InlineData("G2_4_3", Poe2RoomSpawners.SmallScarabSpawner, 2)]
    public void Two_scarabs_wait_at_each_of_their_spawners(string area, string spawner, int each)
    {
        var varieties = Poe2Monsters.Load(Stage(Poe2Monsters.LaterPath));
        var levels = Poe2Monsters.LoadLevels(Stage(Poe2Monsters.DefaultLevelsPath));
        var skills = Poe2MonsterSkills.Load(Stage(Poe2MonsterSkills.DefaultPath));
        for (uint seed = 1; seed <= 3; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, seed));
            var there = layout.TileSpawners.Where(s => s.Type == spawner).ToList();
            Assert.True(there.Count >= 8 && there.Count == layout.TileSpawners.Count, $"{area} seed {seed}: {there.Count} of {layout.TileSpawners.Count}");
            var spawned = Poe2RoomSpawners.In(layout.TileSpawners);
            var waiting = Poe2RoomSpawners.Waiting(spawned, Poe2Monsters.InArea([.. spawned.Select(s => s.Monster)], varieties, 20, levels, []).Select(m => skills.Equip(m)!));

            Assert.Equal(there.SelectMany(s => Enumerable.Repeat((s.X, s.Y), each)), waiting.Select(m => (m.Object.GridX, m.Object.GridY)));
            Assert.All(waiting, m => Assert.True(m is { Emerge.Emerges: true, ComesAfter: not null, Dormant: false } && m.RisesAt == 30));
            Assert.Equal(waiting.Count, waiting.Select(m => (m.Object.GridX, m.Object.GridY, m.ComesAfter)).Distinct().Count());
        }
    }

    // The Tomb of the Consort's own spawner is named by no table of the client.
    [LocalWorldTheory]
    [InlineData("G1_9")]
    [InlineData("G1_2")]
    public void A_level_without_a_known_spawner_has_none(string area) =>
        Assert.Empty(ServerLevelsPoe2.From(bundles.Generate(area, 1)).TileSpawners);

    // Fifteen of the three kinds recorded for each obelisk, kept back.
    [LocalWorldFact]
    public void Each_obelisk_has_its_soldiers()
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_5", 1));
        var notes = new List<string>();
        var soldiers = Program.Poe2ObeliskSoldiers("test", [.. layout.Objects!.Where(o => o.Type == Poe2QuestObjects.Obelisk).Select(o => (o.X, o.Y))], 5, new Random(1), notes);
        Assert.Empty(notes);
        var obelisks = layout.Objects!.Where(o => o.Type == Poe2QuestObjects.Obelisk).ToList();
        Assert.All(obelisks, o => Assert.Equal(GameServer.Core.Protocol.Instance.InstanceSessionPoe2.ObeliskSoldiers, soldiers.Count(s => s.ObeliskSoldier == (o.X, o.Y))));
        Assert.All(soldiers, s => Assert.True(s.Dormant && s.VarietyId.EndsWith("Quest", StringComparison.Ordinal)));
        Assert.Equal(3, soldiers.Select(s => s.VarietyId).Distinct().Count());
        Assert.Equal(45, soldiers.Count);
    }

    // Recorded on the official server, 27 and 28 Dec, 1.0.1: 14 archers of 75 (19 %).
    [LocalWorldFact]
    public void An_obelisk_calls_few_archers()
    {
        var soldiers = Program.Poe2ObeliskSoldiers("test", [.. Enumerable.Range(0, 200).Select(i => (100 + i, 100))], 5, new Random(1), []);
        Assert.InRange(soldiers.Count(s => s.VarietyId.EndsWith("BowQuest", StringComparison.Ordinal)) / (double)soldiers.Count, 0.15, 0.21);
    }

    // The room's basin, coffin and marker are placed, and the acolyte is kept back at the marker with her record.
    [LocalWorldFact]
    public void The_blood_basin_has_its_acolyte()
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_8", 1));
        var notes = new List<string>();
        var acolyte = Assert.Single(Program.Poe2BasinAcolyte(layout.Objects!, 8, new Random(1), notes));
        Assert.Empty(notes);
        var spawn = layout.Objects!.Single(o => o.Type == Poe2BloodBasin.Spawn);
        Assert.Equal((spawn.X, spawn.Y, true), (acolyte.Object.GridX, acolyte.Object.GridY, acolyte.Dormant));
        Assert.Equal((Poe2BloodBasin.Acolyte, GameServer.Core.Protocol.Instance.MonsterRarity.Rare), (acolyte.VarietyId, acolyte.Object.Rarity));
        Assert.Contains(layout.Objects!, o => o.Type == Poe2BloodBasin.Basin);
        Assert.Contains(layout.Objects!, o => o.Type == Poe2BloodBasin.Coffin);
    }

    // One Volatile Boar for each spawner of the village's tiles, with its burst of fire.
    [LocalWorldFact]
    public void Ogham_village_has_its_burning_pigs()
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_13_2", 1));
        var pigs = Program.Poe2WithPigs("test", "G1_13_2", [], layout.TileSpawners, 13);
        Assert.InRange(pigs.Count, 15, 45);          // 86 spawners in three levels
        Assert.Equal(layout.TileSpawners.Count, pigs.Count);
        Assert.Empty(Poe2RoomSpawners.In(layout.TileSpawners));      // each comes once: the other spawners' rule brings none
        Assert.Equal(pigs.Count, pigs.Select(p => (p.Object.GridX, p.Object.GridY)).Distinct().Count());
        Assert.All(pigs, p => Assert.True(p.Dormant && p.ComesAt is not null && p.VarietyId == Poe2RoomSpawners.Pig));
        // (The Gateway gives the skills only with Game_POE2_MONSTER_SKILLS=1, which the start script sets.)
        var moves = Poe2MonsterSkills.Load(Stage(Poe2MonsterSkills.DefaultPath)).Equip(pigs[0])!.Kit!.Moves;
        Assert.Contains(moves, m => m.Effect == "GSExplodingPigExplode");
        Assert.Equal(GameServer.Core.Protocol.Instance.ActorSkillsPoe2.FirstSkillId + 3, Poe2MonsterSkills.Load(Stage(Poe2MonsterSkills.DefaultPath)).WalksInWith(Poe2RoomSpawners.Pig));
    }

    [LocalWorldFact]
    public void The_rotten_druid_stands_in_the_grim_tangle_and_not_in_the_unused_root_hollow()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_6", seed));
            var druid = Assert.Single(Bosses("G1_6", layout, []));
            var point = Assert.Single(layout.Points, p => p.Name == "mapboss");
            Assert.Equal((point.X, point.Y), (druid.X, druid.Y));
            Assert.True(layout.Walkable!(druid.X, druid.Y), $"seed {seed}");
        }
        Assert.Empty(Bosses("G1_10", ServerLevelsPoe2.From(bundles.Generate("G1_10", 1)), []));
    }

    // Freythorn: three altars and the boss's with their guards, "Summon Finn" hidden beside each, and the King close to the last.
    [LocalWorldFact]
    public void Freythorns_altars_have_their_guards_and_the_king_waits_at_the_last()
    {
        for (uint seed = 1; seed <= 10; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_12", seed));
            var altars = layout.Objects!.Where(o => Poe2RitualAltars.Is(o.Type)).ToList();
            Assert.True(altars.Count == 4 && altars.Count(o => Poe2RitualAltars.IsBoss(o.Type)) == 1, $"seed {seed}: {string.Join(", ", altars.Select(o => o.Type.Split('/')[^1]))}");
            var notes = new List<string>();
            var guards = Program.Poe2RitualGuards("test", layout.Objects!, 11, layout.Walkable, new Random((int)seed), notes);
            Assert.Empty(notes);
            Assert.Equal(3, guards.Count(g => g.Dormant && Poe2RitualAltars.IsFabrication(g.VarietyId)));
            guards = [.. guards.Where(g => !g.Dormant)];
            Assert.Equal(36, guards.Count);
            Assert.All(guards, g => Assert.True(Poe2RitualAltars.IsGuard(g.VarietyId) && layout.Walkable!(g.Object.GridX, g.Object.GridY)));
            var finns = layout.Objects!.Where(o => string.Equals(o.Type, Poe2QuestObjects.SummonFinnFreythorn, StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.All(finns, f => Assert.True(altars.Any(a => Distance((a.X, a.Y), (f.X, f.Y)) <= Poe2RitualAltars.GuardCells), $"seed {seed}: a Finn point at ({f.X}, {f.Y}) without an altar"));
            var king = Assert.Single(Bosses("G1_12", layout, []));
            var last = altars.Single(o => Poe2RitualAltars.IsBoss(o.Type));
            Assert.InRange(Distance((king.X, king.Y), (last.X, last.Y)), 0, 80);
        }
    }
}
