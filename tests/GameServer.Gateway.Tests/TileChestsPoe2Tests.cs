using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The chests that only the tiles place (Agents/docs/poe2-tile-objects.md), on the generated levels of the
/// installed 1.0 bundles.</summary>
[Collection("Private campaign")]
public sealed class TileChestsPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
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
}
