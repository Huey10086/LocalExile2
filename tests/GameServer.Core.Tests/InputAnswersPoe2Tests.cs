using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the client is told of its own skill keys (InstanceSessionPoe2.InputAnswers.cs), the walk that goes by it, and the attacks
/// that wait for a young sprint. The numbers are recorded on the official server, 28 Dec, 1.0.1.</summary>
[Collection(SharedState.Name)]
public class InputAnswersPoe2Tests : SharedState
{
    const string Object = "00000000" + "00" + "0000";

    static int Code(byte[] m) => m[0] << 8 | m[1];
    static bool Is(byte[] m, InstanceSessionPoe2 s, int code) => m.Length > 6 && Code(m) == code && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId;
    static string Hex(byte[] m) => Convert.ToHexString(m);
    static byte[] Aim(uint skill, int x, int y) => Convert.FromHexString("01A800" + x.ToString("X8") + y.ToString("X8") + skill.ToString("X8"));
    static byte[] KeyUp(uint skill) => Convert.FromHexString("01AD00" + skill.ToString("X8") + "00");

    static (InstanceSessionPoe2 S, uint Arrow) Bow(params (int, int)[] monsters)
    {
        var s = PresetWorldPoe2.InWorld(1000, monsters);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
        return (s, PresetWorldPoe2.Skill("Lightning Arrow"));
    }

