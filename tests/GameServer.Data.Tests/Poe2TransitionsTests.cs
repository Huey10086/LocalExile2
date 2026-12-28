using GameServer.Data.Terrain.Generation;
using NamedPoint = GameServer.Data.Terrain.NamedPoint;

namespace GameServer.Data.Tests;

/// <summary>Which graph description a room's transition line serves (<see cref="Poe2Transitions"/>), on the descriptions
/// of Act 1's rooms.</summary>
public class Poe2TransitionsTests
{
    [Fact]
    public void Lines_without_an_option_take_the_rooms_ways_in_order()
    {
        // The Mausoleum's boss.arm: the exit portal, then the arena door.
        Assert.Equal(new string?[] { "entrance2", "teleport3disabled-Arena" },
            Poe2Transitions.Ways([null, null], ["entrance2", "unique2", "teleport3disabled-Arena", "telepad3"]));
        // The Hunting Grounds' way to Ogham Village: the exit first, the arena door second.
        Assert.Equal(new string?[] { "entrance2disabled", "teleport1disabled-Arena" },
            Poe2Transitions.Ways([null, null], ["entrance2disabled", "telepad1", "teleport1disabled-Arena"]));
    }

    [Fact]
    public void A_lines_own_option_wins_and_takes_its_way_from_the_others()
    {
        Assert.Equal(new string?[] { "entrance3", "teleport1" }, Poe2Transitions.Ways(["entrance3", null], ["teleport1", "entrance3"]));
        Assert.Equal(new string?[] { "entrance3", "teleport1disabled-Arena" }, Poe2Transitions.Ways(["entrance3", "teleport1disabled-Arena"], []));
    }

    [Fact]
    public void Jamanras_arena_names_its_ways_against_the_order_of_its_lines()
    {
        string[] graph = ["teleport3disabled-Arena", "telepad3", "teleport1disabled", "telepad2"];
        const string Arena = "Metadata/Terrain/Gallows/Act2/2_3/Rooms/Unique/boss_endcap.arm";
        // The first line is the inner door, to the canyon, the second the outer one; the points stand by them in the same order.
        Assert.Equal(new string?[] { "teleport1disabled", "teleport3disabled-Arena" }, Poe2Transitions.Ways([null, null], Poe2Transitions.InLineOrder(Arena, graph)));
        Assert.Equal(["telepad2", "telepad3"], Poe2Transitions.InLineOrder(Arena, graph).Where(d => d.StartsWith("telepad", StringComparison.Ordinal)));
        Assert.Same(graph, Poe2Transitions.InLineOrder("Metadata/Terrain/Gallows/Act2/2_3a/Rooms/Unique/boss_endcap_2.arm", graph));
    }

    [Fact]
    public void Other_counts_tell_nothing()
    {
        // The camp: four transitions, five entrances. A crypt door: one transition, two entrances.
        Assert.All(Poe2Transitions.Ways([null, null, null, null], ["entrance1", "entrance2", "entrance3", "entrance4", "entrance5"]), Assert.Null);
        Assert.All(Poe2Transitions.Ways([null], ["unique1", "entrance5", "entrance6"]), Assert.Null);
    }

    [Fact]
    public void Only_an_open_teleport_has_a_target()
    {
        var pads = new Dictionary<int, (int X, int Y)> { [1] = (5, 6), [12] = (7, 8) };
        Assert.Equal((5, 6), Poe2Transitions.Target("teleport1", pads));
        Assert.Equal((7, 8), Poe2Transitions.Target("teleport12-Arena", pads));
        Assert.Null(Poe2Transitions.Target("teleport1disabled-Arena", pads));
        Assert.Null(Poe2Transitions.Target("teleport12disabled", pads));
        Assert.Null(Poe2Transitions.Target("teleport3", pads));
        Assert.Null(Poe2Transitions.Target("entrance1", pads));
        Assert.Null(Poe2Transitions.Target(null, pads));
    }

