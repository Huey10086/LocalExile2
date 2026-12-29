using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

/// <summary>Where the Gateway puts a player on an Act 4 island (Agents/docs/poe2-island-travel.md), on a made-up level with
/// the objects of the Isle of Kin's way in and way on (build 27491293, seed 1).</summary>
[Collection(SharedState.Name)]   // both change the served areas
public class LaterActsPoe2TestsIslands : IDisposable
{
    static readonly Poe2Areas.Area Port = new("G4_town", 0xd423, 53, ["G3_town", "G4_1_1"], Town: true, Act: 4),
        Isle = new("G4_1_1", 0x47a7, 46, ["G4_town", "G4_1_2"], Act: 4), Warrens = new("G4_1_2", 0x654d, 47, ["G4_1_1"], Act: 4);

    public LaterActsPoe2TestsIslands()
    {
        Poe2Areas.ServeLaterActs([Port, Isle, Warrens]);
        Poe2Travel.Enabled = true;
    }

    public void Dispose()
    {
        Poe2Areas.ServeLaterActs([]);
        Poe2Travel.Enabled = false;
    }

    [Theory]
    [InlineData("G4_town", false, 825, 649)]
    [InlineData("G4_town", true, 825, 649)]     // by its pin once its waypoint is known: it places none
    [InlineData(null, false, 825, 649)]         // a login
    [InlineData("G4_1_2", false, 1189, 1829)]   // on foot from the area behind it
    public void The_isle_is_entered_at_the_row_boat_or_by_the_exit_used(string? from, bool byWaypoint, int x, int y)
    {
        const string entry = "4_1_1/Rooms/Unique/entrance_01.arm", exit = "4_1_1/Rooms/Unique/exit_01.arm";
        var layout = ServerLevelsPoe2.From(new Poe2Level("G4_1_1", 1, 2000, 2000, Enumerable.Repeat((byte)1, 2000 * 2000).ToArray(),
        [
            new("Metadata/NPC/Four_Act4/KaruiFirstMate/KaruiFirstMateDinghyShore", null, entry, 825, 649, 0),
            new("Metadata/MiscellaneousObjects/RowBoatStart", null, entry, 727, 581, 0),
            new(Poe2Travel.LandingType, null, entry, 825, 649, 0),
            new("Metadata/MiscellaneousObjects/AreaTransition_Animate", "c.ao", exit, 1189, 1829, 0),
        ], [], new Dictionary<string, Poe2Entrance> { [exit] = new(2) }, 0, 0, []) { EntranceSets = new Dictionary<string, Poe2EntranceSet> { [exit] = new([2], []) }, Points = [] });
        var (exits, objects) = Program.Poe2Layout("test", Isle.Hash, 1, layout);
        Assert.Equal(Warrens.Hash, Assert.Single(exits).DestinationHash16);
        const uint ticket = 0xc0ffee08;
        if (from is not null) Poe2Areas.CameFrom[ticket] = new(Poe2Areas.ById(from)!.Hash, byWaypoint);

        var at = Program.Poe2Spawn("test", ticket, Isle.Hash, exits, objects, layout.Walkable);

        Assert.InRange(Math.Max(Math.Abs(at.X - x), Math.Abs(at.Y - y)), 8, 20);
    }

