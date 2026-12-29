using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The ways of Act 6 a script of the real server opens (Poe2ScriptedWays).</summary>
public class ScriptedWaysPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Misc = "Metadata/MiscellaneousObjects/", Dream = "Metadata/Terrain/Gallows/Act6/6_5/Objects/BossRoomTeleport";

    static AreaTransitionObjectPoe2? Exit(string area, string type, string way, (int X, int Y)? target, List<string>? notes = null) =>
        Poe2Areas.Exits(Poe2Areas.ById(area) ?? new(area, 1, 63, ["G1_1", "G1_town"]),
            [new(type, null, "Rooms/a.arm", 210, 200, 0, Way: way, Target: target, Scripted: true)], notes ?? [], roomTags: new Dictionary<string, string>())
            .SingleOrDefault();

    static InstanceSessionPoe2 Session(AreaTransitionObjectPoe2 exit, params ServerObjectPoe2[] objects)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 212, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10,
            exits: [exit], serverObjects: objects);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        return s;
    }

    static bool Creates(IEnumerable<byte[]> sent, uint id) =>
        sent.Any(m => m.AsSpan().IndexOf(InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(AreaTransitionObjectPoe2.MetadataPath), []).AsSpan(0, 10)) == 0);

    [Fact]
    public void Orianas_arena_opens_once_the_child_is_dissolved()
    {
        var exit = Exit("G6_5", Dream, "teleport1-Arena", (3414, 2173))!;

        Assert.Equal((3414, 2173), exit.InAreaTarget);
        Assert.False(exit.Open(new HashSet<string>()));
        Assert.True(exit.Open(new HashSet<string> { "A6LumeriusChildDissolved" }));
    }

    [Fact]
    public void The_nexus_opens_once_its_entrance_is_seen()
    {
        var exit = Exit("G6_6_1", Misc + "AreaTransition_Animate_Toggleable", "entrance2", null)!;

        Assert.False(exit.Open(new HashSet<string>()));
        Assert.True(exit.Open(new HashSet<string> { "NexusOfNightmareEntranceSeen" }));
    }

    [Fact]
    public void The_Deserted_Post_opens_with_the_detonation_and_always_lets_out()
    {
        const string Tower = "Metadata/Terrain/Gallows/Act4/4_13/Rooms/entrance_01_league.arm",
            Post = "Metadata/Terrain/Gallows/Leagues/Expedition/SubArea_Kalguur/Rooms/Unique/entrance_act4.arm";
        var exits = Poe2Areas.Exits(new("G4_13", 7171, 53, ["G4_town"], Act: 4),
            [new(Misc + "AreaTransition_Animate", null, Tower, 1337, 1184, 0, Way: "link", Target: (3760, 673)),
             new(Misc + "AreaTransition_Animate", null, Post, 3760, 661, 0, Way: "link", Target: (1358, 1184))], [], roomTags: new Dictionary<string, string>());

        var down = exits.Single(e => e.GridX == 1337);
        Assert.Equal((3760, 673), down.InAreaTarget);
        Assert.False(down.Open(new HashSet<string> { "Act4TreasureMapsTurnedIn4", "Visited-G4_13" }));
        Assert.True(down.Open(new HashSet<string> { "Act4TreasureDestinationExpeditionEncounterDetonated" }));
        var up = exits.Single(e => e.GridX == 3760);
        Assert.Equal((1358, 1184), up.InAreaTarget);
        Assert.True(up.Open(new HashSet<string>()));
    }

    [Fact]
    public void The_Verisium_goes_with_its_flag_and_leaves_its_well_full()
    {
        Assert.Equal(["Act4ExpeditionDungeonVerisiumComplete"], Poe2QuestObjects.GoneFlags[Poe2DesertedPost.Verisium]);
        Assert.Equal([("activated", 1, "Act4ExpeditionDungeonVerisiumComplete")], Poe2QuestObjects.ServerRules[Poe2DesertedPost.Well]);
        Poe2ServerObjects.ObjectType Type(string id) => new(id, ["Positioned"]);
        var none = new Dictionary<string, Poe2ServerObjects.ObjectType>();
        var quest = new Dictionary<string, Poe2ServerObjects.ObjectType> { [Poe2DesertedPost.Well] = Type(Poe2DesertedPost.Well), ["a"] = Type("a") };
        Assert.Equal(["a"], Poe2QuestObjects.Merge(none, quest, desertedPost: false).Keys);
        Assert.Equal(2, Poe2QuestObjects.Merge(none, quest, desertedPost: true).Count);
    }

    [Fact]
    public void A_way_whose_opening_no_file_tells_stays_closed()
    {
        var notes = new List<string>();
        Assert.Null(Exit("G6_5", Misc + "PortalToggleable", "teleport2", (2241, 2819), notes));
        Assert.Contains("opened by a script", Assert.Single(notes));
        Assert.Null(Exit("G2_3", Misc + "PortalToggleableNew", "teleport9", (1, 1)));
    }

    [Fact]
    public void The_way_from_the_Beasts_first_arena_waits_for_its_first_phase()
    {
        var exit = Exit("G6_6_2", Misc + "PortalToggleableNew", "teleport9-Arena", (9288, 1195))!;

        Assert.False(exit.Open(new HashSet<string>(), new HashSet<string>()));
        Assert.True(exit.Open(new HashSet<string>(), new HashSet<string> { "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1" }));
    }

    // The boss of an earlier visit is not placed again, so its way is open from the start: by the name FightWon gives it.
    [Theory]
    [InlineData("G6_6_2", Misc + "PortalToggleableNew", "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1")]
    [InlineData("G6_2", "Metadata/Terrain/Gallows/Act6/6_2/Objects/BossExitTeleport", "Metadata/Monsters/Asala/AsalaDreamBoss")]
    [InlineData("G6_3", "Metadata/Terrain/Gallows/Act6/6_3/Objects/BossExitTeleport", "Metadata/Monsters/Doryani/DoryaniDreamVersion/DreamDoryani")]
    [InlineData("G6_4", "Metadata/Terrain/Gallows/Act6/6_4/Objects/BossExitTeleport", "Metadata/Monsters/KaruiJadePalaceBoss/TavakaiDreamBoss")]
    public void A_way_a_boss_opened_is_open_when_the_instance_is_entered_again(string area, string type, string boss)
    {
        var exit = Exit(area, type, "teleport9", (300, 300))!;
        (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Sent) Enter(params string[] killed)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 212, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10, exits: [exit]) { KilledBefore = killed };
            return (s, s.Handle(AreaGenerated, 0));
        }
        Assert.False(Creates(Enter().Sent, 0x1001));
        Assert.False(Creates(Enter("Metadata/Monsters/Other/Other#1").Sent, 0x1001));
        Assert.True(Creates(Enter(boss).Sent, 0x1001));

        var (again, sent) = Enter(boss + "#1");
        Assert.True(Creates(sent, again.ExitId(0)));
        byte[] click = Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + again.ExitId(0).ToString("X8") + "000000D2" + "000000C8");
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(click, InstanceSkillsPoe2.UseSkillId);
        again.Handle(click, 1);
        again.Handle(InstanceCombatPoe2Tests.Release, 1);
        for (double t = 1; t < 3; t += 0.05) again.Tick(t);
        Assert.Equal((300, 300), Assert.Single(again.InAreaTaken).To);
    }

    static readonly Poe2Areas.PlacedObject LiftDown = new("Metadata/Terrain/Gallows/Act3/3_9/Objects/BossLiftTransitionDown", null, "Rooms/a.arm", 210, 200, 0,
        Way: "teleport2disabled-Arena"), LiftEnd = new("Metadata/Terrain/Gallows/Act3/3_9/Objects/BossLiftTransitionDown_End", null, "Rooms/a.arm", 300, 300, 0);

    [Fact]
    public void Mektuls_lift_ends_at_its_own_marker_and_waits_for_the_lever()
    {
        var area = new Poe2Areas.Area("G3_9", 9, 41, ["G3_8"]);
        var exit = Assert.Single(Poe2Areas.Exits(area, [LiftDown, LiftEnd], [], roomTags: new Dictionary<string, string>()));
        Assert.Equal((300, 300), exit.InAreaTarget);
        Assert.False(exit.Open(new HashSet<string>(), new HashSet<string>()));
        Assert.True(exit.Open(new HashSet<string>(), new HashSet<string> { Poe2ScriptedWays.SluiceLever }));
        // Without the marker nobody knows where it ends; the other closed ways stay so.
        Assert.Empty(Poe2Areas.Exits(area, [LiftDown], [], roomTags: new Dictionary<string, string>()));
        Assert.Empty(Poe2Areas.Exits(new Poe2Areas.Area("G3_8", 8, 41, ["G3_9"]), [LiftDown, LiftEnd], [], roomTags: new Dictionary<string, string>()));
    }

    [Fact]
    public void The_Ziggurats_door_opens_with_Doryanis_talk_and_ends_in_the_town()
    {
        var area = new Poe2Areas.Area("G_Endgame_Town", 9, 65, [], Town: true);
        Poe2Areas.PlacedObject door = new("Metadata/Terrain/Hideouts/Ziggurat_present/ZigguratEntrance/Objects/AreaTransitionZigguratEntrance",
            null, "Rooms/ziggurat_entrance_01.arm", 1828, 687, 0, Way: "entrance1", OpenFlag: "A6DoryaniEnterEndgameTownSeen");
        var telepads = new Dictionary<int, (int X, int Y)> { [1] = (638, 352), [2] = (1934, 594) };
        var exit = Assert.Single(Poe2Areas.Exits(area, [door], [], roomTags: new Dictionary<string, string>(), telepads: telepads));
        Assert.Equal((638, 352), exit.InAreaTarget);
        Assert.False(exit.Open(new HashSet<string>()));
        Assert.True(exit.Open(new HashSet<string> { "A6DoryaniEnterEndgameTownSeen" }));
        Assert.Equal(["EnteredZigguratEntrance"], Poe2ScriptedWays.Of(area.Id, exit)!.Sets!);
    }

    [Theory]
    [InlineData("G_Endgame_Town", true, "A6BeastDoryaniSpokenTo")]
    [InlineData("G_Endgame_Town", false)]                                    // an endgame character of before
    [InlineData("G_Endgame_Town", false, "A6BeastDoryaniSpokenTo", "EnteredZigguratEntrance")]
    [InlineData("G6_town", false, "A6BeastDoryaniSpokenTo")]
    public void Who_comes_from_the_beach_arrives_before_the_Ziggurats_door(string area, bool before, params string[] flags) =>
        Assert.Equal(before, Poe2ScriptedWays.ComesBeforeTheZiggurat(area, flags.ToHashSet()));

    [Fact]
    public void The_way_behind_the_Sea_Gate_waits_for_its_lever()
    {
        Poe2Areas.PlacedObject Way(string way, int x) => new(Misc + "AreaTransition_Animate", null, $"Rooms/{way}.arm", x, 200, 0, Way: way);
        Assert.Null(Poe2ScriptedWays.Opened("G5_15", Way("entrance1", 100)).OpenFlag);
        Assert.Null(Poe2ScriptedWays.Opened("G5_14", Way("entrance2disabled", 200)).OpenFlag);
        Assert.Equal("Act5SeaGateOpened", Poe2ScriptedWays.Opened("G5_15", Way("entrance2disabled", 200)).OpenFlag);
    }

    [Fact]
    public void The_way_behind_the_Executioner_waits_for_his_captive()
    {
        var village = Poe2Areas.ById("G1_13_2")!;
        Poe2Areas.PlacedObject Way(string way, int x) => new(Misc + "AreaTransition_Animate", null, $"Rooms/{way}.arm", x, 200, 0, Way: way);
        var exits = Poe2Areas.Exits(village, [Way("entrance1", 100), Way("entrance2disabled", 200)], []);
        var on = Assert.Single(exits, e => e.DestinationHash16 == Poe2Areas.ById("G1_14")!.Hash);
        Assert.False(on.Open(new HashSet<string> { "ExecutionerSlain" }));
        Assert.True(on.Open(new HashSet<string> { "ExecutionerSlain", "ExecutionerFemaleNPCFreed" }));
        Assert.NotNull(Poe2ScriptedWays.Of("G1_13_2", on));
        Assert.True(Assert.Single(exits, e => e.DestinationHash16 == Poe2Areas.ById("G1_13_1")!.Hash).Open(new HashSet<string>()));
    }

    [Fact]
    public void The_canyon_behind_Jamanras_arena_opens_with_his_death_and_stays_open()
    {
        const string Arena = "2_3/Rooms/Unique/boss_endcap.arm", Killed = "OpenTheDesertGatesKilledBoss";
        var gates = new Poe2Areas.Area("G2_3", 0xfaaf, 20, ["G2_2", "G2_town"]);
        Poe2Areas.PlacedObject Way(string way, int x, int y, string room, (int X, int Y)? target = null) =>
            new(Misc + "AreaTransition_Animate", null, room, x, y, 0, Way: way, Target: target);
        Poe2Areas.PlacedObject[] placed = [Way("entrance1", 863, 3917, "2_3/Rooms/Unique/wall_cliff_entrance1.arm"), Way("teleport1disabled", 495, 2127, Arena),
            Way("teleport3disabled-Arena", 449, 2342, Arena), Way("teleport2", 381, 1019, "2_3/SubCanyon/Rooms/Unique/start.arm", (481, 2143))];
        var telepads = new Dictionary<int, (int X, int Y)> { [1] = (405, 1018), [2] = (481, 2143), [3] = (447, 2205) };
        IReadOnlyList<AreaTransitionObjectPoe2> Exits(Dictionary<int, (int X, int Y)>? pads) =>
            Poe2Areas.Exits(gates, placed, [], roomTags: new Dictionary<string, string>(), telepads: pads);

        var exits = Exits(telepads);
        var canyon = Assert.Single(exits, e => e.InAreaTarget == (405, 1018));
        Assert.Equal((495, 2127), (canyon.GridX, canyon.GridY));
        Assert.False(canyon.Open(new HashSet<string>()));
        Assert.True(canyon.Open(new HashSet<string> { Killed }));
        Assert.NotNull(Poe2ScriptedWays.Of("G2_3", canyon));
        // The arena's own door stays closed, and the way back is open as before.
        Assert.DoesNotContain(exits, e => e.GridY == 2342);
        Assert.True(Assert.Single(exits, e => e.InAreaTarget == (481, 2143)).Open(new HashSet<string>()));
        Assert.DoesNotContain(Exits(null), e => e.GridY == 2127);
        Assert.Null(Poe2ScriptedWays.Opened("G2_4_1", Way("teleport1disabled", 1, 1, Arena), telepads: telepads).OpenFlag);

        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 470, GridY: 2127, Life: 100, Mana: 30), walkSpeed: 10, exits: [canyon], questFlags: [Killed]);
        Assert.True(Creates(session.Handle(AreaGenerated, 0), session.ExitId(0)));
        session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 470, GridY: 2127, Life: 100, Mana: 30), walkSpeed: 10, exits: [canyon]);
        Assert.False(Creates(session.Handle(AreaGenerated, 0), session.ExitId(0)));
    }

    [Theory]
    [InlineData("G6_6_2", Poe2ScriptedWays.BeastArenaDoor, "open")]
    [InlineData("G3_9", Poe2ScriptedWays.SluiceLever, "lever_pulled")]
    public void Clicking_what_opens_a_way_opens_it_but_takes_nobody_through(string area, string opener, string state)
    {
        var way = area == "G3_9" ? Assert.Single(Poe2Areas.Exits(new Poe2Areas.Area("G3_9", 9, 41, ["G3_8"]), [LiftDown, LiftEnd], [], roomTags: new Dictionary<string, string>()))
            : Exit(area, Misc + "AreaTransition_Animate_Toggleable", "teleport7-TitleCardBeastNexusArena", (300, 300))!;
        var door = Poe2ServerObjects.Of(new(opener,
            ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine", "TriggerableBlockage"],
            SharedStates: [[JsonSerializer.SerializeToElement(state), JsonSerializer.SerializeToElement(0)]]), 210, 200);
        var s = Session(way, door);
        uint doorId = s.ServerObjectId(0);
        Assert.False(Creates(s.Tick(0.1), 0x1001));

        List<byte[]> sent = [];
        byte[] click = Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + doorId.ToString("X8") + "000000D2" + "000000C8");
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(click, InstanceSkillsPoe2.UseSkillId);
        s.Handle(click, 0.2);
        s.Handle(InstanceCombatPoe2Tests.Release, 0.2);
        for (double t = 0.2; t < 3; t += 0.05) sent.AddRange(s.Tick(t));

        Assert.Equal(1, s.ServerObjects[0].State(state));
        Assert.True(Creates(sent, 0x1001));
        Assert.NotEqual((300, 300), s.Walk.Cell(3));
    }
}
