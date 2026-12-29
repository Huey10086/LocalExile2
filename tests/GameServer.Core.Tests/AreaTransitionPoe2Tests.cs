using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>PoE2 exits and the change of area (PORTING-POE2.md, wave 19).</summary>
public class AreaTransitionPoe2Tests
{
    const ushort Clearfell = 0x9875, Town = 0x3f70;

    [Fact]
    public void An_exit_is_its_flags_place_model_destination_and_the_fixed_tail()
    {
        byte[] blob = new AreaTransitionObjectPoe2(1001, 474, Town).Blob();

        Assert.Equal(0x02, blob[0]);                                                 // in the wake zone
        Assert.Equal(0, blob[1]);                                                    // no base data
        Assert.Equal(1001, BitConverter.ToInt32(blob, 2));
        Assert.Equal(474, BitConverter.ToInt32(blob, 6));
        Assert.Equal(0, blob[19]);                                                   // no model
        Assert.Equal("000270" + "3F", Convert.ToHexString(blob, 20, 4));             // state 0, variant 2, HASH16 (LE)
        Assert.Equal(0x02, blob[^3]);                                                // minimap icon shown
        Assert.Equal(new byte[] { 0x08, 0, 0, 0 }, blob[^7..^3]);                    // ObjectMagicProperties: identified
        Assert.Equal(2 + 17 + 1 + 4 + 7 + 4 + 1 + 1 + 1, blob.Length);
    }

    [Fact]
    public void The_index_is_written_only_when_given()
    {
        byte[] without = new AreaTransitionObjectPoe2(324, 189, Clearfell).Blob();
        byte[] with = new AreaTransitionObjectPoe2(324, 189, Clearfell, Index: 1).Blob();

        Assert.Equal(without.Length + 1, with.Length);
        Assert.Equal(without[..24], with[..24]);
        Assert.Equal(1, with[24]);
    }

    [Fact]
    public void A_model_goes_after_its_bit()
    {
        const string model = "Metadata/Effects/Environment/area_transition/generic_cylinder.ao";
        byte[] blob = new AreaTransitionObjectPoe2(0, 0, Clearfell, Model: model).Blob();

        Assert.Equal(1, blob[19]);
        Assert.Equal(new AreaTransitionObjectPoe2(0, 0, Clearfell).Blob().Length + 4 + 2 * model.Length, blob.Length);
    }

    [Fact]
    public void Change_area_names_the_destination()
    {
        Assert.Equal("02F1" + "00" + "9875" + "00", Convert.ToHexString(InstanceProtocolPoe2.ChangeArea(Clearfell)));
    }

    [Fact]
    public void Connect_instance_ends_with_the_area_ticket_and_key()
    {
        byte[] key = Enumerable.Range(1, 64).Select(i => (byte)i).ToArray();

        byte[] message = InstanceProtocolPoe2.ConnectInstance("127.0.0.1", 6112, 0x1d1bd7dc, Clearfell, key);

        // 0.5.5f (wave 36): the area follows the address, then an empty length-prefixed field, the ticket, two bytes.
        Assert.Equal(103, message.Length);
        Assert.Equal("0029" + "00", Convert.ToHexString(message, 0, 3));
        Assert.Equal(key, message[^73..^9]);
        Assert.Equal(new byte[9], message[^9..]);
        Assert.Equal("9875" + "0000" + "1D1BD7DC" + "0000", Convert.ToHexString(message[^83..^73]));
        Assert.Equal("17E0" + "7F000001", Convert.ToHexString(message[^89..^83]));
    }

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    // The interaction with an exit, as the client's click on its label sends it (ExitClickPoe2Tests).
    static byte[] Click(InstanceSessionPoe2 s, int exit, int x, int y) =>
        Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{s.ExitId(exit):X8}{x:X8}{y:X8}");

    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000"), Stop = Convert.FromHexString("0063000000000000");

