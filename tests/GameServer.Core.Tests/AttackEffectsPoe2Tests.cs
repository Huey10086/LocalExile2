using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>What an attack gem's hit does beyond its damage (InstanceSessionPoe2.AttackEffects.cs): ailments of its damage
/// types, poison and bleeding, the stat sets that follow it, and every player skill gem used once.</summary>
public class AttackEffectsPoe2Tests(ITestOutputHelper output)
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
    static readonly uint GemId = InstanceGemsPoe2.FirstGemSkillId;
    const string ToCold = "active_skill_base_physical_damage_%_to_convert_to_cold";

    static Poe2Items.ItemType Weapon(int wieldable, int range) =>
        new($"Metadata/Items/Weapons/Test{wieldable}", 1, "Test", 1, 2, 3, 1, 1, [], Weapon: new(100, 100, 800, range, 500), Wieldable: wieldable);

    static readonly Poe2Items.ItemType Bow = Weapon(Poe2Items.BowWieldable, 120), Club = Weapon(5, 13);

    static Poe2Gems.StatSet Set(string id, string[] flags, params (string Stat, int Value)[] stats) =>
        new(id, flags, stats.ToDictionary(s => s.Stat, s => s.Value));

    static Poe2Gems.Gem Gem(string id, string[] types, Poe2Gems.Hit hit, params Poe2Gems.StatSet[] sets)
    {
        var levels = sets.Select((_, k) => new Poe2Gems.LevelSet(k, new Dictionary<string, int>(), new Dictionary<string, (int, int)>(),
            new Dictionary<string, int>(), k == 0 ? hit.Multiplier : 0)).ToList();
        return new($"Metadata/Items/Gems/{id}", 700, id, 700, 700, 700, 1, Poe2Gems.SkillKind, 1, 100, 0, 0,
            new Poe2Gems.Effect(700, id, 700, id, id, Types: types, Sets: sets),
            [new Poe2Gems.Level(1, 1, [1], new Poe2Gems.Combat(0, 0, [hit], Sets: levels))], SkillTypes: types);
    }

    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, int life, params (int X, int Y)[] monsters) =>
        InWorld(weapon, gem, null, life, monsters);

    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, Dictionary<string, int>? supportStats,
        int life, params (int X, int Y)[] monsters) =>
        InWorld(weapon, gem, supportStats, [.. monsters.Select(z => Zombie(life, z.X, z.Y))]);

    static Poe2Monster Zombie(int life, int x, int y) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
        new MonsterObjectPoe2(x, y, (uint)life, MonsterObjectPoe2.BaseComponents));

    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, Dictionary<string, int>? supportStats,
        IReadOnlyList<Poe2Monster> monsters, params (string Id, uint Key, int Value)[] passive) =>
        InWorld(weapon, gem, supportStats, monsters, inHand: false, passive);

    // inHand: the weapon is the session's too, so that skill records built again keep it.
    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, Dictionary<string, int>? supportStats,
        IReadOnlyList<Poe2Monster> monsters, bool inHand, params (string Id, uint Key, int Value)[] passive) =>
        InWorld(weapon, gem, supportStats, monsters, inHand, two: false, passive);

    // two: a second one of the weapon is in the off hand.
    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, Dictionary<string, int>? supportStats,
        IReadOnlyList<Poe2Monster> monsters, bool inHand, bool two, params (string Id, uint Key, int Value)[] passive)
    {
        // The off hand takes a weapon by its class (Poe2Equipment.Fits), which a made-up one lacks.
        if (two && weapon?.Wieldable is int kind) weapon = weapon with { ClassName = PresetWorldPoe2.Items[SkillsWestWorldPoe2.Base(kind)].ClassName };
        int[] gems = [Poe2Gems.Encode(gem.Row, 1, 0)];
        // GemTags row 1 (cold) on a gem that converts to cold, as the released ones have.
        var tags = new Dictionary<int, IReadOnlyList<int>> { [gem.Row] = gem.Effect.Sets?[0].Stats.GetValueOrDefault(ToCold) > 0 ? [1] : [] };
        var table = new Poe2Gems([gem], []).WithTags(tags);
        if (supportStats is not null)
        {
            var support = Gem("Support", [], new(0, 0), Set("Support", [])) with
            {
                Row = 701, Hash = 701, Kind = Poe2Gems.SupportKind, GemType = 1,
                SupportData = new(701, "Support", "Support", 1, 1, ["Attack"], [], [], false, false, [new(1, 100, supportStats)])
            };
            gems = [.. gems, Poe2Gems.EncodeSupport(support.Row, 1, 0, 0)];
            table = new Poe2Gems([gem, support], []).WithTags(tags);
        }
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.MainHandStats(Warrior, weapon), weapon is null ? (byte)0 : Poe2StartingSkills.WeaponSetOneSource);
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5800, Mana: 4800, ClassRow: 6,
            Skills: [.. inHand ? Poe2StartingSkills.For(Warrior, weapon) : Poe2StartingSkills.For(Warrior), .. InstanceGemsPoe2.Skills(table, gems, hand)]);
        var session = new InstanceSessionPoe2(player, monsters: monsters, random: new Random(1), gems: gems, gemTable: table,
            weapon: inHand ? weapon : null, itemTypes: inHand && weapon is not null ? new Dictionary<string, Poe2Items.ItemType> { [weapon.Id] = weapon } : null,
            items: two && weapon is not null ? [new(Poe2Equipment.Weapon1Row + 1u, 0, 0, weapon.Hash, 1), new(Poe2Equipment.Offhand1Row + 1u, 0, 0, weapon.Hash, 1)] : null,
            passives: passive.Length > 0 ? [1000] : null, passiveNodes: new(new Dictionary<ushort, Poe2Passives.Node> { [1000] = new(1000, "test", "Test", passive) }))
        { RefusesClientEnders = false, AilmentRandom = new Random(1) };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static byte[] UseAt(int x, int y) =>
        Convert.FromHexString("01A500" + GemId.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    // C→S 0x1ac: the held button let go.
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static void Run(InstanceSessionPoe2 session, double from, double to)
    {
        for (double t = from; t <= to; t += 0.033) session.Tick(t);
    }

    static int Lost(InstanceSessionPoe2 session, int i, int life) => life - session.MonsterLife(i);

    /// <summary>The client swings by the record, which has the supports' attack speed: the server's hit has to come with it.</summary>
    [Fact]
    public void A_supports_attack_speed_brings_the_hit_sooner()
    {
        var gem = Gem("Strike", ["Attack", "Melee", "MeleeSingleTarget"], new(0, 0), Set("Strike", []));
        double Contact(Dictionary<string, int>? support)
        {
            var session = InWorld(Club, gem, support, 5000, (201, 200));
            session.Handle(UseAt(1, 0), 0);
            for (double t = 0; t < 2; t += 0.01)
            {
                session.Tick(t);
                if (session.MonsterLife(0) < 5000) return t;
            }
            return double.NaN;
        }

        double usual = Contact(null), faster = Contact(new() { ["support_test_attack_speed_+%_final"] = 100 });

        Assert.InRange(faster / usual, 0.45, 0.55);
    }

    static readonly string[] BowTypes = ["Attack", "Projectile", "RangedAttack"];
    static readonly Poe2Gems.Hit Arrow = new(0, 0, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile);

    [Fact]
    public void A_poison_burst_poisons_the_monsters_round_the_one_struck()
    {
        var gem = Gem("Burst", BowTypes, Arrow, Set("Burst", ["base_is_projectile"]),
            Set("BurstCloud", [AttackFollowUpsPoe2.PoisonsWithoutHit, "poison_duration_is_skill_duration"],
                ("base_skill_effect_duration", 4000), ("active_skill_base_area_of_effect_radius", 15)));
        var session = InWorld(Bow, gem, 5000, (215, 200), (220, 206), (260, 260));
        session.Handle(UseAt(15, 0), 0);
        session.Handle(Release, 0.1);
        Run(session, 0, 1.5);

        Assert.InRange(session.MonsterSpellDot(0), 15, 25);   // 20 % of about 100 a second
        Assert.InRange(session.MonsterSpellDot(1), 15, 25);
        Assert.Equal(0, session.MonsterSpellDot(2));
        Assert.True(Lost(session, 0, 5000) > 90);             // the arrow's own hit, on the one struck only
        Assert.InRange(Lost(session, 1, 5000), 1, 60);
        Run(session, 1.5, 6);
        Assert.Equal(0, session.MonsterSpellDot(1));
        Assert.InRange(Lost(session, 1, 5000), 60, 90);       // four seconds of it
    }

    [Fact]
    public void Withering_Disintegration_deals_no_damage_over_time()
    {
        var gem = Gem("Burst", BowTypes, Arrow, Set("Burst", ["base_is_projectile"]),
            Set("BurstCloud", [AttackFollowUpsPoe2.PoisonsWithoutHit, "poison_duration_is_skill_duration"],
                ("base_skill_effect_duration", 4000), ("active_skill_base_area_of_effect_radius", 15)));
        var session = InWorld(Bow, gem, 5000, (215, 200), (220, 206));
        session.BonusPlayerStats[Poe2PassiveStats.WitheringDisintegration] = 1;
        session.Handle(UseAt(15, 0), 0);
        session.Handle(Release, 0.1);
        Run(session, 0, 6);
        Assert.True(Lost(session, 0, 5000) > 0);              // the arrow's hit
        Assert.Equal(0, Lost(session, 1, 5000));              // the poison beside it
    }

    [Fact]
    public void A_gas_cloud_poisons_what_walks_about_in_it_where_the_arrow_lands()
    {
        var gem = Gem("Gas", [.. BowTypes, "GroundTargetedProjectile"], Arrow, Set("Gas", ["base_is_projectile", "projectiles_fire_at_ground"]),
            Set("GasCloud", [AttackFollowUpsPoe2.PoisonsWithoutHit], ("base_skill_effect_duration", 4000), ("active_skill_base_area_of_effect_radius", 18)));
        var session = InWorld(Bow, gem, 5000, (235, 206), (300, 200));
        session.Handle(UseAt(35, 0), 0);
        Run(session, 0, 2);
        Assert.True(session.MonsterSpellDot(0) > 0);
        Assert.Equal(0, session.MonsterSpellDot(1));          // the arrow came down before it
        Assert.Equal(5000, session.MonsterLife(1));
    }

    [Fact]
    public void Extra_targets_are_the_nearest_up_to_the_skill_s_maximum()
    {
        var gem = Gem("Extra", BowTypes, Arrow with { Radius = 32 }, Set("Extra", ["base_is_projectile"], ("lightning_arrow_maximum_number_of_extra_targets", 2)));
        var session = InWorld(Bow, gem, 5000, (215, 200), (218, 206), (218, 194), (222, 212), (222, 188));
        session.Handle(UseAt(15, 0), 0);
        Run(session, 0, 1.5);
        Assert.Equal([true, true, true, false, false], Enumerable.Range(0, 5).Select(i => Lost(session, i, 5000) > 0));
    }

    [Fact]
    public void Shards_and_a_delayed_bolt_follow_the_impact()
    {
        var shot = Gem("Ice", BowTypes, Arrow, Set("Ice", ["base_is_projectile"]),
            Set("IceShotShardPlayer", [], ("base_number_of_projectiles", 7), ("projectile_spread_radius", 45)));
        var session = InWorld(Bow, shot, 5000, (215, 200), (230, 200));
        session.Handle(UseAt(15, 0), 0);
        Run(session, 0, 1.5);
        Assert.True(Lost(session, 1, 5000) > 0);

        var bolt = Gem("Storm", BowTypes, Arrow, Set("Storm", ["base_is_projectile"], ("base_skill_effect_duration", 1500)),
            Set("StormcallerArrowBoltPlayer", ["is_area_damage"], ("active_skill_base_area_of_effect_radius", 15)));
        session = InWorld(Bow, bolt, 5000, (215, 200), (219, 203));
        session.Handle(UseAt(15, 0), 0);
        Run(session, 0, 1.2);
        Assert.Equal(5000, session.MonsterLife(1));
        Run(session, 1.2, 3);
        Assert.True(Lost(session, 1, 5000) > 0);
        Assert.True(Lost(session, 0, 5000) > 180);
    }

    [Fact]
    public void A_strike_that_always_bleeds_or_poisons_does_and_a_plain_one_does_not()
    {
        string[] types = ["Attack", "Melee", "MeleeSingleTarget"];
        foreach (var (flag, dot) in new[] { ("global_poison_on_hit", 20.0), ("global_bleed_on_hit", 30.0), ("is_area_damage", 0.0) })
        {
            var session = InWorld(Club, Gem("Strike", types, new(0, 0), Set("Strike", [flag])), 5000, (204, 200));
            session.Handle(UseAt(4, 0), 0);
            for (double t = 0; t < 2 && session.MonsterLife(0) == 5000; t += 0.033) session.Tick(t);
            Assert.True(session.MonsterLife(0) < 5000);
            Assert.InRange(session.MonsterSpellDot(0), dot * 0.8, dot * 1.2);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    [InlineData(100)]
    public void Mana_leech_counts_only_the_physical_share_after_conversion(int converted)
    {
        var gem = Gem("Strike", ["Attack", "Melee", "MeleeSingleTarget"], new(0, 0),
            Set("Strike", [], ("active_skill_base_physical_damage_%_to_convert_to_cold", converted)));
        // Leave room for recovery even with the test player's high mana regeneration.
        var level = gem.Levels[0];
        gem = gem with { Levels = [level with { Combat = level.Combat! with { Mana = 500 } }] };
        int ManaAfter(Dictionary<string, int>? support, out int dealt)
        {
            var session = InWorld(Club, gem, support, 5000, (204, 200));
            session.Handle(UseAt(4, 0), 0);
            for (double t = 0; t < 2 && session.MonsterLife(0) == 5000; t += 0.033) session.Tick(t);
            dealt = Lost(session, 0, 5000);
            return session.PlayerMana;
        }
        int plain = ManaAfter(null, out int damage);
        int leeched = ManaAfter(new() { ["base_mana_leech_from_physical_attack_damage_permyriad"] = 800 }, out int supported);
        Assert.True(damage > 0);
        Assert.Equal(damage, supported);
        double physical = Math.Round(damage * (100 - converted) / 100.0);
        Assert.Equal((int)Math.Floor(physical * 0.08), leeched - plain);
    }

    [Theory]
    [InlineData("global_bleed_on_hit", "cannot_cause_bleeding", 0)]
    [InlineData("always_ignite", "cannot_inflict_elemental_ailments", 100)]
    public void A_support_can_prevent_a_guaranteed_ailment(string flag, string prevention, int fire)
    {
        var gem = Gem("Strike", ["Attack", "Melee", "MeleeSingleTarget"], new(0, 0),
            Set("Strike", [flag], ("active_skill_base_physical_damage_%_to_convert_to_fire", fire)));
        foreach (bool blocked in new[] { false, true })
        {
            var session = InWorld(Club, gem, blocked ? new() { [prevention] = 1 } : null, 5000, (204, 200));
            session.Handle(UseAt(4, 0), 0);
            for (double t = 0; t < 2 && session.MonsterLife(0) == 5000; t += 0.033) session.Tick(t);
            Assert.True(session.MonsterLife(0) < 5000);
            Assert.Equal(!blocked, session.MonsterSpellDot(0) > 0);
        }
    }

    // Rolls the same value every time.
    private sealed class Fixed(double value) : SteadyRandom
    {
        public override double NextDouble() => value;
    }

    // The supports' ailments have one path: the skill's hit ailments. A second one (the supports' own damage over time next
    // to it) would leave two poisons where the limit allows more than one.
    [Theory]
    [InlineData("base_chance_to_poison_on_hit_%", 20.0)]          // 1200 % a minute of the strike's 100
    [InlineData("base_chance_to_inflict_bleeding_%", 30.0)]       // 1800 % a minute
    public void A_supports_poison_or_bleeding_is_applied_once_a_hit(string chance, double perSecond)
    {
        var session = RulesStrike(0, support: new() { [chance] = 100, ["number_of_additional_poison_stacks"] = 5 });
        Assert.Equal(400, session.MonsterLife(0));
        Assert.Equal(perSecond, session.MonsterSpellDot(0), 6);
    }

    // The player's own chance is in the skill's modifiers already (Poe2PassiveStats.SkillStats): 60 % does not poison on a
    // roll of 0.7, and would counted twice.
    [Theory]
    [InlineData("base_chance_to_poison_on_hit_%")]
    [InlineData("chance_to_poison_on_hit_with_attacks_%")]
    [InlineData("base_chance_to_inflict_bleeding_%")]
    public void The_players_own_ailment_chance_counts_once(string chance)
    {
        foreach (bool supported in new[] { false, true })
            foreach (var (roll, applied) in new[] { (0.5, true), (0.7, false) })
            {
                var session = InWorld(Club, Gem("Strike", ["Attack", "Melee", "MeleeSingleTarget"], new(0, 0), Set("Strike", [])),
                    supported ? new() { ["number_of_additional_poison_stacks"] = 5 } : null, [Zombie(5000, 204, 200)], (chance, 0, 60));
                session.AilmentRandom = new Fixed(roll);
                session.Handle(UseAt(4, 0), 0);
                session.Handle(Release, 0.01);
                for (double t = 0.02; t < 2 && session.MonsterLife(0) == 5000; t += 0.02) session.Tick(t);
                Assert.True(session.MonsterLife(0) < 5000);
                Assert.Equal(applied, session.MonsterSpellDot(0) > 0);
            }
    }

    // A bow gem's pierce and chain with the supports': one budget (ProjectileContinuationPoe2), not the shot's own next to it.
    [Theory]
    [InlineData("base_chance_to_pierce_%", 100, 0, 2)]
    [InlineData("base_chance_to_pierce_%", 100, 1, 3)]
    [InlineData("number_of_chains", 1, 0, 2)]
    public void An_attacks_projectile_strikes_as_many_as_its_one_budget_allows(string stat, int value, int own, int struck)
    {
        var gem = Gem("Shot", BowTypes, Arrow with { Pierce = own },
            Set("Shot", ["base_is_projectile"], ("projectile_base_number_of_targets_to_pierce", own)));
        var session = InWorld(Bow, gem, new Dictionary<string, int> { [stat] = value }, 5000, (212, 200), (222, 200), (232, 200), (242, 200), (252, 200));
        session.Handle(UseAt(12, 0), 0);
        session.Handle(Release, 0.1);
        Run(session, 0, 2.5);
        Assert.Equal(struck, Enumerable.Range(0, 5).Count(i => Lost(session, i, 5000) > 0));
        int one = Lost(session, 0, 5000);
        Assert.All(Enumerable.Range(0, 5), i => Assert.InRange(Lost(session, i, 5000), 0, one * 1.5));   // none twice
    }

    // A fork's arrows carry the shot's further sets on: each strike sets off its own burst, once.
    [Fact]
    public void Forked_arrows_carry_the_shots_follow_ups()
    {
        var gem = Gem("Burst", BowTypes, Arrow, Set("Burst", ["base_is_projectile"]),
            Set("BurstCloud", [AttackFollowUpsPoe2.PoisonsWithoutHit, "poison_duration_is_skill_duration"],
                ("base_skill_effect_duration", 4000), ("active_skill_base_area_of_effect_radius", 15)));
        // Struck at (215, 200) flying +x: the forks go towards (+1, +1) and (+1, -1); the others stand by where those strike.
        var session = InWorld(Bow, gem, new Dictionary<string, int> { ["projectiles_fork"] = 1 }, 5000, (215, 200), (240, 225), (240, 175), (246, 225), (246, 175));
        session.Handle(UseAt(15, 0), 0);
        session.Handle(Release, 0.1);
        Run(session, 0, 1.5);
        Assert.All([0, 1, 2], i => Assert.True(Lost(session, i, 5000) > 90));
        Assert.All([0, 1, 2, 3, 4], i => Assert.InRange(session.MonsterSpellDot(i), 15, 25));
    }

    [Fact]
    public void Converted_cold_damage_chills_and_physical_damage_does_not()
    {
        string[] types = ["Attack", "Melee", "MeleeSingleTarget"];
        foreach (int percent in new[] { 0, 80 })
        {
            var session = InWorld(Club, Gem("Cold", types, new(0, 0),
                Set("Cold", [], ("active_skill_base_physical_damage_%_to_convert_to_cold", percent))), 300, (204, 200));
            session.Handle(UseAt(4, 0), 0);
            Run(session, 0, 1);
            Assert.Equal(percent > 0, session.MonsterChillSlow(0, 1) > 0);
        }
    }

    // COMBAT-01: one strike for exactly 100 (200 with `critical`) under the combat rules, `cold` percent of it converted, on a
    // zombie of 500 life with these defences. Stops on the frame it lands or, on a miss, after two seconds.
    static InstanceSessionPoe2 RulesStrike(int cold, int armour = 0, int resistance = 0, int penetration = 0, bool critical = false,
        int evasion = 0, Dictionary<string, int>? support = null, string[]? flags = null, List<byte[]>? sent = null, bool rules = true,
        int ailmentThreshold = 0, int fire = 0, int lightning = 0, string resists = "cold", bool bar = false)
    {
        var gem = Gem("Strike", ["Attack", "Melee", "MeleeSingleTarget"], new(0, 0),
            Set("Strike", flags ?? [], (ToCold, cold), ("active_skill_base_physical_damage_%_to_convert_to_fire", fire),
                ("active_skill_base_physical_damage_%_to_convert_to_lightning", lightning)));
        var zombie = Zombie(500, 204, 200) with
        {
            LevelStats = new(2, 500, 10, 10, Accuracy: 0, Evasion: evasion, Armour: armour),
            Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { [$"base_{resists}_damage_resistance_%"] = resistance }),
        };
        var session = InWorld(Club, gem, support, [zombie], ($"base_reduce_enemy_{resists}_resistance_%", 0, penetration),
            ("critical_strike_chance_+%", 0, critical ? 1900 : -100));                      // of the 5 % unarmed base
        session.CombatRules = rules;
        if (bar) session.StunBar = true;
        // DefaultMonsterStats by level (monster-hit-types.json): without it the thresholds are the maximum life.
        if (ailmentThreshold > 0) session.HitTypes = new([.. Enumerable.Repeat((0, ailmentThreshold), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
        session.Handle(UseAt(4, 0), 0);
        session.Handle(Release, 0.01);
        for (double t = 0.02; t < 2 && session.MonsterLife(0) == 500; t += 0.02)
        {
            var frame = session.Tick(t);
            sent?.AddRange(frame);
        }
        return session;
    }

    // Armour 1000 takes 1000 / (1000 + 10 x the physical part) off that part, at most 75 %: 50 of 100 and 15 of 20. The cold
    // part has its own resistance, less the penetration.
    [Theory]
    [InlineData(0, 0, 0, 0, 100)]
    [InlineData(0, 1000, 0, 0, 50)]
    [InlineData(0, 0, 50, 0, 100)]
    [InlineData(100, 1000, 0, 0, 100)]
    [InlineData(100, 0, 50, 0, 50)]
    [InlineData(100, 1000, 50, 0, 50)]
    [InlineData(100, 0, 50, 20, 70)]
    [InlineData(80, 1000, 0, 0, 85)]
    [InlineData(80, 0, 50, 0, 60)]
    [InlineData(80, 1000, 50, 0, 45)]
    [InlineData(80, 1000, 50, 20, 61)]
    public void Each_part_of_an_attack_meets_its_own_defence_once(int cold, int armour, int resistance, int penetration, int dealt)
    {
        Assert.Equal(dealt, Lost(RulesStrike(cold, armour, resistance, penetration), 0, 500));
        if (resistance == 0) Assert.Equal(100, Lost(RulesStrike(cold, armour, rules: false), 0, 500));   // without the rules as before
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void An_unconverted_attack_loses_what_the_armour_took_before()
    {
        for (int more = -60; more <= 100; more++)
        {
            Dictionary<string, int> support = new() { ["support_test_attack_damage_+%_final"] = more };
            int damage = Lost(RulesStrike(0, support: support), 0, 500);
            Assert.Equal(damage, Lost(RulesStrike(0, rules: false, support: support), 0, 500));
            double left = 1 - Poe2CombatRules.ArmourReduction(5000, damage, Poe2CombatRules.MonsterMaxPhysicalReduction);
            Assert.Equal((int)Math.Round(damage * left, MidpointRounding.AwayFromZero), Lost(RulesStrike(0, armour: 5000, support: support), 0, 500));
        }
    }

    [Theory]
    [InlineData(0, 133)]                                                                    // 200 less 1000 / (1000 + 2000)
    [InlineData(80, 171)]                                                                   // 40 less 1000 / (1000 + 400), and 160
    [InlineData(100, 200)]
    public void A_critical_hit_is_rolled_before_the_armour_takes_its_share(int cold, int dealt)
    {
        var session = RulesStrike(cold, armour: 1000, critical: true);
        Assert.True(session.LastAttackCritical);
        Assert.Equal(dealt, Lost(session, 0, 500));
        // A support's conditional "more" is part of the hit too, as its unconditional one in the weapon's damage is.
        session = RulesStrike(cold, armour: 1000, support: new() { ["support_test_damage_vs_enemies_on_full_life_+%_final"] = 100 });
        Assert.False(session.LastAttackCritical);
        Assert.Equal(dealt, Lost(session, 0, 500));
    }

    [Theory]
    [InlineData(0, 50, 0, 100, 0)]
    [InlineData(80, 5, 40, 20, 0.5)]
    [InlineData(100, 0, 50, 0, 0.5)]
    public void Leech_takes_the_parts_the_monster_took_and_ailments_those_before_its_defences(int converted, int physical, int cold, int before, double chill)
    {
        var session = RulesStrike(converted, armour: 1000, resistance: 50, flags: ["global_bleed_on_hit"], ailmentThreshold: 100,
            support: new() { ["base_mana_leech_from_physical_attack_damage_permyriad"] = 1000 });
        Assert.Equal(physical + cold, Lost(session, 0, 500));
        Assert.Equal(physical * 0.1, session.LeechLeft.Mana, 9);
        // KeywordPopups Bleeding: "30% of the Pre-mitigation Physical damage of the Hit". 80 and 100 cold on a threshold of 100 are
        // over the chill's most, 50 % (40 and 50 would be left of them after the resistance).
        Assert.Equal(before * 0.3, session.MonsterSpellDot(0), 9);
        Assert.Equal(chill, session.MonsterChillSlow(0, 1), 9);
    }

    // By Path of Building: a freeze and an electrocution build up by what the defences left, 50 of a cold hit of 100 against 50 %, 70
    // with 20 penetrated. The bar gains that x 2.1 (GameConstants FreezeDamageScale) of a threshold of 500: 105 and 147 of it.
    [Theory]
    [InlineData(0, 0, 210)]
    [InlineData(50, 0, 105)]
    [InlineData(50, 20, 147)]
    public void Freeze_builds_up_by_the_damage_the_defences_left(int resistance, int penetration, double gained)
    {
        var session = RulesStrike(100, resistance: resistance, penetration: penetration, bar: true);
        Assert.Equal(gained / 500, session.MonsterBars(0).Freeze, 3);
    }

    // The client's texts (KeywordPopups Ignite, Poison, Penetration): the amount is a share of the damage before the defences, and the
    // resistance of its own type then lowers what each second deals; armour and penetration count for the hit only.
    [Theory]
    // A fire hit of 100 against 50 % less 20 penetrated: 70. The ignite is 20 a second, 10 after the resistance, for 5 s: 50.
    [InlineData("always_ignite", 100, "fire", 0, 50, 20, 70, 50)]
    // A physical hit of 100 against 1000 armour: 50. The poison is 20 a second, chaos: 10 after 50 % chaos resistance, for 4 s: 40.
    [InlineData("global_poison_on_hit", 0, "chaos", 1000, 50, 20, 50, 40)]
    // The same bleeding: 30 a second for 8 s, no resistance: 240 (120 of the 50 that were left).
    [InlineData("global_bleed_on_hit", 0, "fire", 1000, 50, 20, 50, 240)]
    public void Damage_over_time_meets_its_own_resistance_and_neither_armour_nor_penetration(string flag, int fire, string resists, int armour,
        int resistance, int penetration, int hit, int later)
    {
        var session = RulesStrike(0, armour, resistance, penetration, flags: [flag], fire: fire, resists: resists);
        Assert.Equal(hit, Lost(session, 0, 500));
        for (double t = 0.5; t < 12; t += 0.05) session.Tick(t);
        Assert.InRange(Lost(session, 0, 500) - hit, later - 3, later + 3);
    }

    [Fact]
    public void An_attacks_damage_over_time_does_not_meet_the_defences_again()
    {
        // 80 physical of 100 and 20 cold: the bleeding, 24 a second, is physical and the zombie's cold resistance is not its.
        int Bled(int resistance)
        {
            var session = RulesStrike(20, resistance: resistance, flags: ["global_bleed_on_hit"]);
            int after = session.MonsterLife(0);
            Assert.Equal(24, session.MonsterSpellDot(0), 9);
            for (double t = 2; t < 5; t += 0.05) session.Tick(t);
            return after - session.MonsterLife(0);
        }
        int bled = Bled(0);
        Assert.InRange(bled, 90, 120);
        Assert.Equal(bled, Bled(50));
    }

    // The ailments' numbers of 1.0: GameConstants rows 57, 72-79 and KeywordPopups rows 11, 13, 25, 57.

    // Until when `on` holds, ticking from the strike (it lands within the first half second).
    static double Lasts(InstanceSessionPoe2 session, Func<double, bool> on)
    {
        double t = 0.5;
        Assert.True(on(t));
        for (; t < 12 && on(t); t += 0.05) session.Tick(t);
        return t;
    }

    [Theory]
    [InlineData("global_bleed_on_hit", 8, 30)]
    [InlineData("global_poison_on_hit", 4, 20)]
    [InlineData("always_ignite", 5, 20)]
    public void Damage_over_time_on_a_monster_has_the_1_0_rate_and_duration(string flag, double seconds, double perSecond)
    {
        var session = RulesStrike(0, flags: [flag], fire: flag == "always_ignite" ? 100 : 0);
        Assert.Equal(perSecond, session.MonsterSpellDot(0), 6);
        Assert.InRange(Lasts(session, _ => session.MonsterSpellDot(0) > 0), seconds, seconds + 0.8);
    }

    [Fact]
    public void A_chill_on_a_monster_lasts_eight_seconds_and_slows_its_actions()
    {
        var session = RulesStrike(100, ailmentThreshold: 100);
        Assert.Equal(0.5, session.MonsterActionSpeed(0, 1), 9);      // its attack times and its walk both read this
        Assert.InRange(Lasts(session, t => session.MonsterChillSlow(0, t) > 0), 8, 8.6);
        Assert.Equal(1, session.MonsterActionSpeed(0, 9), 9);
    }

    [Fact]
    public void A_shock_on_a_monster_lasts_eight_seconds()
    {
        var session = RulesStrike(0, lightning: 100, ailmentThreshold: 10);      // 25 x 100 / 10 %: certain
        Assert.Equal(1.2, session.MonsterShockFactor(0, 1), 9);
        Assert.InRange(Lasts(session, t => session.MonsterShockFactor(0, t) > 1), 8, 8.6);
    }

    [Theory]
    [InlineData(29, 0)]
    [InlineData(30, 0.3)]
    [InlineData(45, 0.45)]
    [InlineData(80, 0.5)]
    public void A_chill_under_thirty_percent_is_not_applied(int cold, double slow) =>
        Assert.Equal(slow, RulesStrike(cold, ailmentThreshold: 100).MonsterChillSlow(0, 1), 9);

    [Fact]
    public void The_ailment_threshold_is_the_levels_not_the_maximum_life()
    {
        Assert.Equal(700, RulesStrike(0, ailmentThreshold: 700).MonsterAilmentThreshold(0));
        Assert.Equal(500, RulesStrike(0).MonsterAilmentThreshold(0));       // no data: the zombie's life
    }

    [Fact]
    public void Damage_over_time_builds_up_no_stun()
    {
        var session = RulesStrike(0, flags: ["global_bleed_on_hit"]);
        double share = session.MonsterStunShare(0);
        int life = session.MonsterLife(0);
        Assert.True(share > 0);
        for (double t = 1; t < 5; t += 0.05) session.Tick(t);
        Assert.True(session.MonsterLife(0) < life - 80);
        Assert.Equal(share, session.MonsterStunShare(0), 9);
    }

    [Fact]
    public void Fire_hits_add_up_their_chance_to_ignite_for_eight_seconds_each()
    {
        // 100 fire against 500: 20 % x 1 / 5 is 4 % a hit.
        var session = RulesStrike(0, fire: 100, ailmentThreshold: 500);
        Assert.Equal(4, session.MonsterFlammability(0, 1), 6);
        session.Handle(UseAt(4, 0), 4);
        session.Handle(Release, 4.01);
        for (double t = 4.02; t < 6; t += 0.02) session.Tick(t);
        Assert.Equal(8, session.MonsterFlammability(0, 6), 6);
        Assert.Equal(4, session.MonsterFlammability(0, 10), 6);
        Assert.Equal(0, session.MonsterFlammability(0, 14.5), 6);
    }

    [Fact]
    public void Bleeding_hurts_a_monster_twice_as_much_while_it_walks()
    {
        // 90 cells off, 7 cells a second at the most: it is still on its way to the player three seconds after the arrow.
        var walker = Zombie(5000, 260, 200) with
        {
            Variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], AttackSpeed: 2000,
                MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 100, ObjectSize: 3),
            Attack = new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777),
        };
        int Bled(Poe2Monster monster, out double perSecond)
        {
            var session = InWorld(Bow, Gem("Shot", BowTypes, Arrow, Set("Shot", ["base_is_projectile", "global_bleed_on_hit"])), null, [monster]);
            session.Handle(UseAt(60, 0), 0);
            session.Handle(Release, 0.1);
            Run(session, 0, 2);
            perSecond = session.MonsterSpellDot(0);
            Assert.True(perSecond > 0);
            int life = session.MonsterLife(0);
            Run(session, 2, 5);
            return life - session.MonsterLife(0);
        }
        int still = Bled(Zombie(5000, 260, 200), out double rate), walking = Bled(walker, out double walkingRate);
        Assert.InRange(still / (3 * rate), 0.85, 1.15);
        Assert.InRange(walking / (3 * walkingRate), 1.7, 2.3);
    }

    // Lightning Arrow's 80 % to lightning with Pure Brutality: the converted part is lost, the other 20 has 30 % more.
    [Theory]
    [InlineData(80, true, 26)]
    [InlineData(80, false, 26)]
    [InlineData(0, true, 130)]
    [InlineData(100, true, 0)]
    public void A_type_the_support_takes_away_is_lost_after_the_skills_conversion(int cold, bool rules, int dealt) =>
        Assert.Equal(dealt, Lost(RulesStrike(cold, support: new() { ["deal_no_elemental_damage"] = 1, ["support_brutality_physical_damage_+%_final"] = 30 },
            rules: rules), 0, 500));

    // A weapon of 100 lightning (and physical): the skill converts its physical damage only, and a support's factor meets each
    // part once, whatever the skill converts.
    [Theory]
    [InlineData("support_attack_skills_elemental_damage_+%_final", 25, 0, 0, 125)]
    [InlineData("support_attack_skills_elemental_damage_+%_final", 25, 0, 80, 125)]
    [InlineData("support_steel_infusion_elemental_damage_+%_final", -50, 0, 0, 50)]
    [InlineData("support_steel_infusion_elemental_damage_+%_final", -50, 0, 80, 50)]
    [InlineData("support_attack_skills_elemental_damage_+%_final", 25, 100, 0, 225)]
    [InlineData("support_attack_skills_elemental_damage_+%_final", 25, 100, 80, 245)]   // (20 + 80 x 1.25) + 125
    [InlineData("deal_no_elemental_damage", 1, 100, 80, 20)]
    [InlineData("deal_no_elemental_damage", 1, 0, 80, 0)]
    public void A_support_meets_the_weapons_own_elemental_damage_once(string stat, int value, int physical, int cold, int dealt)
    {
        var club = Club with { Weapon = Club.Weapon! with { MinimumDamage = physical + 100, MaximumDamage = physical + 100,
            DamageByType = new(physical, physical, 0, 0, 0, 0, 100, 100, 0, 0, 800, 500, 13, 0) } };
        var gem = Gem("Strike", ["Attack", "Melee", "MeleeSingleTarget"], new(0, 0), Set("Strike", [], (ToCold, cold)));
        var session = InWorld(club, gem, new Dictionary<string, int> { [stat] = value }, 5000, (204, 200));
        session.CombatRules = false;
        session.Handle(UseAt(4, 0), 0);
        session.Handle(Release, 0.01);
        for (double t = 0.02; t < 2 && session.MonsterLife(0) == 5000; t += 0.02) session.Tick(t);
        Assert.Equal(dealt, Lost(session, 0, 5000));
    }

    // Pierce III: 20 % less for each enemy pierced, so nothing is left from the sixth on.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pierce_IIIs_arrow_deals_nothing_after_five_enemies(bool rules)
    {
        var gem = Gem("Shot", BowTypes, Arrow, Set("Shot", ["base_is_projectile"]));
        var at = Enumerable.Range(0, 7).Select(i => (212 + 8 * i, 200)).ToArray();
        var session = InWorld(Bow, gem, new Dictionary<string, int> { ["always_pierce"] = 1, ["support_pierce_damage_+%_final_per_pierced_target"] = -20 },
            [.. at.Select(z => Zombie(5000, z.Item1, z.Item2))], ("critical_strike_chance_+%", 0, -100));
        session.CombatRules = rules;
        session.Handle(UseAt(12, 0), 0);
        session.Handle(Release, 0.1);
        Run(session, 0, 3);
        Assert.Equal([100, 80, 60, 40, 20, 0, 0], at.Select((_, i) => Lost(session, i, 5000)));
    }

    [Fact]
    public void A_cull_takes_the_whole_rest_of_a_resistant_monsters_life()
    {
        // 800 cold against 50 % leaves 100 of 500; the next strike deals 50, and finds the monster in Culling range.
        var support = new Dictionary<string, int> { ["support_test_damage_vs_enemies_on_full_life_+%_final"] = 700 };
        int LostToTwo()
        {
            var session = RulesStrike(100, resistance: 50, support: support);
            Assert.Equal(400, Lost(session, 0, 500));                                       // full life before the first: no cull
            session.Handle(UseAt(4, 0), 3);
            session.Handle(Release, 3.01);
            for (double t = 3.02; t < 5 && session.MonsterLife(0) == 100; t += 0.02) session.Tick(t);
            return Lost(session, 0, 500);
        }
        Assert.Equal(450, LostToTwo());
        support["culling_strike"] = 1;
        Assert.Equal(500, LostToTwo());
    }

    [Fact]
    public void A_missed_attack_has_no_hit_effects()
    {
        var sent = new List<byte[]>();
        var session = RulesStrike(80, evasion: 1_000_000, flags: ["global_bleed_on_hit"], sent: sent,
            support: new() { ["base_mana_leech_from_physical_attack_damage_permyriad"] = 1000 });
        Assert.True(session.LastAttackMissed);
        Assert.Equal(500, session.MonsterLife(0));
        Assert.DoesNotContain(sent, m => m[0] == 0x01 && m[1] == 0xcd);                     // no action hit
        Assert.Equal((0, 0), session.LeechLeft);
        Assert.Equal(0, session.MonsterSpellDot(0));
        Assert.Equal(0, session.MonsterChillSlow(0, 1));
        Assert.Equal(0, session.MonsterStunShare(0));
    }

    // The skills that may deal nothing in Every_skill_gem_can_be_used: why, and the test that gives them what its pack lacks.
    static readonly Dictionary<string, (string Why, string Test)> DealsNothingAlone = new()
    {
        ["ParryPlayer"] = ("strikes back at a blow it blocks", ParryTest),
        ["ParrySwordPlayer"] = ("strikes back at a blow it blocks", ParryTest),
        ["ParrySwordTwoHandPlayer"] = ("strikes back at a blow it blocks", ParryTest),
        ["ParryDaggerPlayer"] = ("strikes back at a blow it blocks", ParryTest),
        ["ShieldBlockPlayer"] = ("blocks, and deals no damage", nameof(ActiveBlockPoe2Tests.A_raised_shield_blocks_every_hit_from_before_the_player)),
        ["IncineratePlayer"] = ("burns fuel, which mana spent on other skills gives", nameof(SpellActionsPoe2Tests.Incinerate_needs_the_fuel_that_mana_spent_on_skills_gives)),
        ["SnapPlayer"] = ("consumes an elemental ailment", nameof(CasterSkillsPoe2Tests.Snap_blasts_with_the_ailments_element)),
        ["ElementalSunderingPlayer"] = ("consumes elemental ailments", nameof(SkillsEastTwisterPoe2Tests.Elemental_Sunderings_pulse_consumes_each_ailment_for_an_explosion_of_its_own)),
        ["LivingBombPlayer"] = ("explodes by the damage of other skills", nameof(InfusionsPoe2Tests.Living_bomb_leaves_a_fire_infusion_when_it_explodes)),
        ["AbyssalLivingBomb"] = ("explodes by the damage of other skills", nameof(GrantedSpellsPoe2Tests)),
        ["ShieldWallPlayer"] = ("a slam, a warcry or Shield Charge shatters it", nameof(WarriorWallPoe2Tests.A_slam_a_warcry_and_shield_charge_shatter_it)),
        ["NightmarePlayer"] = ("base_deal_no_damage: its demons strike", nameof(NightmarePoe2Tests.A_demon_strikes_for_its_share_of_the_weapons_damage_at_its_pace)),
        ["AbyssalPactPlayer"] = ("takes the life of a minion", nameof(WeaponCasterSkillsPoe2Tests.Abyssal_pact_takes_a_share_of_the_maximum_life_of_a_minion_that_can_be_damaged)),
        ["GalvanicFieldBuffPlayer"] = ("a shock makes its orb", nameof(WeaponCasterSkillsPoe2Tests.A_shock_turns_galvanic_fields_buff_into_an_orb)),
        ["HexblastPlayer"] = ("detonates a curse, which another skill lays", nameof(CasterSpellsPoe2Tests.Hexblast_bursts_each_curse_and_more_when_it_is_half_over)),
        ["FrostWallPlayer"] = ("its crystals explode when damage breaks them", nameof(FrostWallPoe2Tests.A_broken_crystal_explodes)),
        ["FrozenLocusPlayer"] = ("base_deal_no_damage: its crystal explodes when damage breaks it", nameof(SkillsEastObjectsPoe2Tests.Frozen_Locus_leaves_a_crystal_that_explodes_when_its_life_is_gone)),
        ["TriggeredBloodNovaFromLifeFlaskPlayer"] = ("a life flask sets it off, and its damage is the life that takes", nameof(FlaskSkillsPoe2Tests)),
        // Their damage is another entry of the table, which a world of one gem lacks.
        ["RedbladeForgePlayer"] = ("throws a weapon of another entry", nameof(WarbandSkillsPoe2Tests)),
        ["MutewindTempestPlayer"] = ("throws a weapon of another entry", nameof(WarbandSkillsPoe2Tests)),
        ["BrinerotConduitPlayer"] = ("throws a weapon of another entry", nameof(WarbandSkillsPoe2Tests)),
        ["FragmentsOfThePastPlayer"] = ("its fragments are another entry", nameof(InfiltratorPoe2Tests)),
        ["AscendancyFragmentsOfThePastPlayer"] = ("its fragments are another entry", nameof(InfiltratorPoe2Tests)),
        ["MaligarosPerfectionPlayer"] = ("wants impales", nameof(InfiltratorPoe2Tests)),
        ["MetaHollowFormPlayer"] = ("its images use the skill socketed in it", nameof(HollowFormPoe2Tests.A_channel_makes_an_image_each_attack_time_that_strikes_once_and_vanishes)),
        ["DuplicityPlayer"] = ("strikes back at a hit it takes", nameof(DuplicityPoe2Tests.The_Shade_strikes_with_its_share_of_the_weapon)),
        ["FrostflameNovaPlayer"] = ("latches onto the ignited", nameof(CasterSkillsPoe2Tests.Frostflame_nova_refreshes_an_ignite_and_freezes_by_its_strength)),
        ["AbyssalLivingBomb"] = ("explodes by the damage of other skills", nameof(GrantedSpellsPoe2Tests.The_seeds_of_Untether_wait_for_the_ailment_threshold)),
        ["TriggeredBloodNovaFromLifeFlaskPlayer"] = ("costs a share of the life at a life flask's use", nameof(FlaskSkillsPoe2Tests.A_life_flask_sends_a_nova_of_a_quarter_of_the_life)),
    };

    const string ParryTest = nameof(SkillsEastAct1Poe2Tests.Parry_blocks_a_blow_strikes_back_and_leaves_the_monster_Parried);

    // How a gem is used on the pack; the next one is for what the ones before leave without damage.
    // Held: the button stays down. Else it comes up a second later: what is charged goes off then (Flameblast, Volcano, Bonestorm), what waits
    // over the player flies (Ember Fusillade), and Solar Orb, one at a time, lasts to its first pulse instead of being cast anew.
    // Bodies: a projectile of CollisionRadius 0 touches nothing without one (Ethereal Knives, Whirling Blades, a crossbow's own shot).
    // Far: 25 cells away (Flame Wall stands at least 15 units off here).
    // Dying: a corpse among them, all in culling range, and the use names one of them (Power Siphon, Devour, Lightning Warp, Detonate Dead).
    enum Bench { Held, Released, Far, Dying }

    /// <summary>Every attack and damaging spell gem of gems.json, used twice on a pack with a weapon it takes: none throws, and each
    /// damages it but those of <see cref="DealsNothingAlone"/>, which do not. Nothing to check without the data.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_skill_gem_can_be_used()
    {
        string path = Path.Combine(Root(), "data", "poe2", "gems.json");
        if (!File.Exists(path)) return;
        // Not the game's unfinished ones; Parry with a quarterstaff is marked in its skill's name alone, and the server plays it as a swing.
        var all = Poe2Gems.Load(path).Gems.Where(g => g.Kind == Poe2Gems.SkillKind && !g.Name.Contains("DNT") && g.Effect.SkillName?.Contains("DNT") != true).ToList();
        List<string> idle = [], stale = [];
        int used = 0;
        Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 8 }, gem =>
        {
            bool attack = AttacksPoe2.ShapeOf(gem, gem.At(1)?.Combat) is not null;
            if (!attack && Poe2Spells.Resolve(gem, 1) is not { Kind: not SpellKind.None }) return;
            if (gem.Is("ThrowsTrap")) return;   // what it throws is another entry of the table, which a world of one gem lacks (TrapsPoe2Tests)
            Interlocked.Increment(ref used);
            Bench? hurt = null;
            foreach (var bench in Enum.GetValues<Bench>())
                if (hurt is null && UseOnPack(gem, attack, bench)) hurt = bench;
            bool named = DealsNothingAlone.ContainsKey(gem.Effect.Id);
            lock (idle)
            {
                if (hurt is not null and not Bench.Held) output.WriteLine($"{gem.Effect.Id}: {hurt}");
                if (hurt is null && !named) idle.Add(gem.Effect.Id);
                if (hurt is not null && named) stale.Add($"{gem.Effect.Id} ({hurt})");
            }
        });
        output.WriteLine($"{used} of {all.Count} gems used");
        Assert.True(idle.Count == 0, $"deal no damage, and DealsNothingAlone does not say why: {string.Join(", ", idle)}");
        Assert.True(stale.Count == 0, $"deal damage, so DealsNothingAlone is wrong about: {string.Join(", ", stale)}");
    }

    // Uses the gem at 0 and 1.5 s; whether one of the pack has lost life by 9 s.
    static bool UseOnPack(Poe2Gems.Gem gem, bool attack, Bench bench)
    {
        int[] hands = SkillsWestWorldPoe2.Hands(gem);
        int wieldable = hands.Length > 0 ? hands[0] : 5;
        var weapon = Weapon(wieldable, wieldable is Poe2Items.BowWieldable or Poe2Items.CrossbowWieldable ? 120 : 13);
        int aim = bench == Bench.Far ? 25 : attack ? 3 : 7, off = bench == Bench.Far ? 18 : 0;
        bool bodies = bench != Bench.Held || wieldable == Poe2Items.CrossbowWieldable;
        var pack = new[] { (X: 200 + aim, Y: 200), (X: 206 + off, Y: 203), (X: 208 + off, Y: 198), (X: 207, Y: 201) }.Take(bench == Bench.Dying ? 4 : 3)
            .Select(z => Zombie(1_000_000, z.X, z.Y)).Select(z => bodies ? z with { Variety = ItemWorldPoe2.ZombieBody } : z).ToList();
        var session = InWorld(weapon, gem, null, pack, inHand: true, two: hands.Length > 1);   // loading a crossbow renews the records, which take the weapon from the hand
        session.FillGlory(0);
        void Charge(double now) { foreach (var type in new[] { ChargeTypePoe2.Endurance, ChargeTypePoe2.Frenzy, ChargeTypePoe2.Power }) session.GainCharges(type, 3, now); }
        try
        {
            session.SetPools(ward: 100_000);   // some cost Runic Ward, which this character has none of
            session.GainCharges(ChargeTypePoe2.Frenzy, 3, 0);   // Wind Serpent's Fury is used with one
            // A skill that is used with Combo has it (Tempest Bell).
            if (gem.Effect.Sets is [var main, ..] && main.Stats.GetValueOrDefault("active_skill_required_number_of_combo_stacks") is > 0 and var combo)
                foreach (var s in session.PlayerSkills) SkillsEastWorldPoe2.GiveCombo(session, s.Id, combo, 0);
            // The Concoctions take charges of a mana flask.
            if (gem.At(1)?.Combat is { } first && gem.Effect.Stat(first, 0, "flask_throw_base_charges_used") > 0)
            {
                var flask = PresetWorldPoe2.Items["Metadata/Items/Flasks/FourFlaskMana1"];
                session._itemTypesByHash[flask.Hash] = flask;
                Assert.NotNull(session._flasks.Add(Poe2Items.CreateFlask(flask) with { Charges = 50 }, flask.Width, flask.Height, 1));
            }
            session.GainRageNow(20, 0);      // a channel that costs Rage asks for its least time's (ChannelCostPoe2); below the maximum, which would renew the records without this world's weapon
            Charge(0);   // some skills are refused without (ChargeNeedsPoe2Tests)
            if (bench == Bench.Dying)
                for (int i = 0; i < 4; i++) _ = session.DamageMonsterQuietly(i, i == 3 ? 1_000_000 : 990_000, 0).Count();
            int[] life = [.. Enumerable.Range(0, 3).Select(session.MonsterLife)];
            byte[] Use(uint skill) => bench == Bench.Dying ? PresetWorldPoe2.UseOn(skill, session.MonsterId(0), 200 + aim, 200) : PresetWorldPoe2.UseAt(skill, aim, 0);
            session.Handle(Use(GemId), 0);
            Run(session, 0, 1);
            if (bench != Bench.Held) session.Handle(Release, 1);
            Run(session, 1, 1.5);
            session.FillGlory(1.5);
            session.SetPools(ward: 100_000);
            Charge(1.5);
            session.GainRageNow(20, 1.5);
            session.Handle(Use(session.NextAmmoUse(GemId)), 1.5);   // a crossbow loads on its first use
            Run(session, 1.5, 2.5);
            if (bench != Bench.Held) session.Handle(Release, 2.5);
            Run(session, 2.5, 9);
            return Enumerable.Range(0, 3).Any(i => session.MonsterLife(i) < life[i]);
        }
        catch (Exception e) { Assert.Fail($"{gem.Effect.Id} ({bench}): {e}"); throw; }
    }

    /// <summary>Every player skill at three speeds: the time its use takes on the server, and the time until a use is
    /// back, are what the client works out from the record it was sent. The client reads both from there alone, so a
    /// difference makes it refuse or lose uses (an attack's second press, 2026-12-25). Not compared: a crossbow's ammunition
    /// (its use loads for the ammunition's own time, whatever the speed: how the client scales a reload is not traced) and the
    /// raised shield and Runic Reprieve (their shortest channel time, base_minimum_channel_time_ms). The charges and channels of OwnTime take a share of it, the same at every speed.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_skill_takes_the_time_its_record_tells_the_client()
    {
        string path = Path.Combine(Root(), "data", "poe2", "gems.json");
        if (!File.Exists(path)) return;
        var wrong = new List<string>();
        int timed = 0, cooled = 0;
        var idle = new HashSet<string>();
        string[] ownTime = ["ArcticCyclonePlayer", "BearRampagePlayer", "GatheringStormPlayer", "MountedChargePlayer", "PerfectDrawPlayer", "StampedePlayer", "StormhuntPlayer"];
        void Wrong(string what) { lock (wrong) wrong.Add(what); }
        Parallel.ForEach(Poe2Gems.Load(path).Gems.Where(g => g.Kind == Poe2Gems.SkillKind && !g.Name.Contains("DNT") && !g.Effect.Is("CrossbowAmmoSkill") && g.Effect.Id is not ("ShieldBlockPlayer" or "RunicReprievePlayer")).ToList(),
            new ParallelOptions { MaxDegreeOfParallelism = 8 }, gem =>
        {
            double share = 1;
            foreach (int speed in (int[])[0, 40, 90])
            {
                int[] hands = SkillsWestWorldPoe2.Hands(gem);
                int wieldable = hands.Length > 0 ? hands[0] : 5;
                var weapon = Weapon(wieldable, wieldable is Poe2Items.BowWieldable or Poe2Items.CrossbowWieldable ? 120 : 13);
                var session = InWorld(weapon, gem, null, [Zombie(1_000_000, 203, 200), Zombie(1_000_000, 206, 203)], inHand: true, two: hands.Length > 1,
                    speed == 0 ? [] : [("attack_speed_+%", 0, speed), ("base_cast_speed_+%", 0, speed), ("base_cooldown_speed_+%", SkillCooldownPoe2.BaseCooldownSpeedStat, speed)]);
                session.SetPools(ward: 100_000);
                // A skill that is used with Combo has it (Tempest Bell).
                if (gem.Effect.Sets is [var main, ..] && main.Stats.GetValueOrDefault("active_skill_required_number_of_combo_stacks") is > 0 and var combo)
                    foreach (var s in session.PlayerSkills) SkillsEastWorldPoe2.GiveCombo(session, s.Id, combo, 0);
                session.Handle(UseAt(3, 0), 0);
                for (double t = 0.05; t < 3 && session.LastPlayerAction is null; t += 0.05) session.Tick(t);
                if (session.LastPlayerAction is not { } action || session.PlayerSkills.FirstOrDefault(s => s.Id == action.SkillId) is not { } record)
                {
                    lock (idle) idle.Add(gem.Effect.Id);
                    continue;
                }
                int R(uint key) => record.RecordStats?.FirstOrDefault(s => s.Key == key).Value ?? 0;
                double? client = gem.Effect.Is("SummonsTotem") ? InstanceSessionPoe2.TotemPlacementBase / (1 + R(InstanceGemsPoe2.TotemPlacementSpeedStat) / 100.0)
                    : gem.Effect.Is("Attack") ? Poe2AttackTime.Seconds(R(Poe2AttackTime.MainHandTotalBaseAttackDurationStat), R(Poe2AttackTime.MainHandAttackSpeedStat))
                    : gem.Effect.Is("Spell") && R(InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat) is > 0 and var ms
                        ? ms / 1000.0 / ((1 + R(InstanceGemsPoe2.CombinedCastSpeedStat) / 100.0) * (1 + R(InstanceGemsPoe2.CombinedCastSpeedFinalStat) / 100.0)) : null;
                if (client is { } c)
                {
                    Interlocked.Increment(ref timed);
                    // The first use of an animal's skill turns the player, which the client adds after the speed (0x141d863a0).
                    if (session.Form != Poe2ShapeShiftForm.Human)
                        c += (gem.Effect.Sets ?? []).Sum(x => x.Stats.GetValueOrDefault("use_time_+_ms_if_shapeshift_required")) / 1000.0;
                    // Leap Slam and Molten Crash take their added time by the share of their 60 cells that they jump (0x141d85fa0), here 3, before the speed (0x141d858a0).
                    c += (gem.Effect is { Id: "LeapSlamPlayer" or "MoltenCrashPlayer", Sets: [var leap, ..] } ? leap.Stats.GetValueOrDefault("skill_added_attack_time_by_distance_ms") : 0) / 1000.0 * 3 / 60 / (1 + R(Poe2AttackTime.MainHandAttackSpeedStat) / 100.0);
                    if (ownTime.Contains(gem.Effect.Id))
                    {
                        if (speed == 0) share = action.Seconds / c;
                        c *= share;
                    }
                    if (Math.Abs(c - action.Seconds) > 0.005) Wrong($"{gem.Effect.Id} at {speed} %: client {c:0.000} s, server {action.Seconds:0.000} s");
                }
                for (double t = action.Start; t < action.Start + 5 && session.CooldownEnds(action.SkillId) is null; t += 0.05) session.Tick(t);
                if (record.CooldownMs > 0 && R(SkillCooldownPoe2.TotalCooldownCountStat) == 1 && session.CooldownEnds(action.SkillId) is { } ends)
                {
                    Interlocked.Increment(ref cooled);
                    double back = record.CooldownMs / 1000.0 / (1 + R(SkillCooldownPoe2.CooldownSpeedStat) / 100.0);
                    // Spent at the start, or at the contact.
                    if (ends - action.Start - back is < -0.005 or > 5) Wrong($"{gem.Effect.Id} at {speed} %: back after {back:0.000} s in the client, {ends - action.Start:0.000} s on the server");
                }
            }
        });
        output.WriteLine($"{timed} uses timed, {cooled} cooldowns, {wrong.Count} differ; not started: {string.Join(", ", idle.Order())}");
        foreach (string s in wrong) output.WriteLine(s);
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.True(timed > 700 && cooled >= 15, $"{timed} uses timed, {cooled} cooldowns");
    }

    static string Root()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "AGENTS.md"))) at = at.Parent;
        return at?.FullName ?? AppContext.BaseDirectory;
    }

    [Fact]
    public void Penetration_counts_from_the_capped_resistance_and_stops_at_nothing()
    {
        // 100 cold: what is left at 75 %, and at far more than 75 %, for the same penetration.
        int Dealt(int resistance, int penetration) => Lost(RulesStrike(100, resistance: resistance, penetration: penetration), 0, 500);
        foreach (int penetration in new[] { 0, 25, 60, 75, 200 })
        {
            int expected = 100 - Math.Max(0, 75 - penetration);
            Assert.Equal((penetration, expected, expected), (penetration, Dealt(75, penetration), Dealt(150, penetration)));
        }
        Assert.Equal((55, 55, 0), (Poe2CombatRules.Penetrated(Poe2CombatRules.CappedResistance(75), 20), Poe2CombatRules.Penetrated(Poe2CombatRules.CappedResistance(150), 20), Poe2CombatRules.Penetrated(75, 200)));
        Assert.Equal(120, Dealt(-20, 50));                    // a resistance below nothing is not lowered
    }

    [Fact]
    public void A_chills_strength_follows_the_damage_and_its_length_does_not()
    {
        (double Slow, double Lasts) Chill(int cold, int threshold)
        {
            var s = RulesStrike(cold, ailmentThreshold: threshold);
            return (Math.Round(s.MonsterChillSlow(0, 1), 9), Math.Round(Lasts(s, t => s.MonsterChillSlow(0, t) > 0), 2));
        }
        double length = Chill(49, 100).Lasts;
        Assert.InRange(length, 8, 8.6);
        foreach (var (cold, threshold, slow) in new[] { (30, 100, 0.30), (31, 100, 0.31), (49, 100, 0.49), (50, 100, 0.50), (51, 100, 0.50), (100, 100, 0.50), (100, 300, 0.333333333), (100, 250, 0.40), (60, 200, 0.30) })
            Assert.Equal((cold, threshold, slow, length), (cold, threshold, Chill(cold, threshold).Slow, Chill(cold, threshold).Lasts));
        Assert.Equal(0, RulesStrike(59, ailmentThreshold: 200).MonsterChillSlow(0, 1));        // 29.5 % is not rounded up to 30
    }

    [Fact]
    public void Two_poison_bursts_on_one_victim_leave_one_poison()
    {
        var more = new Dictionary<string, int> { ["number_of_additional_projectiles"] = 1 };
        Poe2Gems.Gem gem = Gem("Burst", BowTypes, Arrow, Set("Burst", ["base_is_projectile"]),
            Set("BurstCloud", [AttackFollowUpsPoe2.PoisonsWithoutHit, "poison_duration_is_skill_duration"], ("base_skill_effect_duration", 4000), ("active_skill_base_area_of_effect_radius", 15)));
        // Two struck by an arrow each and one behind them, which no arrow reaches.
        (double Dot, int Lost, double Until, bool Both) Survivor(int survivor, params (int X, int Y)[] at)
        {
            var s = InWorld(Bow, gem, more, 5000, at);
            s.Handle(UseAt(15, 0), 0);
            s.Handle(Release, 0.1);
            Run(s, 0, 2);
            double dot = s.MonsterSpellDot(survivor), until = 2;
            for (; s.MonsterSpellDot(survivor) > 0 && until < 12; until += 0.05) s.Tick(until);
            return (dot, Lost(s, survivor, 5000), Math.Round(until, 2), Enumerable.Range(0, at.Length).Where(i => i != survivor).All(i => Lost(s, i, 5000) > 150));
        }
        // The two arrows are at (215, 203) and (215, 197) after 15 cells.
        var both = Survivor(2, (215, 203), (215, 197), (223, 200));
        Assert.True(both.Both, both.ToString());
        Assert.Equal(both, Survivor(0, (223, 200), (215, 197), (215, 203)));
        // What one burst leaves (A_poison_burst_poisons_the_monsters_round_the_one_struck): 20 a second for four seconds.
        Assert.InRange(both.Dot, 15, 25);
        Assert.InRange(both.Lost, 60, 90);
        Assert.InRange(both.Until, 4, 5.5);
    }

    [Fact]
    public void A_gas_cloud_stays_where_its_first_victim_died()
    {
        var gas = Gem("Gas", [.. BowTypes, "GroundTargetedProjectile"], Arrow, Set("Gas", ["base_is_projectile", "projectiles_fire_at_ground"]),
            Set("GasCloud", [AttackFollowUpsPoe2.PoisonsWithoutHit], ("base_skill_effect_duration", 4000), ("active_skill_base_area_of_effect_radius", 18)));
        (double On, int At, double Off, int Lost) Walker(int life, double from)
        {
            var s = InWorld(Bow, gas, null, [Zombie(life, 235, 200), Zombie(5000, 300, 200)]);
            s.Handle(UseAt(35, 0), 0);
            s.Handle(Release, 0.1);
            Run(s, 0, 2);
            Assert.Equal(life == 1, s.MonsterLife(0) == 0);
            for (double t = 2; t < from; t += 0.05) s.Tick(t);
            var w = s.MonsterWalkOf(1);
            w.Speed = 30;
            w.Go((170, 200), from);
            double on = 0, off = 0;
            int at = 0;
            for (double t = from; t < 14; t += 0.05)
            {
                s.Tick(t);
                bool poisoned = s.MonsterSpellDot(1) > 0;
                if (poisoned && on == 0) (on, at) = (t, s.MonsterCell(1, t).X);
                if (!poisoned && on > 0 && off == 0) off = t;
            }
            return (Math.Round(on, 2), at, Math.Round(off, 2), Lost(s, 1, 5000));
        }
        var alive = Walker(5000, 2);
        Assert.Equal(alive, Walker(1, 2));
        Assert.InRange(alive.At, 217, 256);
        Assert.True(alive.Lost > 0);
        Assert.Equal((0, 0, 0, 0), Walker(1, 6));                       // the cloud is over by then
    }
}
