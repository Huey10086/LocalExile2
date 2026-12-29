using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Every model the server names must be one the client can make: a file of the installed 1.0 bundles, or the
/// virtual model it builds itself from a tile's record (TileObject.ClientModel). Any other string ends the client ("… is
/// non-virtual and does not have a physical file", live 2026-12-24 in the Tomb of the Consort).</summary>
[Collection("Private campaign")]
public sealed class ServedModelsPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // Null: the client can make it. The virtual form is checked by its parts, not by the code that wrote it.
    string? Fault(string model)
    {
        if (bundles.Exists(model)) return null;
        var parts = model.Split(';');
        if (parts.Length != 2 || !parts[0].EndsWith(".fmt", StringComparison.OrdinalIgnoreCase) || !parts[1].EndsWith(".ao", StringComparison.OrdinalIgnoreCase))
            return "no file";
        return !bundles.Exists(parts[0]) ? "no such mesh" : bundles.Exists(parts[1]) ? "its .ao is a file: the client drops the mesh" : null;
    }

    // The areas the server serves: Act 1, the later acts and interludes, the endgame hub and its maps. LE2_MODEL_SEEDS
    // asks for more seeds than the usual run has time for. The levels of seed 1 are also looked at for the tile NPCs off the
    // ground (TileNpcHeightsPoe2Tests): making them is nearly all of the time.
    [LocalWorldTheory]
    [InParts(20)]
    public void Every_model_a_level_places_is_one_the_client_can_make_and_the_known_tile_npcs_are_off_the_ground(int part, int parts)
    {
        int seeds = 1;
        if (int.TryParse(Environment.GetEnvironmentVariable("LE2_MODEL_SEEDS"), out int asked)) seeds = asked;
        List<string>[] groups = [[.. Poe2Areas.Act1.Select(a => a.Id)], [.. Poe2Campaign.Load(bundles.File).Areas.Select(a => a.Id)], [.. Poe2EndgameData.Load(bundles.File)!.Areas.Select(a => a.Id)]];
        Assert.All(groups, Assert.NotEmpty);
        var areas = InPartsAttribute.Of(groups.SelectMany(g => g).Distinct(), part, parts);
        // Every known place is of an area that is served, so none is passed over.
        Assert.Subset(groups.SelectMany(g => g).ToHashSet(), TileNpcHeightsPoe2Tests.OffTheGround.Select(k => k.Split(' ')[0]).ToHashSet());
        var off = new SortedSet<string>(StringComparer.Ordinal);
        int first = 0;
        var faults = new SortedSet<string>(StringComparer.Ordinal);
        int models = 0, virtuals = 0, levels = 0;
        foreach (string area in areas)
            for (uint seed = 1; seed <= seeds; seed++)
            {
                Poe2Level level;
                try { level = bundles.Generate(area, seed); }
                catch (Exception e) { output.WriteLine($"{area} seed {seed} stops: {e.Message.Split('\n')[0]}"); continue; }
                levels++;
                if (seed == 1)
                {
                    first++;
                    foreach (var o in level.TileNpcs)
                        if (o.Height is float z) off.Add(FormattableString.Invariant($"{area} {o.Type.Split('/')[^1]} {level.Heights![o.Y * level.Width + o.X] * -7.8125f - z:0}"));
                }
                foreach (var o in level.Objects.Concat(level.QuestTiles).Concat(level.TileNpcs).Concat(level.TileChests))
                {
                    if (o.Model is not { } model) continue;
                    models++;
                    if (model.Contains(';')) virtuals++;
                    if (Fault(model) is { } why) faults.Add($"{o.Type} in {area}: {model}: {why}");
                }
            }
        output.WriteLine($"{part}: {levels} levels of {areas.Count} areas, {models} models, {virtuals} virtual, {faults.Count} faults");
        foreach (string f in faults) output.WriteLine(f);
        Assert.True(first > areas.Count * 9 / 10, $"{first} of {areas.Count} levels");
        Assert.Empty(faults);
        Assert.Equal(TileNpcHeightsPoe2Tests.OffTheGround.Where(k => areas.Contains(k.Split(' ')[0])).Order(StringComparer.Ordinal), off);
    }

    // What the generator keeps of the files it has read (a room set for all four who ask for it) is changed by no level.
    [LocalWorldTheory]
    [InlineData("G1_13_1")]
    [InlineData("G3_12")]
    [InlineData("G4_town")]
    public void A_level_is_the_same_whether_its_files_were_read_before(string area)
    {
        var files = new TerrainCache(bundles.Read);
        static string Of(Poe2Level l) => $"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(l.Walk))} {System.Text.Json.JsonSerializer.Serialize(new { l.Objects, l.Rooms, l.Entrances, l.QuestTiles, l.TileNpcs, l.TileChests, l.Points })}";
        string first = Of(Poe2Level.Generate(files, bundles.Read, area, 1));
        Assert.NotEqual(first, Of(Poe2Level.Generate(files, bundles.Read, area, 2)));
        Assert.Equal(first, Of(Poe2Level.Generate(files, bundles.Read, area, 1)));
    }

    // A boss without a MonsterVarieties record is left out of its arena without a word to the player. The later forms count too.
    [LocalWorldFact]
    public void Every_boss_of_a_served_area_has_a_record_to_be_made_from()
    {
        string Data(string path) => Path.Combine(Path.GetFullPath(Environment.GetEnvironmentVariable("LE2_STAGE")!), path);
        var varieties = new[] { Poe2Monsters.DefaultPath, Poe2Monsters.LaterPath, Poe2Monsters.EndgamePath }
            .SelectMany(p => Poe2Monsters.Load(Data(p)).Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var table = Poe2Bosses.Load(Data(Poe2Bosses.DefaultPath));
        var served = Poe2Areas.Act1.Select(a => a.Id).Concat(Poe2Campaign.Load(bundles.File).Areas.Select(a => a.Id))
            .Concat(Poe2EndgameData.Load(bundles.File)!.Areas.Select(a => a.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // ("[DNT-UNUSED] Dog Trader", who stands in as the boss of two maps, is none: Poe2EndgameData.)
        var bosses = served.SelectMany(area => table.InArea(area).Where(b => !b.Name.StartsWith("[DNT-UNUSED]", StringComparison.Ordinal)).Select(b => (area, b.Id))).ToList();
        output.WriteLine($"{bosses.Count} bosses of {served.Count} areas; not served: " +
            string.Join(", ", table.All.SelectMany(b => b.Areas).Select(a => a.Area).Where(a => !served.Contains(a)).Distinct().Order()));

        Assert.NotEmpty(bosses);
        Assert.DoesNotContain(bosses, b => !varieties.Contains(b.Id));
        Assert.DoesNotContain(bosses.Select(b => InstanceSessionPoe2.BossScripts.Find(b.Id)?.NextVariety).OfType<string>(), v => !varieties.Contains(v));
    }

    [LocalWorldFact]
    public void Every_model_the_game_data_names_is_a_file()
    {
        string folder = Path.Combine(Path.GetFullPath(Environment.GetEnvironmentVariable("LE2_STAGE")!), "data", "poe2");
        var faults = new SortedSet<string>(StringComparer.Ordinal);
        int models = 0;
        foreach (string model in Poe2Benches.Types.Select(b => b.Model).OfType<string>())
            if (!bundles.Exists(model)) faults.Add($"Poe2Benches: {model}");
        // A ground's art is checked when it is laid (Poe2GroundEffects.ModelExists): the table names files 1.0 lacks.
        var grounds = Poe2GroundEffects.Load(Path.Combine(folder, "ground-effects.json"));
        grounds.ModelExists = bundles.Exists;
        Assert.NotEqual(32, grounds.Art("IgnitedGround", 1000)!.Row);
        foreach (string file in Directory.EnumerateFiles(folder, "*.json").Where(f => !f.EndsWith("ground-effects.json", StringComparison.Ordinal)))
            foreach (string model in Regex.Matches(File.ReadAllText(file), "\"([^\"]+\\.ao)\"").Select(m => m.Groups[1].Value).Distinct())
            {
                models++;
                if (!bundles.Exists(model)) faults.Add($"{Path.GetFileName(file)}: {model}");
            }
        output.WriteLine($"{models} models, {faults.Count} faults");
        foreach (string f in faults) output.WriteLine(f);
        Assert.True(models > 0);
        Assert.Empty(faults);
    }
}
