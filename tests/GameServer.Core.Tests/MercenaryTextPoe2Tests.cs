using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The numbers in the texts of the Mercenary's gems, written out here for the first and the last level and not read from
/// gems.json: the damage as a share of the crossbow's own, fuse, cooldown, mana, area, conversion, pierce.</summary>
public class MercenaryTextPoe2Tests
{
    static (double Least, double Most) Crossbow
    {
        get { var w = PresetWorldPoe2.Items[Best(18)].Weapon!; return (w.MinimumDamage, w.MaximumDamage); }
    }

    static InstanceSessionPoe2 World(string gem, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = InFight(gem, level, seed, monsters);
        if (gem.Contains("Ammo")) Use(s, 1, 2);
        return s;
    }

    static List<Loss> Fire(string gem, int level, int seed, double until, int x, params Poe2Monster[] monsters) =>
        Use(World(gem, level, seed, monsters), 2, until, x: x, monsters: monsters.Length);

    // The lowest and the highest hit as a share of the crossbow's least and most damage, the middle one of its middle. Without the combat rules none is critical.
    static void Deals(Func<int, IEnumerable<int>> hits, double share, int fragments = 1)
    {
        var (least, most) = Crossbow;
        foreach (var (dice, of) in new[] { (LowestDice, least), (MiddleDice, (least + most) / 2), (HighestDice, most) })
        {
            var plain = hits(dice).ToList();
            Assert.NotEmpty(plain);
            // Each fragment's hit is rounded for itself.
            Assert.All(plain, l => Assert.InRange(l, of * share * fragments * 0.97 - fragments, of * share * fragments * 1.03 + fragments));
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("ExplosiveGrenadePlayer", 2.15, 8.78)]
    [InlineData("FlashGrenadePlayer", 1.00, 4.08)]
    [InlineData("OilGrenadePlayer", 1.00, 4.08)]
    [InlineData("ToxicGrenadePlayer", 0.40, 1.63)]
    [InlineData("ShockGrenadePlayer", 0.80, 3.27)]
    [InlineData("ClusterGrenadePlayer", 1.20, 4.90)]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 0.25, 0.91)]
    [InlineData("RapidShotAmmoPlayer", 0.26, 0.94)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 1.60, 4.64)]
    [InlineData("ExplosiveShotAmmoPlayer", 2 * 1.30, 2 * 4.05)]     // the bolt and its explosion, at once
    [InlineData("GalvanicRoundsAmmoPlayer", 0.30, 1.09)]
    [InlineData("GlacialBoltAmmoPlayer", 0.40, 1.45)]
    public void The_first_hit_deals_the_texts_share_of_the_crossbows_damage(string gem, double first, double last)
    {
        if (!Ready || !HasBolts) return;
        foreach (var (level, share) in new[] { (1, first), (20, last) })
            Deals(k => Fire(gem, level, k, 6, 20, Still(220, 200)).Take(1).Select(l => l.Life), share);
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 3.0)]
    [InlineData("FlashGrenadePlayer", 0.85)]
    [InlineData("OilGrenadePlayer", 1.6)]
    [InlineData("ToxicGrenadePlayer", 2.0)]
    [InlineData("ShockGrenadePlayer", 2.5)]
    [InlineData("ClusterGrenadePlayer", 2.0)]
    public void A_grenade_bursts_when_its_fuse_is_through(string gem, double fuse)
    {
        if (!Ready || !HasBolts) return;
        var s = World(gem, 1, 1, Still(224, 204));
        double at = Use(s, 2, 7, x: 20, monsters: 1)[0].At, thrown = 2 + s.LastPlayerAction!.Value.Seconds;
        Assert.InRange(at, 2 + fuse, thrown + fuse + 0.05);
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 1, 3, 5)]
    [InlineData("FlashGrenadePlayer", 1, 1, 5)]
    [InlineData("OilGrenadePlayer", 1, 3, 4)]
    [InlineData("ToxicGrenadePlayer", 1, 3, 3)]
    [InlineData("ToxicGrenadePlayer", 20, 6, 3)]
    [InlineData("ShockGrenadePlayer", 1, 3, 4)]
    [InlineData("ClusterGrenadePlayer", 1, 1, 10)]
    public void A_grenade_has_its_uses_and_its_cooldown(string gem, int level, int uses, double cooldown)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(gem, level, 1, Still(390, 390));
        Assert.Equal(uses, s.SkillUsesLeft(Skill, 1.9) ?? uses);
        Use(s, 2, 2 + cooldown - 0.1);
        Assert.Equal(uses - 1, s.SkillUsesLeft(Skill, 2 + cooldown - 0.1));
        for (double t = 2 + cooldown - 0.1; t < 2 + cooldown + 0.5; t += 0.01) s.Tick(t);
        Assert.Equal(uses, s.SkillUsesLeft(Skill, 2 + cooldown + 0.5) ?? uses);
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 10, 68)]
    [InlineData("FlashGrenadePlayer", 7, 53)]
    [InlineData("OilGrenadePlayer", 9, 60)]
    [InlineData("ToxicGrenadePlayer", 12, 86)]
    [InlineData("ShockGrenadePlayer", 10, 73)]
    [InlineData("ClusterGrenadePlayer", 14, 99)]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 2, 17, 1, 7)]
    [InlineData("FragmentationRoundsAmmoPlayer", 6, 47, 6, 42)]
    [InlineData("PermafrostBoltsAmmoPlayer", 6, 44)]
    [InlineData("IncendiaryShotAmmoPlayer", 5, 38)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 7, 53)]
    [InlineData("RapidShotAmmoPlayer", 1, 10, 1, 5)]
    [InlineData("IceShardsAmmoPlayer", 1, 9, 1, 6)]
    [InlineData("GalvanicRoundsAmmoPlayer", 2, 18, 1, 7)]
    [InlineData("ExplosiveShotAmmoPlayer", 9, 64)]
    [InlineData("GlacialBoltAmmoPlayer", 7, 49)]
    [InlineData("ShockburstShardsAmmoPlayer", 6, 44, 6, 35)]
    [InlineData("HailstormRoundsAmmoPlayer", 24, 163)]
    [InlineData("StormblastBoltsAmmoPlayer", 7, 53)]
    [InlineData("SiegeCascadeAmmoPlayer", 12, 81)]
    [InlineData("PlasmaBlastAmmoPlayer", 18, 122)]
    [InlineData("EmergencyReloadPlayer", 12, 82)]
    [InlineData("ArtilleryBallistaPlayer", 14, 95)]
    [InlineData("SiegeBallistaPlayer", 18, 121)]
    public void A_use_costs_the_texts_mana(string gem, int first, int last, int first101 = 0, int last101 = 0)
    {
        if (!Ready || !HasBolts) return;
        if (last101 > 0) (first, last) = ClientNumbers.By((first, last), (first101, last101));
        foreach (var (level, cost) in new[] { (1, first), (20, last) })
        {
            var s = World(gem, level, 1, Still(390, 390));
            s.Arrange("mana", 2, "off");
            s.Tick(2.5);
            int before = s.PlayerMana;
            Assert.True(before >= cost, $"{before} mana");
            s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Skill), 10, 0), 2.5);
            Assert.Equal(cost, before - s.PlayerMana);
        }
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 0.75)]
    [InlineData("FlashGrenadePlayer", 0.75)]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 4.25)]
    [InlineData("RapidShotAmmoPlayer", 5.5)]
    [InlineData("IceShardsAmmoPlayer", 5.5)]
    [InlineData("GalvanicRoundsAmmoPlayer", 4.0)]
    [InlineData("FragmentationRoundsAmmoPlayer", 1.0)]
    [InlineData("OilGrenadePlayer", 0.75)]
    [InlineData("ToxicGrenadePlayer", 0.75)]
    [InlineData("ShockGrenadePlayer", 0.75)]
    [InlineData("ClusterGrenadePlayer", 0.75)]
    [InlineData("SiegeCascadeAmmoPlayer", 0.75)]
    [InlineData("ExplosiveShotAmmoPlayer", 0.7)]
    [InlineData("HailstormRoundsAmmoPlayer", 0.55)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 1.0)]
    [InlineData("IncendiaryShotAmmoPlayer", 1.0)]
    [InlineData("PermafrostBoltsAmmoPlayer", 1.0)]
    [InlineData("GlacialBoltAmmoPlayer", 1.0)]
    [InlineData("ShockburstShardsAmmoPlayer", 1.0)]
    [InlineData("StormblastBoltsAmmoPlayer", 1.0)]
    public void An_attack_takes_the_texts_share_of_the_crossbows_attack_time(string gem, double speed)
    {
        if (!Ready || !HasBolts) return;
        var s = World(gem, 1, 1, Still(390, 390));
        s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Skill), 10, 0), 3);
        double own = PresetWorldPoe2.Items[Best(18)].Weapon!.AttackMs / 1000.0;
        Assert.InRange(s.LastPlayerAction!.Value.Seconds * speed / own, 0.97, 1.03);
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 20, 24)]
    [InlineData("FlashGrenadePlayer", 26, 33)]
    [InlineData("ShockGrenadePlayer", 20, 24)]
    public void A_burst_reaches_as_far_as_the_text_says(string gem, int first, int last)
    {
        if (!Ready || !HasBolts) return;
        foreach (var (level, radius) in new[] { (1, first), (20, last) })
        {
            // Ten units are a metre, a cell is 0.92 of a unit wide: one enemy well inside, one outside.
            int cells = (int)(radius * 0.92);
            var hits = Fire(gem, level, 1, 6, 20, Still(220, 200 + cells - 1), Still(220, 200 - cells - 6));
            Assert.Equal([0], hits.Select(h => h.Monster).Distinct());
        }
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 0.80)]
    [InlineData("RapidShotAmmoPlayer", 0.60)]
    public void The_texts_part_of_the_damage_is_fire(string gem, double part)
    {
        if (!Ready || !HasBolts) return;
        // Without the combat rules Flammability is the hit's fire damage as a share of the ailment threshold.
        var s = World(gem, 20, 1, Still(220, 200));
        int life = Use(s, 2, 2.3 + (gem.Contains("Ammo") ? 0 : 4), x: 20, monsters: 1).Take(1).Sum(l => l.Life);
        double fire = s.MonsterFlammability(0, 2.4) is > 0 and var soon ? soon : s.MonsterFlammability(0, 6.3);
        Assert.InRange(fire * s.MonsterAilmentThreshold(0) / 100 / life, part * 0.97, part * 1.03);
    }

    [Theory]
    [InlineData("PermafrostBoltsAmmoPlayer", "cold", 0.80)]
    [InlineData("GlacialBoltAmmoPlayer", "cold", 0.60)]
    [InlineData("IceShardsAmmoPlayer", "cold", 0.60)]
    [InlineData("HailstormRoundsAmmoPlayer", "cold", 0.80)]
    [InlineData("IncendiaryShotAmmoPlayer", "fire", 0.80)]
    [InlineData("ClusterGrenadePlayer", "fire", 0.20)]
    [InlineData("GalvanicRoundsAmmoPlayer", "lightning", 0.70)]
    [InlineData("ShockGrenadePlayer", "lightning", 0.80)]
    [InlineData("ShockburstShardsAmmoPlayer", "lightning", 0.60)]
    [InlineData("StormblastBoltsAmmoPlayer", "lightning", 0.60)]
    [InlineData("PlasmaBlastAmmoPlayer", "lightning", 0.80)]
    public void A_resistance_takes_its_share_of_the_texts_element_alone(string gem, string element, double part)
    {
        if (!Ready || !HasBolts) return;
        // Three fifths of the element's part do not get through, and all of the rest does.
        int Hit(string resisted, int seed)
        {
            var z = Still(215, 200) with
            {
                LevelStats = new(60, Many, 10, 10, Accuracy: 0, Evasion: 0, Armour: 0),
                Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { [$"base_{resisted}_damage_resistance_%"] = 60 }),
            };
            var s = World(gem, 20, seed, z);
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.CombatRules = true;
            if (gem.StartsWith("Plasma")) return SkillsMercenaryPoe2Tests.Charge(s, 4, 5, 30, 1)[0].Life;
            bool sky = gem.StartsWith("Hail") || gem.StartsWith("Storm");
            return Use(s, 2, gem.Contains("Ammo") ? 4 : 6, target: sky ? 0 : null, x: 15, monsters: 1)[0].Life;
        }
        double with = 0, without = 0;
        for (int seed = 1; seed <= 12; seed++) (with, without) = (with + Hit(element, seed), without + Hit("chaos", seed));
        Assert.InRange(with / without, 1 - 0.6 * part - 0.03, 1 - 0.6 * part + 0.03);
    }

    [Fact]
    public void Flash_Grenade_builds_up_six_times_the_stun()
    {
        if (!Ready || !HasBolts) return;
        double PerDamage(bool with)
        {
            var s = InFight("FlashGrenadePlayer", 1, 1, Still(220, 200));
            if (!with)
            {
                var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)Field(s, "_gems")!;
                // The hit takes it from its set; the hit's own copy is for what has no sets.
                const string more = "active_skill_hit_damage_stun_multiplier_+%_final";
                static Dictionary<string, int> Without(IReadOnlyDictionary<string, int> stats) => stats.Where(x => x.Key != more).ToDictionary(x => x.Key, x => x.Value);
                var gem = gems[0].Gem;
                var plain = gem with
                {
                    Effect = gem.Effect with { Sets = [.. gem.Effect.Sets!.Select(k => k with { Stats = Without(k.Stats) })] },
                    Levels = [.. gem.Levels.Select(l => l with { Combat = l.Combat! with { Stats = Without(l.Combat!.Stats), Hits = [.. l.Combat!.Hits.Select(h => h with { Stun = 0 })],
                        Sets = l.Combat!.Sets?.Select(k => k with { Stats = Without(k.Stats) }).ToList() } })],
                };
                gems[0] = (plain, gems[0].Level);
            }
            double share = 0;
            int life = Use(s, 2, 6, x: 20, monsters: 1, each: _ => share = Math.Max(share, s.MonsterStunShare(0))).Sum(l => l.Life);
            return share / life;
        }
        Assert.InRange(PerDamage(true) / PerDamage(false), 5.8, 6.2);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void Fragments_pierce_two_and_four_enemies(int level, int struck)
    {
        if (!Ready || !HasBolts) return;
        var row = Enumerable.Range(0, 8).Select(i => Still(206 + 6 * i, 200)).ToArray();
        int most = Enumerable.Range(1, 12).Max(k => Fire("FragmentationRoundsAmmoPlayer", level, k, 3, 60, row).Select(h => h.Monster).Distinct().Count());
        Assert.Equal(struck, most);
    }

    [Theory]
    [InlineData(1, 0.20)]
    [InlineData(20, 0.72)]
    public void Ten_fragments_deal_ten_times_the_texts_share(int level, double share)
    {
        if (!Ready || !HasBolts) return;
        Deals(k => [Fire("FragmentationRoundsAmmoPlayer", level, k, 3, 10, Still(201, 200)).Sum(l => l.Life)], share, fragments: 10);
    }

    [Theory]
    [InlineData(1, 3.5)]
    [InlineData(20, 14.29)]
    public void The_shatter_deals_the_texts_share(int level, double share)
    {
        if (!Ready || !HasBolts) return;
        Deals(k =>
        {
            var s = World("FragmentationRoundsAmmoPlayer", level, k, Still(212, 200), Still(212, 214));
            Freeze(s, 0, 100);
            return Use(s, 2, 3, target: 0, monsters: 2).Where(l => l.Monster == 1).Select(l => l.Life);
        }, share);
    }

    // ---- The further hits: the texts' numbers are the gems', and the fights in SkillsMercenaryPoe2Tests, SkillsEastBoltsPoe2Tests and
    // SkillsEastGrenadesPoe2Tests measure each further set's hit against its first by them. ----

    static Poe2Gems.Gem Row(string effect) =>
        PresetWorldPoe2.Gems.Gems.FirstOrDefault(g => g.Effect.Id == effect && g.Kind == Poe2Gems.SkillKind) ?? PresetWorldPoe2.Gems.Triggered(effect)!;

    [Theory]
    [InlineData("ToxicGrenadePlayer", 1, 1.60, 7.79)]
    [InlineData("ToxicGrenadePlayer", 2, 1.80, 7.35)]
    [InlineData("ClusterGrenadePlayer", 1, 0.70, 2.86)]
    [InlineData("FragmentationRoundsPlayer", 1, 3.50, 14.29)]
    [InlineData("HighVelocityRoundsPlayer", 1, 2.20, 5.80)]
    [InlineData("PermafrostBoltsPlayer", 0, 0.17, 0.49)]
    [InlineData("IncendiaryShotPlayer", 0, 0.11, 0.40)]
    [InlineData("IceShardsPlayer", 1, 0.20, 0.82)]
    [InlineData("ShockburstShardsPlayer", 1, 0.13, 0.47)]
    [InlineData("StormblastBoltsPlayer", 1, 0.85, 3.47)]
    [InlineData("SiegeCascadePlayer", 1, 1.50, 5.43)]
    [InlineData("PlasmaBlastPlayer", 1, 3.00, 12.25)]
    [InlineData("GlacialBoltPlayer", 1, 0.60, 2.45)]
    [InlineData("SiegeBallistaProjectilePlayer", 1, 0.60, 1.74)]
    public void A_further_hit_has_the_texts_share(string effect, int set, double first, double last)
    {
        if (!Ready || !HasBolts) return;
        double Has(int level) => 1 + Row(effect).At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;
        Assert.Equal((first, last), (Math.Round(Has(1), 4), Math.Round(Has(20), 4)));
    }

    [Theory]
    [InlineData("ToxicGrenadePlayer", 1, "active_skill_ground_effect_radius_+%_final_per_second", 20, 35)]
    [InlineData("ToxicGrenadePlayer", 1, "active_skill_ground_effect_radius_+%_final_per_second_max", 80, 140)]
    [InlineData("ToxicGrenadePlayer", 1, "base_skill_effect_duration", 6000, 6000)]
    [InlineData("ToxicGrenadePlayer", 2, "active_skill_base_physical_damage_%_to_convert_to_fire", 100, 100)]
    [InlineData("ShockGrenadePlayer", 0, "active_skill_electrocutes_as_though_dealt_damage_+%_final", 150, 340)]
    [InlineData("ShockGrenadePlayer", 0, "active_skill_base_physical_damage_%_to_convert_to_lightning", 80, 80)]
    [InlineData("OilGrenadePlayer", 0, "active_skill_base_area_of_effect_radius", 20, 26)]
    [InlineData("OilGrenadePlayer", 0, "skill_base_oil_movement_speed_+%_final_to_apply", -40, -40)]
    [InlineData("OilGrenadePlayer", 0, "skill_base_oil_exposure_-_to_total_elemental_resistance", 30, 30)]
    [InlineData("ClusterGrenadePlayer", 1, "base_number_of_projectiles", 18, 18)]
    [InlineData("ClusterGrenadePlayer", 1, "base_skill_detonation_time", 3000, 3000)]
    [InlineData("ExplosiveShotPlayer", 1, "active_skill_base_area_of_effect_radius", 24, 30)]
    [InlineData("HighVelocityRoundsPlayer", 1, "exploit_debuff_attack_damage_to_convert_to_magnitude_%", 5, 5)]
    [InlineData("PermafrostBoltsPlayer", 0, "active_skill_hit_damage_freeze_multiplier_+%_final", 200, 504)]
    [InlineData("PermafrostBoltsPlayer", 0, "active_skill_chill_effect_+%_final", 200, 504)]
    [InlineData("PermafrostBoltsPlayer", 0, "projectile_base_number_of_targets_to_pierce", 2, 4)]
    [InlineData("IncendiaryShotPlayer", 0, "active_skill_faster_burn_%_final", 200, 200)]
    [InlineData("IncendiaryShotPlayer", 0, "incendiary_shot_ignite_duration_+%_final_per_shotgun_pellet_hit", 30, 30)]
    [InlineData("GalvanicRoundsPlayer", 1, "number_of_chains", 2, 2)]
    [InlineData("PlasmaBlastPlayer", 1, "active_skill_base_area_of_effect_radius", 32, 32)]
    [InlineData("ExplosiveShotPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_fire", 50, 50)]
    [InlineData("ClusterGrenadePlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_fire", 40, 40)]
    [InlineData("FragmentationRoundsPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_cold", 100, 100)]
    [InlineData("GalvanicRoundsPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_lightning", 30, 30)]
    [InlineData("GlacialBoltPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_cold", 40, 40)]
    [InlineData("IceShardsPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_cold", 40, 40)]
    [InlineData("PlasmaBlastPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_lightning", 20, 20)]
    [InlineData("ShockburstShardsPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_lightning", 40, 40)]
    [InlineData("StormblastBoltsPlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_lightning", 40, 40)]
    [InlineData("SiegeBallistaProjectilePlayer", 1, "active_skill_base_physical_damage_%_to_convert_to_fire", 40, 40)]
    [InlineData("ExplosiveShotPlayer", 2, "active_skill_base_area_of_effect_radius", 24, 30)]
    [InlineData("HailstormRoundsPlayer", 0, "active_skill_hit_damage_freeze_multiplier_+%_final", 100, 157)]
    [InlineData("HailstormRoundsPlayer", 0, "active_skill_chill_effect_+%_final", 100, 157)]
    [InlineData("GalvanicRoundsPlayer", 0, "active_skill_shock_chance_+%_final", 400, 400)]
    [InlineData("GalvanicRoundsPlayer", 1, "active_skill_shock_chance_+%_final", -120, -120)]
    [InlineData("IncendiaryShotPlayer", 0, "active_skill_ignite_chance_+%_final", 300, 300)]
    public void A_further_number_is_the_texts(string effect, int set, string stat, int first, int last)
    {
        if (!Ready || !HasBolts) return;
        int Has(int level) => Row(effect).At(level)!.Combat!.Sets!.FirstOrDefault(s => s.Set == set)?.Stats.GetValueOrDefault(stat) is int own and not 0
            ? own : Row(effect).Effect.Sets![set].Stats.GetValueOrDefault(stat);
        Assert.Equal((first, last), (Has(1), Has(20)));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("HailstormRoundsAmmoPlayer", 0.63, 2.28)]
    [InlineData("StormblastBoltsAmmoPlayer", 0.20, 0.72)]
    [InlineData("SiegeCascadeAmmoPlayer", 0.40, 1.45)]
    public void The_first_hit_out_of_the_sky_deals_the_texts_share(string gem, double first, double last)
    {
        if (!Ready || !HasBolts) return;
        foreach (var (level, share) in new[] { (1, first), (20, last) })
            Deals(k => Use(World(gem, level, k, Still(240, 200)), 2, 4, target: 0, monsters: 1).Take(1).Select(l => l.Life), share);
    }

    [Theory]
    [InlineData(1, 8.30)]
    [InlineData(20, 33.89)]
    public void Plasma_Blast_deals_the_texts_share(int level, double share)
    {
        if (!Ready || !HasBolts) return;
        Deals(k => SkillsMercenaryPoe2Tests.Charge(World("PlasmaBlastAmmoPlayer", level, k, Still(215, 200)), 4, 5, 30, 1).Take(1).Select(l => l.Life), share);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("ArtilleryBallistaPlayer", 0.18, 0.52)]
    [InlineData("SiegeBallistaPlayer", 0.30, 0.87)]
    public void A_ballistas_bolt_deals_the_texts_share(string gem, double first, double last)
    {
        if (!Ready || !HasBolts) return;
        foreach (var (level, share) in new[] { (1, first), (20, last) })
            Deals(k => SkillsMercenaryPoe2Tests.Watch(SkillsMercenaryPoe2Tests.Ballista(gem, level, k, Still(260, 200)), 2, 5, 1).Take(1).Select(l => l.Life), share);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("IceShardsAmmoPlayer", 0.08, 0.29)]
    public void A_bolt_of_a_burst_deals_the_texts_share(string gem, double first, double last)
    {
        if (!Ready || !HasBolts) return;
        foreach (var (level, share) in new[] { (1, first), (20, last) })
            Deals(k => Fire(gem, level, k, 3, 15, Still(215, 200)).Take(1).Select(l => l.Life), share);
    }

    [Theory]
    [InlineData(1, 0.15)]
    [InlineData(20, 0.54)]
    public void Eight_shards_of_Shockburst_deal_eight_times_the_texts_share(int level, double share)
    {
        if (!Ready || !HasBolts) return;
        Deals(k => Fire("ShockburstShardsAmmoPlayer", level, k, 3, 10, Still(201, 200)).Take(1).Select(l => l.Life), share, fragments: 8);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("PermafrostBoltsAmmoPlayer", 1, 2)]
    [InlineData("PermafrostBoltsAmmoPlayer", 20, 4)]
    [InlineData("IncendiaryShotAmmoPlayer", 1, 0)]
    [InlineData("IncendiaryShotAmmoPlayer", 20, 0)]
    public void The_cone_behind_the_final_enemy_deals_the_bolts_share(string gem, int level, int pierced)
    {
        if (!Ready || !HasBolts) return;
        // The final enemy takes each bolt that reaches it, the one behind it each cone: as much.
        Poe2Monster[] row = [.. Enumerable.Range(0, pierced + 2).Select(i => Still(204 + 4 * i, 200))];
        double final = 0, behind = 0;
        for (int seed = 1; seed <= 60; seed++)
            foreach (var l in Fire(gem, level, seed, 3, 4, row))
                if (l.Monster == pierced) final += l.Life;
                else if (l.Monster == pierced + 1) behind += l.Life;
        Assert.InRange(behind / final, 0.88, 1.12);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 6.04)]
    public void Permafrost_Bolts_build_up_the_texts_freeze(int level, double times)
    {
        if (!Ready || !HasBolts) return;
        var s = World("PermafrostBoltsAmmoPlayer", level, 1, Still(204, 200));
        int life = Use(s, 2, 2.6, x: 4, monsters: 1).Sum(l => l.Life);
        object a = Call(s, "SpellAilmentOf", 0)!;
        double built = (double)a.GetType().GetField("Buildup")!.GetValue(a)!;
        Assert.InRange(built / life, 0.8 * times * 0.93, 0.8 * times * 1.07);      // 80 % of it is cold
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fragments_shatter_an_Ice_Crystal_and_other_bolts_do_not(int level)
    {
        if (!Ready || !HasBolts) return;
        int Broken(string gem)
        {
            var s = InFight(["GlacialBoltAmmoPlayer", gem], level, 1, Still(390, 390));
            Use(s, 1, 2);
            Use(s, 2, 3, x: 20);
            int walls = s.StandingObjects.Count;
            Assert.True(walls > 2);
            uint other = InstanceGemsPoe2.GemSkillId(1);
            Use(s, 3, 4, skill: other);
            var near = s.StandingObjects.OrderBy(o => Math.Abs(o.Cell.X - 200) + Math.Abs(o.Cell.Y - 200)).First().Cell;
            Use(s, 4, 5, x: near.X - 200, y: near.Y - 200, skill: other);
            return walls - s.StandingObjects.Count;
        }
        Assert.True(Broken("FragmentationRoundsAmmoPlayer") > 0);
        Assert.Equal(0, Broken("RapidShotAmmoPlayer"));
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer")]
    [InlineData("FlashGrenadePlayer")]
    [InlineData("OilGrenadePlayer")]
    [InlineData("ToxicGrenadePlayer")]
    [InlineData("ShockGrenadePlayer")]
    [InlineData("ClusterGrenadePlayer")]
    public void Quality_brings_a_grenades_use_back_a_fifth_faster(string gem)
    {
        if (!Ready || !HasBolts) return;
        double Back(int quality)
        {
            var s = SkillsMercenaryPoe2Tests.Fine(gem, quality, 1, 1, Still(390, 390));
            int full = s.SkillUsesLeft(Skill, 1.9) ?? 1;
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 2);
            s.Handle(Convert.FromHexString("01AC00"), 2.01);
            for (double t = 2; t < 14; t += 0.01)
            {
                s.Tick(t);
                if (t > 2.05 && (s.SkillUsesLeft(Skill, t) ?? full) == full) return t - 2;
            }
            return 0;
        }
        Assert.InRange(Back(0) / Back(20), 1.17, 1.22);
    }

    [Theory]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 12, 21)]
    [InlineData("RapidShotAmmoPlayer", 100, 100)]
    [InlineData("GalvanicRoundsAmmoPlayer", 10, 19)]
    [InlineData("IceShardsAmmoPlayer", 16, 16)]
    [InlineData("HailstormRoundsAmmoPlayer", 32, 50)]
    [InlineData("StormblastBoltsAmmoPlayer", 5, 5)]
    [InlineData("FragmentationRoundsAmmoPlayer", 1, 1)]
    [InlineData("PermafrostBoltsAmmoPlayer", 1, 1)]
    [InlineData("IncendiaryShotAmmoPlayer", 1, 1)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 1, 1)]
    [InlineData("ExplosiveShotAmmoPlayer", 1, 1)]
    [InlineData("ShockburstShardsAmmoPlayer", 1, 1)]
    [InlineData("SiegeCascadeAmmoPlayer", 1, 1)]
    [InlineData("PlasmaBlastAmmoPlayer", 1, 1)]
    [InlineData("GlacialBoltAmmoPlayer", 1, 1)]
    public void A_clip_holds_the_texts_bolts(string gem, int first, int last)
    {
        if (!Ready || !HasBolts) return;
        Assert.Equal((first, last), (World(gem, 1, 1, Still(390, 390)).LoadedBolts(Skill), World(gem, 20, 1, Still(390, 390)).LoadedBolts(Skill)));
    }

    // The reload speed of the text, on the crossbow's own reload time: one bolt is fired, then the ammunition used again.
    [Theory]
    [InlineData("ExplosiveShotAmmoPlayer", 0.7)]
    [InlineData("SiegeCascadeAmmoPlayer", 0.7)]
    [InlineData("GalvanicRoundsAmmoPlayer", 0.8)]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 1.0)]
    [InlineData("RapidShotAmmoPlayer", 1.0)]
    [InlineData("IceShardsAmmoPlayer", 1.0)]
    [InlineData("FragmentationRoundsAmmoPlayer", 1.0)]
    [InlineData("PermafrostBoltsAmmoPlayer", 1.0)]
    [InlineData("IncendiaryShotAmmoPlayer", 1.0)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 1.0)]
    [InlineData("GlacialBoltAmmoPlayer", 1.0)]
    [InlineData("ShockburstShardsAmmoPlayer", 1.0)]
    [InlineData("StormblastBoltsAmmoPlayer", 1.0)]
    [InlineData("PlasmaBlastAmmoPlayer", 1.0)]
    public void A_reload_takes_the_texts_share_of_the_crossbows_reload_time(string gem, double speed)
    {
        if (!Ready || !HasBolts) return;
        double own = PresetWorldPoe2.Items[Best(18)].Weapon!.ReloadMs / 1000.0;
        foreach (int level in new[] { 1, 20 })
        {
            var s = World(gem, level, 1, Still(390, 390));
            int full = s.LoadedBolts(Skill);
            if (gem == "PlasmaBlastAmmoPlayer")
            {
                // Held until the bolt leaves, and no longer: a hold goes on with the reload.
                s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Skill), 30, 0), 2);
                double t = 2;
                for (; t < 7 && s.LoadedBolts(Skill) == full; t += 0.01) s.Tick(t);
                s.Handle(Convert.FromHexString("01AC00"), t);
                for (; t < 8; t += 0.01) s.Tick(t);
            }
            else Use(s, 2, 8);
            Assert.True(s.LoadedBolts(Skill) < full, $"{s.LoadedBolts(Skill)} of {full}");
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 8);
            var (used, start, seconds) = s.LastPlayerAction!.Value;
            Assert.Equal((Skill, 8.0), (used, start));
            Assert.InRange(seconds * speed / own, 0.99, 1.01);
            for (double t = 8; t <= 8 + seconds + 0.02; t += 0.01) s.Tick(t);
            Assert.Equal(full, s.LoadedBolts(Skill));
        }
    }

    // It is not reloaded: it gains a bolt each reload time, which is 2.5 times as fast.
    [Fact]
    public void Hailstorm_gains_a_bolt_each_two_fifths_of_the_crossbows_reload_time()
    {
        if (!Ready || !HasBolts) return;
        double each = PresetWorldPoe2.Items[Best(18)].Weapon!.ReloadMs / 1000.0 / 2.5;
        var s = World("HailstormRoundsAmmoPlayer", 20, 1, Still(390, 390));
        Use(s, 2, 5);
        int before = s.LoadedBolts(Skill);
        for (double t = 5; t <= 5 + 10 * each; t += 0.01) s.Tick(t);
        Assert.InRange(s.LoadedBolts(Skill) - before, 9, 11);
    }

    [Theory]
    [InlineData(1, 26)]
    [InlineData(20, 45)]
    public void Rapid_Shot_builds_up_the_texts_Heat(int level, int most)
    {
        if (!Ready || !HasBolts) return;
        var s = World("RapidShotAmmoPlayer", level, 1, Still(390, 390));
        double t = 2;
        for (int shot = 1; shot <= most + 5; shot++, t += 0.3)
        {
            Use(s, t, t + 0.29);
            Assert.Equal(Math.Min(shot, most), s.Heat(t + 0.29));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_shatter_is_cold_reaches_two_metres_and_never_freezes(int level)
    {
        if (!Ready || !HasBolts) return;
        // 20 units are 18.4 cells.
        int most = (int)(Crossbow.Most * (level == 1 ? 3.5 : 14.29));
        InstanceSessionPoe2 s = null!;
        int life = 0;
        // A roll that chills: none does under 30 %, none over 50 %.
        for (int seed = 1; seed < 60 && life / (most * 2.6) is < 0.21 or > 0.39; seed++)
        {
            s = World("FragmentationRoundsAmmoPlayer", level, seed, Still(212, 200), Still(212, 216, (int)(most * 2.6)), Still(212, 175));
            Freeze(s, 0, 100);
            var hits = Use(s, 2, 3, target: 0, monsters: 3);
            life = hits.Where(h => h.Monster == 1).Sum(h => h.Life);
            Assert.True(life > 0);
            Assert.DoesNotContain(hits, h => h.Monster == 2);
        }
        object a = Call(s, "SpellAilmentOf", 1)!;
        double Of(string field) => (double)a.GetType().GetField(field)!.GetValue(a)!;
        Assert.Equal(0, Of("Buildup"));
        // Without the combat rules a chill slows by a tenth and the cold damage's share of the threshold.
        Assert.InRange(life / s.MonsterAilmentThreshold(1), 0.2, 0.39);       // no chill under 30 %, none over 50 %
        Assert.Equal(0.1 + life / s.MonsterAilmentThreshold(1), Of("Slow"), 0.002);
    }
}
