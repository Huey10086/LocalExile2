using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Light stun, heavy stun and primed for stun (PORTING-POE2.md, wave 82: StunPoe2, InstanceSessionPoe2.Stun.cs).</summary>
public class StunPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Player = InstanceSessionPoe2.DefaultPlayerId;

    [Fact]
    public void The_light_stun_chance_is_the_hit_against_the_threshold_from_15_percent()
    {
        Assert.Equal(0, StunPoe2.LightStunChance(14, 100));
        Assert.Equal(0.15, StunPoe2.LightStunChance(15, 100), 6);
        Assert.Equal(0.5, StunPoe2.LightStunChance(50, 100), 6);
        Assert.Equal(1, StunPoe2.LightStunChance(250, 100));
        Assert.Equal(0, StunPoe2.LightStunChance(50, 0));
    }

    [Fact]
    public void Physical_and_melee_hits_build_up_more()
    {
        // The player's: 50 % more each; the monsters' (Monster.ot): physical 100 %, melee 33 % more.
        Assert.Equal(225, StunPoe2.StunDamage(100, 0, physical: true, melee: true, byPlayer: true), 6);
        Assert.Equal(150, StunPoe2.StunDamage(100, 0, physical: false, melee: true, byPlayer: true), 6);
        Assert.Equal(266, StunPoe2.StunDamage(100, 0, physical: true, melee: true, byPlayer: false), 6);
        Assert.Equal(200, StunPoe2.StunDamage(100, 0, physical: true, melee: false, byPlayer: false), 6);
        Assert.Equal(0, StunPoe2.StunDamage(100, -100, physical: true, melee: true, byPlayer: true));   // Boneshatter's strike
        Assert.Equal(300, StunPoe2.StunDamage(100, 200, physical: false, melee: false, byPlayer: true), 6);
    }

    // 100 damage, 40 of it physical: 60 + 40 x 1.5 = 120 from the player, 60 + 40 x 2 = 140 from a monster (1.0 client: the physical
    // multiplier of stun is the physical part's own).
    [Fact]
    public void Only_the_physical_part_of_a_hit_stuns_more()
    {
        Assert.Equal(120, StunPoe2.StunDamage(100, 0, 0.4, melee: false, byPlayer: true), 6);
        Assert.Equal(180, StunPoe2.StunDamage(100, 0, 0.4, melee: true, byPlayer: true), 6);
        Assert.Equal(140, StunPoe2.StunDamage(100, 0, 0.4, melee: false, byPlayer: false), 6);

        double Built(double? physical)
        {
            var s = Fight(4, stuns: true);
            s.StunRandom = new Random(0);
            WornStats.Set(s, "_playerHitElements", Poe2SkillKinds.Element.Fire);   // a fire gem, as Oil Grenade has no physical element
            WornStats.Set(s, "_hitPhysicalShare", physical!);
            WornStats.Call(s, "StunMonster", 0, 10, 0, 0.0);
            return s.MonsterStunShare(0);
        }
        double none = Built(null);
        Assert.True(none > 0);
        Assert.Equal(1.5, Built(1) / none, 6);
        Assert.Equal(1.2, Built(0.4) / none, 6);

        // A minion's hit has its own share, not that of the player's hit it comes in (HitWith), and takes the one given with it.
        double OfMinion(double? own)
        {
            var s = Fight(4, stuns: true);
            s.StunRandom = new Random(0);
            WornStats.Set(s, "_hitPhysicalShare", 1.0);
            Func<IEnumerable<byte[]>> stun = () => (IEnumerable<byte[]>)WornStats.Call(s, "StunMonster", 0, 10, 0, 0.0)!;
            Func<IEnumerable<byte[]>> hit = own is null ? stun : () => (IEnumerable<byte[]>)WornStats.Call(s, "WithChaosShare", 0.0, 10.0, stun, own * 10)!;
            WornStats.Call(s, "HitWith", Poe2SkillKinds.Element.Fire, null, hit);
            return s.MonsterStunShare(0);
        }
        Assert.Equal(none, OfMinion(null), 6);
        Assert.Equal(1.2, OfMinion(0.4) / none, 6);

        double Taken(params (Poe2DamageType, int)[] parts)
        {
            var s = Fight(4, stuns: true);
            s.PlayerHeavyStunnableOverride = true;
            s.StunRandom = new Random(0);
            WornStats.Set(s, "_playerHitParts", parts);
            WornStats.Call(s, "StunPlayer", 0, 4, new Poe2Monsters.Attack(4, 4, 2000, 7, 21391, 26777), 0.0);
            return s.PlayerStunShare;
        }
        double whole = Taken((Poe2DamageType.Physical, 4));
        Assert.True(whole > 0);
        Assert.Equal(0.5, Taken((Poe2DamageType.Fire, 4)) / whole, 6);
        Assert.Equal(0.75, Taken((Poe2DamageType.Fire, 2), (Poe2DamageType.Physical, 2)) / whole, 6);
    }

    // The client begins a heavy stun by itself when its own bar is full. That bar in its whole numbers and frames (1.0: 0x14221b000, 0x1422155c0), fed with
    // the bytes sent: never full on its own, whatever the hits and the pauses, and full with the very hit that stuns on the server.
    [Theory]
    [InlineData(264, 1)]
    [InlineData(414, 2)]
    [InlineData(246, 3)]
    [InlineData(57, 4)]
    public void The_clients_stun_bar_is_full_with_the_same_hit_as_the_servers(int poise, int seed)
    {
        var s = Fight(4, stuns: true);
        var monster = ((IReadOnlyList<Poe2Monster>)WornStats.Get(s, "_monsters")!)[0];
        WornStats.Set(s, "_monsters", new List<Poe2Monster> { monster with { Object = new MonsterObjectPoe2(205, 200, 1_000_000, MonsterObjectPoe2.BaseComponents) } });
        WornStats.SetMonsterLife(s, 0, 1_000_000);
        (s.StunBar, s.LightStunScale, s.StunRandom) = (true, false, new FixedRandom(0.999));
        s.HitTypes = new([.. Enumerable.Repeat((poise, poise / 2), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
        WornStats.Set(s, "_playerHitElements", Poe2SkillKinds.Element.Fire);
        var random = new Random(seed);
        double now = 0, bar = 0, part = 0, delay = 0;
        int stuns = 0;
        for (int n = 0; n < 400 && stuns < 6; n++)
        {
            double until = now + (random.Next(6) == 0 ? 8 + 6 * random.NextDouble() : 0.3 + random.NextDouble());
            while (now < until)
            {
                double frame = Math.Min(0.008, until - now);
                now += frame;
                if ((delay -= frame) > 0) continue;
                part -= Math.Floor(poise * 0.05) * frame;
                (bar, part) = (Math.Max(0, bar + Math.Truncate(part)), part - Math.Truncate(part));
            }
            var hit = new byte[40];
            WornStats.Call(s, "TrackHit", hit, 0, now);
            bool held = s.MonsterHeavyStunned(0, now);
            WornStats.Call(s, "StunMonster", 0, random.Next(poise / 30 + 1, poise / 8 + 3), 0, now);
            byte sent = HitBuildupPoe2.Of(hit)[HitBuildupPoe2.HeavyStun];
            if (held) { Assert.Equal(0, sent); continue; }
            delay = 8;
            if (s.MonsterHeavyStunned(0, now))
            {
                Assert.Equal(HitBuildupPoe2.Full, sent);
                (bar, stuns) = (0, stuns + 1);
                now += 120;      // (its threshold is higher for a while after a stun)
                continue;
            }
            bar += HitBuildupPoe2.Gain(sent, Poe2AilmentConstants.HeavyStunDamageScale, poise, 1);
            Assert.True(bar < poise, $"hit {n}: the client's bar {bar} of {poise}");
            Assert.InRange(s.MonsterStunShare(0) - bar / poise, -0.02, 0.05 + 2.0 / poise);
        }
        Assert.True(stuns >= 3, $"{stuns}");
    }

    // 40 on 67 life are 60 %, though only 28 % of the poise threshold of 142; 6000 on 214000 life are 3 %, none, though 19 % of 31000.
    [Theory]
    [InlineData(67, 142, 40, 0.4, true)]
    [InlineData(214_000, 31_000, 6000, 0.1, false)]
    public void A_monsters_light_stun_chance_is_by_its_maximum_life(int life, int poise, int damage, double roll, bool stunned)
    {
        var s = Fight(4, stuns: true);
        var monster = ((IReadOnlyList<Poe2Monster>)WornStats.Get(s, "_monsters")!)[0];
        WornStats.Set(s, "_monsters", new List<Poe2Monster> { monster with { Object = new MonsterObjectPoe2(205, 200, (uint)life, MonsterObjectPoe2.BaseComponents) } });
        WornStats.SetMonsterLife(s, 0, life);
        (s.StunBar, s.LightStunScale, s.StunRandom) = (true, false, new FixedRandom(roll));
        s.HitTypes = new([.. Enumerable.Repeat((poise, poise / 2), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
        WornStats.Set(s, "_playerHitElements", Poe2SkillKinds.Element.Fire);
        WornStats.Call(s, "StunMonster", 0, damage, 0, 0.0);
        Assert.Equal(stunned, s.MonsterStunned(0, 0.1));
        Assert.False(s.MonsterHeavyStunned(0, 0.1));
        Assert.Equal(damage * 0.58 / poise, s.MonsterStunShare(0), 6);   // the heavy stun's bar is by the poise threshold
    }

    // The table's scale is for the chance and the minimum of 15 % for what comes out. On a monster (58): 25 % of the threshold is
    // 14.5 %, none; 26 % is 15.08 %. On a player (44): 34 % is 14.96 %, none; 35 % is 15.4 %.
    [Fact]
    public void The_minimum_light_stun_chance_is_for_the_scaled_chance()
    {
        const double Monster = Poe2AilmentConstants.LightStunRatioScale, OnPlayer = Poe2AilmentConstants.LightStunRatioScalePlayer;
        Assert.Equal(0, StunPoe2.LightStunChance(25, 100, Monster));
        Assert.Equal(0.1508, StunPoe2.LightStunChance(26, 100, Monster), 6);
        Assert.Equal(0, StunPoe2.LightStunChance(34, 100, OnPlayer));
        Assert.Equal(0.154, StunPoe2.LightStunChance(35, 100, OnPlayer), 6);
    }

    // A fire hit of 10 on the zombie's 20 life: 50 %, scaled 29 %. The zombie's 10 on the player's 58 life: 10 x 2 x 1.33 = 26.6, 45.9 %,
    // scaled 20.2 %, with the 29 % more of level 65 26.0 %. The heavy stun's bar takes neither.
    [Fact]
    public void The_light_stun_scale_is_on_by_default_and_leaves_the_heavy_stun_alone()
    {
        if (Environment.GetEnvironmentVariable("Game_POE2_LIGHT_STUN_SCALE") is null) Assert.True(Fight(10, stuns: true).LightStunScale);
        (bool Stunned, double Bar) OnMonster(bool scale)
        {
            var s = Fight(10, stuns: true);
            (s.LightStunScale, s.StunRandom) = (scale, new FixedRandom(0.4));
            WornStats.Set(s, "_playerHitElements", Poe2SkillKinds.Element.Fire);
            bool stunned = ((IEnumerable<byte[]>)WornStats.Call(s, "StunMonster", 0, 10, 0, 0.0)!).Any();
            return (stunned, s.MonsterStunShare(0));
        }
        var (whole, scaled) = (OnMonster(false), OnMonster(true));
        Assert.Equal((true, false), (whole.Stunned, scaled.Stunned));
        Assert.True(whole.Bar > 0);
        Assert.Equal(whole.Bar, scaled.Bar);

        (bool Stunned, double Bar) OnPlayer(bool scale, int more)
        {
            var s = Fight(10, stuns: true, new Poe2Monsters.LevelStats(65, 20, 10, 0, 0, 0, 0, LightStunDamage: more));
            (s.LightStunScale, s.PlayerHeavyStunnableOverride, s.StunRandom) = (scale, true, new FixedRandom(0.23));
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "StunPlayer", 0, 10, new Poe2Monsters.Attack(10, 10, 2000, 7, 21391, 26777), 0.0)!) { }
            return (s.PlayerStunned(0.1), s.PlayerStunShare);
        }
        Assert.Equal((true, false, true), (OnPlayer(false, 29).Stunned, OnPlayer(true, 0).Stunned, OnPlayer(true, 29).Stunned));
        Assert.Equal(26.6 / 58, OnPlayer(false, 0).Bar, 6);
        Assert.Equal(26.6 / 58, OnPlayer(true, 29).Bar, 6);
    }

    // KeywordPopups rows 57 and 58: "Any Hit has a chance to cause a Light Stun"; the client keeps one off for the energy shield only
    // with a stat of its own (0x142778880).
    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void A_hit_the_energy_shield_takes_whole_stuns_as_any_other(int shield)
    {
        var s = Fight(10, stuns: true);
        s.StunRandom = new FixedRandom(0.1);
        WornStats.Set(s, "_maximumEnergyShield", shield);
        WornStats.Set(s, "_playerEnergyShield", shield);
        int life = s.PlayerLife;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(20, 20, 2000, 7, 21391, 26777), 0.0, 0, false);
        Assert.Equal(shield > 0, s.PlayerLife == life);
        Assert.True(s.PlayerStunned(0.1));
    }

    [Fact]
    public void The_level_stats_have_the_inherent_light_stun_damage()
    {
        Assert.True(PresetWorldPoe2.Ready);
        var levels = Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json"));
        Assert.Equal((0, 2, 29, 59), (levels[0].LightStunDamage, levels[4].LightStunDamage, levels[64].LightStunDamage, levels[79].LightStunDamage));
    }

    static double Never() => 1;
    static double Always() => 0;

    [Fact]
    public void A_full_buildup_heavy_stuns_for_two_seconds_and_starts_again()
    {
        var p = new StunPoe2.Poise();
        Assert.Equal(StunPoe2.Outcome.None, p.Hit(10, 100, MonsterRarity.Normal, 0, Never, 0));
        Assert.Equal(StunPoe2.Outcome.None, p.Hit(80, 100, MonsterRarity.Normal, 0, Never, 1));
        Assert.Equal(StunPoe2.Outcome.Heavy, p.Hit(10, 100, MonsterRarity.Normal, 0, Never, 2));
        Assert.Equal(0, p.Buildup);
        Assert.True(p.HeavyStunned(3.9));
        Assert.False(p.Stunned(4.1));
        // No build-up while heavy-stunned.
        Assert.Equal(StunPoe2.Outcome.None, p.Hit(50, 100, MonsterRarity.Normal, 0, Always, 3));
        Assert.Equal(0, p.Buildup);
    }

    [Fact]
    public void A_light_stun_is_rolled_from_its_chance()
    {
        var p = new StunPoe2.Poise();
        Assert.Equal(StunPoe2.Outcome.None, p.Hit(30, 100, MonsterRarity.Normal, 0, () => 0.31, 0));      // 30 %: a miss
        Assert.Equal(StunPoe2.Outcome.Light, p.Hit(30, 100, MonsterRarity.Normal, 0, () => 0.29, 1));     // a hit
        Assert.True(p.Stunned(1.49));
        Assert.False(p.Stunned(1.51));                                                                      // 0.5 s
        Assert.Equal(60, p.Buildup, 6);                                                                     // both built up
        var q = new StunPoe2.Poise();
        Assert.Equal(StunPoe2.Outcome.None, q.Hit(10, 100, MonsterRarity.Normal, 0, () => throw new InvalidOperationException(), 0));
    }

    [Fact]
    public void The_buildup_decays_after_eight_seconds_without_a_hit()
    {
        var p = new StunPoe2.Poise();
        p.Hit(50, 100, MonsterRarity.Normal, 0, Never, 0);
        p.Decay(100, 8);
        Assert.Equal(50, p.Buildup, 6);
        p.Decay(100, 10);                                                                                   // 5 % a second
        Assert.Equal(40, p.Buildup, 6);
        p.Decay(100, 30);
        Assert.Equal(0, p.Buildup);
    }

    [Fact]
    public void A_crushing_blow_on_a_primed_target_heavy_stuns_it()
    {
        var p = new StunPoe2.Poise();
        p.Hit(45, 100, MonsterRarity.Normal, 0, Never, 0);
        Assert.True(p.Primed(100, MonsterRarity.Normal));       // 40 % for a normal monster
        Assert.False(p.Primed(100, MonsterRarity.Rare));        // 60 % for a rare one
        Assert.Equal(StunPoe2.Outcome.None, p.Hit(1, 100, MonsterRarity.Rare, StunPoe2.CrushingStunPercent, Never, 1));
        Assert.Equal(StunPoe2.Outcome.Heavy, p.Hit(1, 100, MonsterRarity.Normal, StunPoe2.CrushingStunPercent, Never, 2));
    }

    [Fact]
    public void The_actor_animation_message_is_header_float_and_row()
    {
        Assert.Equal(Convert.FromHexString("01FC" + "00000042" + "00000000" + "00" + "0000" + "40000000" + (Poe2Build.Is101 ? "00FB00" : Poe2Build.Is100 ? "00FA00" : "00E7")),
            StunPoe2.ActorAnimation(0x42, 2f, StunPoe2.HeavyStunAnimation));
        // 1.0's last byte is the interruption's kind, by the client's own numbers.
        if (!Poe2Build.Is100) return;
        foreach (var (kind, last) in new[] { (StunPoe2.Interruption.HeavyStun, 1), (StunPoe2.Interruption.Electrocution, 2), (StunPoe2.Interruption.LightStun, 3) })
            Assert.Equal(last, StunPoe2.ActorAnimation(0x42, 2f, StunPoe2.HeavyStunAnimation, kind)[^1]);
    }

    [Fact]
    public void A_heavy_stun_with_a_knockback_fills_the_stun_byte_and_not_the_distance()
    {
        // The knockback's u16 comes after the four build-up bytes.
        var hit = InstanceSkillsPoe2.ActionHit(0x42, Player, InstanceSkillsPoe2.MeleeHitFlags, 0x80, sequence: null, knockback: 35);
        var heavy = StunPoe2.WithHeavyStun(hit);
        Assert.Equal([HitBuildupPoe2.Full, 0, 0, 0], HitBuildupPoe2.Of(heavy));
        Assert.Equal(hit[..^6], heavy[..^6]);
        Assert.Equal([0, 0, 0, 0, 35], heavy[^5..]);
    }

    // The player (life 58) at (200, 200), a zombie in reach at (205, 200) that swings every 2 s for `damage`, hitting at 1 s.
    static InstanceSessionPoe2 Fight(int damage, bool stuns, Poe2Monsters.LevelStats? level = null)
    {
        var skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var attack = new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, level, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: skills),
            monsters: [zombie], random: new Random(1)) { StunMessages = stuns };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    internal static bool IsActionHit(byte[] m) => m.Length > 2 && m[0] == 0x01 && m[1] == 0xcd;
    internal static ushort HitFlags(byte[] m) => (ushort)(m[StunPoe2.ActionHitFlagsAt] << 8 | m[StunPoe2.ActionHitFlagsAt + 1]);
    static byte[] UseSkill => Convert.FromHexString("01A500" + ActorSkillsPoe2.FirstSkillId.ToString("X8") + "0400FF00" + "00000005" + "00000000");

    [Fact]
    public void The_stuns_ride_on_the_action_hit_as_the_client_reads_them()
    {
        var hit = InstanceSkillsPoe2.ActionHit(0x42, Player, InstanceSkillsPoe2.MeleeHitFlags, 0x80, sequence: null);
        // Light: flag 0x400 and the u16 BE milliseconds after the four build-up bytes (reader 0x1419a3fa5).
        var light = StunPoe2.WithLightStun(hit, 500);
        Assert.Equal(hit.Length + 2, light.Length);
        Assert.Equal(InstanceSkillsPoe2.MeleeHitFlags | StunPoe2.HitStunFlag, HitFlags(light));
        Assert.Equal("01F4", Convert.ToHexString(light, light.Length - 2, 2));
        Assert.Equal(hit[..StunPoe2.ActionHitFlagsAt], light[..StunPoe2.ActionHitFlagsAt]);
        Assert.Equal(hit[(StunPoe2.ActionHitFlagsAt + 2)..], light[(StunPoe2.ActionHitFlagsAt + 2)..^2]);
        // Heavy: the heavy stun build-up byte full, nothing else changed.
        var heavy = StunPoe2.WithHeavyStun(hit);
        Assert.Equal([HitBuildupPoe2.Full, 0, 0, 0], HitBuildupPoe2.Of(heavy));
        Assert.Equal(hit[..^4], heavy[..^4]);
        Assert.Equal([0, 0, 0, 0], HitBuildupPoe2.Of(hit));   // the original is untouched
    }

    [Fact]
    public void A_player_is_immune_to_heavy_stun_unless_its_stats_lift_it()
    {
        // 0x141e578b5: player_is_not_inherently_immune_to_heavy_stun, or all_hits_stun_you without must_sprint;
        // cannot_be_heavy_stunned wins.
        Assert.False(StunPoe2.PlayerHeavyStunnable([]));
        Assert.True(StunPoe2.PlayerHeavyStunnable([(StunPoe2.PlayerNotInherentlyImmuneKey, 1)]));
        Assert.True(StunPoe2.PlayerHeavyStunnable([(StunPoe2.AllHitsStunYouKey, 1)]));
        Assert.False(StunPoe2.PlayerHeavyStunnable([(StunPoe2.AllHitsStunYouKey, 1), (StunPoe2.MustSprintKey, 1)]));
        Assert.False(StunPoe2.PlayerHeavyStunnable([(StunPoe2.PlayerNotInherentlyImmuneKey, 1), (StunPoe2.CannotBeHeavyStunnedKey, 1)]));
    }

    [Fact]
    public void An_immune_target_gains_no_buildup_and_is_only_light_stunned()
    {
        var p = new StunPoe2.Poise();
        Assert.Equal(StunPoe2.Outcome.Light, p.Hit(300, 100, MonsterRarity.Normal, 0, Never, 0, canHeavyStun: false));
        Assert.Equal(0, p.Buildup);
        Assert.False(p.HeavyStunned(0.1));
        // Its own light threshold: 50 against 200 is 25 %, under the roll.
        Assert.Equal(StunPoe2.Outcome.None, p.Hit(50, 100, MonsterRarity.Normal, 0, () => 0.3, 1, canHeavyStun: false, lightThreshold: 200));
    }

    [Fact]
    public void A_big_monster_hit_light_stuns_the_player_through_the_action_hit()
    {
        // 40 physical melee: 106 stun against a threshold of 58 life, a certain light stun; the player is immune to heavy.
        var session = Fight(40, stuns: true);
        session.Tick(0);
        var hit = session.Tick(1).ToList();

        Assert.Equal(18, session.PlayerLife);
        var action = Assert.Single(hit, IsActionHit);
        Assert.Equal(InstanceSkillsPoe2.MeleeHitFlags | StunPoe2.HitStunFlag, HitFlags(action));
        Assert.Equal("01F4", Convert.ToHexString(action, action.Length - 2, 2));     // 500 ms (stun_base_duration_override_ms)
        Assert.Equal([0, 0, 0, 0], action[^6..^2]);
        Assert.True(hit.IndexOf(action) < hit.FindIndex(m => m[0] == 0x01 && m[1] == 0xcf));   // before the damage
        Assert.DoesNotContain(hit, m => m[0] == 0x01 && m[1] == 0xfc);                 // no actor animation on the player
        Assert.DoesNotContain(hit, m => m[0] == 0x01 && m[1] == 0xd3);                 // no is_heavy_stunned
        Assert.False(session.PlayerHeavyStunned(1.1));
        Assert.Equal(0, session.PlayerStunShare);
        // The client interrupts its actions for the stun; a use meanwhile is dropped, after it taken.
        Assert.True(session.PlayerStunned(1.49));
        Assert.Empty(session.Handle(UseSkill, 1.2));
        Assert.False(session.PlayerStunned(1.51));
    }

    // A C→S 0x63 of the patched client: the direction and the client's own cell.
    static byte[] Move(int dx, int dy, int x, int y)
    {
        var w = new GameServer.Core.Protocol.Login.LoginWriter().U16(0x63).U8(0);
        foreach (int v in new[] { dx, dy, x, y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    [Fact]
    public void A_stun_holds_the_players_walk_and_the_held_direction_walks_on_after_it()
    {
        // The client keeps the stored direction through InterruptActionsForDuration and walks it again when the stun ends
        // (0x141e516f8-0x141e5171b), with no new 0x63: the estimate stands for the stun and then walks on.
        var session = Fight(40, stuns: true);
        session.Tick(0);
        session.Handle(Move(0, 180, 200, 200), 0.9);            // walking away (+y) when the zombie's hit lands at 1 s
        session.Tick(1);
        Assert.True(session.PlayerStunned(1.2));
        var stunned = session.Walk.Cell(1);
        Assert.Equal(stunned, session.Walk.Cell(1.45));             // held for the 500 ms light stun
        var after = session.Walk.Cell(1.6);
        Assert.Equal(stunned.X, after.X);
        Assert.InRange(after.Y - stunned.Y, 3, 4);                  // 0.1 s at 37 cells/s
    }

    [Fact]
    public void A_move_during_a_stun_turns_the_held_walk_but_does_not_end_the_hold()
    {
        var session = Fight(40, stuns: true);
        session.Tick(0);
        session.Handle(Move(0, 180, 200, 200), 0.9);
        session.Tick(1);
        session.Handle(Move(0, -180, 200, 202), 1.2);           // the client reports its cell and turns, still stunned

        Assert.Equal((200, 202), session.Walk.Cell(1.45));
        Assert.InRange(session.Walk.Cell(1.6).Y, 198, 199);      // walks the new direction once the stun ends
    }

    [Fact]
    public void A_heavy_stun_on_a_player_without_the_immunity_rides_on_the_action_hit()
    {
        var session = Fight(40, stuns: true);
        session.PlayerHeavyStunnableOverride = true;
        session.Tick(0);
        var hit = session.Tick(1).ToList();

        var action = Assert.Single(hit, IsActionHit);
        Assert.Equal(InstanceSkillsPoe2.MeleeHitFlags, HitFlags(action));
        Assert.Equal([HitBuildupPoe2.Full, 0, 0, 0], HitBuildupPoe2.Of(action));
        // The player's base_heavy_stun_duration_ms (Character.ot 3000) goes first: the client reads it when the hit lands.
        var duration = InstanceCombatPoe2.StatsUpdate(Player, [(StunPoe2.BaseHeavyStunDurationKey, 3000)]);
        Assert.True(hit.FindIndex(m => m.AsSpan().SequenceEqual(duration)) < hit.IndexOf(action));
        Assert.Contains(InstanceCombatPoe2.StatsUpdate(Player, [(StunPoe2.IsHeavyStunnedKey, 1)]), hit);
        Assert.DoesNotContain(hit, m => m[0] == 0x01 && m[1] == 0xfc);
        Assert.True(session.PlayerHeavyStunned(3.9));
        Assert.Empty(session.Handle(UseSkill, 1.5));
        Assert.Contains(InstanceCombatPoe2.StatsUpdate(Player, [(StunPoe2.IsHeavyStunnedKey, 0)]), session.Tick(4.05));
        Assert.False(session.PlayerStunned(4.05));
    }

    [Fact]
    public void Each_recent_stun_raises_the_players_light_stun_threshold()
    {
        // 10 damage: 26.6 stun against 58, 46 %; with a roll of 0.4 a hit stuns, but one within 4 s of a stun is against
        // 87 (31 %) and does not. The swings land about every 2 s.
        var session = Fight(10, stuns: true);
        (session.StunRandom, session.LightStunScale) = (new FixedRandom(0.4), false);
        session.Tick(0);
        var stuns = new List<bool>();
        for (double t = 0.05; t < 10; t += 0.05)
            stuns.AddRange(session.Tick(t).Where(IsActionHit).Select(m => (HitFlags(m) & StunPoe2.HitStunFlag) != 0));
        // At 1, 3.05 (2 s after a stun), 5.1 (4.1 s after it: no longer recent), 7.15, 9.15.
        Assert.Equal([true, false, true, false, true], stuns);
    }

    sealed class FixedRandom(double value) : SteadyRandom
    {
        public override double NextDouble() => value;
    }

    [Fact]
    public void Without_the_switch_the_player_is_not_stunned_and_nothing_is_sent()
    {
        var session = Fight(40, stuns: false);
        session.Tick(0);
        var hit = session.Tick(1);

        Assert.Equal(18, session.PlayerLife);
        Assert.DoesNotContain(hit, m => m[0] == 0x01 && m[1] == 0xfc);
        Assert.False(session.PlayerStunned(1.5));
    }

    // The client logs an error for a row the Actor has no animation of (0x142223250), so a stun names one it has.
    [Theory]
    [InlineData("Metadata/Monsters/RustKing/TheRustKingBoss", null)]
    [InlineData("Metadata/Monsters/Daemon/NotInTheClipsFile", null)]
    [InlineData("TakeHit, no HeavyStun", (int)StunPoe2.TakeHitAnimation)]
    [InlineData("neither", (int)StunPoe2.IdleAnimation)]
    public void A_stun_names_an_animation_the_monster_has(string which, int? instead)
    {
        if (!File.Exists(PresetWorldPoe2.Table("animation-clips.json"))) return;
        var clips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        string id = which.StartsWith("Metadata") ? which : System.Text.Json.JsonDocument.Parse(File.ReadAllText(PresetWorldPoe2.Table("animation-clips.json")))
            .RootElement.GetProperty("varieties").EnumerateObject().Select(v => v.Name).First(v => clips.VarietyOf(v)!.Stances is null
                && clips.PlayedKey(v, "HeavyStun") is null && clips.PlayedKey(v, "Idle") is not null && clips.PlayedKey(v, "TakeHit") is null == (which == "neither"));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [], [new Poe2Monster(id, 1736, 60,
            new MonsterObjectPoe2(210, 200, 1000, MonsterObjectPoe2.BaseComponents))]);
        s.AnimationClips = clips;
        ushort Row(bool heavy) => (ushort)WornStats.Call(s, "StunAnimation", s.MonsterId(0), heavy)!;
        Assert.Equal(instead ?? StunPoe2.HeavyStunAnimation, Row(true));
        Assert.Equal(which == "neither" ? StunPoe2.IdleAnimation : StunPoe2.TakeHitAnimation, Row(false));
    }

    [Fact]
    public void A_small_hit_on_the_player_builds_up_without_a_stun()
    {
        // 4 damage: 10.6 stun, 18 % of 58 at most a light stun's chance (rolled); the build-up stays (on a player that
        // can be heavy-stunned: an immune one builds none, as the client's bar).
        var session = Fight(4, stuns: true);
        session.PlayerHeavyStunnableOverride = true;
        session.StunRandom = new Random(0);
        session.Tick(0);
        session.Tick(1);
        Assert.InRange(session.PlayerStunShare, 0.18, 0.19);
        Assert.False(session.PlayerHeavyStunned(1.2));
    }

    [Fact]
    public void A_direction_let_go_during_a_stun_does_not_walk_on_after_it()
    {
        (int X, int Y) Cell(bool released)
        {
            var session = Fight(40, stuns: true);
            session.Tick(0);
            session.Handle(Move(0, 180, 200, 200), 0.9);
            session.Tick(1);
            Assert.True(session.PlayerStunned(1.2));
            var held = session.Walk.Cell(1.2);
            if (released) session.Handle(Move(0, 0, held.X, held.Y), 1.2);
            var sent = new List<byte[]>();
            for (double t = 1.25; t < 1.9; t += 0.05) sent.AddRange(session.Tick(t));
            Assert.Equal(!released, session.Walk.Walking);
            if (!released) return session.Walk.Cell(1.9);
            Assert.DoesNotContain(sent, m => m[0] == 0 && m[1] == 0x64 && m[5] == 0 && m[4] == 0x10);
            Assert.Equal(held, session.Walk.Cell(1.9));
            return held;
        }
        Assert.True(Cell(released: false).Y > Cell(released: true).Y + 10);
    }
}
