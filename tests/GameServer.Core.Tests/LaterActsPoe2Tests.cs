using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Placed = GameServer.Core.World.Poe2Areas.PlacedObject;

namespace GameServer.Core.Tests;

/// <summary>PoE2 wave 90: the areas past Act 1 (Poe2Areas.ServeLaterActs), their exits by entrance sets and entrance
/// points, the caravan's travel (C→S 0x143) and the towns' connection travel (C→S 0x5b), with the real ids, hashes and
/// connections of WorldAreas (build 26744644). The served areas are global: the tests of this class run one at a time
/// and serve Act 1 alone again after.</summary>
[Collection(SharedState.Name)]
public class LaterActsPoe2Tests : SharedState
{
    static readonly Poe2Areas.Area G2Town = new("G2_town", 0x6a61, 32,
        ["G2_1", "G2_2", "G2_4_1", "G2_5_1", "G2_6", "G2_8", "G2_10_1", "G2_11", "G2_12", "G2_13", "G2_3a", "G3_1", "ExpeditionSubArea_Kalguur_Act2",
         "G2_1", "G2_2", "G2_4_1", "G2_5_1", "G2_6", "G2_8", "G2_10_1", "G2_11", "G2_12", "G2_13", "G2_3a", "G3_1", "ExpeditionSubArea_Kalguur_Act2"],
        Town: true, Act: 2);
    static readonly Poe2Areas.Area G2_1 = new("G2_1", 0xf9cf, 16, ["G1_town", "G2_town", "G2_town"], Act: 2);
    static readonly Poe2Areas.Area G2_2 = new("G2_2", 0x9539, 19, ["G2_town", "G2_3", "G2_town"], Act: 2);
    static readonly Poe2Areas.Area G3Town = new("G3_town", 0xf1ed, 44, ["G3_1", "G3_3", "G3_12", "G3_14", "G3_8", "G3_12", "G3_12"], Town: true, Act: 3);
    static readonly Poe2Areas.Area G3_1 = new("G3_1", 0x7aec, 33, ["G2_town", "G3_town"], Act: 3);
    static readonly Poe2Areas.Area G3_3 = new("G3_3", 0x9639, 34, ["G3_town", "G3_2_1", "G3_2_2", "G3_4"], Act: 3);
    static readonly Poe2Areas.Area G3_14 = new("G3_14", 0x8c3f, 43, ["G3_town", "G3_16"], Act: 3);
    static readonly Poe2Areas.Area G4Town = new("G4_town", 0xd423, 53, ["G3_town", "G4_1_1"], Town: true, Act: 4);
    static readonly Poe2Areas.Area G4_1_1 = new("G4_1_1", 0x47a7, 46, ["G4_town", "G4_1_2"], Act: 4);

    static readonly Poe2Travel.Caravan Caravan = new("G2_town",
        [new(0, "G2_1"), new(1, "G2_2", "CaravanToTraitorsPassage", ["G3_1"])]);

    public LaterActsPoe2Tests()
    {
        Poe2Areas.ServeLaterActs([G2Town, G2_1, G2_2, G3Town, G3_1, G3_3, G3_14, G4Town, G4_1_1]);
        Poe2Travel.Current = Caravan;
    }

    public override void Dispose()
    {
        Poe2Areas.ServeLaterActs([]);
        Poe2Travel.Current = null;
        base.Dispose();
    }

