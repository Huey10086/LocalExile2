using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The bosses from Act 4 on (PORTING-POE2.md, wave 78): their numbers against poe2db's resolved values, their
/// moves, lines and rewards, from the shape of data/poe2/bosses-late.json.</summary>
[Collection(SharedState.Name)]
public class BossesLatePoe2Tests : SharedState
{
    // DefaultMonsterStats rows (data/poe2/default-monster-stats.json) of the levels used.
    static readonly Poe2Monsters.LevelStats L47 = new(47, 2101, 116.57, 6909, 533, 426, 666);
    static readonly Poe2Monsters.LevelStats L74 = new(74, 14887, 279.68, 0, 0, 0, 0);

    static Poe2BossesLate.StatSet Spell(double baseEff, double inc, string type = "chaos", double dot = 0, int more = 0) =>
        new("S", baseEff, inc, new() { [type] = [0.8, 1.2] }, dot > 0 ? new() { [type] = dot } : null, MoreDamagePermyriad: more);

    [Fact]
    public void Spell_damage_matches_poe2db_for_Yama_at_level_47()
    {
        // GSYamaChaosCloud (4.75), GSYamaDelayedEyeBlast (10, 2.5 per minute), GSYamaTimeFreezeSlam (40).
        var cloud = Poe2BossesLate.SpellDamage(Spell(4.75, 0.0175), 47).Single();
        Assert.Equal(183.6, cloud.Min, 0.006 * 183.6);
        Assert.Equal(275.5, cloud.Max, 0.006 * 275.5);
        var eye = Poe2BossesLate.SpellDamage(Spell(10, 0.0175, dot: 2.5), 47).Single();
        Assert.Equal(386.6, eye.Min, 0.006 * 386.6);
        Assert.Equal(335.6, eye.PerSecond, 0.006 * 335.6);
        Assert.Equal(1546, Poe2BossesLate.SpellDamage(Spell(40, 0.0175), 47).Single().Min, 0.006 * 1546);
    }

    [Theory]
    [InlineData(74, 1.0, 0.0175, 91.54, 137.3)]     // MPSDemonClawBossFireball
    [InlineData(68, 1.0, 0.0175, 76.52, 114.8)]
    [InlineData(74, 4.5, 0.0175, 411.9, 617.9)]     // GSDemonClawBossFireballImpact
    [InlineData(74, 200, 0.0175, 18307, 27461)]     // GSDemonClawBossFlameSeedDonutNuke
    [InlineData(74, 1.0, 0.0, 15.59, 23.38)]        // GSDemonClawBossPulsingBallExplosion (no incremental)
    [InlineData(68, 1.0, 0.0, 14.56, 21.84)]
    public void Spell_damage_matches_poe2db_for_the_Arbiter_of_Ash(int level, double baseEff, double inc, double min, double max)
    {
        var d = Poe2BossesLate.SpellDamage(Spell(baseEff, inc, "fire"), level).Single();
        Assert.Equal("fire", d.Type);
        Assert.Equal(min, d.Min, 0.006 * min);
        Assert.Equal(max, d.Max, 0.006 * max);
    }

    [Fact]
    public void More_damage_scales_a_spell()
    {
        double plain = Poe2BossesLate.SpellDamage(Spell(1, 0.0175), 60).Single().Min;
        Assert.Equal(plain * 2.5, Poe2BossesLate.SpellDamage(Spell(1, 0.0175, more: 15000), 60).Single().Min, 1e-6);
    }

    [Fact]
    public void Life_and_attack_are_poe2db_s_before_the_rarity()
    {
        var yama = Boss();
        Assert.Equal(5526, Poe2BossesLate.BaseLife(yama, L47));
        Assert.Equal((315, 473), Poe2BossesLate.AttackHit(yama, L47));
        var arbiter = yama with { LifeMultiplier = 990, DamageMultiplier = 450 };
        Assert.Equal(147381, Poe2BossesLate.BaseLife(arbiter, L74));
        Assert.Equal((1007, 1510), Poe2BossesLate.AttackHit(arbiter, L74));
    }

