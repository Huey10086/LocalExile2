using System.Text;
using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 server objects other than exits and monsters: NPCs, the waypoint and their quest-flag states
/// (PORTING-POE2.md, wave 27).</summary>
public class ServerObjectPoe2Tests
{
    static readonly string[] NpcComponents =
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    [Fact]
    public void Npc_blob_is_positioned_model_interaction_npc_icon_transition_states_and_tasks()
    {
        const string model = "Metadata/NPC/Una.ao";
        byte[] b = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Una", 282, 252, NpcComponents, Model: model, SharedStates: [1, 0]).Blob();

        string hex = Convert.ToHexString(b);
        // Object flags 0x02 (wake zone), no base data; Positioned: i32 x, i32 y, f32 rotation, u16, three u8.
        Assert.StartsWith("0200" + "1A010000" + "FC000000" + "00000000" + "0000" + "000000", hex);
        // Animated: 1, u32 unit count, UTF-16.
        int at = 2 + 17;
        Assert.Equal(1, b[at]);
        Assert.Equal((uint)model.Length, BitConverter.ToUInt32(b, at + 1));
        Assert.Equal(Encoding.Unicode.GetBytes(model), b[(at + 5)..(at + 5 + 2 * model.Length)]);
        at += 5 + 2 * model.Length;
        // BaseEvents nothing; InteractionAction flag; NPC 01 FF; MinimapIcon 02; Transitionable 1; StateMachine: 2 states, 0
        // timers, compact 1 + 02, compact 0 + 02; tasks 0.
        Assert.Equal((Poe2Build.Is101 ? "01" : "00") + "01FF" + "02" + "01" + "0200" + "0102" + "0002" + "00", Convert.ToHexString(b[at..]));
    }

    [Fact]
    public void Waypoint_blob_has_no_hideout_doodad_data_outside_a_hideout()
    {
        byte[] b = new ServerObjectPoe2("Metadata/MiscellaneousObjects/Waypoint", 10, 20,
            ["Positioned", "BaseEvents", "Animated", "HideoutDoodad", "MinimapIcon", "InteractionAction"], Model: "w.ao").Blob();

        // Positioned, Animated (1 + 4 + 2 × 4), MinimapIcon 02, InteractionAction flag, tasks 0.
        Assert.Equal(2 + 17 + 13 + 3, b.Length);
        Assert.Equal(Poe2Build.Is101 ? "020100" : "020000", Convert.ToHexString(b[^3..]));
    }