    const string Animate = "Metadata/MiscellaneousObjects/AreaTransition_Animate";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] CaravanStop(int stop) => [0x01, 0x43, 0x00, (byte)stop];
    static byte[] TravelTo(ushort hash) => Convert.FromHexString("005B" + "00" + hash.ToString("X4") + "00001002" + "00");

    static InstanceSessionPoe2 Session(Poe2Areas.Area area, bool travel = true, IEnumerable<string>? flags = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), walkSpeed: 10,
            questFlags: flags, quests: Poe2Quests.Empty, area: area) { LaterActsTravel = travel };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Fact]
    public void Areas_past_act_one_are_served_by_hash_and_id_after_act_ones()
    {
        Assert.Equal("G2_2", Poe2Areas.ByHash(0x9539)?.Id);
        Assert.Equal((byte)44, Poe2Areas.ById("G3_town")!.Level);
        Assert.True(Poe2Areas.ById("G4_town")!.Town);
        Assert.Same(Poe2Areas.Act1[0], Poe2Areas.ById("G1_town"));
        // Act 1's table wins: a later area with an Act 1 id or hash is left out.
        Poe2Areas.ServeLaterActs([new("G1_town", 0x1234, 1, []), new("G2_x", 0x3f70, 1, []), G2_2]);
        Assert.Null(Poe2Areas.ByHash(0x1234));
        Assert.Null(Poe2Areas.ById("G2_x"));
        Assert.Equal(["G2_2"], Poe2Areas.LaterActs.Select(a => a.Id));
    }

    // An area without a level sends the character on to a town: no visit, no opening flag, no town waypoint saved.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_area_that_sends_the_character_on_is_not_visited(bool stays)
    {
        var quests = new Poe2Quests(["Visited-G2_7", "TitanGrottoEntranceOpen", "Visited-G2_town"], [new("G2_town", G2Town.Hash, 32, true)],
            entered: new Dictionary<string, string[]> { ["G2_7"] = ["Visited-G2_7"], ["G2_town"] = ["Visited-G2_town"] },
            granted: new Dictionary<string, string[]> { ["G2_7"] = ["TitanGrottoEntranceOpen"] });
        List<string> flags = [], waypoints = [];
        foreach (var area in new[] { new Poe2Areas.Area("G2_7", 0x1b0e, 27, ["G2_town"], Act: 2), G2Town })
            _ = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), quests: quests, area: area,
                onQuestFlags: flags.AddRange, onWaypoints: waypoints.AddRange, entered: stays);

        string[] visited = stays ? ["TitanGrottoEntranceOpen", "Visited-G2_7", "Visited-G2_town"] : [], reached = stays ? ["G2_town"] : [];
        Assert.Equal(visited, flags.Order(StringComparer.Ordinal));
        Assert.Equal(reached, waypoints);
    }

    [Fact]
    public void Alvas_talk_at_the_sealed_gate_opens_the_way_to_the_drowned_city()
    {
        var g3_8 = new Poe2Areas.Area("G3_8", 0x1b0d, 39, ["G3_town"], Act: 3);
        Poe2Areas.ServeLaterActs([G3Town, G3_1, G3_3, G3_14, g3_8]);
        const string room = "Metadata/Terrain/Gallows/Act3/3_town/Rooms/town_01.arm";
        Placed entrance = new("Metadata/Terrain/Gallows/Act3/3_town/Objects/SunkenCityEntrance", "Metadata/Effects/Spells/portal/portal.ao", room, 425, 264, 0)
            { Way = "entrance5", Scripted = true };

        var exit = Assert.Single(Poe2Areas.Exits(G3Town, [entrance], []));
        Assert.Equal((g3_8.Hash, "AlvaG3BarrierQuestSeen"), (exit.DestinationHash16, exit.OpenFlag));
        Assert.False(exit.Open(new HashSet<string> { "WaterLevelLowered" }));
        Assert.True(exit.Open(new HashSet<string> { "AlvaG3BarrierQuestSeen" }));
    }

    [Fact]
    public void The_desert_map_opens_the_world_panel_that_moves_the_caravan()
    {
        var table = Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType(Poe2Travel.MapTable, ["Positioned", "Animated", "InteractionAction", "NPC"]), 205, 200);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: [table], quests: Poe2Quests.Empty, area: G2Town) { LaterActsTravel = true };
        var sent = Act2And3QuestsPoe2Tests.Open(session, 0x1001);

        // Kind 0, the table, mode 1: the only mode in which the client's pin sends 0x143.
        Assert.Contains(sent, m => m.SequenceEqual(InstanceWaypointsPoe2.OpenUi(0, 0x1001, 1)));
        Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceNpcsPoe2.Talk(0x1001)));
        Assert.Contains(Poe2Travel.MapTableSeen, session.QuestFlags);
    }

    [Fact]
    public void A_room_with_several_entrances_leads_where_they_agree()
    {
        // The Traitor's Passage: entrance_01.arm names entrance1 and entrance3, both the caravan.
        const string room = "Metadata/Terrain/Gallows/Act2/2_2/Rooms/Unique/entrance_01.arm";
        Placed[] objects = [new(Animate, "c.ao", room, 1084, 280, 0)];
        var notes = new List<string>();

        var exits = Poe2Areas.Exits(G2_2, objects, notes, roomDestinations: new Dictionary<string, string> { [room] = "G2_town" });

        Assert.Equal((G2Town.Hash, 1084, 280), exits.Select(e => (e.DestinationHash16, e.GridX, e.GridY)).Single());
        Assert.Null(exits[0].Index);   // not a town: no index
        Assert.Empty(notes);
    }

    [Fact]
    public void A_town_exit_leads_to_the_nearest_entrance_point_of_its_room()
    {
        // The Act 3 camp (seed 1): town_01.arm's two exits and the past town's one, with the rooms' entrance points.
        const string town = "Metadata/Terrain/Gallows/Act3/3_town/Rooms/town_01.arm", past = "Metadata/Terrain/Gallows/Act3/3_town/Rooms/past_town_01.arm";
        Placed[] objects = [new(Animate, "g.ao", town, 255, 803, 0), new(Animate, "g.ao", town, 507, 996, 0), new(Animate, "g.ao", past, 2357, 263, 0)];
        (string, int, int, int)[] points =
            [(town, 1, 287, 805), (town, 2, 495, 964), (town, 3, 424, 383), (town, 5, 425, 287), (town, 7, 289, 806), (town, 6, 430, 833), (past, 4, 2357, 286)];
        var notes = new List<string>();

        var exits = Poe2Areas.Exits(G3Town, objects, notes, entrancePoints: points);

        Assert.Equal(["G3_1", "G3_3", "G3_14"], exits.Select(e => Poe2Areas.ByHash(e.DestinationHash16)!.Id));
        Assert.Equal([0, 1, 2], exits.Select(e => e.Index));   // a town's exits carry an index
        Assert.Empty(notes);
        // A point of another room, or farther than the reach, names nothing.
        Assert.Empty(Poe2Areas.Exits(G3Town, [new(Animate, "g.ao", "other.arm", 255, 803, 0)], [], entrancePoints: points));
        Assert.Empty(Poe2Areas.Exits(G3Town, [new(Animate, "g.ao", town, 255 + Poe2Areas.EntrancePointReach + 40, 803, 0)], [], entrancePoints: points));
    }

    [Fact]
    public void The_caravan_stop_message_travels_to_the_stops_area()
    {
        Assert.Equal(1, Poe2Travel.ReadCaravanStop(CaravanStop(1)));
        Assert.Null(Poe2Travel.ReadCaravanStop([0x01, 0x43, 0x00]));
        Assert.True(InstanceSessionPoe2.CanFrame(Poe2Travel.CaravanStopId));
        var session = Session(G2Town);

        var sent = session.Handle(CaravanStop(0), 1);

        Assert.Equal([InstanceProtocolPoe2.ChangeArea(G2_1.Hash)], sent);
        Assert.Equal(G2_1.Hash, session.LeavingTo);
        Assert.False(session.LeavingAtWaypoint);
        Assert.Equal(0, session.CaravanStopTaken);
        Assert.Empty(session.Handle(CaravanStop(1), 2));   // already leaving
    }

    [Fact]
    public void A_stop_sets_its_quest_flag_and_needs_the_caravan_town_and_the_switch()
    {
        // Wave 103: the stop's flag (InSandstormTown) is where the caravan stands, set by the travel, not a condition.
        var noFlag = Session(G2Town);
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(G2_2.Hash), noFlag.Handle(CaravanStop(1), 1)[^1]);
        Assert.Contains("CaravanToTraitorsPassage", noFlag.QuestFlags);
        Assert.Null(noFlag.TravelRefused);

        Assert.Empty(Session(G2Town).Handle(CaravanStop(7), 1));          // no such stop
        Assert.Empty(Session(G2_2).Handle(CaravanStop(0), 1));            // not in the caravan
        var off = Session(G2Town, travel: false);
        Assert.Empty(off.Handle(CaravanStop(0), 1));                      // Game_POE2_LATER_ACTS off
        Assert.Null(off.LeavingTo);
    }

    [Fact]
    public void The_caravan_goes_into_the_sandstorm_with_the_player_aboard()
    {
        // CaravanStops row 3 of build 27491293: G2_3s, which WorldAreas has without a topology, so it is no served area.
        Poe2Travel.Current = Caravan with { Stops = [.. Caravan.Stops, new(Caravan.Stops.Count, "G2_3s", "InSandstormTown")] };
        int storm = Caravan.Stops.Count;
        var session = Session(G2Town, flags: ["AncientGateKeyHeld"]);
        var sent = session.Handle(CaravanStop(storm), 1);
        Assert.Contains("InSandstormTown", session.QuestFlags);
        Assert.Null(session.LeavingTo);
        Assert.Null(session.TravelRefused);
        Assert.DoesNotContain(sent, m => m.Length > 1 && m[0] == 0x02 && m[1] == 0xf1);
        Assert.Empty(Session(G2_2).Handle(CaravanStop(storm), 1));        // not in the caravan
    }

    [Fact]
    public void The_caravan_in_the_sandstorm_has_left_the_last_stop_and_leaves_the_storm_with_its_flag()
    {
        const string Storm = "InSandstormTown", Horn = "AncientGateKeyHeld";
        Poe2Travel.Current = Caravan with { Stops = [.. Caravan.Stops, new(Caravan.Stops.Count, "G2_3s", Storm)] };
        int storm = Caravan.Stops.Count;
        var stops = new List<string>();
        IReadOnlyCollection<string> saved = [];
        var quests = new Poe2Quests([Horn, Storm], []);
        InstanceSessionPoe2 Aboard(IEnumerable<string> flags)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), walkSpeed: 10, questFlags: flags, quests: quests, area: G2Town,
                exits: [new(205, 200, G2_2.Hash, Index: 1)], onQuestFlags: f => saved = f) { LaterActsTravel = true, OnCaravanStop = stops.Add };
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
        void ClickExit(InstanceSessionPoe2 s, double at)
        {
            s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + s.ExitId(0).ToString("X8") + "000000CD" + "000000C8"), at);
            s.Handle(InstanceCombatPoe2Tests.Release, at);
            s.Tick(at + 3);
        }
        var parked = Aboard([Horn]);
        ClickExit(parked, 1);
        Assert.Equal(G2_2.Hash, parked.LeavingTo);

        var session = Aboard([Horn]);
        session.Handle(CaravanStop(storm), 1);
        ClickExit(session, 2);
        Assert.Null(session.LeavingTo);                                    // the way out leads to the stop before
        Assert.Equal((storm, "G2_3s"), (session.CaravanStopTaken, Assert.Single(stops)));
        Assert.Contains(Storm, saved);

        var sent = session.Handle(CaravanStop(0), 6);                      // a stop without a flag of its own
        Assert.Equal(G2_1.Hash, session.LeavingTo);
        Assert.Equal(["G2_3s", "G2_1"], stops);
        Assert.DoesNotContain(Storm, session.QuestFlags);
        Assert.DoesNotContain(Storm, saved);
        Assert.Contains(Horn, saved);
        Assert.Contains(InstanceQuestsPoe2.PlayerQuestFlags(session.PlayerId, quests.FlagRows(session.QuestFlags)), sent);
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(G2_1.Hash), sent[^1]);
    }

    // The end of Act 1: by default to the dock (Act 1's way in), where the first step of Act 2 is; not by the waypoint.
    [Theory]
    [InlineData(true, "G1_town", "G2_1", (ushort)0xf9cf, false)]
    [InlineData(true, "G2_town", "G3_1", (ushort)0x7aec, true)]
    [InlineData(false, "G1_town", "G2_1", (ushort)0xf9cf, false)]
    public void A_dialogue_that_ends_an_act_travels_to_the_next_unless_switched_off(bool travels, string from, string to, ushort hash, bool atWaypoint)
    {
        var hooded = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act1/HoodedMentor", ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC"],
            Talk: [new(8, "Quests", Script: $"triggerer.EnableWaypoint({to}); triggerer.AreaTransitionTo({to}, false, 0.1); triggerer.FinishNPCChat();")], NpcRow: 279);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), walkSpeed: 10, area: Poe2Areas.ById(from),
            serverObjects: [Poe2ServerObjects.Of(hooded, 210, 200)], quests: new([], [new(from, Poe2Areas.ById(from)!.Hash, 1, true), new(to, hash, 2, false)]));
        if (!travels) session.QuestTravel = false;
        session.Handle(AreaGenerated, 0);
        session.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + session.ServerObjectId(0).ToString("X8") + "000000D2" + "000000C8"), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        var sent = session.Handle(Convert.FromHexString("00A10008"), 2);

        Assert.Contains(to, session.Waypoints);
        Assert.Null(session.TravelRefused);
        Assert.Equal(travels ? hash : (ushort?)null, session.LeavingTo);
        Assert.Equal(travels, sent.Any(m => m.SequenceEqual(InstanceProtocolPoe2.ChangeArea(hash))));
        Assert.Equal(atWaypoint, session.LeavingAtWaypoint);
    }

    [Fact]
    public void From_a_town_a_world_panel_pin_of_its_own_connection_travels_without_a_waypoint()
    {
        var port = Session(G4Town);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(G4_1_1.Hash)], port.Handle(TravelTo(G4_1_1.Hash), 1));
        Assert.Equal(G4_1_1.Hash, port.LeavingTo);

        Assert.Empty(Session(G4Town).Handle(TravelTo(G2_2.Hash), 1));     // not a connection of the port
        Assert.Empty(Session(G4_1_1).Handle(TravelTo(G4Town.Hash), 1));   // not a town
        Assert.Empty(Session(G4Town, travel: false).Handle(TravelTo(G4_1_1.Hash), 1));
    }

    // WorldAreas RequiredFlags: "Travel to Arastas" needs the captain's spear pieces.
    [Fact]
    public void A_towns_travel_needs_the_flags_of_the_area()
    {
        const string flag = "G4CaptainSpearPiecesAcquiredSeen";
        var arastas = new Poe2Areas.Area("G4_8b", 0xfed3, 52, ["G4_town", "G4_10"], Act: 4, RequiredFlags: [flag]);
        var beyond = new Poe2Areas.Area("G4_10", 0x1234, 52, ["G4_8b"], Act: 4);
        var port = G4Town with { Connections = ["G3_town", "G4_1_1", "G4_8b"] };
        Poe2Areas.ServeLaterActs([port, arastas, beyond, G4_1_1, G3_1]);

        var without = Session(port);
        Assert.Empty(without.Handle(TravelTo(arastas.Hash), 1));
        Assert.Null(without.LeavingTo);
        Assert.Contains(flag, without.TravelRefused);
        Assert.Contains("refused", without.TakeTravelNote());
        Assert.Null(without.TakeTravelNote());
        Assert.NotEmpty(without.Handle(TravelTo(G4_1_1.Hash), 2));        // the refusal holds nothing else up
        Assert.Null(without.TravelRefused);

        var with = Session(port, flags: [flag]);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(arastas.Hash)], with.Handle(TravelTo(arastas.Hash), 1));
        Assert.Null(with.TakeTravelNote());

        // Who was there before, or behind it, or in a later act, is not shut out.
        IReadOnlyList<string> Entered(string area) => ["Visited-" + area];
        Assert.False(Poe2Travel.Gate(port, arastas, new HashSet<string> { "Visited-G4_town", "Visited-G4_1_1", "Visited-G3_1" }, Entered).Open);
        foreach (string seen in (string[])["Visited-G4_8b", "Visited-G4_10"])
            Assert.True(Poe2Travel.Gate(port, arastas, new HashSet<string> { seen }, Entered).Open);
        Poe2Areas.ServeLaterActs([port, arastas, new("G5_1", 0x2345, 54, [], Act: 5)]);
        Assert.True(Poe2Travel.Gate(port, arastas, new HashSet<string> { "Visited-G5_1" }, Entered).Open);
    }

    [Fact]
    public void Travel_stays_open_and_is_logged_where_the_server_never_sets_the_flag()
    {
        string[] never = ["ExpeditionQuestDesharComplete", "ExpeditionQuestTheBonePitsComplete", "ExpeditionQuestKethComplete"];
        var expedition = new Poe2Areas.Area("ExpeditionSubArea_Kalguur_Act2", 0x3456, 25, ["G2_town"], Act: 2, RequiredFlags: never);
        var mixed = new Poe2Areas.Area("G2_11", 0x4567, 25, ["G2_town"], Act: 2, RequiredFlags: ["NEVER_SET", "SandstormHornUsed"]);
        Poe2Areas.ServeLaterActs([G2Town, expedition, mixed]);

        var session = Session(G2Town);
        Assert.Empty(session.Handle(TravelTo(mixed.Hash), 1));            // a flag the server does set is still asked for
        Assert.NotEmpty(session.Handle(TravelTo(expedition.Hash), 2));
        Assert.Null(session.TravelRefused);
        Assert.Contains("never sets", session.TakeTravelNote());
    }

    [Fact]
    public void The_caravans_stops_need_the_flags_of_their_areas()
    {
        Poe2Areas.ServeLaterActs([G2Town, G2_1, G2_2 with { RequiredFlags = ["RisuRevealedTraitorsPassage"] }]);
        var session = Session(G2Town);
        Assert.Empty(session.Handle(CaravanStop(1), 1));
        Assert.DoesNotContain("CaravanToTraitorsPassage", session.QuestFlags);
        Assert.NotEmpty(Session(G2Town, flags: ["RisuRevealedTraitorsPassage"]).Handle(CaravanStop(1), 1));
    }

    // "Set Sail" at another island's dock: BoatCaptainFemale's option 0, and hers after Tavakai (server-objects-later.json).
    [Theory]
    [InlineData("BoatCaptainFemale")]
    [InlineData("BoatCaptainFemaleTavakaiDefeated", "AratasAmbushComplete", "Act4BossDefeated")]
    public void The_ship_sails_from_any_dock_while_its_panel_is_open(string captain, params string[] flags)
    {
        Poe2Areas.Area port = G4Town with { Connections = [.. G4Town.Connections, "G4_2_1", "G4_7"] }, shrike = new("G4_2_1", 0x1b0d, 47, ["G4_town"], Act: 4);
        Poe2Areas.ServeLaterActs([G2_2, port, G4_1_1, shrike]);   // G4_7 is not served
        var type = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act4/LilyRothsCrew/" + captain, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC"],
            Talk: [new(0, "Quests", Requires: ["MakoruSetSail"], Script: "triggerer.SendOpenScreen( WaypointScreen, 0, 3 ); triggerer.FinishNPCChat();", Text: "Set Sail")]);
        InstanceSessionPoe2 Dock(bool asked = true)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
                serverObjects: [Poe2ServerObjects.Of(type, 210, 200)], questFlags: ["MakoruSetSail", .. flags], quests: Poe2Quests.Empty, area: G4_1_1)
                { LaterActsTravel = true, OpenScreens = true };
            Act2And3QuestsPoe2Tests.Open(s, 0x1001);
            if (asked) Assert.Contains(s.Handle(Convert.FromHexString("00A10000"), 2), m => m.SequenceEqual(InstanceWaypointsPoe2.OpenUi(0, 0, 3)));
            return s;
        }

        foreach (var to in new[] { shrike, port })
        {
            var sails = Dock();
            Assert.Equal([InstanceProtocolPoe2.ChangeArea(to.Hash)], sails.Handle(TravelTo(to.Hash), 3));
            Assert.Equal((to.Hash, false), (sails.LeavingTo, sails.LeavingAtWaypoint));
        }
        // Where the port's own pins do not lead either, and without her panel.
        foreach (ushort hash in new[] { G2_2.Hash, G4_1_1.Hash })
        {
            var stays = Dock();
            Assert.Empty(stays.Handle(TravelTo(hash), 3));
            Assert.Contains("G4_1_1", stays.TravelRefused);
        }
        Assert.Empty(Dock(asked: false).Handle(TravelTo(shrike.Hash), 3));
        // The panel closes for a walk, and for the next one spoken to.
        var walked = Dock();
        walked.Handle(HeldSkillsPoe2Tests.Move(-180, 0), 3);
        walked.Tick(4);
        Assert.Empty(walked.Handle(TravelTo(shrike.Hash), 4));
        var again = Dock();
        again.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + "00001001" + "000000D2" + "000000C8"), 3);
        again.Handle(InstanceCombatPoe2Tests.Release, 3);
        again.Tick(5);
        Assert.Empty(again.Handle(TravelTo(shrike.Hash), 5));
    }

    // "Return to Ship" and "Travel to Shore": the crew's options on an island's shore and aboard (server-objects-later.json).
    [Theory]
    [InlineData("returntoboat", 3649, 207)]
    [InlineData("rowtoshore", 563, 803)]
    [InlineData("returntoboat", null, null)]   // Game_POE2_ROW_BOAT=0
    public void The_crews_row_boat_takes_the_player_to_the_ship_and_ashore(string row, int? x, int? y)
    {
        Placed deck = new(Poe2Travel.ShipWaypoint, null, null, 3641, 207, 0), landing = new(Poe2Travel.RowBoatLanding, null, null, 555, 803, 0);
        var ways = Poe2Travel.RowBoatWays([deck, landing], null);
        Assert.Equal(2, ways.Count);
        Assert.Empty(Poe2Travel.RowBoatWays([landing], null));   // no ship beside it
        Assert.Empty(Poe2Travel.RowBoatWays([deck], null));
        var type = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act4/KaruiFirstMate/KaruiFirstMateDinghyShore", ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC"],
            Talk: [new(0, "Quests", Excludes: ["SettingSail"], Script: $"triggerer.DispatchRulesetEvent({row}); triggerer.FinishNPCChat();")]);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: [Poe2ServerObjects.Of(type, 210, 200)], quests: Poe2Quests.Empty, area: G4_1_1)
            { RowBoatWays = x is null ? new Dictionary<string, (int X, int Y)>() : ways };
        Act2And3QuestsPoe2Tests.Open(s, 0x1001);
        var sent = s.Handle(Convert.FromHexString("00A10000"), 2);

        Assert.Contains(sent, m => m.SequenceEqual(InstanceNpcsPoe2.Talk(0)));
        Assert.Null(s.LeavingTo);
        Assert.Equal(x is null ? [] : new (int, int)[] { (x.Value, y!.Value) }, s.InAreaTaken.Select(t => t.To));
        Assert.Equal(x is not null, sent.Any(m => m.SequenceEqual(InstanceMovementPoe2.Teleport(0x1000, x ?? 0, y ?? 0))));
    }

    [Fact]
    public void The_caravan_stops_serve_their_areas_and_the_caravan_exit_goes_where_it_is_parked()
    {
        Assert.Equal(1, Caravan.Serving("G3_1")!.Index);
        Assert.Equal(0, Caravan.Serving("G2_1")!.Index);
        Placed[] objects = [new(Poe2Travel.CaravanExitType, "generic_cylinder_red_1.ao", "town_Worship.arm", 563, 297, 0.26f)];

        var exit = Poe2Travel.CaravanExit(G2Town, objects, "G2_2")!;

        Assert.Equal((563, 297, G2_2.Hash, 0), (exit.GridX, exit.GridY, exit.DestinationHash16, exit.Index));
        Assert.Null(Poe2Travel.CaravanExit(G2Town, [], "G2_2"));
        Assert.Null(Poe2Travel.CaravanExit(G2Town, objects, "G9_nowhere"));
    }

    [Fact]
    public void A_connection_is_reached_by_an_exit_the_caravan_or_the_World_panel()
    {
        Placed[] doors = [new(Poe2Travel.CaravanExitType, "generic_cylinder_red_1.ao", "town_Worship.arm", 563, 297, 0.26f)];
        string? Way(Poe2Areas.Area from, Poe2Areas.Area to, Placed[] objects, params AreaTransitionObjectPoe2[] exits) => Poe2Travel.WayTo(from, to, exits, objects);

        Assert.Equal("exit", Way(G2_2, G2Town, [], new AreaTransitionObjectPoe2(10, 10, G2Town.Hash)));
        Assert.Null(Way(G2_2, G2Town, [], new AreaTransitionObjectPoe2(10, 10, G2_1.Hash)));
        Assert.Null(Way(G2_2, G2Town, [], new AreaTransitionObjectPoe2(10, 10, G2Town.Hash, InAreaTarget: (20, 20))));   // stairs
        Assert.Equal("caravan", Way(G2Town, G2_2, doors));
        Assert.Equal("caravan", Way(G2Town, G3_1, doors));      // an area of stop 1's
        Assert.Null(Way(G2Town, G2_2, []));
        Assert.Equal("World panel", Way(G4Town, G4_1_1, []));
    }

    [Fact]
    public void A_player_of_an_area_without_a_level_goes_to_the_nearest_town_and_never_back_to_it()
    {
        string[] Towns(Poe2Areas.Area failed) => [.. Poe2Travel.RescueTowns(failed).Select(a => a.Id)];

        Assert.Equal(["G2_town", "G3_town", "G1_town"], Towns(G3_1));   // the towns it connects to, its act's, Act 1's
        Assert.Equal(["G2_town", "G1_town"], Towns(G2_2));
        Assert.Equal(["G1_town"], Towns(G3Town));
        Assert.Empty(Towns(Poe2Areas.ById("G1_town")!));

        Poe2Areas.Area map = new("MapMire", 0x7001, 65, []), hub = new("G_Endgame_Town", 0x7002, 65, [], Town: true);
        try
        {
            Poe2Areas.ServeEndgame([map, hub]);
            Assert.Equal(["G1_town"], Towns(map));                       // no hub without the endgame's rules
        }
        finally { Poe2Areas.ServeEndgame([]); }
    }

    [Fact]
    public void Without_an_exit_back_the_arrival_is_a_marker_then_the_waypoint_then_an_exit_then_an_npc()
    {
        Placed marker = new("Metadata/MiscellaneousObjects/AreaTransition_Auto", null, "r.arm", 50, 60, 0);
        Placed waypoint = new("Metadata/MiscellaneousObjects/Waypoint", "w.ao", "r.arm", 300, 300, 0);
        Placed npc = new("Metadata/NPC/Four_Act4/AngeKingsmarch", "n.ao", "r.arm", 700, 700, 0);
        AreaTransitionObjectPoe2[] exits = [new(500, 500, G4Town.Hash)];

        Assert.Equal((50, 60), Poe2Travel.FallbackArrival([waypoint, marker], exits, null));
        Assert.Equal((308, 300), Poe2Travel.FallbackArrival([waypoint], exits, null));
        Assert.Equal((508, 500), Poe2Travel.FallbackArrival([npc], exits, null));
        Assert.Equal((708, 700), Poe2Travel.FallbackArrival([npc], [], null));
        Assert.Null(Poe2Travel.FallbackArrival([], [], null));
        // An island of Act 4 (G4_11_1b seed 2): on the shore, not by the waypoint of the ship beside it or the ladder on its deck.
        Placed[] island = [new("Metadata/Terrain/Gallows/Act4/4_town/Objects/WaypointBoat", null, null, 3641, 207, 0),
            new(Poe2Travel.ShipLadder, null, null, 3702, 168, 0), new(Poe2Travel.RowBoatLanding, null, null, 555, 803, 0)];
        Assert.Equal((563, 803), Poe2Travel.FallbackArrival(island, [], null));
        Assert.Equal((563, 803), Poe2Areas.Arrival(G4Town.Hash, [new(3702, 168, G4Town.Hash)], island, null));
        // An endgame map: by its return portal, whatever its first object is (MapVaalCity's is a water source at (1311, 2553)).
        var portal = new Poe2Areas.PlacedObject(Poe2Travel.MapPortalType, null, null, 1391, 2071, 0);
        Assert.Equal((1399, 2071), Poe2Travel.FallbackArrival([npc, waypoint, portal], exits, null));
        // The nearest ground, however far: never a cell nobody can stand on.
        Assert.Equal((700, 760), Poe2Travel.FallbackArrival([npc], [], (x, y) => x == 700 && y == 760));
        // A marker off the walkable ground is passed over.
        Assert.Equal((308, 292), Poe2Travel.FallbackArrival([marker, waypoint], exits, (x, y) => x >= 300));
    }

    [Fact]
    public void A_stop_chosen_again_or_changed_during_the_departure_does_nothing()
    {
        foreach (int second in new[] { 0, 1 })
        {
            var session = Session(G2Town);
            Assert.Equal(InstanceProtocolPoe2.ChangeArea(G2_1.Hash), session.Handle(CaravanStop(0), 1)[^1]);
            var flags = session.QuestFlags.ToArray();
            var sent = session.Handle(CaravanStop(second), 1.1).Concat(session.Handle(CaravanStop(1 - second), 1.2)).ToList();
            for (double now = 1.3; now < 4; now += 0.1) sent.AddRange(session.Tick(now));
            Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceProtocolPoe2.ChangeArea(G2_1.Hash)) || m.SequenceEqual(InstanceProtocolPoe2.ChangeArea(G2_2.Hash)));
            Assert.Equal(G2_1.Hash, session.LeavingTo);
            Assert.Equal(flags, session.QuestFlags);
        }
    }

    [Fact]
    public void Boarding_and_coming_back_visit_no_stop_until_one_is_chosen()
    {
        var quests = new Poe2Quests(["Visited-G2_town", "Visited-G2_1", "Visited-G2_2", "CaravanToTraitorsPassage"], [],
            entered: new Dictionary<string, string[]> { ["G2_town"] = ["Visited-G2_town"], ["G2_1"] = ["Visited-G2_1"], ["G2_2"] = ["Visited-G2_2"] },
            granted: new Dictionary<string, string[]> { ["G2_town"] = ["Visited-G2_1", "Visited-G2_2"], ["G2_2"] = ["CaravanToTraitorsPassage"] });
        InstanceSessionPoe2 Enter(Poe2Areas.Area area, IEnumerable<string>? flags)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), walkSpeed: 10, questFlags: flags, quests: quests, area: area) { LaterActsTravel = true };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            return session;
        }
        string Visits(InstanceSessionPoe2 s) => string.Join(' ', s.QuestFlags.Where(f => f.StartsWith("Visited", StringComparison.Ordinal)).Order());
        var boarded = Enter(G2Town, null);
        string first = Visits(boarded);
        Assert.DoesNotContain("Visited-G2_2", first);                          // the gated stop
        var back = Enter(G2Town, boarded.QuestFlags);
        Assert.Equal(first, Visits(back));
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(G2_1.Hash), back.Handle(CaravanStop(0), 1)[^1]);
        Assert.DoesNotContain("Visited-G2_2", Visits(back));
        var there = Enter(G2_1, back.QuestFlags);
        Assert.Equal("Visited-G2_1 Visited-G2_town", Visits(there));
    }
}
