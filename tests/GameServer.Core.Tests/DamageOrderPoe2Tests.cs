using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The arithmetic of a hit, all sources together (Agents/docs/poe2-damage-order.md). Every expected number is worked out by
/// hand in the test's comment from the rule and the inputs, never taken from the code's answer.</summary>
public class DamageOrderPoe2Tests
{
    internal const string Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1", Quiver = "Metadata/Items/Quivers/FourQuiver11";

    /// <summary>A bow, a quiver with these explicit mods, and Lightning Arrow of this level with no support and no passive.</summary>
    internal static string Archer(int gemLevel, string quiverMods, string nodes = "", string supports = "") => $$"""
        {"name":"x","class":"Ranger","level":88,"nodes":[{{nodes}}],
         "items":[{"slot":"weapon1","base":"{{Bow}}"},{"slot":"offhand1","base":"{{Quiver}}","rarity":"rare","itemLevel":80,"mods":[{{quiverMods}}]}],
         "skills":[{"gems":[{"gem":"Metadata/Items/Gems/SkillGemLightningArrow","name":"Lightning Arrow","skill":"LightningArrowPlayer","level":{{gemLevel}}}{{supports}}]}]}
        """;

    internal static string Mod(int hash, params int[] values) => $$"""{"section":"explicit","id":"x","hash":{{hash}},"values":[{{string.Join(",", values)}}]}""";

    /// <summary>The hit of the arrow itself by type, as the setup's sheet gives it.</summary>
    static string Arrow(string preset, params (string Stat, int Value)[] player)
    {
        var (session, said) = PresetWorldPoe2.Made(preset, 88);
        Assert.DoesNotContain("cannot be worn", said);
        foreach (var (stat, value) in player) session.BonusPlayerStats[stat] = value;
        return BuildPresetPoe2Tests.Sheet(session).GetProperty("skills").EnumerateArray().First(s => s.GetProperty("name").GetString() == "Lightning Arrow")
            .GetProperty("damage").GetProperty("LightningArrowPlayer").GetString()!;
    }

