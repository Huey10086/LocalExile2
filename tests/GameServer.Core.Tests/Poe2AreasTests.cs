using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Placed = GameServer.Core.World.Poe2Areas.PlacedObject;

namespace GameServer.Core.Tests;

/// <summary>PoE2 areas, their captured exits and arrivals (PORTING-POE2.md, wave 19).</summary>
public class Poe2AreasTests
{
    const string Animate = "Metadata/MiscellaneousObjects/AreaTransition_Animate", Auto = "Metadata/MiscellaneousObjects/AreaTransition_Auto";
    const string Rooms = "Metadata/Terrain/Gallows/Act1/1_2/Rooms/Unique/";
    const string Cylinder = "Metadata/Effects/Environment/area_transition/generic_cylinder.ao";

    // Clearfell seed 1 as captured live (2026-11-04).
    static readonly Placed[] Clearfell =
    [
        new(Animate, Cylinder, Rooms + "lumbermill_exteriorN.arm", 1001, 474, MathF.PI),
        new(Auto, null, Rooms + "lumbermill_exteriorN.arm", 1001, 460, 0),
        new("Metadata/MiscellaneousObjects/Checkpoint", null, Rooms + "lumbermill_exteriorN.arm", 1037, 534, MathF.PI),
        new(Animate, Cylinder, Rooms + "exit_woods.arm", 280, 999, MathF.PI / 2),
        new(Auto, null, Rooms + "exit_woods.arm", 262, 1001, MathF.PI / 2),
        new(Animate, Cylinder.Replace(".ao", "_vert.ao"), Rooms + "mud_entrance_woods_2.arm", 655, 1406, 0),
        new(Auto, null, Rooms + "mud_entrance_woods_2.arm", 658, 1412, MathF.PI / 2),
    ];

    static Poe2Areas.Area Area(string id) => Poe2Areas.ById(id)!;

    [Fact]
    public void Each_exit_leads_to_the_connection_its_room_is_the_entrance_to()
    {
        var notes = new List<string>();

        var exits = Poe2Areas.Exits(Area("G1_2"), Clearfell, notes);

        Assert.Empty(notes);
        Assert.Equal([("G1_town", 1001, 474), ("G1_4", 280, 999), ("G1_3", 655, 1406)],
            exits.Select(e => (Poe2Areas.ByHash(e.DestinationHash16)!.Id, e.GridX, e.GridY)));
        Assert.All(exits, e => Assert.Null(e.Index));
        Assert.Equal(MathF.PI, exits[0].Rotation);
        Assert.Equal(Cylinder, exits[0].Model);
    }

    [Fact]
    public void Town_exits_carry_an_index_and_follow_their_model()
    {
        Placed[] town =
        [
            new("Metadata/MiscellaneousObjects/AreaTransition", "Metadata/Terrain/Woods/Lumbermill/lumbermill_transition.ao", "town_1.arm", 115, 376, 4.61f),
            new(Animate, Cylinder, "town_1.arm", 324, 189, MathF.PI),
        ];

        var exits = Poe2Areas.Exits(Area("G1_town"), town, []);

        Assert.Equal("G1_2", Poe2Areas.ByHash(Assert.Single(exits).DestinationHash16)!.Id);
        Assert.Equal(1, exits[0].Index);      // the lumbermill's, which is not served, keeps 0
    }

    [Fact]
    public void The_camps_three_gates_lead_to_Clearfell_and_one_arrives_at_the_east_one()
    {
        // The camp's exits as captured (seed 1): the lumbermill's and the north, east and south gates.
        Placed[] town =
        [
            new(Animate, "Metadata/Terrain/Woods/Lumbermill/lumbermill_transition.ao", "town_1.arm", 115, 376, 4.61f),
            new(Animate, Cylinder, "town_1.arm", 324, 189, MathF.PI),
            new(Animate, Cylinder, "town_1.arm", 453, 284, 4.71f),
            new(Animate, Cylinder, "town_1.arm", 383, 398, 0),
        ];
        var notes = new List<string>();

        var exits = Poe2Areas.Exits(Area("G1_town"), town, notes);

        // The official town has no way back to the Riverbank (28 Dec, 1.0.1).
        Assert.Equal([(453, 284), (324, 189), (383, 398)], exits.Select(e => (e.GridX, e.GridY)));
        Assert.Equal([2, 1, 3], exits.Select(e => e.Index));
        Assert.All(exits, e => Assert.Equal((Animate, new AreaTransitionObjectPoe2(e.GridX, e.GridY, e.DestinationHash16, e.Index, Model: Cylinder).Blob().Length + 2), (e.TypePath, e.Blob().Length)));
        Assert.Single(notes);
        // Coming back from Clearfell the player appears by that gate.
        var (x, y) = Poe2Areas.Arrival(Area("G1_2").Hash, exits, town, null)!.Value;
        Assert.Equal((461, 284), (x, y));
    }

