using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2's hit and defence rules (wave 104): <see cref="Poe2CombatRules"/> and the session behind
/// Game_POE2_COMBAT_RULES.</summary>
public class CombatRulesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    [Theory]
    [InlineData(1, 0)]
    [InlineData(15, 0)]
    [InlineData(16, -10)]     // Act 2
    [InlineData(32, -10)]
    [InlineData(33, -20)]     // Act 3
    [InlineData(45, -30)]     // Act 4
    [InlineData(54, -40)]
    [InlineData(60, -50)]
    [InlineData(65, -60)]     // maps
    [InlineData(100, -60)]
    public void The_resistance_penalty_follows_ResistancePenaltyPerAreaLevel(int level, int penalty) =>
        Assert.Equal(penalty, Poe2CombatRules.ResistancePenalty(level));

    [Fact]
    public void Armour_reduces_a_hit_by_armour_over_armour_plus_ten_times_the_damage()
    {
        Assert.Equal(0.5, Poe2CombatRules.ArmourReduction(1000, 100), 6);
        Assert.Equal(1000 / 1500.0, Poe2CombatRules.ArmourReduction(1000, 50), 6);
        Assert.Equal(0.9, Poe2CombatRules.ArmourReduction(1_000_000, 1), 6);           // the player's 90 % cap
        Assert.Equal(0.75, Poe2CombatRules.ArmourReduction(1_000_000, 1, Poe2CombatRules.MonsterMaxPhysicalReduction), 6);
        Assert.Equal(0, Poe2CombatRules.ArmourReduction(0, 100));
    }

    [Fact]
    public void The_hit_chance_is_PoE2s_and_never_under_five_percent()
    {
        Assert.Equal(100, Poe2CombatRules.HitChance(100, 0));
        Assert.Equal(31, Poe2CombatRules.HitChance(100, 1000));                 // 1.25 × 100 / (100 + 300) = 31.25 %
        Assert.Equal(63, Poe2CombatRules.HitChance(1000, 3333));                // 1250 / 1999.9 = 62.5 %
        Assert.Equal(5, Poe2CombatRules.HitChance(1, 1_000_000));
        Assert.Equal(5, Poe2CombatRules.HitChance(0, 0));
    }

    // Read in the client at level 80 (2026-12-25): the Count's spearman (MonsterTypes Evasion 50) and ranger (60).
    [Theory]
    [InlineData(50, 80, 1802)]
    [InlineData(60, 80, 1981)]
    [InlineData(0, 1, 24)]
    public void A_monsters_evasion_counts_its_types_share(int ratio, int level, int evasion) =>
        Assert.Equal(evasion, Poe2Monsters.Evasion(ratio, level));

    [Fact]
    public void Accuracy_falls_off_from_20_to_90_units()
    {
        Assert.Equal(1000, Poe2CombatRules.AccuracyAtDistance(1000, 10));
        Assert.Equal(1000, Poe2CombatRules.AccuracyAtDistance(1000, 20));
        Assert.Equal(550, Poe2CombatRules.AccuracyAtDistance(1000, 55));        // half way: −45 %
        Assert.Equal(100, Poe2CombatRules.AccuracyAtDistance(1000, 90));
        Assert.Equal(100, Poe2CombatRules.AccuracyAtDistance(1000, 500));
    }

    [Fact]
    public void A_players_accuracy_is_six_a_level_and_eight_a_dexterity()
    {
        Assert.Equal(6 * 10 + 8 * 20, Poe2CombatRules.PlayerAccuracy(10, 20, 0, 0));
        Assert.Equal((6 + 8 * 15 + 50) * 1.5, Poe2CombatRules.PlayerAccuracy(1, 15, 50, 50));
    }

    [Fact]
    public void Resistances_cap_at_their_maximum_and_floor_at_minus_200()
    {
        Assert.Equal(75, Poe2CombatRules.CappedResistance(120));
        Assert.Equal(80, Poe2CombatRules.CappedResistance(120, 80));
        Assert.Equal(90, Poe2CombatRules.CappedResistance(120, 95));            // never above 90
        Assert.Equal(-200, Poe2CombatRules.CappedResistance(-500));
        Assert.Equal(0.25, Poe2CombatRules.ResistFactor(75), 6);
        Assert.Equal(1.6, Poe2CombatRules.ResistFactor(-60), 6);
    }

    [Fact]
    public void Penetration_takes_a_positive_resistance_down_to_zero_only()
    {
        Assert.Equal(30, Poe2CombatRules.Penetrated(50, 20));
        Assert.Equal(0, Poe2CombatRules.Penetrated(30, 40));
        Assert.Equal(-20, Poe2CombatRules.Penetrated(-20, 10));
        Assert.Equal(40, Poe2CombatRules.Penetrated(40, 0));
    }

    [Fact]
    public void Crits_and_block_use_the_data()
    {
        Assert.Equal(5, Poe2CombatRules.CriticalChance(Poe2CombatRules.UnarmedCriticalChance, 0, 0), 6);
        Assert.Equal(10, Poe2CombatRules.CriticalChance(500, 0, 100), 6);
        Assert.Equal(100, Poe2CombatRules.CriticalChance(5000, 0, 1000), 6);
        Assert.Equal(2.0, Poe2CombatRules.CriticalMultiplier(Poe2CombatRules.PlayerCriticalBonus), 6);
        Assert.Equal(1.3, Poe2CombatRules.CriticalMultiplier(Poe2CombatRules.MonsterCriticalBonus), 6);
        Assert.Equal(26, Poe2CombatRules.BlockChance(20, 30, 0));
        Assert.Equal(50, Poe2CombatRules.BlockChance(40, 100, 0));              // the 50 % maximum
        Assert.Equal(55, Poe2CombatRules.BlockChance(40, 100, 5));
        Assert.Equal(0, Poe2CombatRules.BlockChance(0, 100, 0));
    }

    [Fact]
    public void Recovery_constants_come_from_the_character_and_GameConstants()
    {
        Assert.Equal(4, InstanceSessionPoe2.EnergyShieldRechargeDelay);         // BaseShieldRegenCooldownTimeMs (was 2)
        Assert.Equal(0.125, InstanceSessionPoe2.EnergyShieldRechargePerSecond, 6);
        Assert.Equal(0.04, InstanceSessionPoe2.ManaRegenPerSecond, 6);
        Assert.Equal(2, Poe2CombatRules.RechargeDelay(100), 6);                 // 100 % faster start
        Assert.Equal(40000, Poe2CombatRules.LeechDamage(99999));
    }

    [Fact]
    public void Ailment_chances_and_chill_use_the_GameConstants_multipliers()
    {
        Assert.Equal(25, Poe2CombatRules.ShockChance(100, 100), 6);
        Assert.Equal(5, Poe2CombatRules.IgniteChance(25, 100), 6);
        Assert.Equal(100, Poe2CombatRules.IgniteChance(1000, 100), 6);
        Assert.Equal(10, Poe2CombatRules.ChillEffect(10, 100), 6);
        Assert.Equal(50, Poe2CombatRules.ChillEffect(80, 100), 6);
    }

    // The player at (200, 200), a zombie at (205, 200) swinging every 2 s for `damage` with `stats`'s accuracy.
    static InstanceSessionPoe2 Defending(Poe2Monsters.LevelStats stats, int damage = 1, Poe2Areas.Area? area = null)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var attack = new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, stats, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(1), area: area) { CombatRules = true };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Fact]
    public void Off_by_default()
    {
        Assert.False(new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 0, GridY: 0, Life: 10)).CombatRules);
    }

    [Fact]
    public void A_monsters_hits_are_evaded_at_the_hit_chance_by_entropy()
    {
        // Accuracy 1 against the player's base evasion 7: 1.25 / (1 + 2.1) = 40 % of the swings land.
        var session = Defending(new Poe2Monsters.LevelStats(2, 20, 10, 10, Accuracy: 1, Evasion: 0, Armour: 0));
        for (double t = 0; t <= 39.99; t += 0.05) session.Tick(t);
        int landed = 58 - session.PlayerLife;
        Assert.Equal(7, session.PlayerEvasion(0), 6);
        // Twenty swings: the entropy lands 8 of them (±1 for the counter's random start), never more or fewer.
        Assert.InRange(landed, 7, 9);
    }

    [Fact]
    public void Without_evasion_to_beat_every_hit_lands()
    {
        var session = Defending(new Poe2Monsters.LevelStats(2, 20, 10, 10, Accuracy: 1000, Evasion: 0, Armour: 0));
        for (double t = 0; t <= 20.01; t += 0.05) session.Tick(t);
        Assert.Equal(58 - 10, session.PlayerLife);   // ten swings of 1
    }

    [Fact]
    public void The_player_resists_with_the_areas_penalty()
    {
        var act3 = new Poe2Areas.Area("G3_1", 1, 40, []);
        var session = Defending(new Poe2Monsters.LevelStats(40, 20, 10, 10, 0, 0, 0), area: act3);

        Assert.Equal(-20, session.PlayerResistance(Poe2DamageType.Fire, 0));
        Assert.Equal(-20, session.PlayerResistance(Poe2DamageType.Lightning, 0));
        Assert.Equal(0, session.PlayerResistance(Poe2DamageType.Chaos, 0));     // the penalty is elemental only
        Assert.Equal(0, session.PlayerResistance(Poe2DamageType.Physical, 0));
    }

    // The client's resistance sums (0x14271f1b0, 0x142720190, 0x142721710, 0x142722c40) take a pair's stat into each of its two.
    [Theory]
    [InlineData("fire_and_cold_damage_resistance_%", 10, 10, 0, 0)]
    [InlineData("fire_and_lightning_damage_resistance_%", 10, 0, 10, 0)]
    [InlineData("cold_and_lightning_damage_resistance_%", 0, 10, 10, 0)]
    [InlineData("fire_and_chaos_damage_resistance_%", 10, 0, 0, 10)]
    [InlineData("cold_and_chaos_damage_resistance_%", 0, 10, 0, 10)]
    [InlineData("lightning_and_chaos_damage_resistance_%", 0, 0, 10, 10)]
    public void A_pairs_resistance_counts_for_both(string stat, int fire, int cold, int lightning, int chaos)
    {
        var session = Defending(new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0));
        session.BonusPlayerStats[stat] = 10;
        int Of(Poe2DamageType type) => session.PlayerResistance(type, 0);
        Assert.Equal((fire, cold, lightning, chaos),
            (Of(Poe2DamageType.Fire), Of(Poe2DamageType.Cold), Of(Poe2DamageType.Lightning), Of(Poe2DamageType.Chaos)));
    }

    // Punch (0x102) on object 0x1001 at its cell (InstanceCombatPoe2Tests).
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");

    static InstanceSessionPoe2 Attacking(Poe2Monsters.LevelStats? stats, bool rules = true)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, 20, MonsterObjectPoe2.BaseComponents), LevelStats: stats);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(1)) { CombatRules = rules };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Theory]
    [InlineData(60, 1981)]
    [InlineData(null, 905)]   // a varieties file without the share: the level's plain value
    public void An_attack_meets_the_monsters_evasion_with_its_types_share(int? ratio, int evasion)
    {
        const string id = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        var ranger = new Poe2Monster(id, 1736, 80, new MonsterObjectPoe2(210, 200, 20, MonsterObjectPoe2.BaseComponents),
            Variety: new(id, 1736, [], EvasionRatio: ratio), LevelStats: new(80, 20, 10, 10, 0, Evasion: 905, Armour: 0));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills), monsters: [ranger]);
        Assert.Equal(evasion, session.MonsterEvasion(0, 0));
    }

    [Fact]
    public void A_punch_at_a_monster_it_cannot_hit_misses_and_lands_nothing()
    {
        var session = Attacking(new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, Evasion: 1_000_000, Armour: 0));

        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        var sent = session.Tick(0.55);

        Assert.True(session.LastAttackMissed);
        Assert.DoesNotContain(sent, m => m[0] == 0x01 && m[1] == 0xcd);        // no action hit
        Assert.Equal(20, session.MonsterLife(0));
    }

    [Fact]
    public void The_players_attack_crit_chance_and_bonus_are_the_weapons_and_the_characters()
    {
        var session = Attacking(null);
        Assert.Equal(5, session.PlayerAttackCriticalChance(0x102, 0), 6);       // unarmed 5 %
        Assert.Equal(100, session.PlayerAttackCriticalBonus(0));
        // Level 1 Warrior, the client's calculators (Agents/docs/poe2-offence-calc.md): accuracy_rating_per_level 6 ×
        // (level − 1) = 0, and 6 a point of dexterity (accuracy_+_from_attribute_inherent_bonus 0x1423bc490 multiplies
        // by 6 at 0x1423bc580; ClientStrings' DexterityDescription says 8, the code wins).
        Assert.Equal(6 * session.Sheet.Dexterity, session.PlayerAccuracy(0), 6);
        // The earlier rule (Game_POE2_OFFENCE_CALC=0): 6 + 8 × its dexterity.
        session.OffenceCalc = false;
        Assert.Equal(6 + 8 * session.Sheet.Dexterity, session.PlayerAccuracy(0), 6);

    }

    [Fact]
    public void A_monsters_armour_takes_its_share_of_the_punch()
    {
        // Armour 1000 against a punch of 2–8: armour / (armour + 10 × damage) is capped at the monster's 75 %.
        var with = Attacking(new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, Armour: 1000));
        var without = Attacking(new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0));
        foreach (var s in new[] { with, without })
        {
            s.Handle(PunchZombie, 0);
            s.Handle(InstanceCombatPoe2Tests.Release, 0);
            s.Tick(0.55);
        }
        int dealtWith = 20 - with.MonsterLife(0), dealtWithout = 20 - without.MonsterLife(0);
        Assert.True(dealtWithout > 0);
        Assert.Equal(Math.Max(1, (int)Math.Round(dealtWithout * 0.25, MidpointRounding.AwayFromZero)), dealtWith);
    }

    [Fact]
    public void A_hit_met_without_evasion_keeps_the_sequence_running()
    {
        // Accuracy 1 against evasion 7: 39.5 % a swing, cut off to 39 as the client does. One swing every 2 s; the sequence would start anew after 3.33 s without one.
        var s = Defending(new Poe2Monsters.LevelStats(2, 20, 10, 10, Accuracy: 1, Evasion: 0, Armour: 0));
        var entropy = (EvasionEntropy)typeof(InstanceSessionPoe2).GetField("_playerEvasion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        int value = -1, swings = 0;
        for (double t = 0; t < 40; t += 0.05)
        {
            bool bare = swings is >= 3 and < 6;                              // three swings without evasion
            s.BonusPlayerStats["base_evasion_rating"] = bare ? -7 : 0;
            (int life, double last, int was) = (s.PlayerLife, entropy.LastAt, entropy.Value);
            s.Tick(t);
            if (entropy.LastAt == last) continue;
            swings++;
            Assert.Equal(bare ? 0 : 7, s.PlayerEvasion(t), 6);
            bool landed = s.PlayerLife < life;
            if (was >= 0)
            {
                int sum = was + (bare ? 100 : 39);
                Assert.Equal((sum % 100, sum >= 100), (entropy.Value, landed));
            }
            value = entropy.Value;
        }
        Assert.True(swings > 15 && value >= 0, swings.ToString());
    }

    static Poe2HitTypes Fiery(Poe2DamageType type) => new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
    {
        ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()), null),
    });

    [Fact]
    public void The_penalty_of_the_area_alone_counts_on_the_way_there_and_back()
    {
        (int Sheet, int Lost) In(int level)
        {
            var s = Defending(new Poe2Monsters.LevelStats(2, 20, 10, 10, Accuracy: 0, Evasion: 0, Armour: 0), 20, new Poe2Areas.Area("G3_1", 1, (byte)level, []));
            s.HitTypes = Fiery(Poe2DamageType.Fire);
            s.BonusPlayerStats["base_fire_damage_resistance_%"] = 30;
            s.Tick(0);
            s.Tick(1);
            return (s.PlayerResistance(Poe2DamageType.Fire, 1), 58 - s.PlayerLife);
        }
        int step = Enumerable.Range(2, 60).First(l => Poe2CombatRules.ResistancePenalty(l) != Poe2CombatRules.ResistancePenalty(l - 1));
        var (low, high) = (In(step - 1), In(step));
        Assert.NotEqual(low, high);
        foreach (var (level, got) in new[] { (step - 1, low), (step, high) })
        {
            int resistance = 30 - Math.Abs(Poe2CombatRules.ResistancePenalty(level));
            Assert.Equal((resistance, (int)Math.Round(20 * (1 - resistance / 100.0))), got);
        }
        Assert.Equal((low, high, low), (In(step - 1), In(step), In(step - 1)));
    }

    [Fact]
    public void Armour_past_the_cap_takes_no_more()
    {
        foreach (int cap in new[] { 90, 75, 50 })
            foreach (double hit in new[] { 10.0, 200 })
            {
                double needed = cap / (100.0 - cap) * 10 * hit;              // armour / (armour + 10 x hit) = cap
                double Left(double armour) => hit * (1 - Poe2CombatRules.ArmourReduction(armour, hit, cap));
                Assert.Equal(hit * (1 - cap / 100.0), Left(needed), 6);
                Assert.Equal(Left(needed), Left(needed * 1.01), 9);
                Assert.Equal(Left(needed), Left(needed * 100), 9);
                Assert.Equal(hit * (1 - needed * 0.9 / (needed * 0.9 + 10 * hit)), Left(needed * 0.9), 6);
                Assert.True(Left(needed * 0.99) > Left(needed) + hit * 0.0005);
            }
    }

    static InstanceSessionPoe2 Alone(uint life = 1000, uint shield = 0)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life, EnergyShield: shield, Skills: WarriorSkills), random: new Random(1)) { CombatRules = true };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static void Blow(InstanceSessionPoe2 s, int damage, double now) => WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777), now, -1, false);

    [Fact]
    public void A_hit_during_the_shields_recharge_starts_its_delay_again()
    {
        InstanceSessionPoe2 Struck()
        {
            var s = Alone(shield: 200);
            s.Tick(0);
            Blow(s, 150, 0.1);
            Assert.Equal(50, s.PlayerEnergyShield);
            for (double t = 0.2; t < 4.05; t += 0.05) s.Tick(t);
            Assert.Equal(50, s.PlayerEnergyShield);
            for (double t = 4.15; t < 5.1; t += 0.05) s.Tick(t);
            Assert.InRange(s.PlayerEnergyShield, 70, 78);                     // 12.5 % of 200 a second from 4.1 s on
            Blow(s, 20, 5.1);
            return s;
        }
        var split = Struck();
        int left = split.PlayerEnergyShield;
        for (double t = 5.15; t < 9.09; t += 0.05) { split.Tick(t); Assert.Equal(left, split.PlayerEnergyShield); }
        split.Tick(9.1);
        split.Tick(10.1);
        var one = Struck();
        one.Tick(10.1);                                                      // over the deadline in one tick
        Assert.InRange(split.PlayerEnergyShield, left + 24, left + 26);
        Assert.InRange(one.PlayerEnergyShield, split.PlayerEnergyShield - 1, split.PlayerEnergyShield + 1);
    }

    [Fact]
    public void Time_at_full_life_stores_no_regeneration()
    {
        List<double> Points(double? hurtBefore)
        {
            var s = Alone();
            s.BonusPlayerStats["base_life_regeneration_rate_per_minute"] = 30;   // a point every 2 s
            s.Tick(0);
            if (hurtBefore is { } at)
            {
                Blow(s, 10, at);
                for (double t = at + 0.1; t < at + 1.5; t += 0.1) s.Tick(t);   // three quarters of a point
                Assert.Equal(990, s.PlayerLife);
                WornStats.Set(s, "_playerLife", 1000);
            }
            for (double t = 3; t < 20; t += 0.1) s.Tick(t);
            Blow(s, 10, 20);
            var points = new List<double>();
            for (double t = 20.1; t < 27; t += 0.1) { int life = s.PlayerLife; s.Tick(t); if (s.PlayerLife > life) points.Add(Math.Round(t, 1)); }
            return points;
        }
        var fresh = Points(null);
        Assert.InRange(fresh[0], 21.9, 22.2);
        Assert.Equal(fresh, Points(0.1));
    }
}