    // Client: the gem level's BaseMultiplier goes into active_skill_attack_damage_+permyriad_final_from_gem (0x1421cb7a4), a more on
    // the whole hit; active_skill_base_attack_damage_final_+permyriad would scale the weapon's part only.
    [Fact]
    public void An_attack_gems_percentage_scales_the_weapon_and_the_added_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        // Crude Bow 6 to 9; Lightning Arrow 27 deals 351 % and turns 80 % of physical into lightning.
        // Without added damage: 6 x 3.51 = 21.06 and 9 x 3.51 = 31.59; physical 20 % = 4.21 and 6.32, lightning 80 % = 16.85 and 25.27.
        Assert.Equal("Physical 4-6, Lightning 17-25", Arrow(Archer(27, "")));
        // "Adds 11 to 15 Physical Damage to Attacks": (6 + 11) x 3.51 = 59.67 and (9 + 15) x 3.51 = 84.24;
        // physical 11.93 and 16.85, lightning 47.74 and 67.39. (The weapon's part alone would give 13 to 19 lightning less.)
        Assert.Equal("Physical 12-17, Lightning 48-67", Arrow(Archer(27, Mod(49237, 11, 15))));
        // Level 1 deals 80 %: 17 x 0.8 = 13.6 and 24 x 0.8 = 19.2; physical 2.72 and 3.84, lightning 10.88 and 15.36.
        Assert.Equal("Physical 3-4, Lightning 11-15", Arrow(Archer(1, Mod(49237, 11, 15))));
    }

    // Client: a projectile's, an elemental attack's and a bow skill's increases are in the one sum of increases
    // (Poe2OffenceConditions100); Lightning Arrow's stat set is a projectile's and no area damage, whatever its tags say.
    [Fact]
    public void An_increase_with_a_condition_is_in_the_one_sum_when_the_hit_meets_it()
    {
        if (!PresetWorldPoe2.Ready) return;
        // As above without increases: 59.67 to 84.24; physical 20 % = 11.934 to 16.848, lightning 80 % = 47.736 to 67.392.
        string archer = Archer(27, Mod(49237, 11, 15));
        // 50 % increased Projectile Damage: x 1.5 = 17.90 to 25.27 and 71.60 to 101.09.
        Assert.Equal("Physical 18-25, Lightning 72-101", Arrow(archer, ("projectile_damage_+%", 50)));
        // With 40 % increased Elemental Damage with Attacks the lightning has 1 + 0.5 + 0.4 = 1.9: 90.70 to 128.04
        // (1.5 x 1.4 would give 100 to 142); the physical part stays at 1.5.
        Assert.Equal("Physical 18-25, Lightning 91-128", Arrow(archer, ("projectile_damage_+%", 50), ("elemental_damage_with_attack_skills_+%", 40)));
        // 10 % increased Damage with Bow Skills, once: 13.13 to 18.53 and 52.51 to 74.13.
        Assert.Equal("Physical 13-19, Lightning 53-74", Arrow(archer, ("damage_+%_with_bow_skills", 10)));
        // Area, melee and spell damage are not this hit's.
        Assert.Equal("Physical 12-17, Lightning 48-67", Arrow(archer, ("area_damage_+%", 50), ("melee_damage_+%", 50), ("spell_damage_+%", 50)));
    }

    // Client: 0x14270a400 counts it for the types 8, 9, 10, 15, 16 and 26 of the main hand, and 0x1426d2c00 the cold one. The
    // session's own states have to reach the calculators, whose tables have an entry of the same name.
    [Fact]
    public void An_increase_with_two_handed_weapons_counts_by_the_held_weapon()
    {
        int Of(string name, params (string Stat, int Value)[] stats) =>
            new Poe2OffenceStats(n => stats.FirstOrDefault(s => s.Stat == n).Value)[name];
        foreach (var (total, input) in new[] { ("virtual_main_hand_accuracy_rating_+%", "two_handed_melee_accuracy_rating_+%"),
            ("combined_main_hand_attack_cold_damage_+%", "two_handed_melee_cold_damage_+%"), ("combined_main_hand_attack_all_damage_+%", "damage_+%_with_two_handed_melee_weapons") })
        {
            Assert.Equal(20, Of(total, (input, 20), ("main_hand_weapon_type", 8)));
            Assert.Equal(0, Of(total, (input, 20), ("main_hand_weapon_type", 3)));
            Assert.Equal(0, Of(total, (input, 20)));
        }
        // An action's state too: the two values that the skill's use says.
        Assert.Equal(1, Of("interum_has_consumed_enough_heat", ("interum_has_consumed_enough_heat", 1)));
        Assert.Equal(1, Of("attack_is_dual_wielding", ("attack_is_dual_wielding", 1)));
    }

    // A whole build, worked out from its item lines and Path of Building's own data for the bow, the gem, the supports and the tree (by Path
    // of Building; its program was not run), before critical hits and the enemy.
    // Bow: physical (56 + 24) to (84 + 41) x 2.74 x 1.27 = 278 to 435, fire 72 to 119. Added to attacks: physical 11-15, 17-30, 13-21; fire
    // 32-54, 24-33, 22-33; cold 22-34, 19-25; lightning 3-85, 2-44. Together: 319-501, 150-239, 41-59, 5-129, in all 515 to 928.
    // 80 % of physical to lightning, 5 % of all gained as each element: physical 63.8-100.2, fire 175.75-285.4, cold 66.75-105.4,
    // lightning 285.95-576.2. Gem level 19 + 2 + 3 + 2 + 1 = 27: 351 %. Supports: 20 % more, and 25 % more elemental.
    // Increases: attack damage 173, projectile 48, bows 10 = 231; elemental 24 and with attacks 68 = 323; lightning 12 = 335.
    [Fact]
    public void The_level_88_Deadeyes_arrow_is_what_its_items_gems_and_passives_come_to()
    {
        if (!PresetWorldPoe2.Ready) return;
        var (session, _) = PresetWorldPoe2.Made(PresetWorldPoe2.Preset, 88);
        string Hit() => BuildPresetPoe2Tests.Sheet(session).GetProperty("skills").EnumerateArray().First(k => k.GetProperty("name").GetString() == "Lightning Arrow")
            .GetProperty("damage").GetProperty("LightningArrowPlayer").GetString()!;
        void Near(int[] expected)
        {
            var found = System.Text.RegularExpressions.Regex.Matches(Hit(), "[0-9]+").Select(m => int.Parse(m.Value)).ToArray();
            Assert.Equal(expected.Length, found.Length);
            Assert.All(expected.Zip(found), p => Assert.InRange(p.Second, p.First - 1, p.First + 1));
        }
        // 63.8 x 3.51 x 3.31 x 1.2; 175.75 and 66.75 x 3.51 x 4.23 x 1.5; 285.95 x 3.51 x 4.35 x 1.5; and the same for the maximum.
        Near([889, 1397, 3914, 6356, 1487, 2347, 6549, 13197]);
        // Herald of Thunder on: 12 + 12 "while affected by a Herald", and 40 lightning: 3.55, 4.47 and 4.99.
        var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)typeof(InstanceSessionPoe2).GetField("_gems",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(session)!;
        byte slot = gems.First(g => g.Value.Gem.Name == "Herald of Thunder").Key;
        Assert.NotNull(WornStats.Call(session, "Activate", slot, 1.0));
        Near([954, 1498, 4136, 6717, 1571, 2481, 7513, 15138]);
    }

    const string FireAttunement = """,{"gem":"Metadata/Items/Gems/SupportGemFireInfusion","name":"Fire Attunement","skill":"SupportAddedFireDamagePlayer","level":1}""";

    // Client: a support's non_skill_base_all_damage_%_to_gain_as_fire is the same stat as an item's: the two add, both take the
    // damage before the increases, and what is gained takes the increases of its own type.
    [Fact]
    public void Damage_gained_by_a_support_adds_to_the_players_and_takes_its_own_types_increases()
    {
        if (!PresetWorldPoe2.Ready) return;
        // As above: 59.67 to 84.24, physical 11.934 to 16.848, lightning 47.736 to 67.392. Fire Attunement: 25 % gained as fire =
        // 14.92 to 21.06, and 50 % less lightning = 23.87 to 33.70.
        string archer = Archer(27, Mod(49237, 11, 15), supports: FireAttunement);
        Assert.Equal("Physical 12-17, Fire 15-21, Lightning 24-34", Arrow(archer));
        // 100 % increased Fire Damage doubles the gained fire alone: 29.84 to 42.12.
        Assert.Equal("Physical 12-17, Fire 30-42, Lightning 24-34", Arrow(archer, ("fire_damage_+%", 100)));
        // 100 % increased Lightning Damage: lightning x 2 = 47.74 to 67.39, and none of it reaches the fire.
        Assert.Equal("Physical 12-17, Fire 15-21, Lightning 48-67", Arrow(archer, ("lightning_damage_+%", 100)));
        // With 15 % from an item: 25 + 15 = 40 % = 23.87 to 33.70 (one after the other, 1.15 x 1.25, would be 26 to 37 more in all).
        Assert.Equal("Physical 12-17, Fire 24-34, Lightning 24-34", Arrow(archer, ("non_skill_base_all_damage_%_to_gain_as_fire", 15)));
    }

    // "Increased damage taken" from every source is one sum (KeywordPopups Shock, Intimidate, ArmourBreak; the passive Electrocution).
    [Fact]
    public void Increased_damage_taken_is_one_sum()
    {
        if (!PresetWorldPoe2.Ready) return;
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(206, 200, 100000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [], monsters);
        s.CombatRules = true;
        s.BonusPlayerStats["electrocuted_enemy_damage_taken_+%"] = 20;
        double Taken(bool physicalHit) => (double)WornStats.Call(s, "MonsterDamageTaken", 0, 1.0, physicalHit)!;
        void Until(string field) => ((Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField(field,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!)[0] = 9;
        Assert.Equal(1, Taken(true), 6);
        Until("_intimidated");
        Until("_electrocutedUntil");
        // 1 + 0.10 + 0.20 = 1.30 (1.1 x 1.2 would be 1.32).
        Assert.Equal(1.30, Taken(true), 6);
        Until("_armourFullyBrokenUntil");
        // A physical hit: + 0.25 = 1.55 (1.1 x 1.2 x 1.25 would be 1.65); the other types stay at 1.30.
        Assert.Equal(1.55, Taken(true), 6);
        Assert.Equal(1.30, Taken(false), 6);
    }

    // Armour takes armour / (armour + 10 x damage) off the physical part of every hit, a spell's as an attack's.
    // Unearth 20 deals 117 to 176, in the middle 146.5, as whole points 147 (or 146). Armour 1470: 1470 / (1470 + 1470) = half.
    // Fully broken: no armour, and 25 % increased physical damage taken: 147 x 1.25 = 183.75.
    [Theory]
    [InlineData(0, false, 146, 147)]
    [InlineData(1470, false, 73, 74)]
    [InlineData(1470, true, 183, 184)]
    public void A_physical_spell_meets_the_monsters_armour(int armour, bool broken, int low, int high)
    {
        if (!PresetWorldPoe2.Ready) return;
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(206, 200, 1_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal }) { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) }];
        var unearth = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Unearth");
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new SavedGem(unearth.Hash, 20, 0)], monsters, new Fixed(0.5));
        s.CombatRules = true;
        s.CombatRandom = new Fixed(0.999);   // no critical hit
        if (broken) ((Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_armourFullyBrokenUntil",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!)[0] = 99;
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 206, 200), 0.5);
        for (double t = 0.53; t < 4 && s.MonsterLife(0) == 1_000_000; t += 0.03) s.Tick(t);
        Assert.InRange(1_000_000 - s.MonsterLife(0), low, high);
    }

    // Supercritical: "75% increased Critical Damage Bonus" and 20 % less critical hit chance.
    [Fact]
    public void A_supports_critical_damage_bonus_and_chance_both_count()
    {
        if (!PresetWorldPoe2.Ready) return;
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Supercritical");
        uint arrow = InstanceGemsPoe2.GemSkillId(0);
        InstanceSessionPoe2 With(string supports) => PresetWorldPoe2.Made(Archer(27, "", supports: supports), 88).Session;
        var plain = With("");
        var supercritical = With($$""",{"gem":"{{support.Id}}","name":"Supercritical","skill":"{{support.Effect.Id}}","level":1}""");
        // The player's 100 %: 100 x 1.75 = 175 %.
        Assert.Equal((100, 175), (plain.PlayerAttackCriticalBonus(1, arrow), supercritical.PlayerAttackCriticalBonus(1, arrow)));
        // The bow's chance x 0.8.
        Assert.Equal(plain.PlayerAttackCriticalChance(arrow, 1) * 0.8, supercritical.PlayerAttackCriticalChance(arrow, 1), 6);
        // With 50 % increased from the player: 100 x (1 + 0.75 + 0.5) = 225 %; one after the other it would be 262.
        var both = With($$""",{"gem":"{{support.Id}}","name":"Supercritical","skill":"{{support.Effect.Id}}","level":1}""");
        both.BonusPlayerStats["base_critical_strike_multiplier_+"] = 50;
        Assert.Equal(225, both.PlayerAttackCriticalBonus(1, arrow));
    }

    // An attack with weapon values of its own has their base chance: Shattering Concoction 12 %, Shield Wall 5 %.
    [Theory]
    [InlineData("Shattering Concoction", 12)]
    [InlineData("Shield Wall", 5)]
    public void An_attack_with_its_own_weapon_values_has_their_critical_chance(string name, double chance)
    {
        if (!PresetWorldPoe2.Ready) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [new SavedGem(gem.Hash, 20, 0)], []);
        Assert.Equal(chance, s.PlayerAttackCriticalChance(InstanceGemsPoe2.GemSkillId(0), 1), 6);
        // 50 % increased: 18 and 7.5.
        var more = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [new SavedGem(gem.Hash, 20, 0)], []);
        more.BonusPlayerStats["critical_strike_chance_+%"] = 50;
        Assert.Equal(chance * 1.5, more.PlayerAttackCriticalChance(InstanceGemsPoe2.GemSkillId(0), 1), 6);
    }

    // Always rolls the same.
    sealed class Fixed(double roll) : SteadyRandom(0)
    {
        public override double NextDouble() => roll;
        public override int Next(int max) => (int)(roll * max);
        public override int Next(int min, int max) => min + (int)(roll * (max - min));
    }

    // What one Ice Nova of level 1 takes from a monster without resistances, the critical roll at `roll` of 1.
    static int IceNova(double roll, params (string Stat, int Value)[] player) => (int)Novas([1], player, roll)[0];

    // The same cast at each of these times: what each takes.
    static double[] Novas(double[] at, params (string Stat, int Value)[] player) => Novas(at, player, 0);

    static double[] Novas(double[] at, (string Stat, int Value)[] player, double roll)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Ice Nova" && g.Kind == Poe2Gems.SkillKind);
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(206, 200, 100000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, [new(gem.Hash, 1, 0)], monsters, new Fixed(0));
        s.CombatRules = true;
        s.CombatRandom = new Fixed(roll);
        foreach (var (stat, value) in player) s.BonusPlayerStats[stat] = value;
        var lost = new List<double>();
        foreach (double start in at)
        {
            int before = (int)s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), start);
            s.Handle(Convert.FromHexString("01AC00"), start + 0.05);
            for (double t = start + 0.05; t < start + 1.4; t += 1 / 30.0) s.Tick(t);
            lost.Add(before - (int)s.MonsterLife(0));
        }
        return [.. lost];
    }

    // Client: base_spell_critical_strike_chance is the gem level's SpellCritChance (0x1421cb723); chance = base x (1 + increases),
    // damage x (1 + bonus). Ice Nova's own is 12 %.
    [Fact]
    public void A_spell_scores_critical_hits_with_its_own_chance_and_the_players_increases()
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Ice Nova").At(1)?.Combat?.Sets?[0].SpellCritical is not > 0) return;
        int plain = IceNova(0.999);
        Assert.True(plain > 0);
        // The bonus is 100 % of the damage: twice as much.
        Assert.InRange(IceNova(0), 2 * plain - 1, 2 * plain + 1);
        // 50 % increased critical damage bonus: 100 % x 1.5 = 150 %, so 2.5 times as much.
        Assert.InRange(IceNova(0, ("base_critical_strike_multiplier_+", 50)), 2.5 * plain - 2, 2.5 * plain + 2);
        // 12 % x (1 + 100 % increased) = 24 %: a roll between the two is critical only with the increase.
        Assert.Equal(plain, IceNova(0.18));
        Assert.InRange(IceNova(0.18, ("critical_strike_chance_+%", 100)), 2 * plain - 1, 2 * plain + 1);
        Assert.Equal(plain, IceNova(0.25, ("critical_strike_chance_+%", 100)));
    }

    // What one swing of the Wooden Club takes from the monster beside the player: the lowest roll, no defences, no critical hits.
    static int Club(params (string Stat, int Value)[] player)
    {
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(203, 200, 100000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [], monsters, new Fixed(0));
        s.CombatRules = false;
        s.Arrange("wear", 0.01, "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1");
        foreach (var (stat, value) in player) s.BonusPlayerStats[stat] = value;
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.WeaponAttackId, 3, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.05);
        for (double t = 1.05; t < 3 && s.MonsterLife(0) == 100000; t += 1 / 30.0) s.Tick(t);   // the hit alone, not what burns after it
        return 100000 - (int)s.MonsterLife(0);
    }

    // A weapon's own attack is an attack skill like a gem's (Mace Strike, of the weapon what its level gives): the same sums apply.
    [Fact]
    public void A_weapons_own_attack_takes_the_increases_and_the_added_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        int low = PresetWorldPoe2.Items["Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1"].Weapon!.MinimumDamage;
        Assert.Equal(PlainAttackPoe2.Of(low), Club());
        // Attack, melee and physical damage are one sum: 1 + 0.5 + 0.3 + 0.2 = 2 (1.5 x 1.3 x 1.2 would be 2.34).
        Assert.Equal(PlainAttackPoe2.Of(2 * low), Club(("attack_damage_+%", 50), ("melee_damage_+%", 30), ("physical_damage_+%", 20)));
        // "Adds 10 Physical and 5 Fire Damage to Attacks" with 100 % increased Fire Damage: low + 10 + 5 x 2.
        Assert.Equal(PlainAttackPoe2.Of(low + 10) + PlainAttackPoe2.Of(5 * 2), Club(("attack_minimum_added_physical_damage", 10), ("attack_maximum_added_physical_damage", 10),
            ("attack_minimum_added_fire_damage", 5), ("attack_maximum_added_fire_damage", 5), ("fire_damage_+%", 100)));
        // A projectile's increase is not this hit's.
        Assert.Equal(PlainAttackPoe2.Of(low), Club(("projectile_damage_+%", 100)));
    }

    // What the club's swing takes after Infernal Cry of level 1 (30 % as extra Fire), lowest roll, no defences.
    static int CryAndClub(params (string Stat, int Value)[] player)
    {
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(203, 200, 100000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var cry = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Infernal Cry" && g.Kind == Poe2Gems.SkillKind);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(cry.Hash, 1, 0)], monsters, new Fixed(0));
        s.CombatRules = false;
        s.Arrange("wear", 0.01, "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1");
        foreach (var (stat, value) in player) s.BonusPlayerStats[stat] = value;
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 3, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.05);
        for (double t = 1.05; t < 3; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(1, s.EmpoweredAttacks);
        Assert.Equal(100000, (int)s.MonsterLife(0));
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.WeaponAttackId, 3, 0), 3);
        s.Handle(Convert.FromHexString("01AC00"), 3.05);
        for (double t = 3.05; t < 5 && s.MonsterLife(0) == 100000; t += 1 / 30.0) s.Tick(t);
        return 100000 - (int)s.MonsterLife(0);
    }

    // "Empowered Attacks Gain 30% of damage as extra Fire damage": fire that takes the increases of fire, not a more of the whole hit.
    [Fact]
    public void Infernal_crys_extra_fire_takes_the_increases_of_fire()
    {
        if (!PresetWorldPoe2.Ready) return;
        // The club's least damage brought to 100: 100 and 30 of it as fire, each times what the attack deals of it.
        int low = PresetWorldPoe2.Items["Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1"].Weapon!.MinimumDamage;
        (string, int)[] hundred = [("attack_minimum_added_physical_damage", 100 - low), ("attack_maximum_added_physical_damage", 100 - low)];
        Assert.Equal(PlainAttackPoe2.Of(100) + PlainAttackPoe2.Of(30), CryAndClub(hundred));
        // 100 % increased Fire Damage: 100 + 30 x 2 = 160 (30 % more would be 130).
        Assert.Equal(PlainAttackPoe2.Of(100) + PlainAttackPoe2.Of(30 * 2), CryAndClub([.. hundred, ("fire_damage_+%", 100)]));
        // 100 % increased Physical Damage is none of the fire's: 100 x 2 + 30 = 230 (30 % more would be 260).
        Assert.Equal(PlainAttackPoe2.Of(200) + PlainAttackPoe2.Of(30), CryAndClub([.. hundred, ("physical_damage_+%", 100)]));
        // The player's own 20 % as extra Fire adds up with it: 100 + 100 x 50 % = 150 (1.2 x 1.3 would be 156).
        Assert.Equal(PlainAttackPoe2.Of(100) + PlainAttackPoe2.Of(50), CryAndClub([.. hundred, ("non_skill_base_all_damage_%_to_gain_as_fire", 20)]));
        // "50% increased Damage with Empowered Attacks" is in the one sum of both parts: 130 x 1.5 = 195; without a warcry it counts nothing.
        Assert.Equal(PlainAttackPoe2.Of(150) + PlainAttackPoe2.Of(45), CryAndClub([.. hundred, ("empowered_attack_damage_+%", 50)]));
        Assert.Equal(PlainAttackPoe2.Of(100), Club([.. hundred, ("empowered_attack_damage_+%", 50)]));
    }

    // What one Lightning Arrow of level 1 takes from a monster, with an Electrocuting Arrow's rod in it or without; the lowest roll.
    static int ArrowAtRod(bool rod, params (string Stat, int Value)[] player)
    {
        SavedGem Gem(string name, int slot) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash, 1, slot);
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(215, 200, 1000000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [Gem("Lightning Arrow", 0), Gem("Electrocuting Arrow", 1)], monsters, new Fixed(0));
        s.CombatRules = false;
        s.Arrange("wear", 0.01, Bow);
        foreach (var (stat, value) in player) s.BonusPlayerStats[stat] = value;
        void Shoot(byte slot, double at, double until)
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 15, 0), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
            int life = (int)s.MonsterLife(0);
            for (double t = at + 0.05; t < until && s.MonsterLife(0) == life; t += 1 / 30.0) s.Tick(t);
        }
        if (rod) Shoot(1, 1, 3);
        // Another 7 s, so that no shock of the first arrow is left.
        for (double t = 3; t < 14; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(rod, s.BuffsOn(s.MonsterId(0)).Contains("electrocuting_arrow_debuff"));
        int before = (int)s.MonsterLife(0);
        Shoot(0, 14, 16);
        return before - (int)s.MonsterLife(0);
    }

    // "Hits against targets with attached Rods gain 20% of Damage as extra Lightning Damage": every attack's hit, with the increases.
    [Fact]
    public void Every_attack_gains_lightning_on_a_monster_with_a_rod_before_the_increases()
    {
        if (!PresetWorldPoe2.Ready) return;
        // Crude Bow 6, 94 added: 100. Lightning Arrow of level 1 deals 80 % of it: 16 physical and 64 lightning.
        (string, int)[] hundred = [("attack_minimum_added_physical_damage", 94), ("attack_maximum_added_physical_damage", 94)];
        Assert.Equal(80, ArrowAtRod(false, hundred));
        // 20 % of the 80 as lightning: 16 more.
        Assert.Equal(96, ArrowAtRod(true, hundred));
        // 100 % increased Lightning Damage: 16 + 64 x 2 = 144; with the rod 16 + (64 + 16) x 2 = 176 (20 % of the grown hit: 172.8).
        Assert.Equal(144, ArrowAtRod(false, [.. hundred, ("lightning_damage_+%", 100)]));
        Assert.Equal(176, ArrowAtRod(true, [.. hundred, ("lightning_damage_+%", 100)]));
        // The player's own 30 % as extra Lightning adds up with it: 16 + 64 + 80 x 50 % = 120 (80 x 1.3 x 1.2 would be 124.8).
        Assert.Equal(120, ArrowAtRod(true, [.. hundred, ("non_skill_base_all_damage_%_to_gain_as_lightning", 30)]));
    }

    // "N% increased Critical Damage Bonus if you haven't dealt a Critical Hit Recently": the client's 0x14274a030 counts it while
    // have_crit_recently is 0; recently is the past 4 seconds.
    [Fact]
    public void A_bonus_for_no_critical_hit_recently_ends_with_the_first_one()
    {
        if (!PresetWorldPoe2.Ready) return;
        int plain = IceNova(0.999);
        double[] hits = Novas([1, 2.5, 8], ("critical_strike_multiplier_+_if_have_not_dealt_critical_strike_recently", 50));
        // 100 % x (1 + 50 %) = 150 %: 2.5 times the hit. 1.5 s later it is 100 %, twice the hit; 5.5 s after that 150 % again.
        Assert.InRange(hits[0], 2.5 * plain - 2, 2.5 * plain + 2);
        Assert.InRange(hits[1], 2 * plain - 2, 2 * plain + 2);
        Assert.InRange(hits[2], 2.5 * plain - 2, 2.5 * plain + 2);
    }

    // "All damage gained as Cold instead" moves a gain, it does not copy it.
    [Fact]
    public void Gains_that_become_cold_are_not_counted_twice()
    {
        int Of(string type, params (string Id, int Value)[] more)
        {
            // 100 physical, 30 % of the damage as extra fire.
            Dictionary<string, int> t = new() { ["has_main_hand_weapon_stats"] = 1, ["main_hand_weapon_minimum_physical_damage"] = 100, ["main_hand_weapon_maximum_physical_damage"] = 100,
                ["non_skill_base_all_damage_%_to_gain_as_fire"] = 30 };
            foreach (var (id, v) in more) t[id] = v;
            return new Poe2OffenceStats(n => t.GetValueOrDefault(n)).Damage("main_hand", type).Min;
        }
        Assert.Equal((100, 30, 0), (Of("physical"), Of("fire"), Of("cold")));
        var instead = ("all_damage_gained_as_cold_instead", 1);
        Assert.Equal((100, 0, 30), (Of("physical", instead), Of("fire", instead), Of("cold", instead)));
    }

    // While at maximum power charges: the client compares the charges with their maximum.
    [Fact]
    public void A_bonus_at_maximum_charges_needs_the_maximum()
    {
        int Critical(int charges, int maximum) => Poe2OffenceStats.Single("non_skill_physical_damage_%_to_gain_as_chaos",
            n => n switch { "non_skill_base_physical_damage_%_to_gain_as_chaos_while_at_maximum_power_charges" => 25, "current_power_charges" => charges,
                "virtual_maximum_power_charges" => maximum, _ => 0 });
        Assert.Equal(25, Critical(3, 3));
        Assert.Equal(0, Critical(2, 3));
    }

    const string OakenClub = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace2", Warpick = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace5";

    // A Warrior with these weapons, 100 physical damage added to attacks, always the lowest roll: what each use of the skill takes.
    static (InstanceSessionPoe2 Session, List<int> Lost) Blows(string weapons, uint skill, int uses, params SavedGem[] gems) => Blows(weapons, skill, uses, 3, gems);

    static readonly Lazy<Poe2PlayerClips> Clips = new(() => Poe2PlayerClips.Load(PresetWorldPoe2.Table("player-clips.json")));

    // `every`: the seconds between two uses.
    static (InstanceSessionPoe2 Session, List<int> Lost) Blows(string weapons, uint skill, int uses, double every, SavedGem[] gems,
        params (string Stat, int Value)[] player)
    {
        var (s, lost, _) = BlowsAndHits(weapons, skill, uses, every, gems, player);
        return (s, lost);
    }

    // `Hits`: what each use took at once, without the ignite after it.
    static (InstanceSessionPoe2 Session, List<int> Lost, List<int> Hits) BlowsAndHits(string weapons, uint skill, int uses, double every, SavedGem[] gems,
        params (string Stat, int Value)[] player)
    {
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(203, 200, 1000000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }, ItemWorldPoe2.ZombieBody)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, monsters, new Fixed(0));
        s.CombatRules = false;
        s.PlayerClips = Clips.Value;
        s.Arrange("wear", 0.01, weapons);
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 100;
        foreach (var (stat, value) in player) s.BonusPlayerStats[stat] = value;
        var (lost, hits) = (new List<int>(), new List<int>());
        for (int k = 0; k < uses; k++)
        {
            double at = 1 + every * k;
            int before = (int)s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(skill, 3, 0), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
            int hit = 0;
            for (double t = at + 0.05; t < at + every - 0.1; t += 1 / 30.0)
            {
                int had = (int)s.MonsterLife(0);
                s.Tick(t);
                if (hit == 0) hit = had - (int)s.MonsterLife(0);
            }
            lost.Add(before - (int)s.MonsterLife(0));
            hits.Add(hit);
        }
        return (s, lost, hits);
    }

    // With a weapon in each hand an attack takes turns: the hand the client times it with (0x141a4ef50) deals its own weapon's damage.
    [Fact]
    public void Two_weapons_take_turns_with_their_own_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        // 11 to 18 in the main hand and 19 to 25 in the off hand, each with 100 added: 111 and 119, times what the attack deals of it.
        var (session, lost) = Blows(OakenClub + " + " + Warpick, Poe2StartingSkills.WeaponAttackId, 6);
        Assert.Equal([PlainAttackPoe2.Of(111), PlainAttackPoe2.Of(119)], lost.Distinct().Order());
        // The critical chance is the hand's too: 5 % and 7 %.
        Assert.Equal(5, session.PlayerAttackCriticalChance(0, 20), 3);
        Assert.Equal(7, session.PlayerAttackCriticalChance(0, 20, offHand: true), 3);
        Assert.Equal([PlainAttackPoe2.Of(111)], Blows(OakenClub, Poe2StartingSkills.WeaponAttackId, 3).Lost.Distinct());
    }

    // A two-handed mace build, lowest roll, no defences. The mace's 11 + 100 physical and 20 fire added = 111 and 20. "Gain 20% of Damage as
    // Extra Fire": 0.2 x 131 = 26.2, fire 46.2. Physical 1 + 0.2 (attacks) + 0.4 (two-handed) + 0.3 (melee) + 0.5 (physical) = 2.4: 266.4;
    // fire 1 + 0.2 + 0.4 + 0.3 = 1.9: 87.78. Each times what the attack deals of it. (Path of Building has the same order: added, gained, one sum for each type.)
    // The lowest roll also ignites: 20 % of the fire, 17.56 times that, a second for the rest of the use's 3 seconds, which is not the hit's.
    [Fact]
    public void A_two_handed_mace_build_by_hand()
    {
        if (!PresetWorldPoe2.Ready) return;
        var (_, lost, hits) = BlowsAndHits("Metadata/Items/Weapons/TwoHandWeapons/TwoHandMaces/FourTwoHandMace1", Poe2StartingSkills.WeaponAttackId, 1, 3, [],
            ("attack_minimum_added_fire_damage", 20), ("attack_maximum_added_fire_damage", 20), ("non_skill_base_all_damage_%_to_gain_as_fire", 20),
            ("attack_damage_+%", 20), ("damage_+%_with_two_handed_melee_weapons", 40), ("melee_damage_+%", 30), ("physical_damage_+%", 50));
        Assert.Equal([PlainAttackPoe2.Of(266.4) + PlainAttackPoe2.Of(87.78)], hits);
        Assert.InRange((lost[0] - hits[0]) / PlainAttackPoe2.Grown, 17.56, 17.56 * 2.9);
    }

    // A dual wielder: 11 + 100 in the main and 19 + 100 in the off hand, 1 + 0.4 (attacks) + 0.3 (while dual wielding) = 1.7: 188.7 and
    // 202.3. A two-handed weapon's increase is not theirs; with one weapon the 30 % is not there either: 111 x 1.4 = 155.4.
    [Fact]
    public void A_dual_wielder_by_hand()
    {
        if (!PresetWorldPoe2.Ready) return;
        (string, int)[] build = [("attack_damage_+%", 40), ("damage_while_dual_wielding_+%", 30), ("damage_+%_with_two_handed_melee_weapons", 90)];
        Assert.Equal([PlainAttackPoe2.Of(188.7), PlainAttackPoe2.Of(202.3)], Blows(OakenClub + " + " + Warpick, Poe2StartingSkills.WeaponAttackId, 4, 3, [], build).Lost.Distinct().Order());
        Assert.Equal([PlainAttackPoe2.Of(155.4)], Blows(OakenClub, Poe2StartingSkills.WeaponAttackId, 1, 3, [], build).Lost);
    }

    // Boneshatter (100 % at level 1) with a club of 11, `added` physical and `fire` fire added, and one support: its hit, then what its
    // ailment takes in all and for how long (the server takes it every quarter of a second).
    static (int Hit, double All, double Seconds) Ailing(string support, int added, int fire, params (string Stat, int Value)[] player)
    {
        SavedGem Gem(string name, int? socket = null) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name).Hash, 1, 0, socket);
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(203, 200, 1000000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }, ItemWorldPoe2.ZombieBody)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [Gem("Boneshatter"), Gem(support, 0)], monsters, new Fixed(0));
        s.CombatRules = false;
        s.PlayerClips = Clips.Value;
        s.Arrange("wear", 0.01, OakenClub);
        foreach (string end in new[] { "minimum", "maximum" })
            (s.BonusPlayerStats[$"attack_{end}_added_physical_damage"], s.BonusPlayerStats[$"attack_{end}_added_fire_damage"]) = (added, fire);
        foreach (var (stat, value) in player) s.BonusPlayerStats[stat] = value;
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 3, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.05);
        int hit = 0;
        double at = 0, last = 0, step = 1 / 30.0;
        for (double t = 1.05; t < 18; t += step)
        {
            int had = (int)s.MonsterLife(0);
            s.Tick(t);
            int lost = had - (int)s.MonsterLife(0);
            if (hit == 0) (hit, at) = (lost, t);
            else if (lost > 0) last = t;
        }
        return (hit, 1000000 - hit - s.MonsterLife(0), last - at);
    }

    // The three damaging ailments with an increase, a support's "more", 25 % faster and 20 % increased duration. Each has the hit after the
    // support's own less damage to the hit, one sum of increases, the "more" and the faster as factors; faster divides the duration.
    [Fact]
    public void Bleeding_poison_and_ignite_by_hand()
    {
        Assert.True(PresetWorldPoe2.Ready);
        void Is((int Hit, double All, double Seconds) got, int hit, double perSecond, double seconds)
        {
            Assert.Equal(hit, got.Hit);
            Assert.InRange(got.All, perSecond * seconds - 1.5, perSecond * seconds + 1.5);     // whole life points
            Assert.InRange(got.Seconds, seconds - 0.05, seconds + 0.3);
        }
        // Deep Cuts I: 25 % less hit damage, 75 % more bleeding. (11 + 109) x 0.75 = 90; 30 % a second = 27, x (1 + 0.4) x 1.75 x 1.25 = 82.69;
        // 8 s x 1.2 / 1.25 = 7.68. All of it: 635 = 90 x 2.4 x 1.4 x 1.75 x 1.2, the faster takes and gives alike.
        Is(Ailing("Deep Cuts I", 109, 0, ("base_chance_to_inflict_bleeding_%", 100), ("base_bleeding_effect_+%", 40), ("faster_bleed_%", 25),
            ("damaging_ailment_duration_+%", 20)), 90, 82.69, 7.68);
        // Deadly Poison I: the same numbers. 90 x 20 % = 18, x 1.4 x 1.75 x 1.25 = 55.13; 4 s x 1.2 / 1.25 = 3.84.
        Is(Ailing("Deadly Poison I", 109, 0, ("base_chance_to_poison_on_hit_%", 100), ("base_poison_effect_+%", 40), ("faster_poison_%", 25),
            ("damaging_ailment_duration_+%", 20)), 90, 55.13, 3.84);
        // Searing Flame I: 10 % less hit damage, 50 % more ignite. 120 x 0.9 = 108 and 500 x 0.9 = 450 fire, a hit of 558; 450 x 20 % = 90,
        // x 1.4 x 1.5 x 1.25 = 236.25; 5 s x 1.2 / 1.25 = 4.8. The physical part does not burn.
        Is(Ailing("Searing Flame I", 109, 500, ("base_ignite_effect_+%", 40), ("faster_burn_%", 25), ("damaging_ailment_duration_+%", 20)), 558, 236.25, 4.8);
        // Swift Affliction I: 30 % more of all three, 20 % less duration, the hit as it was. 120 x 30 % x 1.3 = 46.8; 8 s x 0.8 = 6.4.
        Is(Ailing("Swift Affliction I", 109, 0, ("base_chance_to_inflict_bleeding_%", 100)), 120, 46.8, 6.4);
        // Increased damage is in the hit already and is not taken again: 120 x 1.5 = 180, x 30 % x 1.3 = 70.2.
        Is(Ailing("Swift Affliction I", 109, 0, ("base_chance_to_inflict_bleeding_%", 100), ("physical_damage_+%", 50)), 180, 70.2, 6.4);
    }

    // Shattering Spite's own active_skill_damaging_ailment_effect_+%_final of -50 is a factor of all three: of 1000 physical and 1000 fire a
    // bleeding of 300, a poison of 200 and an ignite of 200 a second are 700, and half of it 350.
    [Fact]
    public void A_skills_own_less_of_damaging_ailments_counts_for_all_three()
    {
        Assert.True(PresetWorldPoe2.Ready);
        double Second(int own)
        {
            List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
                new MonsterObjectPoe2(230, 200, 1000000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique })];
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [], monsters, new Fixed(0));
            s.CombatRules = false;
            Func<string, int> stat = id => id == "active_skill_damaging_ailment_effect_+%_final" ? own : 0;
            Func<string, bool> flag = id => id is "always_ignite" or "global_poison_on_hit" or "global_bleed_on_hit";
            IReadOnlyList<(Poe2DamageType, int)> rolled = [(Poe2DamageType.Physical, 1000), (Poe2DamageType.Fire, 1000)];
            WornStats.Call(s, "ApplyHitAilments", 0u, stat, flag, new SkillModifiers(), 0, rolled, 1.0, false);
            double before = s.MonsterLife(0);
            for (double t = 1; t <= 2.001; t += 1 / 30.0) s.Tick(t);
            return before - s.MonsterLife(0);
        }
        Assert.InRange(Second(0), 695, 705);
        Assert.InRange(Second(-50), 345, 355);
    }

    // Boneshatter: "While Dual Wielding, both weapons hit with 30% less damage".
    [Fact]
    public void A_skill_of_both_weapons_hits_with_each()
    {
        if (!PresetWorldPoe2.Ready) return;
        SavedGem gem = new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Boneshatter" && g.Kind == Poe2Gems.SkillKind).Hash, 1, 0);
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        // Level 1 deals 100 %. One mace: 111. Two: 111 x 0.7 = 77.7, 78, and 119 x 0.7 = 83.3, 83: together 161.
        Assert.Equal([111], Blows(OakenClub, skill, 1, gem).Lost);
        var (s, lost) = Blows(OakenClub + " + " + Warpick, skill, 1, gem);
        Assert.Equal([161], lost);
        // The lab's trace has a line for each of the two.
        List<string> hits = [];
        s.MonsterTrace = l => { if (l.StartsWith("lab-hit ", StringComparison.Ordinal)) hits.Add(l.Split(' ')[^1]); };
        s.Handle(PresetWorldPoe2.UseAt(skill, 3, 0), 5);
        s.Handle(Convert.FromHexString("01AC00"), 5.05);
        for (double t = 5.05; t < 8; t += 1 / 30.0) s.Tick(t).ToList();
        int[] each = [.. hits.Select(l => l.Split("->")).Select(l => int.Parse(l[0]) - int.Parse(l[1]))];
        Assert.Equal([78, 83], each);
    }

    // Withered (degen_effect_+%) and a shock are one sum of increased damage taken (virtual_physical_damage_taken_over_time_+%
    // 0x142772a60: 20 + 50 = 70 under the emulator): 10000 a second for a second, Withered ten times (50 %) and shocked (20 %), is
    // 10000 x (1 + 0.5 + 0.2) = 17000. Each for itself it was 10000 x 1.5 x 1.2 = 18000.
    [Fact]
    public void Withered_and_a_shock_are_one_sum_for_damage_over_time()
    {
        if (!PresetWorldPoe2.Ready) return;
        double Lost(int withered, bool shocked)
        {
            List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
                new MonsterObjectPoe2(230, 200, 1000000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique })];
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [], monsters, new Fixed(0));
            s.CombatRules = false;
            for (int k = 0; k < withered; k++) WornStats.Call(s, "Wither", 0, 10.0, 0u, 1.0);
            if (shocked) s.ShockMonster(0, 10, 0.2);
            double before = s.MonsterLife(0);
            s.DamageOverTime(0, 10000, 1, 1);
            for (double t = 1; t < 3; t += 1 / 30.0) s.Tick(t).ToList();
            return before - s.MonsterLife(0);
        }
        Assert.InRange(Lost(0, false), 9990, 10000);
        Assert.InRange(Lost(10, false), 14990, 15000);
        Assert.InRange(Lost(0, true), 11990, 12000);
        Assert.InRange(Lost(10, true), 16990, 17001);
    }

    // "display_attack_X_hits_with_both_weapons_while_dual_wielding", X the attacks of the sequence: Haemorrhage's first (1), and its final
    // strike by the other stat. Two of the same sword: the first and the third take two hits, the second one.
    [Fact]
    public void Only_the_named_attacks_of_a_sequence_hit_with_both_weapons()
    {
        if (!PresetWorldPoe2.Ready) return;
        SavedGem gem = new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Haemorrhage" && g.Kind == Poe2Gems.SkillKind).Hash, 1, 0);
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        const string Sword = "Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1";
        // The lowest roll 6 and 100 added, of which level 1 deals 26 %: 27.56, 28. With two swords 20 % less: 22.05, 22 a hit. (0.6 seconds: each
        // use follows the last one, so it is the next of the sequence.)
        Assert.Equal([28, 28, 28], Blows(Sword, skill, 3, 0.6, [gem]).Lost);
        Assert.Equal([22 + 22, 22, 22 + 22], Blows(Sword + " + " + Sword, skill, 3, 0.6, [gem]).Lost);
    }

    // The client's total_skill_area_of_effect_+%_including_final (0x142738670), its radius (0x142738790) and
    // active_skill_area_of_effect_radius (0x142738930), by hand and the same under the emulator.
    [Theory]
    [InlineData(18, 50, 0, 1.22, 21)]    // sqrt 1.5 = 1.2247: 22 %; 18 x 1.22 = 21.96
    [InlineData(25, 100, 0, 1.41, 35)]   // sqrt 2 = 1.4142; 35.25
    [InlineData(12, 33, -15, 1.06, 12)]  // 1.33 x 0.85 = 1.1305: 13 %; sqrt 1.13 = 1.063; 12.72
    [InlineData(25, 44, 0, 1.2, 30)]
    [InlineData(12, -19, 0, 0.9, 10)]    // 10.8
    [InlineData(50, 13, 0, 1.06, 52)]    // 1.06 is a little less in single precision: 52.999997
    public void A_radius_is_cut_as_the_client_cuts_it(int units, int increase, int more, double factor, int radius)
    {
        var m = new SkillModifiers { AreaIncrease = increase, AreaMore = 1 + more / 100.0 };
        Assert.Equal(factor, m.RadiusMultiplier, 9);
        Assert.Equal(radius, SkillModifiers.Radius(units, m.RadiusMultiplier));
    }

    // Every radius of a skill is cut, a spell's cast too (0x142738930 and the same for the secondary and the tertiary one): 18 units
    // with 50 % more area are 21, not 21.96, and a unit is a cell.
    [Fact]
    public void Every_radius_is_cut_to_a_whole_unit()
    {
        double cell = InstanceSessionPoe2.CellsPerAreaUnit;
        Assert.Equal(21 * cell, InstanceSessionPoe2.AreaCells(18, new SkillModifiers { AreaIncrease = 50 }.RadiusMultiplier), 9);
        // An echo's own 50 % more area is in the sum of the area: 1.5 x 1.5 = 2.25, sqrt 1.5: 27. By itself after it: 18 x 1.22 x 1.2247 = 26.9, 26.
        Assert.Equal(27 * cell, InstanceSessionPoe2.AreaCells(18, new SkillModifiers { AreaIncrease = 50 }.RadiusMultiplierWith(1.5)), 9);
    }

    // intermediate_mana_cost (0x1427d1690): each step of what is there, cut; the efficiency last, to the nearest. By hand and the
    // same under the emulator.
    [Theory]
    [InlineData(17, 1, 10, 1, 0, 18)]      // 17 + 1.7
    [InlineData(17, 1, 10, 0.9, 0, 17)]    // 18 - 1.8
    [InlineData(17, 1, 0, 1, 30, 13)]      // 17 / 1.3 = 13.08
    [InlineData(14, 1.2, 0, 1, 0, 16)]     // 16.8
    [InlineData(14, 1.44, 0, 1, 0, 20)]    // 20.16
    [InlineData(101, 1, -15, 1.15, 0, 98)] // 101 - 15.15 = 86; + 12.9 = 98
    public void A_mana_cost_is_cut_after_each_step(int cost, double multiplier, int increase, double final, int efficiency, int paid) =>
        Assert.Equal(paid, new SkillModifiers { SupportCostMultiplier = multiplier, ManaCostIncrease = increase, SupportCostFinal = final, ManaCostEfficiency = efficiency }.Cost(cost));

    // Client: chaos_skill_dot_damage_to_deal_per_minute (0x1426e0be0): one sum of increases, then each "more"; spell damage only for
    // a set with spell_damage_modifiers_apply_to_skill_dot, never what is for hits.
    [Fact]
    public void A_skills_own_damage_over_time_has_the_players_increases()
    {
        double Factor(Poe2DamageType type, bool spell, bool area, params (string Stat, int Value)[] stats) =>
            InstanceSessionPoe2.SkillDotFactor(new(n => stats.Where(s => s.Stat == n).Sum(s => s.Value)), type, spell, projectile: false, area, chaosResistance: 60);
        (string, int)[] caster = [("spell_damage_+%", 80), ("chaos_damage_+%", 40), ("damage_over_time_+%", 25), ("hit_damage_+%", 50), ("fire_damage_+%", 30)];
        Assert.Equal(2.45, Factor(Poe2DamageType.Chaos, true, false, caster), 9);     // 1 + 0.8 + 0.4 + 0.25, neither hits nor fire
        Assert.Equal(1.65, Factor(Poe2DamageType.Chaos, false, false, caster), 9);    // 1 + 0.4 + 0.25: a set without spell damage
        Assert.Equal(1.55, Factor(Poe2DamageType.Fire, false, true, caster), 9);      // Flame Wall: 1 + 0.3 + 0.25
        Assert.Equal(1.75, Factor(Poe2DamageType.Fire, false, true, [.. caster, ("area_damage_+%", 20)]), 9);
        Assert.Equal(1.55, Factor(Poe2DamageType.Fire, false, false, [.. caster, ("area_damage_+%", 20)]), 9);
        // "+20% to Chaos Damage over Time Multiplier" is no increase: 2.45 x 1.2 = 2.94, and none of it for fire.
        Assert.Equal(2.94, Factor(Poe2DamageType.Chaos, true, false, [.. caster, ("chaos_dot_multiplier_+", 20)]), 9);
        Assert.Equal(1.55, Factor(Poe2DamageType.Fire, false, true, [.. caster, ("chaos_dot_multiplier_+", 20)]), 9);
        // Growing Peril: 60 % chaos resistance / 2 = 30 %.
        Assert.Equal(1.3, Factor(Poe2DamageType.Chaos, true, false, ("chaos_damage_over_time_+%_per_x_capped_chaos_damage_resistance_for_growing_peril", 2)), 9);
    }

    // Rage III's speed is for "while not at maximum Rage": combined_attack_speed_+% (Poe2OffenceConditions100.Unless).
    [Fact]
    public void Rage_speed_for_less_than_maximum_rage_ends_at_the_maximum()
    {
        int Speed(int atMaximum) => new Poe2OffenceStats(n => n switch
        {
            "attack_speed_+%" => 10, "support_rage_attack_speed_+%_while_not_at_maximum_rage" => 12, "is_at_maximum_rage" => atMaximum, _ => 0,
        })["combined_attack_speed_+%"];
        Assert.Equal((22, 10), (Speed(0), Speed(1)));   // 10 + 12, then the 10 alone
    }
}