    static Poe2BossesLate.Skill Skill(string effect, string active, string? animation = "Melee", int? clip = 1866,
        int? hit = 900, int cooldown = 0, params Poe2BossesLate.StatSet[] sets) =>
        new(effect, 1, active, animation, "attack_01", clip, hit, cooldown, cooldown > 0 ? 1 : 0,
            sets.Length > 0 ? sets : [new Poe2BossesLate.StatSet(effect, 1, 0)]);

    static Poe2BossesLate.Boss Boss() => new("Metadata/Monsters/YamaBoss/YamaBoss", 1488, "Yama The White",
        [new("G4_4_2", "Halls of the Dead", 47, "act4")], LifeMultiplier: 263, DamageMultiplier: 338, AttackMs: 1500,
        AttackDistance: [5, 16], DamageSpread: 20, QuestFlag: "G4_4_2YamaKilled", DropDelayMs: 6399,
        Mods: [new("MonsterUniqueT2Boss", new() { ["monster_dropped_item_rarity_+%"] = 1600, ["i_am_boss_of_tier"] = 2 })],
        Skills:
        [
            Skill("MeleeAtAnimationSpeedChaos", "melee"),
            Skill("GSYamaChaosCloud", "geometry_spell", "SpellAreaOfEffectChaos", 2400, 1200, 20000,
                new Poe2BossesLate.StatSet("GSYamaChaosCloud", 4.75, 0.0175, new() { ["chaos"] = [0.8, 1.2] },
                    Shape: new() { ["spell_maximum_action_distance_+%"] = -55, ["active_skill_area_of_effect_radius_+%_final"] = -10 })),
            Skill("YamaSoulrend", "monster_soulrend", "SpellProjectileChaos", null, null, 12500),
            Skill("DTTYamaJumpBackwards", "dash_to_target", "DodgeBack", cooldown: 15000),
            Skill("GAYamaProjectileImpactGround", "geometry_attack", null, null, null),
            Skill("GSYamaBloodSummon", "summon_specific_monsters_on_target", "Summon", cooldown: 30000,
                sets: new Poe2BossesLate.StatSet("x", 1, 0, Summons: ["Metadata/Monsters/Clone"])),
        ],
        Lines:
        [
            new("YamaBoss_SoulRend", [new("YamaBoss_SoulRend_1", "...")]),
            new("YamaBoss_StaffSwipe", [new("YamaBoss_StaffSwipe_1", "...")]),
            new("YamaBoss_CombatEmerge", [new("YamaBoss_CombatEmerge_1", "Who disturbs...")]),
            new("YamaBoss_CombatDefeat", [new("YamaBoss_CombatDefeat_1", "...")]),
            new("YamaBoss_HeavyStun", [new("YamaBoss_HeavyStun_1", "...")]),
        ]);

    [Fact]
    public void Moves_take_their_kind_timing_range_and_adds_from_the_data()
    {
        var moves = Poe2BossesLate.Moves(Boss()).ToDictionary(m => m.Effect);
        var melee = moves["MeleeAtAnimationSpeedChaos"];
        Assert.Equal(Poe2BossesLate.MoveKind.Melee, melee.Kind);
        Assert.Equal((900, 1866, 16), (melee.TelegraphMs, melee.ActionMs, melee.MaxCells));
        var cloud = moves["GSYamaChaosCloud"];
        Assert.Equal(Poe2BossesLate.MoveKind.AreaSpell, cloud.Kind);
        Assert.True(cloud.IsSpell);
        Assert.Equal((1200, 2400, 20000), (cloud.TelegraphMs, cloud.ActionMs, cloud.CooldownMs));
        Assert.Equal(22, cloud.MaxCells);                        // 50 × (1 − 55 %) = 22.5, to even
        Assert.Equal(9, cloud.RadiusCells, 1e-9);                 // 10 × (1 − 10 %)
        var soulrend = moves["YamaSoulrend"];
        Assert.Equal(Poe2BossesLate.MoveKind.Projectile, soulrend.Kind);
        Assert.Equal((500, 1000), (soulrend.TelegraphMs, soulrend.ActionMs));   // no clip: half the default cast
        Assert.Equal(Poe2BossesLate.MoveKind.Dodge, moves["DTTYamaJumpBackwards"].Kind);
        Assert.False(moves["GAYamaProjectileImpactGround"].Selectable);
        Assert.Equal(Poe2BossesLate.MoveKind.Summon, moves["GSYamaBloodSummon"].Kind);
        Assert.Equal(["Metadata/Monsters/Clone"], moves["GSYamaBloodSummon"].Summons);
    }

