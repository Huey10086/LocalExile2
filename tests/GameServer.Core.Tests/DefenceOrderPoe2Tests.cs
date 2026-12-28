using System.Reflection;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The defence side of a hit, all terms together (Agents/docs/poe2-damage-order.md, steps 9 and after): a monster's resistance,
/// and a hit on the player. Every expected number is worked out by hand in the test's comment.</summary>
public class DefenceOrderPoe2Tests
{
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";

    // MajorFireResist and MajorChaosResist as the 1.0 table has them.
    static readonly Poe2MonsterResistances Table = Poe2MonsterResistances.Parse("""
        {"rows": {
          "MajorFireResist": [[[[0,75]],[[0,60]],[[0,50]],[[0,30],[45,30],[64,50],[76,90]]],NONE,NONE,NONE],
          "MajorChaosResist": [NONE,NONE,NONE,[[[0,50]],[[0,40]],[[0,35]],[[0,20],[30,20],[45,35],[50,60]]]],
          "MinorFireVuln": [[[[0,-30]],[[0,-30]],[[0,-30]],[[0,-15]]],NONE,NONE,NONE]},
         "monsters": {"ZOMBIE": ["MajorFireResist", "MajorChaosResist"], "Weak": ["MinorFireVuln"]}}
        """.Replace("NONE", "[[[0,0]],[[0,0]],[[0,0]],[[0,0]]]").Replace("ZOMBIE", Zombie));

