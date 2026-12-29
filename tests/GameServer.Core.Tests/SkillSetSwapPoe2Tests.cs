using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A skill kept to a weapon set by its boxes "Used with weapon set N" swaps to it as it is used (InstanceSessionPoe2.SkillSets.cs):
/// the client sends the use alone.</summary>
[Collection(SharedState.Name)]
public class SkillSetSwapPoe2Tests
{
    static readonly uint Second = InstanceGemsPoe2.GemSkillId(1);

    static bool Has(IEnumerable<byte[]> sent, byte[] message) => sent.Any(m => m.SequenceEqual(message));

    static bool Starts(IEnumerable<byte[]> sent) => sent.Any(m => m.Length > 13 && m[0] == InstanceSkillsPoe2.ActionStartedId >> 8 && m[1] == (InstanceSkillsPoe2.ActionStartedId & 0xff));

    static SavedItem In(byte row, string type) => new(row + 1u, 0, 0, PresetWorldPoe2.Items[type].Hash, 1);

    // The boxes of a skill, bit n = set n.
    static void Boxes(InstanceSessionPoe2 s, uint skill, int sets) =>
        s.Handle(Convert.FromHexString($"006700{skill:X8}0000000000000000{sets:X2}000000" + new string('0', 96)), 0.2);

    static InstanceSessionPoe2 World(string[] gems, int level, (byte Row, string Type)[] items, int[]? nodes = null)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, nodes ?? [], 90, [.. gems.Select((g, k) => new SavedGem(Gem(g).Hash, level, k))],
            [Still(230, 200), Still(200, 230)], [.. items.Select(i => In(i.Row, i.Type))]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.Arrange("mana", 0.01, "on");
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        return s;
    }

    static string Bow => PlayerStatBenchPoe2.BaseOf(6);
    static (byte, string)[] TwoBows => [(Poe2Equipment.Weapon1Row, Bow), (Poe2Equipment.Weapon2Row, Bow)];

    static void With(bool on, Action test)
    {
        bool before = InstanceSessionPoe2.SkillSetSwap;
        InstanceSessionPoe2.SkillSetSwap = on;
        try { test(); }
        finally { InstanceSessionPoe2.SkillSetSwap = before; }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_skill_kept_to_the_other_set_swaps_to_it_before_its_action(int level)
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer", "LightningRodPlayer"], level, TwoBows);
            Boxes(s, Skill, 2);
            Boxes(s, Second, 1);
            var sent = s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1).ToList();
            Assert.Equal(1, s.WeaponSet);
            Assert.Equal(InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, 1), sent[0]);
            Assert.False(Has(sent, InstanceEquipmentPoe2.WeaponSetAnswered()));       // the answer to the client's own swap
            Assert.True(Starts(sent.Skip(1)));
            s.Handle(Release, 1.02);
            for (double t = 1.02; t < 4; t += 0.02) s.Tick(t);
            sent = [.. s.Handle(PresetWorldPoe2.UseAt(Second, 10, 0), 4)];
            Assert.Equal(0, s.WeaponSet);
            Assert.Equal(InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, 0), sent[0]);
        });
    }

    [Theory]
    [InlineData(3)]     // both
    [InlineData(1)]     // the one in hand
    public void A_skill_of_the_set_in_hand_stays_with_it(int boxes)
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer"], 20, TwoBows);
            Boxes(s, Skill, boxes);
            var sent = s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1).ToList();
            Assert.Equal(0, s.WeaponSet);
            Assert.True(Starts(sent));
        });
        With(false, () =>
        {
            var s = World(["LightningArrowPlayer"], 20, TwoBows);
            Boxes(s, Skill, 2);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1);
            Assert.Equal(0, s.WeaponSet);
        });
    }

    // Without a choice the set whose weapon the skill takes.
    [Fact]
    public void A_skill_the_hands_cannot_use_takes_the_set_that_can()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer"], 20, [(Poe2Equipment.Weapon1Row, PlayerStatBenchPoe2.BaseOf(5)), (Poe2Equipment.Weapon2Row, Bow)]);
            Assert.True(Starts(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1)));
            Assert.Equal(1, s.WeaponSet);
            // No set has a bow: nothing is swapped, and nothing used.
            var none = World(["LightningArrowPlayer"], 20, [(Poe2Equipment.Weapon1Row, PlayerStatBenchPoe2.BaseOf(5))]);
            Assert.False(Starts(none.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1)));
            Assert.Equal(0, none.WeaponSet);
        });
    }

    // A use that waits for the action in progress swaps when it starts.
    [Fact]
    public void A_waiting_use_swaps_when_it_starts()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer", "LightningRodPlayer"], 20, TwoBows);
            Boxes(s, Skill, 1);
            Boxes(s, Second, 2);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1);
            s.Handle(Release, 1.02);
            // Past the start of the clip's lock_cancelling window (196 of 583 ms) another skill waits (InstanceSessionPoe2.ActionQueue.cs).
            var shot = s.LastPlayerAction!.Value;
            double pressed = shot.Start + shot.Seconds * 0.7;
            Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(Second, 10, 0), pressed));
            Assert.Equal(Second, s.QueuedSkillId);
            Assert.Equal(0, s.WeaponSet);
            double? swapped = null, started = null;
            for (double t = pressed + 0.01; t < 3; t += 0.01)
            {
                var sent = s.Tick(t).ToList();
                if (Has(sent, InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, 1))) swapped ??= t;
                if (Starts(sent)) started ??= t;
            }
            Assert.NotNull(swapped);
            Assert.Equal(swapped, started);
        });
    }

    // Before that window the client's queue lets another skill cut the shot. One for the other set waits for the shot's end instead: the
    // client changes its set only between two actions (0x142216f30, 0x142217430).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_use_for_the_other_set_does_not_cut_the_action(bool held)
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer", "LightningRodPlayer"], 20, TwoBows);
            Boxes(s, Skill, 1);
            Boxes(s, Second, 2);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1);
            s.Handle(Release, 1.02);
            var shot = s.LastPlayerAction!.Value;
            Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(Second, 10, 0), 1.05));
            if (!held) s.Handle(Release, 1.1);
            Assert.Equal(Second, s.QueuedSkillId);
            List<double> swaps = [], starts = [];
            for (double t = 1.12; t < shot.Start + shot.Seconds * 3.5; t += 0.01)
            {
                var sent = s.Tick(t).ToList();
                if (Has(sent, InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, 1))) swaps.Add(t);
                if (Starts(sent)) starts.Add(t);
            }
            double swapped = Assert.Single(swaps);
            Assert.InRange(swapped, shot.Start + shot.Seconds + 0.01 - 1e-6, shot.Start + shot.Seconds + 0.02);      // the tick behind the one that covers its end
            Assert.Equal(swapped, starts[0]);
            Assert.Equal(held, starts.Count > 1);
        });
    }

    // As the Gateway runs it: the client's frame that brings the swap begins when its own action is over, and no later than it has to.
    [Fact]
    public void The_swap_goes_into_the_clients_frame_behind_the_actions_end()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer", "LightningRodPlayer"], 20, TwoBows);
            Boxes(s, Skill, 1);
            Boxes(s, Second, 2);
            var clock = new Poe2FrameClock(1);
            s.FramesReach = () => clock.WorldEnd;
            clock.Flush(1, s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1));
            clock.Flush(1.02, s.Handle(Release, 1.02));
            var shot = s.LastPlayerAction!.Value;
            clock.Flush(1.0205, s.Handle(PresetWorldPoe2.UseAt(Second, 10, 0), 1.0205));
            double beat = 1.033, ran = 0, end = shot.Start + shot.Seconds;
            double? begins = null;
            for (double t = 1.021; t < end + 0.5 && begins is null;)
            {
                double next = s.PlayerDueAt(t) is { } due && due > ran && due < beat ? Math.Max(due, t) : beat;
                var sent = next == beat ? s.Tick(next) : s.DueTick(next);
                if (Has(sent.ToList(), InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, 1))) begins = next == beat ? clock.WorldEnd : Math.Max(clock.WorldEnd, next - 0.002);
                if (next == beat) { clock.End(next); beat += 0.033; } else clock.Flush(next, sent);
                ran = t = next;
                t += 1e-5;
            }
            Assert.InRange(begins!.Value - end, -1e-6, 0.004);
        });
    }

    // Held, a skill goes on when the other set's has had its turn: its swing after that one's end, with the set in hand by then.
    [Fact]
    public void A_held_skill_swaps_back_only_after_the_other_ones_action()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer", "LightningRodPlayer"], 20, TwoBows);
            Boxes(s, Skill, 1);
            Boxes(s, Second, 2);
            var log = new List<(double T, int Set, bool Swap, bool Start)>();
            void Note(double t, IEnumerable<byte[]> sent)
            {
                var all = sent.ToList();
                log.Add((t, s.WeaponSet, Enumerable.Range(0, 2).Any(k => Has(all, InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, (byte)k))), Starts(all)));
            }
            Note(1, s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1));
            double end = 0;
            for (double t = 1.01; t < 8; t += 0.01)
            {
                double before = s.LastPlayerAction is { } a ? a.Start + a.Seconds : 0;
                if (Math.Abs(t - 2.2) < 0.005) Note(t, s.Handle(PresetWorldPoe2.UseAt(Second, 10, 0), t));
                if (Math.Abs(t - 3.2) < 0.005) Note(t, s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), t));
                Note(t, s.Tick(t));
                if (log[^1].Swap) Assert.True(t >= before, $"a swap at {t:0.00} in an action that ends at {before:0.00}");
                end = t;
            }
            Assert.Equal(2, log.Count(l => l.Swap));
            Assert.Equal(0, s.WeaponSet);
        });
    }

    // A use the server refuses does not swap either: the client would stand there with the other set and no action (live 2026-12-26).
    [Fact]
    public void A_refused_use_does_not_swap()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer"], 20, TwoBows);
            Boxes(s, Skill, 2);
            s.Arrange("mana", 0.3, "off");
            var mana = typeof(InstanceSessionPoe2).GetField("_playerMana", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            mana.SetValue(s, 0);
            var records = s.PlayerObject.Skills;
            Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1));
            Assert.Equal(0, s.WeaponSet);
            Assert.Equal(0x41, Record(s, Skill).Source);
            Assert.Equal(records!.Count, s.PlayerObject.Skills!.Count);
            mana.SetValue(s, 1000);
            Assert.True(Starts(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1.5)));
            Assert.Equal(1, s.WeaponSet);
        });
    }

    // A passive of a weapon set counts for the skills used with it alone: two of 10 % attack damage, on set II.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_passives_of_a_set_count_for_its_skills_only(int level)
    {
        if (!Ready) return;
        With(true, () =>
        {
            int[] nodes = [7251, 29270, Poe2Passives.EncodeWeaponSet(7251, 2), Poe2Passives.EncodeWeaponSet(29270, 2)];
            double Dealt(int boxes, bool passives)
            {
                var s = World(["LightningArrowPlayer"], level, TwoBows, passives ? nodes : []);
                // The bow alone deals under 20 points at level 20: whole points would hide what the passives add.
                s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1_000;
                Boxes(s, Skill, boxes);
                return Use(s, 1, 2.5, x: 30, monsters: 1).First().Life;
            }
            double plain = Dealt(2, false);
            Assert.InRange(Dealt(2, true) / plain, 1.18, 1.22);
            Assert.Equal(plain, Dealt(1, true));
        });
    }

    // The source byte of a skill's last record in these messages: 0x40 | the weapon set whose hands the client tests its weapon with.
    static GrantedSkillPoe2 Record(InstanceSessionPoe2 s, uint skill) => s.PlayerObject.Skills!.Single(k => k.Id == skill);

    // The client sends no use of a skill whose record's hands do not fit it: a bow's skill with a wand in hand, kept to the bow's set.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_record_of_a_skill_names_the_set_its_use_swaps_to(int level)
    {
        if (!Ready) return;
        (byte, string)[] worn = [(Poe2Equipment.Weapon1Row, PlayerStatBenchPoe2.BaseOf(Poe2Items.CrossbowWieldable)), (Poe2Equipment.Weapon2Row, Bow)];
        With(false, () =>
        {
            var s = World(["LightningArrowPlayer"], level, worn);
            Assert.Equal(0x40, Record(s, Skill).Source);
            Assert.False(Starts(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1)));
        });
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer"], level, worn);
            s.Arrange("mana", 0.02, "off");
            var held = Record(s, Skill);
            Assert.Equal(0x41, held.Source);
            Assert.True(Starts(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1)));
            Assert.Equal(1, s.WeaponSet);
            // With its set in hand it is the same record, the bow's values and all.
            Assert.Equal(0x41, Record(s, Skill).Source);
            string Text(IEnumerable<(uint, int)>? list) => string.Join(' ', (list ?? []).Order());
            Assert.Equal(Text(held.Stats), Text(Record(s, Skill).Stats));
            Assert.Equal(Text(held.Shown(0)), Text(Record(s, Skill).Shown(0)));
        });
    }

    // Kept to both sets, or to none (the client's boxes can be cleared), or for a weapon neither set holds: the record has the hands of the
    // moment, before and after the swap key, and no use swaps.
    [Theory]
    [InlineData(6, 6, 3, true)]
    [InlineData(6, 6, 7, true)]
    [InlineData(6, 6, 0, true)]
    [InlineData(18, 18, 3, false)]
    [InlineData(18, 18, 2, false)]
    public void A_skill_without_a_set_of_its_own_has_the_hands_of_the_moment(int main, int second, int boxes, bool plays)
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer"], 20, [(Poe2Equipment.Weapon1Row, PlayerStatBenchPoe2.BaseOf(main)), (Poe2Equipment.Weapon2Row, PlayerStatBenchPoe2.BaseOf(second))]);
            Boxes(s, Skill, boxes);
            Assert.Equal(0x40, Record(s, Skill).Source);
            Assert.Equal(plays, Starts(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1)));
            Assert.Equal(0, s.WeaponSet);
            s.Handle(Release, 1.02);
            for (double t = 1.02; t < 4; t += 0.02) s.Tick(t);
            s.Handle([0x00, 0xfe, 0x00, 0x01], 4);
            Assert.Equal(1, s.WeaponSet);
            Assert.Equal(0x41, Record(s, Skill).Source);
            Assert.Equal(plays, Starts(s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 4.1)));
            Assert.Equal(1, s.WeaponSet);
        });
    }

    // Its boxes changed, a skill's record goes out again, before its use.
    [Fact]
    public void The_boxes_send_the_record_of_the_other_set()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var s = World(["LightningArrowPlayer"], 20, TwoBows);
            Assert.Equal(0x40, Record(s, Skill).Source);
            byte[] boxes = Convert.FromHexString($"006700{Skill:X8}000000000000000002000000" + new string('0', 96));
            var sent = s.Handle(boxes, 0.2);
            Assert.Equal(0x41, Record(s, Skill).Source);
            Assert.True(Has(sent, InstanceGemsPoe2.ActorSkills(s.PlayerId, [Record(s, Skill)])));
            Assert.DoesNotContain(s.Handle(boxes, 0.3), m => m.SequenceEqual(InstanceGemsPoe2.ActorSkills(s.PlayerId, [Record(s, Skill)])));
        });
    }

    // The boxes are saved, and a character that comes back swaps by them.
    [Fact]
    public void The_choice_is_saved_and_counts_again()
    {
        if (!Ready) return;
        With(true, () =>
        {
            // Both are set as the Gateway makes the session.
            static void Set(InstanceSessionPoe2 s, string name, object value) => typeof(InstanceSessionPoe2).GetProperty(name)!.SetValue(s, value);
            IReadOnlyList<int> saved = [];
            var s = World(["LightningArrowPlayer"], 20, TwoBows);
            Set(s, nameof(s.OnSkillSwitches), (Action<IReadOnlyList<int>>)(made => saved = made));
            Boxes(s, Skill, 2);
            Assert.NotEmpty(saved);
            var again = World(["LightningArrowPlayer"], 20, TwoBows);
            Set(again, nameof(s.SkillSwitches), saved);
            again.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 1);
            Assert.Equal(1, again.WeaponSet);
        });
    }
}
