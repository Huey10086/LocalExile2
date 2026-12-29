using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The first skills of the Ranger, Huntress, Mercenary and Monk at their first and last level (1 and 20), each in a fight
/// that meets the condition of its text (InstanceSessionPoe2.HitDebuffs.cs, .AttackForms.cs).</summary>
public class SkillsEastAct1Poe2Tests
{
    static double Sum(IEnumerable<Loss> lost, int monster) => lost.Where(l => l.Monster == monster).Sum(l => (double)l.Life);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 3)]
    public void Disengage_consumes_Parried_for_a_shockwave_and_frenzy_charges(int level, int charges)
    {
        if (!Ready) return;
        const string id = "DisengagePlayer";
        Assert.Equal(charges, Data(id, level, 0, "consume_parry_debuff_on_hit_to_gain_X_frenzy_charges"));
        (double Struck, double Beside, int Charges, bool Left) Fight(int seed, bool parried)
        {
            var s = InFight(id, level, seed, Still(205, 200), Still(205, 216));    // beside the cone of its blow
            if (parried) Parry(s, 0, 1);
            var lost = Use(s, 1, 1.9, target: 0, monsters: 2);
            return (Sum(lost, 0), Sum(lost, 1), s.Charges(ChargeTypePoe2.Frenzy, 1.9), s.MonsterParried(0, 1.9));
        }
        Assert.Equal((0.0, 0, false), (Fight(1, false).Beside, Fight(1, false).Charges, Fight(1, false).Left));
        Assert.Equal((charges, false), (Fight(1, true).Charges, Fight(1, true).Left));
        double strike = Mean(k => Fight(k, false).Struck), beside = Mean(k => Fight(k, true).Beside), both = Mean(k => Fight(k, true).Struck);
        double wave = Share(id, level, 1) / Share(id, level, 0);
        Assert.InRange(beside / strike, wave * 0.85, wave * 1.15);
        Assert.InRange(both / strike, (1.5 + wave) * 0.85, (1.5 + wave) * 1.15);   // Parried: 50 % more, for the strike that consumes it
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Explosive_Spear_waits_for_its_fuse_or_bursts_at_once_in_a_cross_with_a_frenzy_charge(int level)
    {
        if (!Ready) return;
        const string id = "ExplosiveSpearPlayer";
        // The spear lands at (230, 200): one past it on its line, one a long arm away, one between the arms.
        double arm = InstanceSessionPoe2.AreaCells(Data(id, level, 2, "active_skill_base_area_of_effect_radius"));
        int far = (int)arm - 2;
        (List<Loss> Lost, InstanceSessionPoe2 S) Fight(int seed, bool charged)
        {
            var s = InFight(id, level, seed, Still(245, 200), Still(230, 200 + far), Still(230 + 17, 217));
            if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 3, 0.9);
            return (Use(s, 1, 6, x: 30, monsters: 3), s);
        }
        var (plain, _) = Fight(1, false);
        var (burst, world) = Fight(1, true);
        double landed = burst.First(l => l.Monster == 0).At;
        Assert.InRange(plain.First(l => l.Monster == 0).At - landed, 2.45, 2.55);          // base_skill_detonation_time 2500
        Assert.Equal(2, world.Charges(ChargeTypePoe2.Frenzy, 6));
        Assert.Contains(plain, l => l.Monster == 2);                                       // the circle of the fuse has it
        Assert.DoesNotContain(burst, l => l.Monster == 2);                                 // the cross has not
        Assert.Contains(burst, l => l.Monster == 1);
        Assert.DoesNotContain(plain, l => l.Monster == 1);
        var ground = Assert.Single(world.GroundEffectsNow, g => g.Type == "IgnitedGround");
        Assert.InRange(ground.Ends - landed, 7.95, 8.05);
        Assert.Equal(InstanceSessionPoe2.AreaCells(20), ground.RadiusCells, 3);
        double ratio = Mean(k => Fight(k, true).Lost.First(l => l.Monster == 0).Life) / Mean(k => Fight(k, false).Lost.First(l => l.Monster == 0).Life);
        double share = Share(id, level, 2) / Share(id, level, 1);
        Assert.InRange(ratio, share * 0.85, share * 1.15);
    }

    // "Or if Detonated": Thunderous Leap is a Detonator and lands beside the spear; its own shockwave does not reach the enemy.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_waiting_Explosive_Spear_is_set_off_by_a_detonator_and_only_once(int level)
    {
        if (!Ready) return;
        var s = InFight(["ExplosiveSpearPlayer", "ThunderousLeapPlayer"], level, 1, Still(251, 200));
        Assert.Empty(Use(s, 1, 2, x: 30, monsters: 1));
        var lost = Use(s, 2, 8, x: 10, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1));
        Assert.InRange(Assert.Single(lost).At, 2.1, 3.2);     // its fuse of 2.5 s would end after 3.5
    }

    // "Limit 1 lodged Spear" (3 at level 20); "the oldest effect will disappear" (KeywordPopups Limit).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void One_Explosive_Spear_over_the_limit_takes_the_oldest_away_without_a_blast(int level)
    {
        if (!Ready) return;
        List<Loss> Fight(bool second)
        {
            var s = InFight("ExplosiveSpearPlayer", level, 1, Still(250, 200), Still(200, 250));
            var lost = Use(s, 1, 2.4, x: 30, monsters: 2);
            if (second) lost.AddRange(Use(s, 2.4, 8, x: 0, y: 30, monsters: 2));
            else for (double t = 2.4; t < 8; t += 0.01) { s.Tick(t); if (s.MonsterLife(0) < Many && lost.Count == 0) lost.Add(new(t, 0, 1)); }
            return lost;
        }
        Assert.Equal(0, Assert.Single(Fight(false)).Monster);
        int limit = Data("ExplosiveSpearPlayer", level, 0, "base_number_of_remote_spear_mines_allowed");
        Assert.Equal(level == 1 ? 1 : 3, limit);
        Assert.Equal(limit == 1 ? [1] : [0, 1], Fight(true).Select(l => l.Monster));
    }

    // "Ignited Ground repeatedly inflicts Flammability on enemies as long as they are standing on it, Igniting them when it reaches 50%".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_ground_of_a_charged_Explosive_Spear_ignites_who_comes_onto_it(int level)
    {
        if (!Ready) return;
        var s = InFight("ExplosiveSpearPlayer", level, 1, Still(300, 300));
        AilmentThreshold(s, 1);
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
        Assert.Empty(Use(s, 1, 3, x: 30, monsters: 1));
        s.PlaceMonster(0, (230, 200), 3);
        double before = s.MonsterLife(0);
        for (double t = 3; t < 6; t += 0.05) s.Tick(t);
        Assert.True(s.MonsterLife(0) < before, "the ground did not ignite it");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Spear_splits_into_three_that_burst_too_with_a_frenzy_charge(int level)
    {
        if (!Ready) return;
        const string id = "LightningSpearPlayer";
        var pack = Enumerable.Range(0, 11).Select(k => Still(230 + (int)Math.Round(18 * Math.Cos(k * Math.Tau / 11)), 200 + (int)Math.Round(18 * Math.Sin(k * Math.Tau / 11)))).ToArray();
        double Fight(int seed, bool charged)
        {
            var s = InFight(id, level, seed, [Still(225, 200), .. pack]);
            s.AilmentRandom = new Random(seed);
            if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            double lost = Use(s, 1, 4, target: 0, monsters: 12).Sum(l => (double)l.Life);
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 4));
            return lost;
        }
        // One spear and its five bolts, against four spears and twenty bolts.
        Assert.Equal((3, 5), (Data(id, level, 0, "lightning_spear_additional_number_to_split_when_charged"), Data(id, level, 1, "base_number_of_projectiles")));
        Assert.InRange(Mean(k => Fight(k, true)) / Mean(k => Fight(k, false)), 3.6, 4.6);   // the shocks of the later hits come on top
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fangs_of_Frost_consumes_Parried_for_an_explosion_and_chilled_ground(int level)
    {
        if (!Ready) return;
        const string id = "FangsOfFrostPlayer";
        (double Struck, double Beside, InstanceSessionPoe2 S) Fight(int seed, bool parried)
        {
            var s = InFight(id, level, seed, Still(205, 200), Still(205, 218));
            if (parried) Parry(s, 0, 1, 5);
            var lost = Use(s, 1, 2.5, target: 0, monsters: 2);
            return (Sum(lost, 0), Sum(lost, 1), s);
        }
        var plain = Fight(1, false);
        Assert.Equal(0, plain.Beside);
        Assert.Empty(plain.S.GroundEffectsNow);
        var with = Fight(1, true);
        Assert.False(with.S.MonsterParried(0, 2.5));
        var ground = Assert.Single(with.S.GroundEffectsNow, g => g.Type == "ChilledGround");
        Assert.InRange(ground.Ends, 9, 10.5);   // 8 s from the hit
        double wave = Share(id, level, 1) / Share(id, level, 0);
        Assert.InRange(Mean(k => Fight(k, true).Beside) / Mean(k => Fight(k, false).Struck), wave * 0.85, wave * 1.15);
    }

    [Theory]
    [InlineData("KillingPalmPlayer", ChargeTypePoe2.Power, 1, 3)]
    [InlineData("KillingPalmPlayer", ChargeTypePoe2.Power, 20, 5)]
    [InlineData("CullTheWeakPlayer", ChargeTypePoe2.Frenzy, 1, 3)]
    [InlineData("CullTheWeakPlayer", ChargeTypePoe2.Frenzy, 20, 5)]
    public void A_cull_dashes_on_to_others_that_can_be_culled(string id, ChargeTypePoe2 charge, int level, int dashes)
    {
        if (!Ready) return;
        Assert.Equal(dashes, Data(id, level, 0, "skill_maximum_culling_dashes"));
        int Killed(int percent, MonsterRarity rarity, out InstanceSessionPoe2 s)
        {
            s = InFight(id, level, 1, [.. Enumerable.Range(0, 8).Select(k => Still(240 + 3 * k, 200 + (k % 2 == 0 ? 6 : -6), rarity: rarity))]);
            for (int i = 0; i < 8; i++) SetLife(s, i, Many / 100 * percent);
            Use(s, 1, 14, target: 0, monsters: 8);
            var world = s;
            return Enumerable.Range(0, 8).Count(i => world.MonsterLife(i) <= 0);
        }
        Assert.Equal(1 + dashes, Killed(34, MonsterRarity.Normal, out var s));
        Assert.True(s.Walk.Cell(14).X > 225);                                   // it dashed from 200
        Assert.Equal(3, s.Charges(charge, 14));                                 // the most a player holds
        Assert.Equal(0, Killed(40, MonsterRarity.Normal, out _));
        Assert.Equal(0, Killed(20, MonsterRarity.Rare, out _));
        Assert.Equal(1 + dashes, Killed(9, MonsterRarity.Rare, out _));
        Assert.Equal(0, Killed(9, MonsterRarity.Unique, out _));
    }

    [Theory]
    [InlineData("KillingPalmPlayer", ChargeTypePoe2.Power)]
    [InlineData("CullTheWeakPlayer", ChargeTypePoe2.Frenzy)]
    public void A_kill_gives_more_charges_the_rarer_the_monster(string id, ChargeTypePoe2 charge)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            foreach (var (rarity, charges) in new[] { (MonsterRarity.Normal, 1), (MonsterRarity.Magic, 1), (MonsterRarity.Rare, 2), (MonsterRarity.Unique, 3) })
            {
                var s = InFight(id, level, 1, Still(210, 200, rarity: rarity));
                SetLife(s, 0, Many / 100 * 4);
                Use(s, 1, 4, target: 0);
                Assert.Equal((0, charges), ((int)s.MonsterLife(0), s.Charges(charge, 4)));
            }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Cascades_last_spike_consumes_a_freeze_for_much_more_damage(int level)
    {
        if (!Ready) return;
        const string id = "GlacialCascadePlayer";
        // Past the seven bursts, within the last spike.
        (int Life, bool Frozen) Fight(int seed, bool frozen, MonsterRarity rarity = MonsterRarity.Normal, int uses = 1)
        {
            var s = InFight(id, level, seed, Still(258, 200, rarity: rarity));
            if (frozen) Freeze(s, 0, 30);
            var lost = new List<Loss>();
            for (int k = 0; k < uses; k++) lost.AddRange(Use(s, 1 + 3 * k, 3.9 + 3 * k, x: 40, monsters: 1));
            Assert.Equal(uses, lost.Count);
            return (lost[0].Life, s.IsMonsterFrozen(0, 3.9 + 3 * (uses - 1)));
        }
        Assert.False(Fight(1, true).Frozen);
        Assert.False(Fight(1, false).Frozen);                                            // it never freezes itself
        Assert.True(Fight(1, true, MonsterRarity.Rare).Frozen);                          // consumed once more from a rare one,
        Assert.False(Fight(1, true, MonsterRarity.Rare, 2).Frozen);
        Assert.True(Fight(1, true, MonsterRarity.Unique, 2).Frozen);                     // twice more from a unique one
        Assert.False(Fight(1, true, MonsterRarity.Unique, 3).Frozen);
        double more = 1 + Data(id, level, 1, "active_skill_consume_enemy_freeze_to_gain_damage_+%_final") / 100.0;
        Assert.InRange(Mean(k => Fight(k, true).Life) / Mean(k => Fight(k, false).Life), more * 0.97, more * 1.03);   // the same rolls
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Cascade_bursts_along_its_way(int level)
    {
        if (!Ready) return;
        var s = InFight("GlacialCascadePlayer", level, 1, Still(212, 200), Still(230, 200), Still(248, 200), Still(230, 220), Still(190, 200), Still(275, 200));
        var lost = Use(s, 1, 4, x: 40, monsters: 6);
        double First(int i) => lost.First(l => l.Monster == i).At;
        Assert.True(First(0) < First(1) && First(1) < First(2));
        Assert.DoesNotContain(lost, l => l.Monster > 2);
        double last = Mean(k => Use(InFight("GlacialCascadePlayer", level, k, Still(258, 200)), 1, 4, x: 40, monsters: 1).Sum(l => (double)l.Life)),
            first = Mean(k => Use(InFight("GlacialCascadePlayer", level, k, Still(209, 200)), 1, 4, x: 40, monsters: 1).First().Life);
        double share = Share("GlacialCascadePlayer", level, 1) / Share("GlacialCascadePlayer", level, 0);
        Assert.InRange(last / first, share * 0.85, share * 1.15);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Flash_Grenade_blinds_what_its_blast_reaches(int level)
    {
        if (!Ready) return;
        const string id = "FlashGrenadePlayer";
        double radius = InstanceSessionPoe2.AreaCells(Data(id, level, 0, "active_skill_base_area_of_effect_radius"));
        var s = InFight(id, level, 1, Still(230, 200), Still(230, 200 + (int)radius - 1), Still(230, 200 + (int)radius + 6));
        double from = 0, to = 0;
        var lost = Use(s, 1, 8, x: 30, monsters: 3, each: t =>
        {
            if (!s.MonsterBlinded(0, t)) return;
            if (from == 0) from = t;
            to = t;
        });
        Assert.Contains(lost, l => l.Monster == 1);
        Assert.DoesNotContain(lost, l => l.Monster == 2);
        Assert.InRange(to - from, 3.9, 4.05);
        Assert.Equal(lost.First(l => l.Monster == 0).At, from, 2);
    }

    [Fact]
    public void Strikes_and_projectiles_miss_a_disengaging_player()
    {
        if (!Ready) return;
        var s = InFight("DisengagePlayer", 1, 1, Still(205, 200));
        int Hit(double t, Poe2Monsters.Attack attack)
        {
            int life = s.PlayerLife;
            Call(s, "DamagePlayer", attack, t, 0);
            return life - s.PlayerLife;
        }
        s.CombatRules = false;                                                    // no roll of evasion beside the leap
        var strike = new Poe2Monsters.Attack(20, 20, 1000, 6, 0, 0);
        Assert.True(Hit(0.9, strike) > 0);
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 205, 200), 1);
        Assert.Equal(0, Hit(1.05, strike));
        Assert.True(Hit(1.05, strike with { Effect = "MeleeSlam" }) > 0);         // an area still hits
        Assert.True(Hit(2.5, strike) > 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Armour_Piercing_Rounds_breaks_armour_with_each_bolt(int level)
    {
        if (!Ready || !HasBolts) return;
        var z = Attacker(230, 200);
        z = z with { LevelStats = z.LevelStats! with { Armour = 100_000 }, Variety = z.Variety! with { ArmourRatio = null } };   // the level's armour, not the type's
        var s = InFight("ArmourPiercingBoltsAmmoPlayer", level, 1, z);
        Use(s, 1, 2);
        int before = s.MonsterArmour(0, 2);
        Use(s, 2, 2.9, target: 0, monsters: 1);
        int one = before - s.MonsterArmour(0, 2.9);
        Assert.Equal(100_000, before);
        Assert.Equal(3 * (level == 1 ? 1 : 845), one);           // apply_X_armour_break_on_hit, three times from a normal monster
        Use(s, 3, 3.9, target: 0, monsters: 1);
        Assert.Equal(2 * one, before - s.MonsterArmour(0, 3.9));
    }

    // The whole way: a zombie strikes the raised buckler, is struck back and is Parried, and Disengage consumes that.
    [Fact]
    public void Parry_blocks_a_blow_strikes_back_and_leaves_the_monster_Parried()
    {
        if (!Ready) return;
        (double Life, double Parried, int Lost, InstanceSessionPoe2 S) Fight(bool raise)
        {
            var s = InFight("DisengagePlayer", 1, 1, Attacker(206, 200));
            WearBuckler(s);
            int life = s.PlayerLife;
            double at = double.NaN;
            if (raise) Raise(s, 206, 200, 0.5);
            for (double t = 0.5; t < 6 && double.IsNaN(at) && (raise || s.PlayerLife == life); t += 0.01)
            {
                s.Tick(t);
                if (s.MonsterParried(0, t)) at = t;
            }
            return (life - s.PlayerLife, at, Many - (int)s.MonsterLife(0), s);
        }
        Assert.True(Fight(false).Life > 0);
        var (taken, parried, back, world) = Fight(true);
        Assert.False(double.IsNaN(parried));
        Assert.Equal(0, taken);
        Assert.True(back > 0);
        Assert.InRange(parried - world.LastParry, 0, 0.1551);      // the blow back lands at the contact of its clip, 145 ms (0 without the clips), and a tick
        world.Handle(Convert.FromHexString("01AC00"), parried + 0.1);
        Use(world, parried + 0.5, parried + 1.6, target: 0);
        Assert.Equal((1, false), (world.Charges(ChargeTypePoe2.Frenzy, parried + 1.6), world.MonsterParried(0, parried + 1.6)));
    }

    [Fact]
    public void A_blinded_monster_hits_and_evades_less()
    {
        if (!Ready) return;
        var s = InFight("FlashGrenadePlayer", 1, 1, Attacker(230, 200));
        int full = s.MonsterEvasion(0, 1);   // its level's, by its type's share
        Assert.True(full > 100);
        Call(s, "BlindMonster", 0, 1.0);
        Assert.Equal(full * 0.8, s.MonsterEvasion(0, 1), 0);
        Assert.Equal(full, s.MonsterEvasion(0, 5.1));
        Parry(s, 0, 6);
        Assert.Equal(0, s.MonsterEvasion(0, 6));
        Assert.Equal(full, s.MonsterEvasion(0, 8.1));
    }

    [Fact]
    public void A_dazed_monster_builds_up_half_more_stun()
    {
        if (!Ready) return;
        double Share(bool dazed)
        {
            var s = InFight("RakePlayer", 1, 1, Still(210, 200));
            if (dazed) Call(s, "DazeMonster", 0, 1.0);
            Call(s, "StunMonster", 0, 100, 0, 1.0);
            return s.MonsterStunShare(0);
        }
        Assert.Equal(1.5, Share(true) / Share(false), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rake_dashes_to_its_monster_and_makes_it_bleed(int level)
    {
        if (!Ready) return;
        var s = InFight("RakePlayer", level, 1, Still(240, 200));
        var hit = Use(s, 1, 2.5, target: 0, monsters: 1).First();
        double struck = hit.At;
        Assert.InRange(s.Walk.Cell(2.5).X, 215, 239);
        // 1800 % of the hit's physical damage a minute (all of it: neither the spear nor the gem adds another type).
        Assert.InRange(s.MonsterSpellDot(0), hit.Life * 0.3 - 1, hit.Life * 0.3 + 1);
        // From 40 cells it is there sooner than on foot.
        Assert.True((s.Walk.Cell(2.5).X - 200) / s.Walk.Speed > struck - 1);
    }

    [Theory]
    [InlineData(1, 12)]
    [InlineData(20, 21)]
    public void Armour_Piercing_Rounds_fires_its_clip_and_loads_the_next(int level, int bolts)
    {
        if (!Ready) return;
        var s = InFight("ArmourPiercingBoltsAmmoPlayer", level, 1, Still(230, 200));
        Assert.Equal(0, s.LoadedBolts(Skill));
        Use(s, 1, 1.5);
        Assert.Equal(bolts, s.LoadedBolts(Skill));
        double t = 2;
        int hits = 0;
        for (int k = 0; k < bolts; k++, t += 1) hits += Use(s, t, t + 0.99, target: 0, monsters: 1).Count;
        Assert.Equal((bolts, 0), (hits, s.LoadedBolts(Skill)));
        Assert.Empty(Use(s, t, t + 0.55, target: 0, monsters: 1));       // the load takes 600 ms and fires nothing
        Use(s, t + 0.56, t + 0.58, target: 0, monsters: 1);
        Assert.Equal(bolts, s.LoadedBolts(Skill));
        Assert.NotEmpty(Use(s, t + 0.7, t + 1.6, target: 0, monsters: 1));
        Assert.Equal(bolts - 1, s.LoadedBolts(Skill));
    }
}