    [Fact]
    public void A_type_is_a_transition_by_what_it_extends()
    {
        var files = new Dictionary<string, string>
        {
            ["Metadata/A/ElevatorDown.ot"] = "version 3\nextends \"Metadata/A/Elevator\"\n",
            ["Metadata/A/Elevator.ot"] = "version 3\nextends \"Metadata/MiscellaneousObjects/AreaTransition_Animate\"\n",
            ["Metadata/MiscellaneousObjects/AreaTransition_Animate.ot"] = "version 3\nextends \"Metadata/MiscellaneousObjects/AreaTransition\"\n",
            ["Metadata/MiscellaneousObjects/AreaTransition_Auto.ot"] = "version 3\nextends \"nothing\"\n",
        };
        Assert.True(Poe2Transitions.IsTransition(files.GetValueOrDefault, "Metadata/A/ElevatorDown"));
        Assert.False(Poe2Transitions.IsTransition(files.GetValueOrDefault, "Metadata/MiscellaneousObjects/AreaTransition_Auto"));
        Assert.False(Poe2Transitions.IsTransition(files.GetValueOrDefault, "Metadata/A/Unknown"));
    }

    [Fact]
    public void A_single_entrance_is_the_line_nearest_to_the_entrance_point()
    {
        // The Cradle's arena: AreaTransition_ArenaExit stands by telepad1, the plain exit 24 cells from entrance2.
        Assert.Equal(new string?[] { "teleport2-%areaname%", "entrance2" },
            Poe2Transitions.Ways([null, null], ["entrance2", "teleport2-%areaname%", "telepad1"], [374, 24]));
        // G4_8b's Exit_Gate_01.arm: the entrance named last is the first line; the others keep their order.
        Assert.Equal(new string?[] { "entrance2", "teleport2disabled-Arena", "teleport3disabled-Arena" },
            Poe2Transitions.Ways([null, null, null], ["teleport2disabled-Arena", "teleport3disabled-Arena", "entrance2", "telepad2"], [33, 337, 143]));
    }

    [Theory]
    [InlineData("Plain", null, false)]
    [InlineData("LowerDoor", "ZigguratEntranceUnlocked", false)]   // the flag shows it, its Transitionable moves nothing
    [InlineData("Waterways", "G3_2_2EntranceOpened", false)]
    [InlineData("TimePortalQuick", "TimePortalQuickMode", true)]   // sent with a flag, but opened by its transition
    [InlineData("Toggleable", null, true)]
    [InlineData("Seal", null, true)]
    [InlineData("A/BossExitTeleport", null, true)]
    public void A_transition_opens_by_its_type(string type, string? flag, bool scripted)
    {
        const string Base = "version 3\nextends \"Metadata/Plain\"\n";
        var files = new Dictionary<string, string>
        {
            ["Metadata/Plain.ot"] = "version 3\nextends \"nothing\"\nAreaTransition {}\nclient\n{\n\tTransitionable {}\n}\n",
            ["Metadata/LowerDoor.ot"] = Base + "Transitionable {}\nStateMachine\n{\n\tper_player_quest_flag_state_targetable_1 = \"ZigguratEntranceUnlocked\"\n}\n",
            ["Metadata/Waterways.ot"] = Base + "BaseEvents\n{\n\tserialisation_start_flag = \"G3_2_2EntranceOpened\"\n}\n",
            ["Metadata/TimePortalQuick.ot"] = Base + "BaseEvents\n{\n\tserialisation_start_flag = \"TimePortalQuickMode\"\n}\nTransitionable {}\n",
            ["Metadata/Toggleable.ot"] = Base + "StateMachine\n{\n\tdefine_shared_state = \"unlocked\"\n}\n",
            ["Metadata/Seal.ot"] = Base + "AreaTransition\n{\n\tdisable_auto = true\n}\n",
            ["Metadata/A/BossExitTeleport.ot"] = Base,
        };
        Assert.Equal(new Poe2Transitions.Opening(flag, scripted), Poe2Transitions.OpeningOf(files.GetValueOrDefault, "Metadata/" + type));
    }