    [Fact]
    public void The_area_is_that_of_the_stat_set_that_deals_the_damage()
    {
        // Adrienne's Vine Arrow: the arrow's set has an area of 8, the flower's, whose damage over time it is, 24.
        var b = Poe2BossesLate.Parse("""
            [{"id":"Rose","row":1,"name":"Rose","areas":[],"skills":[{"effect":"VineArrow","row":2,"skill":"vine_arrow","animation":"VineRain",
              "cooldownMs":0,"uses":0,"sets":[
              {"id":"Arrow","baseEffectiveness":1,"incrementalEffectiveness":0,"shape":{"active_skill_base_area_of_effect_radius":8}},
              {"id":"Flower","baseEffectiveness":4.25,"incrementalEffectiveness":0.0175,"dotPerMinute":{"chaos":1},
               "shape":{"active_skill_base_area_of_effect_radius":24}}]}]}]
            """)["Rose"];
        Assert.Equal(24 / Poe2BossesLate.RadiusUnitsPerCell, Assert.Single(Poe2BossesLate.Moves(b)).RadiusCells, 6);
    }

    [Fact]
    public void Lines_follow_their_move_and_the_fight_s_events()
    {
        var yama = Boss();
        var moves = Poe2BossesLate.Moves(yama).ToDictionary(m => m.Effect);
        Assert.Equal("YamaBoss_SoulRend", moves["YamaSoulrend"].Lines?.Move);
        Assert.Null(moves["MeleeAtAnimationSpeedChaos"].Lines);
        Assert.Equal("YamaBoss_CombatEmerge", Poe2BossesLate.LinesFor(yama, Poe2BossesLate.LineEvent.Engage)?.Move);
        Assert.Equal("YamaBoss_CombatDefeat", Poe2BossesLate.LinesFor(yama, Poe2BossesLate.LineEvent.Death)?.Move);
        Assert.Equal("YamaBoss_HeavyStun", Poe2BossesLate.LinesFor(yama, Poe2BossesLate.LineEvent.HeavyStun)?.Move);
        Assert.Equal(["xesht", "boss", "hand", "slam"], Poe2BossesLate.Words("XeshtBoss_HandSlam"));
    }

    static Poe2BossesLate.Move MoveOf(string effect) =>
        new(Skill(effect, "geometry_attack"), Poe2BossesLate.MoveKind.AreaAttack, true, 0, 500, 1000, 10, 10, 1, false, [], null);

    [Fact]
    public void Phases_hold_moves_back_until_their_threshold()
    {
        var phases = Poe2BossesLate.PhasesOf(Boss());
        Assert.Equal([0.85, 0.75, 0.65], phases.Select(p => p.EnterBelow));
        var timestop = MoveOf("YamaTimestopFutureKill");
        Assert.False(Poe2BossesLate.Usable(timestop, phases, 1.0));
        Assert.False(Poe2BossesLate.Usable(timestop, phases, 0.70));
        Assert.True(Poe2BossesLate.Usable(timestop, phases, 0.65));
        Assert.True(Poe2BossesLate.Usable(MoveOf("GSYamaChaosCloud"), phases, 1.0));
    }

