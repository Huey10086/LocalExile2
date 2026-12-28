using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Stats of prefixes and suffixes that ordinary gear and jewels often roll, each by its amount against the same character
/// without it: critical hits of spells, energy shield recharge, projectiles, charges, Glory, infusions and the quiver's effect.</summary>
public class ItemStatOrdinaryPoe2Tests(ITestOutputHelper output)
{
    static bool Ready => ItemWorldPoe2.Ready;
    static Dictionary<string, int> Of(params (string Id, int Value)[] stats) => stats.ToDictionary(s => s.Id, s => s.Value);

    // The chance (percent) at which the roll of a Fireball's hit stops being a critical one, found by halving.
    static double SpellCriticalChance(Dictionary<string, int>? stats)
    {
        double plain = Hit(stats, 0.9999999);
        double low = 0, high = 1;
        for (int k = 0; k < 16; k++)
        {
            double middle = (low + high) / 2;
            if (Hit(stats, middle) > plain * 1.3) low = middle; else high = middle;
        }
        return low * 100;
    }

    static double Hit(Dictionary<string, int>? stats, double roll)
    {
        var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, stats, "FireballPlayer");
        s.CombatRandom = new ItemWorldPoe2.Always(roll);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t + 0.1);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.2);
        for (double at = t + 0.2; at < t + 4 && s.MonsterLife(0) == 100_000_000; at += 1 / 30.0) s.Tick(at);
        return 100_000_000 - s.MonsterLife(0);
    }

    [Theory]
    [InlineData(27)]
    [InlineData(73)]
    public void Spells_are_critical_more_often(int value)
    {
        if (!Ready) return;
        double plain = SpellCriticalChance(null);
        Assert.InRange(plain, 1, 30);
        Assert.InRange(SpellCriticalChance(Of(("spell_critical_strike_chance_+%", value))) / plain, 1 + value / 100.0 - 0.005, 1 + value / 100.0 + 0.005);
    }

    [Theory]
    [InlineData(26)]
    [InlineData(55)]
    public void Energy_shield_recharges_faster(int value)
    {
        if (!Ready) return;
        double Gained(Dictionary<string, int>? stats)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Stats = Of(("base_maximum_energy_shield", 100_000)) }, stats);
            s.SetPools(shield: 1, lostAt: t - 60);
            t = PlayerStatBenchPoe2.Play(s, t, t + 0.5);
            int before = s.PlayerEnergyShield;
            PlayerStatBenchPoe2.Play(s, t, t + 2);
            return s.PlayerEnergyShield - before;
        }
        double plain = Gained(null);
        Assert.True(plain > 1000, $"{plain}");
        Assert.Equal(1 + value / 100.0, Gained(Of(("energy_shield_recharge_rate_+%", value))) / plain, 3);
    }

    // "{0}% chance when you gain a Frenzy Charge to gain an additional Frenzy Charge": the roll just under and just over it.
    [Theory]
    [InlineData("frenzy", ChargeTypePoe2.Frenzy)]
    [InlineData("power", ChargeTypePoe2.Power)]
    [InlineData("endurance", ChargeTypePoe2.Endurance)]
    public void One_more_charge(string word, ChargeTypePoe2 type)
    {
        if (!Ready) return;
        int Gained(int value, double roll, ChargeTypePoe2 gain)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(($"chance_to_gain_1_more_{word}_charge_%", value)));
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            _ = s.GainCharges(gain, 1, t).ToList();
            return s.Charges(gain, t);
        }
        foreach (int value in new[] { 11, 20 })
        {
            Assert.Equal(2, Gained(value, (value - 0.5) / 100, type));
            Assert.Equal(1, Gained(value, (value + 0.5) / 100, type));
            Assert.Equal(1, Gained(value, 0, type == ChargeTypePoe2.Frenzy ? ChargeTypePoe2.Power : ChargeTypePoe2.Frenzy));
        }
    }

    // An arrow of Lightning Arrow as it leaves the bow: the monsters it still goes through, for the roll under and over the chance.
    [Theory]
    [InlineData(15)]
    [InlineData(100)]
    public void Projectiles_pierce(int value)
    {
        if (!Ready) return;
        int Pierces(int chance, double roll)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(6), Targets = [new(230)] }, Of(("base_chance_to_pierce_%", chance)), "LightningArrowPlayer");
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), t + 0.1);
            return s.ArrowPierces.Single();
        }
        int plain = Pierces(0, 0);
        Assert.Equal(plain + 1, Pierces(value, value >= 100 ? 0.99 : (value - 0.5) / 100));
        if (value < 100) Assert.Equal(plain, Pierces(value, (value + 0.5) / 100));
    }

    // The client rolls it from the use's sequence: over many uses the share of them with one arrow more is the chance.
    [Theory]
    [InlineData(25)]
    [InlineData(150)]
    public void A_bow_fires_one_more_arrow(int value)
    {
        if (!Ready) return;
        double Arrows(string gem, int wieldable, int chance)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(wieldable), Targets = [new(230)] },
                Of(("chance_to_fire_1_additional_projectile_%_with_rollover_with_bow_attacks", chance)), gem);
            return Enumerable.Range(1, 2000).Average(k => (int)WornStats.Call(s, "AttackProjectileCount", InstanceGemsPoe2.GemSkillId(0), 1, (ushort)k, null)!);
        }
        Assert.InRange(Arrows("LightningArrowPlayer", 6, value) - Arrows("LightningArrowPlayer", 6, 0), value / 100.0 - 0.03, value / 100.0 + 0.03);
        Assert.Equal(Arrows("LightningSpearPlayer", 17, 0), Arrows("LightningSpearPlayer", 17, value));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void More_infusions(int value)
    {
        if (!Ready) return;
        foreach (var type in new[] { InfusionPoe2.Fire, InfusionPoe2.Cold, InfusionPoe2.Lightning })
        {
            int Held(int more)
            {
                var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("additional_maximum_infusion_stacks", more)));
                _ = s.GainInfusion(type, 20, t).Count();
                return s.Infusions(type);
            }
            Assert.Equal(Held(0) + value, Held(value));
        }
    }

    // A normal monster has the Power 1 for the hit; the kill adds the stat's, times the Glory generation (the client's 0x142824ed0).
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1, 0, 1)]
    [InlineData(2, 0, 2)]
    [InlineData(2, 50, 3)]
    public void A_kill_gives_glory(int value, int generation, double glory)
    {
        if (!Ready || PresetWorldPoe2.Gems.Triggered("WarBannerPlayer") is null) return;
        double Killed(int each)
        {
            var s = PresetWorldPoe2.InWorld(1, MonsterRarity.Normal, (225, 200));
            if (each > 0) s.BonusPlayerStats["gain_X_glory_when_an_enemy_is_killed"] = each;
            if (generation > 0) s.BonusPlayerStats["glory_generation_+%"] = generation;
            // Until it is dead: an arrow may miss, by the same roll with and without the stat.
            for (int shot = 0; shot < 5 && s.MonsterLife(0) > 0; shot++)
            {
                double at = 1 + 2 * shot;
                s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Bow Shot"), s.MonsterId(0), 225, 200), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
                for (double t = at + 0.02; t < at + 2; t += 0.02) s.Tick(t);
            }
            Assert.Equal(0, s.MonsterLife(0));
            return s.Glory;
        }
        Assert.Equal(glory, Killed(value) - Killed(0), 6);
    }

    // A gem's own skill that holds Glory gets it too, once a kill and never over what it needs (20).
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(2, 50, 3)]
    [InlineData(30, 0, 20)]
    public void A_kill_gives_a_gems_skill_its_glory(int value, int generation, double glory)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var s = SkillsWestWorldPoe2.Fight("HammerOfTheGodsPlayer", 1, [SkillsWestWorldPoe2.Still(215, 200)]);
        s.BonusPlayerStats["gain_X_glory_when_an_enemy_is_killed"] = value;
        if (generation > 0) s.BonusPlayerStats["glory_generation_+%"] = generation;
        WornStats.Call(s, "DamageMonster", 0, s.MonsterLife(0), 1.0);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(glory, s.GloryOf("HammerOfTheGodsPlayer"), 6);
    }

    // "Increased Damage with Maces": the weapon's own attack with it, and nothing with another weapon.
    [Theory]
    [InlineData("mace", 5, 16)]
    [InlineData("quarterstaff", 16, 5)]
    public void Damage_with_one_kind_of_weapon(string word, int wieldable, int other)
    {
        if (!Ready) return;
        double Hit(int weapon, int value) => PlayerStatBenchPoe2.Strike(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(weapon),
            Stats = Of(("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)) }, Of((word + "_damage_+%", value)), null).Hit;
        double plain = Hit(wieldable, 0);
        Assert.InRange(Hit(wieldable, 12) / plain, 1.119, 1.121);
        Assert.Equal(Hit(other, 0), Hit(other, 12));
    }

    // The buildup one hit of 50 cold puts on, and the stun increase of a hit, with the weapon and with another.
    [Theory]
    [InlineData(6)]
    [InlineData(18)]
    public void Buildup_with_one_kind_of_weapon(int value)
    {
        if (!Ready) return;
        (double Freeze, double Spell, int Stun) Of2(int weapon, string stat, int v)
        {
            double Freeze(InstanceSessionPoe2 s, double t, bool attack)
            {
                IReadOnlyList<(Poe2DamageType, int)> cold = [(Poe2DamageType.Cold, 50)];
                WornStats.Call(s, "ApplyHitAilments", Poe2StartingSkills.WeaponAttackId, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0, cold, t, attack);
                return s.MonsterBars(0).Freeze;
            }
            (InstanceSessionPoe2 Session, double At) New() => PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(weapon) }, Of((stat, v)));
            var (s, t) = New();
            int stun = (int)WornStats.Call(s, "StunIncrease", null, 0, false, t)!;
            double hit = Freeze(s, t, true);
            (s, t) = New();
            return (hit, Freeze(s, t, false), stun);
        }
        const string Freezes = "quarterstaff_hit_damage_freeze_multiplier_+%", Stuns = "mace_hit_damage_stun_multiplier_+%";
        var plain = Of2(16, Freezes, 0);
        Assert.True(plain.Freeze > 0);
        Assert.Equal(plain.Freeze * (1 + value / 100.0), Of2(16, Freezes, value).Freeze, 6);
        Assert.Equal(plain.Spell, Of2(16, Freezes, value).Spell, 6);
        Assert.Equal(Of2(5, Freezes, 0).Freeze, Of2(5, Freezes, value).Freeze, 6);
        Assert.Equal(Of2(5, Stuns, 0).Stun + value, Of2(5, Stuns, value).Stun);
        Assert.Equal(Of2(16, Stuns, 0).Stun, Of2(16, Stuns, value).Stun);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_kill_gives_back_mana(int value)
    {
        if (!Ready) return;
        double Gained(int percent)
        {
            var s = PresetWorldPoe2.InWorld(1, MonsterRarity.Normal, (225, 200));
            if (percent > 0) s.BonusPlayerStats["maximum_mana_%_gained_on_kill"] = percent;
            s.Tick(0.5);
            s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Bow Shot"), s.MonsterId(0), 225, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            s.SetPools(mana: 1);
            for (double t = 1.02; t < 2; t += 0.02) s.Tick(t);
            Assert.Equal(0, s.MonsterLife(0));
            mana = s.Sheet.MaximumMana;
            return s.PlayerMana;
        }
        double plain = Gained(0);
        Assert.InRange(Gained(value) - plain, mana * value / 100.0 - 1, mana * value / 100.0 + 1);
    }
    int mana;

    // Withered: 5 % more damage over time taken each (KeywordPopups), raised by the player's magnitude.
    [Theory]
    [InlineData(12)]
    [InlineData(50)]
    public void Withered_is_stronger(int value)
    {
        if (!Ready) return;
        double Taken(int more)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("withered_magnitude_+%", more)));
            foreach (int k in new[] { 1, 2, 3 }) WornStats.Call(s, "Wither", 0, 10.0, 0u, t);
            Assert.Equal(3, s.MonsterWithered(0, t));
            return (double)WornStats.Call(s, "WitheredTaken", 0, t)! / 100;
        }
        Assert.Equal(0.15, Taken(0), 6);
        Assert.Equal(0.15 * (1 + value / 100.0), Taken(value), 6);
    }

    // A jewel's stat: the quiver's 40 Dexterity and nothing of the ring's.
    [Theory]
    [InlineData(4)]
    [InlineData(50)]
    public void A_quivers_bonuses_are_raised(int value)
    {
        if (!Ready) return;
        SavedItem On(string type, byte row, params SavedMod[] mods) => ItemWorldPoe2.Item(ItemWorldPoe2.Plain(type), mods) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        int Dexterity(int? effect) => ItemWorldPoe2.World([On("Bow", Poe2Equipment.Weapon1Row), On("Quiver", Poe2Equipment.Offhand1Row, ItemWorldPoe2.With(("additional_dexterity", 40))),
            On("Ring", Poe2Equipment.Ring1Row, effect is int e ? [ItemWorldPoe2.With(("additional_dexterity", 30)), ItemWorldPoe2.With(("quiver_mod_effect_+%", e))] : [ItemWorldPoe2.With(("additional_dexterity", 30))])]).Sheet.Dexterity;
        Assert.Equal(40 * value / 100, Dexterity(value) - Dexterity(null));
        output.WriteLine($"{Dexterity(null)}");
    }

    [Theory]
    [InlineData("projectile_damage_+%_if_youve_dealt_melee_hit_recently", 6)]
    [InlineData("melee_damage_+%_if_youve_dealt_projectile_attack_hit_recently", 5)]
    public void Damage_after_a_hit_of_the_other_kind(string stat, int wieldable)
    {
        if (!Ready) return;
        double Second(bool after, int value)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(wieldable),
                Stats = Of(("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)) }, Of((stat, value)));
            string field = wieldable == 6 ? "_meleeHitAt" : "_projectileAttackHitAt";
            if (after) WornStats.Set(s, field, t);
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t + 0.1);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.2);
            for (double at = t + 0.2; at < t + 3 && s.MonsterLife(0) == life; at += 1 / 30.0) s.Tick(at);
            return life - s.MonsterLife(0);
        }
        double plain = Second(true, 0);
        Assert.True(plain > 500);
        Assert.InRange(Second(true, 40) / plain, 1.39, 1.41);
        Assert.Equal(Second(false, 0), Second(false, 40));
    }
}