    [Fact]
    public void An_exit_without_a_known_destination_is_left_out_with_a_note()
    {
        var notes = new List<string>();

        var exits = Poe2Areas.Exits(Area("G1_3"), [Clearfell[0]], notes);

        Assert.Empty(exits);
        Assert.Contains("no destination", Assert.Single(notes));
    }

    [Fact]
    public void Without_a_rule_an_exit_leads_to_the_connection_its_room_is_the_entrance_to()
    {
        // The Red Vale (no rules): its generated level names entrance_redvale.arm's node entrance1, the way to the Grelwood.
        const string room = "Metadata/Terrain/Gallows/Act1/1_5/Rooms/entrance_redvale.arm";
        Placed[] redVale = [new(Animate, Cylinder, room, 1270, 929, 0), new(Animate, Cylinder, "boss.arm", 100, 100, 0)];
        var notes = new List<string>();

        var exits = Poe2Areas.Exits(Area("G1_5"), redVale, notes, new Dictionary<string, int> { [room] = 1 });

        Assert.Equal(("G1_4", 1270, 929), exits.Select(e => (Poe2Areas.ByHash(e.DestinationHash16)!.Id, e.GridX, e.GridY)).Single());
        Assert.Contains("no destination known", Assert.Single(notes));
        Assert.False(Poe2Areas.ExitsRuled(Area("G1_5"), redVale));
    }

    [Fact]
    public void A_rule_wins_over_the_rooms_entrance_and_an_entrance_past_the_connections_is_left_out()
    {
        var notes = new List<string>();
        var entrances = new Dictionary<string, int> { [Rooms + "exit_woods.arm"] = 1, [Rooms + "mud_entrance_woods_2.arm"] = 2 };

        var clearfell = Poe2Areas.Exits(Area("G1_2"), Clearfell, notes, entrances);
        var mud = Poe2Areas.Exits(Area("G1_3"), [Clearfell[5]], notes, entrances);

        Assert.Equal(["G1_town", "G1_4", "G1_3"], clearfell.Select(e => Poe2Areas.ByHash(e.DestinationHash16)!.Id));
        Assert.True(Poe2Areas.ExitsRuled(Area("G1_2"), Clearfell));
        Assert.Empty(mud);
        Assert.Contains("entrance2, but the area has 1 connections", Assert.Single(notes));
    }

    [Fact]
    public void Arriving_from_an_area_is_at_the_marker_by_the_exit_back()
    {
        var exits = Poe2Areas.Exits(Area("G1_2"), Clearfell, []);

        Assert.Equal((1001, 460), Poe2Areas.Arrival(Area("G1_town").Hash, exits, Clearfell, null));
        Assert.Equal((262, 1001), Poe2Areas.Arrival(Area("G1_4").Hash, exits, Clearfell, null));
        Assert.Equal((658, 1412), Poe2Areas.Arrival(Area("G1_3").Hash, exits, Clearfell, null));
        Assert.Null(Poe2Areas.Arrival(Area("G1_5").Hash, exits, Clearfell, null));
    }

    [Fact]
    public void A_marker_off_the_walkable_ground_gives_way_to_a_walkable_cell_by_the_exit()
    {
        // Clearfell's markers sit in the exit tiles' blocked border (live 2026-11-04: the player arrived through walls).
        var exits = Poe2Areas.Exits(Area("G1_2"), Clearfell, []);
        bool Walkable(int x, int y) => y >= 478 && x is >= 990 and <= 1012;

        var (x, y) = Poe2Areas.Arrival(Area("G1_town").Hash, exits, Clearfell, Walkable)!.Value;

        Assert.True(Walkable(x, y));
        Assert.True(Math.Max(Math.Abs(x - 1001), Math.Abs(y - 474)) > InstanceSessionPoe2.ExitReach);
        Assert.Equal((1001, 460), Poe2Areas.Arrival(Area("G1_town").Hash, exits, Clearfell, (_, _) => true));
    }

