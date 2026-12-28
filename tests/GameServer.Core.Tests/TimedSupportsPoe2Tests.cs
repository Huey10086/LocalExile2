using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The supports that give the player a buff for a time (Ice Bite, Innervate, Thrill of the Kill, Arcane Surge) and those of
/// charges (Charge Profusion, Perpetual Charge), with the real gem data (InstanceSessionPoe2.SupportBuffs.cs).</summary>
public class TimedSupportsPoe2Tests
{
    const string Cold = "non_skill_base_all_damage_%_to_gain_as_cold", Lightning = "non_skill_base_all_damage_%_to_gain_as_lightning";

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name).Hash;

    static InstanceSessionPoe2 World(string skill, int level, string? support, uint life, MonsterRarity rarity = MonsterRarity.Normal, bool freeMana = true)
    {
        List<SavedGem> gems = [new(Hash(skill), level, 0)];
        if (support is not null) gems.Add(new(Hash(support), 1, 0, 0));
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(208, 200, life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, gems, [monster]);
        s.CombatRules = true;
        if (freeMana) s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    static void Cast(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 208, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
    }

    // Casts until `met`; when that was (NaN: never).
    static double Until(InstanceSessionPoe2 s, Func<double, bool> met, double end = 60)
    {
        int frame = 0;
        for (double t = 0.2; t < end; t += 0.02)
        {
            if (frame++ % 75 == 0) Cast(s, t);
            s.Tick(t);
            if (met(t)) return t;
        }
        return double.NaN;
    }

    static int Mana(InstanceSessionPoe2 s) => (int)Field(s, "_playerMana")!;

    static object? Field(object of, string name) =>
        of.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.GetValue(of);

    // When the monster's shock ends; `set`: from now on.
    static double ShockUntil(InstanceSessionPoe2 s, double? set = null)
    {
        object ailment = WornStats.Call(s, "SpellAilmentOf", 0)!;
        if (set is { } until) ailment.GetType().GetField("ShockUntil")!.SetValue(ailment, until);
        return (double)Field(ailment, "ShockUntil")!;
    }

    static int Has(InstanceSessionPoe2 s, string stat) => s.PassiveStatBag().GetValueOrDefault(stat);

    // `stat` is `value` from `from` for `seconds`, then as before.
    static void Lasts(InstanceSessionPoe2 s, string stat, int value, double from, double seconds)
    {
        Assert.Equal(value, Has(s, stat));
        for (double t = from; t < from + seconds - 0.05; t += 0.05) s.Tick(t);
        Assert.Equal(value, Has(s, stat));
        s.Tick(from + seconds + 0.05);
        Assert.Equal(0, Has(s, stat));
    }

    [Theory]
    [InlineData("Ice Bite I", MonsterRarity.Normal, 25, 6)]
    [InlineData("Ice Bite II", MonsterRarity.Normal, 30, 6)]
    [InlineData("Ice Bite I", MonsterRarity.Unique, 25, 9)]
    [InlineData("Ice Bite II", MonsterRarity.Unique, 30, 9)]
    public void Ice_Bite_gives_cold_for_a_time_when_its_skill_freezes(string support, MonsterRarity rarity, int value, double seconds)
    {
        if (!Ready) return;
        var s = World("Ice Nova", 20, support, 9_000, rarity);
        double at = Until(s, t => s.IsMonsterFrozen(0, t));
        Assert.False(double.IsNaN(at), $"never frozen, life {s.MonsterLife(0)}");
        Lasts(s, Cold, value, at, seconds);
        var other = World("Ice Nova", 20, null, 9_000, rarity);
        Assert.False(double.IsNaN(Until(other, t => other.IsMonsterFrozen(0, t))));
        Assert.Equal(0, Has(other, Cold));
        SupportProof.Of(support, ["support_ice_bite_buff_grant_%_added_cold_attack_damage", "support_ice_bite_base_buff_duration",
            .. rarity == MonsterRarity.Unique ? new[] { "support_ice_bite_vs_unique_buff_duration_+%_final" } : []]);
    }

    [Fact]
    public void Innervate_gives_lightning_for_five_seconds_when_its_skill_shocks()
    {
        if (!Ready) return;
        var s = World("Arc", 20, "Innervate", 200_000);
        s.BonusPlayerStats["shock_chance_+%"] = 100_000;
        double at = Until(s, _ => Has(s, Lightning) > 0);
        Assert.False(double.IsNaN(at), $"never shocked, life {s.MonsterLife(0)}");
        Assert.True(ShockUntil(s) > at);
        Lasts(s, Lightning, 25, at, 5);
        SupportProof.Of("Innervate", "support_innervate_buff_grant_%_added_lightning_attack_damage", "support_innervate_buff_base_duration_ms");
    }

    [Theory]
    [InlineData("Thrill of the Kill I", true, 25, 0)]
    [InlineData("Thrill of the Kill II", true, 25, 40)]
    [InlineData("Thrill of the Kill I", false, 0, 0)]
    public void Thrill_of_the_Kill_needs_a_culled_and_shocked_target(string support, bool shocked, int lightning, int chance)
    {
        if (!Ready) return;
        var s = World("Fireball", 20, support, 1_000_000);
        if (shocked) ShockUntil(s, 100);
        var m = s.GemModifiers(InstanceGemsPoe2.GemSkillId(0)).Copy();   // the skill's own are kept for its next uses
        s.LeaveMonsterLife(0, 200_000);   // under a normal monster's 35 %
        m.CullsAll = true;   // the culling is another support's
        WornStats.Call(s, "AfterSupportedHit", m, 0, 200_000, 0.2, 1.0);
        Assert.Equal(lightning, Has(s, Lightning));
        Assert.Equal(chance, Has(s, "shock_chance_+%"));
        if (!shocked) return;
        Lasts(s, Lightning, 25, 0.2, 8);
        SupportProof.Of(support, ["support_thrill_of_the_kill_buff_grant_%_added_lightning_damage", "support_thrill_of_the_kill_buff_base_duration_ms",
            .. chance > 0 ? new[] { "support_thrill_of_the_kill_buff_shock_chance_+%" } : []]);
    }

    [Fact]
    public void A_gained_quarter_is_a_quarter_more_damage()
    {
        if (!Ready) return;
        int Dealt(bool gain)
        {
            var s = World("Ice Nova", 20, null, 10_000_000);
            if (gain) WornStats.Call(s, "GrantSupportBuff", 0u, "ice_bite", 6.0, 0.1, new (string, uint, int)[] { (Cold, 17450, 25) });
            Cast(s, 0.2);
            for (double t = 0.2; t < 3; t += 0.02) s.Tick(t);
            return 10_000_000 - s.MonsterLife(0);
        }
        int plain = Dealt(false);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(1.25, Dealt(true) / (double)plain, 2);
    }

    [Fact]
    public void Arcane_Surge_comes_when_its_skill_has_cost_40_percent_of_the_mana()
    {
        if (!Ready) return;
        var s = World("Ice Nova", 20, "Arcane Surge", 10_000_000, freeMana: false);
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        int maximum = s.Sheet.MaximumMana, part = maximum / 5;
        double plain = (double)WornStats.Call(s, "ManaRegenFactor", 1.0)!;
        WornStats.Call(s, "SpentOnArcaneSurge", skill, part, 1.0);
        Assert.Equal(0, Has(s, "base_cast_speed_+%"));
        WornStats.Call(s, "SpentOnArcaneSurge", skill, part + 5, 1.0);
        Assert.Equal(15, Has(s, "base_cast_speed_+%"));
        Assert.Equal(1.2, (double)WornStats.Call(s, "ManaRegenFactor", 1.0)! / plain, 6);
        Lasts(s, "base_cast_speed_+%", 15, 1, 8);
        // Counted anew.
        WornStats.Call(s, "SpentOnArcaneSurge", skill, part, 10.0);
        Assert.Equal(0, Has(s, "base_cast_speed_+%"));
    }

    [Fact]
    public void Arcane_Surge_counts_the_mana_the_casts_cost()
    {
        if (!Ready) return;
        var s = World("Ice Nova", 20, "Arcane Surge", 10_000_000, freeMana: false);
        int before = Mana(s), spent = 0;
        double at = double.NaN;
        for (int n = 0; n < 40 && double.IsNaN(at); n++)
        {
            int mana = Mana(s);
            Cast(s, 0.2 + n * 2);
            spent += Math.Max(0, mana - Mana(s));
            if (Has(s, "base_cast_speed_+%") > 0) at = n;
            else Assert.True(spent * 100L < 40L * s.Sheet.MaximumMana, $"{spent} spent and no surge");
            for (double t = 0.22 + n * 2; t < 2 + n * 2; t += 0.05) s.Tick(t);
        }
        Assert.False(double.IsNaN(at), $"no surge after {spent} of {before}");
        Assert.True(spent * 100L >= 40L * s.Sheet.MaximumMana);
        SupportProof.Of("Arcane Surge", "support_arcane_surge_base_duration_ms", "support_arcane_surge_gain_buff_on_%_of_maximum_mana_use_threshold");
    }

    [Fact]
    public void Charge_Profusion_adds_a_charge_to_three_gains_in_ten()
    {
        if (!Ready) return;
        var s = World("Ice Nova", 20, null, 1000);
        double Average(params (string, int)[] stats)
        {
            int all = 0;
            var skill = stats.ToDictionary(x => x.Item1, x => x.Item2);
            for (int n = 0; n < 3000; n++)
            {
                WornStats.Call(s, "GainChargesWithStats", ChargeTypePoe2.Frenzy, 1, 1.0, null, skill);
                foreach (var type in Enum.GetValues<ChargeTypePoe2>()) all += s.TakeAllCharges(type, 1.0);
            }
            return all / 3000.0;
        }
        Assert.Equal(1, Average());
        Assert.InRange(Average(("chance_to_gain_1_more_charge_%", 30)), 1.27, 1.33);
        Assert.InRange(Average(("chance_to_gain_1_more_charge_%", 30), ("chance_to_gain_1_more_random_charge_%", 15)), 1.41, 1.49);
    }

    [Fact]
    public void Perpetual_Charge_leaves_a_quarter_of_the_charges_and_counts_them_all()
    {
        if (!Ready) return;
        var s = World("Ice Nova", 20, null, 1000);
        int kept = 0;
        for (int n = 0; n < 2000; n++)
        {
            s.GainCharges(ChargeTypePoe2.Power, 3, 1.0);
            _ = s.ConsumeCharges(ChargeTypePoe2.Power, int.MaxValue, 1.0, out int taken, 25).ToList();
            Assert.Equal(3, taken);
            kept += s.TakeAllCharges(ChargeTypePoe2.Power, 1.0);
        }
        Assert.InRange(kept / 6000.0, 0.23, 0.27);
    }
}

file static class Charges
{
    internal static int TakeAllCharges(this InstanceSessionPoe2 s, ChargeTypePoe2 type, double now)
    {
        _ = s.ConsumeCharges(type, int.MaxValue, now, out int taken).ToList();
        return taken;
    }
}
