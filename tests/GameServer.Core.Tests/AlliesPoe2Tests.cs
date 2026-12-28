using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The player's minions in a fight (InstanceSessionPoe2.Allies.cs): their own defences and critical hits, and what auras, banners
/// and "Allies in your Presence" modifiers add. Each aura against the same fight with another one.</summary>
public class AlliesPoe2Tests
{
    const string Sceptres = "Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre", Fire = "6a", Ice = "6b", Lightning = "6c",
        Impurity = "Unique1", Discipline = "2", Transience = "12", Malice = "4", Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    const string Warrior = "Skeletal Warrior", Frost = "Skeletal Frost Mage";

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static uint Id(int slot = 0) => InstanceGemsPoe2.GemSkillId((byte)slot);
    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    // One unique monster far away that hits with `accuracy` (0: nothing evades it) and has `evasion`.
    static InstanceSessionPoe2 World(string minion, string? sceptre = null, string? spirit = null, int level = 1, int accuracy = 0, int evasion = 0, params (string, int)[] stats)
    {
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == minion).Hash, 20, 0)];
        if (spirit is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == spirit).Hash, level, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [new Poe2Monster(Zombie, 1736, 60,
            new MonsterObjectPoe2(500, 200, 100_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }) { LevelStats = new(60, 1000, 0, 0, accuracy, evasion, 0) }]);
        s.CombatRules = s.OffenceCalc = true;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Arrange("mana", 0.01, "on");
        if (sceptre is not null) s.Arrange("wear", 0.01, Sceptres + sceptre);
        Run(s, 0.1, 2);
        return s;
    }

    // What the worn sceptre's aura gives, at the level the sceptre gives it.
    static int Amount(InstanceSessionPoe2 s, string effect, string stat) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect)
        .At(s.WeaponSkillLevel)!.Combat!.Sets![0].Stats[stat];

    static object Minion(InstanceSessionPoe2 s) => WornStats.Call(s, "FindMinion", s.MinionsOf(Id())[0])!;
    static object Of(object minion, string field) => minion.GetType().GetField(field)!.GetValue(minion)!;
    static void Put(object minion, string field, object value) => minion.GetType().GetField(field)!.SetValue(minion, value);

    // The life a hit of 1000 of one type takes from the minion; null: it evades it.
    static int? Takes(InstanceSessionPoe2 s, Poe2DamageType type, double at = 2, int damage = 1000)
    {
        var hit = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>());
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = new(hit, hit) });
        return (int?)WornStats.Call(s, "AllyTakes", Minion(s), 0, new Poe2Monsters.Attack(damage, damage, 1000, 10, 0, 0), damage, at);
    }

    // Shockwave Totem's levels give it totem_elemental_resistance_% and totem_chaos_resistance_%, Reinforced Totems 40 more, and II 10 to the maximum of 75.
    [Theory]
    [InlineData(1, null, 0, 0)]
    [InlineData(1, "SupportReinforcedTotemsPlayer", 40, 0)]
    [InlineData(1, "SupportReinforcedTotemsPlayerTwo", 40, 0)]
    [InlineData(20, null, 75, 35)]
    [InlineData(20, "SupportReinforcedTotemsPlayer", 75, 35)]
    [InlineData(20, "SupportReinforcedTotemsPlayerTwo", 85, 35)]
    public void A_totem_has_the_resistances_of_its_gem_and_of_its_supports(int level, string? support, int elemental, int chaos)
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "ShockwaveTotemPlayer").Hash, level, 0)];
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [new Poe2Monster(Zombie, 1736, 60,
            new MonsterObjectPoe2(500, 200, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) }]);
        s.CombatRules = true;
        Run(s, 0.1, 1);
        s.Arrange("wear", 1, "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1");
        WornStats.Call(s, "PlaceTotem", Id(), (205, 200), 1.0);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
            Assert.Equal(1000 - 10 * elemental, Takes(s, type, 1.1));
        Assert.Equal(1000 - 10 * chaos, Takes(s, Poe2DamageType.Chaos, 1.1));
    }

    static int Unshielded(InstanceSessionPoe2 s, Poe2DamageType type)
    {
        Put(Minion(s), "EnergyShield", 0.0);
        return Takes(s, type)!.Value;
    }

    // ---- Their own ----

    [Fact]
    public void The_clients_armour_and_evasion_rules_give_the_games_own_table()
    {
        if (!Ready) return;
        foreach (var level in Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")).Take(90))
        {
            Assert.InRange(Poe2Monsters.Armour(0, level.Level), level.Armour * 0.985 - 1, level.Armour * 1.015 + 1);
            Assert.InRange(Poe2Monsters.Evasion(0, level.Level), level.Evasion * 0.985 - 1, level.Evasion * 1.015 + 1);
        }
    }

    // A spectre or companion has a wild monster's row, without a minion's own resistances: its type's armour counts all the same.
    [Fact]
    public void An_ally_of_an_armoured_type_has_its_armour_and_evasion()
    {
        if (!Ready) return;
        var s = World(Warrior);
        var own = (Poe2Monster)Of(Minion(s), "Monster");
        Put(Minion(s), "Monster", own with { Variety = own.Variety! with { Resistances = null, ArmourRatio = 30, EvasionRatio = 35 } });
        (double, double) Both() => ((double)WornStats.Call(s, "AllyArmour", Minion(s), 2.0)!, (double)WornStats.Call(s, "AllyEvasion", Minion(s), 2.0)!);
        Assert.Equal((Poe2Monsters.Armour(30, own.Level), Poe2Monsters.Evasion(35, own.Level)), Both());
        s.MonsterTypeArmour = false;
        Assert.Equal((0, 0), Both());
    }

    [Fact]
    public void A_warriors_armour_takes_its_share_of_a_physical_hit_and_of_no_other()
    {
        if (!Ready) return;
        var s = World(Warrior);
        double armour = Poe2Monsters.Armour(50, ((Poe2Monster)Of(Minion(s), "Monster")).Level);
        Assert.True(armour > 500);
        Assert.Equal(1000 * (1 - armour / (armour + 10 * 1000)), Takes(s, Poe2DamageType.Physical)!.Value, 1.0);
        Assert.Equal(1000, Takes(s, Poe2DamageType.Chaos));
    }

    [Theory]
    [InlineData(Frost, Poe2DamageType.Cold)]
    [InlineData("Skeletal Storm Mage", Poe2DamageType.Lightning)]
    [InlineData("Skeletal Arsonist", Poe2DamageType.Fire)]
    public void A_mage_resists_half_of_its_own_element(string minion, Poe2DamageType own)
    {
        if (!Ready) return;
        var s = World(minion);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos })
            Assert.Equal(type == own ? 500 : 1000, Unshielded(s, type));
    }

    [Fact]
    public void A_mages_energy_shield_is_fifteen_percent_of_its_life_and_takes_damage_first()
    {
        if (!Ready) return;
        var s = World(Frost);
        var m = Minion(s);
        double life = ((Poe2Monster)Of(m, "Monster")).Object.Life, shield = (double)Of(m, "EnergyShield");
        Assert.Equal(15.0 / 85, shield / life, 3);
        Assert.Equal(0, Takes(s, Poe2DamageType.Fire, damage: (int)shield / 2));
        Assert.Equal(shield - (int)shield / 2, (double)Of(m, "EnergyShield"), 6);
        Assert.Equal((int)Math.Round(1000 - (shield - (int)shield / 2)), Takes(s, Poe2DamageType.Fire)!.Value);
        Put(m, "EnergyShield", 200.0);                   // chaos takes twice as much of it
        Assert.Equal(900, Takes(s, Poe2DamageType.Chaos));
        Run(s, 2, 5.9);
        Assert.Equal(0.0, Of(m, "EnergyShield"));
        Run(s, 5.9, 7);                                  // four seconds later an eighth a second
        Assert.InRange((double)Of(m, "EnergyShield"), shield * 0.125 * 0.7, shield * 0.125 * 1.1);
        Run(s, 7, 15);
        Assert.Equal(shield, Of(m, "EnergyShield"));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(0)]
    [InlineData(100)]       // "Minions have {0}% increased Evasion Rating"
    public void Hits_on_a_minion_can_be_evaded(int increased)
    {
        if (!Ready) return;
        var s = World(Warrior, accuracy: 300, stats: ("minion_evasion_rating_+%", increased));
        int evasion = Poe2Monsters.Evasion(0, ((Poe2Monster)Of(Minion(s), "Monster")).Level) * (100 + increased) / 100;
        int landed = Enumerable.Range(0, 20_000).Count(_ => Takes(s, Poe2DamageType.Chaos) is not null);
        Assert.InRange(landed / 20_000.0, Poe2OffenceCalc.HitChance(300, evasion, againstPlayer: true) - 0.012, Poe2OffenceCalc.HitChance(300, evasion, againstPlayer: true) + 0.012);
        Assert.True(landed < 16_000, $"{landed}");
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(true, 0.05)]
    [InlineData(false, 0.0)]        // the same hits with the monsters' critical hits switched off
    public void A_monsters_attack_on_a_minion_is_critical_as_often_as_on_the_player(bool on, double share)
    {
        if (!Ready) return;
        var s = World(Warrior);
        s.MonsterCriticals = on;
        var hit = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Chaos] = 100 }, new Dictionary<string, int>()) { Attack = true };
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = new(hit, hit, Critical: 500) });
        var taken = Enumerable.Range(0, 20_000).Select(_ => (int)WornStats.Call(s, "AllyTakes", Minion(s), 0, new Poe2Monsters.Attack(1000, 1000, 1000, 10, 0, 0), 1000, 2.0)!).ToList();
        Assert.All(taken, t => Assert.True(t is 1000 or 1300, $"{t}"));
        Assert.InRange(taken.Count(t => t == 1300) / 20_000.0, share == 0 ? 0 : share - 0.007, share == 0 ? 0 : share + 0.007);
    }

    // What the minion's hit of 1000 deals when the critical roll is this.
    static int Hit(InstanceSessionPoe2 s, double roll)
    {
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(roll);
        return (int)Math.Round(1000 * (double)WornStats.Call(s, "AllyCritical", Minion(s), 0, 2.0)!);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(Warrior, "minion", 0, 0, 0.05, 2000)]
    [InlineData(Warrior, "minion", 100, 50, 0.10, 2500)]
    [InlineData(Warrior, "allies_in_presence", 100, 50, 0.10, 2500)]
    [InlineData(Frost, "minion", 0, 0, 0.11, 2000)]                  // Frost Bolt's own chance
    [InlineData("Skeletal Storm Mage", "minion", 0, 0, 0.09, 2000)]
    public void A_minion_scores_critical_hits(string minion, string whose, int chance, int bonus, double share, int damage)
    {
        if (!Ready) return;
        var s = World(minion, stats: [(whose + "_critical_strike_chance_+%", chance), (whose + "_critical_strike_multiplier_+", bonus)]);
        // A roll just under the chance is critical, one just over it is not.
        Assert.Equal(damage, Hit(s, share - 1e-6));
        Assert.Equal(1000, Hit(s, share + 1e-6));
    }

    // global_always_hit of PlayerMinionIntrinsicStats: with the worst roll and a monster that evades nearly everything.
    [Fact]
    public void A_minions_attack_always_hits()
    {
        if (!Ready) return;
        var target = SkillsWestWorldPoe2.Still(208, 200, 100_000_000) with { LevelStats = new(60, 1000, 0, 0, 0, 1_000_000, 0) };
        var s = SkillsWestWorldPoe2.Fight("SummonSkeletalWarriorsPlayer", 1, [target], CharacterClass.Witch, []);
        (s.CombatRules, s.CombatRandom) = (true, new ItemWorldPoe2.Always(0.9999));
        Assert.True(Poe2OffenceCalc.HitChance(1000, 1_000_000) < 0.5);
        Run(s, 0.1, 8);
        Assert.NotEmpty(s.MinionsOf(Id()));
        Assert.True(s.MonsterLife(0) < 100_000_000);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 1.1)]
    [InlineData(40, 1.4)]
    public void Allies_in_the_presence_walk_faster(int percent, double times)
    {
        if (!Ready) return;
        double Speed(int value)
        {
            var s = World(Warrior, stats: ("allies_in_presence_movement_speed_+%", value));
            s.Handle(Convert.FromHexString("00630080B400000000"), 2);
            Run(s, 2, 4);                                                   // it follows the player
            return ((MonsterWalk)Of(Minion(s), "Walk")).Speed;
        }
        Assert.Equal(times, Speed(percent) / Speed(0), 0.001);
    }

    // ---- The auras ----

    [Theory]
    [InlineData(Fire, Poe2DamageType.Fire, "PurityOfFirePlayer")]
    [InlineData(Ice, Poe2DamageType.Cold, "PurityOfIcePlayer")]
    [InlineData(Lightning, Poe2DamageType.Lightning, "PurityOfLightningPlayer")]
    [InlineData(Impurity, Poe2DamageType.Chaos, "ImpurityPlayer")]
    [Trait("Confirms", "PurityOfFirePlayer")]
    [Trait("Confirms", "PurityOfIcePlayer")]
    [Trait("Confirms", "PurityOfLightningPlayer")]
    [Trait("Confirms", "ImpurityPlayer")]
    public void A_purity_protects_the_allies_in_the_presence(string sceptre, Poe2DamageType type, string effect)
    {
        if (!Ready) return;
        var s = World(Warrior, sceptre);
        int percent = Amount(s, effect, $"base_skill_buff_{type.ToString().ToLowerInvariant()}_damage_resistance_%_to_apply");
        Assert.Equal(1000 - percent * 10, Takes(s, type));
        Assert.Equal(1000, Takes(World(Warrior, Malice), type));
        // Outside the presence: nothing.
        s.BonusPlayerStats["presence_area_+%"] = -100;
        WornStats.Call(s, "BuiltUpChanged", 2.0);
        Put(Minion(s), "Walk", new MonsterWalk(260, 200, 1));
        Assert.Equal(1000, Takes(s, type));
    }

    [Fact]
    [Trait("Confirms", "DisciplinePlayer")]
    public void Discipline_gives_the_allies_energy_shield()
    {
        if (!Ready) return;
        double Shield(string minion, string sceptre) => (double)Of(Minion(World(minion, sceptre)), "EnergyShield");
        int more = Amount(World(Warrior, Discipline), "DisciplinePlayer", "base_skill_buff_total_maximum_energy_shield_+_to_apply");
        Assert.Equal(more, Shield(Warrior, Discipline) - Shield(Warrior, Malice));
        Assert.Equal(more, Shield(Frost, Discipline) - Shield(Frost, Malice));
    }

    [Fact]
    [Trait("Confirms", "TransiencePlayer")]
    public void Transience_quickens_the_allies()
    {
        if (!Ready) return;
        double Speed(string minion, string sceptre) { var s = World(minion, sceptre); return (double)WornStats.Call(s, "MinionSpeedMore", Minion(s), 2.0)!; }
        double more = Amount(World(Warrior, Transience), "TransiencePlayer", "base_skill_aura_buff_skill_speed_+%_to_apply") / 100.0;
        foreach (string minion in new[] { Warrior, Frost })
            Assert.Equal(more, Speed(minion, Transience) - Speed(minion, Malice), 6);
    }

    [Theory]
    [InlineData("allies_in_presence_resist_all_elements_%", 30, Poe2DamageType.Cold, 700)]
    [InlineData("allies_in_presence_resist_all_elements_%", 100, Poe2DamageType.Cold, 250)]          // 75 % at most
    [InlineData("allies_in_presence_chaos_damage_resistance_%", 30, Poe2DamageType.Chaos, 700)]
    [InlineData("minion_elemental_resistance_%", 30, Poe2DamageType.Fire, 700)]
    [InlineData("minion_chaos_resistance_%", 30, Poe2DamageType.Chaos, 700)]
    [InlineData("minion_fire_damage_resistance_%", 30, Poe2DamageType.Fire, 700)]
    [InlineData("minion_cold_damage_resistance_%", 30, Poe2DamageType.Cold, 700)]
    [InlineData("minion_lightning_damage_resistance_%", 30, Poe2DamageType.Lightning, 700)]
    [InlineData("minion_lightning_damage_resistance_%", 30, Poe2DamageType.Fire, 1000)]
    public void A_modifier_for_allies_or_minions_gives_its_resistance(string stat, int value, Poe2DamageType type, int taken)
    {
        if (!Ready) return;
        Assert.Equal(taken, Takes(World(Warrior, stats: (stat, value)), type));
    }

    [Theory]
    [InlineData("minion_maximum_all_elemental_resistances_%", Poe2DamageType.Fire, 200)]
    [InlineData("allies_in_presence_additional_maximum_all_elemental_resistances_%", Poe2DamageType.Fire, 200)]
    [InlineData("minion_base_maximum_fire_damage_resistance_%", Poe2DamageType.Fire, 200)]
    [InlineData("minion_base_maximum_cold_damage_resistance_%", Poe2DamageType.Cold, 200)]
    [InlineData("minion_base_maximum_lightning_damage_resistance_%", Poe2DamageType.Lightning, 200)]
    [InlineData("minion_base_maximum_lightning_damage_resistance_%", Poe2DamageType.Cold, 250)]
    public void A_higher_maximum_lets_more_resistance_count(string stat, Poe2DamageType type, int taken)
    {
        if (!Ready) return;
        Assert.Equal(taken, Takes(World(Warrior, stats: [(stat, 5), ("minion_elemental_resistance_%", 200)]), type));
    }

    [Fact]
    public void A_share_of_a_minions_life_is_added_as_energy_shield()
    {
        if (!Ready) return;
        var s = World(Warrior, stats: ("minion_maximum_life_%_to_gain_as_maximum_energy_shield", 10));
        Assert.Equal(((Poe2Monster)Of(Minion(s), "Monster")).Object.Life * 0.1, (double)Of(Minion(s), "EnergyShield"), 1.0);
    }

    // ---- The banners ----

    static InstanceSessionPoe2 Planted(string minion, string banner, int level, bool plant, params (string, int)[] stats)
    {
        var s = World(minion, spirit: banner, level: level, stats: stats);
        double at = 2;
        for (int k = 0; k < 10; k++, at += 0.5) { WornStats.Call(s, "GainGlory", 0, at); Run(s, at, at + 0.5); }
        if (plant) s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
        Run(s, at, at + 1);
        Assert.Equal(plant, s.BannerOf(banner) is not null);
        return s;
    }

    const double Late = 8;   // the banner stands from 7 on

    [Theory]
    [Trait("Confirms", "WarBannerReservationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void War_Banner_makes_the_attacks_of_the_allies_inside_it_stronger_faster_and_surer(int level)
    {
        if (!Ready) return;
        (double Damage, double Speed, int Accuracy) Of(string minion, bool plant)
        {
            var s = Planted(minion, "WarBannerReservationPlayer", level, plant);
            return ((double)WornStats.Call(s, "MinionDamageMore", Minion(s), Late)!, (double)WornStats.Call(s, "MinionSpeedMore", Minion(s), Late)!,
                (int)WornStats.Call(s, "AllyStat", Minion(s), "accuracy_rating_+%", Late)!);
        }
        var (plain, with) = (Of(Warrior, false), Of(Warrior, true));
        Assert.Equal(1.25, with.Damage / plain.Damage, 6);
        Assert.Equal(0.25, with.Speed - plain.Speed, 6);
        Assert.Equal((0, 50), (plain.Accuracy, with.Accuracy));
        (plain, with) = (Of(Frost, false), Of(Frost, true));             // a spell is no attack
        Assert.Equal((plain.Damage, plain.Speed), (with.Damage, with.Speed));
    }

    [Theory]
    [Trait("Confirms", "DefianceBannerReservationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Defiance_Banner_gives_the_allies_inside_it_armour_evasion_and_speed(int level)
    {
        if (!Ready) return;
        (double Armour, double Evasion, double Speed) Of(bool plant)
        {
            var s = Planted(Warrior, "DefianceBannerReservationPlayer", level, plant);
            return ((double)WornStats.Call(s, "AllyArmour", Minion(s), Late)!, (double)WornStats.Call(s, "AllyEvasion", Minion(s), Late)!, (double)WornStats.Call(s, "AllyMoveSpeed", Minion(s), Late)!);
        }
        var (plain, with) = (Of(false), Of(true));
        Assert.True(plain.Armour > 0 && plain.Evasion > 0);
        Assert.Equal(1.30, with.Armour / plain.Armour, 6);
        Assert.Equal(1.30, with.Evasion / plain.Evasion, 6);
        Assert.Equal(1.30, with.Speed / plain.Speed, 6);
    }

    [Theory]
    [Trait("Confirms", "DreadBannerReservationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Dread_Banner_raises_the_maximum_resistances_of_the_allies_inside_it(int level)
    {
        if (!Ready) return;
        int Taken(bool plant) => Takes(Planted(Warrior, "DreadBannerReservationPlayer", level, plant, ("minion_elemental_resistance_%", 200)), Poe2DamageType.Fire, Late)!.Value;
        Assert.Equal(40, Taken(false) - Taken(true));
    }

    [Theory]
    [Trait("Confirms", "DreadBannerReservationPlayer")]
    [InlineData(1, 1.6)]
    [InlineData(20, 1.6)]
    public void Dread_Banner_raises_the_ailment_threshold_of_the_allies_inside_it(int level, double more)
    {
        if (!Ready) return;
        double Threshold(bool plant)
        {
            var s = Planted(Warrior, "DreadBannerReservationPlayer", level, plant);
            return (double)WornStats.Call(s, "MinionAilmentThreshold", Minion(s), Late)!;
        }
        Assert.Equal(more, Threshold(true) / Threshold(false), 6);
    }

    [Fact]
    public void The_client_is_told_what_an_ally_gets_and_when_it_ends()
    {
        if (!Ready) return;
        var s = World(Warrior, Transience);
        uint id = s.MinionsOf(Id())[0];
        var told = ((uint Key, int Value)[])Of(Minion(s), "Told");
        Assert.Contains((Protocol.Poe2Build.Stat(0x4ca8), Amount(s, "TransiencePlayer", "base_skill_aura_buff_skill_speed_+%_to_apply")), told);
        s.Arrange("wear", 2, Sceptres + Malice);
        var sent = Enumerable.Range(0, 30).SelectMany(k => s.Tick(2 + k / 30.0)).ToList();
        Assert.Contains(sent, m => m.AsSpan().SequenceEqual(InstanceCombatPoe2.StatsUpdate(id, [(Protocol.Poe2Build.Stat(0xc7b), 0), (Protocol.Poe2Build.Stat(0x4ca8), 0)])));
    }
}