    [Fact]
    public void A_phase_can_lock_the_moves_of_the_one_before()
    {
        var prisoner = Boss() with { Id = "Metadata/Monsters/PrisonerBoss/PrisonerBoss" };
        var phases = Poe2BossesLate.PhasesOf(prisoner);
        var punch = MoveOf("GAPrisonerBossIcePunch");
        var spear = MoveOf("GAPrisonerBossSpearGroundslam");
        var tendrils = MoveOf("EASPrisonerBossBloodTendrils");
        Assert.True(Poe2BossesLate.Usable(punch, phases, 0.9));
        Assert.False(Poe2BossesLate.Usable(spear, phases, 0.9));
        Assert.False(Poe2BossesLate.Usable(punch, phases, 0.4));
        Assert.True(Poe2BossesLate.Usable(spear, phases, 0.4));
        Assert.False(Poe2BossesLate.Usable(tendrils, phases, 0.4));
        Assert.True(Poe2BossesLate.Usable(tendrils, phases, 0.2));
        var arbiter = Poe2BossesLate.PhasesOf(Boss() with { Id = "Metadata/Monsters/AtlasBosses/DemonClawBoss/DemonClawBoss" });
        Assert.True(Poe2BossesLate.Usable(MoveOf("GSDemonClawBossBulletHell"), arbiter, 0.8));
        Assert.False(Poe2BossesLate.Usable(MoveOf("GSDemonClawBossBulletHell"), arbiter, 0.5));
        Assert.True(Poe2BossesLate.Usable(MoveOf("MASDemonClawBossDoubleSlash"), arbiter, 0.5));
        Assert.Empty(Poe2BossesLate.PhasesOf(Boss() with { Id = "Metadata/Monsters/Unknown/NoGuide" }));
        Assert.Equal(3, Poe2BossesLate.PhasesOf(Boss() with { Id = "Metadata/Monsters/YamaBoss/YamaBossMAP_" }).Count);
        Assert.Single(Poe2BossesLate.PhasesOf(Boss() with { Id = "Metadata/Monsters/ChaosGodOwlBoss/IcyOwlBossMap" }));
    }

    [Fact]
    public void The_plan_has_the_guide_s_phases_the_picked_moves_and_the_adds()
    {
        var plan = Poe2BossesLate.Plan(Boss());
        Assert.Equal(["one", "retreating bolts", "clones", "premonition"], plan.Phases.Select(p => p.Name));
        var first = plan.Phases[0].Moves.Select(m => m.Effect).ToList();
        Assert.Contains("MeleeAtAnimationSpeedChaos", first);
        Assert.Contains("GSYamaChaosCloud", first);
        Assert.DoesNotContain("GAYamaProjectileImpactGround", first);   // triggered, not picked
        Assert.DoesNotContain("DTTYamaJumpBackwards", first);           // the 85 % phase's
        Assert.Contains("DTTYamaJumpBackwards", plan.Phases[1].Moves.Select(m => m.Effect));
        Assert.Equal([("Metadata/Monsters/Clone", 1)], plan.Adds);
        Assert.Equal("YamaBoss_CombatEmerge", plan.EngageLines?.Move);
        Assert.Equal(1600, plan.Rewards.ItemRarityPercent);
    }

    [Fact]
    public void A_spell_s_damage_is_a_multiple_of_the_attack_hit()
    {
        var yama = Boss();
        var moves = Poe2BossesLate.Moves(yama).ToDictionary(m => m.Effect);
        // Chaos cloud at L47: 229.5 average over the attack's 394.
        Assert.Equal(229.5 / 394.0, Poe2BossesLate.DamageMore(moves["GSYamaChaosCloud"], yama, L47), 0.005);
        Assert.Equal(1.0, Poe2BossesLate.DamageMore(moves["MeleeAtAnimationSpeedChaos"], yama, L47));
        Assert.Equal(0, Poe2BossesLate.DamageMore(moves["DTTYamaJumpBackwards"], yama, L47));
        Assert.Equal(4, Poe2BossesLate.Weight(moves["MeleeAtAnimationSpeedChaos"]));
        Assert.Equal(2, Poe2BossesLate.Weight(moves["GSYamaChaosCloud"]));
    }