    // The crew of the Isle of Kin with the options of NPCTalk (build 27643583): "Return to Ship" by the landed row boat, which asks
    // for no flag and is hidden while SettingSail is set, and Makoru's "Set Sail" on the deck, which asks for MakoruSetSail.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_shores_return_to_ship_ends_beside_the_next_islands_panel(bool sailing)
    {
        const string crew = "Metadata/NPC/Four_Act4/", kanu = crew + "KaruiFirstMate/KaruiFirstMateDinghyShore", makoru = crew + "LilyRothsCrew/BoatCaptainFemale",
            shoreRoom = "4_1_1/Rooms/Unique/entrance_01.arm", ship = "4_ship/Rooms/boat_01.arm", item = "Metadata/Items/Currency/CurrencyIdentification";
        var walk = new byte[2000 * 2000];
        for (int y = 0; y < 2000; y++)   // the ship's deck apart from the shore
            for (int x = 0; x < 2000; x++) walk[y * 2000 + x] = (byte)(x < 1400 || x > 1500 && y < 400 ? 1 : 0);
        var layout = ServerLevelsPoe2.From(new Poe2Level("G4_1_1", 1, 2000, 2000, walk,
        [
            new(kanu, null, shoreRoom, 825, 649, 0), new(Poe2Travel.LandingType, null, shoreRoom, 825, 649, 0),
            new(Poe2Travel.ShipWaypoint, null, ship, 1700, 200, 0), new(makoru, null, ship, 1720, 200, 0),
        ], [], new Dictionary<string, Poe2Entrance>(), 0, 0, []) { EntranceSets = new Dictionary<string, Poe2EntranceSet>(), Points = [] });
        var (exits, objects) = Program.Poe2Layout("test", Isle.Hash, 1, layout);
        string[] components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC"];
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType>
        {
            [kanu] = new(kanu, components, Talk: [new(0, "Quests", Excludes: ["SettingSail"], Script: "triggerer.DispatchRulesetEvent(returntoboat); triggerer.FinishNPCChat();", Text: "Return to Ship")]),
            [makoru] = new(makoru, components, Talk: [new(0, "Quests", Requires: ["MakoruSetSail"], Script: "triggerer.SendOpenScreen( WaypointScreen, 0, 3 ); triggerer.FinishNPCChat();", Text: "Set Sail")]),
        };
        var served = Poe2ServerObjects.InArea(objects, types, []);
        var itemType = new Poe2Items.ItemType(item, 0x5003, "Scroll", 0x12345003, 1, 1, 1, 1, ["Base", "Stack"]);
        InstanceSessionPoe2 Ashore(params string[] flags)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 815, GridY: 649, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, walkable: layout.Walkable,
                serverObjects: served, itemTypes: new Dictionary<string, Poe2Items.ItemType> { [item] = itemType },
                items: [new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, itemType.Hash, 1)], questFlags: flags, quests: Poe2Quests.Empty, area: Isle)
                { LaterActsTravel = true, OpenScreens = true, RowBoatWays = Poe2Travel.RowBoatWays(objects, layout.Walkable) };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return s;
        }
        // Clicks one of the crew and picks the first option.
        IReadOnlyList<byte[]> Pick(InstanceSessionPoe2 s, string type, double now)
        {
            int i = served.ToList().FindIndex(o => o.TypePath == type);
            s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + s.ServerObjectId(i).ToString("X8") + served[i].GridX.ToString("X8") + served[i].GridY.ToString("X8")), now);
            s.Handle(Convert.FromHexString("01AC00"), now);
            Assert.Contains(s.Tick(now + 5), m => m.SequenceEqual(InstanceNpcsPoe2.Talk(s.ServerObjectId(i))));
            return s.Handle(Convert.FromHexString("00A10000"), now + 5);
        }

        var session = sailing ? Ashore("MakoruSetSail", "SettingSail") : Ashore("MakoruSetSail");
        var (flags, bag) = (session.QuestFlags.ToArray(), session.MainInventory.ToArray());
        Assert.Single(bag);
        var beside = session.Walk.Cell(0);
        Pick(session, kanu, 0);
        if (sailing)
        {
            Assert.Empty(session.InAreaTaken);   // refused: she stays
            Assert.InRange(Math.Abs(session.Walk.Cell(6).X - beside.X), 0, 20);
            return;
        }
        // One use, one crossing: the option again finds no dialogue.
        Assert.Empty(session.Handle(Convert.FromHexString("00A10000"), 5.1));
        var (_, deck) = Assert.Single(session.InAreaTaken);
        Assert.InRange(Math.Max(Math.Abs(deck.X - 1700), Math.Abs(deck.Y - 200)), 1, 20);
        Assert.Equal(deck, session.Walk.Cell(6));
        Assert.Null(session.LeavingTo);
        Assert.Equal(flags, session.QuestFlags);
        Assert.Equal(bag, session.MainInventory);
        // The ship's panel opens from there, and sails.
        byte[] panel = InstanceWaypointsPoe2.OpenUi(InstanceWaypointsPoe2.WorldPanelUi, 0, InstanceWaypointsPoe2.ShipMode);
        Assert.Single(Pick(session, makoru, 7), m => m.SequenceEqual(panel));
        Assert.Contains(session.Handle(Convert.FromHexString("005B00" + Port.Hash.ToString("X4") + "0000100200"), 12), m => m.SequenceEqual(InstanceProtocolPoe2.ChangeArea(Port.Hash)));
        Assert.Equal(flags, session.QuestFlags);
        // Without Makoru's flag the crossing is the same, but her option is refused and nobody sails.
        var unhired = Ashore();
        Pick(unhired, kanu, 0);
        Assert.Single(unhired.InAreaTaken);
        Assert.DoesNotContain(Pick(unhired, makoru, 7), m => m.SequenceEqual(panel));
        Assert.Null(unhired.LeavingTo);
    }
}