    [Fact]
    public void Without_a_marker_the_arrival_is_a_walkable_cell_out_of_the_exits_reach()
    {
        AreaTransitionObjectPoe2[] gate = [new(324, 189, Area("G1_2").Hash)];

        var (x, y) = Poe2Areas.Arrival(Area("G1_2").Hash, gate, [], (cx, cy) => cy >= 197)!.Value;

        Assert.True(y >= 197);
        Assert.True(Math.Max(Math.Abs(x - 324), Math.Abs(y - 189)) > InstanceSessionPoe2.ExitReach);
    }

    [Fact]
    public void An_exit_set_into_a_wall_is_arrived_at_out_of_reach_of_the_ground_it_is_taken_from()
    {
        // The exit is 12 cells inside the wall, taken at (324, 201): the first squares round its own cell to meet
        // the passage below meet it 4 cells beside the trigger, on top of the exit.
        AreaTransitionObjectPoe2[] gate = [new(324, 189, Area("G1_2").Hash)];
        static bool Walkable(int x, int y) => y >= 201 && x is >= 320 and <= 328;

        var (x, y) = Poe2Areas.Arrival(Area("G1_2").Hash, gate, [], Walkable)!.Value;

        Assert.Equal((324, 201), InstanceSessionPoe2.ExitTrigger(324, 189, Walkable));
        Assert.True(Walkable(x, y));
        Assert.True(Math.Max(Math.Abs(x - 324), Math.Abs(y - 201)) > InstanceSessionPoe2.ExitReach, $"({x}, {y})");
    }

    [Fact]
    public void An_exit_deeper_in_a_wall_than_the_search_is_arrived_at_on_walkable_ground()
    {
        AreaTransitionObjectPoe2[] gate = [new(324, 189, Area("G1_2").Hash)];
        static bool Walkable(int x, int y) => y >= 214;   // 25 cells off: G5_1's first exit (seed 1)

        var (x, y) = Poe2Areas.Arrival(Area("G1_2").Hash, gate, [], Walkable)!.Value;

        Assert.True(Walkable(x, y), $"({x}, {y})");
    }

    [Fact]
    public void An_arrival_is_on_the_ground_joined_to_the_exit()
    {
        AreaTransitionObjectPoe2[] gate = [new(300, 300, Area("G1_2").Hash)];
        // A room to the east; beyond a wall to the west another one, which the squares round the exit meet first.
        static bool Walkable(int x, int y) => x is >= 299 and <= 320 && y is >= 299 and <= 301 || x <= 292;

        var (x, y) = Poe2Areas.Arrival(Area("G1_2").Hash, gate, [], Walkable)!.Value;

        Assert.Equal(308, x);
        Assert.InRange(y, 299, 301);
    }

    [Fact]
    public void An_exit_in_a_closed_pocket_is_arrived_at_by_the_point_its_room_names()
    {
        // G2_1's way back to Act 1 (seed 1): 7 cells of ground round the exit, the room's entrance1 on the main ground.
        const string Room = "entrance_01.arm";
        ushort from = Area("G1_2").Hash;
        AreaTransitionObjectPoe2[] exits = [new(493, 2136, from, Way: "entrance1disabled")];
        Placed[] objects = [new(Animate, Cylinder, Room, 493, 2136, 0, Way: "entrance1disabled")];
        static bool Walkable(int x, int y) => x is >= 513 and <= 516 && y == 2124 || x >= 525;

        Assert.Equal((535, 2123), Poe2Areas.Arrival(from, exits, objects, Walkable,
            [new("entrance2", 540, 2100, 0, Room), new("entrance1", 600, 2100, 0, "other.arm"), new("entrance1", 520, 2123, 0, Room), new("entrance1", 535, 2123, 0, Room)]));
        Assert.Null(Poe2Areas.Arrival(from, exits, objects, Walkable));     // no such point: not arrived at in the pocket
    }

