using GameServer.Core.World;
using GameServer.Core.Protocol.Instance;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>The camps of the Conquerors league, on the installed bundles, against what was recorded once on the official server
/// (2026-12-27, 1.0.1).</summary>
[Collection("Private campaign")]
public sealed class SupplyCampsPoe2Tests(LocalBundles bundles, ITestOutputHelper output) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class CampFactAttribute : FactAttribute
    {
        public CampFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason ?? (LocalStage.Has(Poe2SupplyCamps.DefaultPath) ? null : "The stage is older than supply_camps.py.");
    }

    const uint MudBurrow = 1063266964, Grelwood = 3229654144, RedVale = 1410585604;

    // Recorded once on the official server, 2026-12-27, 1.0.1: the same seeds, the same cells.
    [LocalWorldTheory]
    [InlineData("G1_3", MudBurrow, Poe2SupplyCamps.SupplySpawner, 742, 611, 770, 606)]
    [InlineData("G1_4", Grelwood, Poe2SupplyCamps.SupplySpawner, 1321, 544, 1339, 527)]
    [InlineData("G1_5", RedVale, Poe2SupplyCamps.SupplySpawner, 861, 1019, 879, 1007)]
    [InlineData("G1_5", RedVale, Poe2SupplyCamps.SkeletonCamp, 1330, 735, null, null)]
    public void A_camp_and_its_chest_lie_where_they_were_recorded(string area, uint seed, string spawner, int x, int y, int? chestX, int? chestY)
    {
        var level = bundles.GenerateConquerors(area, seed);
        foreach (var c in level.Camps) output.WriteLine($"{c.Spawner.Type.Split('/')[^1]} {c.Spawner.X},{c.Spawner.Y} chest {c.Chest?.Model} {c.Chest?.X},{c.Chest?.Y}");
        var camp = Assert.Single(ServerLevelsPoe2.From(level).Camps, c => c.Spawner.Type == spawner);
        Assert.Equal((x, y), (camp.Spawner.X, camp.Spawner.Y));
        Assert.Equal((chestX, chestY), (camp.Chest?.X, camp.Chest?.Y));
    }

    static readonly Lazy<Poe2SupplyCamps.Table> Table = new(() => Poe2SupplyCamps.Load(LocalStage.Of(Poe2SupplyCamps.DefaultPath)));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(LocalStage.Of(Poe2Monsters.DefaultPath)));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(LocalStage.Of("data/poe2/default-monster-stats.json")));
    static readonly Lazy<Poe2MonsterRarity.Table> Mods = new(() => Poe2MonsterRarity.Load(LocalStage.Of(Poe2MonsterRarity.DefaultPath)));

    static List<Poe2Monster> Camp(ServerLevelsPoe2.AreaData layout, string area, byte level, int seed, List<string> notes) =>
        [.. Program.Poe2CampMonsters(area, layout, Table.Value, [], Varieties.Value, level, Levels.Value, Mods.Value, new Random(seed), notes)];

    static string Kind(Poe2Monster m) => m.VarietyId.Split('/')[^1];
    static MonsterRarity RarityOf(Poe2Monster m) => m.Rolled?.Rarity ?? MonsterRarity.Normal;

    // Recorded there once: 3 guards, 5 wolves and the red prowler; 3 guards, 4 soldiers and the arbalest; 2 skeletons without guards or a
    // rare; at the other camp of the Red Vale 4 guards and 4 soldiers without a rare.
    [CampFact]
    public void Each_camp_has_the_guards_and_natives_of_its_area()
    {
        foreach (var (area, seed, level, guards, least, most, natives, rare) in new (string, uint, byte, bool, int, int, string, string?)[]
        {
            ("G1_3", MudBurrow, 3, false, 2, 5, "RetchSkeleton", null),
            ("G1_4", Grelwood, 4, true, 4, 5, "WerewolfPack1", "WerewolfProwlerRedConquerors"),
            ("G1_5", RedVale, 5, true, 4, 7, "RustedSoldier", "RisenArbalest__"),
        })
        {
            var layout = ServerLevelsPoe2.From(bundles.GenerateConquerors(area, seed));
            int supply = Enumerable.Range(0, layout.Camps.Count).Single(i => layout.Camps[i].Spawner.Type == Poe2SupplyCamps.SupplySpawner);
            var (x, y) = (layout.Camps[supply].Spawner.X, layout.Camps[supply].Spawner.Y);
            int rares = 0;
            for (int s = 0; s < 40; s++)
            {
                var notes = new List<string>();
                var all = Camp(layout, area, level, s, notes);
                if (s == 0) output.WriteLine($"{area}: {string.Join("; ", notes)}; {string.Join(", ", all.Select(m => $"{Kind(m)} {RarityOf(m)} {m.Object.Life}"))}");
                var camp = all.Where(m => m.Camp == supply).ToList();
                var own = camp.Where(m => Kind(m) == "CourtGuards").ToList();
                var others = camp.Except(own).Where(m => Kind(m) != rare).ToList();
                if (guards) Assert.InRange(own.Count, 3, 4); else Assert.Empty(own);
                Assert.Single(own.Select(RarityOf).Append(own.Count == 0 ? MonsterRarity.Normal : RarityOf(own[0])).Distinct());
                Assert.DoesNotContain(own, m => RarityOf(m) == MonsterRarity.Rare);
                Assert.InRange(others.Count, least, most);
                Assert.All(others, m => Assert.StartsWith(natives, Kind(m)));
                var led = camp.Where(m => RarityOf(m) == MonsterRarity.Rare).ToList();
                Assert.InRange(led.Count, 0, rare is null ? 0 : 1);
                Assert.All(led, m => Assert.Equal(rare, Kind(m)));
                rares += led.Count;
                Assert.All(camp, m => Assert.True(layout.Walkable!(m.Object.GridX, m.Object.GridY)
                    && Math.Sqrt(Math.Pow(m.Object.GridX - x, 2) + Math.Pow(m.Object.GridY - y, 2)) <= Poe2SupplyCamps.Spread));
                Assert.Equal(all.Count, all.Select(m => (m.Object.GridX, m.Object.GridY)).Distinct().Count());
            }
            // Five of ten recorded camps had their rare: about half of 40 here.
            if (rare is not null) Assert.InRange(rares, 10, 30);
            if (area != "G1_5") continue;
            var count = Camp(layout, area, level, 1, []).Where(m => m.Camp is { } c && c != supply).ToList();
            Assert.InRange(count.Count(m => Kind(m).StartsWith("RustedSoldier", StringComparison.Ordinal)), 4, 5);
            Assert.InRange(count.Count(m => Kind(m).StartsWith("CourtGuard", StringComparison.Ordinal)), 3, 4);
            Assert.DoesNotContain(count, m => RarityOf(m) == MonsterRarity.Rare);
        }
    }

    // Recorded there once: the wolves of the rare's pack had 56 life at level 4 and its soldiers 64 at level 5, the normal guards 33 at 5
    // and the skeletons 24 at 3.
    [CampFact]
    public void The_natives_have_the_recorded_life()
    {
        uint[] Lives(string area, uint seed, byte level, string kind)
        {
            var layout = ServerLevelsPoe2.From(bundles.GenerateConquerors(area, seed));
            return [.. Enumerable.Range(0, 20).Select(s => Camp(layout, area, level, s, [])).Where(c => !kind.StartsWith("Werewolf") || c.Any(m => m.Camp == 0 && RarityOf(m) == MonsterRarity.Rare)).SelectMany(c => c).Where(m => Kind(m).StartsWith(kind, StringComparison.Ordinal)
                && RarityOf(m) == MonsterRarity.Normal && m.Camp == 0).Select(m => (uint)m.Object.Life).Distinct().Order()];
        }
        output.WriteLine($"wolves {string.Join(",", Lives("G1_4", Grelwood, 4, "WerewolfPack1"))}; skeletons {string.Join(",", Lives("G1_3", MudBurrow, 3, "Retch"))}; guards {string.Join(",", Lives("G1_5", RedVale, 5, "CourtGuards"))}; soldiers {string.Join(",", Lives("G1_5", RedVale, 5, "RustedSoldier"))}");
        Assert.Equal([56u], Lives("G1_4", Grelwood, 4, "WerewolfPack1"));
        Assert.Equal([24u], Lives("G1_3", MudBurrow, 3, "Retch"));
    }

    // Recorded on the official server, 27 and 28 Dec, 1.0.1: 10.4 times a normal one's life beside guards, three of three.
    [CampFact]
    public void The_rare_beside_guards_has_a_third_more_life()
    {
        var layout = ServerLevelsPoe2.From(bundles.GenerateConquerors("G1_4", Grelwood));
        uint[] Rares() => [.. Enumerable.Range(0, 20).SelectMany(s => Camp(layout, "G1_4", 4, s, [])).Where(m => RarityOf(m) == MonsterRarity.Rare).Select(m => (uint)m.Object.Life).Distinct().Order()];
        var with = Rares();
        try
        {
            Poe2SupplyCamps.Odds = false;
            var without = Rares();
            output.WriteLine($"{string.Join(",", without)} -> {string.Join(",", with)}");
            Assert.NotEmpty(with);
            Assert.All(with, life => Assert.Contains(without, w => (uint)Math.Floor(w * Poe2SupplyCamps.RareLifeBesideGuards) == life));
        }
        finally { Poe2SupplyCamps.Odds = true; }
    }

    // Recorded there, 28 Dec: the Red Vale's small chest at one of its room's two places, in four of twelve camps.
    [CampFact]
    public void A_third_of_the_camps_has_a_small_chest_at_one_of_the_rooms_two_places()
    {
        var layout = ServerLevelsPoe2.From(bundles.GenerateConquerors("G1_5", RedVale));
        var table = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
        if (!table.Types.ContainsKey(Poe2SupplyCamps.SmallChestType)) return;   // the stage is older than chests.py's small chest
        var supply = layout.Camps.Single(c => c.Spawner.Type == Poe2SupplyCamps.SupplySpawner);
        Assert.Equal(2, supply.Small.Count);
        var made = Enumerable.Range(0, 300).Select(s => Poe2SupplyCamps.SmallChestOf(supply, 0, table, new Random(s))).OfType<ChestObjectPoe2>().ToList();
        Assert.InRange(made.Count, 70, 130);
        Assert.All(made, c => { Assert.Contains(supply.Small, p => (p.X, p.Y) == (c.GridX, c.GridY)); Assert.True(c.Locked); Assert.Equal(1, c.Rarity); Assert.NotEmpty(c.Blob()); });
    }

    [CampFact]
    public void The_camps_chest_stands_locked_at_its_crate_and_the_other_camp_has_none()
    {
        var layout = ServerLevelsPoe2.From(bundles.GenerateConquerors("G1_5", RedVale));
        var table = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
        var chest = Assert.Single(Program.Poe2CampChests(layout, Camp(layout, "G1_5", 5, 1, []), table, new Random(1)), c => c.TypePath == Poe2SupplyCamps.ChestType);
        Assert.Equal((Poe2SupplyCamps.ChestType, 879, 1007), (chest.TypePath, chest.GridX, chest.GridY));
        Assert.True(chest.Locked);
        Assert.InRange(chest.Rarity, 1, 2);
        Assert.NotEmpty(chest.Blob());
        Assert.Empty(Program.Poe2CampChests(layout, [], table, new Random(1)));
    }
}
