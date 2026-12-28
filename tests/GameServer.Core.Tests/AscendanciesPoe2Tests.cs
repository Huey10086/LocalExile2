using GameServer.Core.Protocol.Login;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Ascendancy nodes in play: with the node and without it under the same seeds, the difference its text says
/// (passives.json, build 27491293).</summary>
public class AscendanciesPoe2Tests
{
    const int Life = 1_000_000_000;
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", Plate = "Metadata/Items/Armours/BodyArmours/FourBodyStr1";
    static readonly uint First = InstanceGemsPoe2.GemSkillId(0);
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static bool Ready => PresetWorldPoe2.Ready && GameServer.Core.Protocol.Poe2Build.Is100;

    internal static InstanceSessionPoe2 World(int[] nodes, string gem = "Fireball", ItemRarity? body = ItemRarity.Normal, MonsterRarity rarity = MonsterRarity.Normal,
        Poe2HitTypes.Hit? hits = null, string? gem2 = null, int level = 1, params (string Stat, int Value)[] stats)
    {
        var monster = new Poe2Monster(Zombie, 1736, 10, new MonsterObjectPoe2(210, 200, Life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })
            { LevelStats = new(10, 0, 0, 0, 1000, 0, 0) };
        uint hash = PresetWorldPoe2.Gems.Gems.First(g => g.Name == gem && g.Kind == Poe2Gems.SkillKind).Hash;
        var s = PresetWorldPoe2.WithTree(CharacterClass.Warrior, nodes, 90, [new SavedGem(hash, level, 0), .. gem2 is null ? (SavedGem[])[] : [new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == gem2 && g.Kind == Poe2Gems.SkillKind).Hash, 1, 1)]], [monster], body is { } r
            ? [new SavedItem(Poe2Equipment.BodyArmourRow + 1u, 0, 0, PresetWorldPoe2.Items[Plate].Hash, 1, Rarity: (byte)r, RequiredLevel: 1,
                Mods: r == ItemRarity.Normal ? null : [new SavedMod(PresetWorldPoe2.Mods.Mods.First(m => m.Id == "Dexterity1").Hash, [5])])] : []);
        (s.CombatRules, s.PlayerAilments) = (true, true);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.HitTypes = new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = new(hits ?? Poe2HitTypes.Physical, null) });
        (s.CombatRandom, s.ChargeRandom) = (new Random(1), new Random(1));
        s.Arrange("mana", 0.01, "on");
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.BonusPlayerStats["global_skill_gems_no_attribute_requirements"] = 1;     // the gems are asked at each use (GemUnusable)
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        return s;
    }

    // Hits large enough that a percentage is not lost in the rounding; no ignite, whose ticks Hit would take for a hit.
    static readonly (string, int)[] Big = [("ignite_chance_+%", -100), ("spell_minimum_added_fire_damage", 10_000), ("spell_maximum_added_fire_damage", 10_000)];

    static Poe2HitTypes.Hit Of(Poe2DamageType type, params (string, int)[] stats) =>
        new(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, stats.ToDictionary(x => x.Item1, x => x.Item2));

    static int Hit(InstanceSessionPoe2 s, double at)
    {
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 210, 200), at);
        s.Handle(Release, at + 0.01);
        for (double t = at; t < at + 4; t += 0.005)
        {
            s.Tick(t);
            if (s.MonsterLife(0) is var left && left != before) return before - left;
        }
        return 0;
    }

    internal static int Taken(InstanceSessionPoe2 s, int raw, double at = 1)
    {
        int before = s.PlayerLife;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(raw, raw, 1000, 7, 21391, 26777), at, 0, false);
        return before - s.PlayerLife;
    }

    // ---- Smith of Kitava ----

    [Fact]
    public void A_normal_body_armour_grants_life_strength_spirit_and_fire_resistance()
    {
        if (!Ready) return;
        var plain = World([]);
        var (life, strength, spirit) = (World([60913]), World([49340]), World([22908]));
        // 15 % on the sheet's base: the life without any other increase.
        Assert.Equal(plain.Sheet.MaximumLife * 1.15, life.Sheet.MaximumLife, 1.0);
        Assert.Equal(plain.Sheet.Strength * 1.2, strength.Sheet.Strength, 0.51);
        plain.BonusPlayerStats["base_spirit"] = 100;
        spirit.BonusPlayerStats["base_spirit"] = 100;
        Assert.Equal(plain.SpiritMaximum * 1.3, spirit.SpiritMaximum, 1.0);
        Assert.Equal(plain.PlayerResistance(Poe2DamageType.Fire, 1) + 75, World([61039]).PlayerResistance(Poe2DamageType.Fire, 1));
    }

    [Theory]
    [InlineData(ItemRarity.Magic)]
    [InlineData(ItemRarity.Rare)]
    [InlineData(null)]
    public void Another_body_armour_or_none_grants_nothing(ItemRarity? body)
    {
        if (!Ready) return;
        Assert.Equal(World([], body: body).Sheet.MaximumLife, World([60913], body: body).Sheet.MaximumLife);
        Assert.Equal(World([], body: body).PlayerResistance(Poe2DamageType.Fire, 1), World([61039], body: body).PlayerResistance(Poe2DamageType.Fire, 1));
    }

    [Fact]
    public void Leather_Bindings_regenerates_3_percent_of_life_a_second()
    {
        if (!Ready) return;
        int Regained(params int[] nodes)
        {
            var s = World(nodes);
            Taken(s, 800);
            int after = s.PlayerLife;
            for (double t = 1; t <= 3.001; t += 0.05) s.Tick(t);
            Assert.True(s.PlayerLife < s.Sheet.MaximumLife);
            return s.PlayerLife - after;
        }
        Assert.Equal(World([]).Sheet.MaximumLife * 0.03 * 2, Regained(8525) - Regained(), 4.0);
    }

    [Fact]
    public void Molten_Symbol_takes_a_quarter_of_physical_hits_as_fire()
    {
        if (!Ready) return;
        // No armour: the part taken as fire meets the fire resistance alone.
        (string, int)[] stats = [("physical_damage_reduction_rating_+%", -100), ("base_fire_damage_resistance_%", 135)];
        var s = World([9997], stats: stats);
        double resisted = s.PlayerResistance(Poe2DamageType.Fire, 1) / 100.0;
        Assert.True(resisted >= 0.5);
        Assert.Equal(400, Taken(World([], stats: stats), 400));
        Assert.Equal(400 * (0.75 + 0.25 * (1 - resisted)), Taken(s, 400), 1.0);
    }

    [Theory]
    [InlineData(64962, Poe2DamageType.Chaos, 1.0)]
    [InlineData(13772, Poe2DamageType.Fire, 0.5)]
    [InlineData(13772, Poe2DamageType.Lightning, 0.5)]
    [InlineData(13772, Poe2DamageType.Chaos, 0.0)]
    public void Armour_applies_to_the_damage_the_node_names(int node, Poe2DamageType type, double share)
    {
        if (!Ready) return;
        (string, int)[] stats = [("base_physical_damage_reduction_rating", 5_000)];
        var (with, without) = (World([node], hits: Of(type), stats: stats), World([], hits: Of(type), stats: stats));
        double reduction = Poe2CombatRules.ArmourReduction(with.PlayerArmour(1) * share, 400);
        if (share > 0) Assert.InRange(reduction, 0.1, 0.9);
        Assert.Equal(Taken(without, 400) * (1 - reduction), Taken(with, 400), 1.5);
    }

    [Theory]
    [InlineData(Poe2DamageType.Fire, "ignite_chance_+%", "ignite")]
    [InlineData(Poe2DamageType.Physical, "global_poison_on_hit", "poison")]
    [InlineData(Poe2DamageType.Physical, "global_bleed_on_hit", "bleeding")]
    public void Heatproofing_leaves_damaging_ailments_without_damage(Poe2DamageType type, string stat, string kind)
    {
        if (!Ready) return;
        int Burnt(params int[] nodes)
        {
            var s = World(nodes, hits: Of(type, (stat, 100_000)));
            Taken(s, 400);
            WornStats.Call(s, "AilmentsOnPlayer", 1.0);
            int after = s.PlayerLife;
            Assert.True(s.PlayerDots(1.1).ContainsKey(kind));
            for (double t = 1; t < 3; t += 0.05) s.Tick(t);
            return after - s.PlayerLife;
        }
        Assert.True(Burnt() > 20);
        Assert.True(Burnt(25438) <= 0);
    }

    // "+200 to Armour for each Connected Notable Passive Skill Allocated": each notable carries its 200 itself.
    [Fact]
    public void Each_notable_of_Smiths_Masterwork_adds_200_armour()
    {
        if (!Ready) return;
        double Armour(params int[] nodes) => World(nodes).PlayerArmour(1);
        double none = Armour(9988);
        Assert.Equal(World([]).PlayerArmour(1), none, 0.01);
        int[] notables = [25438, 61039, 16276, 20195, 60913, 22908, 8525, 13772, 9997, 110, 64962];
        foreach (int notable in notables) Assert.Equal(none + 200, Armour(9988, notable), 0.01);
        Assert.Equal(none + 200 * notables.Length, Armour([9988, .. notables]), 0.01);
    }

    // "Body Armour grants 60% increased Glory generation", as every one of the Smith's: a normal body armour.
    [Theory]
    [InlineData(ItemRarity.Normal, 1.6)]
    [InlineData(ItemRarity.Magic, 1.0)]
    [InlineData(null, 1.0)]
    public void Kitavan_Imprint_has_a_normal_body_armour_generate_more_glory(ItemRarity? body, double factor)
    {
        if (!Ready) return;
        double Glory(params int[] nodes)
        {
            var s = World(nodes, "Hammer of the Gods", body);
            WornStats.Call(s, "OnMonsterHeavyStunned", 0, 1.0);
            return s.GloryOf("HammerOfTheGodsPlayer");
        }
        Assert.True(Glory() > 0);
        Assert.Equal(factor, Glory(16276) / Glory(), 1e-6);
    }

    [Fact]
    public void Spiked_Plates_doubles_thorns()
    {
        if (!Ready) return;
        int Thorns(params int[] nodes)
        {
            var s = World(nodes, stats: [("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 1000)]);
            s.HitStats = true;
            int before = s.MonsterLife(0);
            WornStats.Call(s, "Retaliate", 0, 1.0);
            return before - s.MonsterLife(0);
        }
        Assert.True(Thorns() > 0);
        Assert.Equal(2.0, (double)Thorns(20195) / Thorns(), 0.01);
    }

    [Fact]
    public void Smiths_Masterwork_refuses_a_body_armour_that_is_not_normal()
    {
        if (!Ready) return;
        bool Wears(ItemRarity rarity, params int[] nodes)
        {
            var s = World(nodes, body: null);
            var type = PresetWorldPoe2.Items[Plate];
            var item = ((IEnumerable<Item?>)WornStats.Call(World([], body: rarity), "WornItems")!).First(i => i is not null);
            return (bool)WornStats.Call(s, "CanWear", item, type, Poe2Equipment.BodyArmourRow)!;
        }
        Assert.True(Wears(ItemRarity.Normal, 9988));
        Assert.True(Wears(ItemRarity.Rare));
        Assert.False(Wears(ItemRarity.Magic, 9988));
        Assert.False(Wears(ItemRarity.Rare, 9988));
    }

    // ---- Titan ----

    [Fact]
    public void Stone_Skin_gives_half_the_body_armours_armour_more()
    {
        if (!Ready) return;
        int worn = World([]).Sheet.Stats.Where(x => x.Key == Poe2CharacterStats.Armour).Sum(x => x.Value);
        Assert.True(worn > 0);
        (string, int)[] stats = [("base_physical_damage_reduction_rating", 1_000)];
        Assert.Equal(World([], stats: stats).PlayerArmour(1) + worn * 0.5, World([24807], stats: stats).PlayerArmour(1), 0.01);
    }

    [Fact]
    public void Hulking_Form_grows_small_passives_only()
    {
        if (!Ready) return;
        int Stat(string id, params int[] nodes) => World(nodes).PassiveStatBag().GetValueOrDefault(id);
        Assert.Equal(15, Stat("evasion_rating_+%", 37695));
        Assert.Equal(22, Stat("evasion_rating_+%", 37695, 30115));          // 22.5 cut
        // A Titan's own small node, a notable and a keystone keep theirs.
        Assert.Equal(20, Stat("physical_damage_reduction_rating_+%", 29323, 30115));
        var ps = PresetWorldPoe2.PassiveTree;
        foreach (int node in new[] { 24807, 18684 }) Assert.False(PresetWorldPoe2.PassiveNodes.IsSmall((ushort)node, ps));
        Assert.True(PresetWorldPoe2.PassiveNodes.IsSmall(37695, ps));
    }

    [Fact]
    public void Crushing_Impacts_heavy_stuns_a_primed_enemy_and_hits_it_25_percent_harder()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Primed(params int[] nodes)
        {
            var s = World(nodes, "Ice Nova", stats: Big);          // one hit; a Fireball's burst would already meet the stun
            Hit(s, 1);
            WornStats.Call(s, "PoiseOf", 0);
            var poise = ((StunPoe2.Poise[])typeof(InstanceSessionPoe2).GetField("_monsterPoise", System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[0];
            poise.Buildup = (double)WornStats.Call(s, "MonsterStunThreshold", 0)! * 0.5;   // a normal monster is primed from 40 %
            return s;
        }
        var (with, without) = (Primed(59372), Primed());
        Assert.True(with.MonsterPrimedForStun(0) && without.MonsterPrimedForStun(0));
        int first = Hit(with, 6);
        Assert.Equal(first, Hit(without, 6));                                 // not yet heavy stunned
        double hitAt = 6;
        while (hitAt < 10 && !with.MonsterHeavyStunned(0, hitAt)) hitAt += 0.01;
        Assert.True(with.MonsterHeavyStunned(0, hitAt));
        Assert.False(without.MonsterHeavyStunned(0, hitAt));
        // The same hit on a monster that is heavy stunned.
        int Stunned(params int[] nodes)
        {
            var s = World(nodes, stats: Big);
            WornStats.Call(s, "PoiseOf", 0);
            var poise = ((StunPoe2.Poise[])typeof(InstanceSessionPoe2).GetField("_monsterPoise", System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[0];
            (poise.Heavy, poise.StunnedUntil) = (true, 100);
            return Hit(s, 1);
        }
        Assert.Equal(1.25, (double)Stunned(59372) / Stunned(), 0.001);
    }

    // ---- Assassin ----

    [Theory]
    [InlineData(MonsterRarity.Unique, 1.15)]
    [InlineData(MonsterRarity.Rare, 1.15)]
    [InlineData(MonsterRarity.Magic, 1.0)]
    public void Reapers_Touch_deals_15_percent_more_to_rare_and_unique_enemies(MonsterRarity rarity, double more)
    {
        if (!Ready) return;
        Assert.Equal(more, (double)Hit(World([12799], rarity: rarity, stats: Big), 1) / Hit(World([], rarity: rarity, stats: Big), 1), 0.001);
    }

    // ---- what contributes to which ailment ----

    static (string, int)[] Added(string type, params (string, int)[] more) =>
        [($"spell_minimum_added_{type}_damage", 10_000), ($"spell_maximum_added_{type}_damage", 10_000), .. more];

    [Fact]
    public void Shaper_of_Storms_and_of_Winter_let_all_damage_shock_and_chill()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Burnt(params int[] nodes)
        {
            var s = World(nodes, stats: Added("fire", ("shock_chance_+%", 100_000)));
            Assert.True(Hit(s, 1) > 0);
            return s;
        }
        var (none, storms, winter) = (Burnt(), Burnt(39640), Burnt(18849));
        Assert.Equal((1.0, 0.0), (none.MonsterShockFactor(0, 1.6), none.MonsterChillSlow(0, 1.6)));
        // Client 1.0.1 gave Shaper of Storms the other's stat too and took Shaper of Winter out of the tree.
        Assert.Equal((true, Protocol.Poe2Build.Is101), (storms.MonsterShockFactor(0, 1.6) > 1, storms.MonsterChillSlow(0, 1.6) > 0));
        Assert.Equal((1.0, true), (winter.MonsterShockFactor(0, 1.6), winter.MonsterChillSlow(0, 1.6) > 0));
    }

    [Theory]
    [InlineData(53592, "chaos", true, false, false)]     // Weaving Lightning
    [InlineData(48096, "chaos", false, true, false)]     // Weaving Cold
    [InlineData(63530, "chaos", false, false, true)]     // Weaving Fire
    [InlineData(null, "chaos", false, false, false)]
    public void Chayulas_weaving_lets_chaos_damage_contribute(int? node, string type, bool shocks, bool freezes, bool ignites)
    {
        if (!Ready) return;
        // Bone Cage: physical, so that nothing but the added chaos can do it.
        var s = World(node is int n ? [n] : [], "Bone Cage", stats: Added(type, ("shock_chance_+%", 100_000), ("ignite_chance_+%", 100_000)));
        Assert.True(Hit(s, 1) > 5_000);
        bool frozen = false, shocked = false, ignited = false;
        for (double t = 1; t < 3; t += 0.05)
        {
            s.Tick(t);
            frozen |= s.IsMonsterFrozen(0, t);
            shocked |= s.MonsterShockFactor(0, t) > 1;
            ignited |= s.MonsterDots(0).Any(d => d.Key == "ignite");
        }
        Assert.Equal((shocks, freezes, ignites), (shocked, frozen, ignited));
    }

    // One hit of `amount` damage of one type and what it leaves: the bleeding and the ignite a second, how often it shocks in 400
    // hits, and how much of the freeze it builds up.
    static (double Bleeds, double Burns, int Shocks, double Freeze) Leaves(Poe2DamageType type, int amount, int? node)
    {
        var s = World(node is int n ? [n] : [], "Bone Cage", stats: [("base_chance_to_inflict_bleeding_%", 100), ("ignite_chance_+%", 1_000_000)]);
        s.StunBar = false;
        s.Tick(0.9);
        double bleeds = 0, burns = 0, freeze = 0;
        int shocks = 0;
        for (int k = 0; k < 400; k++)
        {
            double at = 1 + k * 20;       // the ailments of the hit before are over
            Assert.Equal(1, s.MonsterShockFactor(0, at));
            WornStats.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0,
                new List<(Poe2DamageType, int)> { (type, amount) }, at, false);
            if (k == 0)
            {
                bleeds = s.MonsterDots(0).Where(d => d.Key == "bleeding").Sum(d => d.PerSecond);
                burns = s.MonsterDots(0).Where(d => d.Key == "ignite").Sum(d => d.PerSecond);
                freeze = s.MonsterFreezeBuildup(0);
            }
            if (s.MonsterShockFactor(0, at) > 1) shocks++;
        }
        return (bleeds, burns, shocks, freeze);
    }

    // active_skill_hit_damage_freeze_multiplier_+%_final: the skill's own factor on the freeze its hit builds up.
    [Fact]
    public void A_skills_own_freeze_factor_counts_once()
    {
        if (!Ready) return;
        const int more = 100;       // Ice Nova's
        double PerDamage(string name, bool own)
        {
            var s = World([], name, stats: [("spell_minimum_added_cold_damage", 100), ("spell_maximum_added_cold_damage", 100)]);
            s.StunBar = false;
            int dealt = Hit(s, 1);
            Assert.True(dealt > 100, $"{name} {dealt}");
            Assert.Equal(own ? more : 0, ((Dictionary<string, int>)WornStats.Call(s, "SkillStatBag", First)!).GetValueOrDefault("active_skill_hit_damage_freeze_multiplier_+%_final"));
            return s.MonsterFreezeBuildup(0) / dealt;
        }
        double plain = PerDamage("Comet", false);
        Assert.True(plain > 0);
        Assert.Equal(1 + more / 100.0, PerDamage("Ice Nova", true) / plain, 0.02);
    }

    [Theory]
    [InlineData(63530, Poe2DamageType.Chaos, Poe2DamageType.Fire)]           // Weaving Fire
    [InlineData(48096, Poe2DamageType.Chaos, Poe2DamageType.Cold)]           // Weaving Cold
    [InlineData(53592, Poe2DamageType.Chaos, Poe2DamageType.Lightning)]      // Weaving Lightning
    [InlineData(62804, Poe2DamageType.Fire, Poe2DamageType.Physical)]        // Wildwood Persistence
    [InlineData(62804, Poe2DamageType.Cold, Poe2DamageType.Physical)]
    [InlineData(62804, Poe2DamageType.Lightning, Poe2DamageType.Physical)]
    public void Damage_that_also_contributes_counts_as_much_as_the_ailments_own(int node, Poe2DamageType type, Poe2DamageType own)
    {
        if (!Ready) return;
        // A freeze is not reached at a third of the threshold, and a shock is half a chance at twice it.
        int amount = (int)(World([], "Bone Cage").MonsterAilmentThreshold(0) * (own == Poe2DamageType.Lightning ? 2 : 0.33));
        Assert.True(amount > 100, $"{amount}");
        double Of((double Bleeds, double Burns, int Shocks, double Freeze) l) =>
            own switch { Poe2DamageType.Fire => l.Burns, Poe2DamageType.Cold => l.Freeze, Poe2DamageType.Lightning => l.Shocks, _ => l.Bleeds };
        double asOwn = Of(Leaves(own, amount, null)), with = Of(Leaves(type, amount, node)), without = Of(Leaves(type, amount, null));
        Assert.True(asOwn > 0);
        if (own == Poe2DamageType.Lightning) Assert.InRange(asOwn, 20, 380);
        Assert.Equal(0, without);
        Assert.Equal(1, with / asOwn, 0.0001);
    }

    [Fact]
    public void Strike_Twice_holds_two_shocks_each_a_quarter_weaker()
    {
        if (!Ready) return;
        double[] Shocks(params int[] nodes)      // one hit a use
        {
            var s = World(nodes, "Ice Nova", stats: Added("lightning", ("shock_chance_+%", 100_000), ("ignite_chance_+%", -100)));
            Assert.True(Hit(s, 1) > 0);
            double one = s.MonsterShockFactor(0, 2) - 1;
            Hit(s, 2);
            for (double t = 3; t < 3.5; t += 0.01) s.Tick(t);
            return [one, s.MonsterShockFactor(0, 3.5) - 1];
        }
        Assert.Equal([0.2, 0.2], Shocks().Select(x => Math.Round(x, 4)));
        Assert.Equal([0.15, 0.3], Shocks(2857).Select(x => Math.Round(x, 4)));
    }

    [Fact]
    public void Overwhelming_Toxicity_doubles_the_poisons_and_halves_their_time()
    {
        if (!Ready) return;
        (int Count, double Lasts) Poisoned(params int[] nodes)
        {
            var s = World(nodes, stats: Added("physical", ("base_chance_to_poison_on_hit_%", 100), ("ignite_chance_+%", -100), ("base_poison_duration_+%", 400)));
            double at = 1, lasts = 0;
            for (int k = 0; k < 4; k++)
            {
                Hit(s, at);
                for (double t = at; t < at + 1; t += 0.01)
                {
                    s.Tick(t);
                    if (lasts == 0 && s.MonsterDots(0).FirstOrDefault(d => d.Key.StartsWith("poison")) is { Key: not null } d) lasts = d.Until - t;
                }
                at += 1;
            }
            return (s.MonsterDots(0).Count(d => d.Key.StartsWith("poison") && d.Until > at), lasts);
        }
        var (without, with) = (Poisoned(), Poisoned(29074));
        Assert.Equal((1, 2), (without.Count, with.Count));
        Assert.Equal(0.5, with.Lasts / without.Lasts, 0.02);
    }

    [Fact]
    public void Wildwood_Persistence_lets_elemental_damage_bleed()
    {
        if (!Ready) return;
        double Bleeds(params int[] nodes)
        {
            var s = World(nodes, stats: Added("fire", ("base_chance_to_inflict_bleeding_%", 100)));
            Assert.True(Hit(s, 1) > 0);
            return s.MonsterDots(0).Where(d => d.Key == "bleeding").Sum(d => d.PerSecond);
        }
        Assert.Equal(0, Bleeds());
        Assert.True(Bleeds(62804) > 100);
    }

    // ---- curses ----

    static void Curse(InstanceSessionPoe2 s, uint skill, double at, int x = 210)
    {
        s.Handle(PresetWorldPoe2.UseAt(skill, x - 200, 0), at);     // from the player at 200
        s.Handle(Release, at + 0.01);
        for (double t = at; t < at + 4; t += 0.02) s.Tick(t);
    }

    [Fact]
    public void Incessant_Cacophony_allows_another_curse_and_none_ends()
    {
        if (!Ready) return;
        int[] Counts(params int[] nodes)
        {
            var s = World(nodes, "Enfeeble", gem2: "Temporal Chains");
            Curse(s, First, 1);
            Curse(s, InstanceGemsPoe2.GemSkillId(1), 5);
            int both = s.CurseCount(0);
            for (double t = 9; t < 200; t += 0.5) s.Tick(t);
            return [both, s.CurseCount(0)];
        }
        Assert.Equal([1, 0], Counts());
        Assert.Equal([2, 2], Counts(59));
    }

    [Fact]
    public void Eternal_Agonys_pin_shows_the_curse_as_strong_as_it_was()
    {
        if (!Ready) return;
        var s = World([2967], "Enfeeble");
        var sent = s.Handle(PresetWorldPoe2.UseAt(First, 10, 0), 1).Concat(s.Handle(Release, 1.01)).ToList();
        for (double t = 1.02; t < 5; t += 0.02) sent.AddRange(s.Tick(t));
        int cast = Assert.Single(SpiritKitPoe2.ShownValues(s, sent, "curse_enfeeble"));
        Assert.True(cast < 0, $"{cast}");
        double until = s.MonsterCursedUntil(0, 5);

        var pinned = (List<byte[]>)WornStats.Call(s, "HoldCurses", 0, 3.0, 5.0)!;

        Assert.Equal(until + 3, s.MonsterCursedUntil(0, 5), 6);
        Assert.Equal([cast], SpiritKitPoe2.ShownValues(s, pinned, "curse_enfeeble"));
    }

    [Theory]
    [InlineData(46793)]      // 5 % increased damage
    [InlineData(44242)]      // 5 % increased armour, evasion and energy shield
    [InlineData(5375)]       // 5 % increased cost efficiency
    public void Travellers_Wisdom_offers_three_more_choices_to_attribute_nodes(int choice)
    {
        if (!Ready) return;
        // The attribute node nearest to the Warrior's start.
        const ushort strength = 26297;
        var (tree, table) = (PresetWorldPoe2.PassiveTree, PresetWorldPoe2.PassiveNodes);
        ushort root = tree.ClassRoots(Poe2Classes.Of(CharacterClass.Warrior).Index).First();
        var way = Enumerable.Range(1, ushort.MaxValue).Select(n => (ushort)n)
            .Where(n => tree.Find(n) is { Ascendancy: null } && table.Find(n) is { Attribute: true })
            .Select(n => { try { return AscendancyTreePoe2Tests.Way(root, n); } catch (KeyNotFoundException) { return null; } }).OfType<List<ushort>>()
            .Where(w => w[..^1].All(n => table.Find(n) is { Choices: null })).MinBy(w => w.Count)!;
        ushort attribute = way[^1];
        double Worth(bool chosen, params int[] nodes)
        {
            var s = World([.. nodes, .. way[..^1].Select(n => Poe2Passives.Encode(n, 0)), Poe2Passives.Encode(attribute, strength)], level: 20, stats: Big);
            var log = new List<string>();
            s.PassiveLog = log.Add;
            if (chosen) s.Handle(new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(attribute).U8(0).U16((ushort)choice).U8(0).ToArray(), 0.5);
            Assert.True((chosen && nodes.Length > 0) == s.Passives.Contains(Poe2Passives.Encode(attribute, (ushort)choice)), string.Join("; ", log));
            if (choice == 44242) return s.PlayerArmour(1);
            if (choice == 46793) return Hit(s, 1);
            s.Arrange("mana", 0.6, "off");
            s.BonusPlayerStats["mana_regeneration_rate_+%"] = -100;
            int before = s.PlayerMana;
            Hit(s, 1);
            return before - s.PlayerMana;
        }
        double plain = Worth(false, 46454);
        Assert.True(plain > 40, $"{plain}");
        Assert.Equal(plain, Worth(true));                    // refused without the node
        Assert.Equal(choice == 5375 ? 1 / 1.05 : 1.05, Worth(true, 46454) / plain, 0.012);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Curse_nodes_strengthen_and_widen_a_curse()
    {
        if (!Ready) return;
        double Enfeebled(params int[] nodes)
        {
            var s = World(nodes, "Enfeeble");
            Curse(s, First, 1);
            return 1 - s.MonsterDamageMore(0, 5);
        }
        double plain = Enfeebled();
        Assert.True(plain > 0.05);
        Assert.Equal(Math.Round(plain * 106), Enfeebled(30071) * 100, 0.001);     // the curse's value stays a whole number
        // Vulnerability's is in the hundreds, so its six percent show.
        int Vulnerable(params int[] nodes)
        {
            var s = World(nodes, "Vulnerability", level: 20);
            Curse(s, First, 1);
            return s.CursedArmour(0, 5);
        }
        int armour = Vulnerable();
        Assert.True(armour > 100, $"{armour}");
        Assert.Equal((int)Math.Round(armour * 1.06, MidpointRounding.AwayFromZero), Vulnerable(30071));
        int Reach(params int[] nodes) => Enumerable.Range(0, 60).Last(d =>
        {
            var s = World(nodes, "Enfeeble");
            Curse(s, First, 1, 210 - d);
            return s.CurseCount(0) > 0;
        });
        int near = Reach(), far = Reach(8611, 62797), one = Reach(8611);
        Assert.True(far > one && one > near, $"{near} {one} {far}");
        // The reach in play is in whole cells; the curse's own radius has the root of 15 and of 30 % more area,
        // cut to a whole percent as the client has it (0x142738790): 1.0724 is 1.07, 1.1402 is 1.14.
        double Radius(params int[] nodes)
        {
            var s = World(nodes, "Enfeeble");
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 210, 200), 1);
            s.Handle(Release, 1.01);
            for (double t = 1.01; t < 4; t += 0.01)
            {
                s.Tick(t);
                if (s.PendingCurseRadius is double r) return r - InstanceSessionPoe2.AreaSlack;
            }
            return 0;
        }
        // The radius itself is cut to a whole unit (0x142738930).
        double units = Radius() / InstanceSessionPoe2.AreaCells(1);
        Assert.Equal(Math.Round(units), units, 1e-6);
        Assert.Equal(Math.Floor(units * 1.07 + 1e-6), Radius(8611) / InstanceSessionPoe2.AreaCells(1), 1e-6);
        Assert.Equal(Math.Floor(units * 1.07 + 1e-6), Radius(62797) / InstanceSessionPoe2.AreaCells(1), 1e-6);
        Assert.Equal(Math.Floor(units * 1.14 + 1e-6), Radius(8611, 62797) / InstanceSessionPoe2.AreaCells(1), 1e-6);
    }

    [Fact]
    public void Whispers_of_the_Flesh_reserves_15_percent_of_a_cursed_enemys_life()
    {
        if (!Ready) return;
        int Left(int before, params int[] nodes)
        {
            var s = World(nodes, "Enfeeble");
            WornStats.SetMonsterLife(s, 0, before);
            Curse(s, First, 1);
            Assert.Equal(1, s.CurseCount(0));
            return s.MonsterLife(0);
        }
        Assert.Equal(Life, Left(Life));
        Assert.Equal(Life * 0.85, Left(Life, 27667), 1.0);
        Assert.Equal(Life / 2, Left(Life / 2, 27667));          // already below: "at least"
    }

    [Fact]
    public void Answered_Call_allows_one_totem_more()
    {
        if (!Ready) return;
        int Totems(params int[] nodes)
        {
            var s = World(nodes, "Shockwave Totem");
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            s.Arrange("wear", 0.5, "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1");
            for (int i = 0; i < 4; i++) WornStats.Call(s, "PlaceTotem", First, (205 + i, 200), 1.0 + i);
            return s.MinionIds.Count;
        }
        Assert.Equal((1, 2), (Totems(), Totems(39411)));
    }

    // ---- worn armour ----

    [Fact]
    public void Crimson_Power_adds_the_body_armours_energy_shield_to_life()
    {
        if (!Ready) return;
        InstanceSessionPoe2 In(params int[] nodes)
        {
            var s = World(nodes, body: null);
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            s.Arrange("wear", 0.5, "Metadata/Items/Armours/BodyArmours/FourBodyInt9");
            return s;
        }
        var plain = In();
        Assert.True(plain.Sheet.MaximumEnergyShield > 0);
        Assert.Equal(plain.Sheet.MaximumLife + plain.Sheet.MaximumEnergyShield, In(31223).Sheet.MaximumLife, 1.0);
        Assert.Equal(World([], body: null).Sheet.MaximumLife, World([31223], body: null).Sheet.MaximumLife);
    }

    [Fact]
    public void Stalking_Panther_doubles_the_gloves_evasion_and_halves_the_body_armours()
    {
        if (!Ready) return;
        double Evasion(string? item, params int[] nodes)
        {
            var s = World(nodes, body: null);
            if (item is not null) s.Arrange("wear", 0.5, item);
            return s.PlayerEvasion(1);
        }
        const string Gloves = "Metadata/Items/Armours/Gloves/FourGlovesDex1", Vest = "Metadata/Items/Armours/BodyArmours/FourBodyDex1";
        double bare = Evasion(null), gloves = Evasion(Gloves) - bare, vest = Evasion(Vest) - bare;
        Assert.True(gloves > 0 && vest > 0);
        Assert.Equal(bare, Evasion(null, 63254));
        Assert.Equal(gloves * 2, Evasion(Gloves, 63254) - bare, 0.01);
        Assert.Equal(Math.Floor(vest / 2), Evasion(Vest, 63254) - bare, 0.01);
    }

    // ---- the damage taken, recovery, block and leech ----

    const string Robe = "Metadata/Items/Armours/BodyArmours/FourBodyInt9";

    static void Pools(InstanceSessionPoe2 s, int? life = null, int? mana = null, int? shield = null)
    {
        void Set(string field, int value) => WornStats.Set(s, field, value);
        if (life is { } l) Set("_playerLife", l);
        if (mana is { } m) Set("_playerMana", m);
        if (shield is { } e) Set("_playerEnergyShield", e);
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.05) s.Tick(t); }

    // In a robe with its energy shield, unless a scene wants none.
    static InstanceSessionPoe2 Robed(int[] nodes, Poe2HitTypes.Hit? hits = null, params (string, int)[] stats)
    {
        var s = World(nodes, body: null, hits: hits, stats: stats);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.Arrange("wear", 0.5, Robe);
        s.Arrange("heal", 0.6);
        return s;
    }

    [Theory]
    [InlineData(18348, Poe2DamageType.Physical, 0.85)]
    [InlineData(18348, Poe2DamageType.Cold, 0.8)]
    [InlineData(18348, Poe2DamageType.Lightning, 0.8)]
    public void Damage_taken_as_fire_meets_fire_resistance(int node, Poe2DamageType type, double ratio)
    {
        if (!Ready) return;
        // Fire resistance far over its cap of 75 %: a quarter of the fire share is left.
        InstanceSessionPoe2 Of(int[] nodes) => World(nodes, body: null, hits: AscendanciesPoe2Tests.Of(type), stats: ("base_fire_damage_resistance_%", 300));
        double share = 1 - ratio;
        Assert.Equal(ratio + share * 0.25 / Rest(type), (double)Taken(Of([node]), 1000) / Taken(Of([]), 1000), 0.01);
        double Rest(Poe2DamageType t) => Taken(Of([]), 1000) / 1000.0;
    }

    [Fact]
    public void Chayulas_Gift_doubles_chaos_resistance_and_raises_its_maximum()
    {
        if (!Ready) return;
        int Chaos(int[] nodes, int own) => World(nodes, stats: ("base_chaos_damage_resistance_%", own)).PlayerResistance(Poe2DamageType.Chaos, 1);
        Assert.Equal((20, 40), (Chaos([], 20), Chaos([59759], 20)));
        Assert.Equal((75, 85), (Chaos([], 200), Chaos([59759], 200)));
        // A fifth of physical damage as chaos, with 85 % chaos resistance.
        InstanceSessionPoe2 Of(int[] nodes) => World(nodes, body: null, stats: ("base_chaos_damage_resistance_%", 200));
        Assert.Equal(0.8 + 0.2 * 0.15, (double)Taken(Of([59759]), 1000) / Taken(Of([]), 1000), 0.01);
    }

    [Fact]
    public void Coal_Stoker_and_Forged_in_Flame_give_fire_resistance_to_the_other_elements()
    {
        if (!Ready) return;
        (int, int, int) All(int[] nodes, params (string, int)[] stats) => World(nodes, stats: stats) is var s
            ? (s.PlayerResistance(Poe2DamageType.Fire, 1), s.PlayerResistance(Poe2DamageType.Cold, 1), s.PlayerResistance(Poe2DamageType.Lightning, 1)) : default;
        var (fire, cold, lightning) = All([], ("base_fire_damage_resistance_%", 40));
        Assert.Equal((fire, cold + 20, lightning + 20), All([57959], ("base_fire_damage_resistance_%", 40)));
        (string, int)[] maximum = [("base_maximum_fire_damage_resistance_%", 5), ("base_resist_all_elements_%", 300)];
        Assert.Equal((80, 75, 75), All([], maximum));
        Assert.Equal((80, 80, 80), All([48537], maximum));
        // And in a hit: what is left of cold damage falls with the resistance.
        double Cold(int[] nodes, params (string, int)[] stats) => Taken(World(nodes, body: null, hits: Of(Poe2DamageType.Cold), stats: stats), 1000);
        Assert.Equal((80.0 - cold) / (100 - cold), Cold([57959], ("base_fire_damage_resistance_%", 40)) / Cold([], ("base_fire_damage_resistance_%", 40)), 0.01);
        Assert.Equal(20 / 25.0, Cold([48537], maximum) / Cold([], maximum), 0.01);
    }

    [Fact]
    public void Phased_Form_takes_30_percent_less_and_30_percent_of_it_four_seconds_later()
    {
        if (!Ready) return;
        var s = World([28153], body: null);
        int plain = Taken(World([], body: null), 600), first = Taken(s, 600);
        Assert.Equal(0.7, (double)first / plain, 0.01);
        int left = s.PlayerLife;
        Run(s, 1, 4.9);
        Assert.Equal(left, s.PlayerLife);
        Run(s, 4.9, 5.2);
        Assert.Equal(first * 0.3, left - s.PlayerLife, 1.0);
    }

    [Fact]
    public void Grasping_Wounds_loses_a_quarter_of_the_life_over_four_seconds()
    {
        if (!Ready) return;
        var s = World([56162], body: null);
        int plain = Taken(World([], body: null), 600), first = Taken(s, 600), left = s.PlayerLife;
        Assert.Equal(0.75, (double)first / plain, 0.01);
        Run(s, 1, 3);
        Assert.Equal((plain - first) / 2.0, left - s.PlayerLife, 5.0);
        Run(s, 3, 8);
        Assert.Equal(plain - first, left - s.PlayerLife, 1.0);
    }

    [Fact]
    public void Soulless_Form_regenerates_mana_from_life_and_lets_a_tenth_past_the_shield()
    {
        if (!Ready) return;
        double Gained(int[] nodes)
        {
            var s = World(nodes, body: null);
            Pools(s, mana: 0);
            s.Tick(1);
            int from = s.PlayerMana;
            Run(s, 1, 3.001);
            return (s.PlayerMana - from) / 2.0;
        }
        var sheet = World([], body: null).Sheet;
        Assert.Equal(sheet.MaximumMana * 0.04, Gained([]), 2.0);
        Assert.Equal(sheet.MaximumLife * 0.06, Gained([33570]), 2.0);
        var (plain, form) = (Robed([]), Robed([33570]));
        Assert.Equal((0, 5), (Taken(plain, 50), Taken(form, 50)));
        Assert.Equal((50, 45), (plain.Sheet.MaximumEnergyShield - plain.PlayerEnergyShield, form.Sheet.MaximumEnergyShield - form.PlayerEnergyShield));
    }

    [Fact]
    public void Varashtas_Intuition_takes_elemental_damage_from_mana()
    {
        if (!Ready) return;
        (int Life, int Mana) Lost(int[] nodes, Poe2DamageType type)
        {
            var s = World(nodes, body: null, hits: Of(type));
            int life = Taken(s, 100);
            return (life, s.Sheet.MaximumMana - s.PlayerMana);
        }
        var (fire, _) = Lost([], Poe2DamageType.Fire);
        Assert.Equal((0, fire), Lost([2810], Poe2DamageType.Fire));
        // An ignite too, but no bleeding.
        (int Life, int Mana) Over(int[] nodes, string kind, string buff)
        {
            var s = World(nodes, body: null);
            WornStats.Call(s, "AddPlayerDot", kind, 40.0, 2.0, false, buff, 1.0);
            Run(s, 1, 2);
            return (s.Sheet.MaximumLife - s.PlayerLife, s.Sheet.MaximumMana - s.PlayerMana);
        }
        Assert.True(Over([], "ignite", "ignited").Life > 20);
        Assert.Equal(0, Over([2810], "ignite", "ignited").Life);
        Assert.True(Over([2810], "ignite", "ignited").Mana > 0);
        Assert.Equal(0, Over([2810], "soulrend_cold", "soulrend_cold").Life);
        Assert.True(Over([2810], "soulrend_chaos", "soulrend_chaos").Life > 20);
        Assert.True(Over([2810], "bleeding", "bleeding").Life > 20);
        var (physical, _) = Lost([], Poe2DamageType.Physical);
        Assert.Equal((physical, 0), Lost([2810], Poe2DamageType.Physical));
    }

    [Fact]
    public void Harmony_Within_takes_a_hit_from_the_larger_mana()
    {
        if (!Ready) return;
        (int, int) Lost(int[] nodes, int life, int mana)
        {
            var s = World(nodes, body: null);
            Pools(s, life: life, mana: mana);
            return (Taken(s, 50), mana - s.PlayerMana);
        }
        var (plain, _) = Lost([], 150, 200);
        Assert.Equal((0, plain), Lost([30904], 150, 200));
        Assert.Equal((plain, 0), Lost([30904], 200, 150));
        Assert.Equal(World([]).Sheet.MaximumMana * 0.85, World([30904]).Sheet.MaximumMana, 1.0);
        Assert.Equal(World([]).Sheet.MaximumLife * 0.85, World([30904]).Sheet.MaximumLife, 1.0);
    }

    [Fact]
    public void The_Fourth_Teaching_recharges_a_second_sooner_and_faster_when_low()
    {
        if (!Ready) return;
        // When the first point comes back after a loss, and what a second of the recharge gives.
        (double Delay, int Gain) Recharge(int[] nodes, double share)
        {
            var s = Robed(nodes);
            int maximum = s.Sheet.MaximumEnergyShield;
            Pools(s, shield: (int)(maximum * share) + 10);
            Taken(s, 10);
            int low = s.PlayerEnergyShield;
            double t = 1;
            while (s.PlayerEnergyShield <= low && t < 20) s.Tick(t += 0.01);
            double from = t;
            low = s.PlayerEnergyShield;
            while (t < from + 0.5) s.Tick(t += 0.01);
            return (from - 1, s.PlayerEnergyShield - low);
        }
        var (low, plainLow) = (Recharge([46091], 0.1), Recharge([], 0.1));
        Assert.Equal(1, plainLow.Delay - low.Delay, 0.15);
        Assert.Equal(1.4, (double)low.Gain / plainLow.Gain, 0.15);
        Assert.Equal(1.0, (double)Recharge([46091], 0.5).Gain / Recharge([], 0.5).Gain, 0.1);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Renlys_Training_and_Turtle_Charm_change_the_block()
    {
        if (!Ready) return;
        const string shield = "Metadata/Items/Armours/Shields/FourShieldStr1";
        InstanceSessionPoe2 Held(int[] nodes, params (string, int)[] stats)
        {
            var s = World(nodes, body: null, stats: stats);
            Assert.True(s.Arrange("wear", 0.5, shield).Result.Ok);
            return s;
        }
        int own = Held([]).PlayerBlockChance(1);
        Assert.InRange(own, 1, 34);
        Assert.Equal(35, Held([23005]).PlayerBlockChance(1));
        Assert.Equal((50, 75), (Held([], ("block_chance_+%", 1000)).PlayerBlockChance(1), Held([52068], ("block_chance_+%", 1000)).PlayerBlockChance(1)));
        // And in 3000 hits; some are evaded, with a shield or without.
        double Missed(InstanceSessionPoe2 s)
        {
            int none = 0;
            for (int k = 0; k < 3000; k++)
            {
                Pools(s, life: s.Sheet.MaximumLife);
                WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(60, 60, 1000, 7, 21391, 26777), 1.0, 0, true);
                if (s.PlayerLife == s.Sheet.MaximumLife) none++;
            }
            return none / 3000.0;
        }
        double evaded = Missed(World([], body: null));
        double Blocked(int[] nodes) => 100 * (1 - (1 - Missed(Held(nodes))) / (1 - evaded));
        Assert.Equal(own, Blocked([]), 4.0);
        Assert.Equal(35, Blocked([23005]), 4.0);
        // Every hit that is blocked still takes 15 %.
        int Least(int[] nodes) => Enumerable.Range(0, 40).Min(k =>
        {
            var s = Held(nodes, ("block_chance_+%", 1000));
            s.CombatRandom = new Random(k);
            int before = s.PlayerLife;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(400, 400, 1000, 7, 21391, 26777), 1.0, 0, true);
            return before - s.PlayerLife;
        });
        int whole = Taken(Held([]), 60);
        Assert.Equal(0, Least([]));
        Assert.Equal(whole, Least([52068]), 6.0);
    }

    [Fact]
    public void The_Lesser_Harm_makes_enemy_damage_unlucky()
    {
        if (!Ready) return;
        double Mean(int[] nodes)
        {
            var s = World(nodes, body: null);
            double sum = 0;
            for (int k = 0; k < 2000; k++)
            {
                Pools(s, life: s.Sheet.MaximumLife);
                int before = s.PlayerLife;
                WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(0, 300, 1000, 7, 21391, 26777), 1.0, 0, false);
                sum += before - s.PlayerLife;
            }
            return sum / 2000;
        }
        Assert.Equal(2.0 / 3, Mean([34313]) / Mean([]), 0.04);       // the mean of the lower of two rolls is a third of the range
    }

    [Fact]
    public void Vitality_Siphon_leeches_a_fifth_of_spell_damage()
    {
        if (!Ready) return;
        (int Damage, double Life) Leeched(int[] nodes)
        {
            var s = World(nodes, "Ice Nova", body: null, stats: [("spell_minimum_added_cold_damage", 100), ("spell_maximum_added_cold_damage", 100)]);   // one hit
            Pools(s, life: 1);
            int damage = Hit(s, 1);
            return (damage, s.LeechLeft.Life);
        }
        Assert.Equal(0, Leeched([]).Life);
        var (dealt, life) = Leeched([23416]);
        Assert.True(dealt > 50);
        Assert.Equal(dealt * 0.2, life, dealt * 0.01 + 0.5);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Critical_weakness_makes_spells_critical_too_but_not_with_Resolute_Technique()
    {
        if (!Ready) return;
        int Critical(int stacks, params int[] nodes)
        {
            int n = 0;
            Parallel.For(0, 300, new ParallelOptions { MaxDegreeOfParallelism = 8 }, seed =>
            {
                var s = World(nodes);
                WornStats.Call(s, "WeakenToCriticals", 0, stacks, 0u, 0.5, 8.0);
                s.CombatRandom = new Random(seed);
                Hit(s, 1);
                if (s.LastSpellCritical) Interlocked.Increment(ref n);
            });
            return n;
        }
        Assert.Equal(0, Critical(0));
        Assert.InRange(Critical(10), 15, 48);       // one hit in ten
        Assert.Equal(0, Critical(10, 44017));
    }
}
