using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;
using Outcome = GameServer.Core.Protocol.Instance.InstanceSessionPoe2.DefenceOutcome;

namespace GameServer.Core.Tests;

/// <summary>What unique helmets, body armours, gloves and boots change of a hit on the player and of the resistances
/// (InstanceSessionPoe2.UniqueArmour.cs), each with its stat and without it. The amounts are the texts', worked out here; where the
/// client has a calculator its result (scripts/re/poe2/client_calc.py) is the one expected.</summary>
public class UniqueArmourHitsPoe2Tests
{
    internal static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    internal static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    // Space, the dodge roll (SprintPoe2Tests).
    internal static readonly byte[] DodgeUse = Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8");
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";

    // A character of level 100 without gear beside a zombie whose hits are of one type; no chance under 100 % comes off.
    internal static InstanceSessionPoe2 Arena(Poe2DamageType type = Poe2DamageType.Physical, IReadOnlyDictionary<string, int>? hit = null, int life = 10_000,
        int shield = 0, int accuracy = 100, Accounts.SavedItem? item = null, params (string, int)[] stats)
    {
        var s = ItemWorldPoe2.World(item is null ? [] : [item], monsters: ItemWorldPoe2.Dummies(new(60, 20, 600, 10, Accuracy: accuracy, 0, 0), (205, 200), (260, 200)));
        s.BonusSpirit = 1000;
        s.HitTypes = new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
            { [Zombie] = new(new("test", new Dictionary<Poe2DamageType, int> { [type] = 100 }, hit ?? new Dictionary<string, int>()), null) });
        s.PlayerAilments = true;
        s.MaimRandom = new ItemWorldPoe2.Always(0.999999);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.Tick(0.9);
        if (item is not null) s.Tick(0.95);
        WornStats.Set(s, "_maximumLife", Math.Max(20_000, life));
        if (shield > 0) WornStats.Set(s, "_maximumEnergyShield", 1000);
        s.SetPools(life: life, shield: shield);
        return s;
    }

    internal static (int Life, int Shield) Struck(InstanceSessionPoe2 s, int damage = 1000, double at = 1, int least = -1)
    {
        var (life, shield) = (s.PlayerLife, s.PlayerEnergyShield);
        // As every monster's hit does: the damage, then the fall of one who sprints.
        WornStats.Call(s, "DamageCarryingStun", WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(least < 0 ? damage : least, damage, 1000, 7, 21391, 26777), at, 0, false));
        return (life - s.PlayerLife, shield - s.PlayerEnergyShield);
    }

    internal static int Taken(Poe2DamageType type, params (string, int)[] stats) => Struck(Arena(type, stats: stats)).Life;
    internal static int Charges(InstanceSessionPoe2 s, ChargeTypePoe2 type, double at) => ((SkillChargesPoe2)SkillsEastWorldPoe2.Field(s, "_charges")!).Count(type, at);

    [Fact]
    public void Damage_of_a_hit_is_taken_as_another_type()
    {
        if (Off) return;
        // Lightning resistance 60 in all: the penalty of an area of level 60 is 50, on every element.
        (string, int) resistance = ("base_lightning_damage_resistance_%", 110);
        Assert.Equal(1000, Taken(Poe2DamageType.Physical, resistance));
        Assert.Equal(1000 - 300 + 120, Taken(Poe2DamageType.Physical, resistance, ("physical_damage_taken_%_as_lightning", 30)));
        Assert.Equal(1000 - 500 + 200, Taken(Poe2DamageType.Physical, resistance, ("physical_damage_taken_%_as_lightning", 50)));
        Assert.Equal(1500, Taken(Poe2DamageType.Fire));
        Assert.Equal(1000, Taken(Poe2DamageType.Fire, ("base_fire_hit_damage_taken_%_as_physical", 100)));
        Assert.Equal(1500, Taken(Poe2DamageType.Cold, ("base_fire_hit_damage_taken_%_as_physical", 100)));
    }

    [Theory]
    [InlineData(Poe2DamageType.Physical)]
    [InlineData(Poe2DamageType.Fire)]
    [InlineData(Poe2DamageType.Cold)]
    [InlineData(Poe2DamageType.Lightning)]
    [InlineData(Poe2DamageType.Chaos)]
    public void Damage_of_a_type_is_avoided_by_its_chance(Poe2DamageType type)
    {
        if (Off) return;
        int whole = Taken(type);
        Assert.True(whole >= 1000);
        foreach (int chance in new[] { 10, 30 })
            foreach (var avoided in Enum.GetValues<Poe2DamageType>())
            {
                int At(double roll)
                {
                    var s = Arena(type, stats: ($"avoid_{avoided.ToString().ToLowerInvariant()}_damage_%", chance));
                    s.CombatRandom = new ItemWorldPoe2.Always(roll);
                    return Struck(s).Life;
                }
                Assert.Equal(avoided == type ? 0 : whole, At(chance / 100.0 - 0.005));
                Assert.Equal(whole, At(chance / 100.0 + 0.005));
            }
    }

    [Fact]
    public void Projectiles_are_avoided_by_their_chance_and_blows_are_not()
    {
        if (Off) return;
        Outcome At(double roll, bool projectile, int value)
        {
            var s = Arena(accuracy: 1_000_000, stats: ("base_avoid_projectiles_%_chance", value));
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            return (Outcome)WornStats.Call(s, "AvoidHit", 0, 1.0, projectile)!;
        }
        Assert.Equal((Outcome.Evaded, Outcome.Hit), (At(0.325, true, 33), At(0.335, true, 33)));
        Assert.Equal((Outcome.Hit, Outcome.Hit), (At(0.325, false, 33), At(0.325, true, 0)));
    }

    [Fact]
    public void A_dodge_roll_avoids_every_hit_until_its_end()
    {
        if (Off) return;
        int During(double after, int value)
        {
            var s = Arena(stats: ("dodge_roll_can_avoid_all_damage", value));
            s.Handle(DodgeUse, 1);
            return Struck(s, at: 1 + after).Life;
        }
        Assert.Equal((0, 1000), (During(0.1, 1), During(0.1, 0)));
        Assert.Equal(1000, During(3, 1));
    }

    [Fact]
    public void An_unlucky_physical_roll_leaves_the_other_types()
    {
        if (Off) return;
        int At(Poe2DamageType type, int value)
        {
            var s = Arena(type, stats: ("enemies_extra_damage_rolls_with_physical_damage", value));
            WornStats.Set(s, "_random", new InTurn(0.9, 0.1));
            return Struck(s, 999, least: 0).Life;
        }
        Assert.Equal((900, 100), (At(Poe2DamageType.Physical, 0), At(Poe2DamageType.Physical, -1)));
        Assert.Equal(At(Poe2DamageType.Fire, 0), At(Poe2DamageType.Fire, -1));
    }

    sealed class InTurn(params double[] rolls) : SteadyRandom(1)
    {
        int _n;
        protected override double Sample() => rolls[_n++ % rolls.Length];
        public override double NextDouble() => Sample();
        public override int Next(int max) => (int)(Sample() * max);
        public override int Next(int min, int max) => min + (int)(Sample() * (max - min));
    }

    [Fact]
    public void Prevented_physical_damage_is_recouped()
    {
        if (Off) return;
        (int Taken, int Back) Of(int value, int armour)
        {
            var s = Arena(stats: [("physical_damage_prevented_recouped_as_life_%", value), ("base_physical_damage_reduction_rating", armour)]);
            int taken = Struck(s).Life, low = s.PlayerLife;
            Bench.Play(s, 1, 14);
            return (taken, s.PlayerLife - low);
        }
        var (plain, with, bare) = (Of(0, 10_000), Of(50, 10_000), Of(50, 0));
        Assert.True(plain.Taken is > 100 and < 900 && plain.Taken == with.Taken, $"{plain} {with}");
        Assert.Equal((1000 - plain.Taken) / 2.0, with.Back - plain.Back, 1.01);
        Assert.Equal(plain.Back, bare.Back);
    }

    [Fact]
    public void Less_damage_is_taken_until_the_first_hit_in_four_seconds()
    {
        if (Off) return;
        var s = Arena(stats: ("damage_taken_+%_if_not_hit_recently_final", -20));
        Assert.Equal(800, Struck(s).Life);
        Assert.Equal(1000, Struck(s, at: 1.5).Life);
        Assert.Equal(1000, Struck(s, at: 5.4).Life);
        Assert.Equal(800, Struck(s, at: 9.5).Life);
        Assert.Equal(1000, Taken(Poe2DamageType.Physical));
    }

    [Fact]
    public void Rage_raises_the_physical_damage_taken_alone()
    {
        if (Off) return;
        int At(Poe2DamageType type, int rage, int value)
        {
            var s = Arena(type, stats: [("physical_damage_taken_+%_per_rage", value), ("base_damage_taken_+%", 10)]);
            if (rage > 0) s.GainRageNow(rage, 1);
            return Struck(s).Life;
        }
        Assert.Equal((1100, 1200, 1400), (At(Poe2DamageType.Physical, 0, 1), At(Poe2DamageType.Physical, 10, 1), At(Poe2DamageType.Physical, 30, 1)));
        Assert.Equal(1100, At(Poe2DamageType.Physical, 10, 0));
        Assert.Equal(At(Poe2DamageType.Fire, 0, 1), At(Poe2DamageType.Fire, 10, 1));
    }

    [Fact]
    public void Half_of_the_deadly_hits_leave_a_point_of_life()
    {
        if (Off) return;
        int Left(double roll, int value)
        {
            var s = Arena(life: 500, stats: ("chance_to_avoid_death_%", value));
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            Struck(s);
            return s.PlayerLife;
        }
        Assert.Equal((1, 0, 0), (Left(0.495, 50), Left(0.505, 50), Left(0.495, 0)));
    }

    [Fact]
    public void Poison_and_Flammability_are_kept_off()
    {
        if (Off) return;
        (bool Poisoned, bool Ignited) After(Poe2DamageType type, string always, params (string, int)[] stats)
        {
            var s = Arena(type, Stats((always, 100_000)), stats: stats);
            s.AilmentRandom = new ItemWorldPoe2.Always(0);
            Struck(s);
            return (s.PlayerDots(1.05).ContainsKey("poison"), s.PlayerDots(1.05).ContainsKey("ignite"));
        }
        Assert.Equal((true, false), After(Poe2DamageType.Chaos, "global_poison_on_hit"));
        Assert.Equal((false, false), After(Poe2DamageType.Chaos, "global_poison_on_hit", ("cannot_be_poisoned", 1)));
        Assert.Equal((false, true), After(Poe2DamageType.Fire, "ignite_chance_+%"));
        Assert.Equal((false, false), After(Poe2DamageType.Fire, "ignite_chance_+%", ("cannot_gain_flammability", 1)));
    }

    [Fact]
    public void A_low_energy_shield_lets_a_share_of_hits_past()
    {
        if (Off) return;
        (int, int) At(int shield, int value) => Struck(Arena(shield: shield, stats: ("hit_damage_bypass_energy_shield_%_when_below_half_energy_shield", value)), 100);
        Assert.Equal(((0, 100), (15, 85), (25, 75)), (At(499, 0), At(499, 15), At(499, 25)));
        Assert.Equal((0, 100), At(500, 25));
    }

    // ---- Resistances ------------------------------------------------------------------------------------------------

    static int[] Resistances(params (string, int)[] stats)
    {
        var s = Arena(stats: [.. stats, ("base_resist_all_elements_%", 260), ("base_chaos_damage_resistance_%", 50)]);
        return [.. new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos }.Select(t => s.PlayerResistance(t, 1))];
    }

    [Fact]
    public void Resistances_are_gone_or_have_a_maximum_of_their_own()
    {
        if (Off) return;
        Assert.Equal([75, 75, 75, 50], Resistances());
        Assert.Equal([0, 0, 0, 50], Resistances(("your_elemental_resistances_do_not_exist", 1)));
        Assert.Equal([75, 75, 0, 50], Resistances(("your_lightning_resistance_does_not_exist", 1)));
        Assert.Equal([75, 75, 75, 0], Resistances(("zero_chaos_resistance", 1)));
        Assert.Equal([80, 80, 80, 50], Resistances(("override_maximum_damage_resistance_%", 80)));
        Assert.Equal([76, 76, 76, 50], Resistances(("override_maximum_damage_resistance_%", 76), ("base_maximum_fire_damage_resistance_%", 5)));
        // Nor does the area's penalty count then.
        Assert.Equal(1000, Taken(Poe2DamageType.Cold, ("your_elemental_resistances_do_not_exist", 1)));
    }

    [Fact]
    public void Lightning_damage_can_ignore_the_resistance()
    {
        if (Off) return;
        (string, int) all = ("base_resist_all_elements_%", 260), flag = ("lightning_resistance_does_not_apply_to_lighting_damage", 1);
        Assert.Equal((250, 1000, 250), (Taken(Poe2DamageType.Lightning, all), Taken(Poe2DamageType.Lightning, all, flag), Taken(Poe2DamageType.Fire, all, flag)));
        Assert.Equal((1500, 1000), (Taken(Poe2DamageType.Lightning), Taken(Poe2DamageType.Lightning, flag)));
    }

    [Fact]
    public void Enemies_in_the_presence_have_no_or_your_resistance()
    {
        if (Off) return;
        double[] Of(int i, params (string, int)[] stats)
        {
            var s = Arena(stats: [.. stats, ("base_lightning_damage_resistance_%", 100)]);   // 50 after the area's 50
            WornStats.Call(s, "ExposeMonster", i, 4.0, 1.0);
            return [.. new[] { Poe2SkillKinds.Element.Fire, Poe2SkillKinds.Element.Lightning }.Select(e => Math.Round(s.MonsterTakenMore(i, e, 1.1), 4))];
        }
        double[] exposed = Of(0);
        Assert.True(exposed[0] > 1.05 && exposed[1] == exposed[0]);
        Assert.Equal([1, 1], Of(0, ("enemies_in_presence_have_no_elemental_resistances", 1)));
        Assert.Equal([exposed[0], 0.5], Of(0, ("enemies_in_presence_lightning_resist_equal_to_yours", 1)));
        // The second one stands outside.
        Assert.Equal(exposed, Of(1, ("enemies_in_presence_have_no_elemental_resistances", 1)));
        Assert.Equal(exposed, Of(1, ("enemies_in_presence_lightning_resist_equal_to_yours", 1)));
    }

    // ---- Deflection -------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_hit_is_deflected_with_an_Endurance_Charge_which_is_lost()
    {
        if (Off) return;
        const string Always = "always_deflect_if_you_have_endurance_charges";
        (int Taken, int Charges) Of(int charges, params (string, int)[] stats)
        {
            var s = Arena(stats: stats);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Endurance, charges, 1);
            return (Struck(s).Life, Charges(s, ChargeTypePoe2.Endurance, 1));
        }
        Assert.Equal((1000, 0), Of(0, (Always, 1)));
        Assert.Equal((1000, 2), Of(2));
        Assert.Equal((600, 2), Of(2, (Always, 1)));
        Assert.Equal((600, 1), Of(2, (Always, 1), ("lose_X_endurance_charges_when_damaged_by_deflected_hit", 1)));
        Assert.Equal((1000, 2), Of(2, ("lose_X_endurance_charges_when_damaged_by_deflected_hit", 1)));
        Assert.Equal((700, 2), Of(2, (Always, 1), ("base_damage_%_deflected", -10)));
    }

    [Fact]
    public void Low_life_makes_deflection_lucky()
    {
        if (Off) return;
        // Accuracy 100 against a rating of 200: 29.03 %, and 49.6 % with the better of two rolls.
        bool At(double roll, bool low, int value)
        {
            var s = Arena(life: low ? 5000 : 10_000, stats: [("additional_deflection_rating", 200), ("deflect_chance_is_lucky_while_on_low_life", value)]);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            return Struck(s, 100).Life == 60;
        }
        Assert.Equal((true, false), (At(0.28, false, 1), At(0.30, false, 1)));
        Assert.Equal((true, false, false), (At(0.49, true, 1), At(0.50, true, 1), At(0.30, true, 0)));
    }

    [Fact]
    public void Broken_stealth_makes_deflection_lucky()
    {
        if (Off) return;
        bool At(double roll, double brokenAt, int value)
        {
            var s = Arena(stats: [("additional_deflection_rating", 200), ("deflect_chance_is_lucky_if_stealth_has_broken_recently", value)]);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            s.EnterStealth(brokenAt - 0.01, 60).Count();
            s.BreakStealth(brokenAt).Count();
            return Struck(s, 100, at: 6).Life == 60;
        }
        Assert.Equal((true, false), (At(0.49, 2.1, 1), At(0.50, 2.1, 1)));
        Assert.Equal((false, false, true), (At(0.30, 1.9, 1), At(0.30, 2.1, 0), At(0.28, 1.9, 1)));     // "Recently": four seconds
    }

    [Fact]
    public void A_deflected_hit_does_not_stun_lightly()
    {
        if (Off) return;
        bool Stunned(int charges, int value)
        {
            var s = Arena(life: 20_000, stats: [("always_deflect_if_you_have_endurance_charges", 1), ("cannot_be_light_stunned_by_deflected_hits", value)]);
            s.StunMessages = true;
            s.StunRandom = new ItemWorldPoe2.Always(0);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Endurance, charges, 1);
            Struck(s, 9000);
            return s.PlayerState("have_been_stunned_recently", 1.01) != 0;
        }
        Assert.Equal((true, true, false), (Stunned(0, 1), Stunned(1, 0), Stunned(1, 1)));
    }

    [Fact]
    public void Armour_meets_elemental_damage_by_the_chance_to_deflect()
    {
        if (Off) return;
        int At(Poe2DamageType type, int rating, int value) => Taken(type, ("base_resist_all_elements_%", 50), ("base_physical_damage_reduction_rating", 20_000),
            ("additional_deflection_rating", rating), ("x%_of_armour_applies_to_elemental_damage_per_5%_chance_to_deflect_each_hit", value));
        // Accuracy 100: a rating of 100 is 16.07 %, three fives; one of 200 is 29.03 %, five.
        int By(int percent) => (int)Math.Round(1000 * (1 - Poe2CombatRules.ArmourReduction(20_000.0 * percent / 100, 1000)), MidpointRounding.AwayFromZero);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
            Assert.Equal((1000, 1000, By(15), By(25)), (At(type, 100, 0), At(type, 0, 5), At(type, 100, 5), At(type, 200, 5)));
        Assert.True(By(25) < By(15) && By(15) < 1000);
        Assert.Equal(At(Poe2DamageType.Chaos, 100, 0), At(Poe2DamageType.Chaos, 100, 5));
    }

    [Fact]
    public void A_deflected_hit_uses_a_charm()
    {
        if (Off) return;
        (int Used, int Again) Of(int charges, params (string, int)[] stats)
        {
            var charm = ItemWorldPoe2.Types.Values.First(t => t.Name == "Thawing Charm" && t.Flask is not null);   // for a freeze
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(charm, []) with { InventoryId = 12, X = 2 }], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            s.BonusPlayerStats["always_deflect_if_you_have_endurance_charges"] = 1;
            s.CharmTriggers = true;
            s.Tick(0.9);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Endurance, charges, 1);
            int full = s.Flasks.Single().Item.Charges;
            Struck(s, 10);
            int once = full - s.Flasks.Single().Item.Charges;
            Struck(s, 10, 1.1);
            return (once, full - s.Flasks.Single().Item.Charges);
        }
        const string Use = "use_a_random_charm_when_you_deflect_a_hit";
        var used = Of(1, (Use, 1));
        Assert.True(used.Used > 0 && used.Again == used.Used, $"{used}");   // one in effect is not used again
        Assert.Equal((0, 0), Of(0, (Use, 1)));
        Assert.Equal((0, 0), Of(1));
        Assert.Equal((0, 0), Of(1, (Use, 1), ("cannot_use_charms", 1)));
        Assert.Equal((0, 0), Of(1, (Use, 1), ("charms_use_no_charges", 1)));
    }
}
