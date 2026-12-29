using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The client messages wave 87 found in the live logs (PORTING-POE2.md, wave 87): their framing, and the
/// handlers for the re-aims, the error reports, Exit to Character Selection, the sprint option, the stash tabs' order and
/// the flasks' refill in town.</summary>
public class ClientMessagesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    static IReadOnlyList<string> SplitWire(string hex, out int rest) =>
        [.. InstanceSessionPoe2.Split(Convert.FromHexString(hex), out rest, Poe2WireIds.Client).Select(Convert.ToHexString)];

    // The player at (200, 200), one zombie (life 20) at (210, 200), id 0x1001.
    static InstanceSessionPoe2 InWorld(int monsterLife = 20)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, (uint)monsterLife, MonsterObjectPoe2.BaseComponents));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(1));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    // ---- Framing: live reads that used to stop the split ----

    [Fact]
    public void The_entry_read_is_split_past_the_sprint_option_into_both_channel_joins()
    {
        // Live 2026-11-29 on entering: 0xbc, the sprint option 0x2e8, the global and the trade channel joins (0x14c).
        var messages = SplitWire("00C9000100" + "03090000" + "015E00FFFF000100" + "015E00FFFF010100", out int rest);

        Assert.Equal(["00BC000100", "02E80000", "014C00FFFF000100", "014C00FFFF010100"], messages);
        Assert.Equal(25, rest);
    }

    [Fact]
    public void The_tutorial_done_after_the_hint_panel_message_is_no_longer_dropped()
    {
        // Live 2026-11-29: code 0x351 around the tutorial's 0x23d, in one read.
        var messages = SplitWire("038100" + "02590002" + "038100", out _);

        Assert.Equal(["035100", "023D0002", "035100"], messages);
    }

    [Fact]
    public void The_stash_tab_order_is_framed_by_its_count_and_read()
    {
        const string live = "00EC00000700000001000500020001000300060004000200050007000600030007", wire = "00FA";
        var messages = SplitWire(wire + live[4..] + "038700", out _);

        Assert.Equal([live, "035700"], messages);
        var order = Poe2ClientMessages.ReadStashTabOrder(Convert.FromHexString(live));
        Assert.Equal((byte)0, order!.Value.Kind);
        Assert.Equal([(0, 1), (5, 2), (1, 3), (6, 4), (2, 5), (7, 6), (3, 7)],
            order.Value.Order.Select(o => ((int)o.Tab, (int)o.Position)));
        // Cut off before its pairs: wait for the rest.
        Assert.Empty(SplitWire(wire + live[4..20], out int rest));
        Assert.Equal(0, rest);
    }

    [Theory]
    [InlineData("00620001", 4)]               // live: modes 0 and 1
    [InlineData("0062000300000007", 8)]       // mode 3: one u32
    [InlineData("006200020000000100000002", 12)]   // mode 2: two u32
    public void The_input_mode_length_follows_its_mode(string hex, int length)
    {
        Assert.Equal(length, Poe2ClientMessages.Length(Convert.FromHexString(hex)));
        Assert.Equal([hex], SplitWire("006D" + hex[4..], out _));
    }

    [Fact]
    public void The_target_lock_carries_its_object_unless_flag_bit_0_is_set()
    {
        Assert.Equal(["0178000200000000", "01AC00"], SplitWire("018A000200000000" + "01BE00", out _));   // live, after a resurrect
        Assert.Equal(["0178000F", "01AC00"], SplitWire("018A000F" + "01BE00", out _));                  // the death screen's
    }

    [Fact]
    public void A_client_error_report_is_framed_by_its_text_length()
    {
        // Live 2026-11-29 (gateway-armourok.log): "Buffer Underflow".
        var messages = SplitWire("034C00001042756666657220556E646572666C6F77" + "002100ABA73B2B", out _);

        Assert.Equal(2, messages.Count);
        Assert.Equal("Buffer Underflow", Poe2ClientMessages.ReadClientError(Convert.FromHexString(messages[0])));
    }

    [Fact]
    public void A_friend_answer_is_measured_by_its_wide_string()
    {
        // u8 route, wstr "Bob" (3 one-byte characters), u8, u8; then a 0x1ac.
        var messages = SplitWire("00A900" + "0003426F62" + "0100" + "01BE00", out _);

        Assert.Equal(["009D000003426F620100", "01AC00"], messages);
        Assert.Equal("Bob", Poe2ClientMessages.ReadFriendAnswer(Convert.FromHexString(messages[0])));
    }

    [Fact]
    public void Every_framed_message_gets_no_answer_or_its_own()
    {
        var session = InWorld();
        foreach (var hex in new[] { "014C00FFFF000100", "035100", "015B00", "02E80000", "031C0001", "0062000300000007", "0178000F",
            "020B0000000001", "020D0000000002", "02110000000003", "0200000003426F620100" })
            Assert.Empty(session.Handle(Convert.FromHexString(hex), 1));
    }

    // ---- Handlers ----

    [Fact]
    public void A_client_error_report_is_kept_and_logged()
    {
        var session = InWorld();
        var logged = new List<string>();
        session.ClientErrorLog = logged.Add;

        Assert.Empty(session.Handle(Convert.FromHexString("031E00001042756666657220556E646572666C6F77"), 1));

        Assert.Equal(["Buffer Underflow"], logged);
        Assert.Equal(["Buffer Underflow"], session.ClientErrors);
    }

    [Fact]
    public void Exit_to_character_selection_asks_the_gateway_to_close_the_connection()
    {
        var session = InWorld();
        Assert.False(session.ExitRequested);

        Assert.Empty(session.Handle(Convert.FromHexString("017300"), 1));

        Assert.True(session.ExitRequested);
    }

    [Fact]
    public void A_held_use_re_aimed_onto_a_monster_swings_at_it()
    {
        var session = InWorld();
        // A held punch at the ground two cells east (it swings there), then the cursor goes onto the zombie (0x1aa, live
        // layout): the next swings are at the zombie, which the server walks up to and hits.
        session.Handle(Convert.FromHexString("01A500" + "00000102" + "0400FF00" + "00000002" + "00000000"), 0);
        Assert.Empty(session.Handle(Convert.FromHexString("01AA00" + "00001001" + "00000102"), 0.1));

        var sent = Enumerable.Range(1, 60).SelectMany(i => session.Tick(i * 0.05)).ToList();

        Assert.Contains(sent, m => Convert.ToHexString(m).StartsWith("01CD00001000", StringComparison.Ordinal));   // an action hit
        Assert.True(session.MonsterLife(0) < 20, "the zombie took no hit");
    }

    [Fact]
    public void A_re_aim_onto_an_object_that_is_not_a_live_monster_changes_nothing()
    {
        var session = InWorld();
        session.Handle(Convert.FromHexString("01A500" + "00000102" + "0400FF00" + "00000002" + "00000000"), 0);
        session.Handle(Convert.FromHexString("01AA00" + "00002000" + "00000102"), 0.1);    // no such object

        Enumerable.Range(1, 60).SelectMany(i => session.Tick(i * 0.05)).ToList();

        Assert.Equal(20, session.MonsterLife(0));
    }

    [Fact]
    public void An_absolute_re_aim_is_the_relative_one_from_the_player()
    {
        var aim = Poe2ClientMessages.ReadAimAbsolute(Convert.FromHexString("01A900" + "000000D2" + "000000C5" + "00000102"));
        Assert.Equal((210, 197, 0x102u), aim);

        var relative = Poe2ClientMessages.RelativeAim(aim!.Value, (200, 200));

        Assert.Equal("01A800" + "0000000A" + "FFFFFFFD" + "00000102", Convert.ToHexString(relative));
        Assert.Equal((0x102u, 10, -3), InstanceSkillsPoe2.ReadAim(relative));
    }

    [Fact]
    public void A_held_use_re_aimed_at_an_absolute_cell_swings_there_next()
    {
        var session = InWorld();
        session.Handle(Convert.FromHexString("01A500" + "00000102" + "0400FF00" + "00000002" + "00000000"), 0);
        // The cursor to the absolute cell (200, 203): three cells south of the player.
        session.Handle(Convert.FromHexString("01A900" + "000000C8" + "000000CB" + "00000102"), 0.1);

        var starts = Enumerable.Range(1, 20).SelectMany(i => session.Tick(i * 0.05))
            .Where(m => m[0] == 0x01 && m[1] == 0xc8).ToList();

        var (x, y) = session.Walk.Cell(1);
        Assert.Contains(InstanceSkillsPoe2.ActionStarted(0x1000, x, y, x, y + 3, 0x102, 0x8400, sequence: 0x8002), starts);
    }

    static readonly byte[] DodgeUse = Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8");
    static readonly byte[] DodgeReleased = Convert.FromHexString("01AD000000010300");
    static readonly byte[] East = Convert.FromHexString("00630080B400000000");

    [Fact]
    public void With_the_sprint_option_on_letting_the_dodge_key_go_keeps_the_sprint_while_walking()
    {
        var session = InWorld();
        session.Handle(Convert.FromHexString("02E80001"), 0);
        Assert.True(session.SprintContinuesWithMove);
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.6);
        Assert.True(session.Sprinting);

        session.Handle(DodgeReleased, 1);

        Assert.True(session.Sprinting);
        // The stop still ends it.
        session.Handle(Convert.FromHexString("0063000000000000"), 1.5);
        Assert.False(session.Sprinting);
    }

    [Fact]
    public void With_the_sprint_option_off_letting_the_dodge_key_go_ends_the_sprint()
    {
        var session = InWorld();
        session.Handle(Convert.FromHexString("02E80000"), 0);
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.6);

        session.Handle(DodgeReleased, 1);

        Assert.False(session.Sprinting);
    }

    [Fact]
    public void The_personal_stash_tabs_order_is_kept()
    {
        var session = InWorld();

        session.Handle(Convert.FromHexString("00EC0000020000000300030000"), 1);

        Assert.Equal(new Dictionary<ushort, ushort> { [0] = 3, [3] = 0 }, session.StashTabPositions);
    }

    // ---- Flasks in town ----

    static readonly Poe2Items.ItemType LifeFlask = new(Poe2Items.LesserLifeFlask, 2623, "Lesser Life Flask", 2593649162, 1, 2, 1, 36521,
        ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: new(1, 50, 0, 30, 60, 10));
    static readonly Poe2Items.ItemType ManaFlask = new(Poe2Items.LesserManaFlask, 2632, "Lesser Mana Flask", 2132925928, 1, 2, 1, 36530,
        ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: new(2, 0, 50, 20, 60, 10));

    static InstanceSessionPoe2 WithFlasks(bool town, bool townRefill = false)
    {
        var types = new Dictionary<string, Poe2Items.ItemType> { [LifeFlask.Id] = LifeFlask, [ManaFlask.Id] = ManaFlask };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, Skills: WarriorSkills),
            itemTypes: types, startingFlasks: true, area: new Poe2Areas.Area(town ? "G1_town" : "G1_2", 1, 1, [], Town: town))
            { TownRefill = townRefill };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void With_town_refill_on_a_used_flask_gets_its_charges_back_in_town()
    {
        var session = WithFlasks(town: true, townRefill: true);
        var flask = session.Flasks.Single(f => f.X == 0);
        session.Handle(Convert.FromHexString("008C0000000000"), 1);
        Assert.Equal(50, session.Flasks.Single(f => f.X == 0).Item.Charges);

        var refill = session.Tick(1.1);

        Assert.Contains(refill, m => m[0] == 0x00 && m[1] == 0xde);
        Assert.Equal(flask.Item.Charges, session.Flasks.Single(f => f.X == 0).Item.Charges);
    }

    // By default the town does not refill: the client data names the well (ClientStrings 7528, 888, 889).
    [Fact]
    public void In_town_a_used_flask_keeps_its_spent_charges_until_the_well()
    {
        var session = WithFlasks(town: true);
        session.Handle(Convert.FromHexString("008C0000000000"), 1);

        Assert.DoesNotContain(session.Tick(1.1), m => m[0] == 0x00 && m[1] == 0xde);
        Assert.Equal(50, session.Flasks.Single(f => f.X == 0).Item.Charges);
    }

    [Fact]
    public void Out_of_town_a_used_flask_keeps_its_spent_charges()
    {
        var session = WithFlasks(town: false);
        session.Handle(Convert.FromHexString("008C0000000000"), 1);

        session.Tick(1.1);

        Assert.Equal(50, session.Flasks.Single(f => f.X == 0).Item.Charges);
    }

    [Fact]
    public void After_the_player_moved_an_absolute_and_a_relative_re_aim_swing_at_the_same_cell()
    {
        (List<string> Starts, (int X, int Y) At) Play(bool absolute)
        {
            var session = InWorld();
            session.Handle(Convert.FromHexString("01A500" + "00000102" + "0400FF00" + "00000002" + "00000000"), 0);
            session.Handle(Convert.FromHexString("00630080B400000000"), 0.1);          // east
            for (int i = 3; i <= 26; i++) session.Tick(i * 0.05);                       // she walks on between the swings
            session.Handle(Convert.FromHexString("0063000000000000"), 1.32);
            var from = session.Walk.Cell(1.35);
            session.Handle(Convert.FromHexString(absolute ? "01A900" + from.X.ToString("X8") + (from.Y + 3).ToString("X8") + "00000102"
                : "01A800" + "00000000" + "00000003" + "00000102"), 1.35);
            var starts = Enumerable.Range(1, 20).SelectMany(i => session.Tick(1.35 + i * 0.05)).Where(m => m[0] == 0x01 && m[1] == 0xc8).Select(Convert.ToHexString).ToList();
            return (starts, from);
        }
        var (absolute, at) = Play(true);
        var (relative, same) = Play(false);
        Assert.Equal(at, same);
        Assert.NotEqual((200, 200), at);
        Assert.NotEmpty(absolute);
        Assert.Equal(relative, absolute);
        // At the cell three south of where she stands now, not of where the hold began.
        Assert.All(absolute, m => Assert.Contains($"80{at.X:X2}80{at.Y + 3:X2}", m));
    }

    [Fact]
    public void A_re_aim_onto_a_monster_that_is_dead_does_not_pull_the_next_swing_and_the_next_live_one_does()
    {
        Poe2Monster Zombie(int x, int y) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2, new MonsterObjectPoe2(x, y, 20, MonsterObjectPoe2.BaseComponents));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills), monsters: [Zombie(203, 200), Zombie(200, 204)], random: new Random(1));
        session.Handle(AreaGenerated, 0);
        session.Handle(Convert.FromHexString("01A500" + "00000102" + "0400FF00" + "FFFFFFFE" + "00000000"), 0);     // held at the ground, west
        session.KillMonster(0, 0.05);
        Assert.Empty(session.Handle(Convert.FromHexString("01AA00" + session.MonsterId(0).ToString("X8") + "00000102"), 0.1));
        var first = Enumerable.Range(1, 40).SelectMany(i => session.Tick(0.1 + i * 0.05)).Where(m => m[0] == 0x01 && m[1] == 0xc8).ToList();
        Assert.NotEmpty(first);
        Assert.DoesNotContain(first, m => Convert.ToHexString(m).Contains(session.MonsterId(0).ToString("X8")));
        Assert.Equal((0, 20), (session.MonsterLife(0), session.MonsterLife(1)));
        Assert.Empty(session.Handle(Convert.FromHexString("01AA00" + session.MonsterId(1).ToString("X8") + "00000102"), 2.2));
        for (int i = 1; i <= 60; i++) session.Tick(2.2 + i * 0.05);
        Assert.True(session.MonsterLife(1) < 20);
        Assert.Equal(0, session.MonsterLife(0));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void The_sprint_option_changed_during_a_roll_counts_as_if_it_had_been_set_before(bool before, bool during)
    {
        (bool, double, (int, int), bool, bool, double) Play(bool first)
        {
            var session = InWorld();
            session.Handle([0x02, 0xe8, 0x00, (byte)(first ? 1 : 0)], 0);
            session.Handle(East, 0);
            session.Handle(DodgeUse, 0);
            session.Tick(0.2);
            session.Handle([0x02, 0xe8, 0x00, (byte)(during ? 1 : 0)], 0.3);      // the key is still held
            session.Tick(0.6);
            Assert.True(session.Sprinting);
            session.Handle(DodgeReleased, 1);
            var (sprints, speed) = (session.Sprinting, session.Walk.Speed);
            for (double t = 1; t <= 2; t += 0.05) session.Tick(t);
            var at = session.Walk.Cell(2);
            session.Handle(DodgeUse, 2.1);                                          // a fresh roll
            for (double t = 2.1; t <= 2.8; t += 0.05) session.Tick(t);
            bool again = session.Sprinting;
            session.Handle(DodgeReleased, 2.9);
            return (sprints, speed, at, again, session.Sprinting, session.Walk.Speed);
        }
        var changed = Play(before);
        Assert.Equal(Play(during), changed);
        Assert.Equal((during, true, during), (changed.Item1, changed.Item4, changed.Item5));
        Assert.Equal(during, changed.Item2 > DirectionWalk.DefaultSpeed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Town_refill_gives_a_flask_back_in_town_only_and_the_well_once(bool town)
    {
        var types = new Dictionary<string, Poe2Items.ItemType> { [LifeFlask.Id] = LifeFlask, [ManaFlask.Id] = ManaFlask };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, Skills: WarriorSkills),
            itemTypes: types, startingFlasks: true, area: new Poe2Areas.Area(town ? "G1_town" : "G1_2", 1, 1, [], Town: town),
            serverObjects: [new(ServerObjectPoe2.HealingWellPath, 203, 200, ["Positioned", "BaseEvents", "InteractionAction", "Animated", "MinimapIcon", "StateMachine"])])
            { TownRefill = true };
        session.Handle(AreaGenerated, 0);
        int Charges() => session.Flasks.Single(f => f.X == 0).Item.Charges;
        (int Used, int Later, int Told) Use(double t)
        {
            session.Handle(Convert.FromHexString("008C0000000000"), t);
            int used = Charges(), told = 0;
            for (int i = 1; i <= 20; i++) told += session.Tick(t + i * 0.1).Count(m => m[0] == 0x00 && m[1] == 0xde);
            return (used, Charges(), told);
        }
        Assert.Equal(60, Charges());
        Assert.Equal(town ? (50, 60, 1) : (50, 50, 0), Use(1));
        session.TownRefill = false;
        int now = Charges();
        Assert.Equal((now - 10, now - 10, 0), Use(4));
        uint well = session.ServerObjectId(0);
        var sent = session.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0402" + "FF" + "08" + well.ToString("X8") + "000000CB" + "000000C8"), 7).ToList();
        for (int i = 1; i <= 20; i++) sent.AddRange(session.Tick(7 + i * 0.1));
        Assert.Equal(60, Charges());
        Assert.Single(sent, m => m[0] == 0x00 && m[1] == 0xde);
    }
}
