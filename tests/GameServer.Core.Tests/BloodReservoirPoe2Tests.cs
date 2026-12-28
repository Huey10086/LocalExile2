using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Blood Reservoir, the Blood Mage's (InstanceSessionPoe2.NodeSpiritGems.cs).</summary>
public class BloodReservoirPoe2Tests : SpiritKitPoe2
{
    static InstanceSessionPoe2 Reservoir(int level, bool on = true)
    {
        var s = Fight("ArmourBreakerPlayer", 1, on ? "LeechBearerPlayer" : null, level, null, null, Still(205, 10_000_000), Still(320, 10_000_000));
        s.CombatRules = true;
        Run(s, 1, 2);
        WornStats.Set(s, "_maximumLife", 60_000);
        WornStats.Set(s, "_playerLife", 1000);
        return s;
    }

    static void Leeches(InstanceSessionPoe2 s, double amount, double at)
    {
        WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, amount);
        Run(s, at, at + 1.2);                                    // an instance recovers for one second
    }

    [Theory]
    [Trait("Confirms", "LeechBearerPlayer")]
    [InlineData(1, 58, 40)]
    [InlineData(20, 20343, 9000)]
    public void Blood_Reservoir_stores_the_life_recovered_from_leech_and_twice_that_of_Life_Remnants(int level, int most, int leech)
    {
        if (!Ready) return;
        var s = Reservoir(level);
        Leeches(s, leech, 2);
        Assert.InRange(s.BloodStored, leech * 0.99 - 1, leech);
        int before = s.BloodStored;
        WornStats.Call(s, "GainOverflowingLife", 5);
        Assert.InRange(s.BloodStored, before + 10, before + 11);
        Leeches(s, most, 4);
        Assert.Equal(most, s.BloodStored);

        var full = Reservoir(level);
        WornStats.Set(full, "_playerLife", (int)typeof(InstanceSessionPoe2).GetField("_maximumLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(full)!);
        Leeches(full, leech, 2);
        Assert.Equal(0, full.BloodStored);                       // nothing was recovered
        var without = Reservoir(level, on: false);
        Leeches(without, leech, 2);
        Assert.Equal(0, without.BloodStored);
    }

    // Its buff is on while the gem is, with what is stored and the most in its list ([0], [1]), and the effects of Blood Reservoir ([4]: 2).
    [Theory]
    [InlineData(1, 58)]
    [InlineData(20, 20343)]
    public void The_client_is_shown_the_stored_blood(int level, int most)
    {
        if (!Ready) return;
        int row = PresetWorldPoe2.BuffRows.Find("leech_bearer_buff")!.Row;
        var s = Reservoir(level);
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.Untried = InstanceSessionPoe2.UntriedFrom("leech_bearer_buff");   // withheld until the lab has tried it
        var gem = SkillsWestWorldPoe2.Gem("LeechBearerPlayer");
        int share = gem.Effect.Stat(gem.At(level)!.Combat!, 0, "leech_bearer_gains_%_of_base_physical_damage_to_deal_per_second_from_total_life_recovery_per_minute_from_leech");
        Assert.True(share > 0);
        int before = s.BuffsWithheld;   // while the scene was set up, before it was opened
        double at = 2;
        // The store the last message for it told, or -1 when there was none.
        int Shown(double seconds)
        {
            int told = -1;
            for (double until = at + seconds; at < until - 1e-9; at += 0.05)
                foreach (string m in s.Tick(at).Select(Convert.ToHexString).Where(m => m.StartsWith("01EB") && m.Substring(30, 4) == $"{row:X4}"))
                {
                    Assert.EndsWith($"{most:X8}00000000000000000000000200" + $"0001DC00000000{share:X8}", m);
                    told = Convert.ToInt32(m[^64..^56], 16);
                }
            return told;
        }
        WornStats.Set(s, "_bloodShown", -1);
        Assert.Equal(0, Shown(0.2));                             // on, and empty
        Assert.Equal(-1, Shown(1));                              // nothing new: nothing sent
        WornStats.Set(s, "_blood", most * 0.55);
        Assert.Equal((int)(most * 0.55), Shown(0.2));
        WornStats.Set(s, "_blood", most * 0.551);
        Assert.Equal(-1, Shown(0.2));                            // the same tenth
        WornStats.Set(s, "_blood", (double)most);
        Assert.Equal(most, Shown(0.2));
        WornStats.Set(s, "_blood", 0.0);
        Assert.Equal(0, Shown(0.2));
        Assert.Equal(before, s.BuffsWithheld);

        var without = Reservoir(level, on: false);
        without.Buffs = PresetWorldPoe2.BuffRows;
        WornStats.Set(without, "_blood", (double)most);
        for (double t = 2; t < 3; t += 0.05) Assert.DoesNotContain(without.Tick(t).Select(Convert.ToHexString), m => m.StartsWith("01EB") && m.Substring(30, 4) == $"{row:X4}");
    }

    // The enemies the blood reaches carry its debuff until it ends; one out of reach does not.
    [Fact]
    public void The_expelled_bloods_enemies_carry_its_debuff()
    {
        if (!Ready) return;
        var s = Reservoir(1);
        s.Buffs = PresetWorldPoe2.BuffRows;
        WornStats.Set(s, "_blood", 58.0);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), -3, 0), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.05);
        Run(s, 2.05, 5);
        Assert.True(s.HasBuff(s.MonsterId(0), "leech_bearer_damage", 5));
        Assert.False(s.HasBuff(s.MonsterId(1), "leech_bearer_damage", 5));
        Run(s, 5, 13);
        Assert.False(s.HasBuff(s.MonsterId(0), "leech_bearer_damage", 13));
    }

    // "Physical damage per second equal to the stored blood" for 4 s, twice as long when it is full; no increase of the player's changes it.
    [Theory]
    [Trait("Confirms", "LeechBearerPlayer")]
    [InlineData(1, 58, 1.0, 0)]
    [InlineData(1, 58, 0.5, 0)]
    [InlineData(20, 20343, 1.0, 0)]
    [InlineData(20, 20343, 0.5, 0)]
    [InlineData(20, 20343, 0.5, 100)]
    public void The_expelled_blood_damages_the_enemies_around_the_player(int level, int most, double share, int increased)
    {
        if (!Ready) return;
        var s = Reservoir(level);
        if (increased > 0) s.BonusPlayerStats["physical_damage_+%"] = increased;
        WornStats.Set(s, "_blood", most * share);
        int near = s.MonsterLife(0), far = s.MonsterLife(1);
        uint skill = InstanceGemsPoe2.FurtherSkillId(1);
        s.Handle(PresetWorldPoe2.UseAt(skill, -3, 0), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.05);
        Run(s, 2.05, 13);
        double seconds = 4 * (1 + share), lost = near - s.MonsterLife(0);
        Assert.InRange(lost, most * share * (seconds - 0.3) - 5, most * share * (seconds + 0.3) + 5);
        Assert.Equal(far, s.MonsterLife(1));
        Assert.Equal(0, s.BloodStored);
        s.Handle(PresetWorldPoe2.UseAt(skill, -3, 0), 13);       // empty: refused
        Run(s, 13, 16);
        Assert.Equal(near - lost, s.MonsterLife(0));
    }
}
