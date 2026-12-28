using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Freezing Mark (InstanceSessionPoe2.FreezingMark.cs), Charged Staff and Mantra of Destruction (.MonkBuffs.cs) at their
/// first and last gem level, with and without quality.</summary>
public class SkillsMonkBuffsPoe2Tests
{
    const string Mark = "FreezingMarkPlayer", MarkBuff = "freezing_mark_damage_buff", Ice = "IceStrikePlayer", Staff = "ChargedStaffPlayer", Wave = "ChargedStaffShockwavePlayer",
        Mantra = "MantraOfDestructionPlayer", Palm = "KillingPalmPlayer", Voltaic = "VoltaicMarkPlayer";

    static readonly Poe2Monster[] Two = [Still(203, 200), Still(203, 206)];

    static double GainAs(InstanceSessionPoe2 s, string element, double now) => s.CombatStats(now).GetValueOrDefault($"non_skill_base_all_damage_%_to_gain_as_{element}");

    // ---- Freezing Mark ----

    static void MarkIt(InstanceSessionPoe2 s, int i, double at)
    {
        Use(s, at, at + 0.9, target: i, skill: SkillAt(1));
        Assert.Contains(Mark, s.MonsterDebuffs(i, at + 0.9));
    }

    static void FreezeIt(InstanceSessionPoe2 s, int i, double at) => Call(s, "AfterInflicted", Skill, new SkillModifiers(), i, false, true, false, false, at);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 20)]
    public void Freezing_Mark_makes_its_target_easier_to_freeze(int level, int quality)
    {
        if (!Ready) return;
        double Gained(int seed, bool marked)
        {
            var s = Monk([Ice, Mark], level, seed, quality, Two);
            s.StunBar = true;
            if (marked) MarkIt(s, 0, 1);
            Use(s, 2, 2.6, target: 0);
            return ((Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_freezeBars")!)[0].Value;
        }
        double more = 1 + (Data(Mark, level, 0, "freezing_mark_hit_damage_freeze_multiplier_+%_final") + quality) / 100.0;
        Assert.InRange(Mean(k => Gained(k, true)) / Mean(k => Gained(k, false)), more * 0.97, more * 1.03);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_frozen_target_uses_the_mark_up_for_extra_cold_damage(int level)
    {
        if (!Ready) return;
        double seconds = Data(Mark, level, 0, "base_secondary_skill_effect_duration") / 1000.0;
        int extra = Data(Mark, level, 0, "freezing_mark_damage_buff_damage_%_to_gain_as_cold");
        var s = Monk([Ice, Mark], level, 1, 0, Two);
        MarkIt(s, 0, 1);
        FreezeIt(s, 1, 2);                                          // not the marked one
        Assert.DoesNotContain(MarkBuff, s.BuffsOn(s.PlayerId));
        Assert.Equal(0, GainAs(s, "cold", 2));
        FreezeIt(s, 0, 2.1);
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 2.1));
        Assert.Equal(extra, GainAs(s, "cold", 2.1));
        Assert.True((bool)Call(s, "HasBuff", s.PlayerId, MarkBuff, 2.05 + seconds)!);
        Assert.False((bool)Call(s, "HasBuff", s.PlayerId, MarkBuff, 2.15 + seconds)!);
        MarkIt(s, 0, 3);                                            // the same target: the buff stays
        Assert.Contains(MarkBuff, s.BuffsOn(s.PlayerId));
        MarkIt(s, 1, 4);
        Assert.DoesNotContain(MarkBuff, s.BuffsOn(s.PlayerId));
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 4.9));      // one target at a time
        Assert.Equal(0, GainAs(s, "cold", 4.9));
    }

    [Fact]
    public void An_enemy_has_one_mark_at_a_time()
    {
        if (!Ready) return;
        var s = Monk([Ice, Mark, Voltaic], 20, 1, 0, Two);
        MarkIt(s, 0, 1);
        Use(s, 2, 2.9, target: 0, skill: SkillAt(2));
        Assert.Contains(Voltaic, s.MonsterDebuffs(0, 2.9));
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 2.9));
    }

    // ---- Charged Staff ----

    static InstanceSessionPoe2 Charged(int level, int seed, int quality, int charges, params Poe2Monster[] monsters)
    {
        var s = Monk([Palm, Staff], level, seed, quality, monsters);
        if (charges > 0) Charge(s, charges, 0.9);
        Use(s, 1, 1.9, skill: SkillAt(1));
        return s;
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 20)]
    public void Charged_Staff_turns_every_Power_Charge_into_a_stack_and_time(int level, int quality)
    {
        if (!Ready) return;
        Assert.Equal(0, Charged(level, 1, quality, 0, Two).ChargedStaff(1.9).Stacks);      // needs one
        var s = Charged(level, 1, quality, 2, Two);
        var (stacks, until) = s.ChargedStaff(1.9);
        Assert.Equal(2, stacks);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 1.9));
        double each = Data(Staff, level, 0, "charged_staff_buff_duration_per_stack_ms") / 1000.0 * (1 + quality / 100.0);
        Assert.InRange(until - 1.3, 2 * each - 0.35, 2 * each + 0.35);
        Charge(s, 1, 3);
        Use(s, 3, 3.9, skill: SkillAt(1));
        Assert.Equal((3, until + each), (s.ChargedStaff(3.9).Stacks, Math.Round(s.ChargedStaff(3.9).Until, 6)));
        Assert.Contains("charged_staff_stack", s.BuffsOn(s.PlayerId));
        Assert.Equal(0, s.ChargedStaff(until + each + 0.01).Stacks);
    }

    // "Per Power Charge Consumed, up to your maximum Power Charges": the time grows on.
    [Fact]
    public void Charged_Staff_holds_no_more_than_the_maximum_Power_Charges()
    {
        if (!Ready) return;
        var s = Charged(1, 1, 0, 3, Two);
        var (stacks, until) = s.ChargedStaff(1.9);
        Assert.Equal(3, stacks);
        Charge(s, 2, 3);
        Use(s, 3, 3.9, skill: SkillAt(1));
        double each = Data(Staff, 1, 0, "charged_staff_buff_duration_per_stack_ms") / 1000.0;
        Assert.Equal((3, Math.Round(until + 2 * each, 6)), (s.ChargedStaff(3.9).Stacks, Math.Round(s.ChargedStaff(3.9).Until, 6)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Charged_Staff_adds_its_lightning_damage_for_each_stack(int level)
    {
        if (!Ready) return;
        var s = Charged(level, 1, 0, 3, Two);
        Assert.Equal((3 * Data(Staff, level, 0, "charged_staff_attack_minimum_added_lightning_damage_per_stack"),
            3 * Data(Staff, level, 0, "charged_staff_attack_maximum_added_lightning_damage_per_stack")), ((int, int))Call(s, "StaffLightning", 1.9)!);
        Assert.Equal((0, 0), ((int, int))Call(s, "StaffLightning", 100.0)!);
        // The hit itself grows by it.
        double Hit(int seed, int charges)
        {
            var f = Charged(level, seed, 0, charges, Still(203, 200));
            return Use(f, 2, 2.8, target: 0, monsters: 1).First().Life;
        }
        Assert.True(Mean(k => Hit(k, 3)) > Mean(k => Hit(k, 0)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Charged_Staff_sends_a_wave_with_each_quarterstaff_attack(int level)
    {
        if (!Ready) return;
        // In front of the player: near, at the far end, past it; and beside the band.
        double reach = InstanceSessionPoe2.AreaCells(50);
        Poe2Monster[] field = [Still(203, 200), Still(200 + (int)reach - 4, 200), Still(200 + (int)reach + 12, 200), Still(225, 208), Still(225, 222), Still(180, 200)];
        var s = Charged(level, 1, 0, 1, field);
        var lost = Use(s, 2, 2.95, target: 0, monsters: field.Length);
        Assert.Equal([0, 1, 3], lost.Select(l => l.Monster).Distinct().Order());
        Assert.True(lost.First(l => l.Monster == 1).At > lost.First(l => l.Monster == 3).At);       // it spreads
        Assert.Single(lost, l => l.Monster == 1);
        Assert.DoesNotContain(Use(Charged(level, 1, 0, 0, field), 2, 2.95, target: 0, monsters: field.Length), l => l.Monster != 0);
    }

    // The client's picture of the wave, the only triggered action here with numbers of its own: seen in the real client, on the ground.
    [Fact]
    public void The_client_gets_Charged_Staffs_wave_on_the_ground()
    {
        if (!Ready) return;
        List<string> Waves(int charges)
        {
            var s = Charged(1, 1, 0, charges, Still(203, 200), Still(225, 208));
            s.Untried = InstanceSessionPoe2.UntriedFrom("-all");
            var sent = s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 203, 200), 2).ToList();
            sent.AddRange(s.Handle(Convert.FromHexString("01AC00"), 2.05));
            for (double t = 2.05; t < 2.95; t += 1 / 60.0) sent.AddRange(s.Tick(t));
            string id = InstanceSkillsPoe2.TriggeredActionId.ToString("X4");
            return [.. sent.Where(m => m.Length > 40).Select(Convert.ToHexString).Where(m => m.StartsWith(id))];
        }
        Assert.Empty(Waves(0));
        Assert.Contains("C8000000C8000000FFFFFF7F", Assert.Single(Waves(1)));      // where it starts, and the ground's height
    }

    // ---- Mantra of Destruction ----

    static InstanceSessionPoe2 Chanted(int level, int seed, int quality, int combo, params Poe2Monster[] monsters)
    {
        var s = Monk([Palm, Mantra], level, seed, quality, monsters);
        GiveCombo(s, SkillAt(1), combo, 0.9);
        Use(s, 1, 1.9, skill: SkillAt(1));
        return s;
    }

    [Theory]
    [InlineData(1, 0, 8)]
    [InlineData(20, 0, 8)]
    [InlineData(20, 20, 7)]
    public void Mantra_of_Destruction_needs_its_Combo_and_uses_it_up(int level, int quality, int needed)
    {
        if (!Ready) return;
        Assert.False(Chanted(level, 1, quality, needed - 1, Two).MantraReady);
        var s = Chanted(level, 1, quality, needed, Two);
        Assert.True(s.MantraReady);
        Assert.Equal(0, s.Combo(SkillAt(1), 1.9));
        Assert.Contains("mantra_of_destruction", s.BuffsOn(s.PlayerId));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Mantra_of_Destruction_gives_the_next_attack_chaos_damage(int level)
    {
        if (!Ready) return;
        double Hit(int seed, bool chanted, int attack)
        {
            var s = chanted ? Chanted(level, seed, 0, 8, Still(203, 200)) : Monk([Palm, Mantra], level, seed, 0, Still(203, 200));
            var first = Use(s, 2, 3, target: 0, monsters: 1);
            Assert.False(s.MantraReady);
            Assert.DoesNotContain("mantra_of_destruction", s.BuffsOn(s.PlayerId));
            return attack == 1 ? first.Sum(l => l.Life) : Use(s, 3, 4, target: 0, monsters: 1).Sum(l => l.Life);
        }
        double more = 1 + Data(Mantra, level, 0, "mantra_of_destruction_grant_all_damage_%_to_gain_as_chaos_with_attacks") / 100.0;
        Assert.InRange(Mean(k => Hit(k, true, 1), 60) / Mean(k => Hit(k, false, 1), 60), more * 0.93, more * 1.07);
        Assert.InRange(Mean(k => Hit(k, true, 2), 60) / Mean(k => Hit(k, false, 2), 60), 0.93, 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Mantra_of_Destruction_turns_kills_into_Purple_Flames(int level)
    {
        if (!Ready) return;
        var s = Chanted(level, 1, 0, 8, Still(203, 200, life: 1), Still(203, 206));
        Use(s, 2, 3, target: 0, monsters: 1);
        Assert.Equal(1, s.PurpleFlames(3));
        Assert.Contains("purple_breach_flame_buff", s.BuffsOn(s.PlayerId));
        Assert.Equal(Data(Mantra, level, 0, "mantra_of_destruction_purple_flame_all_damage_%_gained_as_chaos"), GainAs(s, "chaos", 3));
        Assert.Equal(0, s.PurpleFlames(3 + Data(Mantra, level, 0, "base_secondary_skill_effect_duration") / 1000.0));
        var plain = Monk([Palm, Mantra], level, 1, 0, Still(203, 200, life: 1));
        Use(plain, 2, 3, target: 0, monsters: 1);
        Assert.Equal(0, plain.PurpleFlames(3));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Strikes_with_the_quarterstaff_build_the_Mantras_Combo(int level)
    {
        if (!Ready) return;
        var s = Monk([Palm, Mantra], level, 1, 0, Still(203, 200));
        Use(s, 1, 2, target: 0);
        Assert.Equal(1, s.Combo(SkillAt(1), 2));
        Use(s, 2, 3, target: 0, skill: Poe2StartingSkills.PunchId);      // the weapon's own attack is a Strike too
        Assert.Equal(2, s.Combo(SkillAt(1), 3));
        Assert.Contains("mantra_of_destruction_tracker", s.BuffsOn(s.PlayerId));
    }
}