    static Poe2Monster Monster(MonsterRarity rarity, byte level = 10, bool resists = true, string id = Zombie, params (string Stat, int Value)[] mods)
    {
        var variety = new Poe2Monsters.Variety(id, 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var varieties = new Dictionary<string, Poe2Monsters.Variety> { [id] = variety };
        return new(id, 1736, level, new MonsterObjectPoe2(205, 200, 100000, MonsterObjectPoe2.BaseComponents), resists ? Table.Attach(varieties)[id] : variety,
            Attack: new(1000, 1000, 2000, 7, 21391, 26777))
        {
            Rolled = rarity == MonsterRarity.Normal ? null : new(rarity, [], [], mods.ToDictionary(m => m.Stat, m => m.Value)),
        };
    }

    static InstanceSessionPoe2 World(Poe2Monster monster)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500), monsters: [monster], random: new Random(1)) { CombatRules = true };
        s.Handle(WornStats.AreaGenerated, 0);
        return s;
    }

    static void Curse(InstanceSessionPoe2 s, string id, int fire)
    {
        var type = typeof(InstanceSessionPoe2).GetNestedType("Debuff", BindingFlags.NonPublic)!;
        WornStats.Call(s, "AddDebuff", 0, Activator.CreateInstance(type, id, Poe2SkillKinds.Kind.Curse, null, 100.0, 1.0, 1.0,
            new Dictionary<Poe2SkillKinds.Element, int> { [Poe2SkillKinds.Element.Fire] = fire }, 0.0, 1.0));
    }

    // Inferred: the four pairs as rarities and a straight line between levels (Poe2MonsterResistances).
    [Theory]
    [InlineData(MonsterRarity.Normal, 10, 75, 50)]
    [InlineData(MonsterRarity.Normal, 80, 75, 50)]      // only the unique's changes with the level
    [InlineData(MonsterRarity.Magic, 10, 60, 40)]
    [InlineData(MonsterRarity.Rare, 10, 50, 35)]
    [InlineData(MonsterRarity.Unique, 10, 30, 20)]
    [InlineData(MonsterRarity.Unique, 40, 30, 30)]      // chaos 20 + 15 x 10 / 15
    [InlineData(MonsterRarity.Unique, 55, 41, 60)]      // fire 30 + 20 x 10 / 19 = 40.5
    [InlineData(MonsterRarity.Unique, 64, 50, 60)]
    [InlineData(MonsterRarity.Unique, 70, 70, 60)]      // fire 50 + 40 x 6 / 12
    [InlineData(MonsterRarity.Unique, 76, 75, 60)]      // 90, capped
    public void A_monster_resists_by_its_type_its_rolled_rarity_and_its_level(MonsterRarity rarity, byte level, int fire, int chaos)
    {
        // The object itself was placed as a normal one: the rarity it was rolled to counts.
        var s = World(Monster(rarity, level));
        Assert.Equal((fire, chaos, 0, 0), (s.MonsterResistance(0, Poe2DamageType.Fire, 1), s.MonsterResistance(0, Poe2DamageType.Chaos, 1),
            s.MonsterResistance(0, Poe2DamageType.Cold, 1), s.MonsterResistance(0, Poe2DamageType.Physical, 1)));
        Assert.Equal(1 - fire / 100.0, s.MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 1), 6);
        Assert.Equal(0, World(Monster(rarity, level, resists: false)).MonsterResistance(0, Poe2DamageType.Fire, 1));
    }

    // A boss that is placed as a unique one and rolled to nothing: the unique's 30, not the normal one's 75.
    [Fact]
    public void A_monster_placed_as_a_unique_resists_as_one()
    {
        var m = Monster(MonsterRarity.Normal);
        Assert.Equal(30, World(m with { Object = m.Object with { Rarity = MonsterRarity.Unique } }).MonsterResistance(0, Poe2DamageType.Fire, 1));
    }

    [Fact]
    public void A_vulnerable_monster_takes_more() =>
        Assert.Equal(1.3, World(Monster(MonsterRarity.Normal, id: "Weak")).MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 1), 6);

    // Client: 0x14271f680 and 0x14271f8f0. Rare, so exposures and curses count 70 %.
    // 50 of its type + 50 of its modifier = 100. Curses of -30 and -11: -21 and -7.7 = -8. Fire Exposure 20 and Elemental Exposure 10: 14 and 7.
    // 100 - 29 - 21 = 50, under its maximum of 75 + 10. (Capped first it would be 85 - 50 = 35.) Penetration 20 leaves 30: 0.70.
    [Fact]
    public void Every_curse_and_both_exposures_come_off_before_the_cap_and_penetration_after_it()
    {
        var s = World(Monster(MonsterRarity.Rare, mods: [("base_fire_damage_resistance_%", 50), ("base_maximum_fire_damage_resistance_%", 10),
            ("curse_effect_on_self_+%_final_from_rarity", -30)]));
        Assert.Equal(85, s.MonsterResistance(0, Poe2DamageType.Fire, 1));
        Curse(s, "First", -30);
        Assert.Equal(79, s.MonsterResistance(0, Poe2DamageType.Fire, 1));      // 100 - 21
        Curse(s, "Second", -11);
        Assert.Equal(71, s.MonsterResistance(0, Poe2DamageType.Fire, 1));
        WornStats.Call(s, "ExposeMonster", 0, 50.0, 1.0, 20.0);
        Assert.Equal(57, s.MonsterResistance(0, Poe2DamageType.Fire, 1));
        WornStats.Call(s, "ExposeMonster", 0, 50.0, 1.0, 10.0, "exposure_elemental");
        Assert.Equal(50, s.MonsterResistance(0, Poe2DamageType.Fire, 1));
        s.BonusPlayerStats["base_reduce_enemy_fire_resistance_%"] = 20;
        WornStats.Call(s, "ForgetCombatStats");
        Assert.Equal(0.7, s.MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 1), 6);
        // Penetration does not go below 0.
        s.BonusPlayerStats["base_reduce_enemy_fire_resistance_%"] = 80;
        WornStats.Call(s, "ForgetCombatStats");
        Assert.Equal(1, s.MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 1), 6);
    }

    // Client: 0x14282b440 with GameConstants 2, 7/4, 3 and 4.5 %. Level 79: 2 + 79 x 1.75 = 140 (138.25 cut); 1.045^79 = 32.37.
    // The type's percent counts three times: Diretusk Boar 30: 140 + 126 = 266, x 32.37 = 8610; Gozen 100: 140 + 420 = 560, x 32.37 = 18127;
    // none: 4531. "Extra armour" adds 100 to the percent: the boar 130: 140 + 546 = 686, x 32.37 = 22205.
    // A hit of 1143 keeps 11430 / (11430 + armour): 0.5704, 0.3867, 0.7161; 22205 would take 66 %.
    [Theory]
    [InlineData(30, 0, 8610, 651.9)]
    [InlineData(100, 0, 18127, 442.0)]
    [InlineData(0, 0, 4531, 818.5)]
    [InlineData(30, 100, 22205, 388.4)]
    public void A_monsters_armour_has_its_types_share_and_its_modifiers(int type, int extra, int armour, double left)
    {
        InstanceSessionPoe2 Made(bool on = true)
        {
            var m = Monster(MonsterRarity.Rare, 79, mods: [("monster_additional_strength_ratio_%_for_armour", extra)]);
            var s = World(m with { Variety = m.Variety! with { ArmourRatio = type }, LevelStats = new(79, 1000, 0, 0, 0, 887, 4540) });
            s.MonsterTypeArmour = on;
            return s;
        }
        var s = Made();
        Assert.Equal(armour, s.MonsterArmour(0, 1));
        Assert.Equal(left, (double)WornStats.Call(s, "PhysicalHitTaken", 0, 1143.0, 1.0)!, 1);
        // Before, every type had DefaultMonsterStats' 4540.
        Assert.Equal(4540, Made(on: false).MonsterArmour(0, 1));
    }

    // Client: 0x14282b0f0 with 18, 6, 2 and 0.75 %. Level 79: 18 + 474 = 492; 1.0075^79 = 1.80. The type's 35 percent count twice:
    // 492 + 344 = 836, x 1.80 = 1504; with "extra evasion" 135: 492 + 1328 = 1820, x 1.80 = 3276.
    [Fact]
    public void A_monsters_evasion_has_its_modifiers_beside_its_types_share()
    {
        int Evasion(int extra)
        {
            var m = Monster(MonsterRarity.Rare, 79, mods: [("monster_additional_dexterity_ratio_%_for_evasion", extra)]);
            return World(m with { Variety = m.Variety! with { EvasionRatio = 35 }, LevelStats = new(79, 1000, 0, 0, 0, 887, 4540) }).MonsterEvasion(0, 1);
        }
        Assert.Equal((1504, 3276), (Evasion(0), Evasion(100)));
    }

    // The two monsters of the lab's film, as the data file has them: the client drew the boar's armour as above the level's and Gozen's as
    // more than twice it.
    [Theory]
    [InlineData("Metadata/Monsters/GoreCharger/GoreCharger", 30, 8610)]
    [InlineData("Metadata/Monsters/RustKing/TheRustKingBossMAP", 100, 18127)]
    public void The_boar_and_Gozen_have_the_armour_the_client_shows(string id, int type, int armour)
    {
        string file = Poe2Monsters.DefaultPath.Replace(".json", "-endgame.json");
        if (Poe2Monsters.Load(file).GetValueOrDefault(id) is not { ArmourRatio: { } ratio } v) return;
        Assert.Equal((type, armour), (ratio, Poe2Monsters.Armour(ratio, 79)));
        Assert.NotNull(v.EvasionRatio);
    }

    // The client's icons under the life bar go by these four stats (0x140478aa0). Fire 50 and chaos 35 with the object; an exposure of 20 on a
    // rare takes 14 off for as long as it lies: 36, then 50 again.
    [Fact]
    public void The_client_is_told_a_monsters_resistances_and_what_an_exposure_makes_of_them()
    {
        if (!Poe2Build.Is100) return;
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500), monsters: [Monster(MonsterRarity.Rare)], random: new Random(1)) { CombatRules = true };
        byte[] Told(params (uint, int)[] stats) => InstanceCombatPoe2.StatsUpdate(s.MonsterId(0), stats);
        bool Has(IEnumerable<byte[]> sent, byte[] message) => sent.Any(m => m.AsSpan().SequenceEqual(message));
        var entered = s.Handle(WornStats.AreaGenerated, 0).ToList();
        Assert.True(Has(entered, Told((0x12c, 50), (0x12e, 35))));
        IEnumerable<byte[]> Shown(double now) => (IEnumerable<byte[]>)WornStats.Call(s, "ShownResistancesTick", now)!;
        Assert.Empty(Shown(1));
        WornStats.Call(s, "ExposeMonster", 0, 4.0, 1.0, 20.0);
        // 14 off each element: cold and lightning fall to -14.
        Assert.True(Has(Shown(1.1), Told((0x12c, 36), (0x12b, -14), (0x12d, -14))));
        Assert.Empty(Shown(2));
        Assert.True(Has(Shown(5.1), Told((0x12c, 50), (0x12b, 0), (0x12d, 0))));
        Assert.Empty(Shown(6));
        // Switched off, nothing is told.
        s.ShowsResistances = false;
        WornStats.Call(s, "ExposeMonster", 0, 4.0, 7.0, 20.0);
        Assert.Empty(Shown(7.1));
    }

    static InstanceSessionPoe2 Defender(params (string Stat, int Value)[] stats)
    {
        var s = World(Monster(MonsterRarity.Rare, resists: false, mods: [("base_penetrate_elemental_resistances_%", 15), ("base_reduce_enemy_fire_resistance_%", 5),
            ("base_reduce_enemy_chaos_resistance_%", 10)]));
        s.MonsterCriticals = false;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        foreach (var (field, value) in new[] { ("_maximumLife", 1000), ("_playerLife", 1000), ("_maximumMana", 500), ("_playerMana", 500), ("_maximumEnergyShield", 1000) })
            WornStats.Set(s, field, value);
        return s;
    }

    static void Shock(InstanceSessionPoe2 s)
    {
        WornStats.Set(s, "_playerShockUntil", 100.0);
        WornStats.Set(s, "_playerShock", 0.2);
    }

    static int Mana(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetField("_playerMana", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;

    // 1000 physical, 40 % taken as fire: 600 and 400. Armour 6000 against 600: 6000 / (6000 + 10 x 600) = 50 %: 300.
    // Fire resistance 100, at most 75 + 5 = 80, the monster penetrates 15 + 5: 60 %: 160. 10 % reduced damage taken and a shock of 20 % in one
    // sum: x 1.10 = 330 and 176, 506 (0.9 x 1.2 = 1.08 would give 497). Energy shield 106 first; of the 400 left 25 % from mana: 100, life 300.
    [Fact]
    public void A_hit_on_the_player_through_every_term()
    {
        var s = Defender(("physical_damage_taken_%_as_fire", 40), ("base_physical_damage_reduction_rating", 6000), ("base_fire_damage_resistance_%", 100),
            ("base_maximum_fire_damage_resistance_%", 5), ("base_damage_taken_+%", -10), ("base_damage_removed_from_mana_before_life_%", 25));
        Shock(s);
        WornStats.Set(s, "_playerEnergyShield", 106);
        Assert.Equal(6000, s.PlayerArmour(1), 0);
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1000, 1000, 2000, 7, 21391, 26777), 1.0, 0, false);
        Assert.Equal((330, 176), ((int)WornStats.Call(s, "HitPart", Poe2DamageType.Physical)!, (int)WornStats.Call(s, "HitPart", Poe2DamageType.Fire)!));
        Assert.Equal((0, 400, 700), (s.PlayerEnergyShield, Mana(s), s.PlayerLife));
    }

    // 1000 physical all taken as chaos; chaos resistance 50, 10 penetrated: 40 %: 600. Elemental penetration is not its. Chaos takes the shield
    // twice: 200 of it stop 100, 500 are left; mana takes 125 (the later quarter), life 375.
    [Fact]
    public void Chaos_costs_the_energy_shield_twice_after_resistance_and_penetration()
    {
        var s = Defender(("physical_damage_taken_%_as_chaos", 100), ("base_chaos_damage_resistance_%", 50), ("base_damage_removed_from_mana_before_life_%", 25));
        WornStats.Set(s, "_playerEnergyShield", 200);
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1000, 1000, 2000, 7, 21391, 26777), 1.0, 0, false);
        Assert.Equal((0, 375, 625), (s.PlayerEnergyShield, Mana(s), s.PlayerLife));
    }

    // Client: damage_taken_+% sums base_damage_taken_+% and base_damage_taken_+%_from_shock. What is already in the amount is taken out again.
    [Theory]
    [InlineData(0, 1.2)]
    [InlineData(-10, 1.1 / 0.9)]
    [InlineData(30, 1.5 / 1.3)]
    [InlineData(-100, 1)]
    public void A_shock_on_the_player_joins_the_other_damage_taken(int other, double more)
    {
        var s = Defender(("base_damage_taken_+%", other));
        Assert.Equal(1.0, (double)WornStats.Call(s, "ShockedTaken", 1.0)!, 6);
        Shock(s);
        Assert.Equal(more, (double)WornStats.Call(s, "ShockedTaken", 1.0)!, 6);
    }
}
