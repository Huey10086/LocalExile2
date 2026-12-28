using GameServer.Core.Protocol;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The passive tree's keystones, ascendancy notables and common notables on the server's stat engine
/// (<see cref="Poe2PassiveStats"/>, Agents/docs/poe2-passive-tree.md): pure rules, then nodes allocated in a session.</summary>
[Collection(SharedState.Name)]
public class PassiveStatsPoe2Tests : SharedState
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);

    static Dictionary<string, int> Bag(params (string Id, int Value)[] stats) => stats.ToDictionary(s => s.Id, s => s.Value);

    static IEnumerable<(string Id, uint Key, int Value)> Mods(params (string Id, int Value)[] stats) =>
        stats.Select(s => (s.Id, 0u, s.Value));

    // The client rounds to the nearest (poe2-sheet-vectors-100.json).
    static int Nearest(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    // ---- The attribute nodes of the real tree -------------------------------------------------------------------------

    [Fact]
    public void Every_attribute_node_gives_five_of_the_attribute_chosen_and_nothing_without_a_choice()
    {
        if (!PresetWorldPoe2.Ready) return;
        var table = PresetWorldPoe2.Passives;
        var nodes = Enumerable.Range(0, ushort.MaxValue).Select(i => table.Find((ushort)i)).OfType<Poe2Passives.Node>().Where(n => n.Attribute).ToList();
        Assert.NotEmpty(nodes);
        (int, int, int) Of(params int[] saved)
        {
            var sheet = Poe2CharacterStats.For(Warrior, 10, table.ModifiersOf(saved));
            return (sheet.Strength, sheet.Dexterity, sheet.Intelligence);
        }
        var (s, d, i) = Of();
        var gained = new Dictionary<string, (int, int, int)>
        {
            ["Strength"] = (s + 5, d, i), ["Dexterity"] = (s, d + 5, i), ["Intelligence"] = (s, d, i + 5),
        };
        foreach (var node in nodes)
        {
            Assert.Equal((s, d, i), Of(node.GraphId));
            Assert.Equal(gained.Keys.Order(), node.Choices!.Select(c => table.Find(c)!.Name).Order());
            foreach (ushort choice in node.Choices!)
                Assert.Equal(gained[table.Find(choice)!.Name], Of(Poe2Passives.Encode(node.GraphId, choice)));
        }
    }

    [Fact]
    public void The_presets_attribute_nodes_change_their_choice_in_the_session()
    {
        if (!PresetWorldPoe2.Ready) return;
        var table = PresetWorldPoe2.Passives;
        var session = PresetWorldPoe2.InWorld(1000);
        var own = session.Passives.Where(p => p >= 0).Select(Poe2Passives.Decode).Where(p => table.Find(p.Node) is { Attribute: true } && p.Choice != 0).ToList();
        Assert.NotEmpty(own);
        int Has(string attribute) => attribute switch { "Strength" => session.Sheet.Strength, "Dexterity" => session.Sheet.Dexterity, _ => session.Sheet.Intelligence };
        int left = session.PassivePointsLeft;
        double t = 0;
        foreach (var (node, had) in own)
        {
            ushort now = had;
            foreach (ushort choice in table.Find(node)!.Choices!.Where(c => c != had).Append(had))
            {
                string from = table.Find(now)!.Name, to = table.Find(choice)!.Name;
                var (less, more) = (Has(from) - 5, Has(to) + 5);
                session.Handle(new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(0).U16(choice).U8(0).ToArray(), t += 0.1);
                Assert.Equal((node, less, more, left), (node, Has(from), Has(to), session.PassivePointsLeft));
                now = choice;
            }
        }
    }

    // ---- The sheet --------------------------------------------------------------------------------------------------

    [Fact]
    public void Chaos_Inoculation_makes_maximum_life_one()
    {
        var plain = Poe2CharacterStats.For(Warrior, 10);
        var ci = Poe2CharacterStats.For(Warrior, 10, Mods((Poe2PassiveStats.ChaosInoculation, 1)));
        Assert.True(plain.MaximumLife > 1);
        Assert.Equal(1, ci.MaximumLife);
        Assert.Equal(plain.MaximumMana, ci.MaximumMana);
    }

    [Fact]
    public void Giants_Blood_halves_the_life_of_strength_and_Gemling_doubles_it()
    {
        var plain = Poe2CharacterStats.For(Warrior, 1);
        var giant = Poe2CharacterStats.For(Warrior, 1, Mods((Poe2PassiveStats.GiantsBlood, 1)));
        var gemling = Poe2CharacterStats.For(Warrior, 1, Mods(("gemling_double_basic_attribute_bonuses", 1)));
        Assert.Equal(plain.MaximumLife - plain.Strength, giant.MaximumLife);            // 2 → 1 a point
        Assert.Equal(plain.MaximumLife + 2 * plain.Strength, gemling.MaximumLife);      // 2 → 4 a point
        Assert.Equal(plain.MaximumMana + 2 * plain.Intelligence, gemling.MaximumMana);
    }

    [Fact]
    public void The_ascendancies_more_life_and_less_attributes_multiply()
    {
        var plain = Poe2CharacterStats.For(Warrior, 20);
        var titan = Poe2CharacterStats.For(Warrior, 20, Mods(("titan_maximum_life_+%_final", 15)));
        Assert.Equal(Nearest(plain.MaximumLife * 1.15), titan.MaximumLife);
        var oracle = Poe2CharacterStats.For(Warrior, 20, Mods(("oracle_maximum_life_+%_final", -15), ("oracle_maximum_mana_+%_final", -15)));
        Assert.Equal(Nearest(plain.MaximumMana * 0.85), oracle.MaximumMana);
        var gemling = Poe2CharacterStats.For(Warrior, 20, Mods(("gemling_all_attributes_+%_final", -20)));
        Assert.Equal(Nearest(plain.Strength * 0.8), gemling.Strength);
    }

    [Fact]
    public void Both_all_attributes_stats_raise_every_attribute()
    {
        var plain = Poe2CharacterStats.For(Warrior, 10);
        var more = Poe2CharacterStats.For(Warrior, 10, Mods(("base_all_attributes", 5), ("additional_all_attributes", 3)));
        Assert.Equal((plain.Strength + 8, plain.Dexterity + 8, plain.Intelligence + 8), (more.Strength, more.Dexterity, more.Intelligence));
        Assert.Equal((plain.MaximumLife + 16, plain.MaximumMana + 16), (more.MaximumLife, more.MaximumMana));
    }

    [Fact]
    public void Beidats_Gaze_and_Hand_give_base_mana_and_shield_for_the_final_life()
    {
        (string, int) gaze = ("ascendancy_beidats_gaze_mana_+_per_X_maximum_life", 6), hand = ("ascendancy_beidats_hand_energy_shield_+_per_X_maximum_life", 8);
        var plain = Poe2CharacterStats.For(Warrior, 20, Mods(("maximum_life_+%", 10)));
        var both = Poe2CharacterStats.For(Warrior, 20, Mods(("maximum_life_+%", 10), gaze, hand));
        Assert.Equal((plain.MaximumLife, plain.MaximumMana + plain.MaximumLife / 6, plain.MaximumLife / 8), (both.MaximumLife, both.MaximumMana, both.MaximumEnergyShield));
        // The points are in the base: the increases raise them.
        var increased = Poe2CharacterStats.For(Warrior, 20, Mods(("maximum_life_+%", 10), gaze, hand, ("maximum_mana_+%", 100), ("maximum_energy_shield_+%", 100)));
        Assert.Equal((2 * both.MaximumMana, 2 * both.MaximumEnergyShield), (increased.MaximumMana, increased.MaximumEnergyShield));
        // Chaos Inoculation's one life gives nothing.
        Assert.Equal(0, Poe2CharacterStats.For(Warrior, 20, Mods((Poe2PassiveStats.ChaosInoculation, 1), hand)).MaximumEnergyShield);
    }

    [Fact]
    public void Sanguimancy_adds_the_mana_cost_as_life_without_Eldritch_Batterys_factor()
    {
        (string, int) sanguimancy = (Poe2PassiveStats.Sanguimancy, 1), battery = (Poe2PassiveStats.EldritchBattery, 1), blood = (Poe2PassiveStats.BloodMagic, 1);
        static (int, int) Paid(IReadOnlyDictionary<string, int> stats, int mana)
        {
            var (paid, life, _) = Poe2PassiveStats.Costs(stats, new(0, 0, [], mana) { SanguimancyLife = 10 });
            return (paid, life);
        }
        Assert.Equal((10, 0), Paid(Bag(), 10));
        Assert.Equal((10, 10), Paid(Bag(sanguimancy), 10));
        Assert.Equal((20, 10), Paid(Bag(sanguimancy, battery), 20));
        Assert.Equal((0, 20), Paid(Bag(sanguimancy, blood), 10));
        var gem = TestGem(["Spell"], castMs: 700, mana: 10);
        var record = InstanceGemsPoe2.Skill(gem, 1, 0, null, playerStats: Bag(sanguimancy, battery))!.Stats!.ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal((20, 10, 10), (record[InstanceGemsPoe2.ManaCostStat], record[InstanceGemsPoe2.BaseManaCostStat], record[InstanceGemsPoe2.LifeCostStat]));
        // The client adds base_mana_cost to base_life_cost itself.
        Assert.False(record.ContainsKey(InstanceGemsPoe2.BaseLifeCostStat));
    }

    // The 1.0 client's integer steps (0x1427cf920, then cost_+%_final at 0x1427d2465): each one cuts the fraction off.
    [Theory]
    [InlineData(8, 120, 0, false, 9)]      // 9.6
    [InlineData(5, 130, 0, true, 6)]       // 6.5, without Eldritch Battery's factor
    [InlineData(5, 120, 0, false, 6)]
    [InlineData(17, 130, -30, false, 16)]  // 22.1 is 22, less 6 (6.6)
    public void Sanguimancys_life_cost_with_supports_is_cut_as_the_client_does(int mana, int multiplier, int final, bool battery, int life)
    {
        var gem = TestGem(["Spell"], castMs: 700, mana: mana);
        var support = new Poe2Gems.Gem("Metadata/Items/Gems/SupportGemTest", 9200, "Test Support", 9200, 9200, 9200, 1, Poe2Gems.SupportKind, 1, 0, 0, 0,
            new Poe2Gems.Effect(9200, "Test Support", 9200, null, null),
            [new Poe2Gems.Level(1, 2, [2], new(0, 0, [new(0, 0)], Support: new(multiplier, CostFinal: final)))]);
        var player = battery ? Bag((Poe2PassiveStats.Sanguimancy, 1), (Poe2PassiveStats.EldritchBattery, 1)) : Bag((Poe2PassiveStats.Sanguimancy, 1));
        var record = InstanceGemsPoe2.Skill(gem, 1, 0, null, [(support, 1)], playerStats: player)!.Stats!.ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal(life, record[InstanceGemsPoe2.LifeCostStat]);
        // What the server takes.
        var combat = InstanceGemsPoe2.SupportedCombat(gem, 1, [(support, 1)], player)!;
        Assert.Equal(life, Poe2PassiveStats.Costs(player, combat).Life);
    }

    [Fact]
    public void Blood_Magic_has_no_mana_and_Eldritch_Battery_turns_shield_into_mana()
    {
        Assert.Equal(0, Poe2CharacterStats.For(Warrior, 5, Mods((Poe2PassiveStats.BloodMagic, 1))).MaximumMana);
        var plain = Poe2CharacterStats.For(Warrior, 5, Mods(("base_maximum_energy_shield", 40)));
        var battery = Poe2CharacterStats.For(Warrior, 5, Mods(("base_maximum_energy_shield", 40), (Poe2PassiveStats.EldritchBattery, 1)));
        Assert.Equal(40, plain.MaximumEnergyShield);
        Assert.Equal(0, battery.MaximumEnergyShield);
        Assert.Equal(plain.MaximumMana + 40, battery.MaximumMana);
    }

    [Fact]
    public void Adaptive_Capability_checks_gem_requirements_against_the_highest_attribute()
    {
        var sheet = Poe2CharacterStats.For(Warrior, 1, Mods(("gem_requirements_can_be_satisfied_by_highest_attribute", 1)));
        int highest = Math.Max(sheet.Strength, Math.Max(sheet.Dexterity, sheet.Intelligence));
        var stats = sheet.Stats.ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal(highest, stats[Poe2CharacterStats.IntelligenceForGemRequirements]);
        Assert.Equal(highest, stats[Poe2CharacterStats.DexterityForGemRequirements]);
        Assert.Equal(sheet.Intelligence, stats[Poe2CharacterStats.IntelligenceForRequirements]);   // items: their own
    }

    // ---- Skills -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Attack_cast_and_skill_speed_go_to_their_skills()
    {
        var s = Bag(("attack_speed_+%", 10), ("base_cast_speed_+%", 7), ("skill_speed_+%", 3), ("attack_and_cast_speed_+%", 2),
            ("attack_area_of_effect_+%", 20), ("spell_area_of_effect_+%", 30), ("base_skill_area_of_effect_+%", 5));
        var attack = Poe2PassiveStats.SkillStats(s, ["Attack", "Melee"]).ToDictionary(x => x.Stat, x => x.Value);
        var spell = Poe2PassiveStats.SkillStats(s, ["Spell"]).ToDictionary(x => x.Stat, x => x.Value);
        Assert.Equal(15, attack["attack_speed_+%"]);
        Assert.False(attack.ContainsKey("base_cast_speed_+%"));
        Assert.Equal(25, attack["base_skill_area_of_effect_+%"]);
        Assert.Equal(12, spell["base_cast_speed_+%"]);
        Assert.False(spell.ContainsKey("attack_speed_+%"));
        Assert.Equal(35, spell["base_skill_area_of_effect_+%"]);
    }

    static Poe2Gems.Gem TestGem(IReadOnlyList<string> types, int castMs = 0, int mana = 10) =>
        new("Metadata/Items/Gems/SkillGemTest", 9100, "Test", 9100, 9100, 9100, 1, Poe2Gems.SkillKind, 1, 0, 0, 0,
            new Poe2Gems.Effect(9100, "Test", 9100, "Test", "Test", CastMs: castMs, Types: types),
            [new Poe2Gems.Level(1, 1, [1], new(0, 0, [new(10000, 0)], Mana: mana))]);

    [Fact]
    public void The_passives_attack_speed_reaches_an_attacks_record()
    {
        var gem = TestGem(["Attack", "Melee"]);
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.MainHandStats(Warrior, null), 0);
        var plain = InstanceGemsPoe2.Skill(gem, 1, 0, hand)!;
        var fast = InstanceGemsPoe2.Skill(gem, 1, 0, hand, playerStats: Bag(("attack_speed_+%", 20)))!;
        Assert.DoesNotContain(plain.Stats ?? [], s => s.Key == Poe2AttackTime.MainHandAttackSpeedStat);
        Assert.Contains(fast.Stats!, s => s.Key == Poe2AttackTime.MainHandAttackSpeedStat && s.Value == 20);
    }

    // The client's cry and mark read their speed from the record alone (0x141d98460, 0x141d862e4).
    [Theory]
    [InlineData("Warcry", "warcry_speed_+%")]
    [InlineData("Mark", "mark_use_speed_+%")]
    public void The_passives_speed_reaches_a_cries_and_a_marks_record(string type, string stat)
    {
        uint key = type == "Warcry" ? InstanceGemsPoe2.WarcrySpeedStat : InstanceGemsPoe2.SkillSpeedStat;
        if (!Protocol.Poe2Build.Is100) return;
        var gem = TestGem([type], castMs: 800);
        var bag = Bag((stat, 100), ("skill_speed_+%", 25), ("attack_speed_+%", 40), ("base_cast_speed_+%", 40));
        Assert.DoesNotContain(InstanceGemsPoe2.Skill(gem, 1, 0)!.Stats ?? [], s => s.Key == key);
        Assert.Equal(125, InstanceGemsPoe2.Skill(gem, 1, 0, null, playerStats: bag)!.Stats!.Single(s => s.Key == key).Value);
        Assert.Equal(1 / 2.25, InstanceGemsPoe2.SupportedCombat(gem, 1, null, bag)!.ActionTimeMultiplier, 6);
    }

    [Fact]
    public void The_passives_cast_speed_reaches_a_spells_record()
    {
        var gem = TestGem(["Spell"], castMs: 700);
        var fast = InstanceGemsPoe2.Skill(gem, 1, 0, null, playerStats: Bag(("base_cast_speed_+%", 15)))!;
        Assert.Contains(fast.Stats!, s => s.Key == InstanceGemsPoe2.CombinedCastSpeedStat && s.Value == 15);
        Assert.Equal(1 / 1.15, InstanceGemsPoe2.SupportedCombat(gem, 1, null, Bag(("base_cast_speed_+%", 15)))!.ActionTimeMultiplier, 6);
    }

    [Fact]
    public void Blood_Magic_sends_the_cost_as_life_and_Eldritch_Battery_doubles_it()
    {
        var gem = TestGem(["Spell"], castMs: 700, mana: 10);
        var blood = InstanceGemsPoe2.Skill(gem, 1, 0, null, playerStats: Bag((Poe2PassiveStats.BloodMagic, 1)))!.Stats!.ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal(10, blood[InstanceGemsPoe2.LifeCostStat]);
        Assert.Equal(10, blood[InstanceGemsPoe2.BaseLifeCostStat]);
        Assert.False(blood.ContainsKey(InstanceGemsPoe2.ManaCostStat));
        Assert.False(blood.ContainsKey(InstanceGemsPoe2.BaseManaCostStat));
        var battery = InstanceGemsPoe2.Skill(gem, 1, 0, null, playerStats: Bag((Poe2PassiveStats.EldritchBattery, 1)))!.Stats!.ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal(20, battery[InstanceGemsPoe2.ManaCostStat]);
        Assert.Equal(10, battery[InstanceGemsPoe2.BaseManaCostStat]);
    }

    // ---- Damage -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_hit_takes_its_types_increases()
    {
        var s = Bag(("damage_+%", 5), ("physical_damage_+%", 10), ("fire_damage_+%", 20), ("elemental_damage_+%", 30),
            ("elemental_damage_with_attack_skills_+%", 40), ("damage_vs_enemies_on_low_life_+%", 50), ("spell_damage_+%", 7));
        Assert.Equal(15, Poe2PassiveStats.DamageIncrease(s, new(true, false, false, false, false, Poe2DamageType.Physical)));
        Assert.Equal(5 + 20 + 30 + 40, Poe2PassiveStats.DamageIncrease(s, new(true, false, false, false, false, Poe2DamageType.Fire)));
        Assert.Equal(5 + 7 + 20 + 30, Poe2PassiveStats.DamageIncrease(s, new(false, true, false, false, false, Poe2DamageType.Fire)));
        Assert.Equal(5 + 7 + 50, Poe2PassiveStats.DamageIncrease(s, new(false, true, false, false, false, Poe2DamageType.Chaos, TargetLowLife: true)));
    }

    // ---- Defences ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Damage_taken_as_moves_a_share_of_a_type_before_mitigation()
    {
        var s = Bag(("physical_hit_and_dot_damage_%_taken_as_chaos", 20), ("cold_hit_and_dot_damage_%_taken_as_fire", 20));
        var parts = Poe2PassiveStats.TakenAs(s, [(Poe2DamageType.Physical, 100), (Poe2DamageType.Cold, 50)]).ToDictionary(p => p.Type, p => p.Amount);
        Assert.Equal(80, parts[Poe2DamageType.Physical]);
        Assert.Equal(20, parts[Poe2DamageType.Chaos]);
        Assert.Equal(40, parts[Poe2DamageType.Cold]);
        Assert.Equal(10, parts[Poe2DamageType.Fire]);
    }

    [Fact]
    public void Chaos_Inoculation_and_Phased_Form_change_the_damage_taken()
    {
        Assert.Equal(0, Poe2PassiveStats.TakenMore(Bag((Poe2PassiveStats.ChaosInoculation, 1)), Poe2DamageType.Chaos));
        Assert.Equal(1, Poe2PassiveStats.TakenMore(Bag((Poe2PassiveStats.ChaosInoculation, 1)), Poe2DamageType.Fire));
        Assert.Equal(0.7, Poe2PassiveStats.TakenMore(Bag(("chronomancer_damage_taken_+%_final", -30)), Poe2DamageType.Physical), 6);
    }

    [Fact]
    public void Armour_and_evasion_apply_to_elements_by_their_shares()
    {
        var s = Bag(("armour_%_applies_to_fire_cold_lightning_damage", 10), ("base_armour_%_applies_to_fire_damage", 15),
            ("elemental_damage_reduction_%_from_evasion_rating", 50));
        Assert.Equal(1000 * 0.25 + 400 * 0.5, Poe2PassiveStats.ElementalArmour(s, Poe2DamageType.Fire, 1000, 400), 6);
        Assert.Equal(1000 * 0.10 + 400 * 0.5, Poe2PassiveStats.ElementalArmour(s, Poe2DamageType.Cold, 1000, 400), 6);
        Assert.Equal(0, Poe2PassiveStats.ElementalArmour(s, Poe2DamageType.Chaos, 1000, 400));
        Assert.Equal(300, Poe2PassiveStats.ElementalArmour(Bag(("base_armour_%_applies_to_chaos_damage", 30)), Poe2DamageType.Chaos, 1000, 400), 6);
        Assert.Equal(0, Poe2PassiveStats.ElementalArmour(s, Poe2DamageType.Physical, 1000, 400));
        // "+100% of Armour also applies to Lightning Damage": 100 % added for lightning only (0x1427d7610).
        var all = Bag(("base_armour_applies_to_lightning_damage", 1), ("base_armour_%_applies_to_lightning_damage", 5));
        Assert.Equal(1050, Poe2PassiveStats.ElementalArmour(all, Poe2DamageType.Lightning, 1000, 0), 6);
        Assert.Equal(0, Poe2PassiveStats.ElementalArmour(all, Poe2DamageType.Fire, 1000, 0));
    }

    [Fact]
    public void Iron_Reflexes_and_the_ascendancies_more_change_armour_and_evasion()
    {
        Assert.Equal((1500.0, 0.0), Poe2PassiveStats.ArmourAndEvasion(Bag((Poe2PassiveStats.IronReflexes, 1)), 1000, 500));
        Assert.Equal((500.0, 250.0), Poe2PassiveStats.ArmourAndEvasion(Bag(("witchhunter_armour_evasion_+%_final", -50)), 1000, 500));
        Assert.Equal(2000 + 1000, Poe2PassiveStats.PhysicalArmour(Bag(("double_armour_effect", 1), ("evasion_rating_also_reduces_physical_damage", 1)), 1000, 500, 0), 6);
        Assert.Equal(1000 + 60, Poe2PassiveStats.PhysicalArmour(Bag(("current_energy_shield_%_as_physical_damage_reduction", 60)), 1000, 500, 100), 6);
        Assert.Equal(50, Poe2PassiveStats.PhysicalReductionCap(Bag(("maximum_physical_damage_reduction_is_50%", 1))));
        Assert.Equal(50, Poe2PassiveStats.MinimumHitChance(Bag(("maximum_chance_to_evade_is_50%", 1))));
    }

    [Fact]
    public void Smith_of_Kitava_and_Chayula_change_the_resistances()
    {
        var s = Bag(("modifiers_to_fire_resistance_also_apply_to_cold_lightning_resistance_at_%_value", 50),
            ("modifiers_to_maximum_fire_resistance_apply_to_maximum_cold_and_lightning_resistance", 1), ("chaos_damage_resistance_is_doubled", 1));
        Assert.Equal((30, 80), Poe2PassiveStats.Resistance(s, Poe2DamageType.Cold, 10, 75, 40, 5));
        Assert.Equal((40, 75), Poe2PassiveStats.Resistance(s, Poe2DamageType.Fire, 40, 75, 40, 5));
        Assert.Equal((-60, 75), Poe2PassiveStats.Resistance(s, Poe2DamageType.Chaos, -30, 75, 40, 5));
    }

    [Fact]
    public void Thresholds_take_their_increases_and_flat_parts()
    {
        var s = Bag(("stun_threshold_+%", 50), ("stun_threshold_+_per_strength", 1), ("stun_threshold_+_from_%_maximum_energy_shield", 20));
        Assert.Equal((100 + 30 + 20) * 1.5, Poe2PassiveStats.StunThreshold(s, 100, 30, 0, 100), 6);
        Assert.Equal((50 + 10) * 1.2, Poe2PassiveStats.AilmentThreshold(Bag(("ailment_threshold_+%", 20), ("ailment_threshold_+_per_dexterity", 1)), 50, 10, 0), 6);
    }

    // ---- Recovery and charges ------------------------------------------------------------------------------------------

    [Fact]
    public void Vaal_Pact_Oasis_and_Eternal_Youth_change_leech_and_flasks()
    {
        Assert.Equal((1.5, 0.33), Poe2PassiveStats.Leech(Bag((Poe2PassiveStats.VaalPact, 1)), life: true));
        Assert.Equal((1.2, 1.0), Poe2PassiveStats.Leech(Bag(("base_mana_leech_amount_+%", 20)), life: false));
        Assert.Equal((1.3, 1.3), Poe2PassiveStats.FlaskMore(Bag((Poe2PassiveStats.Oasis, 1))));
        Assert.Equal((0.5, 1.0), Poe2PassiveStats.FlaskMore(Bag((Poe2PassiveStats.EternalYouth, 1))));
        Assert.False(Poe2PassiveStats.LifeRecoveryAllowed(Bag((Poe2PassiveStats.VaalPact, 1))));
    }

    [Fact]
    public void Resonance_cycles_the_charges_and_Conduit_keeps_none()
    {
        var r = Bag((Poe2PassiveStats.Resonance, 1));
        Assert.Equal(ChargeTypePoe2.Power, Poe2PassiveStats.TurnedCharge(r, ChargeTypePoe2.Frenzy));
        Assert.Equal(ChargeTypePoe2.Frenzy, Poe2PassiveStats.TurnedCharge(r, ChargeTypePoe2.Endurance));
        Assert.Equal(ChargeTypePoe2.Endurance, Poe2PassiveStats.TurnedCharge(r, ChargeTypePoe2.Power));
        Assert.True(Poe2PassiveStats.Conducts(Bag((Poe2PassiveStats.Conduit, 1)), ChargeTypePoe2.Power));
        Assert.Equal(ChargeTypePoe2.Power, Poe2PassiveStats.TurnedCharge(Bag(), ChargeTypePoe2.Power));
    }

    // ---- Nodes allocated in a session ------------------------------------------------------------------------------

    const ushort CiNode = 56349, RtNode = 44017, MomNode = 45918, UnwaveringNode = 14540, TitanLife = 12000, PainNode = 55048;

    static readonly Poe2Passives Nodes = new(new Dictionary<ushort, Poe2Passives.Node>
    {
        [CiNode] = new(CiNode, "chaos_inoculation", "Chaos Inoculation", [(Poe2PassiveStats.ChaosInoculation, 0, 1)], Keystone: true),
        [RtNode] = new(RtNode, "resolute_technique", "Resolute Technique", [(Poe2PassiveStats.ResoluteTechnique, 0, 1)], Keystone: true),
        [MomNode] = new(MomNode, "mind_over_matter", "Mind Over Matter", [(Poe2PassiveStats.MindOverMatter, 0, 1)], Keystone: true),
        [UnwaveringNode] = new(UnwaveringNode, "unwavering_stance", "Unwavering Stance", [(Poe2PassiveStats.UnwaveringStance, 0, 1)], Keystone: true),
        [PainNode] = new(PainNode, "pain_attunement", "Pain Attunement", [(Poe2PassiveStats.PainAttunement, 0, 1)], Keystone: true),
        [TitanLife] = new(TitanLife, "titan_life", "Mysterious Lineage", [("titan_maximum_life_+%_final", 0, 15)], Notable: true),
    });

    static byte[] Allocate(ushort node) =>
        new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(0).U16(0).U8(0).ToArray();

    static InstanceSessionPoe2 InWorld(params ushort[] passives)
    {
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6, Skills: Poe2StartingSkills.For(Warrior));
        var session = new InstanceSessionPoe2(player, passives: [.. passives.Select(p => (int)p)], questPassivePoints: 10, passiveNodes: Nodes,
            random: new Random(1));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void Allocating_Chaos_Inoculation_sends_maximum_life_one()
    {
        var session = InWorld();
        int before = session.Sheet.MaximumLife;
        var reply = session.Handle(Allocate(CiNode), 0);
        Assert.True(before > 1);
        Assert.Equal(1, session.Sheet.MaximumLife);
        Assert.Equal(1, session.PlayerLife);                       // the pool follows its new maximum
        Assert.True(reply.Count > 1);                              // the tree, then the stats
    }

    [Fact]
    public void Mind_Over_Matter_takes_a_hit_from_mana_before_life()
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var attack = new Poe2Monsters.Attack(5, 5, 2000, 7, 21391, 26777);
        InstanceSessionPoe2 Defending(params ushort[] passives)
        {
            var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents), variety, null, attack);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6, Skills: Poe2StartingSkills.For(Warrior)),
                monsters: [zombie], random: new Random(1), passives: [.. passives.Select(p => (int)p)], passiveNodes: Nodes, questPassivePoints: 10);
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            for (double t = 0; t <= 3.01; t += 0.05) s.Tick(t);
            return s;
        }
        var plain = Defending();
        var mom = Defending(MomNode);
        Assert.True(plain.PlayerLife < plain.Sheet.MaximumLife);
        Assert.Equal(mom.Sheet.MaximumLife, mom.PlayerLife);       // the hits went to mana
    }

    [Fact]
    public void Allocating_a_Titan_notable_raises_maximum_life_by_15_percent_more()
    {
        var session = InWorld();
        int before = session.Sheet.MaximumLife;
        session.Handle(Allocate(TitanLife), 0);
        Assert.Equal(Nearest(before * 1.15), session.Sheet.MaximumLife);
    }

    [Fact]
    public void Resolute_Technique_doubles_accuracy_and_never_crits()
    {
        var plain = InWorld();
        var rt = InWorld(RtNode);
        Assert.Equal(plain.PlayerAccuracy(0) * 2, rt.PlayerAccuracy(0), 6);
        Assert.True(plain.PlayerAttackCriticalChance(0x102, 0) > 0);
        Assert.Equal(0, rt.PlayerAttackCriticalChance(0x102, 0));
    }

    [Fact]
    public void Unwavering_Stance_refuses_the_dodge_roll_before_1_0_only()
    {
        // DodgeRollPoe2Tests' live roll: answered with its 0x1c8 without the keystone, with nothing with it.
        byte[] roll = Convert.FromHexString("01A500000001030400FF000000001000000007");
        static bool Rolled(InstanceSessionPoe2 s, byte[] m) => s.Handle(m, 0).Any(x => x.Length > 1 && x[0] == 0x01 && x[1] == 0xc8);
        Assert.True(Rolled(InWorld(), roll));
        Assert.Equal(Poe2Build.Is100, Rolled(InWorld(UnwaveringNode), roll));
    }

    [Fact]
    public void Unwavering_Stance_halves_the_sprint_on_1_0()
    {
        // SprintPoe2Tests' walk east and dodge roll, the key held past the roll's sprint_start.
        var session = InWorld(UnwaveringNode);
        double walk = session.Walk.Speed;
        session.Handle(Convert.FromHexString("00630080B400000000"), 0);
        session.Handle(Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8"), 0);
        for (double t = 0.05; t < 0.8; t += 0.05) session.Tick(t);

        Assert.Equal(walk * (Poe2Build.Is100 ? 1.25 : 1), session.Walk.Speed, 6);
        Assert.Equal(50, Poe2PassiveStats.SprintBonus(Bag(), 50));
    }

    // A zombie beside the player that hits for `hit`, and the player's stats.
    static InstanceSessionPoe2 Beaten(int hit, params ushort[] passives) => ShieldedAndBeaten(hit, 0, passives);

    static InstanceSessionPoe2 ShieldedAndBeaten(int hit, int energyShield, params ushort[] passives)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents), variety, null,
            new Poe2Monsters.Attack(hit, hit, 2000, 7, 21391, 26777));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, EnergyShield: (uint)energyShield, ClassRow: 6, Skills: Poe2StartingSkills.For(Warrior)),
            monsters: [zombie], random: new Random(1), passives: [.. passives.Select(p => (int)p)], passiveNodes: Nodes, questPassivePoints: 10);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    [Fact]
    public void Pain_Attunement_on_1_0_starts_with_a_hit_found_on_low_life_and_gives_20_percent_more_once()
    {
        var session = Beaten(12, PainNode);
        double t = 0;
        int full = session.PlayerLife, low = (int)(session.Sheet.MaximumLife * InstanceSessionPoe2.LowLifeFraction);
        bool Buffed() => session.HasBuff(InstanceSessionPoe2.DefaultPlayerId, Poe2PassiveStats.PainAttunementBuff, t);
        int Dealt()
        {
            int before = session.MonsterLife(0);
            foreach (var _ in session.DamageMonsterQuietly(0, 100, t)) { }
            return before - session.MonsterLife(0);
        }
        int plain = Dealt();
        // The hit that takes the player to low life finds it above, so it starts nothing; the next one does.
        while (t < 60 && session.PlayerLife > low) { session.Tick(t += 0.05); }
        Assert.InRange(session.PlayerLife, 1, low);
        Assert.False(Buffed());
        int left = session.PlayerLife;
        while (t < 60 && session.PlayerLife == left) { session.Tick(t += 0.05); }

        Assert.True(full > low);
        Assert.Equal(Poe2Build.Is100, Buffed());
        Assert.Equal(Poe2Build.Is100 ? plain * 6 / 5 : plain, Dealt());
        Assert.Equal((8, 20), (Poe2PassiveStats.PainAttunementSeconds, Poe2PassiveStats.PainAttunementMorePercent));
        // The old critical rule is gone on 1.0.
        var stats = Bag((Poe2PassiveStats.PainAttunement, 1));
        Assert.Equal(Poe2Build.Is100 ? (100, 100) : (70, 130),
            (Poe2PassiveStats.CriticalBonus(stats, 100, true, false), Poe2PassiveStats.CriticalBonus(stats, 100, false, true)));
    }

    [Theory]
    [InlineData("stun_threshold_+_from_%_maximum_energy_shield", "ailment_threshold_+_from_%_maximum_energy_shield")]
    [InlineData("add_%_maximum_energy_shield_to_stun_threshold", "add_%_maximum_energy_shield_to_ailment_threshold")]
    public void The_thresholds_take_energy_shield_under_either_builds_stat(string stun, string ailment)
    {
        Assert.Equal(130, Poe2PassiveStats.StunThreshold(Bag((stun, 30)), 100, 0, 0, 100), 6);
        Assert.Equal(80, Poe2PassiveStats.AilmentThreshold(Bag((ailment, 30)), 50, 0, 100), 6);
    }

    [Fact]
    public void Indomitable_Will_takes_the_thresholds_from_mana()
    {
        Assert.Equal(200, Poe2PassiveStats.ThresholdPool(Bag((Poe2PassiveStats.IndomitableWill, 1)), 100, 200));
        Assert.Equal(100, Poe2PassiveStats.ThresholdPool(Bag(), 100, 200));
        // A zombie's hit of 40 (of 58 life) against a threshold with all of the mana (48) or none of a missing energy shield.
        int Stuns(params string[] stats)
        {
            var session = Beaten(40);
            session.StunMessages = true;
            session.BonusPlayerStats["add_%_maximum_energy_shield_to_stun_threshold"] = 100_000;
            foreach (string s in stats) session.BonusPlayerStats[s] = 1;
            int stuns = 0;
            for (double t = 0.05; t < 6; t += 0.05)
            {
                session.Tick(t);
                if (session.PlayerStunned(t)) stuns++;
            }
            return stuns;
        }
        Assert.True(Stuns() > 0);
        Assert.Equal(0, Stuns(Poe2PassiveStats.IndomitableWill));
    }

    [Fact]
    public void Embrace_the_Night_reserves_nightguard_for_5_seconds_and_leaves_no_spirit()
    {
        Assert.Equal((110, 1000, 0), (Poe2PassiveStats.MaximumNightguard(Bag((Poe2PassiveStats.EmbraceTheNight, 1)), 1),
            Poe2PassiveStats.MaximumNightguard(Bag((Poe2PassiveStats.EmbraceTheNight, 1)), 90), Poe2PassiveStats.MaximumNightguard(Bag(), 90)));
        var session = Beaten(50);
        session.BonusSpirit = 100;
        Assert.Equal(100, session.SpiritMaximum);
        session.BonusPlayerStats[Poe2PassiveStats.EmbraceTheNight] = 1;
        Assert.Equal(0, session.SpiritMaximum);
        int life = session.PlayerLife, most = 0;
        double t = 0;
        while (t < 30 && session.PlayerLife == life) { session.Tick(t += 0.05); most = Math.Max(most, session.NightguardReserved(t)); }
        // A hit of 50 every 2 s: two fit in the 110, the third, within the first's 5 s, takes the last 10 and 40 life.
        Assert.Equal((110, life - 40), (most, session.PlayerLife));
        Assert.Equal(0, session.NightguardReserved(t + 5));
    }

    // "If you would lose Energy Shield or Life": what mana takes before life is no such loss. The first hit on 58 life and
    // 48 mana; the last case has 22 Nightguard.
    [Theory]
    [InlineData(100, 40, 0, 0, 0, 8, 58)]
    [InlineData(100, 50, 0, 0, 2, 0, 58)]
    [InlineData(50, 50, 10, 0, 30, 28, 58)]
    [InlineData(50, 50, 10, -80, 22, 28, 50)]
    public void Embrace_the_Night_reserves_nothing_for_the_damage_mana_takes(int fromMana, int hit, int shield, int lessNightguard,
        int reserved, int mana, int life)
    {
        var session = ShieldedAndBeaten(hit, shield);
        session.BonusPlayerStats[Poe2PassiveStats.EmbraceTheNight] = 1;
        session.BonusPlayerStats["maximum_old_darkness_+%"] = lessNightguard;
        if (fromMana == 100) session.BonusPlayerStats[Poe2PassiveStats.MindOverMatter] = 1;
        else session.BonusPlayerStats["base_damage_removed_from_mana_before_life_%"] = fromMana;
        double t = 0;
        while (t < 5 && session.PlayerMana == 48 && session.NightguardReserved(t) == 0) session.Tick(t += 0.05);
        Assert.Equal((reserved, mana, shield, life), (session.NightguardReserved(t), session.PlayerMana, session.PlayerEnergyShield, session.PlayerLife));
    }

    [Fact]
    public void Trarthan_Ingenuity_takes_martial_weapons_and_ten_charges()
    {
        var stats = Bag((Poe2PassiveStats.TrarthanIngenuity, 1));
        // A mace, a bow and a quarterstaff; no wand, staff, sceptre or empty hand (the client's table 0x14342f038).
        Assert.All([5, 6, 16], w => Assert.True(Poe2PassiveStats.GrenadeWith(stats, w)));
        Assert.All([0, 2, 7, 13], w => Assert.False(Poe2PassiveStats.GrenadeWith(stats, w)));
        Assert.False(Poe2PassiveStats.GrenadeWith(Bag(), 5));
        Assert.Equal((10.0, 0.0), (Poe2PassiveStats.GrenadeFlaskCharges(stats), Poe2PassiveStats.GrenadeFlaskCharges(Bag())));
        Assert.Equal(8, Poe2PassiveStats.GrenadeFlaskCharges(Bag((Poe2PassiveStats.TrarthanIngenuity, 1), ("flask_mana_charges_used_+%", -20))), 6);
    }

    [Fact]
    public void The_switch_turns_the_rules_off()
    {
        bool was = Poe2PassiveStats.Enabled;
        try
        {
            Poe2PassiveStats.Enabled = false;
            Assert.True(Poe2CharacterStats.For(Warrior, 10, Mods((Poe2PassiveStats.ChaosInoculation, 1))).MaximumLife > 1);
            Assert.Empty(Poe2PassiveStats.SkillStats(Bag(("attack_speed_+%", 10)), ["Attack"]));
        }
        finally { Poe2PassiveStats.Enabled = was; }
    }

    [Fact]
    public void The_generated_nodes_carry_the_keystones_when_present()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GameServer.slnx"))) dir = dir.Parent;
        string path = dir is null ? Poe2Passives.DefaultPath : Path.Combine(dir.FullName, Poe2Passives.DefaultPath);
        if (!File.Exists(path)) return;
        var nodes = Poe2Passives.Load(path);
        // Every keystone the server implements is a node of this build, with its flag stat.
        foreach (var (stat, _) in Poe2PassiveStats.ImplementedKeystones)
            Assert.Contains(Enumerable.Range(0, 65536).Select(i => nodes.Find((ushort)i)).OfType<Poe2Passives.Node>(),
                n => n.Keystone && n.Stats.Any(s => s.Id == stat));
        // Allocating Chaos Inoculation (56349) and Mysterious Lineage (12000) as saved: life 1, the Titan's more after it.
        var sheet = Poe2CharacterStats.For(Warrior, 30, nodes.Modifiers([(56349, 0)]));
        Assert.Equal(1, sheet.MaximumLife);
        var titan = Poe2CharacterStats.For(Warrior, 30, nodes.Modifiers([(12000, 0)]));
        Assert.Equal(Nearest(Poe2CharacterStats.For(Warrior, 30).MaximumLife * 1.15), titan.MaximumLife);
    }
}