    static List<(double At, byte[] Message)> Ticks(InstanceSessionPoe2 s, double from, double to, double each = 0.01)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < to; t += each) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        return sent;
    }

    // As recorded: wire 01C0, a press at the ground with options 0 and one with 9 at an object.
    [Fact]
    public void The_confirmations_have_the_recorded_layout()
    {
        Assert.Equal("01AE" + "0000040C" + Object + "80400040" + "0408" + "FF" + "04" + "0000024C" + "00000284",
            Hex(InstanceInputAnswersPoe2.Used(0x40c, new(0x80400040, 0x408, 0xff, 0, null, 1, 1), 588, 644)));
        Assert.Equal("01AE" + "0000040C" + Object + "80400040" + "0488" + "FF" + "0D" + "000000D4" + "0000024C" + "00000284",
            Hex(InstanceInputAnswersPoe2.Used(0x40c, new(0x80400040, 0x488, 0xff, 9, 0xd4, 1, 1), 588, 644)));
        Assert.Equal("01AF" + "0000040C" + Object + "0000024C" + "00000284" + "80400040", Hex(InstanceInputAnswersPoe2.Aimed(0x40c, 0x80400040, 588, 644)));
        Assert.Equal("01B0" + "0000016C" + Object + "000000D4" + "00000203" + "0000039E" + "86000040", Hex(InstanceInputAnswersPoe2.Aimed(0x16c, 0x86000040, 515, 926, 0xd4)));
        Assert.Equal("01B1" + "0000040C" + Object, Hex(InstanceInputAnswersPoe2.LetGo(0x40c)));
        Assert.Equal("01B2" + "0000040C" + Object + "20002909" + "01", Hex(InstanceInputAnswersPoe2.LetGo(0x40c, 0x20002909, 1)));
    }

    [Fact]
    public void Every_press_aim_and_release_is_confirmed_in_the_recorded_order()
    {
        if (!Ready) return;
        var (s, arrow) = Bow((230, 200));
        var press = s.Answer(PresetWorldPoe2.UseAt(arrow, 15, -3), 1).ToList();
        Assert.Equal(press.Count - 1, press.FindIndex(m => Is(m, s, 0x1ae)));
        Assert.InRange(press.FindIndex(m => Is(m, s, 0x1c8)), 0, press.Count - 2);
        Assert.Equal(Hex(InstanceInputAnswersPoe2.Used(s.PlayerId, new(arrow, 0x400, 0xff, 0, null, 0, 0), 215, 197)), Hex(press[^1]));
        Assert.Equal(arrow, s.ToldHeldSkill);

        Assert.Equal(Hex(InstanceInputAnswersPoe2.Aimed(s.PlayerId, arrow, 210, 205)), Hex(s.Answer(Aim(arrow, 10, 5), 1.05)[0]));
        var onto = s.Answer(Convert.FromHexString("01AA00" + s.MonsterId(0).ToString("X8") + arrow.ToString("X8")), 1.1)[0];
        var at = s.MonsterCell(0, 1.1);
        Assert.Equal(Hex(InstanceInputAnswersPoe2.Aimed(s.PlayerId, arrow, at.X, at.Y, s.MonsterId(0))), Hex(onto));

        // A second press waits for the first one's end: no start, but confirmed.
        var waits = s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1.15);
        Assert.DoesNotContain(waits, m => Is(m, s, 0x1c8));
        Assert.Contains(waits, m => Is(m, s, 0x1ae));

        Assert.Equal(Hex(InstanceInputAnswersPoe2.LetGo(s.PlayerId)), Hex(s.Answer(Release, 1.2)[^1]));
        Assert.Null(s.ToldHeldSkill);
        // The session's own answers have none of it, nor has a session told not to.
        s.InputAnswers = false;
        Assert.DoesNotContain(s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 3), m => Code(m) is >= 0x1ae and <= 0x1b2);
    }

    // Option 2 lets the client drop its waiting action of the skill: the confirmation goes before the start (8 of 8), else behind it (2471 of 2471).
    [Fact]
    public void A_use_that_drops_the_waiting_one_is_confirmed_before_its_start()
    {
        if (!Ready) return;
        var (s, arrow) = Bow();
        byte[] use = PresetWorldPoe2.UseAt(arrow, 15, 0);
        use[10] = 2;
        var sent = s.Answer(use, 1).ToList();
        Assert.Equal(0, sent.FindIndex(m => Is(m, s, 0x1ae)));
        Assert.True(sent.FindIndex(m => Is(m, s, 0x1c8)) > 0);
    }

    [Fact]
    public void One_skills_key_let_go_is_confirmed_with_that_skill()
    {
        if (!Ready) return;
        var (s, arrow) = Bow();
        s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1);
        Assert.Contains(Hex(InstanceInputAnswersPoe2.LetGo(s.PlayerId, 0x20002909, 0)), s.Answer(KeyUp(0x20002909), 1.05).Select(Hex));
        Assert.Equal(arrow, s.ToldHeldSkill);       // another key's
        Assert.Contains(Hex(InstanceInputAnswersPoe2.LetGo(s.PlayerId, arrow, 0)), s.Answer(KeyUp(arrow), 1.1).Select(Hex));
        Assert.Null(s.ToldHeldSkill);
    }

    // Held, her walk stayed at 11.8 cells a second to the end of the arrow (frames 10 to 19); let go, it rose from frame 11 on, of 20.
    [Fact]
    public void The_walk_stays_slow_to_the_attacks_end_while_the_key_is_held()
    {
        if (!Ready) return;
        double[] Shares(double? letGo, bool told = true)
        {
            var (s, arrow) = Bow();
            s.InputAnswers = told;
            s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1);
            double seconds = s.LastPlayerAction!.Value.Seconds;
            if (letGo is double share) s.Answer(Release, 1 + share * seconds);
            return [.. new[] { 0.45, 0.6, 0.8, 0.98, 1.3 }.Select(p => s.Walk.Pace!.At(1 + p * seconds))];
        }
        double[] held = Shares(null), tapped = Shares(0.1), late = Shares(0.7), before = Shares(null, told: false);
        Assert.All(held[..4], share => Assert.Equal(held[0], share, 3));
        Assert.True(held[4] > held[3], "the walk is back after the action");
        Assert.Equal(held[0], tapped[0], 3);
        Assert.True(tapped[1] > tapped[0] && tapped[2] > tapped[1], string.Join(' ', tapped));
        Assert.Equal(held[1], late[1], 3);          // let go behind the locked half: from then on
        Assert.True(late[2] > late[1] && late[2] < tapped[2], string.Join(' ', late));
        Assert.Equal(tapped, before);               // not told, the client has no key as held
    }

    // The pace lets go once: a key pressed again later does not slow the walk anew, one pressed before keeps it slow.
    [Fact]
    public void Another_key_held_keeps_the_walk_slow_too()
    {
        if (!Ready) return;
        double Late(double pressed)
        {
            var (s, arrow) = Bow();
            s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1);
            double seconds = s.LastPlayerAction!.Value.Seconds;
            s.Answer(Release, 1 + 0.1 * seconds);
            s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1 + pressed * seconds);
            return s.Walk.Pace!.At(1 + 0.9 * seconds);
        }
        Assert.True(Late(0.2) < Late(0.6), $"{Late(0.2)} {Late(0.6)}");
    }

    // The client ends a channel at 0x1b1 by itself. Where the server's goes on for its shortest time, the key is told let go with its end.
    [Fact]
    public void A_channel_that_goes_on_after_the_key_is_told_let_go_at_its_end()
    {
        if (!Ready) return;
        const string effect = "CyclonePlayer";
        var s = Fight(effect, 20, [Still(230, 200)], wear: [Blade(effect)]);
        s.Answer(PresetWorldPoe2.UseAt(Slot(), 15, 0), 1);
        Assert.Equal(Slot(), s.ToldHeldSkill);
        var letGo = s.Answer(Release, 1.05);
        Assert.DoesNotContain(letGo, m => Is(m, s, 0x1b1));
        var sent = Ticks(s, 1.06, 3).Where(m => Is(m.Message, s, 0x1b1) || Is(m.Message, s, 0x1cc)).ToList();
        Assert.Equal([0x1cc, 0x1b1], sent.Select(m => Code(m.Message)));
        Assert.Equal(sent[0].At, sent[1].At);
        Assert.Null(s.ToldHeldSkill);
        // Long enough, it ends with the key: both in one answer.
        s.Answer(PresetWorldPoe2.UseAt(Slot(), 15, 0), 4);
        Ticks(s, 4.01, 6);
        Assert.Equal([0x1cc, 0x1b1], s.Answer(Release, 6).Where(m => Code(m) is 0x1cc or 0x1b1).Select(Code));
    }

    // A direction held through an action that stands: she walks on when it is over, not at the longest end a channel could have had, and behind a leap
    // or a dash too, which carry her.
    [Theory]
    [InlineData("SnipePlayer", 0.06)]
    [InlineData("SnipePlayer", 0.7)]
    [InlineData("DetonatingArrowPlayer", 0.06)]
    [InlineData("LeapSlamPlayer", 0.06)]
    [InlineData("ShieldChargePlayer", 0.06)]
    [InlineData("VaultingImpactPlayer", 0.06)]
    [InlineData("StampedePlayer", 0.06)]
    public void A_direction_held_through_an_action_walks_on_behind_it(string effect, double hold)
    {
        if (!Ready) return;
        double Walks(bool on)
        {
            bool was = InstanceSessionPoe2.HeldWalkGoesOn;
            InstanceSessionPoe2.HeldWalkGoesOn = on;
            try
            {
                var s = Fight(effect, 10, [Still(120, 120)], wear: [Blade(effect)]);
                s.PlayerClips = PresetWorldPoe2.Clips;
                s.Handle([0, 0x62, 0, 1], 1);
                s.Handle(HeldSkillsPoe2Tests.Move(400, 0), 1);
                Ticks(s, 1, 1.5);
                s.Answer(PresetWorldPoe2.UseAt(Slot(), 15, 0), 1.5);
                Ticks(s, 1.51, 1.5 + hold);
                s.Answer(Release, 1.5 + hold);
                // The last time she stands for a tenth of a second or more: a leap moves her too.
                (int X, int Y) cell = default;
                double moved = 1.5 + hold, stood = moved;
                for (double t = 1.51 + hold; t < 8; t += 0.01)
                {
                    s.Tick(t);
                    if (s.Walk.Cell(t) == cell) { if (t - moved > 0.1) stood = t; }
                    else (cell, moved) = (s.Walk.Cell(t), t);
                }
                return stood - 1.5;
            }
            finally { InstanceSessionPoe2.HeldWalkGoesOn = was; }
        }
        double free = Walks(true), late = Walks(false);
        Assert.True(free > hold && free < late - 0.5, $"{free} {late}");
    }

    // The client's running shot turns to the aims it is told of until the arrow leaves (the clip's start_target_update window ends at its contact), by
    // 540 falling to 180 degrees a second. So a small turn is there at once and a turn right round is not.
    [Fact]
    public void A_shot_at_the_ground_leaves_towards_the_last_aim_before_its_release()
    {
        if (!Ready) return;
        double Flies(int x, int y, bool told, bool letGo = false, double at = 0.02)
        {
            var (s, arrow) = Bow();
            if (PresetWorldPoe2.Clips.AimWindows(s.ClassRow.ObjectType, "LightningArrowPlayer", s.MainHand?.Stance, null, 0.5) is not { Length: > 0 }) return double.NaN;
            s.InputAnswers = told;
            s.Answer(PresetWorldPoe2.UseAt(arrow, 40, 0), 1);
            if (letGo) s.Answer(Release, 1.01);
            s.Answer(Aim(arrow, x, y), 1 + at);
            for (double t = 1.03; t < 1.6 && s.LastRelease is null; t += 0.005) s.Tick(t);
            var way = s.LastRelease!.Value.Points[0] - s.LastRelease.Value.Release.Spawn;
            return Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        }
        double still = Flies(40, 0, true);
        if (double.IsNaN(still)) return;       // a player-clips.json without the windows
        Assert.InRange(Flies(40, 13, true) - still, 14, 22);                 // 18 degrees
        Assert.InRange(Flies(40, 13, true, letGo: true) - still, 14, 22);    // the aims go on after the key
        Assert.InRange(Flies(-40, 4, true) - still, 30, 130);                // on its way round
        Assert.Equal(still, Flies(40, 13, false), 1);
        Assert.Equal(still, Flies(40, 13, true, at: 0.5), 1);                // it has left
    }

    // The client's action begins to turn 16 ms after it is told of the aim (recorded on the official server, 28 Dec, 1.0.1): the server's turned further by
    // that, 540 falling to 180 degrees a second.
    [Fact]
    public void A_shot_begins_to_turn_as_late_as_the_clients()
    {
        if (!Ready) return;
        double Flies(bool later, double at)
        {
            InstanceSessionPoe2.TurnsLater = later;
            var (s, arrow) = Bow();
            if (PresetWorldPoe2.Clips.AimWindows(s.ClassRow.ObjectType, "LightningArrowPlayer", s.MainHand?.Stance, null, 0.5) is not { Length: > 0 }) return double.NaN;
            s.InputAnswers = true;
            s.Answer(PresetWorldPoe2.UseAt(arrow, 40, 0), 1);
            s.Answer(Aim(arrow, -40, 4), 1 + at);
            for (double t = 1.03; t < 2 && s.LastRelease is null; t += 0.005) s.Tick(t);
            var way = s.LastRelease!.Value.Points[0] - s.LastRelease.Value.Release.Spawn;
            return Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        }
        bool was = InstanceSessionPoe2.TurnsLater;
        try
        {
            if (double.IsNaN(Flies(true, 0.02))) return;       // a player-clips.json without the windows
            foreach (double at in new[] { 0.03, 0.06, 0.1 })
                Assert.True(Flies(false, at) - Flies(true, at) is > 3 and < 11, $"{at}: {Flies(false, at)} at once, {Flies(true, at)} later");
        }
        finally { InstanceSessionPoe2.TurnsLater = was; }
    }

    // With TURN_FRAMES an aim is followed from the start of the client's frame it goes into: two in one frame turn the shot as far, one in the next a whole
    // frame's turn less (540 falling to 180 degrees a second), and one in the frame that reaches the contact not at all.
    [Fact]
    public void In_frames_a_shot_turns_by_whole_frames()
    {
        if (!Ready) return;
        InstanceSessionPoe2.TurnsInFrames = true;
        double contact = 0;
        double Flies(double? at)
        {
            var (s, arrow) = Bow();
            s.FramesReach = () => 1;       // the press at 1 goes into the frame that begins there
            if (PresetWorldPoe2.Clips.AimWindows(s.ClassRow.ObjectType, "LightningArrowPlayer", s.MainHand?.Stance, null, 0.5) is not { Length: > 0 }) return double.NaN;
            s.InputAnswers = true;
            s.MonsterTrace = l => { if (l.StartsWith("lab-contact ", StringComparison.Ordinal)) contact = double.Parse(l.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture); };
            s.Answer(PresetWorldPoe2.UseAt(arrow, 40, 0), 1);
            double t = 1.001;
            if (at is { } told)
            {
                for (; t < 1 + told; t += 0.001) s.Tick(t);
                s.Answer(Aim(arrow, -40, 4), 1 + told);
            }
            for (; t < 2 && s.LastRelease is null; t += 0.001) s.Tick(t);
            var way = s.LastRelease!.Value.Points[0] - s.LastRelease.Value.Release.Spawn;
            return Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        }
        double still = Flies(null);
        if (double.IsNaN(still)) return;       // a player-clips.json without the windows
        double last = (Math.Ceiling(contact / 0.033 - 1e-6) - 1) * 0.033;
        Assert.InRange(last, 0.12, 1);
        Assert.Equal(Flies(0.072), Flies(0.094), 1);
        Assert.InRange(Flies(0.072) - Flies(0.104), 5, 18);
        Assert.True(Flies(last - 0.005) - still > 2);
        Assert.Equal(still, Flies(last + 0.002), 1);
    }

    // The same with the answers in the beat, press and aim both: a beat's messages go into the frame that it ends, so an aim of the k-th beat after the press's
    // is followed from k frames after the clip's beginning on, whatever its time between the beats was.
    [Fact]
    public void In_the_beat_an_aim_is_followed_from_the_start_of_the_frame_that_beat_ends()
    {
        if (!Ready) return;
        InstanceSessionPoe2.TurnsInFrames = true;
        const double beat = 0.033;
        double contact = 0;
        double Flies(int? told)
        {
            var (s, arrow) = Bow();
            double reach = 1;
            s.FramesReach = () => reach;
            s.MonsterTrace = l => { if (l.StartsWith("lab-contact ", StringComparison.Ordinal)) contact = double.Parse(l.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture); };
            if (PresetWorldPoe2.Clips.AimWindows(s.ClassRow.ObjectType, "LightningArrowPlayer", s.MainHand?.Stance, null, 0.5) is not { Length: > 0 }) return double.NaN;
            s.InputAnswers = true;
            for (int k = 0; k < 30 && s.LastRelease is null; k++)
            {
                double now = 1 + (k + 1) * beat + 0.0004;       // a beat comes a little late
                if (k == 0) s.AnswerInBeat(PresetWorldPoe2.UseAt(arrow, 40, 0), now);
                if (k == told) s.AnswerInBeat(Aim(arrow, -40, 4), now);
                s.Tick(now);
                reach = 1 + (k + 1) * beat;
            }
            var way = s.LastRelease!.Value.Points[0] - s.LastRelease.Value.Release.Spawn;
            return Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        }
        double still = Flies(null);
        if (double.IsNaN(still)) return;       // a player-clips.json without the windows
        // The frame of the contact turns no more: the frames from the aim's to the one before it do, at the window's rate, which falls to its end at the contact.
        int last = (int)Math.Ceiling(contact / beat - 1e-6) - 1;
        double[] turned = [.. Enumerable.Range(1, last).Select(k => Flies(k) - still)],
            reckoned = [.. Enumerable.Range(1, last).Select(k => Enumerable.Range(k, last - k).Sum(n => (540 - 360 * (n + 0.5) * beat / contact) * beat))];
        string told = $"contact {contact}, turned {string.Join(", ", turned.Select(v => v.ToString("0.0")))}, reckoned {string.Join(", ", reckoned.Select(v => v.ToString("0.0")))}";
        Assert.True(last >= 3 && turned.Zip(reckoned).All(p => Math.Abs(p.First - p.Second) < 1.5), told);       // a cell at 40 cells is 1.4 degrees
    }

    // In the beat the client is ahead with the aim as with the press, so what leaves sooner by that has turned as far. Seen in our client, 29 Dec, 1.0.1: 11 turned Ball
    // Lightnings, press and aim in the beat, flew within 0.2 degrees of this turn.
    [Theory]
    [InlineData("LightningArrowPlayer", 3)]
    [InlineData("FireballPlayer", 3)]
    [InlineData("FireballPlayer", 5)]
    public void In_the_beat_a_shot_turns_as_far_as_with_frames_of_its_own(string effect, int told)
    {
        if (!Ready) return;
        double Flies(bool inBeat, bool aims)
        {
            InstanceSessionPoe2 s;
            uint skill;
            if (effect == "LightningArrowPlayer") (s, skill) = Bow();
            else (s, skill) = (Fight(effect, 1, [Still(260, 260)]), Slot());
            double reach = 1, way = double.NaN;
            s.FramesReach = () => reach;
            s.MonsterTrace = l =>
            {
                if (!double.IsNaN(way) || !l.StartsWith($"lab-shot {effect}", StringComparison.Ordinal)) return;
                var v = l.Split(" way ")[1].Split(' ')[0].Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                way = Math.Atan2(v[1], v[0]) * 180 / Math.PI;
            };
            s.InputAnswers = true;
            for (int k = 1; k < 60 && double.IsNaN(way); k++)
            {
                double now = 1 + k * 0.033;
                void Says(byte[] m) { if (inBeat) s.AnswerInBeat(m, now); else s.Answer(m, now); }
                if (k == 1) Says(PresetWorldPoe2.UseAt(skill, 40, 0));
                if (aims && k == 1 + told) Says(Aim(skill, 0, 40));
                s.Tick(now);
                reach = now;
            }
            return way;
        }
        double own = Flies(false, true);
        Assert.True(Math.Abs(own - Flies(false, false)) > 3, $"turned to {own}");
        Assert.Equal(own, Flies(true, true), 0.5);
    }

    // A strike, slams and a spell: turned by a quarter from one monster to the other before the contact, each lands on the second.
    [Theory]
    [InlineData("BoneshatterPlayer", 6, 6)]
    [InlineData("EarthquakePlayer", 6, 22)]     // near aims: farther ones take a step at the first aim before the blow
    [InlineData("SunderPlayer", 6, 40)]        // its waves go with the step he takes at the first aim: the monsters stand wide of it
    [InlineData("GlacialCascadePlayer", 20, 20)]
    [InlineData("FireballPlayer", 20, 20)]
    public void What_an_action_does_lands_where_it_has_turned_to(string effect, int aim, int far)
    {
        if (!Ready) return;
        (bool First, bool Second) Hurt(bool told)
        {
            var s = Fight(effect, 1, [Still(200 + far, 200), Still(200, 200 + far)]);
            s.InputAnswers = told;
            s.Answer(PresetWorldPoe2.UseAt(Slot(), aim, 0), 1);
            s.Answer(Release, 1.01);
            s.Answer(Aim(Slot(), 0, aim), 1.03);
            Ticks(s, 1.04, 6);
            return (Lost(s, 0) > 0, Lost(s, 1) > 0);
        }
        Assert.Equal("(True, False) then (False, True)", $"{Hurt(false)} then {Hurt(true)}");
    }

    // A slam's step begins with its clip, so no turn moves its end; Rapid Assault's last one begins later and goes to where the attack has turned by then.
    [Theory]
    [InlineData("EarthquakePlayer", 1.94, false)]
    [InlineData("RapidAssaultPlayer", 1.75, true)]
    public void A_step_goes_where_the_action_has_turned_to_when_it_begins(string effect, double turn, bool aside)
    {
        if (!Ready) return;
        (int X, int Y) End(bool turned)
        {
            var s = Fight(effect, 1, [Still(390, 390)]);
            s.InputAnswers = s.ClipMoves = true;
            s.Answer(PresetWorldPoe2.UseAt(Slot(), 60, 0), 1);
            s.Answer(Release, 1.01);
            Ticks(s, 1.02, turn - 0.01);      // she walks up to it first: the attack begins at 1.73 and 1.92
            if (turned) s.Answer(Aim(Slot(), 0, 60), turn);
            Ticks(s, turn + 0.01, 4);
            return s.Walk.Cell(4);
        }
        var (straight, end) = (End(false), End(true));
        Assert.True(straight.X > 200 && straight.Y == 200, $"straight to {straight}");
        Assert.True(aside ? end.Y > 200 : end == straight, $"straight to {straight}, turned to {end}");
    }

    // Every gem's skill, held for a second and a half at a monster and let go, standing: told of the key or not, it starts the same actions at the same
    // times and does the same damage. The client hears of the press once, and of the release once, however long the skill goes on.
    [Theory]
    [InParts(5)]
    public void Being_told_of_its_key_changes_no_skill_itself(int part, int parts)
    {
        if (!Ready) return;
        var wrong = new List<string>();
        int played = 0, started = 0;
        foreach (var gem in InPartsAttribute.Of(PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && !g.Effect.Is("Persistent") && !g.Name.Contains("DNT")
            && !g.Name.Contains(':') && !g.Effect.Id.EndsWith("ConcoctionPlayer") && g.Levels.Count > 0).DistinctBy(g => g.Effect.Id), part, parts))
        {
            (string Did, int Told, int LetGo, int Starts, bool Held) Play(bool told)
            {
                var s = Fight(gem.Effect.Id, 1, [Still(208, 200)]);
                s.InputAnswers = told;
                var sent = s.Answer(PresetWorldPoe2.UseAt(Slot(), 8, 0), 1).Select(m => (At: 1.0, Message: m)).ToList();
                sent.AddRange(Ticks(s, 1.01, 2.5, 0.033));
                sent.AddRange(s.Answer(Release, 2.5).Select(m => (2.5, m)));
                sent.AddRange(Ticks(s, 2.51, 7, 0.033));
                var starts = sent.Where(m => Is(m.Message, s, 0x1c8)).Select(m => m.At.ToString("0.00")).ToList();
                return ($"{string.Join(" ", starts)}, damage {Lost(s, 0):0}, mana {s.PlayerMana}", sent.Count(m => Is(m.Message, s, 0x1ae)), sent.Count(m => Is(m.Message, s, 0x1b1)),
                    starts.Count, s.ToldHeldSkill is not null);
            }
            try
            {
                var (on, off) = (Play(true), Play(false));
                played++;
                started += on.Starts > 0 ? 1 : 0;
                if (on.Did != off.Did) wrong.Add($"{gem.Effect.Id}: {on.Did}; not told: {off.Did}");
                if ((on.Told, on.LetGo, on.Held) != (1, 1, false)) wrong.Add($"{gem.Effect.Id}: told {on.Told}, let go {on.LetGo}, still held {on.Held}");
            }
            catch (Exception e) { wrong.Add($"{gem.Effect.Id}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n')[0]}"); }
        }
        if (InPartsAttribute.Together(nameof(Being_told_of_its_key_changes_no_skill_itself), part, parts, started) is { } all) Assert.True(all[0] > 200, $"{all[0]} started an action");
        Assert.True(wrong.Count == 0, $"{played} played, {started} started an action, {wrong.Count} wrong:\n{string.Join("\n", wrong)}");
    }

    static double[] StartsOf(InstanceSessionPoe2 s, IEnumerable<(double At, byte[] Message)> sent) =>
        [.. sent.Where(m => Is(m.Message, s, 0x1c8)).Select(m => m.At)];

    static readonly byte[] KeyDown = Convert.FromHexString("02E60001");

    // An attack pressed 5 frames into a sprint starts 20 frames after its beginning, the sprint going on until then (6 of 6); in an older one at once (14 of 14).
    [Fact]
    public void An_attack_pressed_in_a_young_sprint_waits_until_it_is_twenty_frames_old()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Sprint(out uint arrow, out double since)
        {
            (var s, arrow) = Bow();
            s.Handle([0, 0x62, 0, 1], 1);
            s.Handle(HeldSkillsPoe2Tests.Move(180, 0), 1);
            s.Handle(KeyDown, 1);
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 16, 0), 1);
            for (since = 1.01; since < 2.5 && !s.Sprinting; since += 0.01) s.Tick(since);
            since -= 0.01;
            Assert.True(s.Sprinting);
            return s;
        }
        var young = Sprint(out uint arrow, out double began);
        double press = began + 5 * 0.033, due = began + 20 * 0.033;
        Ticks(young, began, press);
        Assert.Empty(StartsOf(young, young.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), press).Select(m => (press, m))));
        Assert.True(young.Sprinting);
        var starts = StartsOf(young, Ticks(young, press, due + 0.1));
        Assert.InRange(starts[0], due - 1e-6, due + 0.02);
        Assert.False(young.Sprinting);

        var old = Sprint(out arrow, out began);
        double late = began + 21 * 0.033;
        Ticks(old, began, late);
        Assert.Single(StartsOf(old, old.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), late).Select(m => (late, m))));
        Assert.False(old.Sprinting);
    }

    // The mana of a shot runs from its start to its release: the buff and the rate on with it, both off at the release (742 of 742 arrows), the rate
    // being the cost over whole frames (8 mana in 7 frames: 2077 a minute). Cut by a roll, the rest is not paid.
    [Fact]
    public void A_shots_mana_runs_from_its_start_to_its_release()
    {
        if (!Ready) return;
        Assert.Equal(13689u, InstanceSessionPoe2.ManaSpentPerMinuteKey);
        Assert.Equal(2077, (int)(8 * 60 / (7 * 0.033)));
        InstanceSessionPoe2 Fresh(out uint arrow)
        {
            var s = PresetWorldPoe2.InWorld(1000);
            s.PlayerClips = PresetWorldPoe2.Clips;
            for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
            arrow = PresetWorldPoe2.Skill("Lightning Arrow");
            return s;
        }
        int[] Told(InstanceSessionPoe2 s, IEnumerable<byte[]> sent) => [.. sent.Select(InstanceCombatPoe2.ReadLifeUpdate)
            .Where(u => u?.ObjectId == s.PlayerId && u.Value.Pool == InstanceCombatPoe2.ManaPool).Select(u => u!.Value.Current)];
        string Rate(InstanceSessionPoe2 s, int v) => Hex(InstanceCombatPoe2.PlayerStatsUpdate(s.PlayerId, [(InstanceSessionPoe2.ManaSpentPerMinuteKey, v)]).First());

        var whole = Fresh(out uint arrow);
        int full = whole.PlayerMana;
        var start = whole.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1).ToList();
        int cost = full - whole.PlayerMana;
        Assert.True(cost > 0);
        int buff = start.FindIndex(m => Is(m, whole, 0x1eb));
        Assert.True(buff > start.FindIndex(m => Is(m, whole, 0x1c8)));
        Assert.Empty(Told(whole, start));
        whole.Answer(Release, 1.01);
        var later = Ticks(whole, 1.02, 1.6);
        double off = later.First(m => Hex(m.Message) == Rate(whole, 0)).At;
        double contact = Convert.ToDouble(WornStats.Call(whole, "PlayerContact", "LightningArrowPlayer", arrow, whole.LastPlayerAction!.Value.Seconds, InstanceSessionPoe2.SpellReleasePoint, null, null));
        int frames = (int)Math.Ceiling(contact / 0.033 - 1e-6);
        Assert.InRange(off, 1 + frames * 0.033 - 0.001, 1 + frames * 0.033 + 0.02);
        Assert.Contains(Rate(whole, (int)(cost * 60 / (frames * 0.033))), start.Select(Hex));
        Assert.Contains(later, m => Is(m.Message, whole, 0x1ec) && m.At == off);

        var cut = Fresh(out arrow);
        cut.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1);
        double half = 1 + frames * 0.033 / 2;
        var roll = cut.Answer(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 16, 0), half);
        Assert.Contains(Rate(cut, 0), roll.Select(Hex));
        Assert.InRange(full - cut.PlayerMana, 1, cost - 1);
    }

    // With less mana than two shots cost, the last shot it pays for plays (12 mana against 11 was reported: damage without
    // an animation, the client having been told of the lower mana first).
    [Fact]
    public void The_last_shot_the_mana_pays_for_is_started_on_the_client_before_its_cost()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.InWorld(100000, (215, 200));
        s.PlayerClips = PresetWorldPoe2.Clips;
        for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
        uint arrow = PresetWorldPoe2.Skill("Lightning Arrow");
        int full = s.PlayerMana;
        s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 1);
        int cost = full - s.PlayerMana;
        s.Answer(Release, 1.01);
        Ticks(s, 1.02, 3);
        WornStats.Set(s, "_playerMana", cost + 1);
        var sent = s.Answer(PresetWorldPoe2.UseAt(arrow, 15, 0), 3).ToList();
        Assert.Equal(1, s.PlayerMana);
        int starts = sent.FindIndex(m => Is(m, s, 0x1c8));
        Assert.True(starts >= 0);
        Assert.DoesNotContain(sent, m => InstanceCombatPoe2.ReadLifeUpdate(m) is { Pool: InstanceCombatPoe2.ManaPool });
        // Until the release the client still has the rest of the cost.
        var first = Ticks(s, 3.01, 3.1).Select(m => InstanceCombatPoe2.ReadLifeUpdate(m.Message)).First(u => u is { Pool: InstanceCombatPoe2.ManaPool });
        Assert.InRange(first!.Value.Current, 2, cost + 5);
    }

    // A player-clips.json from before the aim windows is said at the server's start.
    [Fact]
    public void An_old_clips_file_is_said()
    {
        if (!Ready) return;
        Assert.Null(PresetWorldPoe2.Clips.OldFile);
        Assert.Null(Poe2PlayerClips.Parse("{}").OldFile);
        string old = File.ReadAllText(PresetWorldPoe2.Table("player-clips.json")).Replace("\"aim\"", "\"was\"");
        Assert.Contains("OLD", Poe2PlayerClips.Parse(old).OldFile);
    }
}
