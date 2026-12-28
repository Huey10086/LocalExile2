using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>When a skill's use is spent (InstanceSessionPoe2.Cooldowns.cs, Poe2PlayerClips.UseSpentAt): at the marker the client's action
/// takes, so that an action cut before it costs none.</summary>
public class CooldownStartPoe2Tests
{
    const string InfernalCry = "InfernalCryPlayer", TimeFreeze = "TimeFreezePlayer", IceTipped = "IceTippedArrowsPlayer", FrostWall = "FrostWallPlayer";
    const double Step = 1 / 60.0;

    static bool HasUseMarks => !PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.HasUseMarks && PresetWorldPoe2.Gems.Gems.Any(g => g.Effect.CooldownAt == 2);

    static double Cooldown(string effect) => Gem(effect).At(1)!.Combat!.CooldownMs / 1000.0;
    static byte[] Roll => PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 10);

    static InstanceSessionPoe2 World(string effect, params string[] others)
    {
        var s = Fight(effect, 1, [Still(206, 200)], others: others);
        s.Tick(0.1);
        return s;
    }

    static bool Uses(InstanceSessionPoe2 s, double t, int x = 6, bool release = true)
    {
        bool used = s.Handle(PresetWorldPoe2.UseAt(Slot(), x, 0), t).Count > 0;
        if (release) s.Handle(Release, t + 0.01);
        return used;
    }

    static void Run(InstanceSessionPoe2 s, double from, double until) { for (double t = from; t < until; t += Step) s.Tick(t); }

    // When the use is spent, seconds after the action's start, from a use at `at`: the server's own cooldown is first seen then.
    static double SpentAfter(InstanceSessionPoe2 s, double at)
    {
        for (double t = at; t < at + 3; t += Step)
        {
            s.Tick(t);
            if (s.CooldownEnds(Slot()) is not null) return t - at;
        }
        return double.NaN;
    }

    static void Stun(InstanceSessionPoe2 s, double t)
    {
        (s.StunMessages, s.PlayerHeavyStunnableOverride) = (true, true);
        ((IEnumerable<byte[]>)WornStats.Call(s, "StunPlayer", 0, s.PlayerLife * 3, new Poe2Monsters.Attack(60, 60, 2000, 7, 21391, 26777), t, true)!).ToList();
        Assert.True(s.PlayerHeavyStunned(t + 0.01));
    }

    // ---- the client's choice of the marker (0x141c25860) ----

    [Theory]
    [InlineData("\"contact\": [400]", 2, false, 0.4)]
    [InlineData("\"contact\": [400], \"dashStart\": 300", 2, false, 0.3)]
    [InlineData("\"contact\": [400], \"dashStart\": 300, \"leaveGround\": 200", 2, false, 0.2)]
    [InlineData("\"contact\": [400], \"dashStart\": 500", 2, false, 0.4)]
    [InlineData("\"contact\": [400], \"dashStart\": 300, \"cooldownMark\": 600", 2, false, 0.6)]      // before all others, whatever its time
    [InlineData("\"contact\": [400], \"dashStart\": 300, \"cooldownMark\": 600", 3, false, 0.6)]
    [InlineData("\"contact\": [400], \"dashStart\": 300, \"cooldownMark\": 600", 4, false, 0.4)]
    [InlineData("\"contact\": [400], \"patterns\": [{\"keys\": [[0.25, 0], [0.5, 1]]}]", 2, true, 0.25)]
    [InlineData("\"contact\": [400], \"patterns\": [{\"keys\": [[0.25, 0], [0.5, 1]]}]", 2, false, 0.4)]
    [InlineData("\"contact\": [1000]", 2, false, null)]                                                // not before its end
    [InlineData("\"steps\": [100]", 2, false, null)]
    public void The_use_is_spent_at_the_marker_the_rule_names(string events, int rule, bool strike, double? at)
    {
        var clips = Poe2PlayerClips.Parse($$$"""
            {
              "animations": {"K": [1, true]}, "effects": {"E": "K"}, "stances": [], "classes": {"C": "C.act"},
              "characters": {"C.act": {"Unarmed": {"K": 0 } } }, "chains": [[[{"clip": "k|01"}]]], "clips": {"k|01": {"length": 1000, {{{events}}} } }
            }
            """);
        var (spent, known) = clips.UseSpentAt("C", "E", null, null, 2, rule, strike);
        Assert.True(known);
        Assert.Equal(at is double share ? share * 2 : null, spent);
    }

    // ---- one skill of each kind of marker ----

    [Theory]
    [InlineData(FrostWall, 2)]                  // its contact
    [InlineData(TimeFreeze, 2)]
    [InlineData(InfernalCry, 2)]
    [InlineData("SnipersMarkPlayer", 2)]
    [InlineData(IceTipped, 4)]
    [InlineData("RendingDashPlayer", 2)]        // dash_start
    [InlineData("DisengagePlayer", 2)]          // leave_ground
    [InlineData("ShroudPlayer", 3)]             // the event 0xf41f
    public void A_use_is_spent_at_its_clips_marker(string effect, int rule)
    {
        if (!Ready) return;
        Assert.Equal(rule, Gem(effect).Effect.CooldownAt);
        var s = World(effect);
        if (effect == "SnipersMarkPlayer") s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 1);
        else Assert.True(Uses(s, 1), "refused");
        double spent = SpentAfter(s, 1), ends = s.CooldownEnds(Slot())!.Value;
        Assert.InRange(spent, 0.05, 1.5);
        Assert.InRange(ends - Cooldown(effect), 1 + spent - 2 * Step, 1 + spent + 0.001);       // a whole cooldown from then on
    }

    [Fact]
    public void A_skill_whose_row_says_so_spends_it_at_the_start()
    {
        if (!Ready) return;
        var s = World("AnchorDropPlayer");
        Assert.Equal(0, Gem("AnchorDropPlayer").Effect.CooldownAt);
        Assert.True(Uses(s, 1));
        Assert.InRange(SpentAfter(s, 1), 0, Step);
    }

    // ---- an interrupted use ----

    [Fact]
    public void A_roll_out_of_a_warcry_before_its_contact_costs_no_cooldown_and_gives_nothing()
    {
        if (!Ready) return;
        // The roll goes 46 cells: the monster stands half way, within the cry's 37 cells before the roll and after it.
        var s = Fight(InfernalCry, 1, [Still(206, 223)]);
        s.Tick(0.1);
        Assert.True(Uses(s, 1));
        s.Tick(1.05);
        Assert.NotEmpty(s.Handle(Roll, 1.06));
        Run(s, 1.07, 2.4);
        Assert.Null(s.CooldownEnds(Slot()));
        Assert.Equal(0, s.EmpoweredAttacks);

        Assert.True(Uses(s, 2.4));          // again at once
        Run(s, 2.42, 3.6);
        Assert.Equal(1, s.EmpoweredAttacks);
        Assert.InRange(s.CooldownEnds(Slot())!.Value, 2.4 + 8 + 0.1, 2.4 + 8 + 0.8);
    }

    [Fact]
    public void A_roll_after_the_contact_keeps_the_cooldown()
    {
        if (!Ready) return;
        var s = World(InfernalCry);
        Assert.True(Uses(s, 1));
        Run(s, 1.02, 1.7);
        s.Handle(Roll, 1.7);
        Run(s, 1.72, 3);
        Assert.NotNull(s.CooldownEnds(Slot()));
        Assert.False(Uses(s, 3));
    }

    [Fact]
    public void A_stun_during_Time_Freeze_costs_no_cooldown_and_stops_no_time()
    {
        if (!Ready) return;
        var s = World(TimeFreeze);
        Assert.True(Uses(s, 1));
        s.Tick(1.05);
        Stun(s, 1.1);
        for (double t = 1.12; t < 5; t += Step)
        {
            s.Tick(t);
            Assert.False(s.IsTimeStopped(0, t));
        }
        Assert.Null(s.CooldownEnds(Slot()));
        Assert.True(Uses(s, 5));
        Run(s, 5.02, 6);
        Assert.True(s.IsTimeStopped(0, 6));
        Assert.NotNull(s.CooldownEnds(Slot()));
    }

    // ---- two uses in a row, a held key ----

    [Fact]
    public void A_second_use_waits_for_the_cooldown_from_the_firsts_contact()
    {
        if (!Ready) return;
        var s = World(InfernalCry);
        Assert.True(Uses(s, 1));
        double spent = SpentAfter(s, 1.02) + 1.02;
        Run(s, spent, 2.5);
        Assert.False(Uses(s, 2.5));
        Run(s, 2.52, 1 + 8 + 0.1);
        Assert.False(Uses(s, 1 + 8 + 0.1));                 // a whole cooldown after its start, not after its contact
        Run(s, 9.12, spent + 8.02);
        Assert.True(Uses(s, spent + 8.02));
    }

    [Fact]
    public void A_held_key_uses_the_skill_once_a_cooldown()
    {
        if (!Ready) return;
        var s = World(FrostWall);
        Assert.True(Uses(s, 1, release: false));
        var ends = new List<double>();
        for (double t = 1.02; t < 12; t += Step)
        {
            s.Tick(t);
            if (s.CooldownEnds(Slot()) is double e && (ends.Count == 0 || e > ends[^1] + 0.001)) ends.Add(e);
        }
        Assert.InRange(ends.Count, 2, 4);
        Assert.All(ends.Zip(ends.Skip(1)), p => Assert.True(p.Second - p.First >= Cooldown(FrostWall), $"{p.First} {p.Second}"));
    }

    // ---- a use past the cooldown ----

    [Theory]
    [InlineData(IceTipped, ChargeTypePoe2.Frenzy)]
    [InlineData(InfernalCry, ChargeTypePoe2.Endurance)]
    public void A_use_past_the_cooldown_pays_and_starts_it_anew_at_its_contact(string effect, ChargeTypePoe2 charge)
    {
        if (!Ready) return;
        var s = World(effect);
        Assert.True(Uses(s, 1));
        Run(s, 1.02, 4);
        double first = s.CooldownEnds(Slot())!.Value;
        s.GainCharges(charge, 2, 4);

        Assert.True(Uses(s, 4));
        s.Tick(4.05);
        Assert.Equal((2, first), (s.Charges(charge, 4.05), s.CooldownEnds(Slot())!.Value));
        s.Handle(Roll, 4.06);                               // cut: nothing paid, the cooldown runs on
        Run(s, 4.08, 5.5);
        Assert.Equal(2, s.Charges(charge, 5.5));
        Assert.Equal(first, s.CooldownEnds(Slot())!.Value, 3);

        Assert.True(Uses(s, 5.5));
        Run(s, 5.52, 7);
        Assert.Equal(1, s.Charges(charge, 7));
        Assert.Equal(first + 4.5, s.CooldownEnds(Slot())!.Value, 0.03);
    }
}