    [Fact]
    public void The_second_tomb_is_a_level_higher()
    {
        // Seen on the official servers, 2026-12-11: G1_8 at 8, then G1_9 at 9, then new G1_8 instances at 9.
        Assert.Equal(8, Area("G1_8").AtLevel(["Visited-G1_7"]).Level);
        Assert.Equal(9, Area("G1_9").AtLevel(["Visited-G1_7", "Visited-G1_8"]).Level);
        Assert.Equal(9, Area("G1_8").AtLevel(["Visited-G1_8", "Visited-G1_9"]).Level);
        Assert.Same(Area("G1_7"), Area("G1_7").AtLevel(["Visited-G1_8", "Visited-G1_9"]));
        Assert.Equal(48, new Poe2Areas.Area("G4_1_1", 1, 46, [], LevelFlags: ["a", "b", "c"]).AtLevel(["c", "a", "x"]).Level);
        Assert.Equal(8, Area("G1_8").AtLevel(null).Level);
        // The client is told: the level byte after the three flag bytes of 0x1e.
        byte[] entry = AreaInstancePoe2.For(1, 0x918a, 7, Area("G1_8").AtLevel(["Visited-G1_9"])).Encode();
        Assert.Equal("000080" + "09" + "00" + "3C", Convert.ToHexString(entry, 19, 6));
    }