    [Theory]
    [InlineData("AreaTransition", true)]
    [InlineData("Child", true)]
    [InlineData("QuarryCrane_ExitPortal", true)]   // extends "nothing", with the components of its own
    [InlineData("AreaTransitionDelete", false)]    // no one takes it
    [InlineData("QuarryCrane_Entrance", false)]    // the arrival's animation: an InteractionAction alone
    [InlineData("OnlyOnTheClient", false)]
    public void A_transition_extends_one_or_has_its_components(string type, bool expected)
    {
        const string Nothing = "version 3\nextends \"nothing\"\n";
        var files = new Dictionary<string, string>
        {
            ["Metadata/MiscellaneousObjects/Child.ot"] = "version 3\nextends \"Metadata/MiscellaneousObjects/AreaTransition\"\n",
            ["Metadata/MiscellaneousObjects/QuarryCrane_ExitPortal.ot"] = Nothing + "AreaTransition\n{\n\tteleport_delay = 1.5\n}\nInteractionAction\n{\n}\n",
            ["Metadata/MiscellaneousObjects/AreaTransitionDelete.ot"] = Nothing + "AreaTransition\n{\n}\n",
            ["Metadata/MiscellaneousObjects/QuarryCrane_Entrance.ot"] = Nothing + "InteractionAction\n{\n}\n",
            ["Metadata/MiscellaneousObjects/OnlyOnTheClient.ot"] = Nothing + "client\n{\n}\nAreaTransition {}\nInteractionAction {}\n",
        };
        Assert.Equal(expected, Poe2Transitions.IsTransition(files.GetValueOrDefault, "Metadata/MiscellaneousObjects/" + type));
    }

    static PlacedRoom LinkRoom(string path, int x, int y, NamedPoint[] points, params string[] descriptions) =>
        new(new RoomDef(path, "", new TileKey { Width = 2, Height = 2 }, new RoomSlot[2, 2])
        {
            Points = points,
            Doodads = [new(30, 20, "a.ao", "Metadata/MiscellaneousObjects/AreaTransition_Animate"), new(5, 5, "b.ao", "Metadata/MiscellaneousObjects/AreaTransitionDelete")],
        }, x, y, 2, 2, descriptions);

    static GenerationResult Level(params PlacedRoom[] rooms) => new(null!, null!, null!, [], [new DoodadRecord(0, 0, 10, 10, [], "", rooms)]);

    [Fact]
    public void A_link_joins_a_level_and_its_sub_area()
    {
        // Plunder's Point: the watchtower's room has two telepads, one of them by the opening, and "teleport1" is the way back to
        // the ship; the Deserted Post's entrance has only its default point.
        static bool Transition(string t) => t.EndsWith("_Animate", StringComparison.Ordinal);
        var tower = LinkRoom("tower.arm", 0, 0, [new(2, 2, 0, "telepad"), new(28, 24, 0, "telepad")], "teleport1", "telepad2", "link", "subarea=Post");
        var post = LinkRoom("post.arm", 10, 4, [new(30, 32, 0, "default")], "link", "default");

        Assert.Equal("link", Assert.Single(Poe2Transitions.OfRoom(tower, Transition)).Value);
        var links = Poe2Transitions.Links(Level(tower, post), Transition);
        Assert.Equal((10 * 23 + 30, 4 * 23 + 32), Poe2Transitions.OtherEnd(links, "tower.arm", 30, 20));
        Assert.Equal((28, 24), Poe2Transitions.OtherEnd(links, "post.arm", 10 * 23 + 30, 4 * 23 + 20));
        // The sub-area generated as an area of its own has one end, which leads nowhere.
        Assert.Null(Poe2Transitions.OtherEnd(Poe2Transitions.Links(Level(post), Transition), "post.arm", 10 * 23 + 30, 4 * 23 + 20));
    }
}
