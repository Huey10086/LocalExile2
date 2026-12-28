using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Every object an area's level gives the server to create is of a type the client knows there: from its tables
/// (<see cref="ClientObjectTypes.TableHashes"/>), or because the client's own copy of the level holds one
/// (<see cref="ClientObjectTypes.FiledByALevel"/>). Any other ends the client: "Unknown object type serialized by server"
/// (the Deserted Post, live 2026-12-27). The types that hang on no level: ObjectLayoutsPoe2Tests.</summary>
[Collection("Private campaign")]
public sealed class KnownTypesPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    ClientObjectTypes? _types;
    ClientObjectTypes Types => _types ??= new ClientObjectTypes(bundles.Read).FileRegister();
    HashSet<uint>? _tables;
    HashSet<uint> Tables => _tables ??= ClientObjectTypes.TableHashes(bundles.Read);

    /// <summary>All types with every switch on, as Program.Poe2AreaServerObjects merges them.</summary>
    static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> ServedTypes()
    {
        var all = Poe2ServerObjects.WithLater(Poe2ServerObjects.Load(Stage(Poe2ServerObjects.DefaultPath)), Poe2ServerObjects.LoadLater(Stage(Poe2ServerObjects.LaterPath)), false, []);
        return Poe2Benches.With(Poe2QuestObjects.Merge(all, Poe2QuestObjects.Load(Stage(Poe2QuestObjects.DefaultPath)), desertedPost: true, explosives: true));
    }

    /// <summary>The types the server creates in a level that the client does not know there.</summary>
    List<string> Unknown(Poe2Level level, IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types, byte league, ISet<string>? byLevel = null)
    {
        var layout = ServerLevelsPoe2.From(level);
        IReadOnlyList<Poe2Areas.PlacedObject> objects = [.. layout.Objects ?? [], .. layout.QuestTiles];
        objects = [.. objects, .. Poe2QuestObjects.SummonedAllies(objects), .. Poe2QuestObjects.CampHunters(layout.Points.Select(p => new Poe2Areas.PlacedObject(p.Name, null, p.Room, p.X, p.Y, p.Angle)))];
        var placed = Poe2ServerObjects.InArea(Poe2MentorController.WithController(Poe2Areas.WithTileNpcs(objects, layout.TileNpcs)), types, [], 1);
        placed = Poe2Benches.WithTransitions(placed);

        var filed = new HashSet<uint>();
        foreach (string type in level.Objects.Concat(level.QuestTiles).Concat(level.TileNpcs).Concat(level.TileChests).Select(o => o.Type).Distinct())
            if (Types.FiledByALevel(type, league)) filed.Add(InstanceEntities.ObjectTypeHash(type));
        var unknown = new List<string>();
        // The quests' crystals stand where a room has them (Poe2EssencePrisons.Rooms).
        foreach (string type in placed.Select(o => o.TypePath).Concat(level.Objects.Select(o => o.Type).Where(Poe2EssencePrisons.IsPrison)).Distinct())
        {
            uint hash = InstanceEntities.ObjectTypeHash(type);
            if (Tables.Contains(hash)) continue;
            if (filed.Contains(hash)) byLevel?.Add(type); else unknown.Add(type);
        }
        return unknown;
    }

    // A few levels of each part; LE2_TYPE_SEEDS=n checks all areas on n seeds.
    [LocalWorldTheory]
    [InlineData("Act1")]
    [InlineData("Later")]
    [InlineData("Endgame")]
    public void Every_type_a_level_has_the_server_create_is_known_to_the_client(string part)
    {
        bool all = int.TryParse(Environment.GetEnvironmentVariable("LE2_TYPE_SEEDS"), out int seeds);
        List<string> areas = part switch
        {
            "Act1" => [.. Poe2Areas.Act1.Select(a => a.Id)],
            "Later" => [.. Poe2Campaign.Load(bundles.File).Areas.Select(a => a.Id)],
            _ => [.. Poe2EndgameData.Load(bundles.File)!.Areas.Select(a => a.Id)],
        };
        if (!all) (areas, seeds) = ([.. areas.Where((a, i) => i % (part == "Endgame" ? 40 : 8) == 0 || a.EndsWith("_town", StringComparison.OrdinalIgnoreCase))], 1);
        bool league = Poe2Objects.LeagueObjectsOn;
        Poe2Objects.LeagueObjectsOn = true;
        try
        {
            var types = ServedTypes();
            var faults = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            var byLevel = new SortedSet<string>(StringComparer.Ordinal);
            int levels = 0;
            foreach (string area in areas)
                for (uint seed = 1; seed <= seeds; seed++)
                {
                    Poe2Level level;
                    try { level = bundles.Generate(area, seed); }
                    catch (Exception e) { output.WriteLine($"{area} seed {seed} stops: {e.Message.Split('\n')[0]}"); continue; }
                    levels++;
                    foreach (string type in Unknown(level, types, AreaInstancePoe2.LeagueOf(area, desertedPost: true), byLevel))
                    {
                        if (!faults.TryGetValue(type, out var where)) faults[type] = where = [];
                        where.Add($"{area} seed {seed}");
                    }
                }
            output.WriteLine($"{part}: {levels} levels of {areas.Count} areas; {byLevel.Count} types only the level files:\n  {string.Join("\n  ", byLevel)}");
            Assert.True(levels > 0);
            Assert.True(faults.Count == 0, $"{faults.Count} types the client does not know:\n" + string.Join("\n", faults.Select(f => $"  {f.Key}: {string.Join(", ", f.Value.Take(5))} ({f.Value.Count})")));
        }
        finally { Poe2Objects.LeagueObjectsOn = league; }
    }

    // The crash of 2026-12-27: this area and seed, with the league byte as it was, and as it is.
    [LocalWorldFact]
    public void The_Deserted_Posts_objects_are_known_only_in_their_league()
    {
        bool league = Poe2Objects.LeagueObjectsOn;
        Poe2Objects.LeagueObjectsOn = true;
        try
        {
            var level = bundles.Generate(Poe2DesertedPost.Area, 2);
            var types = ServedTypes();
            Assert.Equal(1309605550u, InstanceEntities.ObjectTypeHash(Poe2DesertedPost.Well));
            Assert.Equal([Poe2DesertedPost.Verisium, Poe2DesertedPost.Well], Unknown(level, types, AreaInstancePoe2.NoLeague).Order(StringComparer.Ordinal));
            Assert.Empty(Unknown(level, types, AreaInstancePoe2.LeagueOf(Poe2DesertedPost.Area, desertedPost: true)));
        }
        finally { Poe2Objects.LeagueObjectsOn = league; }
    }
}