    [Fact]
    public void A_spell_hit_is_scaled_like_the_boss_s_attack()
    {
        var yama = Boss();
        var cloud = Poe2BossesLate.Moves(yama).Single(m => m.Effect == "GSYamaChaosCloud");
        // The session's attack after the unique's −35 % : 394 × 0.65 ≈ 256 average, ± 20 %.
        var hit = Poe2BossesLate.SpellHit(cloud, yama, L47, (205, 307));
        Assert.Equal((119, 179), hit);            // 183.6–275.5 × 256 / 394
        Assert.Null(Poe2BossesLate.SpellHit(Poe2BossesLate.Moves(yama)[0], yama, L47, (205, 307)));
    }

    [Fact]
    public void An_action_takes_the_damage_of_the_hit_it_triggers()
    {
        var relocate = MoveOf("EAAYamaTotemRelocate");
        var hit = new Poe2BossesLate.Move(Skill("GAYamaTotemRelocate", "geometry_attack", null), Poe2BossesLate.MoveKind.AreaAttack,
            false, 0, 500, 1000, 10, 10, 1, false, [], null);
        var other = new Poe2BossesLate.Move(Skill("GAYamaProjectileImpactGround", "geometry_attack", null),
            Poe2BossesLate.MoveKind.AreaAttack, false, 0, 500, 1000, 10, 10, 1, false, [], null);
        Assert.Same(hit, Poe2BossesLate.TriggeredBy(relocate, [relocate, other, hit]));
        Assert.Null(Poe2BossesLate.TriggeredBy(MoveOf("EASSomethingElse"), [other, hit]));
    }