    // The interlude's DjinnOrder: Stats, Life and Actor without a Monster. At life 0 the client's Actor reader wants a
    // death's data, so the type is left out until the file gives its base_maximum_life.
    [Fact]
    public void An_npc_with_a_life_is_written_with_its_files_maximum_life()
    {
        Poe2ServerObjects.ObjectType type = new("Metadata/NPC/Four_Interlude/Part2/DjinnOrder",
            ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Stats", "Buffs", "Life", "Pathfinding", "Actor"]);
        Assert.Contains("Life", Poe2ServerObjects.LeftOut(type));

        type = type with { MaximumLife = 100 };
        Assert.Null(Poe2ServerObjects.LeftOut(type));
        byte[] b = Poe2ServerObjects.Of(type, 1, 2).Blob();
        // From the end: the tasks' byte, the Actor's 40 without skills, and the Life, whose first u32 is the current life.
        int life = b.Length - 1 - 40 - (107 + Poe2Build.LifeExtra);
        Assert.Equal(100u, BitConverter.ToUInt32(b, life));
    }

    [Fact]
    public void Types_with_a_component_the_server_cannot_write_are_not_serialized()
    {
        Assert.True(ServerObjectPoe2.CanSerialize(NpcComponents));
        Assert.False(ServerObjectPoe2.CanSerialize([.. NpcComponents, "Sector"]));
        Assert.False(ServerObjectPoe2.CanSerialize(["Animated", "Positioned"]));          // Positioned comes first
        Assert.False(ServerObjectPoe2.CanSerialize([]));
        Assert.Throws<ArgumentException>(() => new ServerObjectPoe2("x", 0, 0, ["Positioned", "Sector"]).Blob());
    }

    [Fact]
    public void States_follow_the_players_flags_and_a_later_rule_wins()
    {
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/UnaHoodedOneInjured", 0, 0, NpcComponents)
        {
            StateDefaults = [("visible", 0), ("hide", 0), ("convulse", 0)],
            StateRules = [("visible", 1, "TreeOfSoulsMentorReleased"), ("hide", 1, "UnaFindTheSeedSeen"), ("convulse", 1, "UnaRingAnimationPlayed"),
                          ("visible", 0, "UnaFindTheSeedSeen")],
        };

        Assert.Equal([0, 0, 0], una.ForFlags(new HashSet<string>()).SharedStates);
        Assert.Equal([1, 0, 0], una.ForFlags(new HashSet<string> { "TreeOfSoulsMentorReleased" }).SharedStates);
        Assert.Equal([0, 1, 1], una.ForFlags(new HashSet<string> { "TreeOfSoulsMentorReleased", "UnaFindTheSeedSeen", "UnaRingAnimationPlayed" }).SharedStates);
        Assert.True(una.IsNpc);
        Assert.False(una.IsWaypoint);
        Assert.True(new ServerObjectPoe2("Metadata/MiscellaneousObjects/Waypoint", 0, 0, ["Positioned"]).IsWaypoint);
    }

    [Fact]
    public void A_talk_option_is_offered_by_its_required_and_excluded_flags()
    {
        var count = new NpcTalk(3, "Gossip", Requires: ["IronCountQuestReceived"], Excludes: ["IronCountKilled"], Finish: "UnaCountGossipSeen");

        Assert.False(count.Available(new HashSet<string>()));
        Assert.True(count.Available(new HashSet<string> { "IronCountQuestReceived" }));
        Assert.False(count.Available(new HashSet<string> { "IronCountQuestReceived", "IronCountKilled" }));
        Assert.True(new NpcTalk(21, "BuyItems").Available(new HashSet<string>()));
    }

    [Fact]
    public void A_talk_options_script_sets_flags_and_may_end_the_chat()
    {
        var roots = new NpcTalk(0, "Quests", Start: ["UnaGrimTangleOpenRoots"], Script:
            "Delay( 2.0, {ForEachOfType( \"Metadata/QuestObjects/Four_Act1/GrimTangleRoots\", (){ DirtyStateMachine(); } );});\r\n" +
            "DirtyStateMachine();\r\ntriggerer.FinishNPCChat();\r\ntriggerer.Delay( 8.0, {SetQuestFlag(GrimTangleRootsUnblocked);});");

        // A flag inside a Delay is not set as the script runs (QuestWalkthroughPoe2TestsSong has when).
        Assert.Empty(roots.ScriptFlags);
        Assert.Equal(["UnaGrimTangleOpenRoots"], roots.StartFlags);
        Assert.Equal([("GrimTangleRootsUnblocked", 8.0)], roots.DelayedFlags);
        Assert.Equal(["A", "B"], new NpcTalk(2, "Quests", Script: "SetQuestFlag(A); Delay( 1, { SetQuestFlag(C); } ); triggerer.SetQuestFlag( B );").ScriptFlags);
        Assert.True(roots.FinishesChat);
        Assert.False(new NpcTalk(16, "Quests", Script: "DirtyTransition();").FinishesChat);
        Assert.Empty(new NpcTalk(1, "Gossip").ScriptFlags);
        Assert.Equal(["CanopyQuestReceived"], new NpcTalk(1, "Quests", Script: "triggerer.SetQuestFlag( CanopyQuestReceived );").ScriptFlags);
    }

    [Fact]
    public void A_talks_session_and_party_flags_are_set_too()
    {
        var talk = new NpcTalk(0, "", Script: "SetSessionQuestFlag( SeenNow ); triggerer.Delay( 44, { SetSessionQuestFlag( TransferencePartiallyComplete1 ); } ); SetPartyQuestFlag( Party ); SetQuestFlagForAll( All );");
        Assert.Equal(["SeenNow", "Party", "All"], talk.ScriptFlags);
        Assert.Equal([("TransferencePartiallyComplete1", 44.0)], talk.DelayedFlags);
    }

    [Theory]
    // NPCTalk 163 of 1.0, in ForEachPlayer and IfQuestFlagSet.
    [InlineData("ForEachPlayer( ( player ) { IfQuestFlagSet( player, M, (){ player.SetQuestFlag( A ); } ); } ); Delay( 2.0, {ForEachOfType( \"R\", (){ DirtyStateMachine(); } );}); Delay( 8.0, { ForEachPlayer( ( player ) { IfQuestFlagSet( player, M, (){ player.SetQuestFlag( B ); } ); } ); } );", "A", "B=8")]
    [InlineData("triggerer.FinishNPCChat();  SetStateTo(depart, 1); Delay( 3.4, { triggerer.SetQuestFlag( AoifeHide ); } );", "", "AoifeHide=3.4")]
    [InlineData("Delay( 4, { SetQuestFlag( A ); Delay(5, { SetQuestFlag( B ); } ); } ); SetQuestFlag( C );", "C", "A=4,B=9")]
    [InlineData("Delay( 1, { SetQuestFlag( NEVER_SET ); } );", "", "")]
    public void A_flag_set_inside_a_delay_comes_after_it(string script, string atOnce, string later)
    {
        var talk = new NpcTalk(0, "Quests", Script: script);
        Assert.Equal(atOnce, string.Join(",", talk.StartFlags));
        Assert.Equal(later, string.Join(",", talk.DelayedFlags.Select(f => FormattableString.Invariant($"{f.Flag}={f.Seconds}"))));
    }

    [Fact]
    public void Object_types_load_their_states_rules_and_talk_options_from_json()
    {
        string path = Path.Combine(Path.GetTempPath(), $"server-objects-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            [
             {"id":"Metadata/NPC/Four_Act1/Una","components":["Positioned","Animated","BaseEvents","InteractionAction","NPC","MinimapIcon","Transitionable","StateMachine"],
              "model":null,"sharedStates":[["visible",1]],"questFlagStates":[["visible",0,"TreeOfSoulsMentorReleased"]],
              "talk":[{"index":0,"category":"Gossip","requires":[],"excludes":[],"start":["UnaIntroduced"],"finish":"UnaIntroduced","script":""},
                      {"index":21,"category":"BuyItems","requires":[],"excludes":[],"start":[],"finish":null,"script":""},
                      {"index":2,"category":"Gossip","requires":["Met-Renly"],"excludes":["IronCountKilled"],"start":[],"finish":"UnaRenlyGossipSeen","script":"triggerer.FinishNPCChat();"}]},
             {"id":"Metadata/NPC/Four_Act1/OtherZoneNpc","components":["Positioned","Animated","NPC","StateMachine","Sector"],"model":null,"sharedStates":[],"questFlagStates":[],"talk":[]}
            ]
            """);
        try
        {
            var types = Poe2ServerObjects.Load(path);
            var una = types["Metadata/NPC/Four_Act1/Una"];

            Assert.Equal([("visible", 1)], una.States);
            Assert.Equal([("visible", 0, "TreeOfSoulsMentorReleased")], una.Rules);
            Assert.Equal(3, una.Talks.Count);
            Assert.Equal(["UnaIntroduced"], una.Talks[0].Start!);
            Assert.Equal("UnaIntroduced", una.Talks[0].Finish);
            Assert.Null(una.Talks[21].Finish);
            Assert.Equal(["Met-Renly"], una.Talks[2].Requires!);
            Assert.True(una.Talks[2].FinishesChat);
            Assert.Equal([1], Poe2ServerObjects.States(una, new HashSet<string>()));
            Assert.Equal([0], Poe2ServerObjects.States(una, new HashSet<string> { "TreeOfSoulsMentorReleased" }));

            // The capture's objects: the supported type is placed with its defaults, rules and talks; the other is noted.
            var notes = new List<string>();
            var placed = Poe2ServerObjects.InArea(
                [new("Metadata/NPC/Four_Act1/Una", "Metadata/NPC/Una.ao", "room", 282, 252, 1.5f),
                 new("Metadata/NPC/Four_Act1/OtherZoneNpc", null, "room", 300, 250, 0),
                 new("Metadata/Monsters/Zombie", null, "room", 1, 1, 0)], types, notes);

            var o = Assert.Single(placed);
            Assert.Equal(("Metadata/NPC/Four_Act1/Una", 282, 252, 1.5f, "Metadata/NPC/Una.ao"), (o.TypePath, o.GridX, o.GridY, o.Rotation, o.Model));
            Assert.Equal([1], o.SharedStates);
            Assert.Equal(una.Talks.Keys.Order(), o.Talks.Keys.Order());
            Assert.Equal([0], o.ForFlags(new HashSet<string> { "TreeOfSoulsMentorReleased" }).SharedStates);
            Assert.Contains(notes, n => n.Contains("OtherZoneNpc") && n.Contains("Sector"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Without_the_file_there_are_no_types()
    {
        Assert.Empty(Poe2ServerObjects.Load(Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}.json")));
    }

    // A variant with no options of its own offers the base NPC's (RenlyIntro offered Renly's quest and reward, live).
    [Fact]
    public void An_npc_variant_without_options_takes_the_base_npcs()
    {
        var talk = new NpcTalk[] { new(16, "Quests", [], [], ["MudBurrowerQuestReceived"], "MudBurrowerQuestReceived", "") };
        var rows = new Poe2ServerObjects.ObjectType[]
        {
            new("Metadata/NPC/Four_Act1/Renly", ["Positioned", "NPC"], Talk: talk),
            new("Metadata/NPC/Four_Act1/RenlyIntro", ["Positioned", "NPC"]),
            new("Metadata/NPC/Four_Act1/Finn", ["Positioned", "NPC"]),
        };

        var types = Poe2ServerObjects.WithBaseTalks(rows).ToDictionary(t => t.Id);

        Assert.Equal(["MudBurrowerQuestReceived"], types["Metadata/NPC/Four_Act1/RenlyIntro"].Talks[16].Start!);
        Assert.Empty(types["Metadata/NPC/Four_Act1/Finn"].Talks);
    }

    [Fact]
    public void A_state_comes_back_when_the_flag_that_overrode_it_is_cleared()
    {
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/UnaHoodedOneInjured", 0, 0, NpcComponents)
        {
            StateDefaults = [("visible", 0), ("hide", 0), ("convulse", 0)],
            StateRules = [("visible", 1, "Released"), ("convulse", 1, "Animated"), ("visible", 0, "Overridden")],
        };
        var overridden = una.ForFlags(new HashSet<string> { "Released", "Animated", "Overridden" });
        Assert.Equal([0, 0, 1], overridden.SharedStates);
        var left = new HashSet<string> { "Released", "Animated" };
        var updated = overridden.ForFlags(left);
        Assert.Equal([1, 0, 1], updated.SharedStates);
        Assert.Equal(una.ForFlags(left).SharedStates, updated.SharedStates);
        Assert.Equal(una.ForFlags(left).Blob(), updated.Blob());
    }

    // The secret doors of G1_8 (Poe2SwitchDoors), as quest_objects.py writes their types.
    static ServerObjectPoe2 SwitchOf(Poe2SwitchDoors.Pair pair) => Poe2ServerObjects.Of(new(pair.Switch,
        ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine"], "switch.ao",
        SharedStates: [[JsonSerializer.SerializeToElement(pair.State), JsonSerializer.SerializeToElement(1 - pair.Used)]]), 110, 100);

    static ServerObjectPoe2 DoorOf(Poe2SwitchDoors.Pair pair) => Poe2ServerObjects.Of(new(pair.Door,
        ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"], "door.ao"), 130, 100);

    /// <summary>One visit to an instance: a wall across the level at x 128 to 132 where a door is shut, the player at (112, 100) by the switch.</summary>
    sealed class SwitchVisit
    {
        const int Side = 230;
        static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
        readonly byte[] _cells = [.. Enumerable.Repeat((byte)5, Side * Side)];
        public readonly InstanceSessionPoe2 Session;
        double _now = 0.1;

        public SwitchVisit(HashSet<string> used, IReadOnlyList<ServerObjectPoe2> objects, params AreaTransitionObjectPoe2[] exits)
        {
            var served = Poe2SwitchDoors.Served(objects, used);
            Poe2DoorGround[] grounds = [.. served.Where(o => o.Shut).Select(o => Poe2DoorGround.Close(o.TypePath, [_cells], () =>
            {
                for (int y = 0; y < Side; y++) Array.Clear(_cells, y * Side + 128, 5);
            }))];
            Session = new(new PlayerObjectPoe2(GridX: 112, GridY: 100, Life: 100, Mana: 30), walkSpeed: 10,
                walkable: (x, y) => _cells[y * Side + x] != 0, exits: exits, serverObjects: served)
            { DoorGrounds = grounds, SwitchesUsedBefore = [.. used], OnSwitchUsed = s => used.Add(s) };
            Entered = Session.Handle(AreaGenerated, 0);
            Session.Tick(0);
        }

        public IReadOnlyList<byte[]> Entered { get; }

        public bool PathThrough => Poe2Pathfinder.Find(Poe2Pathfinder.Area.FromGrid(_cells, Side, Side), (112, 100), (150, 100), 2, 2, monster: false).Reached;

        public List<byte[]> Click(int i)
        {
            List<byte[]> sent = [];
            byte[] click = Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + Session.ServerObjectId(i).ToString("X8") + "0000006E" + "00000064");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(click, InstanceSkillsPoe2.UseSkillId);
            sent.AddRange(Session.Handle(click, _now));
            sent.AddRange(Session.Handle(InstanceCombatPoe2Tests.Release, _now));
            for (double end = _now + 3; _now < end; _now += 0.05) sent.AddRange(Session.Tick(_now));
            return sent;
        }

        public bool Has(IEnumerable<byte[]> sent, byte[] message) => sent.Any(m => m.AsSpan().SequenceEqual(message));

        public bool Creates(IEnumerable<byte[]> sent, uint id, string type) =>
            sent.Any(m => m.AsSpan().StartsWith(InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(type), []).AsSpan(0, 10)));
    }

    [Fact]
    public void The_crypts_secret_door_is_a_wall_until_its_switch_is_clicked_and_open_ever_after()
    {
        var pair = Poe2SwitchDoors.Of(Poe2SwitchDoors.CryptSwitch)!;
        ServerObjectPoe2[] level = [SwitchOf(pair), DoorOf(pair)];
        HashSet<string> used = [];
        var visit = new SwitchVisit(used, level);
        Assert.False(visit.PathThrough);
        // Untransitioned (Transitionable 1), blocking with every section of the model (1, 0), no tasks.
        Assert.Equal("01" + "0100" + "00", Convert.ToHexString(visit.Session.ServerObjects[1].Blob()[^4..]));

        var sent = visit.Click(0);
        byte[] opens = ChestObjectPoe2.BlockageMessage(visit.Session.ServerObjectId(1), false);
        Assert.True(visit.PathThrough);
        Assert.True(visit.Has(sent, opens));
        Assert.Equal(0, visit.Session.ServerObjects[0].State("enabled"));
        Assert.Equal((2, false), (visit.Session.ServerObjects[1].TransitionState, visit.Session.ServerObjects[1].Shut));
        Assert.Equal([pair.Switch], used);

        // A second click changes nothing and tells the client nothing of the door.
        used.Clear();
        var before = visit.Session.ServerObjects.Select(o => o.Blob()).ToList();
        Assert.False(visit.Has(visit.Click(0), opens));
        Assert.Empty(used);
        Assert.Equal(before, visit.Session.ServerObjects.Select(o => o.Blob()));
        Assert.True(visit.PathThrough);

        // Back in the same instance: open from the start, its switch used. Another instance has it shut.
        var again = new SwitchVisit([pair.Switch], level);
        Assert.True(again.PathThrough);
        Assert.Equal(0, again.Session.ServerObjects[0].State("enabled"));
        Assert.Equal("02" + "00" + "00", Convert.ToHexString(again.Session.ServerObjects[1].Blob()[^3..]));
        Assert.False(new SwitchVisit([], level).PathThrough);
    }

    [Fact]
    public void The_mausoleums_tomb_opens_the_way_to_its_secret_room_once()
    {
        const string Room = "1_8/Rooms/Unique/gallery_end_secret_1.arm", Animate = "Metadata/MiscellaneousObjects/AreaTransition_Animate";
        var pair = Poe2SwitchDoors.Of(Poe2SwitchDoors.MausoleumSwitch)!;
        ServerObjectPoe2[] level = [SwitchOf(pair), DoorOf(pair)];
        Poe2Areas.PlacedObject Way(string way, int x, (int X, int Y)? target = null) => new(Animate, null, Room, x, 100, 0, Way: way, Target: target);
        var telepads = new Dictionary<int, (int X, int Y)> { [1] = (200, 200), [2] = (125, 100), [3] = (50, 50) };
        IReadOnlyList<AreaTransitionObjectPoe2> Exits(string area) => Poe2Areas.Exits(new(area, 8, 8, ["G1_7", "G1_9"]),
            [Way("teleport1disabled", 131), Way("teleport2", 205, (125, 100)), Way("teleport3disabled-Arena", 60)], [], roomTags: new Dictionary<string, string>(), telepads: telepads);

        // The arena's closed way stays closed, the way back up is open as before, and no other area has the opener.
        var exits = Exits("G1_8");
        Assert.Equal([(200, 200), (125, 100)], exits.Select(e => e.InAreaTarget!.Value));
        Assert.DoesNotContain(Exits("G1_9"), e => e.InAreaTarget == (200, 200));
        var down = exits[0];
        Assert.False(down.Open(new HashSet<string>(), new HashSet<string> { Poe2SwitchDoors.CryptSwitch }));

        HashSet<string> used = [];
        var visit = new SwitchVisit(used, level, down);
        bool Opens(SwitchVisit v, IEnumerable<byte[]> sent) => v.Creates(sent, v.Session.ExitId(0), AreaTransitionObjectPoe2.MetadataPath);
        Assert.True(visit.PathThrough);                                         // start_blocked = false: it never closes the walk
        Assert.False(visit.Session.ServerObjects[1].Shut);
        Assert.False(Opens(visit, visit.Entered));

        Assert.True(Opens(visit, visit.Click(0)));
        Assert.Equal(1, visit.Session.ServerObjects[0].State("open"));
        Assert.Equal(2, visit.Session.ServerObjects[1].TransitionState);
        Assert.Equal([pair.Switch], used);
        Assert.False(Opens(visit, visit.Click(0)));

        var again = new SwitchVisit(used, level, down);
        Assert.True(Opens(again, again.Entered));
        Assert.Equal((1, 2), (again.Session.ServerObjects[0].State("open")!.Value, (int)again.Session.ServerObjects[1].TransitionState));
    }

    [Fact]
    public void A_switch_opens_its_own_door_only_and_a_level_without_them_is_served_as_before()
    {
        var crypt = Poe2SwitchDoors.Of(Poe2SwitchDoors.CryptSwitch)!;
        var tomb = Poe2SwitchDoors.Of(Poe2SwitchDoors.MausoleumSwitch)!;
        var both = new SwitchVisit([], [SwitchOf(tomb), DoorOf(tomb), DoorOf(crypt), SwitchOf(crypt)]);
        both.Click(0);
        Assert.False(both.PathThrough);
        Assert.Equal((2, 1), (both.Session.ServerObjects[1].TransitionState, both.Session.ServerObjects[2].TransitionState));

        ServerObjectPoe2[] none = [new("Metadata/NPC/Una", 10, 10, NpcComponents)];
        Assert.Same(none, Poe2SwitchDoors.Served(none, new HashSet<string> { crypt.Switch }));
        // A door that nothing could open is not served: the level stays as it was without it.
        Assert.Equal(none, Poe2SwitchDoors.Served([.. none, DoorOf(crypt)], new HashSet<string>()));
    }
}
