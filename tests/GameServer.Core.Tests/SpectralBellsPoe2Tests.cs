using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a hit on a bell of Hollow Focus sets off (InstanceSessionPoe2.SpectralBells.cs), and Combo from what is no strike.</summary>
public class SpectralBellsPoe2Tests
{
    const string Palm = "KillingPalmPlayer", Focus = "HollowFocusPlayer", Bell = "TempestBellPlayer", Thunder = "FallingThunderPlayer";
    const string AnyHit = "can_gain_combo_from_any_attack_hit";
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    // Bells of the skill at these cells and nowhere else.
    static void PutBells(InstanceSessionPoe2 s, double now, params (int X, int Y)[] cells)
    {
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var standing = (System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_standing", hidden)!.GetValue(s)!;
        for (double t = now - 12; t < now; t += 1 / 30.0) s.Tick(t);
        WornStats.Set(s, "_nextBell", double.PositiveInfinity);   // no further one at a rolled cell while the test runs
        Assert.True(standing.Count >= cells.Length, $"{standing.Count} bells");
        while (standing.Count > cells.Length) standing.RemoveAt(0);
        for (int k = 0; k < cells.Length; k++) standing[k]!.GetType().GetField("<Cell>k__BackingField", hidden)!.SetValue(standing[k], cells[k]);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 1)]
    [InlineData(1, 2)]
    [InlineData(20, 2)]
    public void Killing_Palm_culls_the_bells_for_a_Power_Charge_each_and_dashes_to_the_next(int level, int bells)
    {
        if (!Ready) return;
        var s = Monk([Palm, Focus], level, 1, 0, Still(330, 200));
        // The second within the dash (65 cells) and out of the first one's shockwave, which would destroy it without a cull: 23 units and the
        // bell's own size are 31 cells.
        PutBells(s, 13, [.. new[] { (205, 200), (245, 200) }.Take(bells)]);
        s.Handle(PresetWorldPoe2.UseAt(SkillAt(0), 5, 0), 13);
        s.Handle(Convert.FromHexString("01AC00"), 13.02);
        for (double t = 13.03; t < 15; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(bells, s.Charges(ChargeTypePoe2.Power, 15));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_hit_on_a_bell_is_a_critical_hit(bool bell)
    {
        if (!Ready) return;
        var s = Supported([Palm, Focus], "SupportBlazingCriticalPlayer", 1, 1, Still(330, 200));
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.999);
        PutBells(s, 13, bell ? [(205, 200)] : []);
        s.Handle(PresetWorldPoe2.UseAt(SkillAt(0), 5, 0), 13);
        s.Handle(Convert.FromHexString("01AC00"), 13.02);
        for (double t = 13.03; t < 14.2; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(bell, s.CombatStats(14.2).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire_with_attacks") > 0);
    }

    // Martial Master, "Gain Combo from all Attack Hits".
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void A_bells_shockwave_gives_Combo_to_a_Martial_Master(bool master, int combo)
    {
        if (!Ready) return;
        var s = Monk([Palm, Focus, Bell], 20, 1, 0, Still(212, 200), Still(212, 203));
        if (master) s.BonusPlayerStats[AnyHit] = 1;
        PutBells(s, 13, (205, 200));
        int life = s.MonsterLife(0);
        var standing = (System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_standing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
        Call(s, "StrikeStanding", standing[0], 0, 0, 13.0);
        Assert.True(s.MonsterLife(0) < life);
        Assert.Equal(combo, s.Combo(SkillAt(2), 13.01));
    }

    [Theory]
    [InlineData(false, 3, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 3, 1)]
    public void A_uses_projectiles_give_a_Martial_Master_one_Combo(bool master, int charges, int combo)
    {
        if (!Ready) return;
        var s = Monk([Thunder, Bell], 20, 1, 0, Still(262, 200));   // out of the slam's reach
        if (master) s.BonusPlayerStats[AnyHit] = 1;
        if (charges > 0) Charge(s, charges, 0.9);
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(SkillAt(0), 30, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        for (double t = 1.03; t < 4; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(charges > 0, s.MonsterLife(0) < life);
        Assert.Equal(combo, s.Combo(SkillAt(1), 4));
    }
}