    /// <summary>A GeometryTrigger row names the skill it fires, which is a fact of the data and goes before any likeness of the ids: a part with a
    /// shape of its own strikes, one that summons strikes nobody (Rootdredge's six calls had the hit of his exploding corpses). Needs data/poe2.</summary>
    [Fact]
    public void A_trigger_fires_the_part_its_row_names()
    {
        string data = Path.Combine(RepoRoot(), "data", "poe2");
        if (!File.Exists(Path.Combine(data, "bosses.json")) || !File.Exists(Path.Combine(data, "bosses-late.json"))) return;
        var table = Poe2Bosses.Load(Path.Combine(data, "bosses.json"));
        var wrong = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var boss in Poe2BossesLate.Load(Path.Combine(data, "bosses-late.json")).Values)
        {
            var moves = Poe2BossesLate.Moves(boss);
            foreach (var move in moves.Where(m => m.Skill.ActiveSkill == "geometry_trigger"))
            {
                var skills = table.Find(boss.Id)?.Skills ?? [];
                if (skills.FirstOrDefault(s => s.Id == move.Effect)?.Trigger is not { HasPart: true } trigger || skills.FirstOrDefault(s => s.Id == trigger.EffectId) is not { } part) continue;
                bool summons = part.Active.StartsWith("summon", StringComparison.Ordinal);
                if (!summons && (part.Active is not ("geometry_attack" or "geometry_spell") || moves.All(m => m.Effect != part.Id))) continue;
                if (Poe2BossesLate.TriggeredBy(move, moves)?.Effect is var fired && fired != (summons ? null : part.Id)) wrong.Add($"{move.Effect} fires {part.Id}, not {fired}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // An action of the King in the Mists beside the rest of his skills, with the events of its clip.
    static Poe2BossesLate.Move? KingsPart(string effect, string active, params (string Name, int Ms)[] events)
    {
        Poe2BossesLate.Move Of(string id, string skill, string? animation, Dictionary<string, int[]>? at, Poe2BossesLate.MoveKind kind) =>
            new(new(id, 1, skill, animation, null, 500, null, 0, 0, [new Poe2BossesLate.StatSet(id, 1, 0)], at is null ? null : [new("clip", 500, null, at)]),
                kind, animation is not null, 0, 500, 1000, 10, 10, 1, false, [], null);
        var move = Of(effect, active, "DodgeForward", events.ToDictionary(e => e.Name, e => new[] { e.Ms }), Poe2BossesLate.MoveKind.Action);
        return Poe2BossesLate.TriggeredBy(move, [move, Of("EASVoodooKingMazePhase", "empty_action_spell", "Cast", new(), Poe2BossesLate.MoveKind.Action),
            Of("VoodooKingTeleportFlee", "teleport_no_los", "Teleport", new(), Poe2BossesLate.MoveKind.Action),
            Of("GAVoodooKingVineCascadeSmall", "geometry_attack", null, null, Poe2BossesLate.MoveKind.AreaAttack)]);
    }

    /// <summary>The King in the Mists (film of 2026-12-27) hit with every dash, teleport and hex, with nothing to be seen: his own name alone had
    /// given them the vine cascade's hit. The game's data gives them none.</summary>
    [Fact]
    public void An_action_that_only_moves_the_boss_does_not_get_another_skills_hit_by_the_boss_s_name()
    {
        Assert.Null(KingsPart("VoodooKingDashForward", "empty_action_spell", ("unhighlightable", 0), ("highlightable", 380)));
        Assert.Null(KingsPart("VoodooKingTeleport", "teleport_no_los", ("contact", 704)));                 // that contact is the teleport itself
        Assert.Null(KingsPart("EASVoodooKingHexNoStandingAllowed", "empty_action_spell", ("debuff", 500)));
        Assert.Null(KingsPart("EASVoodooKingSummonEffigy", "empty_action_spell", ("death_effigy", 900)));
    }

    /// <summary>Where the data leaves it open, the hit stays: a contact, a blow's or a shot's event, or a word of its own in common.</summary>
    [Fact]
    public void An_action_that_may_strike_keeps_its_hit()
    {
        Assert.Equal("GAVoodooKingVineCascadeSmall", KingsPart("EASVoodooKingRoots", "empty_action_spell", ("contact", 500))?.Effect);
        Assert.Equal("GAVoodooKingVineCascadeSmall", KingsPart("EASVoodooKingRoots", "empty_action_spell", ("unhighlightable", 0), ("proj1", 300))?.Effect);
        Assert.Equal("GAVoodooKingVineCascadeSmall", KingsPart("EASVoodooKingVineDash", "empty_action_spell", ("unhighlightable", 0))?.Effect);
        Assert.Equal("GAVoodooKingVineCascadeSmall", KingsPart("DTTVoodooKingLeap", "dash_to_target", ("hit_ground", 300))?.Effect);
    }

    [Fact]
    public void Rewards_and_tier_come_from_the_boss_s_own_mods()
    {
        var yama = Boss();
        Assert.Equal(2, Poe2BossesLate.Tier(yama));
        var r = Poe2BossesLate.RewardsOf(yama);
        Assert.Equal((1600, 0, 6399, false), (r.ItemRarityPercent, r.ItemQuantityPercent, r.DropDelayMs, r.GuaranteedRare));
        var arbiter = yama with
        {
            Mods =
            [
                new("MonsterUniqueT3Boss", new() { ["monster_dropped_item_rarity_+%"] = 4800, ["i_am_boss_of_tier"] = 3 }),
                new("MonsterMapBossT3", new() { ["monster_dropped_item_rarity_+%"] = 3200, ["monster_dropped_item_quantity_+%"] = 800,
                    ["monster_slain_experience_+%"] = 9000, ["unique_monster_guarantee_one_rare"] = 1 }),
            ],
        };
        var a = Poe2BossesLate.RewardsOf(arbiter);
        Assert.Equal((8000, 800, 9000, true), (a.ItemRarityPercent, a.ItemQuantityPercent, a.ExperiencePercent, a.GuaranteedRare));
        Assert.Equal(3, Poe2BossesLate.Tier(arbiter));
    }

    [Fact]
    public void Map_boss_scaling_is_zero_unless_set()
    {
        var yama = Boss() with { Areas = [new("MapSinkhole", "Sinkhole", 65, "map"), new("G4_4_2", "Halls", 47, "act4")] };
        int life = Poe2BossesLate.MapBossLifePercent;
        try
        {
            Poe2BossesLate.MapBossLifePercent = 0;
            Assert.Equal((1.0, 1.0), Poe2BossesLate.PlacementMore(yama, "MapSinkhole"));
            Poe2BossesLate.MapBossLifePercent = 50;
            Assert.Equal(1.5, Poe2BossesLate.PlacementMore(yama, "MapSinkhole").Life);
            Assert.Equal(1.0, Poe2BossesLate.PlacementMore(yama, "G4_4_2").Life);
        }
        finally { Poe2BossesLate.MapBossLifePercent = life; }
    }

    [Fact]
    public void The_generator_s_json_parses()
    {
        const string json = """
            [{"id": "Metadata/Monsters/Breach/BreachOverseerBoss/ItThatReturned", "row": 1, "name": "Xesht, We That Are One",
              "areas": [{"area": "BreachDomain_01", "name": "Twisted Domain", "level": 79, "kind": "pinnacle"}],
              "lifeMultiplier": 1500, "damageMultiplier": 300, "attackDistance": [0, 20], "bossBar": true,
              "mods": [{"id": "MonsterUniqueT3Boss", "stats": {"i_am_boss_of_tier": 3}}], "sharedStates": ["dead"],
              "skills": [{"effect": "GAXeshtHandSlam", "row": 9, "skill": "geometry_attack", "animation": "Slam",
                          "clip": "slam_01", "clipMs": 3000, "hitMs": 1500, "cooldownMs": 8000, "uses": 1,
                          "sets": [{"id": "GAXeshtHandSlam", "baseEffectiveness": 1, "incrementalEffectiveness": 0,
                                    "moreDamagePermyriad": 5000}]}],
              "lines": [{"move": "XeshtBoss_HandSlam", "lines": [{"id": "XeshtBoss_HandSlam_1", "text": "We watch..."}]}]}]
            """;
        var b = Poe2BossesLate.Parse(json)["metadata/monsters/breach/breachoverseerboss/itthatreturned"];
        Assert.Equal("pinnacle", Poe2BossesLate.KindIn(b, "BreachDomain_01"));
        var slam = Poe2BossesLate.Moves(b).Single();
        Assert.Equal("geometry_attack", slam.Skill.ActiveSkill);
        Assert.Equal(1.5, slam.AttackMore, 1e-9);
        Assert.Equal("XeshtBoss_HandSlam", slam.Lines?.Move);
    }

    [Fact]
    public void Every_boss_of_the_data_file_has_moves_when_the_file_is_there()
    {
        var bosses = Poe2BossesLate.Load(Path.Combine(RepoRoot(), "data", "poe2", "bosses-late.json"));
        if (bosses.Count == 0) return;   // data/ not generated on this machine
        Assert.All(bosses.Values.Where(b => b.Skills is { Length: > 0 }), b => Assert.NotEmpty(Poe2BossesLate.Moves(b)));
        Assert.Contains(bosses.Values, b => b.Name == "The Arbiter of Ash");
        Assert.Contains(bosses.Values, b => b.Areas.Any(a => a.Kind == "trial"));
    }

    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GameServer.slnx"))) return d.FullName;
        return Directory.GetCurrentDirectory();
    }

    [Fact]
    public void Each_line_goes_to_its_own_event_or_move_in_any_order()
    {
        Poe2BossesLate.LineGroup Group(string move) => new(move, [new(move + "_1", "...")]);
        const string name = "TheVeryOldKingOfTheMarshesBoss";
        Poe2BossesLate.LineGroup[] lines = [Group(name + "_CombatEmerge"), Group(name + "_CombatDefeat"), Group(name + "_BoneStorm"), Group(name + "_BoneWall")];
        var boss = Boss() with { Id = "Metadata/Monsters/MarshKing/" + name, Skills = [Skill("GSMarshKingBoneStorm", "geometry_spell", "SpellA"), Skill("GSMarshKingBoneWall", "geometry_spell", "SpellB"), Skill("GAMarshKingFrostClaw", "geometry_attack", "SpellC")] };
        foreach (var order in new[] { lines, [.. lines.Reverse()], [lines[2], lines[0], lines[3], lines[1]] })
        {
            var b = boss with { Lines = order };
            var moves = Poe2BossesLate.Moves(b).ToDictionary(m => m.Effect, m => m.Lines?.Move);
            Assert.Equal(name + "_CombatEmerge", Poe2BossesLate.LinesFor(b, Poe2BossesLate.LineEvent.Engage)?.Move);
            Assert.Equal(name + "_CombatDefeat", Poe2BossesLate.LinesFor(b, Poe2BossesLate.LineEvent.Death)?.Move);
            Assert.Equal((name + "_BoneStorm", name + "_BoneWall", null), (moves["GSMarshKingBoneStorm"], moves["GSMarshKingBoneWall"], moves["GAMarshKingFrostClaw"]));
        }
    }

    [Fact]
    public void A_move_without_a_contact_keeps_its_clips_length_and_one_without_an_animation_is_not_picked()
    {
        var boss = Boss() with { Id = "Metadata/Monsters/Test/Test", Skills = [Skill("GATestSwing", "geometry_attack", "SpellA", 2000, 900), Skill("GATestSilent", "geometry_attack", "SpellB", 2000, null), Skill("GATestPart", "geometry_attack", null, null, null)] };
        var moves = Poe2BossesLate.Moves(boss).ToDictionary(m => m.Effect);
        Assert.Equal((true, true, false), (moves["GATestSwing"].Selectable, moves["GATestSilent"].Selectable, moves["GATestPart"].Selectable));
        var script = Protocol.Instance.InstanceSessionPoe2.LateScript(boss).Phases[0].Moves.ToDictionary(m => m.Effect!);
        Assert.Equal(["GATestSilent", "GATestSwing"], script.Keys.Order());
        Assert.Equal((0.9, 2.0), (script["GATestSwing"].DelaySeconds!.Value, script["GATestSwing"].ActionSeconds!.Value));
        Assert.Equal(2.0, script["GATestSilent"].ActionSeconds);
        Assert.InRange(script["GATestSilent"].DelaySeconds!.Value, 0, 2);
    }

    [Fact]
    public void Map_scaling_leaves_the_campaign_copy_alone_and_does_not_add_up()
    {
        var boss = Boss() with { Areas = [new("MapSinkhole", "Sinkhole", 65, "map"), new("G4_4_2", "Halls", 47, "act4")] };
        var plain = new Protocol.Instance.Poe2Monster(boss.Id, 1488, 47, new Protocol.Instance.MonsterObjectPoe2(1, 1, 5000, Protocol.Instance.MonsterObjectPoe2.BaseComponents), Attack: new Poe2Monsters.Attack(100, 200, 1000, 7, 1, 1));
        (uint, int, int) Of(Protocol.Instance.Poe2Monster m) => (m.Object.Life, m.Attack!.MinimumDamage, m.Attack.MaximumDamage);
        var (life, damage) = (Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent);
        try
        {
            (Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent) = (50, 20);
            for (int time = 0; time < 3; time++)
            {
                Assert.Equal((7500u, 120, 240), Of(Poe2BossesLate.Placed(plain, boss, "MapSinkhole")));
                Assert.Equal((5000u, 100, 200), Of(Poe2BossesLate.Placed(plain, boss, "G4_4_2")));
            }
            Assert.Equal((5000u, 100, 200), Of(plain));
        }
        finally { (Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent) = (life, damage); }
    }
}
