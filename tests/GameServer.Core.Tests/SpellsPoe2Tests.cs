using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using System.Text.RegularExpressions;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The player's spells from skill gems (PORTING-POE2.md, wave 62): one test class per mechanic (projectiles,
/// areas, novas, chains, ground effects, storms, orbs, channels, damage over time, ailments, cooldown, mana), on gems
/// built like gems.json's "spell" values at level 1.</summary>
public class SpellsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WitchSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
    static readonly uint SpellId = InstanceGemsPoe2.FirstGemSkillId;

    internal static Dictionary<string, int> S(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    internal sealed record Part(string Id, string[] Flags, Dictionary<string, int> Stats, Dictionary<string, int> Damage, Dictionary<string, int>? Added = null);

    // A spell gem at level 1 in K0's layout of gems.json: its effect id (one of SpellKeys), types, cast time, stat sets
    // (constant stats, the level's damage by the Stats names, the level's stats); its mana cost and cooldown.
    internal static Poe2Gems.Gem SpellGem(string effect, string[] types, int castMs, Part[] parts, int mana = 5, int cooldownMs = 0, int uses = 0) =>
        new("Metadata/Items/Gems/SkillGem" + effect, 900, effect, 0x12345678, 500, 600, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(100, effect, 0x87654321, effect, effect, CastMs: castMs, Types: types,
                Sets: [.. parts.Select(p => new Poe2Gems.StatSet(p.Id, p.Flags, p.Stats))]),
            [new Poe2Gems.Level(1, 7000, [.. parts.Select((_, i) => (uint)(8000 + i))], new Poe2Gems.Combat(0, 0, [], mana,
                CooldownMs: cooldownMs, Uses: uses, Sets: [.. parts.Select((p, i) => LevelSet(i, p))]))]);

    // The level's set as K0's gems.py writes it: damage {element: (min, max)}, dot {element: per minute}.
    static Poe2Gems.LevelSet LevelSet(int set, Part p)
    {
        var damage = new Dictionary<string, (int Min, int Max)>();
        var dot = new Dictionary<string, int>();
        foreach (var (name, value) in p.Damage)
        {
            if (Regex.Match(name, "^spell_(minimum|maximum)_base_(\\w+)_damage$") is { Success: true } m)
            {
                var old = damage.GetValueOrDefault(m.Groups[2].Value);
                damage[m.Groups[2].Value] = m.Groups[1].Value == "minimum" ? (value, old.Max) : (old.Min, value);
            }
            else if (Regex.Match(name, "^base_(\\w+)_damage_to_deal_per_minute$") is { Success: true } d) dot[d.Groups[1].Value] = value;
        }
        return new Poe2Gems.LevelSet(set, p.Added ?? [], damage, dot);
    }

    // The Witch at (200, 200) with the spell in slot 0, and monsters of `life` that stand still (no variety: no AI).
    internal static InstanceSessionPoe2 InWorld(Poe2Gems.Gem gem, int life, params (int X, int Y)[] monsters)
    {
        return InWorldWithLoadout(life, monsters, new Poe2Gems([gem], []), [Poe2Gems.Encode(gem.Row, 1, 0)]);
    }

    static InstanceSessionPoe2 InWorldWithDuration(Poe2Gems.Gem gem, int life, int percent, params (int X, int Y)[] monsters)
    {
        string key = percent > 0 ? "support_more_duration_skill_effect_duration_+%_final"
            : "support_reduced_duration_skill_effect_duration_+%_final";
        var support = new Poe2Gems.Gem("duration", 4070, "Duration", 11, 21, 31, 1, Poe2Gems.SupportKind, 1, 0, 0, 100,
            new(11, "Duration", 11, null, null), [new(1, 402, [502])])
            { SupportData = new(4070, "Duration", "Duration", 1, 1, ["Duration"], [], [], false, false,
                [new(1, 100, new Dictionary<string, int> { [key] = percent })]) };
        return InWorldWithLoadout(life, monsters, new Poe2Gems([gem, support], []),
            [Poe2Gems.Encode(gem.Row, 1, 0), Poe2Gems.EncodeSupport(support.Row, 1, 0, 0)]);
    }

    static InstanceSessionPoe2 InWorldWithLoadout(int life, (int X, int Y)[] monsters, Poe2Gems table, int[] gems)
    {
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
            Skills: [.. WitchSkills, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(WitchSkills))]);
        // The Rotting Guard's body: MonsterVarieties ObjectSize 3 (monster-varieties.json), which a projectile's touch
        // test reads (Poe2Projectiles.Touches).
        var list = monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(m.X, m.Y, (uint)life, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3))).ToList();
        var session = new InstanceSessionPoe2(player, monsters: list, random: new Random(1), gems: gems, gemTable: table) { CostOverTime = false };   // its own tests: InputAnswersPoe2Tests
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static byte[] CastAt(int dx, int dy) =>
        Convert.FromHexString("01A500" + SpellId.ToString("X8") + "0400FF00" + dx.ToString("X8") + dy.ToString("X8"));

    static byte[] CastOn(uint target, int x, int y) =>
        Convert.FromHexString("01A500" + SpellId.ToString("X8") + "0400FF08" + target.ToString("X8") + x.ToString("X8") + y.ToString("X8"));

    // A click: the use, then the button let go at once (C→S 0x1ac), as the client sends it.
    static IReadOnlyList<byte[]> Cast(InstanceSessionPoe2 s, byte[] use, double now)
    {
        var sent = s.Handle(use, now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        return sent;
    }

    static IEnumerable<string> Ids(IEnumerable<byte[]> messages) => messages.Select(m => Convert.ToHexString(m, 0, 2));

    // The monsters (by index) the hits name, in order.
    static List<int> Struck(InstanceSessionPoe2 s, IEnumerable<byte[]> sent, int monsters) => [.. sent.Where(m => m[0] == 0x01 && m[1] == 0xcd).Select(m =>
    {
        int at = 16 + ((m[15] & 0x10) != 0 ? 2 : 0) + ((m[15] & 0x20) != 0 ? 1 : 0);     // the target, a compact unsigned int
        uint id = m[at] < 0x80 ? m[at] : (uint)((m[at] & 0x3f) << 8 | m[at + 1]);
        return Enumerable.Range(0, monsters).Single(i => s.MonsterId(i) == id);
    })];

    static void Send(InstanceSessionPoe2 s, int monster, int x, int y, double now)
    {
        var walk = s.MonsterWalkOf(monster);
        walk.Speed = 1000;
        walk.Go((x, y), now);
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to, double step = 0.033)
    {
        var all = new List<byte[]>();
        for (double t = from; t <= to + 1e-9; t += step) all.AddRange(s.Tick(t));
        return all;
    }

    // Spark at level 1: 1-10 lightning, 4 projectiles, 2 s, 700 ms (gems.json).
    internal static readonly Poe2Gems.Gem Spark = SpellGem("SparkPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Lightning", "Duration"], 700,
        [new("SparkPlayer", ["base_is_projectile"], S(("base_skill_effect_duration", 2000)),
            S(("spell_minimum_base_lightning_damage", 1), ("spell_maximum_base_lightning_damage", 10)), S(("base_number_of_projectiles", 4))),
         new("SparkColdInfusedPlayer", ["projectiles_nova"], S(("base_spell_cast_time_ms", 500)),
            S(("spell_minimum_base_cold_damage", 7), ("spell_maximum_base_cold_damage", 11)))]);

    public class Projectiles
    {
        [Fact]
        public void Spark_resolves_to_a_projectile_spell_with_its_values()
        {
            var def = Poe2Spells.Resolve(Spark, 1)!;

            Assert.Equal(SpellKind.Projectile, def.Kind);
            Assert.Equal("SparkPlayer", def.Main!.Id);
            Assert.Equal([new SpellDamage(Poe2DamageType.Lightning, 1, 10)], def.Main.Hit);
            Assert.Equal(4, def.Main.Projectiles);
            Assert.Equal(700, def.CastTimeMs);
        }

        [Fact]
        public void A_spark_hits_the_first_monster_on_its_line_after_the_cast_and_its_flight_with_a_lightning_hit()
        {
            var s = InWorld(Spark, 100, (230, 200), (200, 260));

            var echo = s.Handle(CastAt(30, 0), 0);
            Assert.Equal("01C8", Ids(echo).First());
            Assert.DoesNotContain("01CF", Ids(echo));                        // the mana spent is told in the frame after
            Assert.Contains("01CF", Ids(s.Handle(InstanceCombatPoe2Tests.Release, 0)));

            // Released at 2/3 of 700 ms, then 30 cells at 92 cells/s: about 0.79 s.
            var early = Run(s, 0.033, 0.7);
            Assert.Equal(100, s.MonsterLife(0));
            var sent = Run(s, 0.733, 0.9);
            Assert.InRange(s.MonsterLife(0), 90, 99);
            var hit = sent.First(m => Convert.ToHexString(m, 0, 2) == "01CD");
            Assert.Equal(InstanceSessionPoe2.SpellHitFlags([Poe2DamageType.Lightning]), (ushort)(hit[13] << 8 | hit[14]));
            Assert.Equal(0x4088, InstanceSessionPoe2.SpellHitFlags([Poe2DamageType.Lightning]));
            Assert.Equal(100, s.MonsterLife(1));                             // off every spark's line
        }

        // A spell part's damage goes through the client's calculators (spell_minimum/maximum_lightning_damage of
        // Poe2OffenceLayouts) with the player's stats: Spark's 1-10 with 900 % increased is 10-100. The increases that do
        // not apply to a lightning spell leave it alone. Before, a spell hit for its gem's base damage whatever the
        // passives gave (live 2026-12-09: 100 passive points in damage changed nothing).
        [Theory]
        [InlineData("spell_damage_+%", 900, 10, 100)]
        [InlineData("lightning_damage_+%", 900, 10, 100)]
        [InlineData("damage_+%", 900, 10, 100)]
        [InlineData("attack_damage_+%", 900, 1, 10)]
        [InlineData("fire_damage_+%", 900, 1, 10)]
        public void A_spell_hit_carries_the_players_increased_damage(string stat, int value, int least, int most)
        {
            var s = InWorld(Spark, 1000, (230, 200));
            s.BonusPlayerStats[stat] = value;

            Cast(s, CastAt(30, 0), 0);
            var hits = Run(s, 0.033, 0.9).Count(m => Convert.ToHexString(m, 0, 2) == "01CD");

            Assert.True(hits > 0);
            Assert.InRange(1000 - s.MonsterLife(0), hits * least, hits * most);
        }

        [Fact]
        public void Sanguimancy_takes_the_mana_cost_from_the_life_too()
        {
            var s = InWorld(Spark, 1000, (230, 200));
            s.BonusPlayerStats[Poe2PassiveStats.Sanguimancy] = 1;
            int life = s.PlayerLife, mana = s.PlayerMana;
            Cast(s, CastAt(30, 0), 0);
            Assert.True(s.PlayerMana < mana);
            Assert.Equal(mana - s.PlayerMana, life - s.PlayerLife);
        }

        // The kind byte of a 0x1cd (after the header and the u16 flags) and what follows it.
        const int KindAt = 2 + 4 + 4 + 1 + 2 + 2;

        [Fact]
        public void A_spark_hit_after_the_cast_has_ended_names_the_casts_detached_clone()
        {
            var s = InWorld(Spark, 1000, (230, 200));

            Cast(s, CastAt(30, 0), 0);
            // The hit lands about 0.79 s in, after the 700 ms action: the client's current action is gone.
            var hit = Run(s, 0.033, 1.2).First(m => Convert.ToHexString(m, 0, 2) == "01CD");

            // Apply now (0x01), a sequence (0x10) and a detach index (0x20): the cast's own sequence and the
            // spark's own clone, from 2 on; then the target.
            Assert.Equal(0x31, hit[KindAt]);
            Assert.Equal(0x8001, hit[KindAt + 1] << 8 | hit[KindAt + 2]);
            byte spark = hit[KindAt + 3];
            Assert.InRange(spark, InstanceSkillsPoe2.FirstDetachedClone, InstanceSkillsPoe2.FirstDetachedClone + 30);
            Assert.Equal(HitPlacesPoe2.Placed(InstanceSkillsPoe2.ProjectileHit(InstanceSessionPoe2.DefaultPlayerId, s.MonsterId(0), 0x4088, hit[^5], sequence: 0x8001, clone: spark),
                0x8001, InstanceSessionPoe2.DefaultPlayerId, spark), hit);
        }

        [Fact]
        public void A_spark_hit_while_the_cast_is_the_clients_current_action_names_the_cast()
        {
            // A monster beside the player: struck at the release (2/3 of 700 ms), before the client's volley has made
            // the clone and while the cast is its current action (PlayerProjectileHit).
            var s = InWorld(Spark, 1000, (203, 200));

            Cast(s, CastAt(30, 0), 0);
            var hit = Run(s, 0.033, 0.69).First(m => Convert.ToHexString(m, 0, 2) == "01CD");

            // Apply now and a sequence (0x11), no detach index: matched to the current action by its sequence.
            Assert.Equal(0x11, hit[KindAt]);
            // Its place is still the spark's that strikes.
            var plain = InstanceSkillsPoe2.ActionHit(InstanceSessionPoe2.DefaultPlayerId, s.MonsterId(0), 0x4088, hit[^5], 0x8001);
            Assert.Contains(Enumerable.Range(2, 30), k => HitPlacesPoe2.Placed(plain, 0x8001, InstanceSessionPoe2.DefaultPlayerId, (byte)k).SequenceEqual(hit));
        }

        [Fact]
        public void A_spark_hit_names_whichever_cast_of_spark_the_client_is_playing_and_the_clone_after_the_last()
        {
            // Two casts 0.75 s apart. The first cast's hit (about 0.79 s) lands while the second is the current action:
            // the same skill, so the same stats. The second's (about 1.54 s) lands after its action (0.75 + 0.7 s).
            var s = InWorld(Spark, 100000, (230, 200));
            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 0.75);
            Cast(s, CastAt(30, 0), 0.75);
            var during = Run(s, 0.783, 1.44).Where(m => Convert.ToHexString(m, 0, 2) == "01CD").ToList();
            var after = Run(s, 1.473, 2.5).Where(m => Convert.ToHexString(m, 0, 2) == "01CD").ToList();

            Assert.NotEmpty(during);
            Assert.All(during, h => Assert.Equal(0x11, h[KindAt]));
            Assert.NotEmpty(after);
            Assert.All(after, h => Assert.Equal(0x31, h[KindAt]));
        }

        [Fact]
        public void A_spark_hit_after_a_move_has_dropped_the_cast_names_the_clone()
        {
            // A step away from the aim drops the client's action (MoveKeepsAction); the spark released already (at 2/3 of
            // the 0.7 s cast without clip data) flies on. A step before the release drops the cast with it (the client
            // never released it; InstanceSessionPoe2.ActionQueue.cs).
            var s = InWorld(Spark, 1000, (230, 200));

            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 0.47);
            var w = new GameServer.Core.Protocol.Login.LoginWriter().U16(0x63).U8(0);
            foreach (int v in new[] { -1, 0, 0, 0 }) InstanceProtocol.CompactInt(w, v);
            s.Handle(w.U8(0).ToArray(), 0.48);
            var hit = Run(s, 0.5, 1.2).First(m => Convert.ToHexString(m, 0, 2) == "01CD");

            Assert.Equal(0x31, hit[KindAt]);
        }

        [Fact]
        public void Without_the_cast_switch_a_spark_hit_names_the_clone_even_while_the_cast_plays()
        {
            var s = InWorld(Spark, 1000, (203, 200));
            s.ProjectileHitCast = false;

            Cast(s, CastAt(30, 0), 0);
            var hit = Run(s, 0.033, 0.69).First(m => Convert.ToHexString(m, 0, 2) == "01CD");

            Assert.Equal(0x31, hit[KindAt]);
        }

        [Fact]
        public void Without_the_switch_a_spark_hit_goes_without_an_action_as_before()
        {
            var s = InWorld(Spark, 1000, (230, 200));
            s.ProjectileHitAction = false;

            Cast(s, CastAt(30, 0), 0);
            var hit = Run(s, 0.033, 1.2).First(m => Convert.ToHexString(m, 0, 2) == "01CD");

            Assert.Equal(0x01, hit[KindAt]);
        }

        [Fact]
        public void An_area_spell_hit_is_not_bound_to_a_clone()
        {
            var s = InWorld(Areas.IceNova, 1000, (205, 200));

            Cast(s, CastAt(0, 0), 0);
            var hit = Run(s, 0.033, 1.5).First(m => Convert.ToHexString(m, 0, 2) == "01CD");

            Assert.Equal(0x01, hit[KindAt]);
        }

        [Fact]
        public void Several_projectiles_fan_out_as_the_clients_fan()
        {
            // 4 sparks at a target 40 cells away (Spark's row aims at the target's distance): the client's step
            // atan(60 / D) between neighbours, symmetric round the aim, left to right (Poe2Projectiles.Fan).
            var s = InWorld(Spark, 1000, (300, 300));

            Cast(s, CastAt(40, 0), 0);
            Run(s, 0.033, 1);

            var (release, points) = s.LastRelease!.Value;
            Assert.Equal(4, points.Length);
            var v = release.Target - release.Spawn;
            double aim = Math.Atan2(v.Y, v.X), step = Math.Atan(60.0 / v.Length);
            double[] angles = [.. points.Select(p => Math.Atan2(p.Y - release.Spawn.Y, p.X - release.Spawn.X) - aim)];
            Assert.Equal([-1.5 * step, -0.5 * step, 0.5 * step, 1.5 * step], angles, (a, b) => Math.Abs(a - b) < 1e-4);
        }

        [Fact]
        public void A_spark_cast_on_a_monster_leaves_towards_where_the_monster_was_when_the_cast_began()
        {
            // The monster walks from the aim (30 cells along x) to 40 cells along y during the cast (released at about
            // 0.47 s). The client's fire aims at the action's +0x150, which follows the target object only when the
            // action starts (0x141e5cdc4), so the sparks go along x and miss it (AimAtStart).
            var s = InWorld(Spark, 1000, (230, 200));
            var walk = s.MonsterWalkOf(0);
            walk.Speed = 200;
            walk.Go((200, 240), 0);

            Cast(s, CastOn(s.MonsterId(0), 230, 200), 0);
            Run(s, 0.033, 2);

            Assert.Equal(1000, s.MonsterLife(0));

            // Game_POE2_AIM_AT_START=0: the release turns to where the monster is then (commit dd61069).
            var live = InWorld(Spark, 1000, (230, 200));
            live.AimsAtStart = false;
            walk = live.MonsterWalkOf(0);
            walk.Speed = 200;
            walk.Go((200, 240), 0);
            Cast(live, CastOn(live.MonsterId(0), 230, 200), 0);
            Run(live, 0.033, 2);
            Assert.True(live.MonsterLife(0) < 1000);
        }

        [Fact]
        public void A_spark_cast_at_the_ground_keeps_its_cell_when_a_monster_walks_away_from_it()
        {
            var s = InWorld(Spark, 1000, (230, 200));
            var walk = s.MonsterWalkOf(0);
            walk.Speed = 200;
            walk.Go((200, 240), 0);

            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 2);

            Assert.Equal(1000, s.MonsterLife(0));                           // no spark's line passes (200, 240)
        }

        // Frostbolt: 5-8 cold, piercing, 4 s at 300 units/s; its explosion 9-13 cold, radius 24.
        static readonly Poe2Gems.Gem Frostbolt = SpellGem("FrostboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Cold"], 800,
            [new("FrostboltPlayer", ["base_is_projectile", "always_pierce"], S(("projectile_maximum_range_override", 60)),
                S(("spell_minimum_base_cold_damage", 5), ("spell_maximum_base_cold_damage", 8))),
             new("FrostboltExplosionPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 24)),
                S(("spell_minimum_base_cold_damage", 9), ("spell_maximum_base_cold_damage", 13)))]);

        [Fact]
        public void A_piercing_bolt_hits_everything_on_its_line_and_explodes_where_it_stops()
        {
            // 60 units of range: 55 cells. One monster on the line, one past it, one by the end of the flight off the line.
            var s = InWorld(Frostbolt, 1000, (215, 200), (230, 200), (255, 215));

            Cast(s, CastAt(50, 0), 0);
            Run(s, 0.033, 3);

            Assert.True(s.MonsterLife(0) < 1000);
            Assert.True(s.MonsterLife(1) < 1000);
            Assert.InRange(s.MonsterLife(2), 1000 - 13, 999);              // the explosion only (radius 22 + slack)
        }

        // Essence Drain: 5-9 chaos, then 550 chaos a minute for 4 s.
        static readonly Poe2Gems.Gem EssenceDrain = SpellGem("EssenceDrainPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Chaos", "DamageOverTime"], 800,
            [new("EssenceDrainPlayer", ["base_is_projectile"], [], S(("spell_minimum_base_chaos_damage", 5), ("spell_maximum_base_chaos_damage", 9))),
             new("EssenceDrainDotPlayer", [], S(("base_skill_effect_duration", 4000)), S(("base_chaos_damage_to_deal_per_minute", 550)))]);

        [Fact]
        public void Essence_drain_leaves_its_damage_over_time_on_the_monster_hit()
        {
            var s = InWorld(EssenceDrain, 1000, (220, 200));

            Cast(s, CastOn(s.MonsterId(0), 220, 200), 0);
            Run(s, 0.033, 0.8);
            int afterHit = s.MonsterLife(0);
            Assert.InRange(afterHit, 991, 995);
            Assert.Equal(550 / 60.0, s.MonsterSpellDot(0), 3);

            Run(s, 0.833, 5.5);
            // 4 s at 9.17 a second: about 36 more.
            Assert.InRange(afterHit - s.MonsterLife(0), 33, 38);
            Assert.Equal(0, s.MonsterSpellDot(0));
        }

        [Fact]
        public void A_spark_whose_target_dies_during_the_cast_flies_to_its_last_place()
        {
            (string Points, int Mana, double At) Shoot(bool target)
            {
                var s = InWorld(Spark, 1000, (230, 200), (250, 200));
                if (!target) _ = s.DamageMonsterQuietly(0, 1000, 0).Count();
                Cast(s, target ? CastOn(s.MonsterId(0), 230, 200) : CastAt(30, 0), 0);
                Run(s, 0.033, 0.2);
                if (target) _ = s.DamageMonsterQuietly(0, 1000, 0.2).Count();
                Send(s, 1, 230, 200, 0.2);
                Assert.Equal(0, s.MonsterLife(0));
                double at = 0;
                for (double t = 0.233; t < 2 && at == 0; t += 0.01)
                {
                    s.Tick(t);
                    if (s.MonsterLife(1) < 1000) at = Math.Round(t, 2);
                }
                var (release, points) = s.LastRelease!.Value;
                return (string.Join(' ', points.Select(p => $"{p.X:0.0},{p.Y:0.0}")), s.PlayerMana, at);
            }
            var ground = Shoot(false);
            Assert.True(ground.At > 0 && ground.Mana < 48);          // the survivor behind the dead one is struck
            Assert.Equal(ground, Shoot(true));
        }

        [Fact]
        public void A_piercing_bolts_explosion_is_a_second_hit_round_the_place_it_stopped()
        {
            // It flies 50 cells and stops at (250, 200); the explosion reaches 22 cells and the body.
            var s = InWorld(Frostbolt, 1000, (215, 200), (240, 200), (250, 218), (250, 232), (268, 200));
            Cast(s, CastAt(50, 0), 0);
            var hits = Struck(s, Run(s, 0.033, 3), 5);
            int[] count = [.. Enumerable.Range(0, 5).Select(i => hits.Count(h => h == i))];
            Assert.Equal([1, 2, 1, 0], count[..4]);                  // pierced; pierced and in the blast; the blast alone; neither
            Assert.InRange(count[4], 0, 2);
            Assert.Equal(1, hits.IndexOf(1));
        }
    }

    public class Areas
    {
        // Frost Bomb: 7-11 cold in radius 24 after its 4 s detonation; 6 s cooldown, one use.
        static readonly Poe2Gems.Gem FrostBomb = SpellGem("FrostBombPlayer", ["Spell", "Area", "Cold", "Orb", "Cooldown"], 800,
            [new("FrostBombPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 24), ("base_skill_detonation_time", 4000)),
                S(("spell_minimum_base_cold_damage", 7), ("spell_maximum_base_cold_damage", 11)))], cooldownMs: 6000, uses: 1);

        [Fact]
        public void A_delayed_area_hits_round_the_aim_when_it_detonates()
        {
            var s = InWorld(FrostBomb, 100, (240, 200), (255, 200), (200, 240));

            Cast(s, CastAt(40, 0), 0);
            Run(s, 0.033, 4.4);
            Assert.Equal(100, s.MonsterLife(0));                             // released at 0.53 s, detonates at 4.53 s
            Run(s, 4.433, 4.7);

            Assert.InRange(s.MonsterLife(0), 89, 93);
            Assert.InRange(s.MonsterLife(1), 89, 93);                        // 15 cells off: inside 24
            Assert.Equal(100, s.MonsterLife(2));
        }

        [Fact]
        public void A_spell_on_cooldown_is_refused_until_its_use_comes_back()
        {
            var s = InWorld(FrostBomb, 100, (240, 200));
            s.CostOverTime = false;     // its end would answer the refused use

            Assert.NotEmpty(Cast(s, CastAt(40, 0), 0));
            Assert.Empty(Cast(s, CastAt(40, 0), 1));
            Assert.NotEmpty(Cast(s, CastAt(40, 0), 6.1));
        }

        // Lightning Bolt: 3-13 lightning in radius 8 at the aim, +200 % shock chance.
        internal static readonly Poe2Gems.Gem LightningBolt = SpellGem("LightningBoltPlayer", ["Spell", "Area", "Lightning"], 850,
            [new("LightningBoltPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 8), ("active_skill_shock_chance_+%_final", 200)),
                S(("spell_minimum_base_lightning_damage", 3), ("spell_maximum_base_lightning_damage", 13)))], mana: 0);

        [Fact]
        public void An_area_at_the_aim_hits_at_the_release()
        {
            var s = InWorld(LightningBolt, 100, (230, 200), (230 + 9 + Poe2ClientReach.Body.Monster(3).TargetingSize, 200));

            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 0.6);

            Assert.InRange(s.MonsterLife(0), 87, 97);
            Assert.Equal(100, s.MonsterLife(1));                             // its body included outside 8
        }

        // Ice Nova: 6-8 cold round the player, radius 32, +100 % freeze multiplier and chill effect.
        internal static readonly Poe2Gems.Gem IceNova = SpellGem("IceNovaPlayer", ["Spell", "Area", "Nova", "Cold"], 1000,
            [new("IceNovaPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 32)),
                S(("spell_minimum_base_cold_damage", 6), ("spell_maximum_base_cold_damage", 8)),
                S(("active_skill_hit_damage_freeze_multiplier_+%_final", 100), ("active_skill_chill_effect_+%_final", 100))),
             new("IceNovaColdInfusedPlayer", [], S(("active_skill_base_area_of_effect_radius", 16)),
                S(("spell_minimum_base_cold_damage", 15), ("spell_maximum_base_cold_damage", 22)))]);

        // The client's rule (0x14170b160): on whole cells dx² + dy² <= (radius + the target's size)².
        [Theory]
        [InlineData(35, 0, true)]
        [InlineData(28, 21, true)]       // 35 on the slant
        [InlineData(36, 0, false)]
        [InlineData(35, 1, false)]
        public void An_area_reaches_its_radius_and_the_targets_size_in_whole_cells(int dx, int dy, bool within)
        {
            Assert.False(InstanceSessionPoe2.AreaSlackOn);
            var s = InWorld(IceNova, 100, (200 + dx, 200 + dy));   // radius 32, size 3
            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 2);
            Assert.Equal(within, s.MonsterLife(0) < 100);
        }

        [Fact]
        public void A_nova_hits_round_the_player_and_chills()
        {
            var s = InWorld(IceNova, 100, (220, 200), (200, 225), (240, 200));

            Assert.Equal(SpellKind.Nova, s.SpellOf(SpellId)!.Kind);
            Cast(s, CastAt(10, 0), 0);
            Run(s, 0.033, 0.7);

            Assert.InRange(s.MonsterLife(0), 92, 94);
            Assert.InRange(s.MonsterLife(1), 92, 94);
            Assert.Equal(100, s.MonsterLife(2));                             // 40 cells: outside 29 + slack
            Assert.InRange(s.MonsterChillSlow(0, 0.8), 0.2, 0.5);
            Assert.False(s.IsMonsterFrozen(0, 0.8));
        }

        [Fact]
        public void Enough_cold_build_up_freezes_a_monster()
        {
            // 30 life: 6-8 cold doubled is 12-16 build-up a nova; the third at the latest freezes.
            var s = InWorld(IceNova, 30, (210, 200));

            Cast(s, CastAt(10, 0), 0);
            Run(s, 0.033, 0.7);
            Assert.False(s.IsMonsterFrozen(0, 0.7));
            Cast(s, CastAt(10, 0), 1.1);
            Cast(s, CastAt(10, 0), 2.2);
            Run(s, 1.1, 3.0);

            Assert.True(s.IsMonsterFrozen(0, 3.0));
            Assert.False(s.IsMonsterFrozen(0, 8.0));
        }

        [Fact]
        public void A_delayed_area_takes_the_monsters_that_are_there_when_it_detonates()
        {
            foreach (bool exchange in new[] { true, false })
            {
                var s = InWorld(FrostBomb, 100, (240, 200), (290, 200));
                Cast(s, CastAt(40, 0), 0);
                Run(s, 0.033, 1);
                if (exchange) { Send(s, 0, 290, 200, 1); Send(s, 1, 240, 200, 1); }
                Run(s, 1.033, 4.4);
                Assert.Equal((100, 100), (s.MonsterLife(0), s.MonsterLife(1)));
                Run(s, 4.433, 4.7);
                var (inside, outside) = exchange ? (1, 0) : (0, 1);
                Assert.InRange(s.MonsterLife(inside), 89, 93);
                Assert.Equal(100, s.MonsterLife(outside));
                int left = s.MonsterLife(inside);
                s.Tick(4.7);
                Run(s, 4.7, 7);
                Assert.Equal(left, s.MonsterLife(inside));
            }
        }
    }

    public class Chains
    {
        // Arc: 1-13 lightning, 5 chains.
        static readonly Poe2Gems.Gem Arc = SpellGem("ArcPlayer", ["Spell", "Projectile", "Chains", "Lightning"], 1100,
            [new("ArcPlayer", ["base_is_projectile"], S(("shock_effect_+%", 50)),
                S(("spell_minimum_base_lightning_damage", 1), ("spell_maximum_base_lightning_damage", 13)), S(("number_of_chains", 2)))]);

        [Fact]
        public void An_arc_strikes_the_monster_nearest_the_aim_then_chains_to_the_nearest_others()
        {
            // Two chains: 0 (at the aim) → 1 (12 cells) → 2 (15 cells); 3 is beyond the chains, 4 out of chain reach.
            var s = InWorld(Arc, 1000, (240, 200), (252, 200), (252, 215), (240, 185), (300, 300));

            Assert.Equal(SpellKind.Chain, s.SpellOf(SpellId)!.Kind);
            Cast(s, CastAt(40, 0), 0);
            Run(s, 0.033, 1);

            Assert.True(s.MonsterLife(0) < 1000);
            Assert.True(s.MonsterLife(1) < 1000);
            Assert.True(s.MonsterLife(2) < 1000 || s.MonsterLife(3) < 1000);
            Assert.False(s.MonsterLife(2) < 1000 && s.MonsterLife(3) < 1000);
            Assert.Equal(1000, s.MonsterLife(4));
        }


        [Fact]
        public void Of_two_equally_near_monsters_the_arc_takes_the_earlier_one_and_none_twice()
        {
            foreach (bool turned in new[] { false, true })
            {
                (int, int)[] at = [(240, 190), (240, 210), (252, 200)];
                if (turned) Array.Reverse(at);
                var s = InWorld(Arc, 1000, at);
                Cast(s, CastAt(40, 0), 0);
                var struck = Struck(s, Run(s, 0.033, 1.5), 3);
                Assert.Equal(turned ? 1 : 0, struck[0]);
                Assert.Equal(3, struck.Count);
                Assert.Equal(3, struck.Distinct().Count());
            }
        }
    }

    /// <summary>The sustained orbs as the client's own action classes run them, Steam build 26744644 (<see
    /// cref="Poe2SkillRecordStats.Orb"/>): StormCloud (Orb of Storms, class vtable 0x143258ee0) and SolarOrb (0x14325b070).
    /// The client draws, strikes and ends the orb by itself from the stats of the skill's record, so the record carries
    /// them and the server's orb follows the same rules.</summary>
    public class Orbs
    {
        static Poe2Gems.Gem Of(Poe2Gems.Gem gem, string activeSkill) => gem with { Effect = gem.Effect with { ActiveSkill = activeSkill } };

        // Orb of Storms as gems.json has it (GrantedEffects "OrbOfStormsPlayer", row 81; ActiveSkills "orb_of_storms"):
        // 1-8 lightning at level 1, radius 56, secondary radius 36, one orb, 12 s, 6 hits, a bolt every 4 s, 3 chains.
        static readonly Poe2Gems.Gem OrbOfStorms = Of(SpellGem("OrbOfStormsPlayer",
            ["Spell", "Lightning", "Area", "Chains", "Orb", "Limit", "Duration", "Sustained"], 800,
            [new("OrbOfStormsPlayer", [], S(("arc_chain_distance", 35), ("active_skill_base_area_of_effect_radius", 56),
                ("active_skill_base_secondary_area_of_effect_radius", 36), ("orb_of_storms_base_maximum_number_of_orbs", 1),
                ("orb_of_storms_minimum_placement_range_%", 25), ("orb_of_storms_maximum_placement_range_%", 75),
                ("base_skill_effect_duration", 12000), ("orb_of_storms_maximum_number_of_hits", 6),
                ("orb_of_storms_base_bolt_frequency_ms", 4000)),
                S(("spell_minimum_base_lightning_damage", 1), ("spell_maximum_base_lightning_damage", 8)), S(("number_of_chains", 3)))]),
            Poe2SkillRecordStats.StormCloudKind);

        // Solar Orb's first stat set as gems.json has it (GrantedEffects "SolarOrbPlayer", ActiveSkills "solar_orb").
        static readonly Poe2Gems.Gem SolarOrb = Of(SpellGem("SolarOrbPlayer", ["Spell", "Fire", "Area", "Orb", "Duration", "Limit", "Sustained"], 800,
            [new("SolarOrbPlayer", ["is_area_damage"], S(("base_skill_effect_duration", 10000), ("active_skill_base_area_of_effect_radius", 25),
                ("solar_orb_base_pulse_frequency_ms", 1400), ("solar_orb_base_maximum_number_of_orbs", 1)),
                S(("spell_minimum_base_fire_damage", 4), ("spell_maximum_base_fire_damage", 5)))]),
            Poe2SkillRecordStats.SolarOrbKind);

        static int Hits(IEnumerable<byte[]> sent) => sent.Count(m => Convert.ToHexString(m, 0, 2) == "01CD");

        // What the StormCloud action reads from the record, by client stat key (Stats row + 1): the constructor
        // 0x141a03c60 skill_effect_duration (0x160) and orb_of_storms_maximum_number_of_hits (0x39c8); the tick 0x141a04ad0
        // orb_of_storms_bolt_frequency_ms (0x1d1b) and the secondary radius (0x43e8, base 0x43e7); the bolt 0x141a04cf0 the
        // radius (0x43e5, base 0x43e4); the limit 0x141a057f0 orb_of_storms_maximum_number_of_orbs (0x4821); the range
        // 0x141a040a0 and the release 0x141a04120 the placement percents (0x4856, 0x4895); the chain 0x141a05540
        // arc_chain_distance (0x2061) and the start 0x141a04830 the beam chain count (0x4fd7). Before, the record had none
        // of them, so the orb had no duration and no hit count: it never ended by them (live 2026-12-09).
        [Fact]
        public void The_record_of_Orb_of_Storms_carries_what_its_client_action_reads()
        {
            var record = InstanceGemsPoe2.Skill(OrbOfStorms, 1, 0)!;

            // 1.0's from the same class of build 27491293 (0x141cd4db0 to 0x141cd6b51).
            Assert.Equal([
                (0x160u, 12000), (0x1cbdu, 4000), (0x1ff8u, 35), (0x38d5u, 6), (0x42b6u, 56), (0x42b7u, 56), (0x42b9u, 36),
                (0x42bau, 36), (0x46f7u, 1), (0x472du, 75), (0x476eu, 25), (0x4ebfu, 3),
            ], record.SkillStats);
            Assert.All(record.SkillStats!, s => Assert.Contains(s, record.RecordStats!));
        }

        // The SolarOrb constructor (in its factory 0x141404d20) reads skill_effect_duration (0x160) and
        // solar_orb_pulse_frequency_ms (0x4757); its limit 0x141af9980 solar_orb_maximum_number_of_orbs (0x481f). 1.0: its radius too (Poe2SkillRecordStats.ActionStats),
        // and is_area_damage, which a method it shares with other skills reads (Poe2ActionStatReads100).
        [Fact]
        public void The_record_of_Solar_Orb_carries_its_duration_pulse_and_limit()
        {
            Assert.Equal([(0x160u, 10000), (0x462eu, 1400), (0x46f5u, 1), (0x42b7u, 25), (0x42b6u, 25), (0x25fu, 1)], InstanceGemsPoe2.Skill(SolarOrb, 1, 0)!.SkillStats);
        }

        // The client's calculators of the virtual stats: cast_speed_+%_for_scaling_and_display 0x1422c8160,
        // orb_of_storms_bolt_frequency_ms 0x142365dd0 (the live character's 39 % cast speed makes 4000 ms 2877),
        // orb_of_storms_maximum_number_of_orbs 0x14239c370, active_skill_area_of_effect_radius 0x1422e7e20.
        [Fact]
        public void The_virtual_stats_are_made_as_the_clients_calculators_make_them()
        {
            Assert.Equal(39, Poe2SkillRecordStats.CastSpeedForScaling(39, 0));
            Assert.Equal(67, Poe2SkillRecordStats.CastSpeedForScaling(39, 20));       // 139 × 1.2 − 100 = 66.8
            Assert.Equal(-99, Poe2SkillRecordStats.CastSpeedForScaling(-150, 0));     // never below −99
            Assert.Equal(4000, Poe2SkillRecordStats.OrbOfStormsBoltFrequencyMs(4000, 0));
            Assert.Equal(2877, Poe2SkillRecordStats.OrbOfStormsBoltFrequencyMs(4000, 39));   // 4000 / 1.39, truncated
            Assert.Equal(1, Poe2SkillRecordStats.MaximumOrbs(1, 0));
            Assert.Equal(3, Poe2SkillRecordStats.MaximumOrbs(1, 2));
            Assert.Equal(0, Poe2SkillRecordStats.MaximumOrbs(0, 2));                  // no base: no limit stat
            Assert.Equal(0, Poe2SkillRecordStats.MaximumOrbs(1, -5));
            Assert.Equal(56, Poe2SkillRecordStats.AreaRadius(56, 0));
            Assert.Equal(68, Poe2SkillRecordStats.AreaRadius(56, 22));                // 68.32, truncated
            Assert.Equal(0, Poe2SkillRecordStats.AreaRadius(56, -100));
            Assert.Equal(0, Poe2SkillRecordStats.AreaRadius(0, 50));
        }

        // The ticks 0x141a04ad0 (the bolt timer starts at 0 and gains a period each time it fires; every bolt takes a hit,
        // 0x141a04cf0) and 0x1414aed70 (the next pulse starts one period in); the leash is 4 × the secondary radius.
        [Fact]
        public void An_orb_fires_at_the_times_its_clients_tick_does()
        {
            var storm = InstanceGemsPoe2.OrbOf(Poe2SkillRecordStats.StormCloudKind, OrbOfStorms.Effect.Sets![0].Stats, null, new SkillModifiers())!;
            Assert.Equal([0, 4000, 8000, 12000], storm.FiringTimesMs());
            Assert.Equal([0, 2877, 5754, 8631, 11508], (storm with { PeriodMs = 2877 }).FiringTimesMs());
            Assert.Equal([0, 4000], (storm with { Hits = 2 }).FiringTimesMs());
            Assert.Equal(144, storm.Leash);

            var solar = InstanceGemsPoe2.OrbOf(Poe2SkillRecordStats.SolarOrbKind, SolarOrb.Effect.Sets![0].Stats, null, new SkillModifiers())!;
            Assert.Equal([1400, 2800, 4200, 5600, 7000, 8400, 9800], solar.FiringTimesMs());
        }

        // The release 0x141a04120: a target nearer than 36 × 25 % = 9 cells goes out to 9, each component floor(x + ½)
        // (0x14016cc10); one at 9 or more stays (the test is minimum² > distance²).
        [Fact]
        public void An_orb_aimed_too_near_is_placed_at_the_minimum_distance()
        {
            Assert.Equal((209, 200), Poe2SkillRecordStats.StormCloudPlacement((200, 200), (204, 200), 36, 25));
            Assert.Equal((205, 207), Poe2SkillRecordStats.StormCloudPlacement((200, 200), (203, 204), 36, 25));   // 5.4, 7.2
            Assert.Equal((195, 193), Poe2SkillRecordStats.StormCloudPlacement((200, 200), (197, 196), 36, 25));   // −5.4, −7.2
            Assert.Equal((209, 200), Poe2SkillRecordStats.StormCloudPlacement((200, 200), (209, 200), 36, 25));
            Assert.Equal((225, 200), Poe2SkillRecordStats.StormCloudPlacement((200, 200), (225, 200), 36, 25));

            var s = InWorld(OrbOfStorms, 1000);
            Cast(s, CastAt(4, 0), 0);
            Run(s, 0.033, 1);
            Assert.Equal([(209, 200)], s.SpellOrbs);
        }

        [Theory]
        // A bolt at once and one every 4 s of the 12 s (0x141a04ad0), two targets each: 15.6 s, 8.4 s, and 26.4 s for a seventh.
        [InlineData(30, 8)]
        [InlineData(-30, 6)]
        [InlineData(120, 12)] // at most six bolts, two targets each
        public void Duration_supports_change_orb_pulses_without_raising_the_hit_limit(int percent, int expected)
        {
            var s = InWorldWithDuration(OrbOfStorms, 1000, percent, (230, 200), (240, 210));
            Cast(s, CastAt(30, 0), 0);
            Assert.Equal(expected, Run(s, 0.033, 30).Count(m => Convert.ToHexString(m, 0, 2) == "01CD"));
        }

        [Fact]
        public void An_orb_strikes_at_once_then_every_period_and_ends_at_its_duration()
        {
            var s = InWorld(OrbOfStorms, 1000, (225, 200), (235, 210));

            Cast(s, CastAt(25, 0), 0);
            Assert.Equal(2, Hits(Run(s, 0.033, 1)));                         // the first bolt at the release, on both monsters
            Assert.Equal([(225, 200)], s.SpellOrbs);
            Assert.Equal(0, Hits(Run(s, 1.033, 4.3)));                       // none until a period after the release
            Assert.Equal(2, Hits(Run(s, 4.333, 5)));
            Assert.Equal(4, Hits(Run(s, 5.033, 13)));                        // the third, and the fourth at the duration
            Assert.Empty(s.SpellOrbs);
            Assert.Equal(0, Hits(Run(s, 13.033, 20)));                       // the orb is gone
        }

        // The limit 0x141a057f0: one orb (orb_of_storms_maximum_number_of_orbs), so a new orb ends the one before it.
        [Fact]
        public void A_new_orb_ends_the_one_before_it()
        {
            // The monster is in the first orb's radius (45 cells from (225, 200)) and out of the second's (75 from (200, 173)).
            var s = InWorld(OrbOfStorms, 1000, (270, 200));

            Cast(s, CastAt(25, 0), 0);
            Assert.Equal(1, Hits(Run(s, 0.033, 2)));
            Cast(s, CastAt(0, -27), 2);
            Run(s, 2.033, 3.5);

            Assert.Equal([(200, 173)], s.SpellOrbs);
            Assert.Equal(0, Hits(Run(s, 3.533, 14)));                        // the first orb's later bolts never come
        }

        // The tick 0x1414aed70: the first pulse comes one period (1.4 s) after the release, not at once.
        [Fact]
        public void A_solar_orb_pulses_a_period_after_it_appears()
        {
            var s = InWorld(SolarOrb, 1000, (225, 200));

            Cast(s, CastAt(25, 0), 0);
            Assert.Equal(0, Hits(Run(s, 0.033, 1.7)));
            Assert.Equal(1, Hits(Run(s, 1.733, 2.2)));
            Assert.Single(s.SpellOrbs);
            Run(s, 2.233, 11);
            Assert.Empty(s.SpellOrbs);
        }

        [Fact]
        public void A_pulse_with_nobody_near_strikes_nothing_and_the_next_one_takes_who_is_there()
        {
            var s = InWorld(OrbOfStorms, 1000, (225, 200), (235, 210));
            Cast(s, CastAt(25, 0), 0);
            Run(s, 0.033, 1);
            Send(s, 0, 325, 200, 1);
            Send(s, 1, 335, 210, 1);
            Assert.Equal(0, Hits(Run(s, 1.033, 5)));                          // the pulse of 4.4 s
            Assert.Single(s.SpellOrbs);
            Send(s, 1, 235, 205, 5);
            Assert.Equal([1, 1], Struck(s, Run(s, 5.033, 13), 2));            // the third and the last pulse
            Assert.Empty(s.SpellOrbs);
            Assert.Equal(0, Hits(Run(s, 13.033, 20)));
        }
    }

    // The enemy of a spell for one enemy, cast at the ground (InstanceSessionPoe2.SpellPick).
    public class PickedEnemies
    {
        static Poe2Gems.Gem Small(string id, string[] types, int castMs, int durationMs = 0) => SpellGem(id, types, castMs,
            [new(id, ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 5), ("base_skill_effect_duration", durationMs),
                ("living_bomb_base_number_of_bombs_allowed", 9)),
                S(("spell_minimum_base_fire_damage", 10), ("spell_maximum_base_fire_damage", 15)))]);

        // The spells with their own cast times; areas small enough for one enemy, no chains.
        static Poe2Gems.Gem Gem(string id) => id switch
        {
            "LivingBombPlayer" => Small(id, ["Spell", "Damage", "Area", "Fire", "Duration"], 600, 1000),
            "LightningWarpPlayer" => Small(id, ["Spell", "Area", "Travel"], 500, 1000),
            "ArcPlayer" => Small(id, ["Spell", "Chains"], 1100),
            "ExsanguinatePlayer" => Small(id, ["Spell", "Chains"], 1000),
            _ => SpellGem(id, ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 1000, [new(id, [],
                S(("base_skill_effect_duration", 5000), ("active_skill_base_area_of_effect_radius", 17)), S(("base_chaos_damage_to_deal_per_minute", 6000)))]),
        };

        // Whom the casts reach: by life lost, a Living Bomb's seed or a Lightning Warp's mark (its enemy is not to be culled yet).
        static HashSet<int> Reached(InstanceSessionPoe2 s, int monsters, double until)
        {
            var reached = new HashSet<int>();
            for (double t = 0.033; t <= until; t += 0.033)
            {
                s.Tick(t);
                foreach (string field in new[] { "_spellBombs", "_warpMarks" })
                    foreach (object held in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, field)!)
                        reached.Add((int)held.GetType().GetProperty("Monster")!.GetValue(held)!);
                reached.UnionWith(Enumerable.Range(0, monsters).Where(i => s.MonsterLife(i) < 1000));
            }
            return reached;
        }

        static InstanceSessionPoe2 Running(string id, params (int From, int To)[] monsters)
        {
            var s = InWorld(Gem(id), 1000, [.. monsters.Select(m => (m.From, 200))]);
            for (int i = 0; i < monsters.Length; i++)
            {
                var walk = s.MonsterWalkOf(i);
                walk.Speed = 200;
                walk.Go((monsters[i].To, 200), 0);
            }
            return s;
        }

        [Theory]
        [InlineData("ContagionPlayer")]
        [InlineData("LivingBombPlayer")]
        [InlineData("LightningWarpPlayer")]
        [InlineData("ArcPlayer")]
        [InlineData("ExsanguinatePlayer")]
        public void The_enemy_nearest_the_cursor_when_the_cast_starts_is_the_one_struck(string id)
        {
            // A pack runs past the player during the cast: 0 is next to the cursor (225, 200) at the press, 1 is there at the release.
            var s = Running(id, (227, 150), (245, 225));

            Cast(s, CastAt(25, 0), 0);
            Assert.Equal([0], Reached(s, 2, 2.5));
        }

        [Theory]
        [InlineData("ContagionPlayer")]
        [InlineData("LivingBombPlayer")]
        [InlineData("LightningWarpPlayer")]
        [InlineData("ArcPlayer")]
        [InlineData("ExsanguinatePlayer")]
        public void With_none_in_reach_when_the_cast_starts_the_one_at_the_cursor_at_the_release_is_struck(string id)
        {
            var s = Running(id, (290, 225));

            Cast(s, CastAt(25, 0), 0);
            Assert.Equal([0], Reached(s, 1, 2.5));
        }

        [Theory]
        [InlineData("ContagionPlayer")]
        [InlineData("LivingBombPlayer")]
        [InlineData("LightningWarpPlayer")]
        [InlineData("ArcPlayer")]
        [InlineData("ExsanguinatePlayer")]
        public void Each_cast_of_a_held_spell_chooses_again(string id)
        {
            var s = Running(id, (227, 150), (245, 225));

            s.Handle(CastAt(25, 0), 0);
            Assert.Equal([0, 1], Reached(s, 2, 4).Order());
        }

        [Theory]
        [InlineData("LivingBombPlayer", 12)]
        [InlineData("LightningWarpPlayer", 21)]
        public void An_enemy_out_of_the_spells_reach_of_the_cursor_is_not_struck(string id, int off)
        {
            var s = InWorld(Gem(id), 1000, (230 + off, 200));

            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 2.5);

            Assert.Equal(1000, s.MonsterLife(0));
        }
    }

    public class GroundAndStorms
    {
        // Flame Wall: 5-8 fire on cast, 105 fire a minute for 4.5 s, a wall 50 long.
        static readonly Poe2Gems.Gem FlameWall = SpellGem("FlameWallPlayer", ["Spell", "DamageOverTime", "Area", "Duration", "Fire", "Wall"], 1000,
            [new("FlameWallPlayer", ["is_area_damage"], S(("number_of_allowed_firewalls", 3), ("console_cast_on_self_custom_range", 15)),
                S(("spell_minimum_base_fire_damage", 5), ("spell_maximum_base_fire_damage", 8), ("base_fire_damage_to_deal_per_minute", 105)),
                S(("wall_maximum_length", 50), ("base_skill_effect_duration", 4500)))]);

        [Theory]
        [InlineData(30, 5.6, 1)]
        [InlineData(-30, 4.3, 0)]
        public void Duration_supports_change_wall_expiry(int percent, double at, int expected)
        {
            var s = InWorldWithDuration(FlameWall, 1000, percent, (230, 215));
            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 1);
            Assert.Equal(1, s.SpellGroundEffects);
            Run(s, 1.033, at);
            Assert.Equal(expected, s.SpellGroundEffects);
            Run(s, at + 0.033, 8);
            Assert.Equal(0, s.SpellGroundEffects);
        }

        [Fact]
        public void A_wall_hits_the_monsters_in_it_then_burns_them_for_its_duration()
        {
            // The wall across the aim 30 cells east: from (230, 177) to (230, 223).
            var s = InWorld(FlameWall, 1000, (230, 215), (230, 240), (250, 200));

            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 0.7);
            int afterHit = s.MonsterLife(0);
            Assert.InRange(afterHit, 992, 995);
            Assert.Equal(1, s.SpellGroundEffects);

            Run(s, 0.733, 6);
            Assert.InRange(afterHit - s.MonsterLife(0), 5, 9);              // 1.75 a second for 4.5 s
            Assert.Equal(1000, s.MonsterLife(1));
            Assert.Equal(1000, s.MonsterLife(2));
            Assert.Equal(0, s.SpellGroundEffects);
        }

        // The client draws a wall from the server's objects only: 50 / 12 + 3 = 7 of them, up with the wall and gone 1.35 s after it.
        [Fact]
        public void A_wall_is_made_of_seven_burning_pieces_that_end_with_it()
        {
            var s = InWorld(FlameWall, 1000, (250, 200));
            uint type = InstanceEntities.ObjectTypeHash(FlameWallPiecePoe2.TypePath);
            bool Made(byte[] m) => m.Length > 17 && (m[0] << 8 | m[1]) == InstanceProtocolPoe2.CreateObjectId && (uint)(m[13] << 24 | m[14] << 16 | m[15] << 8 | m[16]) == type;
            uint Id(byte[] m) => (uint)(m[2] << 24 | m[3] << 16 | m[4] << 8 | m[5]);

            Cast(s, CastAt(30, 0), 0);
            var pieces = Run(s, 0.033, 3).Where(Made).Select(Id).ToList();
            Assert.Equal(7, pieces.Distinct().Count());
            Assert.Equal(7, pieces.Count);

            var end = Run(s, 3.033, 5.6);
            Assert.All(pieces, id => Assert.Contains(InstanceCombatPoe2.LifeUpdate(id, 0), end));
            var gone = Run(s, 5.633, 8);
            Assert.All(pieces, id => Assert.Contains(InstanceProtocolPoe2.RemoveObject(id), gone));
        }

        // The client's 0x141e1d040 without its roll: the middle one first, 50 / 8 = 6 whole cells apart, the ends bent back.
        [Fact]
        public void A_walls_pieces_stand_where_the_clients_action_puts_them()
        {
            var cells = FlameWallPiecePoe2.Layout((200, 200), (230, 200), 50, () => 0.5);

            Assert.Equal(7, cells.Count);
            Assert.Equal((230, 199), cells[0]);
            Assert.Equal([181, 187, 193, 199, 205, 211, 217], cells.Select(c => c.Y).Order());
            Assert.Equal(223, cells[^1].X);     // 0.15 x 50 = 8, x 2 x 3 / 7 = 6.9 back
        }

        // The creation data: who cast it, by which action, and its lightning loop when a Lightning Infusion was consumed.
        [Fact]
        public void A_piece_names_its_caster_and_its_cast()
        {
            byte[] States(bool infused) => new FlameWallPiecePoe2(1, 2, 0x10, 5, infused).Blob()[^11..];
            Assert.Equal([4, 0, 0x10, 2, 5, 2, 2, 2, 0, 2, 0], States(false));
            Assert.Equal([4, 0, 0x10, 2, 5, 2, 2, 2, 1, 2, 0], States(true));
        }

        // Every type of the table can be written; the rod's bytes are what they were before the table.
        [Fact]
        public void Every_skill_object_of_the_table_can_be_created()
        {
            foreach (string type in World.Poe2SkillObjects100.ByPath.Keys) Assert.NotEmpty(new SkillObjectPoe2(type, 1, 2).Blob());
            Assert.Equal(SkillObjectPoe2.Components, World.Poe2SkillObjects100.ByPath[SkillObjectPoe2.LightningRod].Components);
            Assert.Equal(SkillObjectPoe2.Components, World.Poe2SkillObjects100.ByPath[SkillObjectPoe2.Tornado].Components);
            Assert.Throws<ArgumentException>(() => new SkillObjectPoe2(FlameWallPiecePoe2.TypePath, 1, 2) { States = new Dictionary<string, int> { ["infusd"] = 1 } }.Blob());
        }

        // Thunderstorm: 1-5 lightning bolts of radius 8 in a storm of radius 23, every 350 ms for 2 s (here).
        static readonly Poe2Gems.Gem Thunderstorm = SpellGem("ThunderstormPlayer", ["Spell", "Area", "Duration", "Lightning", "Storm"], 900,
            [new("ThunderstormPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 23), ("active_skill_base_secondary_area_of_effect_radius", 8),
                ("lightning_storm_hit_frequency_ms", 350), ("base_skill_effect_duration", 2000)),
                S(("spell_minimum_base_lightning_damage", 1), ("spell_maximum_base_lightning_damage", 5)))]);

        [Fact]
        public void A_storm_strikes_the_monsters_in_it_for_its_duration()
        {
            var s = InWorld(Thunderstorm, 1000, (240, 200), (300, 200));

            Cast(s, CastAt(40, 0), 0);
            var sent = Run(s, 0.033, 4);

            Assert.Equal(5, sent.Count(m => Convert.ToHexString(m, 0, 2) == "01CD"));   // 2 s / 0.35 s
            Assert.Equal(1000, s.MonsterLife(1));
        }

        // Contagion: 117 chaos a minute for 5 s in radius 17, spread on death.
        static readonly Poe2Gems.Gem Contagion = SpellGem("ContagionPlayer", ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 1000,
            [new("ContagionPlayer", [], S(("base_skill_effect_duration", 5000), ("active_skill_base_area_of_effect_radius", 17)),
                S(("base_chaos_damage_to_deal_per_minute", 1170)))]);

        [Fact]
        public void Contagion_burns_the_monsters_in_its_area_and_spreads_when_one_dies()
        {
            // 0 takes it and dies (10 life at 19.5 a second); 1, 16 cells from 0 and outside the cast's area, catches it.
            var s = InWorld(Contagion, 10, (240, 200), (256, 200));

            Assert.Equal(SpellKind.Contagion, s.SpellOf(SpellId)!.Kind);
            Cast(s, CastAt(36, 0), 0);
            Run(s, 0.033, 0.7);
            Assert.True(s.MonsterSpellDot(0) > 0);
            Assert.Equal(0, s.MonsterSpellDot(1));

            Run(s, 0.733, 1.6);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.True(s.MonsterSpellDot(1) > 0);
            Run(s, 1.633, 3);
            Assert.Equal(0, s.MonsterLife(1));
        }

        [Fact]
        public void A_storm_ticked_rarely_strikes_as_often_as_one_ticked_often()
        {
            (int Hits, int Life) Storm(double step)
            {
                var s = InWorld(Thunderstorm, 1000, (240, 200));
                Cast(s, CastAt(40, 0), 0);
                var sent = new List<byte[]>(Run(s, 0.033, 0.65));
                for (double t = 0.65 + step; t < 6; t += step) { sent.AddRange(s.Tick(t)); sent.AddRange(s.Tick(t)); }
                return (sent.Count(m => m[0] == 0x01 && m[1] == 0xcd), s.MonsterLife(0));
            }
            var often = Storm(0.033);
            Assert.Equal(5, often.Hits);
            Assert.Equal(often, Storm(0.8));                                 // two pulses or more in a step
            Assert.Equal(often, Storm(5));
        }

        [Fact]
        public void A_burning_wall_strikes_once_and_burns_only_who_stands_in_it()
        {
            var s = InWorld(FlameWall, 1000, (230, 215));
            Cast(s, CastAt(30, 0), 0);
            var sent = Run(s, 0.033, 1);
            double from = 1.033;
            void Until(double at, double dot, int ground) { sent.AddRange(Run(s, from, at)); from = at + 0.033; Assert.Equal((dot, ground), (s.MonsterSpellDot(0), s.SpellGroundEffects)); }
            Until(1.2, 1.75, 1);
            Send(s, 0, 300, 215, 1.2);
            Until(1.8, 0, 1);                                                // out of it the burn ends at once
            Send(s, 0, 230, 215, 1.8);
            Until(2.4, 1.75, 1);                                             // in again: the same burn, not a second one on top
            Send(s, 0, 300, 215, 2.4);
            Until(3, 0, 1);
            Send(s, 0, 230, 215, 3);
            Until(4.5, 1.75, 1);
            Assert.Equal([0], Struck(s, sent, 1));                           // the impact is the wall's first contact only
            Until(6, 0, 0);                                                  // the wall is gone, and the burn with it
            int left = s.MonsterLife(0);
            Assert.InRange(left, 986, 994);
            Send(s, 0, 300, 215, 6);
            Until(6.6, 0, 0);
            Send(s, 0, 230, 215, 6.6);
            Until(9, 0, 0);
            Assert.Equal(left, s.MonsterLife(0));
        }

        [Fact]
        public void Two_contagions_that_spread_at_once_give_the_survivor_one()
        {
            // Infected one second apart; both die in the same moment.
            List<double> Survivor(params int[] killed)
            {
                var s = InWorld(Contagion, 1000, (240, 200), (242, 206), (252, 200));
                Cast(s, CastOn(s.MonsterId(0), 240, 200), 0);
                Run(s, 0.033, 0.99);
                Cast(s, CastOn(s.MonsterId(1), 242, 206), 1);
                Run(s, 1.033, 1.9);
                Assert.True(s.MonsterSpellDot(0) > 0 && s.MonsterSpellDot(1) > 0 && s.MonsterSpellDot(2) == 0);
                foreach (int i in killed) _ = s.DamageMonsterQuietly(i, 1000, 1.9).Count();
                var trace = new List<double>();
                for (double t = 1.9; t < 9; t += 0.1) { s.Tick(t); trace.Add(s.MonsterSpellDot(2)); trace.Add(s.MonsterLife(2)); }
                return trace;
            }
            var both = Survivor(0, 1);
            Assert.Equal(both, Survivor(1, 0));
            Assert.Equal(both, Survivor(1));                                 // no more than one spread alone gives
            Assert.Contains(19.5, both);
            Assert.Equal(0, both[^2]);
            Assert.InRange(1000 - both[^1], 80, 100);                        // 19.5 a second for the five seconds of a fresh contagion
        }
    }

    public class Debuffs
    {
        // Living Bomb: 10-15 fire in radius 25 round its monster when it has taken enough damage or died: "Dealing enough
        // damage to the enemy, or killing it outright, causes the seed to explode". Its duration (2 s here) ends it.
        static readonly Poe2Gems.Gem LivingBomb = SpellGem("LivingBombPlayer", ["Spell", "Damage", "Area", "Fire", "Duration"], 600,
            [new("LivingBombPlayer", ["is_area_damage"], S(("base_skill_effect_duration", 2000), ("active_skill_base_area_of_effect_radius", 25),
                    ("living_bomb_damage_threshold_%_of_ailment_threshold", 20)),
                S(("spell_minimum_base_fire_damage", 10), ("spell_maximum_base_fire_damage", 15)))]);

        [Fact]
        public void A_bomb_explodes_round_its_monster_when_it_has_taken_enough_damage()
        {
            var s = InWorld(LivingBomb, 1000, (230, 200), (245, 200), (300, 200));

            Cast(s, CastOn(s.MonsterId(0), 230, 200), 0);
            Run(s, 0.033, 1);
            int enough = (int)Math.Ceiling(s.MonsterAilmentThreshold(0) * 0.2);
            _ = s.DamageMonsterQuietly(0, enough - 1, 1).Count();
            Run(s, 1.033, 1.3);
            Assert.Equal(1000, s.MonsterLife(1));                            // one short of the threshold
            _ = s.DamageMonsterQuietly(0, 1, 1.3).Count();
            Run(s, 1.333, 1.8);

            Assert.InRange(s.MonsterLife(1), 985, 990);
            Assert.Equal(1000, s.MonsterLife(2));
        }

        [Fact]
        public void A_bomb_whose_time_is_up_does_nothing()
        {
            var s = InWorld(LivingBomb, 1000, (230, 200), (245, 200));

            Cast(s, CastOn(s.MonsterId(0), 230, 200), 0);
            Run(s, 0.033, 3);

            Assert.Equal((1000, 1000), (s.MonsterLife(0), s.MonsterLife(1)));
        }

        // As Tornado: 1200 chaos a minute in radius 22 for 2 s, no hit.
        static readonly Poe2Gems.Gem Ritual = SpellGem("TornadoPlayer", ["Spell", "Chaos", "Duration", "Area", "DamageOverTime"], 1000,
            [new("TornadoPlayer", [], S(("base_skill_effect_duration", 2000), ("active_skill_base_area_of_effect_radius", 22)),
                S(("base_chaos_damage_to_deal_per_minute", 1200)))]);

        [Fact]
        public void An_area_of_damage_over_time_burns_the_monsters_in_it_for_its_duration()
        {
            var s = InWorld(Ritual, 1000, (230, 200), (260, 200), (228, 202));
            _ = s.DamageMonsterQuietly(2, 1000, 0).Count();                  // the corpse it marks

            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 4);

            Assert.InRange(1000 - s.MonsterLife(0), 36, 44);                // 20 a second for 2 s
            Assert.Equal(1000, s.MonsterLife(1));
        }

        [Fact]
        public void A_bomb_goes_with_its_monster_and_bursts_at_its_death_but_not_at_its_end()
        {
            // The bearer, an observer at the place it was marked and one where it goes to.
            (int Old, int New, double At) Bomb(bool moves, int? damage)
            {
                var s = InWorld(LivingBomb, 1000, (230, 200), (232, 215), (330, 215));
                Cast(s, CastOn(s.MonsterId(0), 230, 200), 0);
                Run(s, 0.033, 0.7);
                if (moves) Send(s, 0, 330, 200, 0.7);
                Run(s, 0.733, 1.5);
                Assert.Equal((1000, 1000), (s.MonsterLife(1), s.MonsterLife(2)));
                if (damage is { } d) _ = s.DamageMonsterQuietly(0, d, 1.5).Count();
                double at = 0;
                for (double t = 1.5; t < 8; t += 0.05) { s.Tick(t); if (at == 0 && s.MonsterLife(1) + s.MonsterLife(2) < 2000) at = t; }
                return (1000 - s.MonsterLife(1), 1000 - s.MonsterLife(2), at);
            }
            Assert.Equal((0, 0, 0.0), Bomb(true, null));                     // its two seconds run out: nothing
            foreach (int damage in new[] { 200, 1000 })                      // its threshold, and its bearer's death
            {
                var (old, at, when) = Bomb(true, damage);
                Assert.Equal(0, old);
                Assert.InRange(at, 10, 15);
                Assert.InRange(when, 1.5, 2);
                (old, at, _) = Bomb(false, damage);
                Assert.InRange(old, 10, 15);
                Assert.Equal(0, at);
            }
        }
    }

    public class Channels
    {
        // Incinerate: 2-4 fire in a cone (20° each side, radius 58) every 250 ms while held.
        static readonly Poe2Gems.Gem Incinerate = SpellGem("IncineratePlayer", ["Spell", "Fire", "Channel", "Area", "DamageOverTime"], 250,
            [new("IncineratePlayer", ["is_area_damage"], S(("incinerate_cone_angle", 20), ("active_skill_base_area_of_effect_radius", 58)),
                S(("spell_minimum_base_fire_damage", 2), ("spell_maximum_base_fire_damage", 4), ("base_fire_damage_to_deal_per_minute", 101)))], mana: 0);

        [Fact]
        public void A_channel_hits_in_its_cone_while_held_and_stops_on_release()
        {
            var s = InWorld(Incinerate, 10_000, (230, 205), (200, 230));

            var first = s.Handle(CastAt(30, 0), 0);
            Assert.Single(first, m => Convert.ToHexString(m, 0, 2) == "01C8");
            var held = Run(s, 0.033, 1.2);
            Assert.DoesNotContain("01C8", Ids(held));                        // one action for the whole channel
            int hits = held.Count(m => Convert.ToHexString(m, 0, 2) == "01CD");
            Assert.InRange(hits, 4, 5);
            Assert.Equal(10_000, s.MonsterLife(1));                          // behind the cone

            s.Handle(InstanceCombatPoe2Tests.Release, 1.2);
            var after = Run(s, 1.4, 2.5);
            Assert.DoesNotContain("01CD", Ids(after));
        }

        [Fact]
        public void A_channel_ends_with_the_mana_and_a_press_after_recovery_works()
        {
            var gem = SpellGem("IncineratePlayer", ["Spell", "Fire", "Channel", "Area", "DamageOverTime"], 250,
                [new("IncineratePlayer", ["is_area_damage"], S(("incinerate_cone_angle", 20), ("active_skill_base_area_of_effect_radius", 58)),
                    S(("spell_minimum_base_fire_damage", 2), ("spell_maximum_base_fire_damage", 4)))], mana: 20);
            var s = InWorld(gem, 10_000, (230, 205));
            s.Handle(CastAt(30, 0), 0);
            var hits = new List<double>();
            for (double t = 0.02; t < 4; t += 0.02) if (s.Tick(t).Any(m => m[0] == 0x01 && m[1] == 0xcd)) hits.Add(Math.Round(t, 2));
            Assert.True(hits.Count == 2 && hits[^1] < 0.7 && s.PlayerMana < 20, string.Join(' ', hits) + " mana " + s.PlayerMana);
            s.Handle(InstanceCombatPoe2Tests.Release, 4);
            s.Handle(CastAt(30, 0), 4.1);
            Assert.DoesNotContain("01CD", Ids(Run(s, 4.1, 5)));
            s.Handle(InstanceCombatPoe2Tests.Release, 5);
            double back = 5;
            for (; s.PlayerMana < 20 && back < 200; back += 0.25) s.Tick(back);
            s.Handle(CastAt(30, 0), back);
            Assert.Contains("01CD", Ids(Run(s, back + 0.033, back + 1)));
        }
    }

    public class Costs
    {
        [Fact]
        public void A_spell_without_enough_mana_is_not_cast()
        {
            var expensive = SpellGem("LightningBoltPlayer", ["Spell", "Area", "Lightning"], 850,
                [new("LightningBoltPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 8)),
                    S(("spell_minimum_base_lightning_damage", 3), ("spell_maximum_base_lightning_damage", 13)))], mana: 1000);
            var s = InWorld(expensive, 100, (230, 200));

            Assert.Empty(Cast(s, CastAt(30, 0), 0));
            Run(s, 0.033, 1);
            Assert.Equal(100, s.MonsterLife(0));
        }

        [Fact]
        public void A_shocked_monster_takes_more_damage()
        {
            // Lightning Bolt's +200 % shock chance on 10-life monsters: shocked at once.
            var s = InWorld(Areas.LightningBolt, 30, (230, 200));
            Cast(s, CastAt(30, 0), 0);
            Run(s, 0.033, 0.7);

            Assert.True(s.MonsterShockFactor(0, 0.8) > 1 || s.MonsterLife(0) == 0);
        }

        [Fact]
        public void A_held_spell_casts_again_when_its_cast_ends()
        {
            var s = InWorld(Spark, 10_000, (230, 200));

            s.Handle(CastAt(30, 0), 0);
            var sent = Run(s, 0.033, 1.5);

            Assert.Equal(2, sent.Count(m => Convert.ToHexString(m, 0, 2) == "01C8"));   // at 0.7 and 1.4
        }
    }

    public class WeaponSpells
    {
        // Firebolt (a staff's own spell): 7-10 fire, its explosion radius 7; GEPL 7000 as the gem table has it.
        static readonly Poe2Gems.Gem Firebolt = SpellGem("FireboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Fire", "Area"], 900,
            [new("FireboltPlayer", ["base_is_projectile"], S(("projectile_maximum_range_override", 100)),
                S(("spell_minimum_base_fire_damage", 7), ("spell_maximum_base_fire_damage", 10))),
             new("FireboltExplosionPlayer", ["is_area_damage"], S(("active_skill_base_area_of_effect_radius", 7)), [])], mana: 0);

        static readonly Poe2Items.ItemType Staff = new("Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff1", 2200, "Ashen Staff", 2,
            1, 4, 1, 0, ["Base"], ItemClass: 8, Wieldable: 2, StartingClasses: [1],
            Grants: new(28, "FireboltPlayer", "Firebolt", 900, [[1, 7000, 8000, 7, 10]]));

        [Fact]
        public void A_weapons_own_spell_found_in_the_gem_table_is_played_as_that_spell()
        {
            var table = new Poe2Gems([Firebolt], []);
            var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch), Staff));
            var monsters = new[] { (230, 200), (233, 203), (250, 230) }.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(m.Item1, m.Item2, 1000, MonsterObjectPoe2.BaseComponents))).ToList();
            var s = new InstanceSessionPoe2(player, monsters: monsters, random: new Random(1), gemTable: table, weapon: Staff);
            s.Handle(AreaGenerated, 0);

            Assert.Equal("FireboltPlayer", s.SpellOf(Poe2StartingSkills.WeaponGrantedSkillId)!.EffectId);
            s.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.WeaponGrantedSkillId.ToString("X8") + "0400FF00" + 30.ToString("X8") + 0.ToString("X8")), 0);
            s.Handle(InstanceCombatPoe2Tests.Release, 0);
            Run(s, 0.033, 2);

            Assert.True(s.MonsterLife(0) < 1000);                            // struck
            Assert.True(s.MonsterLife(1) < 1000);                            // in the explosion (4 cells off)
            Assert.Equal(1000, s.MonsterLife(2));
        }
    }

    public class Data
    {
        [Fact]
        public void A_stat_both_constant_and_per_level_adds_up()
        {
            var gem = SpellGem("FrostBombPlayer", ["Spell", "Area"], 800,
                [new("FrostBombPlayer", [], S(("active_skill_base_area_of_effect_radius", 24)),
                    S(("spell_minimum_base_cold_damage", 7), ("spell_maximum_base_cold_damage", 11)), S(("active_skill_base_area_of_effect_radius", 7)))]);

            Assert.Equal(31, Poe2Spells.Resolve(gem, 1)!.Main!.Radius);
        }

        [Fact]
        public void The_gem_table_loads_the_spell_values()
        {
            string path = Path.Combine(Path.GetTempPath(), $"gems-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, """
                {"skills":[
                 {"id":"Metadata/Items/Gems/SkillGemSpark","row":4500,"name":"Spark","hash":1,"kind":"skill",
                  "effect":{"row":36,"id":"SparkPlayer","hash":2,"activeSkill":"spark","castMs":700,"types":["Spell","Projectile"],
                   "sets":[{"id":"SparkPlayer","flags":["base_is_projectile"],"stats":{"base_skill_effect_duration":2000}},{"id":"SparkColdInfusedPlayer","flags":["projectiles_nova"],"stats":{}}]},
                  "levels":[[1,100,[200,201],{"attackMs":0,"reach":0,"hits":[[0,0]],"mana":5,
                   "sets":[{"set":0,"stats":{"base_number_of_projectiles":4},"damage":{"lightning":[1,10]}},{"set":1,"stats":{},"damage":{"cold":[7,11]}}]}]]}
                ],"uncut":[]}
                """);
            try
            {
                var gem = Poe2Gems.Load(path).FindRow(4500)!;
                var def = Poe2Spells.Resolve(gem, 1)!;

                Assert.Equal(SpellKind.Projectile, def.Kind);
                Assert.Equal(700, def.CastMs);
                Assert.Equal(2000, def.Main!.DurationMs);
                Assert.Equal(4, def.Main.Projectiles);
                Assert.Equal([new SpellDamage(Poe2DamageType.Lightning, 1, 10)], def.Main.Hit);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(new[] { "Spell", "Projectile", "Chains" }, true, SpellKind.Projectile)]
        [InlineData(new[] { "Spell", "Chains", "Lightning" }, false, SpellKind.Chain)]
        [InlineData(new[] { "Spell", "Area", "Nova" }, false, SpellKind.Nova)]
        [InlineData(new[] { "Spell", "Area", "Storm" }, false, SpellKind.Storm)]
        [InlineData(new[] { "Spell", "Channel", "Area" }, false, SpellKind.Channel)]
        [InlineData(new[] { "Spell", "Area" }, false, SpellKind.Area)]
        [InlineData(new[] { "Spell", "Damage" }, false, SpellKind.Chain)]
        [InlineData(new[] { "Spell", "Hit" }, false, SpellKind.Chain)]      // the type's name on 1.0
        [InlineData(new[] { "Spell", "Area", "AppliesCurse" }, false, SpellKind.None)]
        [InlineData(new[] { "Spell", "Minion", "Area" }, false, SpellKind.None)]
        public void Spells_are_classified_by_their_types(string[] types, bool projectile, SpellKind kind)
        {
            var part = Poe2Spells.Payload("X", (projectile ? new[] { "base_is_projectile" } : []).ToHashSet(), new Dictionary<string, int>(),
                new Dictionary<string, (int Min, int Max)> { ["fire"] = (1, 2) }, new Dictionary<string, int>());

            Assert.Equal(kind, Poe2Spells.KindOf("SomethingPlayer", types.ToHashSet(), [part]));
        }

        [Fact]
        public void A_spell_without_damage_is_left_to_the_other_skills()
        {
            var part = Poe2Spells.Payload("X", new HashSet<string> { "base_deal_no_damage" }, new Dictionary<string, int>(),
                new Dictionary<string, (int Min, int Max)> { ["fire"] = (1, 2) }, new Dictionary<string, int>());

            Assert.Equal(SpellKind.None, Poe2Spells.KindOf("BuffPlayer", new HashSet<string> { "Spell", "Area" }, [part]));
        }
    }
}
