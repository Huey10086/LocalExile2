using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The defences among Pale Sovereign's Demand's affinities (InstanceSessionPoe2.AffinityDefences.cs), each with and without its
/// stat and by the amount its text and the client's calculators say.</summary>
public class AffinityDefencesPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Of(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static (InstanceSessionPoe2 S, double At) World(params (string, int)[] stats) => Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5) },
        Of([("base_maximum_life", 1000), ("base_maximum_energy_shield", 1000), .. stats]));
    static int Stat(InstanceSessionPoe2 s, string id, double t) => s.CombatStats(t).GetValueOrDefault(id);
    static void Parts(InstanceSessionPoe2 s, params (Poe2DamageType Type, int Amount)[] parts) => WornStats.Set(s, "_playerHitParts", parts);

    // A body armour whose base has that defence alone.
    static string Body(string tag) => PresetWorldPoe2.Items.Values.Where(i => i.ClassName == "Body Armour" && i.DropLevel > 0 && i.Tags?.Contains(tag) == true)
        .OrderBy(i => i.DropLevel).ThenBy(i => i.Row).First().Id;

    static void Wear(InstanceSessionPoe2 s, string tag, double t)
    {
        var (result, _) = s.Arrange("wear", t, Body(tag));
        Assert.True(result.Ok, result.Text);
    }

    [Fact]
    public void Two_elements_are_taken_as_the_third()
    {
        if (Off) return;
        World();
        (Poe2DamageType, int)[] hit = [(Poe2DamageType.Physical, 1000), (Poe2DamageType.Fire, 1000), (Poe2DamageType.Cold, 1000), (Poe2DamageType.Lightning, 1000), (Poe2DamageType.Chaos, 1000)];
        foreach (var (stat, to) in new[] { ("cold_and_lightning_hit_and_dot_damage_%_taken_as_fire", Poe2DamageType.Fire),
            ("fire_and_lightning_hit_and_dot_damage_%_taken_as_cold", Poe2DamageType.Cold), ("fire_and_cold_hit_and_dot_damage_%_taken_as_lightning", Poe2DamageType.Lightning) })
            Assert.Equal(hit.Select(p => (p.Item1, p.Item1 == to ? 1100 : p.Item1 is Poe2DamageType.Physical or Poe2DamageType.Chaos ? 1000 : 950)),
                Poe2PassiveStats.TakenAs(Of((stat, 5)), hit));
    }

    [Fact]
    public void Evasion_after_a_deflected_hit_and_by_the_lightning_taken()
    {
        if (Off) return;
        var (s, t) = World(("evasion_rating_+_if_you_have_deflected_a_hit_recently", 400), ("evasion_rating_+_per_50_lightning_damage_taken_from_enemy_hits_recently", 5));
        int plain = Stat(s, "base_evasion_rating", t);
        WornStats.Set(s, "_deflectedAt", t);
        Assert.Equal(plain + 400, Stat(s, "base_evasion_rating", t + 1));
        Assert.Equal(plain, Stat(s, "base_evasion_rating", t + 4.1));
        Parts(s, (Poe2DamageType.Lightning, 120), (Poe2DamageType.Fire, 500));
        Call(s, "AffinitiesAfterHit", 620, t + 5);
        Assert.Equal(plain + 10, Stat(s, "base_evasion_rating", t + 5.5));     // two whole fifties
        Assert.Equal(plain, Stat(s, "base_evasion_rating", t + 9.1));
    }

    [Fact]
    public void Regeneration_and_recharge_by_what_is_missing()
    {
        if (Off) return;
        var (s, t) = World(("mana_regeneration_rate_+%_per_10%_missing_mana", 3), ("energy_shield_recharge_rate_+%_per_5%_missing_energy_shield", 3));
        int mana = (int)WornStats.Get(s, "_maximumMana")!, shield = (int)WornStats.Get(s, "_maximumEnergyShield")!;
        Assert.True(mana > 0 && shield >= 1000);
        s.SetPools(mana: mana, shield: shield);
        var (rate, recharge) = (Stat(s, "mana_regeneration_rate_+%", t), Stat(s, "energy_shield_recharge_rate_+%", t));
        s.SetPools(mana: mana * 44 / 100, shield: shield * 44 / 100);
        Assert.Equal((rate + 5 * 3, recharge + 11 * 3), (Stat(s, "mana_regeneration_rate_+%", t + 0.01), Stat(s, "energy_shield_recharge_rate_+%", t + 0.01)));
    }

    [Fact]
    public void Armour_meets_elements_for_each_low_resistance()
    {
        if (Off) return;
        const string stat = "x%_of_armour_applies_to_elemental_damage_per_elemental_resistance_below_50%";
        int Share(params (string, int)[] stats) { var (s, t) = World([(stat, 20), .. stats]); return (int)Call(s, "ArmourSharePerLowResistance", s.CombatStats(t), t)!; }
        Assert.Equal((60, 40, 0), (Share(), Share(("base_fire_damage_resistance_%", 200)), Share(("base_resist_all_elements_%", 200))));
        int Left(Poe2DamageType type, params (string, int)[] stats) { var (s, t) = World([("base_physical_damage_reduction_rating", 5000), .. stats]); return (int)Call(s, "MitigatePart", type, 1000, t)!; }
        Assert.True(Left(Poe2DamageType.Cold, (stat, 20)) < Left(Poe2DamageType.Cold));
        Assert.Equal(Left(Poe2DamageType.Chaos), Left(Poe2DamageType.Chaos, (stat, 20)));
    }

    [Fact]
    public void Curses_lower_no_elemental_resistance()
    {
        if (Off) return;
        int Lowered(string lowers, Poe2DamageType type, params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            int before = (int)Call(s, "PlayerResistanceLocked", type, t)!;
            Assert.NotEmpty(s.CursePlayer(InstanceSessionPoe2.ElementalWeaknessCurse, 10, [(lowers, -30)], t).ToList());
            return before - (int)Call(s, "PlayerResistanceLocked", type, t)!;
        }
        (string, int) stat = ("elemental_resistance_cannot_be_lowered_by_curses", 1);
        Assert.Equal((30, 0), (Lowered("elemental_resistance_%_from_curse", Poe2DamageType.Fire), Lowered("elemental_resistance_%_from_curse", Poe2DamageType.Fire, stat)));
        Assert.Equal(30, Lowered("base_chaos_damage_resistance_%", Poe2DamageType.Chaos, stat));
    }

    [Fact]
    public void Low_life_brings_the_life_back_once_in_thirty_seconds_and_cures()
    {
        if (Off) return;
        var (s, t) = World(("recover_%_maximum_life_over_10_seconds_on_reaching_low_life_once_per_30_seconds", 100), ("remove_all_damaging_ailments_when_you_reach_low_life", 1));
        int life = (int)WornStats.Get(s, "_maximumLife")!;
        void Reach(double at)
        {
            s.SetPools(life: life);
            Call(s, "OnReachingLowLife", Call(s, "PassiveStatBag"), at);
            s.SetPools(life: life * 3 / 10);
            Call(s, "ApplyBuff", InstanceSessionPoe2.DefaultPlayerId, "bleeding", 100.0, at);
            Call(s, "ApplyBuff", InstanceSessionPoe2.DefaultPlayerId, "chilled", 100.0, at);
            Call(s, "OnReachingLowLife", Call(s, "PassiveStatBag"), at + 0.1);
            Assert.False(s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "bleeding", at + 0.1));
            Assert.True(s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "chilled", at + 0.1));     // no damaging one
        }
        Reach(t);
        Assert.Equal(life, s.RecoupLeft, 1.0);
        Reach(t + 20);
        Assert.Equal(life, s.RecoupLeft, 1.0);
        Reach(t + 31);
        Assert.Equal(2 * life, s.RecoupLeft, 1.0);
    }

    [Fact]
    public void Worn_armour_gives_guard_every_eight_seconds()
    {
        if (Off) return;
        var (s, t) = World(("gain_%_of_armour_on_equipped_items_as_guard_for_8_seconds_every_8_seconds", 100));
        Wear(s, "str_armour", t);
        int armour = (((int Armour, int Evasion, int EnergyShield))Call(s, "WornDefences", Poe2Equipment.BodyArmourRow)!).Armour;
        Assert.True(armour > 0);
        Assert.Equal(0, s.PlayerGuard(Bench.Play(s, t, t + 7.8)));
        Assert.Equal(armour, s.PlayerGuard(Bench.Play(s, t + 7.8, t + 8.3)));
    }

    [Fact]
    public void A_deflected_hit_gives_life_by_the_worn_evasion()
    {
        if (Off) return;
        var (s, t) = World(("recover_%_of_evasion_rating_on_equipped_items_as_life_over_4_seconds_when_you_deflect", 200));
        Wear(s, "dex_armour", t);
        int evasion = (((int Armour, int Evasion, int EnergyShield))Call(s, "WornDefences", Poe2Equipment.BodyArmourRow)!).Evasion;
        Assert.True(evasion > 0);
        Call(s, "AffinitiesAfterHit", 10, t);
        Assert.Equal(0, s.RecoupLeft);
        WornStats.Set(s, "_hitDeflected", true);
        Call(s, "AffinitiesAfterHit", 10, t);
        Assert.Equal(2 * evasion, s.RecoupLeft, 0.001);
    }

    [Fact]
    public void All_worn_armour_of_one_kind_quickens()
    {
        if (Off) return;
        (string, int) sooner = ("energy_shield_recharge_delay_+_ms_if_all_equipped_armour_items_grant_energy_shield", -300), faster = ("movement_speed_+%_if_all_equipped_armour_items_grant_evasion", 5);
        double Delay(string? tag, params (string, int)[] stats) { var (s, t) = World(stats); if (tag is not null) Wear(s, tag, t); return (double)Call(s, "RechargeDelay", t + 1)!; }
        Assert.Equal(-0.3, Delay("int_armour", sooner) - Delay("int_armour"), 1e-6);
        Assert.Equal(Delay("str_armour"), Delay("str_armour", sooner), 1e-6);
        Assert.Equal(Delay(null), Delay(null, sooner), 1e-6);
        int Speed(string? tag, params (string, int)[] stats) { var (s, t) = World(stats); if (tag is not null) Wear(s, tag, t);
            return ((IEnumerable<(string Stat, uint, int Value)>)Call(s, "SheetGrants", Call(s, "PassiveStatBag"))!).Where(g => g.Stat == "base_movement_velocity_+%").Sum(g => g.Value); }
        Assert.Equal((5, 0, 0, 0), (Speed("dex_armour", faster), Speed("dex_armour"), Speed("str_armour", faster), Speed(null, faster)));
    }

    [Fact]
    public void Low_pools_count_as_full()
    {
        if (Off) return;
        (int, int) Full(int percent, params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            s.SetPools(life: (int)WornStats.Get(s, "_maximumLife")! * percent / 100, mana: (int)WornStats.Get(s, "_maximumMana")! * percent / 100);
            return ((int)Call(s, "PlayerStateLocked", "virtual_on_full_life", t)!, (int)Call(s, "PlayerStateLocked", "on_full_mana", t)!);
        }
        (string, int)[] both = [("you_count_as_full_life_while_on_low_life", 1), ("you_count_as_full_mana_while_on_low_mana", 1)];
        Assert.Equal(((1, 1), (0, 0), (0, 0)), (Full(30, both), Full(30), Full(60, both)));
    }

    [Fact]
    public void Low_life_defends_with_half_more_armour()
    {
        if (Off) return;
        double Times(int percent, params (string, int)[] stats) { var (s, t) = World(stats); s.SetPools(life: (int)WornStats.Get(s, "_maximumLife")! * percent / 100); return s.DefendsWithNow(0, false, t); }
        (string, int) stat = ("defend_with_%_armour_while_on_low_life", 150);
        Assert.Equal((1.5, 1.0, 1.0), (Times(30, stat), Times(60, stat), Times(30)));
    }

    [Fact]
    public void Physical_damage_is_recouped_as_energy_shield()
    {
        if (Off) return;
        int Gained(Poe2DamageType type, params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            Bench.Play(s, t, t);
            s.SetPools(shield: 0, lostAt: t);
            Parts(s, (type, 1000));
            Call(s, "NoteRecoup", 1000, t);
            Bench.Play(s, t, t + 2);
            return (int)WornStats.Get(s, "_playerEnergyShield")!;
        }
        (string, int) stat = ("recoup_%_physical_damage_as_energy_shield", 100);
        Assert.InRange(Gained(Poe2DamageType.Physical, stat), 240, 260);     // two of eight seconds
        Assert.Equal((0, 0), (Gained(Poe2DamageType.Physical), Gained(Poe2DamageType.Fire, stat)));
    }

    [Fact]
    public void No_light_stun_while_attacking()
    {
        if (Off) return;
        var (s, t) = World();
        Assert.False((bool)Call(s, "AttackingNow", t)!);
        WornStats.Set(s, "_attackedAt", t);
        WornStats.Set(s, "_attackFreeAt", t + 1);
        Assert.True((bool)Call(s, "AttackingNow", t + 0.5)!);
        Assert.False((bool)Call(s, "AttackingNow", t + 1)!);

        bool Stunned(params (string, int)[] stats)
        {
            var (p, at) = World(stats);
            p.StunRandom = new ItemWorldPoe2.Always(0);
            WornStats.Set(p, "_attackedAt", at);
            WornStats.Set(p, "_attackFreeAt", at + 1);
            Call(p, "StunPlayer", -1, 600, new Poe2Monsters.Attack(600, 600, 2000, 7, 21391, 26777), at + 0.1, true);
            return p.PlayerStunned(at + 0.11);
        }
        Assert.Equal((true, false), (Stunned(), Stunned(("cannot_be_light_stunned_while_attacking", 1))));
    }

    static readonly byte[] DodgeUse = Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8");

    [Fact]
    public void A_roll_cures_an_ailment_and_is_not_slowed()
    {
        if (Off) return;
        var (s, t) = World(("remove_random_ailment_when_you_dodge_roll_if_not_dodge_rolled_recently", 1), ("slows_have_no_potency_on_you_while_dodge_rolling", 1));
        bool Bleeds(double at) => s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "bleeding", at);
        Call(s, "ApplyBuff", InstanceSessionPoe2.DefaultPlayerId, "bleeding", 100.0, t);
        s.HinderPlayer(t).ToList();
        Assert.Equal(-30, s.PlayerMovementSlow(t));
        s.Handle(DodgeUse, t + 0.1);
        Assert.True(s.Rolling(t + 0.2));
        Assert.False(Bleeds(t + 0.2));
        Assert.Equal(0, s.PlayerMovementSlow(t + 0.2));
        Bench.Play(s, t + 0.2, t + 2);
        Call(s, "ApplyBuff", InstanceSessionPoe2.DefaultPlayerId, "bleeding", 100.0, t + 2);
        s.Handle(DodgeUse, t + 2.1);
        Assert.True(s.Rolling(t + 2.2));
        Assert.True(Bleeds(t + 2.2));                 // the last roll was under four seconds ago
    }
}