    static InstanceSessionPoe2 Session(params AreaTransitionObjectPoe2[] exits) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10, exits: exits);

    [Fact]
    public void Entering_the_world_creates_each_exit_after_the_player()
    {
        var session = Session(new(220, 200, Clearfell), new(300, 300, Town));

        var sent = session.Handle(AreaGenerated, 0);

        Assert.Equal(11, sent.Count);
        Assert.Equal(InstanceProtocolPoe2.CreateObject(session.ExitId(0),
            InstanceEntities.ObjectTypeHash(AreaTransitionObjectPoe2.MetadataPath), new AreaTransitionObjectPoe2(220, 200, Clearfell).Blob()), sent[^4]);   // both near: before enter area
        Assert.Equal(session.PlayerId + 2, session.ExitId(1));
    }

    // An exit set into blocked ground (Clearfell's way into the Mud Burrow, 10 cells from walkable ground, live
    // 2026-11-29) is taken from the walkable cell nearest to it: the walk stops at the wall, 10 cells short.
    [Fact]
    public void An_exit_in_blocked_ground_is_taken_from_the_nearest_walkable_cell()
    {
        var exit = new AreaTransitionObjectPoe2(230, 200, Clearfell);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10,
            exits: [exit], walkable: (x, _) => x <= 220);
        session.Handle(AreaGenerated, 0);

        Assert.Empty(session.Tick(0));
        session.Handle(Click(session, 0, 230, 200), 0);
        Assert.Contains(InstanceProtocolPoe2.ChangeArea(Clearfell), session.Tick(3));
        Assert.Same(exit, session.LeavingBy);
    }

    [Fact]
    public void A_click_on_an_exit_changes_area_once_and_waits_for_the_client()
    {
        var exit = new AreaTransitionObjectPoe2(220, 200, Clearfell);
        var session = Session(exit);
        session.Handle(AreaGenerated, 0);

        session.Handle(WalkEast, 0);
        Assert.Empty(session.Tick(2));                       // on the exit's own cell: being there takes nothing
        session.Handle(Stop, 2);
        Assert.Empty(session.Tick(2.1));
        session.Handle(Click(session, 0, 220, 200), 2.2);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(Clearfell)], session.Tick(2.3));
        Assert.Same(exit, session.LeavingBy);
        Assert.Empty(session.Tick(2.4));
        Assert.False(session.LeaveAcknowledged);

        session.Handle(Convert.FromHexString("035500"), 3);

        Assert.True(session.LeaveAcknowledged);
    }

    [Fact]
    public void The_server_can_send_the_player_to_an_area_once_it_is_in_the_world()
    {
        var session = Session();
        Assert.Null(session.LeaveFor(Clearfell));            // not in the world yet
        Assert.Null(session.ClientAreaHashes);

        session.Handle(AreaGenerated, 0);

        Assert.Equal((0x3533F5D5u, 0x3A64F181u), session.ClientAreaHashes);
        Assert.False(session.Leaving.IsCompleted);
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(Clearfell), session.LeaveFor(Clearfell));
        Assert.True(session.Leaving.IsCompleted);            // the Gateway's read loop wakes for it
        Assert.Equal(Clearfell, session.LeavingTo);
        Assert.Null(session.LeavingBy);
        Assert.False(session.LeavingAtWaypoint);
        Assert.Null(session.LeaveFor(Town));                 // already leaving
        Assert.Empty(session.Tick(1));
    }

    static readonly byte[] WalkWest = Convert.FromHexString("006300" + "BF4C" + "00000000");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_deliberate_first_click_after_waiting_can_use_the_nearby_return_exit(bool waitForClient)
    {
        var session = Session(new AreaTransitionObjectPoe2(208, 200, Town));
        session.WaitForClient = waitForClient;
        session.Handle(AreaGenerated, 10);
        if (waitForClient) session.Handle(Convert.FromHexString("022100"), 12);
        Assert.Empty(session.Tick(13));
        session.Handle(WalkEast, 13);
        Assert.Empty(session.Tick(13.3));                                           // exits are taken by a click only
        session.Handle(Stop, 13.3);
        session.Handle(Click(session, 0, 208, 200), 13.4);
        Assert.Contains(InstanceProtocolPoe2.ChangeArea(Town), session.Tick(13.5));
    }

    [Fact]
    public void Loading_time_and_a_brief_input_gap_do_not_rearm_a_return_exit()
    {
        var session = Session(new AreaTransitionObjectPoe2(208, 200, Town));
        session.WaitForClient = true;
        session.Handle(AreaGenerated, 0);
        Assert.Empty(session.Tick(10));
        session.Handle(Convert.FromHexString("022100"), 10);
        Assert.Empty(session.Tick(10.1));
        session.Handle(WalkEast, 10.1);
        Assert.Empty(session.Tick(10.8));
        Assert.Null(session.LeavingTo);
    }

    /// <summary>The stick is still held from the way in: the exit back, 8 cells away, does not take the player.</summary>
    [Fact]
    public void A_walk_held_from_the_arrival_does_not_take_the_exit_beside_it()
    {
        var session = Session(new AreaTransitionObjectPoe2(208, 200, Town));
        session.Handle(AreaGenerated, 0);
        session.Handle(WalkEast, 0);
        for (double t = 0; t < 0.8; t += 0.033) Assert.Empty(session.Tick(t));      // up to the exit itself
        session.Handle(Stop, 0.8);
        Assert.Empty(session.Tick(0.9));                                            // standing in it
        session.Handle(Click(session, 0, 208, 200), 1);
        Assert.Contains(InstanceProtocolPoe2.ChangeArea(Town), session.Tick(1.1));  // and on purpose
    }

    /// <summary>Stopped within reach of the exit, the player leaves it: it is not taken, however it goes away.</summary>
    [Theory]
    [InlineData(0.4)]                                                               // (204, 200)
    [InlineData(0.8)]                                                               // at the exit itself
    [InlineData(0.9)]                                                               // and behind it
    public void Who_stood_in_reach_of_the_exit_can_walk_away_from_it(double stopped)
    {
        var session = Session(new AreaTransitionObjectPoe2(208, 200, Town));
        session.Handle(AreaGenerated, 0);
        session.Handle(WalkEast, 0);
        Assert.Empty(session.Tick(0));
        Assert.Empty(session.Tick(stopped));
        session.Handle(Stop, stopped);
        Assert.Empty(session.Tick(1));
        session.Handle(WalkWest, 1.1);
        for (double t = 1.1; t < 2.5; t += 0.033) Assert.Empty(session.Tick(t));
    }

    [Fact]
    public void An_exit_beside_the_arrival_is_not_taken_by_walking_back_to_it_but_by_a_click()
    {
        var session = Session(new AreaTransitionObjectPoe2(208, 200, Town));
        session.Handle(AreaGenerated, 0);
        session.Handle(WalkWest, 0);
        Assert.Empty(session.Tick(0.6));                                            // (194, 200), 14 cells away
        session.Handle(WalkEast, 0.6);
        Assert.Empty(session.Tick(1.7));
        session.Handle(Stop, 1.7);
        session.Handle(Click(session, 0, 208, 200), 1.8);
        Assert.Contains(InstanceProtocolPoe2.ChangeArea(Town), session.Tick(3));
    }

    [Fact]
    public void Walking_past_exits_takes_none_of_them()
    {
        var session = Session(new AreaTransitionObjectPoe2(196, 200, Town), new AreaTransitionObjectPoe2(220, 200, Clearfell));
        session.Handle(AreaGenerated, 0);

        session.Handle(WalkEast, 0);
        for (int i = 0; i <= 50; i++) Assert.Empty(session.Tick(i * 0.1));

        Assert.Null(session.LeavingTo);
        Assert.True(session.Walk.Cell(5).X > 226);
    }

    [Fact]
    public void An_exit_a_quest_flag_opens_is_there_once_the_flag_is()
    {
        // The Jungle Ruins' way to the Waterways (WaterwaysTransition: serialisation_start_flag G3_2_2EntranceOpened).
        const string flag = "G3_2_2EntranceOpened";
        var exit = new AreaTransitionObjectPoe2(220, 200, Clearfell, OpenFlag: flag);
        var session = Session(exit);
        byte[] created = InstanceProtocolPoe2.CreateObject(session.ExitId(0),
            InstanceEntities.ObjectTypeHash(AreaTransitionObjectPoe2.MetadataPath), exit.Blob());

        Assert.DoesNotContain(created, session.Handle(AreaGenerated, 0));
        session.Handle(WalkEast, 0);
        Assert.Empty(session.Tick(1.5));
        session.Handle(Click(session, 0, 220, 200), 1.5);    // closed: there is nothing to click
        Assert.DoesNotContain(InstanceProtocolPoe2.ChangeArea(Clearfell), session.Tick(1.55));
        Assert.Null(session.LeavingBy);
        session.Handle(Stop, 1.5);

        Assert.Contains(created, session.BossQuestFlags([flag]));
        session.Handle(Click(session, 0, 220, 200), 1.6);
        Assert.Contains(InstanceProtocolPoe2.ChangeArea(Clearfell), session.Tick(1.7));
    }

    // WORLD-18: waiting beside a return gate and issuing a direction into blocked terrain produces zero displacement,
    // does not arm or trigger the gate, and leaves one deliberate click working identically to a stationary control.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blocked_direction_beside_return_gate_produces_no_displacement_or_arming_and_deliberate_click_still_works(bool waitForClient)
    {
        var exit = new AreaTransitionObjectPoe2(208, 200, Town);
        var blocked = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10,
            exits: [exit], walkable: (x, _) => x >= 200)
        { WaitForClient = waitForClient };
        blocked.Handle(AreaGenerated, 10);
        if (waitForClient) blocked.Handle(Convert.FromHexString("022100"), 12);
        Assert.Empty(blocked.Tick(13));

        // Direction into blocked terrain west of (200, 200): zero displacement and no area change.
        blocked.Handle(WalkWest, 13);
        Assert.Empty(blocked.Tick(13.5));
        Assert.Equal((200, 200), blocked.Walk.Cell(13.5));
        Assert.Null(blocked.LeavingTo);

        // Walking east across the return gate does not arm or trigger it.
        blocked.Handle(WalkEast, 13.5);
        for (double t = 13.6; t <= 14.5; t += 0.1) Assert.Empty(blocked.Tick(t));
        Assert.True(blocked.Walk.Cell(14.5).X >= 208);
        Assert.Null(blocked.LeavingTo);

        // Deliberate click takes the return gate once.
        blocked.Handle(Stop, 14.5);
        blocked.Handle(Click(blocked, 0, 208, 200), 14.6);
        var blockedChanges = blocked.Tick(15.0).Where(m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1).ToList();
        Assert.Single(blockedChanges);
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(Town), blockedChanges[0]);
        Assert.Same(exit, blocked.LeavingBy);

        // Stationary control: waits without blocked move, walks across, then clicks -> identical single transfer.
        var controlExit = new AreaTransitionObjectPoe2(208, 200, Town);
        var control = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10,
            exits: [controlExit], walkable: (x, _) => x >= 200)
        { WaitForClient = waitForClient };
        control.Handle(AreaGenerated, 10);
        if (waitForClient) control.Handle(Convert.FromHexString("022100"), 12);
        Assert.Empty(control.Tick(13.5));
        Assert.Equal((200, 200), control.Walk.Cell(13.5));
        control.Handle(WalkEast, 13.5);
        for (double t = 13.6; t <= 14.5; t += 0.1) Assert.Empty(control.Tick(t));
        Assert.Null(control.LeavingTo);
        control.Handle(Stop, 14.5);
        control.Handle(Click(control, 0, 208, 200), 14.6);
        var controlChanges = control.Tick(15.0).Where(m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1).ToList();
        Assert.Single(controlChanges);
        Assert.Equal(blockedChanges[0], controlChanges[0]);
        Assert.Same(controlExit, control.LeavingBy);
    }

    // WORLD-17: adjacent exits reached within one long movement update vs shorter steps, in both object orders.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Adjacent_exits_in_one_long_step_take_only_the_clicked_exit_in_both_orders(bool reverseOrder, bool shortSteps, bool clickFar)
    {
        var near = new AreaTransitionObjectPoe2(218, 200, Clearfell);
        var far = new AreaTransitionObjectPoe2(224, 200, Town);
        AreaTransitionObjectPoe2[] exits = reverseOrder ? [far, near] : [near, far];
        int nearIndex = reverseOrder ? 1 : 0, farIndex = reverseOrder ? 0 : 1;

        // Crossing both exits in one long movement step without clicking takes neither.
        var walkOnly = Session(exits);
        walkOnly.Handle(AreaGenerated, 0);
        walkOnly.Handle(WalkEast, 0);
        int walkChanges = walkOnly.Tick(3.5).Count(m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1);
        Assert.Equal(0, walkChanges);
        Assert.Null(walkOnly.LeavingTo);

        // Clicking one of the two adjacent exits takes only that exit in both object orders and both step granularities.
        var session = Session(exits);
        session.Handle(AreaGenerated, 0);
        int targetIndex = clickFar ? farIndex : nearIndex;
        var target = exits[targetIndex];
        session.Handle(Click(session, targetIndex, target.GridX, target.GridY), 0);

        var changes = new List<byte[]>();
        if (shortSteps)
        {
            for (int step = 1; step <= 35; step++)
                changes.AddRange(session.Tick(step * 0.1).Where(m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1));
        }
        else
        {
            changes.AddRange(session.Tick(3.5).Where(m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1));
        }

        Assert.Single(changes);
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(clickFar ? Town : Clearfell), changes[0]);
        Assert.Same(target, session.LeavingBy);
        // Subsequent ticks and clicks after the accepted transfer produce no second area change.
        int otherIndex = clickFar ? nearIndex : farIndex;
        var other = exits[otherIndex];
        session.Handle(Click(session, otherIndex, other.GridX, other.GridY), 3.6);
        Assert.DoesNotContain(session.Tick(4.0), m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1);
    }

    // WORLD-17: clicking the first adjacent exit then switching to the second before arrival produces at most one transfer.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Switching_click_between_adjacent_exits_before_arrival_transfers_once(bool reverseOrder)
    {
        var near = new AreaTransitionObjectPoe2(250, 200, Clearfell);
        var far = new AreaTransitionObjectPoe2(256, 200, Town);
        AreaTransitionObjectPoe2[] exits = reverseOrder ? [far, near] : [near, far];
        int nearIndex = reverseOrder ? 1 : 0, farIndex = reverseOrder ? 0 : 1;

        var session = Session(exits);
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(session, nearIndex, near.GridX, near.GridY), 0);
        Assert.Empty(session.Tick(0.5));
        session.Handle(Click(session, farIndex, far.GridX, far.GridY), 0.5);

        var changes = session.Tick(6.0).Where(m => m.Length >= 2 && m[0] == 0x02 && m[1] == 0xF1).ToList();
        Assert.Single(changes);
        Assert.Equal(InstanceProtocolPoe2.ChangeArea(Town), changes[0]);
        Assert.Same(far, session.LeavingBy);
    }
}
