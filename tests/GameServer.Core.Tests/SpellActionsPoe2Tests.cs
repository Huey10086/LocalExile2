using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Part = GameServer.Core.Tests.SpellsPoe2Tests.Part;

namespace GameServer.Core.Tests;

/// <summary>What the client's own spell actions do beyond their shape (InstanceSessionPoe2.SpellActions.cs, .Spells.cs,
/// .Cooldowns.cs): the stats are gems.json's of build 27491293, the damage and the mana cost are the tests'.</summary>
public class SpellActionsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Release = Convert.FromHexString("01AC00");
    static readonly IReadOnlyList<GrantedSkillPoe2> WitchSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
    const string Witch = "Metadata/Characters/Int/IntFour";

    static Dictionary<string, int> S(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    static Dictionary<string, int> Moving(params (string, int)[] stats) => S([.. stats, ("can_perform_skill_while_moving", 1), ("movement_speed_+%_final_while_performing_action", -70),
        ("movement_speed_acceleration_+%_per_second_while_performing_action", 160), ("movement_speed_while_performing_action_locked_duration_%", 50)]);

    static Dictionary<string, int> Hit(string type, int damage) =>
        S(($"spell_minimum_base_{type}_damage", damage), ($"spell_maximum_base_{type}_damage", damage));

    // The Witch at (200, 200) with the gems in slots 0, 1, ..., and monsters that stand still.
    static InstanceSessionPoe2 InWorld(Poe2Gems.Gem[] gems, int life, params (int X, int Y)[] monsters) => InWorld(gems, life, [], monsters);

    static InstanceSessionPoe2 InWorld(Poe2Gems.Gem[] gems, int life, Poe2Items.ItemType[] hands, params (int X, int Y)[] monsters) =>
        InWorld(gems, life, hands, monsters, null);

    static InstanceSessionPoe2 InWorld(Poe2Gems.Gem[] gems, int life, Poe2Items.ItemType[] hands, (int X, int Y)[] monsters,
        Func<int, int, bool>? walkable)
    {
        gems = [.. gems.Select((g, i) => g with { Row = 900 + i })];
        var table = new Poe2Gems(gems, []);
        int[] slots = [.. gems.Select((g, i) => Poe2Gems.Encode(g.Row, 1, i))];
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 1000, ClassRow: 1,
            Skills: [.. WitchSkills, .. InstanceGemsPoe2.Skills(table, slots, InstanceGemsPoe2.HandOf(WitchSkills))]);
        var list = monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(m.X, m.Y, (uint)life, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3))).ToList();
        var session = new InstanceSessionPoe2(player, monsters: list, random: new Random(1), gems: slots, gemTable: table,
            itemTypes: hands.ToDictionary(h => h.Id),
            items: hands.Length == 0 ? null : hands.Select((h, i) => new SavedItem((uint)(Poe2Equipment.Weapon1Row + i + 1), 0, 0, h.Hash, 1)), walkable: walkable);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static InstanceSessionPoe2 InWorld(Poe2Gems.Gem gem, int life, params (int X, int Y)[] monsters) => InWorld([gem], life, monsters);

    static IReadOnlyList<byte[]> Cast(InstanceSessionPoe2 s, int dx, int dy, double now, int slot = 0, uint? target = null)
    {
        string use = "01A500" + InstanceGemsPoe2.GemSkillId(slot).ToString("X8")
            + (target is uint t ? "0400FF08" + t.ToString("X8") + (200 + dx).ToString("X8") + (200 + dy).ToString("X8")
                : "0400FF00" + dx.ToString("X8") + dy.ToString("X8"));
        var sent = s.Handle(Convert.FromHexString(use), now);
        s.Handle(Release, now);
        return sent;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to)
    {
        for (double t = from; t <= to + 1e-9; t += 0.033) s.Tick(t);
    }

    // The times a monster loses life, and how much, over [from, to].
    static List<(double At, int Damage)> Losses(InstanceSessionPoe2 s, int monster, double from, double to)
    {
        var list = new List<(double, int)>();
        int life = s.MonsterLife(monster);
        for (double t = from; t <= to + 1e-9; t += 0.01)
        {
            s.Tick(t);
            if (s.MonsterLife(monster) is var now && now < life) list.Add((t, life - now));
            life = s.MonsterLife(monster);
        }
        return list;
    }

    // ---- the range of the action ----

    static readonly Poe2Gems.Gem FrostBomb = SpentAt(2, SpellsPoe2Tests.SpellGem("FrostBombPlayer",      // 2: its ActiveSkills row's
        ["Spell", "Area", "Cold", "Orb", "Cooldown", "UsableWhileMoving"], 800,
        [new("FrostBombPlayer", ["is_area_damage"], Moving(("active_skill_base_area_of_effect_radius", 24), ("base_skill_detonation_time", 4000),
            ("spell_maximum_action_distance_+%", 400)), Hit("cold", 10))], mana: 0, cooldownMs: 6000, uses: 1));

    static Poe2Gems.Gem SpentAt(int rule, Poe2Gems.Gem gem) => gem with { Effect = gem.Effect with { CooldownAt = rule } };

    static readonly Poe2Gems.Gem Bolt = SpellsPoe2Tests.SpellGem("LightningBoltPlayer", ["Spell", "Area", "Lightning"], 850,
        [new("LightningBoltPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 8)), Hit("lightning", 10))], mana: 0);

    [Fact]
    public void A_frost_bomb_lands_as_far_away_as_its_action_reaches()
    {
        var s = InWorld(FrostBomb, 100, (500, 200));

        Cast(s, 300, 0, 0);
        Run(s, 0.033, 5);

        Assert.Equal(90, s.MonsterLife(0));
    }

    [Fact]
    public void A_spell_aimed_beyond_its_range_lands_at_120_cells()
    {
        var s = InWorld(Bolt, 100, (320, 200), (350, 200), (270, 200));

        Cast(s, 150, 0, 0);
        Run(s, 0.033, 1);

        Assert.Equal([90, 100, 100], new[] { s.MonsterLife(0), s.MonsterLife(1), s.MonsterLife(2) });
    }

    // ---- the cooldown at the contact ----

    [Fact]
    public void Frost_Bombs_cooldown_begins_at_the_contact_of_its_cast()
    {
        var s = InWorld(FrostBomb, 100, (240, 200));
        s.PlayerClips = Poe2PlayerClips.Parse($$$"""
            {
              "animations": {"FrostBomb": [299, true]}, "effects": {"FrostBombPlayer": "FrostBomb"}, "stances": [],
              "classes": {"{{{Witch}}}": "IntFour.act"}, "characters": {"IntFour.act": {"Unarmed": {"FrostBomb": 0 } } },
              "chains": [[[{"clip": "bomb|01"}]]], "clips": {"bomb|01": {"length": 800, "contact": [240]}}
            }
            """);
        uint skill = InstanceGemsPoe2.GemSkillId(0);

        Assert.NotEmpty(Cast(s, 40, 0, 0));
        s.Tick(0.2);
        Assert.Null(s.CooldownEnds(skill));
        s.Tick(0.25);
        Assert.Equal(6.24, s.CooldownEnds(skill)!.Value, 3);

        Run(s, 0.3, 6.1);
        Assert.Empty(Cast(s, 40, 0, 6.1));
        Assert.NotEmpty(Cast(s, 40, 0, 6.25));
    }

    // ---- Orb of Storms ----

    static readonly Poe2Gems.Gem OrbOfStorms = Kind(SpellsPoe2Tests.SpellGem("OrbOfStormsPlayer",
        ["Spell", "Lightning", "Area", "Chains", "Orb", "Limit", "Duration", "Sustained"], 800,
        [new("OrbOfStormsPlayer", [], S(("arc_chain_distance", 35), ("active_skill_base_area_of_effect_radius", 56),
            ("active_skill_base_secondary_area_of_effect_radius", 36), ("orb_of_storms_base_maximum_number_of_orbs", 1),
            ("orb_of_storms_minimum_placement_range_%", 25), ("orb_of_storms_maximum_placement_range_%", 75),
            ("base_skill_effect_duration", 12000), ("orb_of_storms_maximum_number_of_hits", 6),
            ("orb_of_storms_base_bolt_frequency_ms", 4000)), Hit("lightning", 5))], mana: 0), Poe2SkillRecordStats.StormCloudKind);

    static Poe2Gems.Gem Kind(Poe2Gems.Gem gem, string activeSkill) => gem with { Effect = gem.Effect with { ActiveSkill = activeSkill } };

    [Fact]
    public void An_orb_of_storms_aimed_too_far_is_placed_27_cells_away()
    {
        var s = InWorld(OrbOfStorms, 1000);

        Cast(s, 60, 0, 0);
        Run(s, 0.033, 1);

        Assert.Equal([(227, 200)], s.SpellOrbs);
    }

    [Fact]
    public void An_orb_of_storms_ends_as_soon_as_its_caster_passes_the_leash()
    {
        var s = InWorld(OrbOfStorms, 1000);
        Cast(s, -20, 0, 0);
        Run(s, 0.033, 1);
        Assert.Single(s.SpellOrbs);

        // East at 37 cells a second: 144 cells (4 x 36) from the orb at (180, 200) at 4.35 s, before its next bolt at 4.53 s.
        s.Handle(Convert.FromHexString("00630080B400000000"), 1);
        Run(s, 1.033, 4.2);
        Assert.Single(s.SpellOrbs);
        Run(s, 4.233, 4.46);
        Assert.Empty(s.SpellOrbs);
    }

    // ---- storms ----

    static Poe2Gems.Gem Thunderstorm(int variance = 0, int prevention = 0) => SpellsPoe2Tests.SpellGem("ThunderstormPlayer",
        ["Spell", "Area", "Duration", "Lightning", "Storm"], 900,
        [new("ThunderstormPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 23),
            ("active_skill_base_secondary_area_of_effect_radius", 8), ("lightning_storm_max_number_of_storms", 1), ("lightning_storm_hit_frequency_ms", 350),
            ("lightning_storm_hit_frequency_variance_ms", variance), ("lightning_storm_hit_prevention_duration_ms", prevention),
            ("base_skill_effect_duration", 12000)), Hit("lightning", 1))], mana: 0);

    [Fact]
    public void A_second_thunderstorm_ends_the_first()
    {
        var s = InWorld(Thunderstorm(), 1000, (240, 200), (200, 260));

        Cast(s, 40, 0, 0);
        Run(s, 0.033, 2);
        Assert.Equal([(240, 200)], s.SpellStorms);
        Assert.True(s.MonsterLife(0) < 1000);
        Cast(s, 0, 60, 2);
        Run(s, 2.033, 3);
        Assert.Equal([(200, 260)], s.SpellStorms);

        int first = s.MonsterLife(0);
        Run(s, 3.033, 8);
        Assert.Equal(first, s.MonsterLife(0));
        Assert.True(s.MonsterLife(1) < 1000);
    }

    // "Enemies in your Storms have -25% to all Elemental Resistances": while the storm lasts, those inside it, elements only.
    [Fact]
    public void Enemies_in_a_storm_have_less_elemental_resistance()
    {
        var s = InWorld(Thunderstorm(), 1_000_000, (240, 200), (200, 330));
        s.CombatRules = true;
        double Taken(int i, Poe2SkillKinds.Element e, double t) => s.MonsterTakenMore(i, e, t);
        double plain = Taken(0, Poe2SkillKinds.Element.Fire, 0);
        s.BonusPlayerStats["enemies_in_your_storms_have_resist_all_elements_%"] = -25;
        Assert.Equal(plain, Taken(0, Poe2SkillKinds.Element.Fire, 0), 6);   // no storm yet

        Cast(s, 40, 0, 0);
        Run(s, 0.033, 2);
        Assert.Single(s.SpellStorms);
        foreach (var e in new[] { Poe2SkillKinds.Element.Fire, Poe2SkillKinds.Element.Cold, Poe2SkillKinds.Element.Lightning })
        {
            Assert.Equal(plain + 0.25, Taken(0, e, 2), 6);
            Assert.Equal(plain, Taken(1, e, 2), 6);
        }
        Assert.Equal(plain, Taken(0, Poe2SkillKinds.Element.Chaos, 2), 6);
        Assert.Equal(plain, Taken(0, Poe2SkillKinds.Element.Physical, 2), 6);

        Run(s, 2.033, 14);
        Assert.Empty(s.SpellStorms);
        Assert.Equal(plain, Taken(0, Poe2SkillKinds.Element.Fire, 14), 6);
    }

    // Tornado has no bolts, only its damage over time: the circle is the storm. Profane Ritual's is none.
    [Theory]
    [InlineData("Storm", 0.25)]
    [InlineData("Fire", 0)]
    public void A_circle_of_damage_over_time_is_a_storm_by_its_type(string type, double less)
    {
        var circle = SpellsPoe2Tests.SpellGem("TornadoPlayer", ["Spell", "Area", "Duration", "Physical", type], 500,
            [new("TornadoPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 20), ("base_skill_effect_duration", 6000)),
                S(("base_physical_damage_to_deal_per_minute", 600)))], mana: 0);
        var s = InWorld(circle, 1_000_000, (240, 200));
        s.CombatRules = true;
        s.BonusPlayerStats["enemies_in_your_storms_have_resist_all_elements_%"] = -25;
        double plain = s.MonsterTakenMore(0, Poe2SkillKinds.Element.Cold, 0);
        Cast(s, 40, 0, 0);
        Run(s, 0.033, 2);
        Assert.Equal(1, s.SpellGroundEffects);
        Assert.Equal(plain + less, s.MonsterTakenMore(0, Poe2SkillKinds.Element.Cold, 2), 6);
    }

    [Fact]
    public void Icestorm_keeps_three_storms()
    {
        var icestorm = SpellsPoe2Tests.SpellGem("IcestormPlayer", ["Spell", "Area", "Duration", "Cold", "Storm"], 500,
            [new("IcestormPlayer", ["is_area_damage"], S(("fire_storm_fireball_delay_ms", 150), ("icestorm_max_number_of_storms", 3),
                ("base_skill_effect_duration", 6000), ("active_skill_base_area_of_effect_radius", 9),
                ("active_skill_base_secondary_area_of_effect_radius", 26)), Hit("cold", 1))], mana: 0);
        var s = InWorld(icestorm, 1000);

        for (int i = 0; i < 4; i++)
        {
            Cast(s, 40 + 10 * i, 0, i);
            Run(s, i + 0.033, i + 0.9);
        }

        Assert.Equal([(250, 200), (260, 200), (270, 200)], s.SpellStorms);
    }

    [Fact]
    public void A_thunderstorm_strikes_at_varying_times_and_spares_a_monster_it_has_just_struck()
    {
        var s = InWorld(Thunderstorm(variance: 150, prevention: 500), 1000, (240, 200));
        Cast(s, 40, 0, 0);

        var gaps = Losses(s, 0, 0.01, 12).Select(l => l.At).ToList() is var at
            ? at.Zip(at.Skip(1), (a, b) => b - a).ToList() : [];

        Assert.True(gaps.Count > 10);
        Assert.All(gaps, g => Assert.True(g >= 0.489, $"{g}"));
        Assert.True(gaps.Max() - gaps.Min() > 0.05);
    }

    // ---- Contagion ----

    [Fact]
    public void Contagion_afflicts_the_one_enemy_nearest_the_aim()
    {
        var contagion = SpellsPoe2Tests.SpellGem("ContagionPlayer", ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 1000,
            [new("ContagionPlayer", [], S(("base_skill_effect_duration", 5000), ("active_skill_base_area_of_effect_radius", 17)),
                S(("base_chaos_damage_to_deal_per_minute", 1170)))], mana: 0);
        var s = InWorld(contagion, 1000, (235, 200), (240, 200), (245, 200));

        Cast(s, 40, 0, 0);
        Run(s, 0.033, 2);

        Assert.Equal([false, true, false], Enumerable.Range(0, 3).Select(i => s.MonsterSpellDot(i) > 0));
    }

    // ---- Ember Fusillade ----

    static readonly Poe2Gems.Gem Embers = SpellsPoe2Tests.SpellGem("EmberFusilladePlayer", ["Spell", "Fire", "Projectile", "Duration"], 400,
        [new("EmberFusilladePlayer", ["base_is_projectile"], S(("base_skill_effect_duration", 1300), ("blazing_cluster_delay_between_projectiles_ms", 100),
            ("blazing_cluster_subsequent_targeting_radius", 30), ("ember_fusillade_damage_+%_final_per_ember_fired", 5)), Hit("fire", 100),
            S(("blazing_cluster_maximum_number_of_projectiles_allowed", 6)))], mana: 0);

    [Fact]
    public void An_ember_hovers_for_its_duration_before_it_leaves()
    {
        var s = InWorld(Embers, 10000, (230, 200));

        Cast(s, 30, 0, 0, target: s.MonsterId(0));
        Run(s, 0.033, 1.5);
        Assert.Equal((1, 10000), (s.SpellEmbersHovering, s.MonsterLife(0)));
        Run(s, 1.533, 1.9);                                                   // released at 0.27 s, 1.3 s above the player

        Assert.Equal((0, 9900), (s.SpellEmbersHovering, s.MonsterLife(0)));
    }

    [Fact]
    public void Embers_leave_one_after_another_each_stronger_and_at_another_enemy()
    {
        var s = InWorld(Embers, 10000, (230, 200), (230, 220), (230, 300));

        for (int i = 0; i < 3; i++) Cast(s, 30, 0, i * 0.4, target: s.MonsterId(0));
        Run(s, 1.2, 2.3);
        Assert.Equal(3, s.SpellEmbersHovering);                                // each cast begins the duration again
        Run(s, 2.333, 3);

        // The first at the target, the second at the other one within 30 cells, the third at the target again.
        Assert.Equal([10000 - 100 - 110, 10000 - 105, 10000], Enumerable.Range(0, 3).Select(s.MonsterLife));
    }

    [Fact]
    public void No_more_embers_hover_than_the_gems_limit()
    {
        var s = InWorld(Embers, 10000, (230, 200));

        for (int i = 0; i < 8; i++) { Cast(s, 30, 0, i * 0.4); s.Tick(i * 0.4 + 0.39); }

        Assert.Equal(6, s.SpellEmbersHovering);
    }

    // ---- Hexblast ----

    static readonly Poe2Gems.Gem Hexblast = SpellsPoe2Tests.SpellGem("HexblastPlayer", ["Spell", "Area", "Chaos"], 1000,
        [new("HexblastPlayer", ["is_area_damage"], S(("hexblast_maximum_number_of_explosions", 10), ("active_skill_base_area_of_effect_radius", 20),
            ("active_skill_base_secondary_area_of_effect_radius", 20), ("hexblast_damage_+%_final_while_curse_is_50%_expired", 200),
            ("hexblast_area_of_effect_+%_final_while_curse_is_50%_expired", 100)), Hit("chaos", 100))], mana: 0);

    static readonly Poe2Gems.Gem Enfeeble = new("Metadata/Items/Gems/SkillGemEnfeeble", 901, "Enfeeble", 1, 2, 3, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
        new Poe2Gems.Effect(100, "EnfeeblePlayer", 4, "EnfeeblePlayer", "EnfeeblePlayer", CastMs: 700, Types: ["Spell", "Area", "AppliesCurse"]),
        [new Poe2Gems.Level(1, 7000, [8000u], new Poe2Gems.Combat(0, 0, [])
        {
            Stats = new Dictionary<string, int> { ["curse_delay_duration_ms"] = 1500, ["base_skill_effect_duration"] = 6000,
                ["active_skill_base_area_of_effect_radius"] = 15, ["base_skill_buff_damage_+%_final_to_apply"] = -20 },
        })]);

    [Theory]
    [InlineData(2.5, 100)]                                                     // more than half of the 6 s is left
    [InlineData(5.5, 300)]
    public void Hexblast_detonates_the_curse_and_deals_more_when_it_is_half_over(double at, int damage)
    {
        var s = InWorld([Hexblast, Enfeeble], 10000, (240, 200));
        Cast(s, 40, 0, 0, slot: 1);
        Run(s, 0.033, at - 0.05);
        Assert.Equal(["EnfeeblePlayer"], s.MonsterDebuffs(0, at));

        Cast(s, 40, 0, at);
        Run(s, at + 0.033, at + 1);

        Assert.Equal(10000 - damage, s.MonsterLife(0));
        Assert.Empty(s.MonsterDebuffs(0, at + 1));
    }

    [Fact]
    public void Hexblast_does_nothing_to_enemies_without_a_curse()
    {
        var s = InWorld(Hexblast, 10000, (240, 200), (245, 200));

        Cast(s, 40, 0, 0);
        Run(s, 0.033, 1);

        Assert.Equal((10000, 10000), (s.MonsterLife(0), s.MonsterLife(1)));
    }

    // ---- Lightning Conduit, Comet ----

    static readonly Poe2Gems.Gem Conduit = SpellsPoe2Tests.SpellGem("LightningConduitPlayer", ["Spell", "Area", "Lightning"], 2400,
        [new("LightningConduitPlayer", [], S(("range_backflip_conditional_distance", 30), ("active_skill_base_area_of_effect_radius", 100)),
            Hit("lightning", 10))], mana: 0);

    static readonly Poe2Gems.Gem Comet = SpellsPoe2Tests.SpellGem("CometPlayer", ["Spell", "Area", "Cold"], 2400,
        [new("CometPlayer", ["is_area_damage"], S(("range_backflip_conditional_distance", 30), ("comet_fall_time_ms", 550),
            ("active_skill_base_area_of_effect_radius", 28)), Hit("cold", 10))], mana: 0);

    [Fact]
    public void Lightning_Conduit_strikes_in_a_cone_60_degrees_to_each_side_of_the_aim()
    {
        // Ahead, behind, 45 degrees and 76 degrees off.
        var s = InWorld(Conduit, 100, (240, 200), (160, 200), (230, 230), (210, 240));

        Cast(s, 40, 0, 0);
        Run(s, 0.033, 2.5);

        Assert.Equal([90, 100, 90, 100], Enumerable.Range(0, 4).Select(s.MonsterLife));
    }

    // 200 units are 18.4 cells; the clip for 2.4 s is 2.5 s long and moves from 1.40008 to 2.24898 s of it.
    [Theory]
    [InlineData("CometPlayer", 10, 182)]
    [InlineData("CometPlayer", 40, 200)]
    [InlineData("LightningConduitPlayer", 10, 182)]
    public void A_spell_aimed_close_makes_the_caster_jump_back(string effect, int aim, int x)
    {
        var s = InWorld(effect == "CometPlayer" ? Comet : Conduit, 100);

        Cast(s, aim, 0, 0);
        Run(s, 0.033, 1.3);
        Assert.Equal((200, 200), s.PlayerCellAt(1.3));
        Run(s, 1.333, 2.4);

        Assert.Equal((x, 200), s.PlayerCellAt(2.4));
    }

    // A body that closes both of the first two cells of the way back holds him (0x142336a30), also one ahead of him: the lab's Comet beside a monster
    // stayed. Its size is 3 and his 4, so it closes what is nearer than 7 cells.
    [Theory]
    [InlineData(4, 200)]        // the cells behind him are 5 and 6 away
    [InlineData(5, 182)]        // 6 and 7
    [InlineData(10, 182)]
    public void Beside_an_enemy_the_caster_does_not_jump_back(int away, int x)
    {
        var s = InWorld([Comet], 1000, (200 + away, 200));

        Cast(s, away, 0, 0, target: s.MonsterId(0));
        Run(s, 0.033, 2.4);

        Assert.Equal((x, 200), s.PlayerCellAt(2.4));
    }

    // The clips' move event has the collision mode Everything: the client cuts the jump's line at the last open cell
    // (0x142336950, 0x142339130) and searches no path, unlike a roll's, so it does not slide along the wall.
    [Theory]
    [InlineData(10, 0, 192, 192, 200)]   // Straight at the wall x < 192.
    [InlineData(10, 10, 195, 195, 195)]     // Aslant at the wall x < 195: a slide would go on to y 187.
    [InlineData(10, 0, 200, 200, 200)]      // With the wall at his back he stays.
    public void A_wall_stops_the_jump_back_where_it_meets_it(int dx, int dy, int wallX, int x, int y)
    {
        var s = InWorld([Comet], 100, [], [], (cx, _) => cx >= wallX);

        Cast(s, dx, dy, 0);
        Run(s, 0.033, 2.4);

        Assert.Equal((x, y), s.PlayerCellAt(2.4));
    }

    // Skyfall is played as a minion raise (gems.json: "minion", the types Spell and Minion).
    [Theory]
    [InlineData(10, 182)]
    [InlineData(40, 200)]
    public void Skyfall_aimed_close_makes_the_caster_jump_back(int aim, int x)
    {
        var skyfall = SpellsPoe2Tests.SpellGem("SkyfallPlayer", ["Spell", "Hit", "Area", "Minion", "CreatesMinion", "Duration"], 2400,
            [new("SkyfallPlayer", ["is_area_damage"], S(("range_backflip_conditional_distance", 30), ("comet_fall_time_ms", 470)), Hit("cold", 10))], mana: 0);
        var s = InWorld(skyfall with { Effect = skyfall.Effect with { Minion = true } }, 100);

        Assert.True(Started(Cast(s, aim, 0, 0)));
        Run(s, 0.033, 1.3);
        Assert.Equal((200, 200), s.PlayerCellAt(1.3));
        Run(s, 1.333, 2.4);

        Assert.Equal((x, 200), s.PlayerCellAt(2.4));
    }

    static readonly Poe2Items.ItemType Sceptre = new("Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1", 2242, "Rattling Sceptre",
        3978822596, 2, 3, 1, 49248, ["Base"], ItemClass: 32, Stance: 13, Wieldable: 13, ClassName: "Sceptre");
    static readonly Poe2Items.ItemType Focus = new("Metadata/Items/Armours/Focii/FourFocus1", 2575, "Twig Focus",
        1900714622, 2, 3, 1, 22055, ["Base"], ItemClass: 81, Stance: 11, Wieldable: 19, ClassName: "Focus");

    [Fact]
    public void With_a_sceptre_and_a_focus_the_caster_does_not_jump_back()
    {
        foreach (var (hands, x) in new[] { (new[] { Sceptre, Focus }, 200), (new[] { Sceptre }, 182) })
        {
            var s = InWorld([Comet], 100, hands);
            Assert.All(hands.Index(), h => Assert.Equal(h.Item.Hash, s.Worn[(byte)(Poe2Equipment.Weapon1Row + h.Index)].Single().Item.TypeHash));

            Cast(s, 10, 0, 0);
            Run(s, 0.033, 2.4);

            Assert.Equal((x, 200), s.PlayerCellAt(2.4));
        }
    }

    // The move events of comet.atl's and lightning_conduit.atl's _moving clips in each stance of Character.act (27491293).
    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, 11, true)]
    [InlineData(1, null, true)]
    [InlineData(1, 11, false)]
    [InlineData(1, 13, false)]
    [InlineData(2, 11, true)]
    [InlineData(2, 13, true)]
    [InlineData(3, 9, true)]
    [InlineData(3, 11, false)]
    [InlineData(3, 13, false)]
    [InlineData(7, 11, false)]
    [InlineData(5, null, true)]
    [InlineData(10, 11, false)]
    [InlineData(10, 13, false)]
    [InlineData(10, 15, true)]
    [InlineData(13, null, true)]
    [InlineData(13, 9, true)]
    [InlineData(13, 11, false)]
    [InlineData(20, null, false)]
    public void The_jump_back_depends_on_the_hands(int? main, int? off, bool moves) =>
        Assert.Equal(moves, InstanceSessionPoe2.BackflipMoves(main, off));

    // ---- Power Siphon ----

    [Fact]
    public void Power_Siphon_strikes_only_its_target_and_only_in_culling_range()
    {
        var siphon = SpellsPoe2Tests.SpellGem("PowerSiphonPlayer", ["Spell", "Hit", "Physical"], 700,
            [new("PowerSiphonPlayer", ["active_skill_show_cull_range", "spells_have_culling_strike"], [], Hit("physical", 3))], mana: 0);
        var both = InWorld([siphon, Bolt with { Levels = Big.Levels }], 1000, (230, 200), (232, 200));

        Cast(both, 30, 0, 0, target: both.MonsterId(0));
        Run(both, 0.033, 1);
        Assert.Equal(1000, both.MonsterLife(0));                               // full life

        Cast(both, 30, 0, 1, slot: 1);
        Run(both, 1.033, 2);
        Assert.Equal((250, 250), (both.MonsterLife(0), both.MonsterLife(1)));  // a normal monster's culling range is 30 %
        Cast(both, 30, 0, 2, target: both.MonsterId(0));
        Run(both, 2.033, 3);

        Assert.Equal((0, 250), (both.MonsterLife(0), both.MonsterLife(1)));
    }

    static readonly Poe2Gems.Gem Big = SpellsPoe2Tests.SpellGem("LightningBoltPlayer", ["Spell", "Area", "Lightning"], 850,
        [new("LightningBoltPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 8)), Hit("lightning", 750))], mana: 0);

    // ---- casting on the move ----

    static Poe2Gems.Gem Spark => SpellsPoe2Tests.SpellGem("SparkPlayer", ["Spell", "Projectile", "Lightning", "UsableWhileMoving"], 700,
        [new("SparkPlayer", ["base_is_projectile"], Moving(("base_skill_effect_duration", 2000)), Hit("lightning", 1))], mana: 0);

    [Fact]
    public void The_record_of_a_spell_cast_on_the_move_carries_its_slowdown()
    {
        var record = InstanceGemsPoe2.Skill(Spark, 1, 0)!;
        (uint, int)[] slowdown = [(Protocol.Poe2Build.Stat(0x460e), -70), (Protocol.Poe2Build.Stat(0x4650), 160), (Protocol.Poe2Build.Stat(0x4d0b), 50)];

        if (Poe2Build.Is100) Assert.All(slowdown, s => Assert.Contains(s, record.RecordStats!));
        else Assert.DoesNotContain(record.RecordStats!, s => slowdown.Contains(s));
    }

    [Fact]
    public void The_player_walks_slower_during_a_cast_on_the_move()
    {
        if (!Poe2Build.Is100) return;
        var s = InWorld(Spark, 100);
        s.Handle(Convert.FromHexString("00630080B400000000"), 0);
        Cast(s, 100, 0, 0);
        Run(s, 0.033, 0.7);

        // Poe2ActionPace: towards 30 % by 160 points a second until 0.35 s (44 % there), back up from there, and whole at the
        // contact (0.467 s, SpellReleasePoint): 0.252 + 0.062 + 0.233 s of the walk at 37 cells a second, 20.2 cells.
        Assert.InRange(s.PlayerCellAt(0.7).X, 219, 221);
        int slow = s.PlayerCellAt(0.7).X;
        Run(s, 0.733, 1.7);
        Assert.InRange(s.PlayerCellAt(1.7).X - slow, 36, 38);
    }

    // ---- Incinerate's fuel ----

    // The main set's stats of gems.json that matter here: 1000 fuel to begin, 5000 at most, 7 a point of mana.
    static readonly Poe2Gems.Gem Incinerate = SpellsPoe2Tests.SpellGem("IncineratePlayer", ["Spell", "Fire", "Channel", "Area", "DamageOverTime"], 250,
        [new("IncineratePlayer", ["is_area_damage"], S(("active_skill_cone_angle", 20), ("active_skill_base_area_of_effect_radius", 58),
            ("incinerate_maximum_stages", 1), ("incinerate_minimum_fuel_to_use", 1000), ("incinerate_maximum_fuel", 5000)), Hit("fire", 3),
            S(("incinerate_fuel_gain_per_mana_spent", 7)))], mana: 0);

    static Poe2Gems.Gem Costing(int mana) => SpellsPoe2Tests.SpellGem("LightningBoltPlayer", ["Spell", "Area", "Lightning"], 850,
        [new("LightningBoltPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 8)), Hit("lightning", 1))], mana: mana);

    static byte[] Hold(int slot, int dx, int dy) =>
        Convert.FromHexString("01A500" + InstanceGemsPoe2.GemSkillId(slot).ToString("X8") + "0400FF00" + dx.ToString("X8") + dy.ToString("X8"));

    static bool Started(IEnumerable<byte[]> sent) => sent.Any(m => Convert.ToHexString(m, 0, 2) == "01C8");

    [Fact]
    public void Incinerate_needs_the_fuel_that_mana_spent_on_skills_gives()
    {
        uint id = InstanceGemsPoe2.GemSkillId(0);
        var s = InWorld([Incinerate, Costing(100)], 100_000, (230, 200));
        Assert.False(Started(Cast(s, 30, 0, 0)));                              // none at first
        Cast(s, 30, 0, 1, slot: 1);
        Assert.Equal(700, s.SkillFuel(id));
        Run(s, 1.033, 2);
        Assert.False(Started(Cast(s, 30, 0, 2)));                              // 700 of the 1000 it needs
        Cast(s, 30, 0, 3, slot: 1);
        Assert.Equal(1400, s.SkillFuel(id));
        Run(s, 3.033, 4);
        Assert.True(Started(Cast(s, 30, 0, 4)));
    }

    [Fact]
    public void Incinerate_holds_5000_fuel_at_most()
    {
        var s = InWorld([Incinerate, Costing(900)], 100_000, (230, 200));
        Cast(s, 30, 0, 0, slot: 1);
        Assert.Equal(5000, s.SkillFuel(InstanceGemsPoe2.GemSkillId(0)));
    }

    [Fact]
    public void Incinerate_burns_1000_fuel_a_second_and_ends_without()
    {
        uint id = InstanceGemsPoe2.GemSkillId(0);
        var s = InWorld([Incinerate, Costing(300)], 100_000, (230, 200));
        Cast(s, 30, 0, 0, slot: 1);                                            // 2100: 2.1 s of use
        Run(s, 0.033, 1);
        Assert.True(Started(s.Handle(Hold(0, 30, 0), 1)));
        Run(s, 1.033, 2);
        Assert.InRange(s.SkillFuel(id), 1050, 1170);
        Run(s, 2.033, 3.2);
        Assert.Equal(0, s.SkillFuel(id));
        int life = s.MonsterLife(0);
        Assert.True(life < 100_000);
        Run(s, 3.233, 5);
        Assert.Equal(life, s.MonsterLife(0));                                  // no more flames, the button held all that time
        s.Handle(Release, 5);
        Run(s, 5.033, 6);
        Assert.False(Started(Cast(s, 30, 0, 6)));
    }

    // Incinerate held from 1 s with 4900 fuel.
    static InstanceSessionPoe2 Burning(out uint id)
    {
        id = InstanceGemsPoe2.GemSkillId(0);
        var s = InWorld([Incinerate, Costing(700)], 100_000, (230, 200));
        Cast(s, 30, 0, 0, slot: 1);
        Run(s, 0.033, 1);
        Assert.True(Started(s.Handle(Hold(0, 30, 0), 1)));
        Run(s, 1.033, 1.5);
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Incinerate_burns_no_fuel_while_the_client_is_paused(bool ticks)
    {
        var s = Burning(out uint id);
        s.Handle(Convert.FromHexString("01FF0001"), 1.5);
        int life = s.MonsterLife(0);
        if (ticks) Run(s, 1.533, 4.49);
        Assert.Equal(life, s.MonsterLife(0));
        s.Handle(Convert.FromHexString("01FF0000"), 4.5);
        s.Tick(4.5);
        Assert.InRange(s.SkillFuel(id), 4399, 4401);
        Run(s, 4.533, 5.5);
        Assert.InRange(s.SkillFuel(id), 3390, 3440);                            // and goes on after it
    }

    [Fact]
    public void A_dodge_roll_ends_Incinerates_burn_and_the_hold_starts_it_again()
    {
        var s = Burning(out uint id);
        s.Handle(Convert.FromHexString("01A500000001030400FF000000000000000010"), 1.5);
        Assert.True(s.Rolling(2.45));
        Assert.Contains(s.Tick(1.533), m => m[0] == 3 && m[1] == 0);            // the client is told what is left
        Run(s, 1.566, 2.45);
        Assert.InRange(s.SkillFuel(id), 4399, 4401);

        var sent = new List<byte[]>();
        for (double t = 2.483; t <= 3.5; t += 0.033) sent.AddRange(s.Tick(t));
        Assert.Single(sent, m => Convert.ToHexString(m, 0, 2) == "01C8");       // the client's channel was gone
        Assert.InRange(s.SkillFuel(id), 3390, 3460);
    }

    [Fact]
    public void After_a_dodge_roll_Incinerate_needs_its_minimum_fuel_again()
    {
        uint id = InstanceGemsPoe2.GemSkillId(0);
        var s = InWorld([Incinerate, Costing(200)], 100_000, (230, 200));
        Cast(s, 30, 0, 0, slot: 1);                                            // 1400
        Run(s, 0.033, 1);
        s.Handle(Hold(0, 30, 0), 1);
        Run(s, 1.033, 1.6);
        s.Handle(Convert.FromHexString("01A500000001030400FF000000000000000010"), 1.6);
        Run(s, 1.633, 4);
        Assert.InRange(s.SkillFuel(id), 799, 801);
        Assert.Null(s.HeldSkillId);
    }

    // A zombie in reach whose first swing, at 3 s, stuns the player (heavily, 60 of 100 life: as HeldSkillsPoe2Tests) or
    // freezes it (cold).
    static InstanceSessionPoe2 AttackedAt3(bool cold)
    {
        Poe2Gems.Gem[] gems = [Incinerate with { Row = 900 }, Costing(700) with { Row = 901 }];
        var table = new Poe2Gems(gems, []);
        int[] slots = [Poe2Gems.Encode(900, 1, 0), Poe2Gems.Encode(901, 1, 1)];
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 1000, ClassRow: 1,
            Skills: [.. WitchSkills, .. InstanceGemsPoe2.Skills(table, slots, InstanceGemsPoe2.HandOf(WitchSkills))]);
        const string id = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        var variety = new Poe2Monsters.Variety(id, 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 6000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 100_000, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(60, 60, 6000, 7, 21391, 26777));
        var s = new InstanceSessionPoe2(player, monsters: [zombie], random: new Random(1), gems: slots, gemTable: table)
            { StunMessages = !cold, PlayerHeavyStunnableOverride = true, PlayerAilments = cold, AilmentRandom = new Random(5) };
        if (cold) s.HitTypes = new([.. Enumerable.Repeat((40, 20), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
            { [id] = new(new("Test", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Cold] = 100 }, new Dictionary<string, int>()), null) });
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        s.Tick(0);
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stun_or_a_freeze_ends_Incinerates_burn_until_it_is_over(bool cold)
    {
        uint id = InstanceGemsPoe2.GemSkillId(0);
        var s = AttackedAt3(cold);
        Cast(s, 30, 0, 0.1, slot: 1);
        Run(s, 0.133, 1);
        s.Handle(Hold(0, 30, 0), 1);
        bool Out(double at) => cold ? s.PlayerFrozen(at) : s.PlayerHeavyStunned(at);
        double t = 1;
        while (!Out(t) && t < 5) s.Tick(t += 0.033);
        Assert.True(Out(t));
        int fuel = s.SkillFuel(id), life = s.MonsterLife(0);
        Run(s, t + 0.033, t + 1.5);
        Assert.True(Out(t + 1.5));
        Assert.Equal((fuel, life), (s.SkillFuel(id), s.MonsterLife(0)));
        Assert.Equal(id, s.HeldSkillId);
        while (Out(t)) s.Tick(t += 0.033);
        Run(s, t + 0.033, t + 0.5);
        Assert.InRange(s.SkillFuel(id), fuel - 550, fuel - 400);                // the hold goes on
    }

    [Fact]
    public void Incinerate_pressed_during_a_stun_still_needs_its_fuel()
    {
        var s = AttackedAt3(cold: false);
        double t = 0;
        while (!s.PlayerHeavyStunned(t) && t < 5) s.Tick(t += 0.033);
        Assert.True(s.PlayerHeavyStunned(t));
        s.Handle(Hold(0, 30, 0), t += 0.1);
        Assert.Equal(InstanceGemsPoe2.GemSkillId(0), s.HeldSkillId);
        Run(s, t + 0.033, t + 3.5);                                            // over the stun's 3 s
        Assert.Null(s.HeldSkillId);
        Assert.Equal(100_000, s.MonsterLife(0));
    }

    [Fact]
    public void The_client_is_told_of_the_fuel_holder_and_what_is_in_it()
    {
        uint id = InstanceGemsPoe2.GemSkillId(0);
        string le = Convert.ToHexString(BitConverter.GetBytes(id));
        var s = InWorld([Incinerate, Costing(200)], 100_000, (230, 200));
        string player = s.PlayerId.ToString("X8") + "00000000000000";
        var first = s.Tick(0.01).Select(Convert.ToHexString).ToList();
        int add = first.IndexOf("02FF" + player + "4EAD" + "0001" + "00");
        Assert.True(add >= 0);
        Assert.Equal("0300" + player + "4EAD" + "000D" + "0300000001" + le + "00000000", first[add + 1]);
        Assert.Contains("0300" + player + "4EAD" + "000D" + "0300000001" + le + "78050000",
            Cast(s, 30, 0, 0.02, slot: 1).Select(Convert.ToHexString));        // 200 mana: 1400
        Assert.DoesNotContain(InWorld(Bolt, 100, (230, 200)).Tick(0.01), m => m[0] == 2 && m[1] == 0xff);
    }
}