    [Fact]
    public void Captured_objects_load_from_the_area_and_seed_file()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "G1_2_seed1.objects.json"),
                """[{"type": "Metadata/MiscellaneousObjects/Waypoint", "model": "w.ao", "room": "r.arm", "x": 585, "y": 1344, "rotation": 1.5}]""");

            var objects = Poe2Areas.LoadObjects("G1_2", 1, folder);

            Assert.Equal(new Placed("Metadata/MiscellaneousObjects/Waypoint", "w.ao", "r.arm", 585, 1344, 1.5f), Assert.Single(objects!));
            Assert.Null(Poe2Areas.LoadObjects("G1_2", 2, folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Act_one_areas_are_known_by_hash_and_id()
    {
        Assert.Equal("G1_2", Poe2Areas.ByHash(0x9875)?.Id);
        Assert.True(Area("G1_town").Town);
        Assert.False(Area("G1_2").Town);
        Assert.All(Poe2Areas.Act1, a => Assert.Equal(a, Poe2Areas.ByHash(a.Hash)));
    }

    [Fact]
    public void An_exit_leads_where_its_own_line_says_and_a_closed_arena_door_nowhere()
    {
        // The Cemetery's arena.arm: transition="entrance3" is the way to the Hunting Grounds. The Mausoleum's boss.arm
        // has the arena door ("teleport3disabled-Arena") in a room whose node also names entrance2 (back to the Cemetery).
        const string Arena = "1_7/arena.arm", Boss = "1_8/boss.arm";
        var notes = new List<string>();
        var cemetery = Poe2Areas.Exits(Area("G1_7"),
            [new(Animate, Cylinder, Arena, 940, 654, 0, Way: "entrance3"), new(Animate, Cylinder, Arena, 931, 1017, 0, Way: "teleport1disabled-Arena")], notes);
        var exit = Assert.Single(cemetery);
        Assert.Equal((940, 654, "G1_11"), (exit.GridX, exit.GridY, Poe2Areas.ByHash(exit.DestinationHash16)!.Id));
        Assert.Contains("closed", Assert.Single(notes));

        Assert.Empty(Poe2Areas.Exits(Area("G1_8"), [new(Animate, Cylinder, Boss, 150, 76, 0, Way: "teleport3disabled-Arena")], [],
            new Dictionary<string, int> { [Boss] = 2 }));
    }

    [Fact]
    public void An_open_teleport_leads_to_its_telepad_the_boss_elevator_too()
    {
        const string Down = "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionDown";
        Placed[] manor =
        [
            new(Down, Cylinder, "boss_entry.arm", 2026, 1502, 0, Way: "teleport5-Arena", Target: (2568, 246)),
            new(Down + "End", null, "boss.arm", 2568, 246, 0),
            new(Animate, Cylinder, "stairs_down_1.arm", 551, 2553, 0, Way: "teleport1", Target: (392, 1328)),
            new(Animate, Cylinder, "stairs_up_1.arm", 390, 1305, 0, Way: "teleport9"),
        ];
        var notes = new List<string>();
        var ways = Poe2Areas.Exits(Area("G1_15"), manor, notes, roomTags: new Dictionary<string, string>());
        Assert.Equal([(2026, 1502, (2568, 246)), (551, 2553, (392, 1328))], ways.Select(e => (e.GridX, e.GridY, e.InAreaTarget!.Value)));
        Assert.Contains("no telepad", Assert.Single(notes));
    }

    [Fact]
    public void A_capture_takes_the_ways_of_its_generation()
    {
        Placed[] captured = [new(Animate, Cylinder, "a.arm", 1, 2, 0), new(Animate, Cylinder, "a.arm", 3, 4, 0)];
        var with = Poe2Areas.WithWays(captured, [captured[0] with { Way = "teleport1", Target = (7, 8) }, captured[1] with { X = 5, Way = "entrance1" }]);
        Assert.Equal([("teleport1", (7, 8)), (null, null)], with.Select(o => (o.Way, o.Target)));
    }

    [Fact]
    public void An_exit_deep_in_a_wall_is_arrived_at_by_the_ground_it_is_taken_from()
    {
        // The camp's way to the Riverbank: 24 cells from the nearest walkable one.
        AreaTransitionObjectPoe2[] exits = [new(115, 376, Area("G1_1").Hash)];
        var at = Poe2Areas.Arrival(Area("G1_1").Hash, exits, [], (x, _) => x >= 139)!.Value;
        Assert.True(at.X >= 139 && Math.Max(Math.Abs(at.X - 139), Math.Abs(at.Y - 376)) is >= 8 and <= 20, $"{at}");
    }

    [Fact]
    public void A_way_of_any_transition_type_is_served_unless_a_script_opens_it()
    {
        // KethSanctum's boss door, twice at one cell for its two names; the Act 5 town's ladder; a seal's portal; a closed way.
        const string Door = "Metadata/Terrain/Gallows/Act2/2_4_2/Objects/BossTransition_";
        var notes = new List<string>();
        var exits = Poe2Areas.Exits(Area("G1_15"),
        [
            new(Door + "Default", Cylinder, "bossentrance_01.arm", 1414, 1437, 0, Way: "teleport1-KethSanctumArenaEntrance", Target: (678, 2092)),
            new(Door + "Alternate", Cylinder, "bossentrance_01.arm", 1414, 1437, 0, Way: "teleport3-KethSanctumArenaAlternateName", Target: (678, 2092)),
            new("Metadata/Portal", Cylinder, "exit.arm", 5, 5, 0, Way: "teleport2-LeaveDream", Target: (9, 9), Scripted: true),
            new("Metadata/MiscellaneousObjects/PortalTransition", Cylinder, "start.arm", 531, 697, 0, Way: "entrance1disabled"),
            new("Metadata/Ladder", Cylinder, "Town_Lower_01.arm", 1323, 450, 0, Way: "entrance1", OpenFlag: "Opened"),
        ], notes, roomTags: new Dictionary<string, string>());
        Assert.Equal([(1323, 450, "Opened", null), (1414, 1437, null, (678, 2092))],
            exits.Select(e => (e.GridX, e.GridY, e.OpenFlag, e.InAreaTarget)));
        Assert.Contains(notes, n => n.Contains("LeaveDream") && n.Contains("script"));
        Assert.Contains(notes, n => n.Contains("closed"));
    }

    [Fact]
    public void A_towns_ways_carry_the_index_the_client_reads()
    {
        var town = Area("G1_town");
        var exits = Poe2Areas.Exits(town,
        [
            new("Metadata/Ladder", Cylinder, "upper.arm", 1, 1, 0, Way: "teleport1", Target: (9, 9)),
            new("Metadata/Door", Cylinder, "lower.arm", 5, 5, 0, Way: "entrance3"),
        ], [], roomTags: new Dictionary<string, string>());
        Assert.Equal([(5, (int?)2), (1, 0)], exits.Select(e => (e.GridX, e.Index)));
    }

    [Fact]
    public void Of_several_ways_back_the_player_arrives_by_the_open_entrance()
    {
        // G3_12: three unnamed doors in the boss's room come before entrance1.
        ushort from = Area("G1_7").Hash;
        AreaTransitionObjectPoe2[] exits = [new(500, 500, from), new(900, 900, from, Way: "entrance2disabled"), new(100, 100, from, Way: "entrance1")];
        var at = Poe2Areas.Arrival(from, exits, [], (_, _) => true)!.Value;
        Assert.InRange(Math.Max(Math.Abs(at.X - 100), Math.Abs(at.Y - 100)), InstanceSessionPoe2.ExitReach + 1, 20);
        // One no ground is near to is not arrived at.
        Assert.Null(Poe2Areas.Arrival(from, [new(1414, 716, from)], [], (x, _) => x < 1300));
    }
}
