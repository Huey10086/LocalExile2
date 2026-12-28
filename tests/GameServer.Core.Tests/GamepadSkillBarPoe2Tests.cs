using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public class GamepadSkillBarPoe2Tests
{
    static readonly GrantedSkillPoe2[] Skills = [new(Poe2StartingSkills.PunchId, 0, 0), new(Poe2StartingSkills.WeaponAttackId, 440, 400)];

    static InstanceSessionPoe2 Session(List<int> saved, IEnumerable<int>? bar = null) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, Skills: Skills), skillSlots: bar,
            onSkillSlots: slots => { saved.Clear(); saved.AddRange(slots); }) { WaitForClient = false };

    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    // The skill on each slot of the last skill list sent, and the interact button.
    static (Dictionary<int, uint> Slots, byte? Interact) Bar(IEnumerable<byte[]> messages)
    {
        var slots = new Dictionary<int, uint>();
        byte? interact = null;
        foreach (var m in messages)
        {
            if (Id(m) == SetInteractButtonId) interact = m[3];
            if (Id(m) != InstanceProtocolPoe2.SkillListId) continue;
            for (int i = 0, at = 5; i < m[4]; i++, at += 64)
                for (int slot = 0; slot < 40; slot++)
                    if ((m[at + 5 + slot / 8] >> slot % 8 & 1) != 0) slots[slot] = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at));
        }
        return (slots, interact);
    }

    // Before 1.0.1 Punch is on the left button, slot 0, unless something else is (InstanceSessionPoe2.Equipment.cs, PutHandSkillOnBar).
    // Expected 1.0.1 defaults for a bare-handed player. Check the entire list including
    // unbound pad actions. Learning a gem later must leave existing bindings alone.
    internal const ulong PunchSlots = (1UL << 2) | (1UL << 14) | (1UL << 17);
    internal static byte[] UnarmedList(IEnumerable<uint> skills, bool moveBound = false)
    {
        var rows = skills.Select(id => (id, id != Poe2StartingSkills.PunchId ? 0UL : Poe2Build.Is101 ? PunchSlots : moveBound ? 0UL : 1UL)).ToList();
        rows.Add((0x20002909u, moveBound || Poe2Build.Is101 ? 1UL : 0UL));
        if (Poe2Build.Is101)
        {
            for (uint row = 2; row <= 27; row++)
            {
                if (row == 12) continue; // Interact has its own message.
                ulong mask = row switch
                {
                    2 => 1UL << 21, 3 => 1UL << 23, 4 => 1UL << 19, 5 => 1UL << 22, 6 => 1UL << 24, _ => 0
                };
                rows.Add((0x80080000u | row << 8, mask));
            }
        }
        return InstanceProtocolPoe2.SkillList([.. rows.OrderBy(row => row.Item1)]);
    }

    [Fact]
    public void A_new_character_can_attack_dodge_and_interact_with_a_gamepad()
    {
        var (slots, interact) = Bar(Session([]).EnterWorld());
        if (!Poe2Build.Is101) { Assert.Equal([(0, Poe2StartingSkills.WeaponAttackId)], slots.Select(s => (s.Key, s.Value))); Assert.Null(interact); return; }
        Assert.Equal(Poe2StartingSkills.WeaponAttackId, slots[2]);
        Assert.Equal(Poe2StartingSkills.WeaponAttackId, slots[FirstPadSlot + (int)PadButton.X]);
        Assert.Equal(0x80080400u, slots[FirstPadSlot + (int)PadButton.B]);
        Assert.Equal((byte)PadButton.A, interact);
    }

    [Fact]
    public void Existing_keyboard_bindings_survive_the_first_gamepad_login()
    {
        var saved = new List<int>();
        var session = Session(saved, [0x05000104]);
        var (slots, button) = Bar(session.Handle([0x00, 0x9a, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0));
        Assert.Equal(0x104u, slots[5]);
        Assert.DoesNotContain(2, slots.Keys);
        Assert.Empty(saved);
        if (Poe2Build.Is101)
        {
            Assert.Equal((byte)7, button);
            Assert.Equal(0x104u, slots[14]);
            Assert.Empty(session.Handle([0x00, 0x5d, 0, 24], 1));
            Assert.Empty(session.Handle([0x00, 0x5c, 0, 37, 0, 0, 1, 4], 2));
            Assert.Empty(saved);
            Assert.Single(session.Handle([0x00, 0x5d, 0, 6], 3));
            var restored = Bar(Session([], saved).EnterWorld());
            Assert.Equal((byte)6, restored.Interact);
            Assert.Equal(slots, restored.Slots);
        }
        else
        {
            Assert.Null(button);
            Assert.Single(slots);
            Assert.Empty(session.Handle([0x00, 0x5d, 0, 6], 1));
            Assert.Empty(saved);
        }
    }

    [Fact]
    public void A_keyboard_edit_preserves_the_saved_pad_action_across_profiles()
    {
        var saved = new List<int>();
        var session = Session(saved, [0x13fd0004, 0x3f000007]);
        session.Handle([0x00, 0x9a, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0);
        Assert.Single(session.Handle([0x00, 0x5c, 0, 5, 0, 0, 1, 4], 1));
        Assert.Equal([0x05000104, 0x13fd0004, 0x3f000007], saved);
        var (slots, interact) = Bar(Session([], saved).EnterWorld());
        Assert.Equal(0x104u, slots[5]);
        Assert.Equal(Poe2Build.Is101, slots.ContainsKey(19));
        Assert.Equal(Poe2Build.Is101 ? (byte)7 : (byte?)null, interact);
    }

    [Fact]
    public void A_changed_bar_is_saved_and_comes_back()
    {
        if (!Poe2Build.Is101) return;
        var saved = new List<int>();
        var session = Session(saved);
        session.EnterWorld();
        session.Handle([0x00, 0x9a, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0);
        Assert.Equal([0x00, 0x6a, 0, 5], Assert.Single(session.Handle([0x00, 0x5d, 0, 5], 0)));
        Assert.NotEmpty(session.Handle([0x00, 0x5c, 0, 20, 0x80, 0x08, 0x05, 0x00], 0));   // the map on A
        var (slots, interact) = Bar(Session([], saved).EnterWorld());
        Assert.Equal(PadActionId(PadAction.ToggleMap), slots[20]);
        Assert.Equal(InstanceSessionPoe2.ClickMoveSkill, slots[0]);
        Assert.Equal((byte)5, interact);
    }

    static byte[] Targeting(int value) => [0x00, 0x5e, 0, (byte)(value >> 8), (byte)value];

    static byte[][] TargetingSent(IEnumerable<byte[]> messages) => [.. messages.Where(m => Id(m) == GamepadTargetingId)];

    // Every option of the menu's two pages, and the button that turns targeting on.
    public static TheoryData<int> TargetingOptions() => [1, 1 << 4, 1 << 5, 1 << 6, 1 << 7, 1 << 12, 2 << 12, 3 << 12, 1 << 8, 1 << 9, 1 << 10, 1 << 11, 1 << 14, 2 << 14, 3 << 14, 0xfff1];

    [Theory]
    [MemberData(nameof(TargetingOptions))]
    public void A_gamepad_targeting_option_is_saved_and_comes_back(int value)
    {
        var saved = new List<int>();
        var session = Session(saved);
        Assert.Empty(TargetingSent(session.Handle(Generated, 0)));                      // none chosen: the client starts at 0 itself
        Assert.Empty(session.Handle(Targeting(value), 1));
        if (!Poe2Build.Is101) { Assert.Empty(saved); return; }
        Assert.Contains(0x3e000000 | value, saved);
        for (int entry = 0; entry < 2; entry++)                                          // the next area, and the character opened again
            Assert.Equal([Targeting(value)], TargetingSent(Session(saved, [.. saved]).Handle(Generated, 0)));
    }

    [Fact]
    public void Gamepad_targeting_leaves_the_bar_alone_and_can_be_turned_off_again()
    {
        if (!Poe2Build.Is101) return;
        var saved = new List<int>();
        var session = Session(saved);
        var before = Bar(session.Handle(Generated, 0));
        session.Handle(Targeting(0x1011), 1);
        session.Handle(Bind(5, 0x104), 2);                                                // a change of the bar keeps it
        Assert.Contains(0x3e001011, saved);
        var restored = Session(saved, [.. saved]);
        var (slots, interact) = Bar(restored.Handle(Generated, 0));
        Assert.Equal(new Dictionary<int, uint>(before.Slots) { [5] = 0x104 }.OrderBy(s => s.Key), slots.OrderBy(s => s.Key));
        Assert.Equal(before.Interact, interact);
        restored.Handle(Targeting(0), 1);
        Assert.Empty(TargetingSent(Session(saved, [.. saved]).Handle(Generated, 0)));
    }

    // The flags byte of a skill in the last skill list that has it: right behind the skill's id.
    static byte FlagsOf(IEnumerable<byte[]> messages, uint skill)
    {
        byte? flags = null;
        foreach (var m in messages.Where(m => Id(m) == InstanceProtocolPoe2.SkillListId))
            for (int i = 0, at = 5; i < m[4]; i++, at += 64)
                if (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at)) == skill) flags = m[at + 4];
        return flags!.Value;
    }

    // C→S 0x67: the skill's whole entry, with its flags, usable with every weapon set.
    static byte[] Configure(uint skill, byte flags) =>
        [0x00, 0x67, 0, (byte)(skill >> 24), (byte)(skill >> 16), (byte)(skill >> 8), (byte)skill, flags, .. new byte[7], 7, .. new byte[51]];

    [Theory]
    [InlineData(0x20)]
    [InlineData(0x80)]
    [InlineData(0xa0)]
    public void A_targeting_choice_for_one_skill_is_saved_and_comes_back(byte flags)
    {
        var saved = new List<int>();
        var session = Session(saved);
        Assert.Equal(0, FlagsOf(session.Handle(Generated, 0), Poe2StartingSkills.WeaponAttackId));
        session.Handle(Configure(Poe2StartingSkills.WeaponAttackId, flags), 1);
        if (!Poe2Build.Is101) { Assert.Empty(saved); return; }
        // A change of the bar sends the skill's entry again.
        Assert.Equal(flags, FlagsOf(session.Handle(Bind(5, Poe2StartingSkills.WeaponAttackId), 2), Poe2StartingSkills.WeaponAttackId));
        for (int entry = 0; entry < 2; entry++)
        {
            var entered = Session(saved, [.. saved]).Handle(Generated, 0);
            Assert.Equal(flags, FlagsOf(entered, Poe2StartingSkills.WeaponAttackId));
            Assert.Equal(0, FlagsOf(entered, Poe2StartingSkills.PunchId));
        }
        session.Handle(Configure(Poe2StartingSkills.WeaponAttackId, 0), 3);
        Assert.Equal(0, FlagsOf(Session(saved, [.. saved]).Handle(Generated, 0), Poe2StartingSkills.WeaponAttackId));
    }

    static readonly byte[] Generated = [0x00, 0x9a, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    static byte[] Bind(byte slot, uint skill) => [0x00, 0x5c, 0, slot, (byte)(skill >> 24), (byte)(skill >> 16), (byte)(skill >> 8), (byte)skill];

    [Fact]
    public void A_cleared_pad_action_stays_cleared_through_a_keyboard_edit_and_the_reload()
    {
        var saved = new List<int>();
        var session = Session(saved);
        var before = Bar(session.Handle(Generated, 0));
        byte roll = FirstPadSlot + (int)PadButton.B;
        Assert.Equal(0x80080400u, before.Slots[roll]);
        session.Handle(Bind(roll, 0), 1);
        session.Handle(Bind(5, 0x104), 2);
        var expected = new Dictionary<int, uint>(before.Slots) { [5] = 0x104 };
        expected.Remove(roll);
        for (int load = 0; load < 2; load++)
        {
            var (slots, interact) = Bar(Session(saved, [.. saved]).Handle(Generated, 0));
            Assert.Equal(expected.OrderBy(s => s.Key), slots.OrderBy(s => s.Key));
            Assert.Equal(before.Interact, interact);
        }
        Assert.Contains(roll, Bar(Session([]).Handle(Generated, 0)).Slots.Keys);        // the first login's bar has it
    }

    [Fact]
    public void One_action_on_an_empty_pad_slot_is_kept_once_and_leaves_the_defaults()
    {
        var saved = new List<int>();
        var session = Session(saved);
        var before = Bar(session.Handle(Generated, 0));
        byte empty = FirstPadSlot + (int)PadButton.Y;
        const uint action = 0x80080700;
        Assert.DoesNotContain(empty, before.Slots.Keys);
        Assert.DoesNotContain(action, before.Slots.Values);
        session.Handle(Bind(empty, action), 1);
        for (int entry = 0; entry < 2; entry++)                                          // the next area, and the character opened again
        {
            var (slots, interact) = Bar(Session(saved, [.. saved]).Handle(Generated, 0));
            Assert.Equal(new Dictionary<int, uint>(before.Slots) { [empty] = action }.OrderBy(s => s.Key), slots.OrderBy(s => s.Key));
            Assert.Equal(before.Interact, interact);
        }
    }
}
