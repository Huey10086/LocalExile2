using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The chests that only the tiles place (Agents/docs/poe2-tile-objects.md), on the generated levels of the
/// installed 1.0 bundles.</summary>
[Collection("Private campaign")]
public sealed class TileChestsPoe2Tests(LocalBundles bundles, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    [LocalWorldFact]
    public void The_Gargoyles_story_glyph_is_served_with_its_plinth_and_its_flag()
    {
        var types = Poe2ServerObjects.LoadLater(LocalStage.Of(Poe2ServerObjects.LaterPath))
            .ToDictionary(t => t.Id);
        for (uint seed = 1; seed <= 3; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_15", seed));
            var notes = new List<string>();
            var glyph = Assert.Single(Poe2ServerObjects.InArea([.. layout.TileNpcs.Where(o => o.Type.EndsWith("/GargoyleGlyph", StringComparison.Ordinal))], types, notes));
            Assert.Empty(notes);
            Assert.Equal("Metadata/Terrain/Doodads/Woods/Manor/GargoylePlinth.ao", glyph.Model);
            Assert.Contains("ReadIronManorGargoyleGlyph", types[glyph.TypePath].Talk!.SelectMany(t => t.Sets ?? []));
        }
    }

    [LocalWorldTheory]
    [InlineData("G1_5", "T2_WeaponDrop")]
    [InlineData("G1_6", "GrimTangleBoulder1")]
    [InlineData("G1_9", "TombWallChest_01")]
    [InlineData("G1_10", "GrimTangleBoulder1")]
    [InlineData("G1_12", "EzomyteChest_01")]
    [InlineData("G2_7", "LandmarkSwordChest")]
    public void The_tiles_chests_are_served_where_the_player_can_open_them(string area, string type)
    {
        var table = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
        for (uint seed = 1; seed <= 3; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, seed));
            Assert.Contains(layout.TileChests, c => c.Type.EndsWith("/" + type, StringComparison.Ordinal));
            Assert.DoesNotContain(layout.TileChests, c => layout.Objects!.Any(o => (o.Type, o.X, o.Y) == (c.Type, c.X, c.Y)));

            var notes = new List<string>();
            var made = Poe2Chests.FromLevel(layout.TileChests, table, new Random(1), notes);
            Assert.Empty(notes);
            Assert.Equal(layout.TileChests.Count, made.Count);
            // In reach of open ground, the ones set into a wall included. (G1_10 has two of its
            // 53 boulders behind its walls on these seeds.)
            bool InReach(int x, int y) => Enumerable.Range(-10, 21).Any(dx => Enumerable.Range(-10, 21)
                .Any(dy => dx * dx + dy * dy <= 100 && layout.Walkable!(x + dx, y + dy)));
            Assert.InRange(made.Count(c => !InReach(c.GridX, c.GridY)), 0, area == "G1_10" ? 1 : 0);
            Assert.All(made, c => Assert.False(string.IsNullOrEmpty(c.Model)));
        }
    }

    // Recorded once on the official server (28 Dec, 1.0.1): at least 91 urns and jugs in the Mausoleum and 161 in the Tomb of the Consort (a level
    // with 35 places for them outside its entrance). A level has as large a share of its own places filled as that one.
    [LocalWorldTheory]
    [InlineData("G1_6", 0)]
    [InlineData("G1_7", 0)]
    [InlineData("G1_8", 91)]
    [InlineData("G1_9", 130)]
    [InlineData("G1_12", 0)]
    public void A_level_has_the_recorded_share_of_its_rooms_places_filled(string area, int leastPots)
    {
        var table = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
        var seen = Poe2Chests.Seen[area];
        var rows = table.Areas![area].Clusters.Select(c => table.Clusters[c]).ToList();
        var pots = rows.SelectMany(r => r.Chests).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (uint seed = 1; seed <= 3; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, seed));
            (int X, int Y)[] ways = [.. layout.Objects!.Where(o => o.Type.Contains("AreaTransition", StringComparison.Ordinal)).Select(o => (o.X, o.Y))];
            int Places(int list) => layout.Points.Count(p => p.Name == "" && p.Section == list && !ways.Any(w => w.X >= p.Ground.X && w.X < p.Ground.X + p.Ground.Width
                && w.Y >= p.Ground.Y && w.Y < p.Ground.Y + p.Ground.Height));
            var all = Program.Poe2RollChests(area, [], layout, table, ways, new Random(5), null, [], null, true);
            int broken = all.Count(c => pots.Contains(c.TypePath));
            double clusters = (double)Places(Poe2Chests.ClusterList) * seen.Clusters / seen.ClusterPlaces;
            output.WriteLine($"{area} {seed}: {all.Count - broken} chests, {broken} pots, {Places(Poe2Chests.ChestList)} and {Places(Poe2Chests.ClusterList)} places");
            Assert.InRange(all.Count - broken - (double)Places(Poe2Chests.ChestList) * seen.Chests / seen.ChestPlaces, -0.5, 0.5);
            Assert.InRange(broken, rows.Count == 0 ? 0 : Math.Max(leastPots, clusters - 0.5), (clusters + 0.5) * rows.Select(r => r.Max).DefaultIfEmpty(0).Max());
        }
    }

    // One chest was seen in each of two visits to the Mud Burrow, and no pot.
    [LocalWorldFact]
    public void The_Mud_Burrow_has_one_scattered_chest()
    {
        var table = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
        for (uint seed = 1; seed <= 3; seed++)
            Assert.Single(Program.Poe2RollChests("G1_3", [], ServerLevelsPoe2.From(bundles.Generate("G1_3", seed)), table, [], new Random(5), null, [], null, true));
    }
}
