using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The NPCs a tile places off the ground, on the generated levels of the installed 1.0 bundles.</summary>
[Collection("Private campaign")]
public sealed class TileNpcHeightsPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    [LocalWorldFact]
    public void The_Water_Goddess_lies_on_her_altar()
    {
        for (uint seed = 1; seed <= 2; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G2_4_3", seed));
            float cinders = Assert.Single(layout.Objects!, o => o.Type == Poe2QuestObjects.WaterGoddessCinders).Height!.Value;
            var her = layout.TileNpcs.Where(o => Poe2QuestObjects.WaterGoddesses.Contains(o.Type)).ToList();
            Assert.Equal(2, her.Count);
            Assert.All(her, o => Assert.InRange(o.Height ?? 0, cinders - 40, cinders + 40));
            var served = Poe2ServerObjects.InArea(her, Poe2ServerObjects.LoadLater(LocalStage.Of(Poe2ServerObjects.LaterPath)).ToDictionary(t => t.Id), []);
            Assert.All(served, o => Assert.InRange(o.Height ?? 0, cinders - 40, cinders + 40));
        }
    }

    // Every tile NPC of every served area whose record lies off the terrain, with how far it is over it (world units; below: less
    // than 0). Without the record's height each of these would stand inside, over or under what it belongs to. One more in this list: look at it.
    [LocalWorldTheory]
    [InlineData("Act1", "G1_15 GargoyleGlyph -94; G1_4 OldForestGlyph1 74; G1_town ClearfellPosting1 152")]
    [InlineData("Later", "G2_10_1 JamanraQuarryGlyph 91; G2_4_3 KethHalaniGlyph 147; G2_4_3 WaterGoddessNamed 95; G2_4_3 WaterGoddessUnnamed 95; G4_1_1 IsleOfKinGlyph01 -117; G4_5_2 WardenGlyph 120")]
    [InlineData("Endgame", "MapUberBoss_Monolith MonolithEntranceGlyph -63; MapUberBoss_Ritual LunarisGlyph -76; MapUberBoss_Ritual SolarisGlyph -79; MapUberBoss_Ritual ViridiGlyph -33")]
    public void These_tile_npcs_are_off_the_terrain_and_get_their_height(string part, string expected)
    {
        List<string> areas = part switch
        {
            "Act1" => [.. Poe2Areas.Act1.Select(a => a.Id)],
            "Later" => [.. Poe2Campaign.Load(bundles.File).Areas.Select(a => a.Id)],
            _ => [.. Poe2EndgameData.Load(bundles.File)!.Areas.Select(a => a.Id)],
        };
        var off = new SortedSet<string>(StringComparer.Ordinal);
        int levels = 0;
        foreach (string area in areas)
        {
            Poe2Level level;
            try { level = bundles.Generate(area, 1); }
            catch (Exception e) when (e is not OutOfMemoryException) { continue; }   // the few seeds the generator cannot do
            levels++;
            foreach (var o in level.TileNpcs)
                if (o.Height is float z) off.Add(FormattableString.Invariant($"{area} {o.Type.Split('/')[^1]} {level.Heights![o.Y * level.Width + o.X] * -7.8125f - z:0}"));
        }
        Assert.True(levels > areas.Count * 9 / 10, $"{levels} of {areas.Count} levels");
        Assert.Equal(expected, string.Join("; ", off));
    }
}

/// <summary>Game_POE2_TILE_HEIGHTS, which needs no game files.</summary>
[Collection(SharedState.Name)]
public sealed class TileHeightsSwitchPoe2Tests
{
    [Fact]
    public void Off_puts_every_tile_npc_back_on_the_terrain()
    {
        Poe2Areas.PlacedObject her = new(Poe2QuestObjects.WaterGoddesses[2], null, null, 10, 20, 1f, -95), notice = her with { X = 11, Height = null };
        bool was = Program.Poe2TileHeightsOn;
        try
        {
            Program.Poe2TileHeightsOn = true;
            Assert.Equal([her, notice], Program.Poe2AtTheirHeights([her, notice]));
            Program.Poe2TileHeightsOn = false;
            Assert.Equal([her with { Height = null }, notice], Program.Poe2AtTheirHeights([her, notice]));
        }
        finally { Program.Poe2TileHeightsOn = was; }
    }
}
