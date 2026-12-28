using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The Ziggurat Encampment's door to the Temple of Kopec on the generated levels of the installed 1.0 bundles: a
/// tile of the town places it, no room line does, so the level's objects do not hold it.</summary>
[Collection("Private campaign")]
public sealed class TempleDoorPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    [LocalWorldFact]
    public void The_town_has_one_door_to_the_temple_and_the_server_makes_it()
    {
        var types = Poe2QuestObjects.Merge(Poe2ServerObjects.Load(Stage(Poe2ServerObjects.DefaultPath)), Poe2QuestObjects.Load(Stage(Poe2QuestObjects.DefaultPath)));
        for (uint seed = 1; seed <= 5; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G3_town", seed));
            Assert.DoesNotContain(layout.Objects!, o => o.Type == Poe2QuestObjects.SunkenDoor);
            var notes = new List<string>();
            var door = Assert.Single(Poe2ServerObjects.InArea([.. layout.QuestTiles.Where(o => o.Type == Poe2QuestObjects.SunkenDoor)], types, notes));
            Assert.Empty(notes);
            // It closes the way down: the room's LowerDoorTransition stands behind it.
            var way = Assert.Single(layout.Objects!, o => o.Type.EndsWith("/LowerDoorTransition", StringComparison.Ordinal));
            Assert.InRange(Math.Sqrt(Math.Pow(way.X - door.GridX, 2) + Math.Pow(way.Y - door.GridY, 2)), 0, 100);
        }
    }
}
