using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Act 1–2 quest walk-through's fixes (Agents/docs/poe2-quests-act1-2.md, 2026-12-04): the NPCs'
/// interaction-start client Functions (Lachlann, Shambrin), the quest blockers (the Grim Tangle's roots, the memorial gate,
/// the Cemetery arena's exit gate) and the fallen Hooded One's controller link (S→C 0x2fe with an object value).</summary>
public class QuestWalkthroughPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    static Poe2ServerObjects.ObjectType Type(string json) => JsonSerializer.Deserialize<Poe2ServerObjects.ObjectType>(json, Json)!;

    static Poe2ServerObjects.ObjectType Npc(string id) => Type($$"""
        {"id":"{{id}}","components":["Positioned","Animated","BaseEvents","InteractionAction","NPC","MinimapIcon"],"model":null,
         "sharedStates":[],"questFlagStates":[],"talk":[{"index":0,"category":"Gossip","requires":[],"excludes":[],"start":[],"finish":null,"script":""}],
         "npcRow":299,"talkFrom":"{{id}}"}
        """);

    // quest_objects.py's rows (build 26744644), written to a scratch file on 2026-12-04.
    static readonly Poe2ServerObjects.ObjectType Roots = Type("""
        {"id":"Metadata/QuestObjects/Four_Act1/GrimTangleRootsBlocking","components":["Positioned","BaseEvents","Animated"],"model":"Metadata/Terrain/Doodads/Tools/Blocker_Proj_1_1_01.ao","sharedStates":[],"questFlagStates":[],"talk":[],"npcRow":null,"blocking":{"size":6,"unblock_quest_flag":"GrimTangleRootsUnblocked"}}
        """);
    static readonly Poe2ServerObjects.ObjectType ExitDoor = Type("""
        {"id":"Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaExitDoor","components":["Positioned","BaseEvents","Animated","Transitionable"],"model":null,"sharedStates":[],"questFlagStates":[],"talk":[],"npcRow":null,"blocking":{"size":3,"unblock_quest_flag_all":"BitterGuyDestroyed"}}
        """);
    static readonly Poe2ServerObjects.ObjectType Controller = Type("""
        {"id":"Metadata/Terrain/Gallows/Act1/1_4/Objects/HoodedMentorController","components":["Positioned","BaseEvents","Transitionable","StateMachine"],"model":null,"sharedStates":[],"questFlagStates":[],"talk":[],"npcRow":null}
        """);
    static readonly Poe2ServerObjects.ObjectType Fallen = Type("""
        {"id":"Metadata/NPC/Four_Act1/HoodedMentorOldForest","components":["Positioned","Animated","BaseEvents","InteractionAction","NPC","MinimapIcon","Transitionable","StateMachine","Preload"],"model":"Metadata/NPC/Four_Act1/hoodedmentor.ao","sharedStates":[["released",0],["visible",1]],"questFlagStates":[["released",1,"TreeOfSoulsMentorReleased"],["visible",0,"TreeOfSoulsReturnToUnaInClearfell"]],"talk":[],"npcRow":301,"talkFrom":null,"baseEvents":{"serialisationStartFlag":null}}
        """);

    // --- Lachlann's and Shambrin's click path -------------------------------------------------------------------------

    [Theory]
    [InlineData(Poe2ClientFunctions.LachlannGate, "bitterguy_interaction_start")]
    [InlineData(Poe2ClientFunctions.Shambrin, "shambrin_interaction_start")]
    public void Opening_the_dialogue_calls_the_npc_interaction_start_function_first(string type, string function)
    {
        var npc = Poe2ServerObjects.Of(Npc(type), 100, 100);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 103, GridY: 100, Life: 58), walkSpeed: 10, serverObjects: [npc]);
        session.Handle(AreaGenerated, 0);
        uint id = session.ServerObjectId(0);
        session.Handle(Click(id), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        var sent = session.Tick(1);
        Assert.Equal(id, session.TalkingTo);
        int call = sent.ToList().FindIndex(m => m.AsSpan().SequenceEqual(InstanceGealPoe2.CallFunction(id, function)));
        int talk = sent.ToList().FindIndex(m => m.AsSpan().SequenceEqual(InstanceNpcsPoe2.Talk(id)));
        Assert.True(call >= 0 && talk > call, "the interaction start, then the dialogue");
    }

    // server_objects.py's row for 1.0's BitterGuyGate, with the "Introduction" of his 13 options.
    static readonly Poe2ServerObjects.ObjectType Gate = Type("""
        {"id":"Metadata/NPC/Four_Act1/BitterGuyGate","components":["Positioned","Animated","BaseEvents","InteractionAction","NPC","MinimapIcon","Transitionable","StateMachine","ControlZone"],
         "model":"Metadata/NPC/Four_Act1/BitterGuy.ao","sharedStates":[["visible",1],["entered_arena",0],["idle_talking",0]],"questFlagStates":[["visible",0,"GraveyardKeysUsed"]],
         "talk":[{"index":0,"category":"Gossip","requires":[],"excludes":[],"start":["BitterGuyQuestReceived"],"finish":"BitterGuyQuestReceived","script":"triggerer.FinishNPCChat(); triggerer.SetQuestFlag( BitterGuyQuestReceived );"}],
         "npcRow":298,"sharedTimers":1,"talkFrom":"Metadata/Monsters/NPC/BitterGuy"}
        """);

    [Fact]
    public void Lachlann_waits_at_the_memorial_gate_until_the_keys_are_used()
    {
        var notes = new List<string>();
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType> { [Gate.Id] = Gate };
        var lachlann = Assert.Single(Poe2ServerObjects.InArea([new(Gate.Id, null, null, 100, 100, 0)], types, notes));
        Assert.Empty(notes);
        // StateMachine (3 states, 1 timer) at the end; ControlZone writes nothing; the tasks byte.
        var end = new BlobWriter().U8(3).U8(1);
        foreach (int v in new[] { 1, 0, 0 }) end.CompactI(v).U8(0x02);
        end.U32(0).U8(0).U8(0);
        Assert.Equal(end.ToArray(), lachlann.Blob()[^end.ToArray().Length..]);

        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 103, GridY: 100, Life: 58), walkSpeed: 10, serverObjects: [lachlann]);
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        session.Handle(Convert.FromHexString("00A10000"), 1);
        Assert.Contains("BitterGuyQuestReceived", session.QuestFlags);
        Assert.Equal(1, session.ServerObjects[0].State("visible"));
        Assert.Equal(0, lachlann.ForFlags(new HashSet<string> { "GraveyardKeysUsed" }).State("visible"));

        // One the server could not create would be named in the Gateway's log.
        Assert.Equal([Gate.Id], Poe2QuestObjects.NotCreated([Gate.Id], new Dictionary<string, Poe2ServerObjects.ObjectType>()).Select(m => m.Type));
    }

    [Fact]
    public void Another_npc_gets_no_interaction_start()
    {
        Assert.Null(Poe2ClientFunctions.InteractionStart("Metadata/NPC/Four_Act1/Renly"));
        Assert.Equal("bitterguy_interaction_start", Poe2ClientFunctions.InteractionStart("metadata/npc/four_act1/bitterguygate")!.Name);
    }

    // --- Quest blockers -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_blocking_keys_load_and_follow_the_block_and_unblock_flags()
    {
        var keys = Roots.Blocking!;
        Assert.Equal((6, "GrimTangleRootsUnblocked"), (keys.Size, keys.Unblock));
        Assert.True(Poe2QuestBlocking.Blocks(keys, new HashSet<string>()));
        Assert.False(Poe2QuestBlocking.Blocks(keys, new HashSet<string> { "GrimTangleRootsUnblocked" }));
        Assert.Equal("BitterGuyDestroyed", ExitDoor.Blocking!.UnblockAll);
        // The fallen Hooded One's pair: blocks from the block flag until the unblock flag (Renly / RenlyIntro swap alike).
        var between = new Poe2QuestBlocking.Keys(4, Block: "TreeOfSoulsMentorReleased", Unblock: "UnaHoodedOneInjuredGoToGrimTangle");
        Assert.False(Poe2QuestBlocking.Blocks(between, new HashSet<string>()));
        Assert.True(Poe2QuestBlocking.Blocks(between, new HashSet<string> { "TreeOfSoulsMentorReleased" }));
        Assert.False(Poe2QuestBlocking.Blocks(between, new HashSet<string> { "TreeOfSoulsMentorReleased", "UnaHoodedOneInjuredGoToGrimTangle" }));
        // A blocker this server cannot open is not sent.
        Assert.False(Poe2QuestBlocking.Openable(Roots.Id, questObjects: false, bosses: true, questKills: true));
        Assert.True(Poe2QuestBlocking.Openable(Roots.Id, questObjects: true, bosses: false, questKills: false));
        Assert.False(Poe2QuestBlocking.Openable(ExitDoor.Id, questObjects: true, bosses: false, questKills: false));
        Assert.True(Poe2QuestBlocking.Openable(ExitDoor.Id, questObjects: true, bosses: false, questKills: true));
    }

    [Fact]
    public void The_grim_tangle_roots_stop_the_walk_estimate_until_una_has_opened_them()
    {
        // entrance_1.arm's first roots line at seed 1 (426, 330); the player walks north at it from (426, 345).
        var roots = Poe2ServerObjects.InArea([new(Roots.Id, Roots.Model, null, 426, 330, 0)],
            new Dictionary<string, Poe2ServerObjects.ObjectType> { [Roots.Id] = Roots }, []);
        Assert.Single(roots);
        Assert.True(ServerObjectPoe2.CanSerialize(roots[0].Components));

        var closed = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 426, GridY: 345, Life: 58), walkSpeed: 10, serverObjects: roots);
        Assert.True(closed.QuestBlocked(426, 336));
        Assert.False(closed.QuestBlocked(426, 337));
        closed.Walk.Turn(0, -1, 0);
        Assert.Equal((426, 337), closed.Walk.Cell(5));

        var open = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 426, GridY: 345, Life: 58), walkSpeed: 10, serverObjects: roots,
            questFlags: ["GrimTangleRootsUnblocked"]);
        Assert.False(open.QuestBlocked(426, 330));
        open.Walk.Turn(0, -1, 0);
        Assert.True(open.Walk.Cell(2).Y < 330);
    }

    [Fact]
    public void The_arena_exit_gate_opens_in_place_with_lachlanns_death()
    {
        var door = Poe2ServerObjects.Of(ExitDoor, 514, 931);
        var none = door.ForFlags(new HashSet<string>());
        Assert.Equal(1, none.TransitionState);
        var dead = new HashSet<string> { "BitterGuyDestroyed" };
        Assert.Equal(2, none.ForFlags(dead).TransitionState);
        Assert.True(none.UpdatesInPlace(none.ForFlags(dead), ["BitterGuyDestroyed"]));
        // Component indexes count every built component, data or not: Positioned 0, BaseEvents 1, Animated 2,
        // Transitionable 3.
        var update = Assert.Single(InstanceSessionPoe2.InPlaceUpdates(0x99, none, none.ForFlags(dead)));
        Assert.Equal(InstanceProgressionPoe2.ComponentUpdate(0x99, 3, [2]), update);
    }

    // --- The fallen Hooded One's controller ------------------------------------------------------------------------------

    [Fact]
    public void The_controller_is_placed_by_the_fallen_hooded_one_before_him()
    {
        Poe2Areas.PlacedObject[] objects = [new(Fallen.Id, Fallen.Model, null, 1288, 558, 5.68f), new("Other", null, null, 1, 1, 0)];
        var with = Poe2MentorController.WithController(objects);
        Assert.Equal([Poe2MentorController.Controller, Fallen.Id, "Other"], with.Select(o => o.Type));
        Assert.Equal((1288, 558), (with[0].X, with[0].Y));
        Poe2Areas.PlacedObject[] without = [new("Other", null, null, 1, 1, 0)];
        Assert.Same(without, Poe2MentorController.WithController(without));
    }

    // The client's world factory 0x142197070 builds this message (case 0x142198815, reader 0x141f7b4c0) for wire id 0x301:
    // its jump table at 0x142198cf4, indexed by id - 0x2e7. As 0x307, which the main factory builds as another message,
    // the client lost the stream on entering the Grelwood ("Unable to deserialise packet", live 2026-12-09).
    [Fact]
    public void Set_variables_goes_out_as_the_world_factorys_0x301()
    {
        Assert.Equal(0x301, Poe2WireIds.Client055f.ToWire(InstanceGealPoe2.SetVariablesId));
        // 1.0's world factory (build 27491293) makes the same class in its case 0x142572d75, for wire id 0x322.
        Assert.Equal(0x322, Poe2WireIds.Client100.ToWire(InstanceGealPoe2.SetVariablesId));
        byte[] m = InstanceGealPoe2.SetVariables(0x1003, ("x", 1));
        Assert.Equal(InstanceGealPoe2.SetVariablesId, BinaryPrimitives.ReadUInt16BigEndian(m));
    }

    [Fact]
    public void An_object_value_is_count_type_one_and_little_endian_ids()
    {
        byte[] m = InstanceGealPoe2.SetValues(0x10203, ("controller", InstanceGealPoe2.Value.Object(0x11223344)));
        // u16 0x2fe, the object header (u32 BE object, u32, u8, u16), compact length 12, then n 1, the name hash (LE), u8 0,
        // count 1, type 1, the id little-endian (the reader 0x141e8d110 reads it raw).
        var blob = new byte[12];
        blob[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(1), InstanceGealPoe2.NameHash("controller"));
        (blob[5], blob[6], blob[7]) = (0, 1, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8), 0x11223344);
        Assert.Equal([.. Convert.FromHexString("02FE" + "00010203" + "00000000" + "00" + "0000" + "0C"), .. blob], m);
        Assert.Equal(0x785a7d77u, InstanceGealPoe2.NameHash("controller"));
        // The integer form is the one SetVariables wrote before.
        Assert.Equal(InstanceGealPoe2.SetVariables(5, ("x", 7)), InstanceGealPoe2.SetValues(5, ("x", InstanceGealPoe2.Value.Int(7))));
    }

    [Fact]
    public void Entering_links_the_fallen_hooded_one_and_his_controller()
    {
        var objects = Poe2ServerObjects.InArea(Poe2MentorController.WithController([new(Fallen.Id, Fallen.Model, null, 1288, 558, 5.68f)]),
            new Dictionary<string, Poe2ServerObjects.ObjectType> { [Fallen.Id] = Fallen, [Controller.Id] = Controller }, []);
        Assert.Equal([Controller.Id, Fallen.Id], objects.Select(o => o.TypePath));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 1250, GridY: 550, Life: 58), walkSpeed: 10, serverObjects: objects,
            questFlags: ["TreeOfSoulsMentorReleased"]);
        uint controller = session.ServerObjectId(0), mentor = session.ServerObjectId(1);
        var sent = session.EnterWorld();
        byte[] toMentor = InstanceGealPoe2.SetValues(mentor, ("controller", InstanceGealPoe2.Value.Object(controller)));
        byte[] toController = InstanceGealPoe2.SetValues(controller, ("mentor", InstanceGealPoe2.Value.Object(mentor)));
        int a =sent.ToList().FindIndex(m => m.AsSpan().SequenceEqual(toMentor));
        int b = sent.ToList().FindIndex(m => m.AsSpan().SequenceEqual(toController));
        Assert.True(a >= 0 && b >= 0, "both links sent");
        // On 1.0 too, as its world factory's 0x322.
        Assert.All([sent[a], sent[b]], m => Assert.Equal(0x322, Poe2WireIds.Client100.ToWire(BinaryPrimitives.ReadUInt16BigEndian(m))));
        // The controller type writes: Positioned, BaseEvents (none), Transitionable, StateMachine (0 states, 0 timers).
        Assert.True(ServerObjectPoe2.CanSerialize(Controller.Components));
        Assert.Equal(new byte[] { 1, 0, 0, 0 }, objects[0].Blob()[19..23]);
    }

    [Fact]
    public void The_arena_exit_gate_is_open_again_on_a_later_visit()
    {
        InstanceSessionPoe2 Enter(params string[] flags) => new(new PlayerObjectPoe2(GridX: 514, GridY: 960, Life: 58), walkSpeed: 10,
            serverObjects: [Poe2ServerObjects.Of(ExitDoor, 514, 931)], questFlags: flags);
        bool Through(InstanceSessionPoe2 s) { s.Handle(AreaGenerated, 0); s.Walk.Turn(0, -1, 0); return s.Walk.Cell(6).Y < 925; }
        var (closed, open) = (Enter(), Enter("BitterGuyDestroyed"));
        Assert.Equal((1, 2), (closed.ServerObjects[0].TransitionState, open.ServerObjects[0].TransitionState));
        Assert.Equal((true, false), (closed.QuestBlocked(514, 931), open.QuestBlocked(514, 931)));
        // The same picture as the gate that opened before the player's eyes.
        var seen = Poe2ServerObjects.Of(ExitDoor, 514, 931).ForFlags(new HashSet<string>()).ForFlags(new HashSet<string> { "BitterGuyDestroyed" });
        Assert.Equal(seen.Blob(), open.ServerObjects[0].Blob());
        Assert.False(Through(closed));
        Assert.True(Through(open));
    }
}
