using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 checkpoints: their object, the activation on approach, and Resurrect at Checkpoint at the last one
/// (PORTING-POE2.md, build 26744644, "Checkpoints").</summary>
public class CheckpointsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000");
    static readonly byte[] Stop = Convert.FromHexString("0063000000000000");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    // data/poe2/server-objects.json's checkpoint row (CheckpointBase.ot).
    static readonly string[] Components =
        ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "StateMachine", "ControlZone", "InteractionAction"];
    static readonly Poe2ServerObjects.ObjectType Type = new(ServerObjectPoe2.CheckpointPath, Components,
        "Metadata/MiscellaneousObjects/Checkpoints/EzomytePlayerCheckpoint.ao",
        [[Json("\"checkpoint_state\""), Json("0")], [Json("\"reveal_minimap\""), Json("0")]]);

    static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    static ServerObjectPoe2 Checkpoint(int x, int y) => Poe2ServerObjects.Of(Type, x, y, model: "c.ao");

    sealed class Saved { public IReadOnlyList<int>? Checkpoints; }

    // The player at (200, 200) walking 10 cells/s; no monsters or exits, so the first server object is 0x1001.
    static InstanceSessionPoe2 Session(Saved saved, IEnumerable<int>? activated = null, bool recreate = false,
        IReadOnlyList<Poe2Monster>? monsters = null, params ServerObjectPoe2[] objects)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkSpeed: 10, serverObjects: objects, monsters: monsters, random: new Random(1),
            checkpoints: activated, onCheckpoints: list => saved.Checkpoints = list) { RecreateCheckpoints = recreate };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Fact]
    public void The_checkpoint_blob_writes_no_control_zone_data()
    {
        byte[] b = Checkpoint(1037, 534).Blob();

        Assert.StartsWith("0200" + "0D040000" + "16020000", Convert.ToHexString(b));
        // After Positioned and Animated (1 + u32 3 + "c.ao" in UTF-16): MinimapIcon 02; StateMachine 2 states, 0 timers,
        // checkpoint_state 0 + 02, reveal_minimap 0 + 02; ControlZone nothing; InteractionAction 0; tasks 0.
        Assert.Equal("02" + "0200" + "0002" + "0002" + "00" + "00", Convert.ToHexString(b[(2 + 17 + 5 + 8)..]));
        Assert.Equal(4, Checkpoint(0, 0).ComponentIndex("StateMachine"));
    }

    [Fact]
    public void Every_type_with_a_control_zone_is_served_and_the_first_checkpoint_is_one()
    {
        var notes = new List<string>();
        // Lachlann at the cemetery gate and the Riverbank's checkpoint were left out for their ControlZone.
        var gate = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act1/BitterGuyGate", ["Positioned", "NPC", "ControlZone"]);
        var first = Type with { Id = ServerObjectPoe2.CheckpointPath + "Tutorial" };
        var placed = Poe2ServerObjects.InArea(
            [new Poe2Areas.PlacedObject(ServerObjectPoe2.CheckpointPath, null, "r.arm", 1037, 534, 0),
             new Poe2Areas.PlacedObject(first.Id, null, "r.arm", 20, 20, 0),
             new Poe2Areas.PlacedObject(gate.Id, null, "r.arm", 10, 10, 0)],
            new Dictionary<string, Poe2ServerObjects.ObjectType> { [Type.Id] = Type, [first.Id] = first, [gate.Id] = gate }, notes);

        Assert.Equal([true, true, false], placed.Select(o => o.IsCheckpoint));
        Assert.Equal([0, 0], placed[0].SharedStates);
        Assert.Empty(notes);
    }

    // An area's edge asks where she is once a tick: a walk by records reaches it, too.
    [Fact]
    public void Walking_up_to_a_checkpoint_by_records_lights_it()
    {
        var saved = new Saved();
        var session = Session(saved, objects: Checkpoint(230, 200));
        session.WalkRecords = true;
        for (int k = 0; k <= 200 && saved.Checkpoints is null; k++)
        {
            var w = new GameServer.Core.Protocol.Login.LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
            foreach (int v in new[] { 180, 0, 200 + k / 6, 200 }) InstanceProtocol.CompactInt(w, v);
            session.Handle(w.U8(0).ToArray(), k / 60.0);
            session.Tick(k / 60.0 + 0.008);
        }
        Assert.NotNull(saved.Checkpoints);
        Assert.Equal(0, session.WalkRecordsRefused);
    }

    [Fact]
    public void The_server_refuses_no_cell_the_client_lets_her_stand_on_at_a_checkpoint()
    {
        // The checkpoint's body is 2 (object_size), hers 4: the client refuses a step to less than 6 cells from it, open ground or not.
        var session = Session(new Saved(), objects: Checkpoint(230, 200));
        var open = (Func<int, int, bool>)typeof(InstanceSessionPoe2).GetField("_playerWalkable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(session)!;
        var body = new GameServer.Core.World.Poe2Pathfinder.Body(230, 200, InstanceSessionPoe2.CheckpointFootprint);
        int stands = 0;
        for (int x = 220; x <= 240; x++)
            for (int y = 190; y <= 210; y++)
            {
                if (GameServer.Core.World.Poe2Bodies.Blocks((x, y), GameServer.Core.World.Poe2ClientReach.Player.Size, body)) continue;
                stands++;
                Assert.True(open(x, y), $"({x}, {y})");
            }
        Assert.Equal(21 * 21 - 109, stands);      // 109 cells lie nearer than 6
        Assert.False(open(232, 202));
    }

    [Fact]
    public void Walking_up_to_a_checkpoint_lights_it_with_a_state_machine_update()
    {
        var saved = new Saved();
        var session = Session(saved, objects: [Checkpoint(243, 200)]);

        session.Handle(WalkEast, 0);
        Assert.Empty(session.Tick(1.7));                       // at 217: 26 cells off
        var lit = session.Tick(1.9);                          // at 219

        // 0x2f9 on the checkpoint's StateMachine (component 4): both states 1, flags 02. The area map's destinations
        // (code 0x352, wire 0x355): checkpoint 1 at (243, 200). Then it is the current checkpoint: S→C 0x6b names it.
        Assert.Equal([InstanceProgressionPoe2.ComponentUpdate(0x1001, 4, Convert.FromHexString("0200" + "0102" + "0102")),
            Convert.FromHexString("0352" + "00" + "01" + "01" + "00F3" + "00C8"),
            InstanceCheckpointsPoe2.CurrentCheckpoint(0x1001)], lit);
        Assert.Equal("02F9" + "00001001" + "00000000" + "00" + "0000" + "07" + "04" + "020001020102", Convert.ToHexString(lit[0]));
        Assert.Equal([0], saved.Checkpoints);
        Assert.Equal(1, session.ServerObject(0).State(InstanceSessionPoe2.CheckpointState));
        Assert.Empty(session.Tick(2.5));                       // once
    }

    [Theory]
    [InlineData("CheckpointBoss")]            // before Diamora and Tavakai
    [InlineData("CheckpointBoss_Blackjaw")]
    [InlineData("CheckpointBoss_Rustking")]
    [InlineData("CheckpointTutorial")]
    public void A_variant_of_the_checkpoint_is_one_and_leaves_the_saved_positions_as_they_were(string variant)
    {
        var saved = new Saved();
        var other = Poe2ServerObjects.Of(Type with { Id = "Metadata/MiscellaneousObjects/" + variant }, 230, 200, model: "c.ao");
        // The level places the variant first; the save, older than its use, has the second plain one lit.
        var session = Session(saved, activated: [1], objects: [other, Checkpoint(400, 400), Checkpoint(500, 200)]);
        Assert.Equal((2, 1), (session.CheckpointObject(1), session.LastCheckpoint));

        session.Handle(WalkEast, 0);
        var sent = session.Tick(1.9);                          // at 219

        Assert.Equal(1, session.ServerObject(0).State(InstanceSessionPoe2.CheckpointState));
        Assert.Equal([1, 2], saved.Checkpoints);
        Assert.Equal((0, 2), (session.CheckpointObject(2), session.LastCheckpoint));   // where Resurrect at Checkpoint revives
        Assert.Contains(InstanceCheckpointsPoe2.CurrentCheckpoint(0x1001), sent);
    }

    [Theory]
    [InlineData(225, 225, true)]
    [InlineData(226, 200, false)]
    public void A_checkpoint_lights_within_the_approach_range(int x, int y, bool lit)
    {
        var session = Session(new(), objects: Checkpoint(x, y));
        session.Tick(0.1);
        Assert.Equal(lit ? [0] : Array.Empty<int>(), session.ActivatedCheckpoints);
    }

    [Fact]
    public void The_fallback_creates_the_checkpoint_again_lit()
    {
        var session = Session(new Saved(), recreate: true, objects: [Checkpoint(205, 200)]);

        var lit = session.Tick(0);
        var again = Checkpoint(205, 200).WithState("checkpoint_state", 1).WithState("reveal_minimap", 1);

        Assert.Equal([InstanceProtocolPoe2.RemoveObject(0x1001),
            InstanceProtocolPoe2.CreateObject(0x1001, InstanceEntities.ObjectTypeHash(ServerObjectPoe2.CheckpointPath), again.Blob()),
            InstanceCheckpointsPoe2.List([new(1, false, 205, 200)]),
            InstanceCheckpointsPoe2.CurrentCheckpoint(0x1001)], lit);
    }

    [Fact]
    public void A_boss_checkpoint_comes_after_the_ordinary_ones_in_the_numbering()
    {
        var boss = Checkpoint(400, 400) with { TypePath = ServerObjectPoe2.CheckpointPath + "Boss" };
        Assert.True(boss.IsCheckpoint);
        var lit = Checkpoint(600, 600).WithState("checkpoint_state", 1).WithState("reveal_minimap", 1);
        var update = InstanceProgressionPoe2.ComponentUpdate(0x1002, (byte)lit.ComponentIndex("StateMachine"), lit.StateMachineData());
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), walkSpeed: 10,
            serverObjects: [boss, Checkpoint(600, 600)], checkpoints: [0]);
        Assert.Contains(session.Handle(AreaGenerated, 0), m => m.AsSpan().SequenceEqual(update));
        Assert.Equal([0], session.ActivatedCheckpoints);
    }

    [Fact]
    public void Checkpoints_lit_before_are_created_unlit_then_lit_by_an_update_and_stay_quiet()
    {
        var saved = new Saved();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), walkSpeed: 10,
            serverObjects: [Checkpoint(400, 400), Checkpoint(205, 200)], checkpoints: [1, 7, 1],
            onCheckpoints: list => saved.Checkpoints = list);

        var sent = session.Handle(AreaGenerated, 0).ToList();

        // Created unlit (live: a checkpoint created lit showed unlit), then lit by the StateMachine update an activation
        // sends, after the objects.
        int created = sent.FindIndex(m => m.AsSpan().SequenceEqual(InstanceProtocolPoe2.CreateObject(0x1002,
            InstanceEntities.ObjectTypeHash(ServerObjectPoe2.CheckpointPath), Checkpoint(205, 200).Blob())));
        var lit = Checkpoint(205, 200).WithState("checkpoint_state", 1).WithState("reveal_minimap", 1);
        int update = sent.FindIndex(m => m.AsSpan().SequenceEqual(InstanceProgressionPoe2.ComponentUpdate(0x1002,
            (byte)lit.ComponentIndex("StateMachine"), lit.StateMachineData())));
        Assert.True(created >= 0 && update > created, $"created {created}, update {update}");
        Assert.Equal([1], session.ActivatedCheckpoints);      // unknown and repeated positions dropped
        Assert.Equal(1, session.LastCheckpoint);
        Assert.Empty(session.Tick(1));
        Assert.Null(saved.Checkpoints);
    }

    [Fact]
    public void A_click_on_a_checkpoint_walks_up_and_lights_it()
    {
        var session = Session(new Saved(), objects: [Checkpoint(240, 200)]);

        var started = session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);

        Assert.Equal("01C8", Convert.ToHexString(started.Single(), 0, 2));
        // 34 cells to the talk reach at 10 cells/s; the approach estimate reaches the activation reach at 2.8 s.
        var sent = Enumerable.Range(1, 40).SelectMany(i => session.Tick(i * 0.1)).ToList();
        Assert.Single(sent, m => m[0] == 0x02 && m[1] == 0xf9);
        Assert.Equal([0], session.ActivatedCheckpoints);
    }

    // The player (life 58) at (200, 200), a zombie at (205, 200) that kills it in one swing.
    static Poe2Monster Killer()
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        return new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(60, 60, 2000, 7, 21391, 26777));
    }

    [Fact]
    public void Resurrect_at_checkpoint_revives_beside_the_last_checkpoint()
    {
        // Lit on arrival (8 cells east); the monster's ids come first, so the checkpoint is 0x1002.
        var session = Session(new Saved(), monsters: [Killer()], objects: [Checkpoint(208, 200), Checkpoint(600, 600)]);
        session.Tick(0);
        session.Tick(1);
        Assert.Equal(0, session.PlayerLife);

        var revive = session.Handle(Convert.FromHexString("006C0000"), 3);

        // Six cells from the checkpoint, as near as its body lets him stand, on the side of the entry point.
        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 202, 200), revive[2]);
        Assert.Equal((202, 200), session.Walk.Cell(3));
    }

    [Fact]
    public void Without_a_lit_checkpoint_resurrect_revives_at_the_entry_point()
    {
        var session = Session(new Saved(), monsters: [Killer()], objects: [Checkpoint(600, 600)]);
        session.Tick(0);
        session.Tick(1);

        var revive = session.Handle(Convert.FromHexString("006C0000"), 3);

        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 200, 200), revive[2]);
    }

    [Fact]
    public void A_later_checkpoint_walked_by_becomes_the_revive_point()
    {
        var session = Session(new Saved(), activated: [1], objects: [Checkpoint(205, 200), Checkpoint(600, 600)]);

        Assert.Equal(1, session.LastCheckpoint);
        session.Tick(0);                                       // beside the first: lit, and the last one now
        Assert.Equal(0, session.LastCheckpoint);
        Assert.Equal([1, 0], session.ActivatedCheckpoints);
    }

    [Fact]
    public void Two_areas_restore_independent_revive_points_across_visits_and_reset_on_login()
    {
        const ushort clearfell = 0x9875, grelwood = 0xcf6a;
        var memory = new Poe2LitCheckpoints();

        // Area 1: checkpoint 0 is at (210, 210) and checkpoint 1 at (260, 210). Walking east along y = 200 lights 0 then 1.
        var visit1 = memory.Enter("Hero", clearfell, 7, login: false);
        var area1 = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkSpeed: 10, serverObjects: [Checkpoint(210, 210), Checkpoint(260, 210)], random: new Random(1),
            checkpoints: visit1.Before, onCheckpoints: visit1.Keep);
        area1.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        area1.Handle(WalkEast, 0);
        area1.Tick(0.5);                                       // lights checkpoint 0
        area1.Tick(4.0);                                       // lights checkpoint 1
        Assert.Equal([0, 1], area1.ActivatedCheckpoints);
        Assert.Equal(1, area1.LastCheckpoint);

        // Area 2: same checkpoint numbers 0 and 1, placed in reverse order so walking east lights 1 then 0.
        var visit2 = memory.Enter("Hero", grelwood, 9, login: false);
        var area2 = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkSpeed: 10, serverObjects: [Checkpoint(260, 210), Checkpoint(210, 210)], random: new Random(1),
            checkpoints: visit2.Before, onCheckpoints: visit2.Keep);
        area2.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        area2.Handle(WalkEast, 0);
        area2.Tick(0.5);                                       // lights checkpoint 1
        area2.Tick(4.0);                                       // lights checkpoint 0
        Assert.Equal([1, 0], area2.ActivatedCheckpoints);
        Assert.Equal(0, area2.LastCheckpoint);

        // Return to Area 1 (second visit): restores [0, 1] and resurrects beside checkpoint 1 at (260, 200).
        var return1 = memory.Enter("Hero", clearfell, 7, login: false);
        Assert.Equal([0, 1], return1.Before);
        var revisit1 = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkSpeed: 10, serverObjects: [Checkpoint(260, 400), Checkpoint(310, 200)], monsters: [Killer()], random: new Random(1),
            checkpoints: return1.Before, onCheckpoints: return1.Keep);
        revisit1.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        Assert.Equal(1, revisit1.LastCheckpoint);
        revisit1.Tick(0);
        revisit1.Tick(1);
        Assert.Equal(0, revisit1.PlayerLife);
        var revive1 = revisit1.Handle(Convert.FromHexString("006C0000"), 3);
        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 304, 200), revive1[2]);
        Assert.Equal((304, 200), revisit1.Walk.Cell(3));

        // Return to Area 2 (second visit): restores [1, 0] and resurrects beside checkpoint 0 at (360, 200).
        var return2 = memory.Enter("Hero", grelwood, 9, login: false);
        Assert.Equal([1, 0], return2.Before);
        var revisit2 = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkSpeed: 10, serverObjects: [Checkpoint(360, 200), Checkpoint(260, 400)], monsters: [Killer()], random: new Random(1),
            checkpoints: return2.Before, onCheckpoints: return2.Keep);
        revisit2.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        Assert.Equal(0, revisit2.LastCheckpoint);
        revisit2.Tick(0);
        revisit2.Tick(1);
        Assert.Equal(0, revisit2.PlayerLife);
        var revive2 = revisit2.Handle(Convert.FromHexString("006C0000"), 3);
        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 354, 200), revive2[2]);
        Assert.Equal((354, 200), revisit2.Walk.Cell(3));

        // Next login forgets both areas' lit checkpoints (current login-reset rule), so revive returns to entry.
        var afterLogin1 = memory.Enter("Hero", clearfell, 7, login: true);
        var afterLogin2 = memory.Enter("Hero", grelwood, 9, login: false);
        Assert.Null(afterLogin1.Before);
        Assert.Null(afterLogin2.Before);
        var fresh1 = Session(new Saved(), activated: afterLogin1.Before, monsters: [Killer()],
            objects: [Checkpoint(260, 400), Checkpoint(310, 200)]);
        fresh1.Tick(0);
        fresh1.Tick(1);
        var freshRevive = fresh1.Handle(Convert.FromHexString("006C0000"), 3);
        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 200, 200), freshRevive[2]);
    }

    [Fact]
    public void Out_of_range_checkpoint_markers_leave_each_areas_last_valid_revive_point_intact()
    {
        var area1 = Session(new Saved(), activated: [0, 1, 99], monsters: [Killer()],
            objects: [Checkpoint(260, 400), Checkpoint(310, 200)]);
        Assert.Equal([0, 1], area1.ActivatedCheckpoints);
        Assert.Equal(1, area1.LastCheckpoint);
        area1.Tick(0);
        area1.Tick(1);
        var revive1 = area1.Handle(Convert.FromHexString("006C0000"), 3);
        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 304, 200), revive1[2]);

        var area2 = Session(new Saved(), activated: [1, 0, 99], monsters: [Killer()],
            objects: [Checkpoint(360, 200), Checkpoint(260, 400)]);
        Assert.Equal([1, 0], area2.ActivatedCheckpoints);
        Assert.Equal(0, area2.LastCheckpoint);
        area2.Tick(0);
        area2.Tick(1);
        var revive2 = area2.Handle(Convert.FromHexString("006C0000"), 3);
        Assert.Equal(InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 354, 200), revive2[2]);
    }
}
