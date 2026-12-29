using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ascendancy nodes with a rule of their own, each in play with the node and without it.</summary>
public class AscendancyRulesPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && ItemWorldPoe2.Ready;

    static Bench.Scene Of(params (string Stat, int Value)[] stats) => new("made", stats.ToDictionary(s => s.Stat, s => s.Value));

    static ushort[] Nodes(int[] nodes) => [.. nodes.Select(n => (ushort)n)];

    // A Solid Plan: a persistent buff, and no persistent minion.
    [Theory]
    [InlineData("HeraldOfIcePlayer", 0.5)]
    [InlineData("ArcticArmourPlayer", 0.5)]
    [InlineData("SummonSkeletalSnipersPlayer", 1)]
    public void A_Solid_Plan_halves_what_persistent_buffs_reserve(string gem, double share)
    {
        if (!Ready) return;
        int Reserved(params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(), null, gem, Nodes(nodes));
            Bench.Play(s, t, t + 1);
            return s.SpiritReserved;
        }
        int plain = Reserved();
        Assert.True(plain > 0);
        Assert.Equal((int)Math.Round(plain * share, MidpointRounding.AwayFromZero), Reserved(15044));
    }

    [Theory]
    [InlineData("OrbOfStormsPlayer", 1, 3)]
    [InlineData("SolarOrbPlayer", 1, 3)]
    public void Multiplying_Squalls_adds_two_to_an_elemental_skills_limit(string gem, int plain, int with)
    {
        if (!Ready) return;
        int Standing(params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 10_000)), null, gem, Nodes(nodes));
            for (int k = 0; k < 5; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205 + k, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                t = Bench.Play(s, t, t + 1.5);
            }
            return s.SpellOrbs.Count;
        }
        Assert.Equal(plain, Standing());
        Assert.Equal(with, Standing(38578));
    }

    [Fact]
    public void Azmeri_Brew_makes_a_flask_recover_the_other_pool_too()
    {
        if (!Ready) return;
        (int Life, int Mana) Drink(int slot, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_life", 5000), ("base_maximum_mana", 5000)), null, null, Nodes(nodes));
            s.Arrange("mana", 0.02, "off");
            s.SetPools(life: 1000, mana: 1000);
            s.Handle(Convert.FromHexString("008C00" + slot.ToString("X8")), t);
            Bench.Play(s, t, t + 0.5);
            return (s.PlayerLife - 1000, s.PlayerMana - 1000);
        }
        // In half a second: the mana regenerates beside it.
        int regenerated = Drink(0).Mana;
        var (life, mana) = Drink(0, 47312);
        Assert.Equal(Drink(0).Life, life);
        Assert.Equal(life, mana - regenerated, 1.01);
        var (lifeToo, plainMana) = Drink(1, 47312);
        Assert.Equal(Drink(1).Mana, plainMana);
        Assert.Equal(0, Drink(1).Life);
        Assert.Equal(plainMana - regenerated, lifeToo, 1.01);
    }

    // A target that cannot evade: 1.25 A / A is a quarter more than a hundred percent, so 25 x 0.25 % = 6.25 % beside the mace's 5 %.
    [Fact]
    public void Critical_Strike_turns_the_chance_to_hit_over_a_hundred_into_critical_chance()
    {
        if (!Ready) return;
        bool Critical(double roll, int increased, params int[] nodes)
        {
            var scene = Of(("critical_strike_chance_+%", increased)) with { Weapon = Bench.BaseOf(5), CriticalRoll = roll };
            return Bench.Strike(scene, null, null, nodes: Nodes(nodes)).Session.LastAttackCritical;
        }
        double Chance(int increased, params int[] nodes)
        {
            double low = 0, high = 1;
            for (int k = 0; k < 14; k++) { double mid = (low + high) / 2; if (Critical(mid, increased, nodes)) low = mid; else high = mid; }
            return low * 100;
        }
        double plain = Chance(0);
        Assert.InRange(plain, 4, 9);
        Assert.Equal(plain + 6.25, Chance(0, 9294), 0.05);
        // Part of the base: increases raise it as well.
        Assert.Equal(2 * (plain + 6.25), Chance(100, 9294), 0.05);
    }

    [Fact]
    public void Penetrate_adds_a_quarter_of_the_weapons_accuracy_as_physical_damage()
    {
        if (!Ready) return;
        double Dealt(int accuracy, ushort? node)
        {
            var weapon = ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Spear"), accuracy == 0 ? [] : [ItemWorldPoe2.With(("local_accuracy_rating", accuracy))])
                with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            return ItemWorldPoe2.Attack(ItemWorldPoe2.World([weapon], monsters: ItemWorldPoe2.Dummies(null, (205, 200)), node: node), 1).Damage;
        }
        double plain = Dealt(0, null), with = Dealt(0, 41008);
        Assert.True(plain > 0);
        Assert.Equal(plain, with);
        // 4000 of it, in both ends of the range, so the same on any roll.
        Assert.Equal(1000 * PlainAttackPoe2.Grown, Dealt(4000, 41008) - Dealt(4000, null), 1.01);
    }

    [Fact]
    public void Mystic_Attunement_raises_the_bonuses_of_rings_and_amulet_only()
    {
        if (!Ready) return;
        SavedItem On(string type, byte row, int dexterity) => ItemWorldPoe2.Item(ItemWorldPoe2.Plain(type), [ItemWorldPoe2.With(("additional_dexterity", dexterity))]) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        int Dexterity(ushort? node) => ItemWorldPoe2.World([On("Ring", Poe2Equipment.Ring1Row, 20), On("Ring", Poe2Equipment.Ring2Row, 30), On("Amulet", Poe2Equipment.AmuletRow, 40),
            On("Gloves", Poe2Equipment.GlovesRow, 40)], node: node).Sheet.Dexterity;
        // A quarter of 20, 30 and 40, each cut: 5 + 7 + 10.
        Assert.Equal(22, Dexterity(7068) - Dexterity(null));
    }

    [Fact]
    public void Refracted_Infusion_gives_another_different_infusion()
    {
        if (!Ready) return;
        int[] Picked(params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(), null, null, Nodes(nodes));
            s.LeaveInfusion(InfusionPoe2.Cold, (201, 200), 0, t);
            Bench.Play(s, t, t + 0.2);
            return [.. InfusionsPoe2.All.Select(s.Infusions)];
        }
        Assert.Equal([1, 0, 0, 0, 0], Picked());
        var with = Picked(42522);
        Assert.Equal(1, with[(int)InfusionPoe2.Cold]);
        Assert.Equal(1, with[(int)InfusionPoe2.Fire] + with[(int)InfusionPoe2.Lightning]);
        Assert.Equal(2, with.Sum());
    }

    [Fact]
    public void Storms_Recollection_brings_a_remnant_back_once_and_from_half_as_far_again()
    {
        if (!Ready) return;
        int Cold(double seconds, int far, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(), null, null, Nodes(nodes));
            s.LeaveInfusion(InfusionPoe2.Cold, (200 + far, 200), 0, t);
            Bench.Play(s, t, t + seconds);
            return s.Infusions(InfusionPoe2.Cold);
        }
        Assert.Equal(1, Cold(8, 1));
        Assert.Equal(1, Cold(2.9, 1, 49189));
        Assert.Equal(2, Cold(3.3, 1, 49189));
        Assert.Equal(2, Cold(8, 1, 49189));       // once
        Assert.Equal(0, Cold(1, 6));              // 4 cells reach 6
        Assert.Equal(1, Cold(1, 6, 49189));
        Assert.Equal(0, Cold(1, 7, 49189));
    }

    const string Bell = "TempestBellPlayer";
    static uint BellSkill(InstanceSessionPoe2 s) => InstanceGemsPoe2.GemSkillId(1);

    // A Tempest Bell beside a quarterstaff's skill, used once; the time after it.
    static (InstanceSessionPoe2 Session, double At) Struck(string gem, params int[] nodes)
    {
        var (s, t) = Bench.Enter(Of(("base_maximum_mana", 10_000)) with { Weapon = Bench.BaseOf(16), Also = Bell }, null, gem, Nodes(nodes));
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        return (s, Bench.Play(s, t, t + 1.5));
    }

    [Fact]
    public void Martial_Adept_gains_another_Combo_and_shortens_the_recharge_delay_by_what_is_spent()
    {
        if (!Ready) return;
        int Gained(params int[] nodes) { var (s, t) = Struck("IceStrikePlayer", nodes); return s.Combo(BellSkill(s), t); }
        int plain = Gained();
        Assert.True(plain > 0);
        Assert.Equal(2 * plain, Gained(41751));
        // Four Combo spent on the bell: 0.8 seconds less until the energy shield recharges.
        double Recharges(params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 10_000), ("base_maximum_energy_shield", 5000)) with { Weapon = Bench.BaseOf(16), Also = Bell }, null, "IceStrikePlayer", Nodes(nodes));
            SkillsEastWorldPoe2.GiveCombo(s, BellSkill(s), 4, t);
            s.SetPools(shield: 100, lostAt: t);
            double from = t;
            s.Handle(PresetWorldPoe2.UseOn(BellSkill(s), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            while (s.PlayerEnergyShield <= 100 && t < from + 20) t = Bench.Play(s, t, t + 0.02);
            Assert.Equal(0, s.Combo(BellSkill(s), t));
            return t - from;
        }
        Assert.Equal(0.8, Recharges() - Recharges(41751), 0.05);
    }

    [Fact]
    public void Martial_Master_gains_Combo_from_any_attack_and_keeps_it_over_a_weapon_swap()
    {
        if (!Ready) return;
        // Wind Blast and Leap Slam are attacks, but no Strikes; the bell counts a quarterstaff's hits alone.
        int Attack(string gem, int weapon, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 10_000)) with { Weapon = Bench.BaseOf(weapon), Also = Bell }, null, gem, Nodes(nodes));
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            t = Bench.Play(s, t, t + 2);
            Assert.True(s.MonsterLife(0) < 100_000_000);
            return s.Combo(BellSkill(s), t);
        }
        Assert.Equal(0, Attack("GaleStrikePlayer", 16));
        Assert.Equal(1, Attack("GaleStrikePlayer", 16, 61586));
        Assert.Equal(0, Attack("LeapSlamPlayer", 5, 61586));
        int Swapped(params int[] nodes)
        {
            var (s, t) = Struck("IceStrikePlayer", nodes);
            Assert.True(s.Combo(BellSkill(s), t) > 0);
            s.Handle(new LoginWriter().U16(InstanceEquipmentPoe2.SwapWeaponSetId).U8(0).U8(1).ToArray(), t);
            return s.Combo(BellSkill(s), t);
        }
        Assert.Equal(0, Swapped());
        Assert.True(Swapped(61586) > 0);
    }

    // ---- Nodes with a rule of their own (InstanceSessionPoe2.AscendancyRules.cs) ----

    sealed class Rolls(double roll) : SteadyRandom(1)
    {
        public override double NextDouble() => roll;
        public override int Next(int b) => (int)(roll * b);
        public override int Next(int a, int b) => a + (int)(roll * (b - a));
    }

    [Fact]
    public void Forced_Outcome_makes_every_hit_critical_and_halves_the_bonus_for_each_failed_roll()
    {
        if (!Ready) return;
        // The mace's own attack: about 5 % critical chance and a bonus of 100 %.
        (double Hit, bool Critical) Dealt(double roll, params int[] nodes)
        {
            var use = Bench.Strike(Of() with { Weapon = Bench.BaseOf(5), CriticalRoll = roll }, null, null, nodes: Nodes(nodes));
            return (use.Hit, use.Session.LastAttackCritical);
        }
        var plain = Dealt(0.9);
        Assert.False(plain.Critical);
        var first = Dealt(0, 55135);
        Assert.True(first.Critical);
        Assert.Equal(2, first.Hit / plain.Hit, 0.01);
        var many = Dealt(0.9, 55135);           // dozens of failures: next to nothing is left of the bonus
        Assert.True(many.Critical);
        Assert.Equal(1, many.Hit / plain.Hit, 0.01);
        var one = Dealt(0.055, 55135);          // the first roll fails at 5 %, the second succeeds by ln(1 - 0.055) / ln(1 - 0.05) = 1.1: two failures
        Assert.True(one.Critical);
        Assert.InRange(one.Hit / plain.Hit, 1.2, 1.55);
    }

    static Poe2HitTypes HitsOf(Poe2DamageType type) => new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
    {
        ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new("Swing", new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()) { Attack = true }, null, Critical: 0),
    });

    // What a hit of `damage` takes of a player of 50,000 life.
    static double Taken(InstanceSessionPoe2 s, Poe2DamageType type, int damage, double at)
    {
        s.HitTypes = HitsOf(type);
        s.CombatRandom = new Rolls(0.4);
        s.SetPools(life: 40_000);
        return AscendanciesPoe2Tests.Taken(s, damage, at);
    }

    static InstanceSessionPoe2 Tough(params int[] nodes)
    {
        var s = AscendanciesPoe2Tests.World(nodes, body: null);
        WornStats.Set(s, "_maximumLife", 50_000);
        return s;
    }

    [Fact]
    public void Adaptations_take_a_tenth_each_off_the_hits_of_their_type_and_Avatar_of_Evolution_doubles_them()
    {
        if (!Ready) return;
        double plain = Taken(Tough(), Poe2DamageType.Fire, 1000, 1);
        Assert.True(plain > 0);
        double[] Row(InstanceSessionPoe2 s, params Poe2DamageType[] types) => [.. types.Select((t, k) => Taken(s, t, 1000, 1 + k * 0.6) / plain)];
        var fire = Poe2DamageType.Fire;
        // The node's own 10 % less, then a tenth for each Adaptation, three at most.
        void Same(double[] expected, double[] got) { for (int k = 0; k < expected.Length; k++) Assert.Equal(expected[k], got[k], 0.003); }
        Same([0.9, 0.81, 0.72, 0.63, 0.63], Row(Tough(58646), fire, fire, fire, fire, fire));
        Same([0.9, 0.9, 0.81], Row(Tough(58646), fire, Poe2DamageType.Cold, fire));
        // Twice as much, and gone after five seconds.
        Same([0.9, 0.72, 0.54, 0.36], Row(Tough(58646, 61983), fire, fire, fire, fire));
        var s = Tough(58646, 61983);
        Row(s, fire, fire);
        Assert.Equal(2, s.Adaptations(fire, 5));
        Assert.Equal(0, s.Adaptations(fire, 7));
        var lasting = Tough(58646);
        Row(lasting, fire, fire);
        Assert.Equal(2, lasting.Adaptations(fire, 500));
    }

    [Fact]
    public void Witchbane_breaks_Concentration_and_No_Mercy_deals_more_by_what_is_missing()
    {
        if (!Ready) return;
        (InstanceSessionPoe2 Session, double At) Hit(params int[] nodes)
        {
            var use = Bench.Strike(Of(("damage_+%", 50_000)) with { Weapon = Bench.BaseOf(5) }, null, null, nodes: Nodes(nodes));
            return (use.Session, use.At);
        }
        var (s, t) = Hit(3704);
        double dealt = 100_000_000 - s.MonsterLife(0);
        Assert.Equal(dealt / 30_000_000, s.MissingConcentration(0, t), 1e-9);
        Assert.Equal(0, Hit().Session.MissingConcentration(0, t));
        // Half of it broken: 20 % more; a tenth comes back each second after five seconds.
        double Second(double broken, params int[] nodes)
        {
            var (a, at) = Hit(nodes);
            WornStats.Call(a, "BreakConcentration", 0, (int)(30_000_000 * broken), at);
            int before = a.MonsterLife(0);
            at = Bench.Play(a, at, at + 1);
            a.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, a.MonsterId(0), 205, 200), at);
            a.Handle(Convert.FromHexString("01AC00"), at + 0.01);
            Bench.Play(a, at, at + 2);
            return before - a.MonsterLife(0);
        }
        double plain = Second(0.5, 3704);
        Assert.Equal(1.2, Second(0.5, 3704, 46535) / plain, 0.01);
        Assert.Equal(1.4, Second(1, 3704, 46535) / plain, 0.01);
        WornStats.Call(s, "BreakConcentration", 0, 30_000_000, t);
        Assert.Equal(1, s.MissingConcentration(0, t + 5), 1e-9);
        Assert.Equal(0.8, s.MissingConcentration(0, t + 7), 1e-9);
        Assert.Equal(0, s.MissingConcentration(0, t + 16), 1e-9);
        // "50% less Cooldown Recovery Rate when Concentration is 0%".
        Assert.Equal(2.0, (double)WornStats.Call(s, "ConcentrationCooldown", 0, t + 5)!, 1e-9);
    }

    [Fact]
    public void Eldritch_Empowerment_sacrifices_energy_shield_for_more_spell_damage()
    {
        if (!Ready) return;
        (double Hit, int Shield) Cast(int shield, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 5000), ("base_maximum_energy_shield", 1000)), null, "FireballPlayer", Nodes(nodes));
            s.SetPools(shield: shield, lostAt: t + 100);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            Bench.Play(s, t, t + 2);
            return (100_000_000 - s.MonsterLife(0), s.PlayerEnergyShield);
        }
        int most = (int)Bench.Enter(Of(("base_maximum_mana", 5000), ("base_maximum_energy_shield", 1000)), null, "FireballPlayer").Session.Sheet.MaximumEnergyShield;
        var (plain, kept) = Cast(500);
        Assert.Equal(500, kept);
        var (hit, left) = Cast(500, 58932);
        Assert.Equal(500 - most / 20, left);
        Assert.Equal(1.3, hit / plain, 0.02);
        Assert.Equal(1, Cast(0, 58932).Hit / Cast(0).Hit, 0.001);      // nothing to sacrifice
        // "for which this Sacrifice was fully made": less than the share is given all the same, for no more damage.
        var (partly, none) = Cast(most / 40, 58932);
        Assert.Equal(0, none);
        Assert.Equal(1, partly / Cast(most / 40).Hit, 0.001);
        // Every spell: Contagion, which has only damage over time, and a curse, which has none.
        (double Rate, int Shield) Put(string gem, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 5000), ("base_maximum_energy_shield", 1000)), null, gem, Nodes(nodes));
            s.SetPools(shield: 500, lostAt: t + 100);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            Bench.Play(s, t, t + 2);
            return (s.MonsterSpellDot(0), s.PlayerEnergyShield);
        }
        var (rate, whole) = Put("ContagionPlayer");
        var (raised, given) = Put("ContagionPlayer", 58932);
        Assert.True(rate > 0);
        Assert.Equal((500, 500 - most / 20), (whole, given));
        Assert.Equal(1.3, raised / rate, 0.01);
        Assert.Equal(500 - most / 20, Put("EnfeeblePlayer", 58932).Shield);
    }

    [Fact]
    public void Way_of_the_Mountain_gains_teachings_by_power_and_they_do_what_they_say()
    {
        if (!Ready) return;
        foreach (var (rarity, power) in new[] { (MonsterRarity.Normal, 1.0), (MonsterRarity.Unique, 20.0) })
        {
            var s = AscendanciesPoe2Tests.World([51546], body: null, rarity: rarity);
            Assert.Equal(power, Poe2FlaskRules.MonsterPower(rarity));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "OnImmobilised", 0, 1.0)!).Count();
            Assert.Equal(power, s.MountainsTeachings(20.9));
            Assert.Equal(0, s.MountainsTeachings(21.1));
            for (int k = 0; k < 40; k++) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "OnImmobilised", 0, 2.0)!).Count();
            Assert.Equal(30, s.MountainsTeachings(3));
        }
        InstanceSessionPoe2 Taught(params int[] nodes) { var s = Tough(nodes); _ = ((IEnumerable<byte[]>)WornStats.Call(s, "OnImmobilised", 0, 0.5)!).Count(); return s; }
        // 30 % of 50,000 life and more is the largest hit that is weakened.
        double small = Taken(Tough(), Poe2DamageType.Fire, 1000, 1), large = Taken(Tough(), Poe2DamageType.Fire, 20_000, 1);
        Assert.Equal(0.6, Taken(Taught(51546), Poe2DamageType.Fire, 1000, 1) / small, 0.002);
        Assert.Equal(1, Taken(Taught(51546), Poe2DamageType.Fire, 20_000, 1) / large, 0.002);
        Assert.Equal(1.5, Taught(51546).PlayerStunThreshold(1) / Tough().PlayerStunThreshold(1), 0.001);
        // Attacks 15 % more, and no spell. (The bare mace's 22 is too small to show it.)
        double Dealt(string? gem, bool taught)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 5000), ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)) with { Weapon = gem is null ? Bench.BaseOf(5) : null }, null, gem, Nodes([51546]));
            if (taught) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "OnImmobilised", 0, t)!).Count();
            s.Handle(PresetWorldPoe2.UseOn(gem is null ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            Bench.Play(s, t, t + 1.3);
            return 100_000_000 - s.MonsterLife(0);
        }
        Assert.Equal(1.15, Dealt(null, true) / Dealt(null, false), 0.01);
        Assert.Equal(1, Dealt("FireballPlayer", true) / Dealt("FireballPlayer", false), 0.001);
    }

    // The three ways the server immobilises by a hit reach it: a freeze here.
    [Fact]
    public void A_freeze_of_the_players_gives_a_teaching()
    {
        if (!Ready) return;
        var use = Bench.Strike(Of(("damage_+%", 5_000_000)) with { Weapon = null }, null, "IceNovaPlayer", nodes: Nodes([51546]));
        double t = Bench.Play(use.Session, use.At, use.At + 0.1);
        Assert.True(use.Session.IsMonsterFrozen(0, t));
        Assert.True(use.Session.MountainsTeachings(t) > 0);
    }

    [Fact]
    public void Wildwood_Persistence_raises_life_recovery_by_a_tenth_for_every_twentieth_missing()
    {
        if (!Ready) return;
        double Rate(double share, params int[] nodes)
        {
            var (s, _) = Bench.Enter(Of(("base_maximum_life", 10_000)), null, null, Nodes(nodes));
            s.SetPools(life: (int)(s.Sheet.MaximumLife * share));
            return (double)WornStats.Call(s, "LifeRecoveryRate", s.CombatStats(1))!;
        }
        Assert.Equal(1, Rate(0.5), 1e-9);
        Assert.Equal(1, Rate(0.96, 62804), 1e-9);
        Assert.Equal(1.1, Rate(0.94, 62804), 1e-9);
        Assert.Equal(1.9, Rate(0.52, 62804), 1e-9);
        // In play: a life flask's recovery over time.
        double Drunk(params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_life", 50_000)), null, null, Nodes(nodes));
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            int before = s.PlayerLife;
            s.Handle(Convert.FromHexString("008C0000000000"), t);
            Bench.Play(s, t, t + 12);
            return s.PlayerLife - before;
        }
        Assert.InRange(Drunk(62804) / Drunk(), 1.6, 2.01);
    }

    [Fact]
    public void Blackened_Heart_raises_Unholy_Might_by_the_maximum_mana()
    {
        if (!Ready) return;
        // The Lich's node that grants it to the player while not on low mana, and with this node as well.
        double Dealt(params int[] nodes) => Bench.Strike(Of(("base_maximum_mana", 1000), ("grant_unholy_might_to_self_while_not_on_low_mana", 1), ("damage_+%", 5000)) with { Weapon = Bench.BaseOf(5) }, null, null, nodes: Nodes(nodes)).Hit;
        double none = Bench.Strike(Of(("base_maximum_mana", 1000), ("damage_+%", 5000)) with { Weapon = Bench.BaseOf(5) }, null, null).Hit;
        int mana = (int)Bench.Enter(Of(("base_maximum_mana", 1000)), null, null).Session.Sheet.MaximumMana / 100;
        Assert.Equal(1.3, Dealt() / none, 0.01);
        Assert.Equal(1 + (int)(30 * (100 + 4 * mana) / 100.0) / 100.0, Dealt(2877) / none, 0.01);
    }

    [Fact]
    public void Sands_of_Time_trade_skill_speed_for_area_every_ten_seconds()
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Of(), null, null, Nodes([10731]));
        double from = t;
        s.Tick(t);
        (int, int) At(double seconds) { t = Bench.Play(s, t, from + seconds); var c = s.CombatStats(t); return (c.GetValueOrDefault("skill_speed_+%"), c.GetValueOrDefault("base_skill_area_of_effect_+%")); }
        void Near((int Speed, int Area) expected, (int Speed, int Area) got) { Assert.InRange(got.Speed, expected.Speed - 1, expected.Speed + 1); Assert.InRange(got.Area, expected.Area - 1, expected.Area + 1); }
        Near((60, 1), At(0.1));
        Near((31, 30), At(5));
        Near((1, 60), At(10));
        Near((31, 30), At(15));
        Near((60, 1), At(20));
        Assert.True(s.HasBuff(s.PlayerId, "chronomancer_cast_speed", t) && s.HasBuff(s.PlayerId, "chronomancer_area_of_effect", t));
        // In play: the weapon's own attack is faster at the start than ten seconds later.
        double Seconds(double after)
        {
            var (a, at) = Bench.Enter(Of() with { Weapon = Bench.BaseOf(5) }, null, null, Nodes([10731]));
            at = Bench.Play(a, at, at + after);
            return ItemWorldPoe2.Attack(a, at).Seconds;
        }
        Assert.Equal(1.6 / 1.01, Seconds(10) / Seconds(0.05), 0.08);
    }

    [Fact]
    public void Unravelling_lets_chaos_damage_freeze_ignite_or_shock_another_every_two_seconds()
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Of(), null, null, Nodes([42427]));
        string[] kinds = ["base_chaos_damage_can_ignite", "chaos_damage_can_shock", "chaos_damage_can_freeze"], buffs = ["unravelling_ignite", "unravelling_shock", "unravelling_freeze"];
        var seen = new List<int>();
        for (int k = 0; k < 12; k++)
        {
            t = Bench.Play(s, t, t + (k == 0 ? 1 : 2));
            var on = Enumerable.Range(0, 3).Where(n => s.CombatStats(t).GetValueOrDefault(kinds[n]) != 0).ToList();
            Assert.Single(on);
            Assert.True(s.HasBuff(s.PlayerId, buffs[on[0]], t));
            if (k > 0) Assert.NotEqual(seen[^1], on[0]);
            seen.Add(on[0]);
        }
        Assert.Equal(0, Bench.Enter(Of()).Session.CombatStats(1).Keys.Count(kinds.Contains));
    }

    [Fact]
    public void Jade_builds_up_each_second_and_becomes_guard()
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Of(("base_maximum_life", 5000), ("base_maximum_mana", 1000)), null, "EncaseInJadePlayer", Nodes([6127]));
        double from = t;
        s.Tick(t);
        t = Bench.Play(s, t, from + 3.1);
        Assert.Equal(3, s.Jade);
        Assert.Equal(3, s.CombatStats(t).GetValueOrDefault("base_additional_physical_damage_reduction_%"));
        t = Bench.Play(s, t, from + 14);
        Assert.Equal(10, s.Jade);
        Assert.Equal(10, s.CombatStats(t).GetValueOrDefault("base_additional_physical_damage_reduction_%"));
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        t = Bench.Play(s, t, t + 0.6);
        // 6 % of the maximum life for each of ten.
        Assert.Equal((int)(s.Sheet.MaximumLife * 0.6), s.PlayerGuard(t), 1.0);
        Assert.Equal(0, s.Jade);
        t = Bench.Play(s, t, t + 3);
        Assert.Equal(0, s.Jade);              // none while the guard stands
        t = Bench.Play(s, t, t + 4);
        Assert.True(s.PlayerGuard(t) == 0 && s.Jade > 0, $"guard {s.PlayerGuard(t)}, jade {s.Jade}");
    }

    [Fact]
    public void Mind_Phylacteries_trigger_a_charm_without_charges_for_a_fifth_of_the_mana()
    {
        if (!Ready) return;
        (double Mana, bool Immune) Frozen(int mana, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 1000)) with { Charm = "utility_charm_freeze_immunity" }, null, null, Nodes(nodes));
            var bar = (Poe2Inventory)typeof(InstanceSessionPoe2).GetField("_flasks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            var charm = bar.Items.Single(f => f.X == 2);
            Assert.NotNull(bar.Replace(charm.Id, charm.Item with { Charges = 0 }));
            int most = (int)s.Sheet.MaximumMana;
            s.SetPools(mana: most * mana / 100);
            int before = s.PlayerMana;
            _ = s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, t).Count();
            return ((double)(before - s.PlayerMana) / most, s.PlayerAilmentImmune(PlayerAilmentPoe2.Freeze, t + 0.1));
        }
        Assert.Equal((0, false), Frozen(50));
        var (paid, immune) = Frozen(50, 18280);
        Assert.True(immune);
        Assert.Equal(0.2, paid, 0.002);
        Assert.Equal((0, false), Frozen(19, 18280));
    }

    static (InstanceSessionPoe2 Session, double At) WithTotem(params int[] nodes)
    {
        var (s, t) = Bench.Enter(Of(("base_maximum_mana", 2000)) with { Weapon = Bench.BaseOf(5), Targets = [new(206, 200)] }, null, "ShockwaveTotemPlayer", Nodes(nodes));
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 4, 0), t);
        return (s, t);
    }

    [Fact]
    public void Unnamed_Heartwood_lets_a_totem_stand_six_seconds_after_its_last_life()
    {
        if (!Ready) return;
        double Stood(params int[] nodes)
        {
            var (s, t) = WithTotem(nodes);
            t = Bench.Play(s, t, t + 2);
            uint id = Assert.Single(s.MinionIds);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "HurtMinion", WornStats.Call(s, "FindMinion", id), 100_000_000, t)!).Count();
            double from = t;
            while (s.MinionIds.Contains(id) && t < from + 9) t = Bench.Play(s, t, t + 0.02);
            return t - from;
        }
        Assert.InRange(Stood(), 0, 0.1);
        Assert.Equal(6, Stood(52374), 0.1);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Cannons_Ready_makes_totems_answer_the_players_shots_and_faster()
    {
        if (!Ready) return;
        // The blows of a Shockwave Totem over eight seconds, the player shooting at these times.
        double[] Blows(double[] shots, params int[] nodes)
        {
            var (s, t) = WithTotem(nodes);
            t = Bench.Play(s, t, t + 2);
            double from = t;
            int life = s.MonsterLife(0), next = 0;
            var blows = new List<double>();
            for (; t < from + 8; t += 0.005)
            {
                if (next < shots.Length && t >= from + shots[next]) { WornStats.Set(s, "_firedAt", t); next++; }
                s.Tick(t);
                if (s.MonsterLife(0) < life) { blows.Add(t - from); life = s.MonsterLife(0); }
            }
            return [.. blows];
        }
        Assert.True(Blows([]).Length >= 4);
        Assert.Empty(Blows([], 37523));
        Assert.Equal(3, Blows([0.5, 3, 5.5], 37523).Length);
        // Shots all the time: thirty percent faster.
        double Between(double[] b) => (b[^1] - b[0]) / (b.Length - 1);
        double[] always = [.. Enumerable.Range(0, 160).Select(k => k * 0.05)];
        Assert.Equal(1.3, Between(Blows(always)) / Between(Blows(always, 37523)), 0.04);
        // A bow's arrow is such a shot, a mace's blow is none.
        double Fired(int weapon) => (double)typeof(InstanceSessionPoe2).GetField("_firedAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(Bench.Strike(Of() with { Weapon = Bench.BaseOf(weapon) }, null, null).Session)!;
        Assert.True(Fired(6) > 0);
        Assert.True(double.IsNegativeInfinity(Fired(5)));
    }

    [Fact]
    public void Watch_How_I_Do_It_gives_allies_a_quarter_of_the_weapons_damage()
    {
        if (!Ready) return;
        (double Added, double Blow) Measured(params int[] nodes)
        {
            var (s, t) = WithTotem(nodes);
            t = Bench.Play(s, t, t + 2);
            s.CombatRandom = new Rolls(0.5);       // the same blows with the node and without it
            WornStats.Set(s, "_random", new Rolls(0.5));
            var minion = WornStats.Call(s, "FindMinion", Assert.Single(s.MinionIds));
            double sum = Enumerable.Range(0, 400).Sum(_ => (double)WornStats.Call(s, "PresenceAddedDamage", minion, t)!) / 400.0;
            int life = s.MonsterLife(0);
            Bench.Play(s, t, t + 6);
            return (sum, life - s.MonsterLife(0));
        }
        var weapon = PresetWorldPoe2.Items[Bench.BaseOf(5)].Weapon!;
        var (none, plain) = Measured();
        var (added, more) = Measured(16249);
        Assert.Equal(0, none);
        Assert.InRange(added, weapon.MinimumDamage / 4 - 0.01, weapon.MaximumDamage / 4 + 0.01);
        Assert.Equal((weapon.MinimumDamage / 4 + weapon.MaximumDamage / 4) / 2.0, added, (weapon.MaximumDamage - weapon.MinimumDamage) / 4 * 0.1 + 0.5);
        Assert.True(more > plain * 1.05, $"{more} against {plain}");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Now_and_Again_echoes_a_fifth_of_the_cascadable_spells()
    {
        if (!Ready) return;
        // The client's own draw: 20 of a hundred, over many actions.
        Assert.InRange(Enumerable.Range(1, 20_000).Count(n => InstanceSessionPoe2.EchoesByChance((ushort)(0x8000 + n), 7, 20)) / 20_000.0, 0.19, 0.21);
        Assert.DoesNotContain(Enumerable.Range(1, 500), n => InstanceSessionPoe2.EchoesByChance((ushort)(0x8000 + n), 7, 0));
        // In play: the hits of thirty Ice Novas on one enemy, an echo half a second after its nova.
        (int Novas, int Hits) Cast(string gem, params int[] nodes)
        {
            var (s, t) = Bench.Enter(Of(("base_maximum_mana", 100_000)), null, gem, Nodes(nodes));
            int hits = 0, life = s.MonsterLife(0);
            for (int n = 0; n < 30; n++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                for (double end = t + 2; t < end; t += 1 / 60.0)
                {
                    s.Tick(t);
                    if (s.MonsterLife(0) < life) hits++;
                    life = s.MonsterLife(0);
                }
            }
            return (30, hits);
        }
        Assert.Equal((30, 30), Cast("IceNovaPlayer"));
        Assert.InRange(Cast("IceNovaPlayer", 10987).Hits, 32, 42);
        Assert.Equal(Cast("FireballPlayer").Hits, Cast("FireballPlayer", 10987).Hits);        // not Cascadable
    }
}
