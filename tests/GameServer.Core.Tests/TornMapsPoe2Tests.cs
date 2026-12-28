using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Runeseeker's four torn maps: where they lie and what Dannig has of them.</summary>
public class TornMapsPoe2Tests
{
    [Fact]
    public void The_torn_maps_are_counted_in_any_order_and_lie_where_the_level_puts_them()
    {
        Assert.Empty(Poe2LaterQuests.Counted(new HashSet<string> { "Act4MapFragment3Held" }));
        Assert.Equal(["Act4TreasureMapsTurnedIn1"], Poe2LaterQuests.Counted(new HashSet<string> { "Act4MapFragment3Used" }));
        Assert.Equal(["Act4TreasureMapsTurnedIn2"], Poe2LaterQuests.Counted(new HashSet<string> { "Act4MapFragment3Used", "Act4MapFragment2Used", "Act4TreasureMapsTurnedIn1" }));
        var quests = new Poe2Quests(["Act4MapFragment2Used", "Act4MapFragment3Used", "Act4TreasureMapsTurnedIn1", "Act4TreasureMapsTurnedIn2"], []);
        Assert.Contains("Act4TreasureMapsTurnedIn2", new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            questFlags: ["Act4MapFragment2Used", "Act4MapFragment3Used"], quests: quests, area: new("G4_town", 0x1234, 45, [], Town: true, Act: 4)) { LaterActsTravel = true }.QuestFlags);

        Poe2Areas.PlacedObject At(string type) => new(type, "a.ao", null, 5, 6, 1);
        const string piece = "Metadata/Chests/QuestChests/IslandMap/IslandMapFragment0";
        Assert.Equal([piece + "3", piece + "4", piece + "1"], Poe2QuestObjects.ChestsIn([At("Metadata/Terrain/Gallows/Act4/4_3_1/Objects/MapPieceChestSpawner"),
            At("Metadata/Terrain/Gallows/Act4/4_7/Objects/MapPieceNest"), At(piece + "1"), At(piece + "1"), At("Metadata/Chests/Gold/GoldPileMedium")]).Select(c => c.Type));
        Assert.Equal("Metadata/Items/QuestItems/Gallows/Act4/MapFragment4", Poe2QuestObjects.Chests[piece + "4"].Drop);
    }
}
