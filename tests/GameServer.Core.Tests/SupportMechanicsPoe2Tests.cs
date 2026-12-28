using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The supports' mechanics of the gem coverage work (Agents/docs/poe2-gem-mechanics.md): the projectiles' pierce,
/// fork and chain in the client's order (<see cref="ProjectileContinuationPoe2"/>), the skill effect duration and limit,
/// the supports' own Spirit, the ailment chances, the minion "more" values, and the coverage export. The supports' stats
/// are supports.json's on build 26744644 (Pierce I, Chain I, Fork, More Duration ...).</summary>
public class SupportMechanicsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WitchSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
    static readonly uint SpellId = InstanceGemsPoe2.FirstGemSkillId;

    static SkillModifiers Mods(params (string Stat, int Value)[] stats)
    {
        var m = new SkillModifiers();
        foreach (var (s, v) in stats) SupportsPoe2.ApplyStat(m, s, v);
        m.Applied.Add(1);
        return m;
    }

    static ProjectileContinuationPoe2 Budget(SkillModifiers m, Dictionary<string, int>? stats = null, string[]? flags = null, int roll = 99) =>
        ProjectileContinuationPoe2.Of(m, n => stats?.GetValueOrDefault(n) ?? 0, n => flags?.Contains(n) == true, () => roll);

    [Collection(SharedState.Name)]
    public class Continuation : SharedState
    {
        [Fact]
        public void Pierce_I_pierces_one_monster_then_the_projectile_stops()
        {
            var b = Budget(Mods(("base_chance_to_pierce_%", 100)));
            Assert.Equal(ProjectileContinuationPoe2.Step.Pierce, b.Next(hasChainTarget: true));
            Assert.Equal(ProjectileContinuationPoe2.Step.Stop, b.Next(hasChainTarget: true));
        }

        [Fact]
        public void A_chance_past_whole_hundreds_rolls_one_more_pierce()
        {
            // Projectile Acceleration II's 40 % with Pierce I's 100 %: one sure pierce, a second on a roll under 40.
            Assert.Equal(2, Budget(Mods(("base_chance_to_pierce_%", 140)), roll: 39).PiercesLeft);
            Assert.Equal(1, Budget(Mods(("base_chance_to_pierce_%", 140)), roll: 40).PiercesLeft);
        }

        [Fact]
        public void The_order_is_pierce_then_fork_then_chain_as_the_client_continues()
        {
            var b = Budget(Mods(("base_chance_to_pierce_%", 100), ("projectiles_fork", 1), ("number_of_chains", 1)));
            Assert.Equal(ProjectileContinuationPoe2.Step.Pierce, b.Next(true));
            Assert.Equal(ProjectileContinuationPoe2.Step.Fork, b.Next(true));
            Assert.Equal(ProjectileContinuationPoe2.Step.Chain, b.Next(true));
            Assert.Equal(ProjectileContinuationPoe2.Step.Stop, b.Next(true));
        }

        // "Projectiles have {0}% chance for an additional Projectile when Forking".
        [Theory]
        [InlineData(0, 0, 2)]
        [InlineData(15, 14, 3)]
        [InlineData(15, 15, 2)]
        [InlineData(100, 99, 3)]
        public void A_fork_makes_a_third_projectile_by_its_chance(int chance, int roll, int made)
        {
            var b = Budget(Mods(("projectiles_fork", 1), ("chance_to_fork_extra_projectile_%", chance)), roll: roll);
            Assert.Equal((made, made), (b.ForkCount, b.Child().ForkCount));
            if (!Protocol.Poe2Build.Is100) return;
            var record = ProjectileContinuationPoe2.RecordStats(Mods(("projectiles_fork", 1), ("chance_to_fork_extra_projectile_%", chance)), _ => 0, _ => false);
            Assert.Equal(chance, record.FirstOrDefault(s => s.Key == ProjectileContinuationPoe2.ForkExtraStat).Value);
        }

        [Fact]
        public void An_actions_forks_share_one_roll_and_the_rolls_are_even()
        {
            Assert.Equal(ProjectileContinuationPoe2.ForkRoll(7, 3), ProjectileContinuationPoe2.ForkRoll(7, 3));
            Assert.InRange(Enumerable.Range(0, 20000).Count(n => ProjectileContinuationPoe2.ForkRoll((ushort)n, 3) < 25), 4700, 5300);
        }

        [Fact]
        public void A_chain_needs_a_target_and_is_kept_when_there_is_none()
        {
            var b = Budget(Mods(("number_of_chains", 2)));
            Assert.Equal(ProjectileContinuationPoe2.Step.Stop, b.Next(hasChainTarget: false));
            Assert.Equal(2, b.ChainsLeft);
            Assert.Equal(ProjectileContinuationPoe2.Step.Chain, b.Next(hasChainTarget: true));
        }

        [Fact]
        public void The_gems_own_chains_add_to_the_supports_and_cannot_chain_stops_both()
        {
            Assert.Equal(3, Budget(Mods(("number_of_chains", 1)), new() { ["number_of_chains"] = 2 }).ChainsLeft);
            Assert.Equal(0, Budget(Mods(("number_of_chains", 1)), new() { ["number_of_chains"] = 2 }, ["projectiles_cannot_chain"]).ChainsLeft);
        }

        [Fact]
        public void Always_pierce_never_runs_out_and_cannot_pierce_wins_over_it()
        {
            var all = Budget(Mods(("always_pierce", 1)));
            for (int k = 0; k < 5; k++) Assert.Equal(ProjectileContinuationPoe2.Step.Pierce, all.Next(true));
            Assert.False(Budget(Mods(("always_pierce", 1)), flags: ["cannot_pierce"]).PiercesAll);
        }

        [Fact]
        public void A_fork_fires_two_projectiles_45_degrees_either_side()
        {
            var dirs = ProjectileContinuationPoe2.ForkDirections((1, 0), ProjectileContinuationPoe2.BaseForkSpreadRadians);
            Assert.Equal(2, dirs.Length);
            Assert.Equal(-Math.PI / 4, Math.Atan2(dirs[0].Y, dirs[0].X), 6);
            Assert.Equal(Math.PI / 4, Math.Atan2(dirs[1].Y, dirs[1].X), 6);
            // forking_angle_+% widens the spread.
            Assert.Equal(Math.PI, Budget(Mods(("forking_angle_+%", 100), ("projectiles_fork", 1))).ForkSpread, 6);
        }

        [Fact]
        public void The_chain_range_is_the_clients_60_cells_with_its_increase()
        {
            Assert.Equal(60, Budget(Mods()).ChainRangeCells);
            Assert.Equal(90, Budget(Mods(("chaining_range_+%", 50))).ChainRangeCells);
            Assert.Equal(64, Budget(Mods(("chaining_range_+%", 8))).ChainRangeCells);   // 64.8 cut to a whole number
        }

        [Fact]
        public void A_fork_child_keeps_the_chains_and_the_monsters_struck_but_not_the_pierces()
        {
            var b = Budget(Mods(("base_chance_to_pierce_%", 200), ("projectiles_fork", 1), ("number_of_chains", 1)));
            b.Struck.Add(7);
            var child = b.Child();
            Assert.Equal(0, child.PiercesLeft);
            Assert.Equal(1, child.ChainsLeft);
            Assert.Contains(7, child.Struck);
        }

        [Fact]
        public void A_forked_or_piercing_projectiles_later_hits_meet_fork_and_pierce_conditions()
        {
            var b = Budget(Mods(("base_chance_to_pierce_%", 100), ("projectiles_fork", 1)));
            Assert.Empty(b.HitConditions);
            b.Next(true);                                                   // pierces
            Assert.Contains(SupportsPoe2.Conditions.PiercedEnemy, b.HitConditions);
            b.Next(true);                                                   // forks
            Assert.Contains(SupportsPoe2.Conditions.ForkedProjectile, b.Child().HitConditions);
            // Fork's less damage is for the forked projectiles only.
            var m = Mods(("support_fork_forked_projectile_damage_+%_final", -30));
            m.SkillTypes.Add("Projectile");                                 // the stat's scope: projectile hits
            Assert.Equal(1, m.DamageMultiplier(DamageType.Cold), 6);
            Assert.Equal(0.7, m.DamageMultiplier(DamageType.Cold, conditions: b.Child().HitConditions), 6);
        }

        [Fact]
        public void The_record_carries_the_continuation_stats_the_clients_projectiles_read()
        {
            var stats = ProjectileContinuationPoe2.RecordStats(Mods(("base_chance_to_pierce_%", 100), ("projectiles_fork", 1), ("number_of_chains", 2)),
                _ => 0, _ => false);
            Assert.Contains((ProjectileContinuationPoe2.PierceCountStat, 1), stats);
            Assert.Contains((ProjectileContinuationPoe2.ForksStat, 1), stats);
            Assert.Contains((ProjectileContinuationPoe2.ChainsStat, 2), stats);
        }

        [Fact]
        public void Off_keeps_only_the_gems_own_pierce_and_chains()
        {
            bool was = ProjectileContinuationPoe2.Enabled;
            try
            {
                ProjectileContinuationPoe2.Enabled = false;
                var b = Budget(Mods(("number_of_chains", 1), ("projectiles_fork", 1), ("base_chance_to_pierce_%", 100)), new() { ["number_of_chains"] = 1 });
                Assert.Equal(1, b.ChainsLeft);
                Assert.Equal(0, b.ForksLeft);
                Assert.Equal(0, b.PiercesLeft);
                Assert.Empty(ProjectileContinuationPoe2.RecordStats(Mods(("number_of_chains", 1)), _ => 0, _ => false));
            }
            finally { ProjectileContinuationPoe2.Enabled = was; }
        }
    }

    public class Buckets
    {
        [Theory]
        [InlineData("number_of_chains", "Chains")]
        [InlineData("projectiles_fork", "Fork")]
        [InlineData("always_pierce", "AlwaysPierce")]
        [InlineData("base_chance_to_pierce_%", "PierceChance")]
        [InlineData("support_more_duration_skill_effect_duration_+%_final", "DurationMore")]
        [InlineData("base_limit_+", "LimitAdded")]
        [InlineData("feeding_frenzy_minion_damage_+%_final", "MinionDamageMore")]
        [InlineData("support_brutality_physical_damage_+%_final", "More")]
        [InlineData("non_skill_base_all_damage_%_to_gain_as_fire", "Gain")]
        public void A_support_stat_names_the_modifier_it_goes_into(string stat, string bucket) =>
            Assert.Equal(bucket, SupportsPoe2.Bucket(stat));

        [Theory]
        [InlineData("support_executioner_damage_vs_enemies_on_low_life_+%_final", "More")]
        [InlineData("support_fork_forked_projectile_damage_+%_final", "More")]
        [InlineData("support_pierce_projectile_damage_+%_final_if_pierced_enemy", "More")]
        [InlineData("support_bloodlust_melee_physical_damage_+%_final_vs_bleeding_enemies", "MoreConditional")]
        public void A_conditional_more_is_applied_only_when_the_server_judges_its_condition(string stat, string bucket) =>
            Assert.Equal(bucket, SupportsPoe2.Bucket(stat));

        [Fact]
        public void A_stat_the_server_does_not_model_has_no_bucket() =>
            Assert.Null(SupportsPoe2.Bucket("support_called_shots_enable_directional_buff"));
    }

    [Collection(SharedState.Name)]
    public class Duration : SharedState
    {
        [Fact]
        public void More_duration_scales_the_skills_duration_and_its_k3_stats()
        {
            var combat = new Poe2Gems.Combat(0, 0, [], DurationMs: 8000) { Stats = new Dictionary<string, int> { ["base_skill_effect_duration"] = 6000, ["other"] = 3 } };
            // More Duration I: support_more_duration_skill_effect_duration_+%_final 40 (supports.json row of SupportMoreDurationPlayer).
            var c = SupportMechanicsPoe2.Lasting(combat, Mods(("support_more_duration_skill_effect_duration_+%_final", 40)))!;
            Assert.Equal(11200, c.DurationMs);
            Assert.Equal(8400, c.Stat("base_skill_effect_duration"));
            Assert.Equal(3, c.Stat("other"));
        }

        [Fact]
        public void An_added_limit_raises_a_minion_limit_and_leaves_none_alone()
        {
            Assert.Equal(5, SupportMechanicsPoe2.Lasting(new Poe2Gems.Combat(0, 0, [], MinionLimit: 4), Mods(("base_limit_+", 1)))!.MinionLimit);
            Assert.Equal(0, SupportMechanicsPoe2.Lasting(new Poe2Gems.Combat(0, 0, [], MinionLimit: 0), Mods(("base_limit_+", 1)))!.MinionLimit);
        }

        [Fact]
        public void A_spells_parts_take_the_duration_factor()
        {
            var def = new SpellDef("X", SpellKind.Storm, new HashSet<string>(), 0, 0, 0,
                [new SpellPayload("X", new HashSet<string>(), new Dictionary<string, int> { ["base_skill_effect_duration"] = 2000 }, [], [])]);
            Assert.Equal(3000, SupportMechanicsPoe2.WithDuration(def, 1.5).First.DurationMs);
        }

        [Fact]
        public void Off_leaves_the_duration_alone()
        {
            bool was = SupportMechanicsPoe2.Duration;
            try
            {
                SupportMechanicsPoe2.Duration = false;
                var c = SupportMechanicsPoe2.Lasting(new Poe2Gems.Combat(0, 0, [], DurationMs: 8000), Mods(("skill_effect_duration_+%", 50)))!;
                Assert.Equal(8000, c.DurationMs);
            }
            finally { SupportMechanicsPoe2.Duration = was; }
        }
    }

    // ---- a projectile spell with supports, in the world ----

    static Poe2Supports.Support Support(int row, string name, string[] allowed, Dictionary<string, int> stats) =>
        new(row, name, name.Replace(" ", "") + "Player", 1, 1, allowed, [], [], false, false, [new(1, 100, stats)]);

    static Poe2Gems.Gem GemOf(Poe2Supports.Support s, int spirit = 0, int more = 0) => new("Metadata/Items/Gems/SupportGem" + s.Row, s.Row, s.Name, (uint)(0x50000000 + s.Row),
        s.Row - 3900, s.Row - 3800, 1, Poe2Gems.SupportKind, 1, 100, 0, 0, new Poe2Gems.Effect(s.Row - 3500, s.Effect, (uint)s.Row, null, null),
        [new Poe2Gems.Level(1, (uint)(19000 + s.Row), [(uint)(25000 + s.Row)], new Poe2Gems.Combat(0, 0, [new(0, 0)], Support: new(MoreDamage: more), Spirit: spirit))], GemType: 1);

    // supports.json's Pierce I (row 4073), Chain I (4104), Fork (row 4110 here) and Thornskin I's Spirit (20).
    static readonly Poe2Supports.Support PierceI = Support(4073, "Pierce I", ["Projectile"], new() { ["base_chance_to_pierce_%"] = 100 });
    static readonly Poe2Supports.Support ChainI = Support(4104, "Chain I", ["Projectile"], new() { ["number_of_chains"] = 1 });
    static readonly Poe2Supports.Support Fork = Support(4110, "Fork", ["Projectile"], new() { ["projectiles_fork"] = 1 });

    // A bolt that does not pierce: 5-8 cold, 60 units of range (55 cells), Frostbolt's projectile row and speed.
    static readonly Poe2Gems.Gem Bolt = new("Metadata/Items/Gems/SkillGemFrostbolt", 900, "Frostbolt", 0x12345678, 500, 600, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
        new Poe2Gems.Effect(100, "FrostboltPlayer", 0x87654321, "FrostboltPlayer", "Frostbolt", CastMs: 800, Types: ["Spell", "Projectile", "ProjectilesFromUser", "Cold"],
            Sets: [new Poe2Gems.StatSet("FrostboltPlayer", ["base_is_projectile"], new Dictionary<string, int> { ["projectile_maximum_range_override"] = 60 })]),
        [new Poe2Gems.Level(1, 7000, [8000], new Poe2Gems.Combat(0, 0, [], 5, Sets:
            [new Poe2Gems.LevelSet(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["cold"] = (5, 8) }, new Dictionary<string, int>())]))]);

    static InstanceSessionPoe2 InWorld(Poe2Supports.Support? support, params (int X, int Y)[] monsters) => InWorld(Bolt, support, monsters);

    static InstanceSessionPoe2 InWorld(Poe2Gems.Gem spell, Poe2Supports.Support? support, params (int X, int Y)[] monsters) =>
        InWorld(spell, support, 0, monsters);

    // `gemsMore`: the damage gems.json's own support values give besides supports.json's stats.
    static InstanceSessionPoe2 InWorld(Poe2Gems.Gem spell, Poe2Supports.Support? support, int gemsMore, (int X, int Y)[] monsters)
    {
        var data = new Poe2Supports(support is null ? [] : [support], [new(900, "FrostboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Cold"], [], false)]);
        var table = Poe2Gems.WithSupports(new([spell, .. support is null ? [] : new[] { GemOf(support, more: gemsMore) }], []), data);
        int[] gems = support is null ? [Poe2Gems.Encode(900, 1, 0)] : [Poe2Gems.Encode(900, 1, 0), Poe2Gems.EncodeSupport(support.Row, 1, 0, 0)];
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
            Skills: [.. WitchSkills, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(WitchSkills))]);
        var list = monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(m.X, m.Y, 1000u, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3))).ToList();
        var session = new InstanceSessionPoe2(player, monsters: list, random: new Random(1), gems: gems, gemTable: table);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static void CastAndFly(InstanceSessionPoe2 s, int dx, int dy, double from = 0, double seconds = 3)
    {
        s.Handle(Convert.FromHexString("01A500" + SpellId.ToString("X8") + "0400FF00" + dx.ToString("X8") + dy.ToString("X8")), from);
        s.Handle(InstanceCombatPoe2Tests.Release, from);
        for (double t = 0.033; t <= seconds; t += 0.033) s.Tick(from + t);
    }

    // The bolt with a fixed damage, flags and mana cost, and an explosion where it stops.
    static Poe2Gems.Gem BoltOf((string Type, int Amount)[] damage, string[]? flags = null, int range = 60, int mana = 0, int explosion = 0)
    {
        var none = new Dictionary<string, int>();
        List<Poe2Gems.StatSet> sets = [new("FrostboltPlayer", ["base_is_projectile", .. flags ?? []], new Dictionary<string, int> { ["projectile_maximum_range_override"] = range })];
        List<Poe2Gems.LevelSet> levels = [new(0, none, damage.ToDictionary(d => d.Type, d => (d.Amount, d.Amount)), none)];
        if (explosion > 0)
        {
            sets.Add(new("FrostboltPlayerExplosion", ["is_area_damage"], new Dictionary<string, int> { ["active_skill_base_area_of_effect_radius"] = 12 }));
            levels.Add(new(1, none, new Dictionary<string, (int, int)> { ["cold"] = (explosion, explosion) }, none));
        }
        return Bolt with
        {
            Effect = Bolt.Effect with { Sets = [.. sets] },
            Levels = [new Poe2Gems.Level(1, 7000, [8000], new Poe2Gems.Combat(0, 0, [], mana, Sets: [.. levels]))],
        };
    }

    public class InTheWorld
    {
        [Fact]
        public void Without_supports_the_bolt_stops_at_the_first_monster()
        {
            var s = InWorld(null, (215, 200), (230, 200));
            CastAndFly(s, 50, 0);
            Assert.True(s.MonsterLife(0) < 1000);
            Assert.Equal(1000, s.MonsterLife(1));
        }

        [Fact]
        public void Pierce_I_lets_the_bolt_go_on_to_the_monster_behind()
        {
            var s = InWorld(PierceI, (215, 200), (230, 200));
            CastAndFly(s, 50, 0);
            Assert.True(s.MonsterLife(0) < 1000);
            Assert.True(s.MonsterLife(1) < 1000);
        }

        [Fact]
        public void Chain_I_sends_the_bolt_on_to_a_monster_off_its_line()
        {
            var s = InWorld(ChainI, (215, 200), (215, 220));
            CastAndFly(s, 50, 0);
            Assert.True(s.MonsterLife(0) < 1000);
            Assert.True(s.MonsterLife(1) < 1000);
        }

        [Fact]
        public void The_1_0_chain_penalty_falls_on_the_chained_hit_alone()
        {
            // The bolt, and a spell that chains without a projectile (an arc with one chain of its own).
            var arc = Bolt with
            {
                Effect = Bolt.Effect with
                {
                    Id = "TestArcPlayer",
                    Types = ["Spell", "Chains", "Cold"],
                    Sets = [new Poe2Gems.StatSet("TestArcPlayer", [], new Dictionary<string, int> { ["arc_chain_distance"] = 35 })],
                },
                Levels = [new Poe2Gems.Level(1, 7000, [8000], new Poe2Gems.Combat(0, 0, [], 5, Sets:
                    [new Poe2Gems.LevelSet(0, new Dictionary<string, int> { ["number_of_chains"] = 1 }, new Dictionary<string, (int, int)> { ["cold"] = (50, 50) },
                        new Dictionary<string, int>())]))],
            };
            Check(Bolt, new() { ["number_of_chains"] = 1 });
            Check(arc, []);
        }

        // The client looks for the next target only among those with a free line to them (0x141d18040, 0x141ce6990).
        [Theory]
        [InlineData(false, true, true)]
        [InlineData(true, true, false)]
        [InlineData(true, false, true)]
        public void An_arc_jumps_only_along_a_free_line(bool wall, bool asks, bool reached)
        {
            var arc = Bolt with
            {
                Effect = Bolt.Effect with
                {
                    Id = "TestArcPlayer", Types = ["Spell", "Chains", "Cold"],
                    Sets = [new Poe2Gems.StatSet("TestArcPlayer", [], new Dictionary<string, int> { ["arc_chain_distance"] = 35 })],
                },
                Levels = [new Poe2Gems.Level(1, 7000, [8000], new Poe2Gems.Combat(0, 0, [], 5, Sets:
                    [new Poe2Gems.LevelSet(0, new Dictionary<string, int> { ["number_of_chains"] = 1 }, new Dictionary<string, (int, int)> { ["cold"] = (50, 50) },
                        new Dictionary<string, int>())]))],
            };
            var s = InWorld(arc, Support(4104, "Chain I", [], new() { ["dummy"] = 0 }), (215, 200), (215, 215));
            s.ShotGrid = ([.. Enumerable.Range(0, 400 * 400).Select(i => wall && i / 400 == 207 ? (byte)0 : (byte)5)], 400, 400);
            s.ChainLines = asks;
            CastAndFly(s, 50, 0);
            Assert.True(s.MonsterLife(0) < 1000);
            Assert.Equal(reached, s.MonsterLife(1) < 1000);
        }

        static void Check(Poe2Gems.Gem spell, Dictionary<string, int> chains)
        {
            int[] Struck(Dictionary<string, int> stats)
            {
                var s = InWorld(spell, Support(4104, "Chain I", [], stats), (215, 200), (215, 215));
                CastAndFly(s, 50, 0);
                return [1000 - s.MonsterLife(0), 1000 - s.MonsterLife(1)];
            }
            var plain = Struck(new(chains) { ["dummy"] = 0 });
            var less = Struck(new(chains) { ["support_chain_hit_damage_+%_final_after_chaining"] = -50 });

            Assert.All(plain, d => Assert.True(d > 0));
            Assert.Equal(plain[0], less[0]);
            Assert.Equal((int)Math.Round(plain[1] * 0.5, MidpointRounding.AwayFromZero), less[1]);
        }

        [Fact]
        public void Fork_splits_the_bolt_into_two_at_45_degrees()
        {
            // Struck at (215, 200) flying +x: the forks go towards (+1, ±1).
            var s = InWorld(Fork, (215, 200), (227, 212), (227, 188));
            CastAndFly(s, 50, 0);
            Assert.True(s.MonsterLife(0) < 1000);
            Assert.True(s.MonsterLife(1) < 1000);
            Assert.True(s.MonsterLife(2) < 1000);
        }
    }

    /// <summary>The supports' damage on a spell's hits: each type its own, each hit its own conditions, nothing twice.</summary>
    public class SpellDamage
    {
        static int[] Dealt(Poe2Gems.Gem spell, Dictionary<string, int> stats, int gemsMore, params (int X, int Y)[] monsters)
        {
            var s = InWorld(spell, Support(4104, "Some Support", [], stats), gemsMore, monsters);
            CastAndFly(s, 50, 0, seconds: 8);
            return [.. monsters.Select((_, i) => 1000 - s.MonsterLife(i))];
        }

        static readonly Poe2Gems.Gem Cold100 = BoltOf([("cold", 100)]);

        [Fact]
        public void A_supports_more_damage_counts_once() =>
            Assert.Equal([125], Dealt(Cold100, new() { ["support_controlled_destruction_spell_damage_+%_final"] = 25 }, 25, (215, 200)));

        [Fact]
        public void Forks_less_damage_leaves_the_hit_before_the_fork_alone() =>
            Assert.Equal([100, 70, 70], Dealt(Cold100, new() { ["projectiles_fork"] = 1, ["support_fork_forked_projectile_damage_+%_final"] = -30 }, -30,
                (215, 200), (227, 212), (227, 188)));

        [Fact]
        public void A_third_forked_projectile_flies_on_between_the_two()
        {
            var fork = new Dictionary<string, int> { ["projectiles_fork"] = 1 };
            Assert.Equal([100, 100, 100, 0], Dealt(Cold100, fork, 0, (215, 200), (227, 212), (227, 188), (232, 200)));
            Assert.Equal([100, 100, 100, 100], Dealt(Cold100, new(fork) { ["chance_to_fork_extra_projectile_%"] = 100 }, 0, (215, 200), (227, 212), (227, 188), (232, 200)));
        }

        [Fact]
        public void Pierce_IIIs_less_damage_is_for_each_enemy_pierced() =>
            Assert.Equal([100, 80, 60], Dealt(Cold100, new() { ["base_chance_to_pierce_%"] = 300, ["support_pierce_damage_+%_final_per_pierced_target"] = -20 }, 0,
                (212, 200), (224, 200), (236, 200)));

        [Fact]
        public void The_explosion_of_a_chained_bolt_has_the_chained_hits_less_damage()
        {
            var spell = BoltOf([("cold", 100)], explosion: 40);
            (int, int)[] monsters = [(215, 200), (215, 230), (221, 228)];
            var plain = Dealt(spell, new() { ["number_of_chains"] = 1 }, 0, monsters);
            var less = Dealt(spell, new() { ["number_of_chains"] = 1, ["support_chain_hit_damage_+%_final_after_chaining"] = -50 }, 0, monsters);
            Assert.Contains(40, plain);   // one of the two is in the explosion only
            Assert.Equal([plain[0], plain[1] / 2, plain[2] / 2], less);
        }

        [Fact]
        public void A_type_the_support_takes_away_deals_nothing()
        {
            // Pure Brutality: no elemental damage, more physical.
            Dictionary<string, int> brutality = new() { ["deal_no_elemental_damage"] = 1, ["support_brutality_physical_damage_+%_final"] = 25 };
            Assert.Equal([0], Dealt(Cold100, brutality, 0, (215, 200)));
            Assert.Equal([50], Dealt(BoltOf([("cold", 100), ("physical", 40)]), brutality, 0, (215, 200)));
        }

        [Fact]
        public void A_more_of_one_type_leaves_the_other_types_alone() =>
            Assert.Equal([150], Dealt(BoltOf([("cold", 100), ("fire", 100)]), new() { ["support_cold_and_lightning_damage_+%_final"] = -50 }, 0, (215, 200)));

        [Fact]
        public void A_chain_reaches_60_cells_and_the_targets_size()
        {
            var far = BoltOf([("cold", 100)], range: 300);
            Dictionary<string, int> chain = new() { ["number_of_chains"] = 1 };
            int size = Poe2ClientReach.Body.Monster(3).TargetingSize;
            Assert.Equal([100, 100], Dealt(far, chain, 0, (215, 200), (215, 200 + 60 + size)));
            Assert.Equal([100, 0], Dealt(far, chain, 0, (215, 200), (215, 200 + 61 + size)));
        }

        [Fact]
        public void The_supports_over_time_factor_neither_converts_nor_gains()
        {
            var m = Mods(("support_rapid_decay_damage_over_time_+%_final", 25), ("non_skill_base_all_damage_%_to_gain_as_fire", 25), ("base_deal_no_chaos_damage", 1));
            Assert.Equal(1.25, m.OverTimeFactor(DamageType.Cold), 6);
            Assert.Equal(0, m.OverTimeFactor(DamageType.Chaos));
        }

        // "Supported Spells deal {0}% more Hit Damage", "more Damage with Hits while you are on Low Life".
        [Theory]
        [InlineData("support_controlled_destruction_spell_damage_+%_final")]
        [InlineData("support_executioner_damage_+%_final_while_on_low_life")]
        [InlineData("support_executioner_damage_vs_enemies_on_low_life_+%_final")]
        public void More_damage_with_hits_is_not_on_damage_over_time(string stat)
        {
            var m = Mods((stat, 30));
            m.SkillTypes.Add("Spell");
            HashSet<string> met = [SupportsPoe2.Conditions.UserLowLife, SupportsPoe2.Conditions.TargetLowLife];
            Assert.Equal(1.3, m.MoreFor(DamageType.Fire, conditions: met), 6);
            Assert.Equal(1, m.OverTimeFactor(DamageType.Fire, met), 6);
        }
    }

    public class Culling
    {
        // Two casts of a bolt of 700 at monsters of 1000 life: the second finds them at 30 % and would kill them anyhow.
        static InstanceSessionPoe2 AfterTwo(Dictionary<string, int> stats, double seconds, params (int X, int Y)[] monsters)
        {
            var s = InWorld(BoltOf([("cold", 700)], mana: 22), Support(4155, "Some Support", [], stats), monsters);
            CastAndFly(s, 50, 0, 0, 1.5);
            Assert.All(monsters.Select((_, i) => s.MonsterLife(i)), l => Assert.Equal(300, l));   // above the threshold before the hit: not culled
            CastAndFly(s, 50, 0, 1.5, seconds);
            Assert.All(monsters.Select((_, i) => s.MonsterLife(i)), l => Assert.Equal(0, l));
            return s;
        }

        static Dictionary<string, int> Stats(int mana) =>
            new() { ["culling_strike"] = 1, ["recover_%_maximum_mana_on_cull"] = mana, ["base_chance_to_pierce_%"] = 100 };

        [Fact]
        public void The_threshold_is_checked_before_the_hit_and_the_mana_comes_over_four_seconds()
        {
            int Gain(double seconds) => AfterTwo(Stats(40), seconds, (212, 200)).PlayerMana - AfterTwo(Stats(0), seconds, (212, 200)).PlayerMana;
            Assert.InRange(Gain(2.5), 4, 12);
            Assert.InRange(Gain(6), 18, 20);   // 40 % of the 48
        }

        [Fact]
        public void A_second_cull_refreshes_the_recovery_and_adds_no_other() =>
            Assert.InRange(AfterTwo(Stats(25), 6, (212, 200), (224, 200)).PlayerMana - AfterTwo(Stats(0), 6, (212, 200), (224, 200)).PlayerMana, 12, 15);

        [Fact]
        public void A_normal_enemy_is_culled_at_35_percent_on_1_0()
        {
            Assert.Equal(GameServer.Core.Protocol.Poe2Build.Is100, SkillModifiers.InCullRange(0, 0.35));
            Assert.False(SkillModifiers.InCullRange(0, 0.36));
            Assert.True(SkillModifiers.InCullRange(1, 0.20));
            Assert.False(SkillModifiers.InCullRange(1, 0.21));
        }
    }

    public class Ignites
    {
        // The ignite's rate a second just after the hit of 100, and what it has dealt in all.
        static (double Rate, int Whole) Ignite(string type, Dictionary<string, int> stats)
        {
            var s = InWorld(BoltOf([(type, 100)], ["always_ignite"]), Support(3974, "Some Support", [], stats), (215, 200));
            CastAndFly(s, 50, 0, 0, 1.2);
            double rate = s.MonsterSpellDot(0);
            for (double t = 1.2; t <= 12; t += 0.033) s.Tick(t);
            return (rate, 1000 - s.MonsterLife(0));
        }

        [Fact]
        public void A_faster_burn_deals_the_same_ignite_in_less_time()
        {
            var plain = Ignite("fire", new() { ["dummy"] = 0 });
            var faster = Ignite("fire", new() { ["faster_burn_%"] = 50 });
            Assert.True(plain.Rate > 0);
            Assert.Equal(plain.Rate * 1.5, faster.Rate, 6);
            Assert.InRange(faster.Whole, plain.Whole - 2, plain.Whole + 2);
        }

        [Fact]
        public void Swift_afflictions_magnitude_raises_the_damaging_ailments()
        {
            var plain = Ignite("fire", new() { ["dummy"] = 0 });
            Assert.Equal(plain.Rate * 1.3, Ignite("fire", new() { ["support_swift_affliction_damaging_ailment_effect_+%_final"] = 30 }).Rate, 6);
            var m = Mods(("support_swift_affliction_damaging_ailment_effect_+%_final", 30));
            Assert.Equal(1.3, m.AilmentEffectOf(AilmentPoe2.Poison), 6);
            Assert.Equal(1.3, m.AilmentEffectOf(AilmentPoe2.Bleed), 6);
            Assert.Equal(1, m.AilmentEffectOf(AilmentPoe2.Shock));
        }

        [Fact]
        public void The_fire_a_support_adds_to_a_cold_bolt_ignites()
        {
            double plain = Ignite("fire", new() { ["dummy"] = 0 }).Rate;
            Assert.Equal(plain * 0.25, Ignite("cold", new() { ["non_skill_base_all_damage_%_to_gain_as_fire"] = 25 }).Rate, 6);
        }

        [Fact]
        public void A_bolt_whose_fire_a_support_takes_away_does_not_ignite() =>
            Assert.Equal((0, 0), Ignite("fire", new() { ["deal_no_elemental_damage"] = 1 }));
    }

    public class Ailments
    {
        // A chaos bolt (5-8 chaos) with a support of a 100 % poison chance (Poison I's base_chance_to_poison_on_hit_%).
        static InstanceSessionPoe2 ChaosBolt(Poe2Supports.Support support, (int X, int Y) monster)
        {
            var bolt = Bolt with
            {
                Levels = [new Poe2Gems.Level(1, 7000, [8000], new Poe2Gems.Combat(0, 0, [], 5, Sets:
                    [new Poe2Gems.LevelSet(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["chaos"] = (5, 8) }, new Dictionary<string, int>())]))],
            };
            var data = new Poe2Supports([support], [new(900, "FrostboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Chaos"], [], false)]);
            var table = Poe2Gems.WithSupports(new([bolt, GemOf(support)], []), data);
            int[] gems = [Poe2Gems.Encode(900, 1, 0), Poe2Gems.EncodeSupport(support.Row, 1, 0, 0)];
            var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
                Skills: [.. WitchSkills, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(WitchSkills))]);
            var list = new List<Poe2Monster> { new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(monster.X, monster.Y, 1000u, MonsterObjectPoe2.BaseComponents),
                new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3)) };
            var s = new InstanceSessionPoe2(player, monsters: list, random: new Random(1), gems: gems, gemTable: table);
            s.Handle(AreaGenerated, 0);
            return s;
        }

        [Fact]
        public void A_poison_support_poisons_with_the_clients_rate_for_its_duration()
        {
            var poison = Support(4200, "Poison I", ["Spell"], new() { ["base_chance_to_poison_on_hit_%"] = 100 });
            var s = ChaosBolt(poison, (215, 200));
            s.Handle(Convert.FromHexString("01A500" + SpellId.ToString("X8") + "0400FF00" + 15.ToString("X8") + 0.ToString("X8")), 0);
            s.Handle(InstanceCombatPoe2Tests.Release, 0);
            double poisoned = 0;
            for (double t = 0.033; t <= 1.2 && poisoned == 0; t += 0.033) { s.Tick(t); poisoned = s.MonsterSpellDot(0); }
            // 1200 % a minute of the hit's 5-8: 1-1.6 a second (Poe2AilmentConstants, GameConstants).
            Assert.InRange(poisoned, 5 * 1200 / 6000.0, 8 * 1200 / 6000.0);
        }

        // With room for more poisons a second path for the supports' ailments would show as a second one.
        [Fact]
        public void A_spells_hit_poisons_once_when_more_poisons_could_stack()
        {
            var poison = Support(4202, "Poison II", ["Spell"], new() { ["base_chance_to_poison_on_hit_%"] = 100, ["number_of_additional_poison_stacks"] = 5 });
            var s = ChaosBolt(poison, (215, 200));
            s.Handle(Convert.FromHexString("01A500" + SpellId.ToString("X8") + "0400FF00" + 15.ToString("X8") + 0.ToString("X8")), 0);
            s.Handle(InstanceCombatPoe2Tests.Release, 0);
            for (double t = 0.033; t <= 1.2 && s.MonsterLife(0) == 1000; t += 0.033) s.Tick(t);
            Assert.Equal((1000 - s.MonsterLife(0)) * 1200 / 6000.0, s.MonsterSpellDot(0), 6);
        }

        [Fact]
        public void Without_the_chance_nothing_is_poisoned()
        {
            var none = Support(4201, "Inspiration I", ["Spell"], new() { ["support_inspiration_cost_+%_final"] = -30 });
            var s = ChaosBolt(none, (215, 200));
            s.Handle(Convert.FromHexString("01A500" + SpellId.ToString("X8") + "0400FF00" + 15.ToString("X8") + 0.ToString("X8")), 0);
            s.Handle(InstanceCombatPoe2Tests.Release, 0);
            for (double t = 0.033; t <= 1.2; t += 0.033) s.Tick(t);
            Assert.True(s.MonsterLife(0) < 1000);
            Assert.Equal(0, s.MonsterSpellDot(0));
        }
    }

    public class Spirit
    {
        [Fact]
        public void A_persistent_skill_reserves_its_spirit_supports_spirit_too()
        {
            // Thornskin I reserves 20 Spirit itself (gems.json "spirit" of its level); Herald of Ash 30.
            var thornskin = Support(4300, "Thornskin I", ["Persistent"], new() { ["support_thorns_spirit_cost_thorns_damage_+%"] = 40 });
            var herald = new Poe2Gems.Gem("Metadata/Items/Gems/SkillGemHeraldOfAsh", 700, "Herald of Ash", 1, 1, 1, 1, Poe2Gems.SkillKind, 1, 0, 0, 0,
                new Poe2Gems.Effect(1, "HeraldOfAshPlayer", 1, "herald_of_ash", "Herald of Ash", Types: ["Persistent", "Buff"]),
                [new Poe2Gems.Level(1, 2622, [3069], new Poe2Gems.Combat(0, 0, [], Spirit: 30))]);
            var data = new Poe2Supports([thornskin], [new(700, "HeraldOfAshPlayer", ["Persistent", "Buff"], [], false)]);
            var table = Poe2Gems.WithSupports(new([herald, GemOf(thornskin, spirit: 20)], []), data);
            var combat = InstanceGemsPoe2.SupportedCombat(table.FindRow(700)!, 1, [(table.FindRow(4300)!, 1)])!;
            Assert.Equal(20, combat.SupportSpirit);
            Assert.Equal(50, InstanceSessionPoe2.Reservation(Poe2SkillKinds.Of("HeraldOfAshPlayer")!, combat));
        }
    }

    public class Coverage
    {
        [Fact]
        public void The_export_names_each_gems_server_path_and_each_support_stats_modifier()
        {
            var data = new Poe2Supports([ChainI], [new(900, "FrostboltPlayer", ["Spell", "Projectile"], [], false)]);
            var table = Poe2Gems.WithSupports(new([Bolt, GemOf(ChainI)], []), data);
            Assert.Equal("engine", GemCoveragePoe2.HandlerOf(table.FindRow(900)!));
            Assert.Null(GemCoveragePoe2.HandlerOf(table.FindRow(4104)!));
            string json = GemCoveragePoe2.Export(table);
            Assert.Contains("\"number_of_chains\": \"Chains\"", json);
            Assert.Contains("\"handler\": \"engine\"", json);
        }

        // One route for each kind of gem, in the order of the session's dispatch; what has no code says what its use does instead.
        [Theory]
        [InlineData("DetonateDeadPlayer", "kind:DetonateDead", null)]              // in the spells' list too: the kind plays it
        [InlineData("SoulExtractionPlayer", "engine:channel", null)]
        [InlineData("BlinkPlayer", "hand", null)]
        [InlineData("LightningArrowPlayer", "attack:Projectile", null)]
        [InlineData("SparkPlayer", "engine", null)]
        [InlineData("ManaTempestPlayer", "engine", null)]                         // InstanceSessionPoe2.ManaTempest.cs
        [InlineData("DoLiterallyNothingPlayer", null, "weapon swing")]             // a "Coming Soon" gem
        public void Each_gem_has_the_route_the_session_takes(string effect, string? handler, string? fallback)
        {
            if (!PresetWorldPoe2.Ready) return;
            var gem = PresetWorldPoe2.Gems.Gems.FirstOrDefault(g => g.Effect.Id == effect) ?? PresetWorldPoe2.Gems.Triggered(effect)!;
            Assert.Equal((handler, fallback), (GemCoveragePoe2.HandlerOf(gem), GemCoveragePoe2.FallbackOf(gem)));
        }

        [Fact]
        public void A_gem_has_a_route_or_a_fallback_and_never_both()
        {
            if (!PresetWorldPoe2.Ready) return;
            foreach (var gem in PresetWorldPoe2.Gems.Gems)
                Assert.True(gem.Kind == Poe2Gems.SupportKind ? GemCoveragePoe2.HandlerOf(gem) is null && GemCoveragePoe2.FallbackOf(gem) is null
                    : GemCoveragePoe2.HandlerOf(gem) is null != GemCoveragePoe2.FallbackOf(gem) is null, gem.Effect.Id);
        }
    }
}
