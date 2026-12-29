using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Keystones in play: with the node and without it, the difference its text says (passives.json, build 27491293).</summary>
public class KeystonesPoe2Tests
{
    const int Life = 1_000_000_000;
    const string Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1";
    static readonly uint First = InstanceGemsPoe2.GemSkillId(0), Second = InstanceGemsPoe2.GemSkillId(1);
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static bool Ready => PresetWorldPoe2.Ready;

    // The node, two gems and one still monster 10 cells away. Same seeds: two worlds differ by the node alone.
    static InstanceSessionPoe2 World(int? node, string[] gems, bool bow = false, int level = 10, MonsterRarity rarity = MonsterRarity.Normal, SavedItem[]? items = null, int[]? also = null, params (string Stat, int Value)[] stats)
    {
        uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind != "support").Hash;
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, (byte)level,
            new MonsterObjectPoe2(210, 200, Life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { LevelStats = new(level, 0, 0, 0, 1000, 0, 0) };
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [.. node is int n ? [n] : (int[])[], .. also ?? []], 90, [.. gems.Select((g, i) => new SavedGem(Hash(g), 1, i))], [monster], items);
        s.CombatRules = true;
        s.PlayerClips = PresetWorldPoe2.Clips;
        (s.CombatRandom, s.ChargeRandom) = (new Random(1), new Random(1));
        if (bow) s.Arrange("wear", 0.01, Bow);
        s.Arrange("mana", 0.01, "on");
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        return s;
    }

    static void Use(InstanceSessionPoe2 s, uint skill, double at)
    {
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 210, 200), at);
        s.Handle(Release, at + 0.01);
    }

    // The first loss of life of the monster after a use.
    static int Hit(InstanceSessionPoe2 s, double at = 1)
    {
        int before = (int)s.MonsterLife(0);
        Use(s, First, at);
        for (double t = at; t < at + 4; t += 0.005)
        {
            s.Tick(t);
            if ((int)s.MonsterLife(0) is var left && left != before) return before - left;
        }
        return 0;
    }

    static (string, int)[] Added(string type, int amount = 10_000) =>
        [($"attack_minimum_added_{type}_damage", amount), ($"attack_maximum_added_{type}_damage", amount)];

    // What a monster's hit of 1000 physical damage takes off the player's pools.
    static int Taken(InstanceSessionPoe2 s, double at, bool avoidable = false)
    {
        var attack = new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777);
        int before = s.PlayerLife;
        WornStats.Call(s, "DamagePlayer", attack, at, 0, avoidable);
        int taken = before - s.PlayerLife;
        s.Arrange("heal", at);
        return taken;
    }

    [Theory]
    [InlineData("cold", 0.75)]
    [InlineData("physical", 0.75)]
    [InlineData("chaos", 0.75)]
    [InlineData("fire", 1.0)]
    public void Avatar_of_Fire_converts_75_percent_to_fire_and_deals_nothing_else(string type, double share)
    {
        if (!Ready) return;
        double ratio = (double)Hit(World(18684, ["Bow Shot"], bow: true, stats: Added(type))) / Hit(World(null, ["Bow Shot"], bow: true, stats: Added(type)));
        Assert.InRange(ratio, share - 0.01, share + 0.01);
    }

    [Fact]
    public void Avatar_of_Fire_converts_a_spells_damage_too()
    {
        if (!Ready) return;
        (string, int)[] big = [("spell_minimum_added_lightning_damage", 10_000), ("spell_maximum_added_lightning_damage", 10_000)];
        double ratio = (double)Hit(World(18684, ["Thunderstorm"], stats: big)) / Hit(World(null, ["Thunderstorm"], stats: big));
        Assert.InRange(ratio, 0.74, 0.76);
    }

    [Fact]
    public void Blackflame_Covenant_turns_a_fire_spells_damage_and_its_ignite_to_chaos()
    {
        if (!Ready) return;
        int At(int? node, string stat) => Hit(World(node, ["Fireball"], stats: [("spell_minimum_added_fire_damage", 10_000), ("spell_maximum_added_fire_damage", 10_000), (stat, 100)]));
        Assert.InRange((double)At(42680, "chaos_damage_+%") / At(null, "chaos_damage_+%"), 1.98, 2.02);
        Assert.InRange((double)At(42680, "fire_damage_+%") / At(null, "fire_damage_+%"), 0.49, 0.51);
        foreach (int? node in new int?[] { null, 42680 })
        {
            var s = World(node, ["Fireball"], stats: [("spell_minimum_added_fire_damage", 900_000_000 / 10), ("spell_maximum_added_fire_damage", 900_000_000 / 10), ("ignite_chance_+%", 1_000_000)]);
            Hit(s);
            Assert.Equal([node is null ? "ignite" : InstanceSessionPoe2.ChaosIgnite], s.MonsterDots(0).Select(d => d.Key));
        }
    }

    [Fact]
    public void Crimson_Assaults_bleeding_is_aggravated_lasts_a_second_and_is_half_again_as_strong()
    {
        if (!Ready) return;
        (string Key, double PerSecond, double Seconds, int Dealt) Bleed(int? node)
        {
            var s = World(node, ["Bow Shot"], bow: true, stats: [.. Added("physical"), ("base_chance_to_inflict_bleeding_%", 100)]);
            Use(s, First, 1);
            double at = 1;
            for (; s.MonsterDots(0).Count == 0 && at < 5; at += 0.005) s.Tick(at);
            var dot = Assert.Single(s.MonsterDots(0));
            int before = (int)s.MonsterLife(0);
            for (double t = at; t < at + 11; t += 0.01) s.Tick(t);
            return (dot.Key, dot.PerSecond, dot.Until - at, before - (int)s.MonsterLife(0));
        }
        var (plain, crimson) = (Bleed(null), Bleed(9085));
        Assert.Equal("bleeding", crimson.Key);
        Assert.Equal(1.5, crimson.PerSecond / plain.PerSecond, 3);
        Assert.Equal((8, 1), (Math.Round(plain.Seconds, 1), Math.Round(crimson.Seconds, 1)));
        Assert.InRange((double)crimson.Dealt / plain.Dealt, 1.5 * 2 / 8 - 0.02, 1.5 * 2 / 8 + 0.02);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Glancing_Blows_makes_evading_unlucky_and_deflecting_lucky()
    {
        if (!Ready) return;
        Assert.Equal((0.25, 0.75, 0.5), (InstanceSessionPoe2.WithLuck(0.5, -1), InstanceSessionPoe2.WithLuck(0.5, 1), InstanceSessionPoe2.WithLuck(0.5, 0)));
        (double Evaded, double Deflected) Rates(int? node)
        {
            var s = World(node, ["Bow Shot"], stats: [("base_evasion_rating", 3000), ("additional_deflection_rating", 4000)]);
            const int Hits = 4000;
            int evaded = 0, deflected = 0;
            for (int i = 0; i < Hits; i++)
            {
                if (WornStats.Call(s, "AvoidHit", 0, 1 + i * 0.01)!.ToString() == "Evaded") evaded++;
                if ((int)WornStats.Call(s, "DeflectHit", 0, 1000, 1.0)! < 1000) deflected++;
            }
            return ((double)evaded / Hits, (double)deflected / Hits);
        }
        var (plain, glancing) = (Rates(null), Rates(19288));
        Assert.InRange(plain.Evaded, 0.2, 0.9);
        Assert.InRange(plain.Deflected, 0.2, 0.8);
        Assert.Equal(plain.Evaded * plain.Evaded, glancing.Evaded, 0.02);
        Assert.Equal(1 - Math.Pow(1 - plain.Deflected, 2), glancing.Deflected, 0.03);
    }

    [Fact]
    public void Heartstopper_halves_damage_over_time_for_a_second_then_adds_half()
    {
        if (!Ready) return;
        (int Early, int Late) Lost(int? node)
        {
            var s = World(node, ["Bow Shot"]);
            s.Arrange("heal", 1);
            WornStats.Call(s, "AddPlayerDot", "ignite", 100.0, 3.0, false, "ignited", 1.0);
            int full = s.PlayerLife + s.PlayerEnergyShield;
            for (double t = 1; t <= 2.001; t += 0.05) s.Tick(t);
            int first = s.PlayerLife + s.PlayerEnergyShield;
            for (double t = 2.05; t <= 4.3; t += 0.05) s.Tick(t);
            return (full - first, first - s.PlayerLife - s.PlayerEnergyShield);
        }
        var (plain, with) = (Lost(null), Lost(34497));
        Assert.InRange(plain.Early, 70, 101);
        Assert.InRange((double)with.Early / plain.Early, 0.48, 0.52);
        Assert.InRange((double)with.Late / plain.Late, 1.45, 1.5);
    }

    [Fact]
    public void Bulwark_takes_30_percent_less_from_hits_while_rolling()
    {
        if (!Ready) return;
        var s = World(56605, ["Bow Shot"]);
        int standing = Taken(s, 1);
        s.Handle(PresetWorldPoe2.UseAt(0x103, 230, 200), 2);
        s.Tick(2.05);
        Assert.True(s.Rolling(2.1));
        Assert.Equal(0.7, (double)Taken(s, 2.1) / standing, 0.01);
        for (double t = 2.1; t < 4; t += 0.05) s.Tick(t);
        Assert.Equal(standing, Taken(s, 4));
    }

    [Theory]
    [InlineData(null, 1, 1.5)]
    [InlineData(47759, 2, 3.0)]
    public void Whispers_of_Doom_allows_a_second_curse_after_twice_the_delay(int? node, int curses, double delay)
    {
        if (!Ready) return;
        var s = World(node, ["Enfeeble", "Temporal Chains"]);
        double landed = 0, casted = 0;
        Use(s, First, 1);
        for (double t = 1; t < 8; t += 0.01)
        {
            s.Tick(t);
            if (casted == 0 && s.PendingCurseCount > 0) casted = t;
            if (landed == 0 && s.CurseCount(0) > 0) landed = t;
        }
        Assert.Equal(delay, landed - casted, 0.03);
        int most = 0;
        Use(s, Second, 8);
        for (double t = 8; t < 13; t += 0.01) { s.Tick(t); most = Math.Max(most, s.CurseCount(0)); }
        Assert.Equal(curses, most);
    }

    [Fact]
    public void Scarred_Faith_recoups_prevented_physical_damage_as_energy_shield_and_stops_its_recharge()
    {
        if (!Ready) return;
        // A hit small enough that the shield it takes has room for all that is recouped, also at a unique's power.
        (int Regained, int Prevented) Hit(int? node, MonsterRarity rarity, int armour, int raw = 160)
        {
            var s = World(node, ["Bow Shot"], rarity: rarity, stats: [("global_no_attribute_requirements", 1), ("base_physical_damage_reduction_rating", armour)]);
            s.Arrange("wear", 0.5, "Metadata/Items/Armours/BodyArmours/FourBodyInt9");
            s.Arrange("heal", 1);
            int before = s.PlayerEnergyShield, life = s.PlayerLife;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(raw, raw, 1000, 7, 21391, 26777), 1.0, 0, false);
            int after = s.PlayerEnergyShield, prevented = raw - (before - after) - (life - s.PlayerLife);
            for (double t = 1; t < 10; t += 0.05) s.Tick(t);
            return (s.PlayerEnergyShield - after, prevented);
        }
        Assert.True(Hit(null, MonsterRarity.Normal, 1_100).Regained > 60);            // the recharge
        foreach (var rarity in new[] { MonsterRarity.Normal, MonsterRarity.Unique })
        {
            var (regained, prevented) = Hit(49547, rarity, 1_100);
            Assert.True(prevented > 40, $"{prevented} prevented");
            Assert.Equal(prevented * 0.05 * Poe2FlaskRules.MonsterPower(rarity), regained, 1.0);
        }
        Assert.Equal(0, Hit(49547, MonsterRarity.Unique, 5).Regained);                // not above the armour
    }

    [Fact]
    public void Wildsurge_Incantation_changes_storm_and_plant_spells_only()
    {
        if (!Ready) return;
        double Damage(string gem) => (double)Hit(World(49363, [gem], stats: Big)) / Hit(World(null, [gem], stats: Big));
        Assert.Equal(1.5, Damage("Thunderstorm"), 0.01);
        Assert.Equal(1, (double)Hit(World(49363, ["Fireball"])) / Hit(World(null, ["Fireball"])), 0.001);
        SkillModifiers Of(string gem)
        {
            var s = World(49363, [gem]);
            s.Arrange("mana", 0.02, "off");          // the costs as they are
            return s.GemModifiers(First);
        }
        var storm = Of("Thunderstorm");
        Assert.Equal((50, 0.25), (storm.Cost(100), storm.DurationMultiplier));
        var other = Of("Fireball");
        Assert.Equal((100, 1.0), (other.Cost(100), other.DurationMultiplier));
    }

    static readonly (string, int)[] Big = [("spell_minimum_added_lightning_damage", 10_000), ("spell_maximum_added_lightning_damage", 10_000)];

    static SavedItem Worn(byte row, string type, string mod, int value) => new(row + 1u, 0, 0, PresetWorldPoe2.Items[type].Hash, 1, Rarity: (byte)ItemRarity.Magic,
        RequiredLevel: 1, Mods: [new SavedMod(PresetWorldPoe2.Mods.Mods.First(m => m.Id == mod).Hash, [value])]);

    [Fact]
    public void Arcane_Archery_halves_what_the_wand_beside_the_bow_gives()
    {
        if (!Ready) return;
        InstanceSessionPoe2 With(params int[] nodes) => PresetWorldPoe2.WithTree(CharacterClass.Ranger, nodes, 90, items:
        [
            new(Poe2Equipment.Weapon1Row + 1u, 0, 0, PresetWorldPoe2.Items[Bow].Hash, 1),
            Worn(Poe2Equipment.Offhand1Row, "Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", "SpellDamage3", 25),
        ]);
        Assert.Equal((25, 12), (With().PlayerStatBag().GetValueOrDefault("spell_damage_+%"), With(55208).PlayerStatBag().GetValueOrDefault("spell_damage_+%")));
    }

    [Fact]
    public void Necromantic_Talisman_gives_the_amulets_bonuses_to_the_minions()
    {
        if (!Ready) return;
        (int Life, int Minion) With(params int[] nodes)
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, nodes, 90, items: [Worn(Poe2Equipment.AmuletRow, "Metadata/Items/Amulets/FourAmulet1", "MaximumLifeIncrease3", 8)]);
            WornStats.Call(s, "SpawnMinion", PresetWorldPoe2.Minion(Poe2Monsters.UnearthMinion, 60)!, (205, 200), 10.0, 0u, 5, 1.0, null, false);
            return (s.Sheet.MaximumLife, s.MinionLife(s.MinionIds.Single())!.Value);
        }
        int bare = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], 90).Sheet.MaximumLife;
        var (plain, talisman) = (With(), With(39935));
        Assert.Equal((bare * 1.08, (double)bare), (plain.Life, talisman.Life), Within(1));
        Assert.Equal(1.08, (double)talisman.Minion / plain.Minion, 0.005);
    }

    static IEqualityComparer<(double, double)> Within(double d) => EqualityComparer<(double, double)>.Create((a, b) => Math.Abs(a.Item1 - b.Item1) <= d && Math.Abs(a.Item2 - b.Item2) <= d);

    [Fact]
    public void Ancestral_Bond_doubles_the_totem_limit_for_75_spirit_each()
    {
        if (!Ready) return;
        (int Totems, int Reserved) Placed(int? node, int spirit)
        {
            var s = World(node, ["Shockwave Totem"]);
            s.Arrange("wear", 0.5, Mace);
            s.BonusSpirit = spirit;
            for (int i = 0; i < 4; i++) WornStats.Call(s, "PlaceTotem", First, (205 + i, 200), 1.0 + i);
            return (s.MinionIds.Count, s.SpiritReserved);
        }
        Assert.Equal((1, 0), Placed(null, 1000));
        Assert.Equal((2, 150), Placed(45202, 1000));
        Assert.Equal((1, 75), Placed(45202, 80));
        Assert.Equal((0, 0), Placed(45202, 70));
    }

    // A smaller pool with a totem out: its 75 Spirit are not there for the skills, and it goes when they do not fit themselves.
    [Fact]
    public void The_skills_do_not_keep_the_Spirit_that_a_totem_of_Ancestral_Bond_reserves()
    {
        if (!Ready) return;
        var s = World(45202, ["Shockwave Totem", "Raging Spirits", "Skeletal Warrior"]);
        double now = 0.2;
        void Pool(int spirit)
        {
            s.BonusSpirit += spirit - s.SpiritMaximum;
            Assert.Equal(spirit, s.SpiritMaximum);
            for (double until = now + 2; now < until; now += 0.1) s.Tick(now);
        }
        int Totems() => s.MinionsOf(First).Count;
        int Warriors() => s.MinionsOf(InstanceGemsPoe2.GemSkillId(2)).Count;
        s.Arrange("wear", 0.1, Mace);
        Pool(1000);
        Assert.Equal((30, 2), (s.SpiritReserved, Warriors()));             // the first two warriors reserve nothing
        WornStats.Call(s, "PlaceTotem", First, (205, 200), now);
        Assert.Equal((105, 1), (s.SpiritReserved, Totems()));
        Pool(105);
        Assert.Equal((105, 1), (s.SpiritReserved, Totems()));
        Pool(104);                                                         // enough for the skill alone, not beside the totem
        Assert.Equal((75, 1, 2), (s.SpiritReserved, Totems(), Warriors()));
        Pool(75);                                                          // nothing is left, and what costs nothing stays
        Assert.Equal((75, 1, 2), (s.SpiritReserved, Totems(), Warriors()));
        Pool(74);
        Assert.Equal((30, 0, 2), (s.SpiritReserved, Totems(), Warriors()));
    }

    const string Mace = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1";

    // ---- keystones whose rules were there without a test in play ----

    const string Robe = "Metadata/Items/Armours/BodyArmours/FourBodyInt9", Vest = "Metadata/Items/Armours/BodyArmours/FourBodyDex1";

    static InstanceSessionPoe2 Clad(int? node, string item, params (string, int)[] stats) => Clad(node, null, item, stats);

    static InstanceSessionPoe2 Clad(int? node, int[]? also, string item, params (string, int)[] stats)
    {
        var s = World(node, ["Fireball"], also: also, stats: stats);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.Arrange("wear", 0.5, item);
        s.Arrange("heal", 0.6);
        return s;
    }

    static InstanceSessionPoe2 Struck(InstanceSessionPoe2 s, int raw, double at = 1, Poe2DamageType type = Poe2DamageType.Physical, params (string, int)[] stats)
    {
        s.PlayerAilments = true;
        s.HitTypes = new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
        {
            ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, stats.ToDictionary(x => x.Item1, x => x.Item2)), null),
        });
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(raw, raw, 1000, 7, 21391, 26777), at, 0, false);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.05) s.Tick(t); }

    [Fact]
    public void Resolute_Technique_doubles_accuracy_and_no_hit_is_critical()
    {
        if (!Ready) return;
        (string, int)[] sure = [("critical_strike_chance_+%", 100_000), .. Added("physical")];
        double crit = Hit(World(null, ["Bow Shot"], bow: true, stats: sure)), never = Hit(World(null, ["Bow Shot"], bow: true, stats: Added("physical")));
        Assert.True(crit > never * 1.5);
        Assert.Equal(1, Hit(World(44017, ["Bow Shot"], bow: true, stats: sure)) / never, 0.01);
        Assert.Equal(2, World(44017, ["Bow Shot"]).PlayerAccuracy(1) / World(null, ["Bow Shot"]).PlayerAccuracy(1), 0.001);
    }

    [Fact]
    public void Chaos_Inoculation_has_one_life_and_takes_no_chaos_damage_or_bleeding()
    {
        if (!Ready) return;
        Assert.True(Struck(Clad(null, Robe), 50, type: Poe2DamageType.Chaos) is var plain && plain.PlayerLife + plain.PlayerEnergyShield < plain.Sheet.MaximumLife + plain.Sheet.MaximumEnergyShield);
        var s = Struck(Clad(56349, Robe), 5_000, type: Poe2DamageType.Chaos);
        Assert.Equal((1, 1, s.Sheet.MaximumEnergyShield), (s.Sheet.MaximumLife, s.PlayerLife, s.PlayerEnergyShield));
        bool Bleeds(int? node)
        {
            var b = Struck(Clad(node, Robe), 20, stats: ("global_bleed_on_hit", 1));
            WornStats.Call(b, "AilmentsOnPlayer", 1.0);
            return b.PlayerDots(1.1).ContainsKey("bleeding");
        }
        Assert.Equal((true, false), (Bleeds(null), Bleeds(56349)));
    }

    // The client's calculators, run on build 27491293: 2000 life with the keystone is a maximum life of 1 and a stun threshold of 2000.
    [Fact]
    public void Chaos_Inoculation_leaves_the_thresholds_the_life_there_would_be_without_it()
    {
        Poe2CharacterStats.Sheet Of(params (string, uint, int)[] stats) => Poe2CharacterStats.For(Poe2Classes.Rows[0], 90, [("base_maximum_life", 0, 500), ("maximum_life_+%", 0, 50), .. stats]);
        var (without, with) = (Of(), Of((Poe2PassiveStats.ChaosInoculation, 0, 1)));
        Assert.True(without.MaximumLife > 1000);
        Assert.Equal((without.MaximumLife, 1, without.MaximumLife), (without.LifeForThresholds, with.MaximumLife, with.LifeForThresholds));
        if (!Ready) return;
        var (plain, ci) = (Clad(null, Robe), Clad(56349, Robe));
        Assert.Equal((plain.PlayerStunThreshold(1), plain.PlayerAilmentThreshold(1)), (ci.PlayerStunThreshold(1), ci.PlayerAilmentThreshold(1)));
        Assert.Equal(1, ci.Sheet.MaximumLife);
    }

    [Fact]
    public void Blood_Magic_pays_with_life_and_Eldritch_Battery_pays_double_from_a_larger_pool()
    {
        if (!Ready) return;
        (int Mana, int Life) Paid(int? node, int[]? also = null, params (string, int)[] stats)
        {
            var s = Clad(node, also, Robe, stats);
            s.Arrange("mana", 0.7, "off");
            var (mana, life) = (s.PlayerMana, s.PlayerLife);
            Use(s, First, 1);
            return (mana - s.PlayerMana, life - s.PlayerLife);
        }
        var plain = Paid(null);
        Assert.True(plain.Mana > 0 && plain.Life == 0);
        Assert.Equal((0, plain.Mana), Paid(51749));
        Assert.Equal(0, World(51749, ["Fireball"]).Sheet.MaximumMana);
        Assert.Equal((plain.Mana * 2, 0), Paid(57513));
        // As the client's calculators: the life cost takes neither the doubled mana cost nor its efficiency, but its own.
        Assert.Equal((0, plain.Mana), Paid(51749, [57513]));
        // Eternal Life: the life cannot change while there is energy shield, so its cost cannot be paid (patch notes 1.0.0c, web).
        Assert.Equal((0, 0), Paid(51749, [28431]));
        Assert.Equal((0, plain.Mana), Paid(51749, null, ("base_mana_cost_efficiency_+%", 100)));
        Assert.Equal((0, (int)Math.Round(plain.Mana / 2.0, MidpointRounding.AwayFromZero)), Paid(51749, null, ("base_life_cost_efficiency_+%", 100)));
        var (without, battery) = (Clad(null, Robe).Sheet, Clad(57513, Robe).Sheet);
        Assert.Equal((0, without.MaximumMana + without.MaximumEnergyShield), (battery.MaximumEnergyShield, battery.MaximumMana));
    }

    [Fact]
    public void Mind_Over_Matter_loses_mana_first_and_recovers_it_half_as_fast()
    {
        if (!Ready) return;
        var s = Struck(World(45918, ["Fireball"]), 100);
        Assert.Equal((s.Sheet.MaximumLife, s.Sheet.MaximumMana - 100), (s.PlayerLife, s.PlayerMana));
        Assert.True(Struck(World(null, ["Fireball"]), 100) is var plain && plain.PlayerMana == plain.Sheet.MaximumMana && plain.PlayerLife < plain.Sheet.MaximumLife);
        int Regained(int? node)
        {
            var w = World(node, ["Fireball"], stats: ("mana_regeneration_rate_+%", 300));
            w.Arrange("mana", 0.9, "off");
            // Without the keystone the same loss by the stat of the ascendancies.
            if (node is null) w.BonusPlayerStats["base_damage_removed_from_mana_before_life_%"] = 100;
            Struck(w, 250);
            int from = w.PlayerMana;
            Run(w, 1, 2.5);
            Assert.True(w.PlayerMana < w.Sheet.MaximumMana);
            return w.PlayerMana - from;
        }
        int half = Regained(45918), full = Regained(null);
        Assert.True(full > 0 && half > 0, $"{full} {half}");
        Assert.Equal(0.5, (double)half / full, 0.1);
    }

    [Fact]
    public void Zealots_Oath_regenerates_the_shield_and_stops_its_recharge()
    {
        if (!Ready) return;
        int Regained(int? node, int regeneration)
        {
            var s = Struck(Clad(node, Robe, ("base_life_regeneration_rate_per_minute", regeneration)), 60);
            int left = s.PlayerEnergyShield;
            Run(s, 1, 8);
            return s.PlayerEnergyShield - left;
        }
        Assert.True(Regained(null, 0) > 20);                        // the recharge
        Assert.Equal(0, Regained(52, 0));
        Assert.InRange(Regained(52, 300), 30, 36);                  // 5 a second for 7 seconds
    }

    // "Excess Life Recovery from Regeneration is applied to Energy Shield": life comes first. Scarred Faith's "You cannot Recover
    // Energy Shield from Regeneration" stops even that.
    [Fact]
    public void Zealots_Oath_fills_life_before_the_shield_and_Scarred_Faith_lets_none_through()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Hurt(int[]? also)
        {
            var s = Struck(Clad(52, also, Robe, ("base_life_regeneration_rate_per_minute", 600)), 60);
            s.SetPools(life: s.PlayerLife - 30);
            return s;
        }
        var zealot = Hurt(null);
        int shield = zealot.PlayerEnergyShield, life = zealot.PlayerLife, missing = zealot.Sheet.MaximumLife - life;
        Assert.True(missing >= 30 && zealot.Sheet.MaximumEnergyShield - shield >= 20);
        Run(zealot, 1, 3);                        // 10 a second: not yet full
        Assert.Equal(shield, zealot.PlayerEnergyShield);
        Assert.InRange(zealot.PlayerLife - life, 18, 21);
        double full = 1 + missing / 10.0;
        Run(zealot, 3, full + 1.5);
        Assert.Equal(zealot.Sheet.MaximumLife, zealot.PlayerLife);
        Assert.InRange(zealot.PlayerEnergyShield - shield, 13, 17);
        var scarred = Hurt([49547]);
        shield = scarred.PlayerEnergyShield;
        Run(scarred, 1, full + 1.5);
        Assert.Equal(scarred.Sheet.MaximumLife, scarred.PlayerLife);
        Assert.True(scarred.PlayerEnergyShield <= shield, "regeneration reached the shield");
    }

    [Fact]
    public void Vaal_Pact_keeps_its_leech_while_life_is_full()
    {
        if (!Ready) return;
        double Left(int? node)
        {
            var s = World(node, ["Fireball"], stats: ("base_life_regeneration_rate_per_minute", 0));
            Run(s, 0.5, 1);
            Assert.Equal(s.Sheet.MaximumLife, s.PlayerLife);
            WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 100.0);
            double all = s.LeechLeft.Life;
            Run(s, 1, 1.5);
            double kept = s.LeechLeft.Life;
            // What is kept still heals a wound taken now.
            s.SetPools(life: s.Sheet.MaximumLife - 200);
            int hurt = s.PlayerLife;
            Run(s, 1.5, 5);
            Assert.InRange(s.PlayerLife - hurt, kept - 3, kept + 1);
            return kept / all;
        }
        Assert.Equal(0, Left(null));
        Assert.InRange(Left(33369), 0.82, 0.87);         // half a second of 1 / 0.33 seconds is gone
    }

    [Fact]
    public void Primal_Hunger_doubles_the_most_rage_takes_its_effect_and_gives_back_what_was_spent()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Raging(int? node) { var s = World(node, ["Bow Shot"], bow: true, stats: Added("physical")); s.GainRageNow(20, 1); return s; }
        Assert.Equal((30, 60), (World(null, ["Bow Shot"]).MaximumRage, World(37484, ["Bow Shot"]).MaximumRage));
        // 20 Rage is 20 % more attack damage, with the keystone none.
        double calm = Hit(World(null, ["Bow Shot"], bow: true, stats: Added("physical"))), rage = Hit(Raging(null)), hunger = Hit(Raging(37484));
        Assert.Equal(1.2, rage / calm, 0.01);
        Assert.Equal(1, hunger / calm, 0.01);
        // 12 spent: 3 a second for the four seconds of "Recently".
        int Back(int? node)
        {
            var s = World(node, ["Bow Shot"]);
            s.GainRageNow(12, 1);
            Assert.True((bool)WornStats.Call(s, "SpendRage", 12, 1.0, new List<byte[]>())!);
            Run(s, 1, 6);
            return s.CurrentRage;
        }
        Assert.Equal(0, Back(null));
        Assert.InRange(Back(37484), 11, 12);
    }

    [Fact]
    public void Elemental_Equilibrium_turns_the_infusion_remnants_round()
    {
        if (!Ready) return;
        InfusionPoe2 Got(int? node, InfusionPoe2 left)
        {
            var s = World(node, ["Fireball"]);
            s.LeaveInfusion(left, (200, 200), 0, 1);
            Run(s, 1, 1.3);
            return InfusionsPoe2.All.Single(t => s.Infusions(t) == 1);
        }
        foreach (var (left, turned) in new[] { (InfusionPoe2.Fire, InfusionPoe2.Lightning), (InfusionPoe2.Lightning, InfusionPoe2.Cold), (InfusionPoe2.Cold, InfusionPoe2.Fire) })
            Assert.Equal((left, turned), (Got(null, left), Got(46742, left)));
    }

    [Fact]
    public void Ritual_Cadence_triggers_every_two_seconds_for_half_the_energy_and_gathers_none_meanwhile()
    {
        if (!Ready) return;
        uint meta = InstanceGemsPoe2.GemSkillId(1);
        InstanceSessionPoe2 Of(int? node, int energy)
        {
            uint Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).Hash;
            var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 10, new MonsterObjectPoe2(210, 200, Life, MonsterObjectPoe2.BaseComponents));
            var s = PresetWorldPoe2.WithTree(CharacterClass.Sorceress, node is int n ? [n] : [], 90,
                [new(Gem("MetaElementalInvocationPlayer"), 1, 1), new(Gem("SparkPlayer"), 1, 1, 0)], [monster]);
            s.CombatRules = true;
            s.BonusSpirit = 1000;
            s.Arrange("mana", 0.01, "on");
            Run(s, 0.1, 1);
            Energy(s, energy, 1);
            return s;
        }
        void Energy(InstanceSessionPoe2 s, int amount, double at) => WornStats.Call(s, "GainEnergy", "_gain_X_centienergy_per_monster_power_on_freeze", amount / 10.0, 0u, 0, at, null);
        static int Triggered(IEnumerable<byte[]> sent) => sent.Count(m => m[0] == 0x01 && m[1] == 0xf9);
        // Spark asks for 70 energy: with 150, two at once and 10 left.
        var plain = Of(null, 150);
        Assert.Equal((2, 10.0), (Triggered(plain.Handle(PresetWorldPoe2.UseOn(meta, plain.MonsterId(0), 210, 200), 1.1)), plain.EnergyOf(meta)));
        // With the keystone four of 35, at 0, 2, 4 and 6 seconds.
        var ritual = Of(11230, 150);
        var times = new List<double>();
        if (Triggered(ritual.Handle(PresetWorldPoe2.UseOn(meta, ritual.MonsterId(0), 210, 200), 1.1)) == 1) times.Add(0);
        Energy(ritual, 100, 1.2);
        Assert.Equal(115, ritual.EnergyOf(meta));
        for (double t = 1.2; t < 12; t += 0.02)
            for (int k = Triggered(ritual.Tick(t)); k > 0; k--) times.Add(Math.Round(t - 1.1, 1));
        Assert.Equal([0, 2, 4, 6], times);
        Assert.Equal(10, ritual.EnergyOf(meta));
        Energy(ritual, 100, 12);
        Assert.Equal(110, ritual.EnergyOf(meta));
    }

    [Fact]
    public void Resonance_turns_the_charges_round_and_Conduit_keeps_none()
    {
        if (!Ready) return;
        (int, int, int) Gained(int? node, ChargeTypePoe2 type)
        {
            var s = World(node, ["Fireball"]);
            s.GainCharges(type, 1, 1);
            return (s.Charges(ChargeTypePoe2.Power, 1.1), s.Charges(ChargeTypePoe2.Frenzy, 1.1), s.Charges(ChargeTypePoe2.Endurance, 1.1));
        }
        Assert.Equal((0, 1, 0), Gained(null, ChargeTypePoe2.Frenzy));
        Assert.Equal((1, 0, 0), Gained(25520, ChargeTypePoe2.Frenzy));
        Assert.Equal((0, 1, 0), Gained(25520, ChargeTypePoe2.Endurance));
        Assert.Equal((0, 0, 1), Gained(25520, ChargeTypePoe2.Power));
        Assert.Equal((0, 0, 0), Gained(33979, ChargeTypePoe2.Power));
    }

    [Fact]
    public void Eternal_Youth_recharges_life_instead_of_the_shield()
    {
        if (!Ready) return;
        (int Life, int Shield) Regained(int? node)
        {
            var s = Struck(Clad(node, Robe), 400);
            var (life, shield) = (s.PlayerLife, s.PlayerEnergyShield);
            Run(s, 1, 9);
            return (s.PlayerLife - life, s.PlayerEnergyShield - shield);
        }
        var (plain, young) = (Regained(null), Regained(33404));
        Assert.True(plain.Shield > 20 && young.Life > plain.Life + 20, $"{plain} {young}");
        // The recharge's rate: 12.5 % of the maximum a second after its delay, on life; without regeneration, so that it is all there is.
        var alone = Struck(Clad(33404, Robe, ("base_life_regeneration_rate_per_minute", 0)), 400);
        alone.SetPools(life: 1);
        double t = 1;
        for (; t < 20 && alone.PlayerLife == 1; t += 0.01) alone.Tick(t);
        Assert.InRange(t - 1, Poe2CombatRules.EnergyShieldRechargeDelaySeconds, Poe2CombatRules.EnergyShieldRechargeDelaySeconds + 0.1);
        int from = alone.PlayerLife;
        for (double end = t + 4; t < end; t += 0.01) alone.Tick(t);
        Assert.Equal(alone.Sheet.MaximumLife * 0.125 * 4, alone.PlayerLife - from, 3.0);
        Assert.Equal(0, young.Shield);
    }

    [Fact]
    public void Vaal_Pact_leeches_half_again_as_much_in_three_times_the_time_and_nothing_else_heals()
    {
        if (!Ready) return;
        (double Left, int AfterOne, int Regenerated) Leeches(int? node)
        {
            var s = Struck(World(node, ["Fireball"], stats: ("base_life_regeneration_rate_per_minute", 600)), 600);
            int hurt = s.PlayerLife;
            Run(s, 1, 2);
            int regenerated = s.PlayerLife - hurt;
            s.BonusPlayerStats["base_life_regeneration_rate_per_minute"] = 0;
            Run(s, 2, 2.2);
            hurt = s.PlayerLife;
            WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 100.0);
            double left = s.LeechLeft.Life;
            Run(s, 2.2, 3.2);
            return (left, s.PlayerLife - hurt, regenerated);
        }
        var (plain, pact) = (Leeches(null), Leeches(33369));
        Assert.Equal((100, 150), (plain.Left, pact.Left));
        Assert.InRange(plain.AfterOne, 95, 100);
        Assert.InRange(pact.AfterOne, 150 * 0.33 * 0.93, 150 * 0.33 + 1);
        Assert.True(plain.Regenerated > 5);
        Assert.Equal(0, pact.Regenerated);
    }

    [Fact]
    public void Iron_Reflexes_makes_the_evasion_armour()
    {
        if (!Ready) return;
        var (plain, iron) = (Clad(null, Vest, ("base_evasion_rating", 2_000)), Clad(28492, Vest, ("base_evasion_rating", 2_000)));
        Assert.Equal(plain.PlayerArmour(1) + plain.PlayerEvasion(1), iron.PlayerArmour(1), 0.01);
        Assert.Equal(0, iron.PlayerEvasion(1));
        Assert.True(Taken(iron, 1) < Taken(plain, 1) * 0.95);
    }

    // The client turns the base evasion into base armour (0x1427dbff0, 0x14272bfa0): the armour's increases raise it, the evasion's do not.
    [Fact]
    public void Iron_Reflexes_converts_before_the_increases()
    {
        if (!Ready) return;
        double Armour(params (string, int)[] stats) => Clad(28492, Vest, [("base_evasion_rating", 2_000), .. stats]).PlayerArmour(1);
        double plain = Armour();
        Assert.True(plain > 2_000);
        Assert.Equal(plain, Armour(("evasion_rating_+%", 100)), 0.01);
        Assert.Equal(plain * 2, Armour(("physical_damage_reduction_rating_+%", 100)), 0.01);
    }

    [Fact]
    public void Giants_Blood_halves_the_life_of_strength()
    {
        if (!Ready) return;
        var (plain, giant) = (World(null, ["Fireball"]).Sheet, World(32349, ["Fireball"]).Sheet);
        Assert.Equal(plain.MaximumLife - plain.Strength, giant.MaximumLife, 1.0);
    }

    [Fact]
    public void Indomitable_Will_adds_mana_to_the_thresholds()
    {
        if (!Ready) return;
        double Threshold(int? node) => Clad(node, Robe, ("stun_threshold_+_from_%_maximum_energy_shield", 100)).PlayerStunThreshold(1);
        var sheet = Clad(null, Robe).Sheet;
        Assert.Equal(sheet.MaximumMana - sheet.MaximumEnergyShield, Threshold(16498) - Threshold(null), 1.0);
    }

    [Fact]
    public void Embrace_the_Night_has_no_spirit_and_reserves_nightguard_for_the_damage()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Of(int? node) { var w = World(node, ["Fireball"]); w.BonusSpirit = 100; return w; }
        Assert.Equal((100, 0), (Of(null).SpiritMaximum - World(null, ["Fireball"]).SpiritMaximum, Of(14793).SpiritMaximum));
        var s = Struck(Of(14793), 400);
        Assert.Equal((s.Sheet.MaximumLife, 400), (s.PlayerLife, s.NightguardReserved(1.1)));
        Assert.Equal(0, s.NightguardReserved(6.1));
        s = Struck(Of(14793), 1_300);                              // 100 and 10 a level: 1000 at level 90
        Assert.Equal(s.Sheet.MaximumLife - 300, s.PlayerLife);
    }

    [Fact]
    public void Withering_Disintegration_deals_no_damage_over_time_and_withered_raises_chaos_hits()
    {
        if (!Ready) return;
        (string, int)[] burns = [("ignite_chance_+%", 100_000_000), ("spell_minimum_added_fire_damage", 10_000), ("spell_maximum_added_fire_damage", 10_000)];
        double Burn(int? node)
        {
            var s = World(node, ["Fireball"], stats: burns);
            Hit(s);
            return s.MonsterDots(0).Sum(d => d.PerSecond);
        }
        Assert.True(Burn(null) > 0);
        Assert.Equal(0, Burn(59451));
        double Chaos(int? node, bool withered)
        {
            var s = World(node, ["Bone Cage"], stats: [("spell_minimum_added_chaos_damage", 100_000), ("spell_maximum_added_chaos_damage", 100_000)]);
            if (withered) for (int k = 0; k < 10; k++) WornStats.Call(s, "Wither", 0, 20.0, First, 1.0);
            return Hit(s);
        }
        Assert.Equal(1.0, Chaos(null, true) / Chaos(null, false), 0.001);
        Assert.Equal(1.5, Chaos(59451, true) / Chaos(59451, false), 0.01);   // ten of 5 %
    }

    static Poe2Items.ItemType Base(string id) => PresetWorldPoe2.Items[id];

    static bool CanWear(InstanceSessionPoe2 s, string id, byte row, ItemRarity rarity = ItemRarity.Normal) =>
        (bool)WornStats.Call(s, "CanWear", Poe2Items.Create(Base(id)) with { Rarity = rarity }, Base(id), row)!;

    static readonly byte OffHand = Poe2Equipment.OffRow(0), MainHand = Poe2Equipment.MainRow(0);

    [Fact]
    public void Lord_of_the_Wilds_has_half_the_spirit_and_a_sceptre_beside_a_talisman()
    {
        if (!Ready) return;
        const string talisman = "Metadata/Items/Weapons/TwoHandWeapons/Talismans/Talisman1", sceptre = "Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1";
        InstanceSessionPoe2 Of(int? node, string gem)
        {
            var s = World(node, [gem]);
            s.Arrange("wear", 0.5, talisman);
            s.BonusSpirit = 800;
            for (double t = 1; t < 3; t += 0.1) s.Tick(t);
            return s;
        }
        var (plain, wild) = (Of(null, "Herald of Ice"), Of(61942, "Herald of Ice"));
        int Spirit(int? node) { var s = World(node, ["Fireball"]); s.Arrange("wear", 0.5, sceptre); return s.SpiritMaximum; }
        Assert.Equal((100, 50), (Spirit(null), Spirit(61942)));
        Assert.Equal((false, true, false), (CanWear(plain, sceptre, OffHand), CanWear(wild, sceptre, OffHand), CanWear(wild, sceptre, OffHand, ItemRarity.Unique)));
        Assert.True(plain.SpiritReserved > 0);
        Assert.Equal(plain.SpiritReserved * 2, wild.SpiritReserved);
        // What the skill panel shows, too.
        Assert.Equal(plain.SpiritReserved, plain.RecordStat(First, InstanceSessionPoe2.SpiritReservationKey));
        Assert.Equal(wild.SpiritReserved, wild.RecordStat(First, InstanceSessionPoe2.SpiritReservationKey));
        var minions = Of(null, "Skeletal Sniper").SpiritReserved;
        Assert.True(minions > 0);
        Assert.Equal(minions, Of(61942, "Skeletal Sniper").SpiritReserved);
    }

    [Fact]
    public void Giants_Blood_holds_two_handed_maces_in_one_hand_for_three_times_the_strength()
    {
        if (!Ready) return;
        const string Mace = "Metadata/Items/Weapons/TwoHandWeapons/TwoHandMaces/FourTwoHandMace";   // 2 needs 11 strength, 3 needs 23
        InstanceSessionPoe2 Of(int? node)
        {
            var s = World(node, ["Fireball"], also: [25482, 61409]);   // 25 and 12 strength
            s.Arrange("wear", 0.5, Mace + "2");
            return s;
        }
        var (plain, giant) = (Of(null), Of(32349));
        Assert.InRange(giant.Sheet.Strength, 33, 68);
        Assert.Equal((false, true), (CanWear(plain, Mace + "2", OffHand), CanWear(giant, Mace + "2", OffHand)));
        Assert.Equal((true, false), (CanWear(plain, Mace + "3", MainHand), CanWear(giant, Mace + "3", MainHand)));
    }

    // Hollow Palm Technique with a quarterstaff attack and nothing in the hands.
    [Fact]
    public void Hollow_Palm_hits_with_the_skill_levels_damage_and_the_armours_evasion_and_energy_shield()
    {
        if (!Ready || !File.Exists(PresetWorldPoe2.Table("flat-physical-damage.json"))) return;
        const string Staff = "Metadata/Items/Weapons/TwoHandWeapons/Staves/FourQuarterstaff1";
        InstanceSessionPoe2 Of(int? node, int evasion = 0, int shield = 0, string? weapon = null, string gem = "Falling Thunder")
        {
            var s = World(node, [gem], stats: [("global_no_attribute_requirements", 1)]);
            s.BonusPlayerStats.Remove("critical_strike_chance_+%");
            if (weapon is not null) s.Arrange("wear", 0.2, weapon);
            if (evasion > 0) s.Arrange("wear", 0.3, Vest[..^1] + "9");
            if (shield > 0) s.Arrange("wear", 0.4, Robe);
            return s;
        }
        int Record(InstanceSessionPoe2 s, uint key) => s.PlayerSkills.First(k => k.Id == First).Stats!.FirstOrDefault(x => x.Key == key).Value;
        (int Armour, int Evasion, int EnergyShield) Worn(InstanceSessionPoe2 s) => ((int, int, int))WornStats.Call(s, "WornDefences", Poe2Equipment.BodyArmourRow)!;
        // Without it the bare hand cannot use the skill at all.
        Assert.Equal(0, Hit(Of(null)));
        Assert.True(Hit(Of(64601)) > 0);
        // An attack that takes no quarterstaff (a bow's) stays refused, and a staff in the hands is a staff.
        Assert.Equal(0, Hit(Of(64601, gem: "Bow Shot")));
        Assert.Equal(Record(Of(null, weapon: Staff), Poe2StartingSkills.MainHandMaximumTotalDamage), Record(Of(64601, weapon: Staff), Poe2StartingSkills.MainHandMaximumTotalDamage));
        // The damage: the first skill level's 11 to 17.
        var bare = Of(64601);
        Assert.Equal((11, 17), (Record(bare, Poe2StartingSkills.MainHandMinimumTotalDamage), Record(bare, Poe2StartingSkills.MainHandMaximumTotalDamage)));
        // In the hit: the staff's, by the two damage ranges (the same roll).
        var staff = Of(null, weapon: Staff);
        double low = 11.0 / Record(staff, Poe2StartingSkills.MainHandMinimumTotalDamage), high = 17.0 / Record(staff, Poe2StartingSkills.MainHandMaximumTotalDamage);
        Assert.InRange((double)Hit(Of(64601)) / Hit(staff), Math.Min(low, high) * 0.9, Math.Max(low, high) * 1.1);
        // The speed: 1 % more per 75 evasion of the armour, in the record (what the client swings with).
        var (vest, robe) = (Of(64601, evasion: 1), Of(64601, shield: 1));
        int evasion = Worn(vest).Evasion, shield = Worn(robe).EnergyShield;
        Assert.True(evasion >= 75, $"evasion {evasion}");
        int before = Record(bare, Poe2AttackTime.MainHandAttackSpeedStat);
        Assert.Equal(Math.Round((100 + before) * (1 + evasion / 75 / 100.0)) - 100, Record(vest, Poe2AttackTime.MainHandAttackSpeedStat), 1.0);
        Assert.True(Record(vest, Poe2AttackTime.MainHandAttackSpeedStat) > before);
        // The critical chance: 0.1 % per 10 energy shield, before the skill's more.
        Assert.True(shield >= 10, $"shield {shield}");
        Assert.Equal(bare.PlayerAttackCriticalChance(First, 1) + shield / 10 * 0.1, robe.PlayerAttackCriticalChance(First, 1), 0.02);
        Assert.Equal(Of(null).PlayerAttackCriticalChance(First, 1), Of(null, shield: 1).PlayerAttackCriticalChance(First, 1), 0.001);
    }

    [Fact]
    public void Unwavering_Stance_is_not_light_stunned_and_sprints_half_as_much_faster()
    {
        if (!Ready) return;
        bool Stunned(int? node)
        {
            var s = World(node, ["Fireball"]);
            s.StunMessages = true;
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "StunPlayer", 0, 100_000, new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777), 1.0)!) { }
            return s.PlayerStunned(1.05);
        }
        Assert.Equal((true, false), (Stunned(null), Stunned(14540)));
        double Sprint(int? node)
        {
            var s = World(node, ["Fireball"]);
            double walk = s.Walk.Speed;
            s.Handle(Convert.FromHexString("00630080B400000000"), 1);
            s.Handle(Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8"), 1);
            Run(s, 1.05, 1.8);
            Assert.True(s.Sprinting);
            return s.Walk.Speed / walk - 1;
        }
        Assert.Equal((0.5, 0.25), (Math.Round(Sprint(null), 4), Math.Round(Sprint(14540), 4)));
    }

    // How many small hits fell a sprinting player: one, with Unwavering Stance (35 % of the bar each) three, with the Deadeye's
    // Running Assault none.
    [Theory]
    [InlineData(null, 1)]
    [InlineData(14540, 3)]
    [InlineData(61991, 0)]
    public void Hits_while_sprinting_fell_by_the_nodes(int? node, int hits)
    {
        if (!Ready) return;
        var s = World(node, ["Fireball"]);
        s.StunMessages = true;
        s.Handle(Convert.FromHexString("00630080B400000000"), 1);
        s.Handle(Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8"), 1);
        Run(s, 1.05, 1.8);
        Assert.True(s.Sprinting);
        int fell = 0;
        for (int n = 1; n <= 5 && fell == 0; n++)
        {
            double t = 1.8 + n * 0.1;
            s.Tick(t);
            // As a monster's hit does: the damage, then the fall.
            WornStats.Call(s, "DamageCarryingStun", WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(10, 10, 1000, 7, 21391, 26777), t, -1, true));
            if (s.PlayerStunned(t + 0.01)) fell = n;
        }
        Assert.Equal(hits, fell);
    }

    [Fact]
    public void Pain_Attunement_deals_20_percent_more_for_8_seconds_after_a_hit_on_low_life()
    {
        if (!Ready) return;
        // Down to a quarter of the life, then hit once more; the use comes `later` seconds after that.
        double Dealt(int? node, bool low, double later)
        {
            var s = World(node, ["Bow Shot"], bow: true, stats: Added("physical"));
            if (low) Struck(s, (int)(s.Sheet.MaximumLife * 0.75), 1);
            Struck(s, 10, 1.1);
            Assert.Equal(low, s.PlayerLife <= s.Sheet.MaximumLife * InstanceSessionPoe2.LowLifeFraction);
            return Hit(s, 1.1 + later);
        }
        Assert.Equal(1.2, Dealt(55048, true, 1) / Dealt(null, true, 1), 0.002);
        Assert.Equal(1.0, Dealt(55048, false, 1) / Dealt(null, false, 1), 0.002);
        Assert.Equal(1.0, Dealt(55048, true, 8.1) / Dealt(null, true, 8.1), 0.002);
    }

    static readonly string Flask = "Metadata/Items/Flasks/";

    static SavedItem Belt(string name, byte x) => new(12, x, 0, Base(Flask + name).Hash, 1);

    [Fact]
    public void Oasis_recovers_30_percent_more_from_flasks_without_charms_and_Eternal_Youth_half_the_life()
    {
        if (!Ready) return;
        SavedItem[] belt = [Belt("FourFlaskLife3", 0), Belt("FourFlaskMana1", 1), Belt("FourCharm8", 2)];
        int Life(int? node)
        {
            var s = Struck(World(node, ["Fireball"], items: belt), 700);
            int hurt = s.PlayerLife;
            s.Handle(Convert.FromHexString("008C0000000000"), 1.1);
            Run(s, 1.1, 3);                                        // before a recharge of life begins
            return s.PlayerLife - hurt;
        }
        int plain = Life(null);
        Assert.True(plain > 40, $"{plain}");
        Assert.Equal(1.3, (double)Life(25100) / plain, 0.04);
        Assert.Equal(0.5, (double)Life(33404) / plain, 0.04);
        int CharmCharges(int? node)
        {
            var s = World(node, ["Fireball"], items: belt);
            s.CharmTriggers = true;
            Struck(s, 100, type: Poe2DamageType.Fire);
            WornStats.Call(s, "AilmentsOnPlayer", 1.0);
            return s.Flasks.Single(f => f.X == 2).Item.Charges;
        }
        Assert.True(CharmCharges(null) < CharmCharges(25100), $"{CharmCharges(null)} {CharmCharges(25100)}");
    }

    [Fact]
    public void Trarthan_Ingenuity_throws_grenades_with_a_bow_for_ten_mana_flask_charges()
    {
        if (!Ready) return;
        (bool Damaged, int Charges) Thrown(int? node, int uses)
        {
            var s = World(node, ["Explosive Grenade"], bow: true, items: [Belt("FourFlaskMana1", 1)], stats: Added("fire"));
            s.Arrange("mana", 0.5, "off");
            int life = (int)s.MonsterLife(0), at = 1;
            for (int k = 0; k < uses; k++, at += 6) { Use(s, First, at); Run(s, at + 0.02, at + 5); }
            return ((int)s.MonsterLife(0) < life, s.Flasks.Single(f => f.X == 1).Item.Charges);
        }
        var (without, with) = (Thrown(null, 1), Thrown(33420, 1));
        Assert.Equal((false, true), (without.Damaged, with.Damaged));
        Assert.Equal(10, without.Charges - with.Charges);
        Assert.Equal(without.Charges % 10, Thrown(33420, 8).Charges);   // no more than the flask holds
    }
}
