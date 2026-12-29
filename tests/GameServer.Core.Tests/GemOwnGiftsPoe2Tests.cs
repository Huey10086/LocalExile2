using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a gem's quality gives beside the values of its hits (InstanceSessionPoe2.QualityGifts.cs, SupportsPoe2.OwnArea), and the charges
/// that a mark, a parry and Blood Rage generate with their supports.</summary>
public class GemOwnGiftsPoe2Tests
{
    const string Thaumaturgy = "ascendancy_gemling_enable_thaumaturgy_quality_stats";

    // The first gem (its slot 0) at 20 % quality, with the further kind that Advanced Thaumaturgy opens.
    static InstanceSessionPoe2 Further(string[] effects, string? support = null, params Poe2Monster[] monsters)
    {
        var s = Qualified(effects, support, 20, 20, MiddleDice, monsters.Length > 0 ? monsters : [Still(206, 200)]);
        s.BonusPlayerStats[Thaumaturgy] = 1;
        WornStats.Set(s, "_gemLevelStats", null!);
        WornStats.Call(s, "SetGemQuality", (byte)0);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static int Player(InstanceSessionPoe2 s, string stat, double now) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", now)!).GetValueOrDefault(stat);

    [Fact]
    public void Every_gem_whose_quality_is_more_area_has_a_wider_radius()
    {
        if (!Ready) return;
        const string More = "active_skill_area_of_effect_+%_final";
        int asked = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Quality == 0))
            foreach (var (stat, permille, sets) in gem.QualityStats.Concat(gem.FurtherQualityStats).Where(q => q.Stat == More && q.Sets.Contains(0)))
            {
                double radius = SupportsPoe2.Modifiers(gem.WithQuality(20, further: true), []).RadiusMultiplier;
                Assert.Equal((gem.Effect.Id, Math.Floor(Math.Sqrt(1 + 20 * permille / 100_000.0) * 100) / 100), (gem.Effect.Id, radius));
                asked++;
            }
        Assert.True(asked > 25, $"{asked}");
    }

    [Theory]
    [InlineData("DespairPlayer")]
    [InlineData("SnapPlayer")]
    public void The_area_of_a_spells_further_quality_reaches_farther(string effect)
    {
        if (!Ready) return;
        // The next enemy each cell, all of them frozen for Snap.
        int Reach(bool further)
        {
            Poe2Monster[] row = [.. Enumerable.Range(0, 45).Select(k => Still(200, 200 + 5 + k))];
            var s = further ? Further([effect], null, row) : Qualified([effect], null, 20, 20, MiddleDice, row);
            s.FreezeMonster(0, 60);
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 200, 205), 1);
            s.Handle(Release, 1.05);
            Run(s, 1.05, 3.5);
            return Enumerable.Range(0, 45).Count(i => effect == "SnapPlayer" ? s.MonsterLife(i) < Many : s.MonsterDebuffs(i, 3.4).Contains(effect));
        }
        var (plain, best) = (Reach(false), Reach(true));
        Assert.InRange(best - plain, 1, 4);
    }

    [Fact]
    public void A_banners_further_quality_widens_what_the_hand_plants()
    {
        if (!Ready) return;
        double Radius(InstanceSessionPoe2 s)
        {
            var rule = ((Array)typeof(InstanceSessionPoe2).GetField("HandRules", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!)
                .Cast<object>().First(r => (string)r.GetType().GetProperty("Effect")!.GetValue(r)! == "DefianceBannerPlayer");
            return ((ValueTuple<int, int, int, double, double>)WornStats.Call(s, "BannerValues", rule)!).Item4;
        }
        double plain = Radius(Qualified(["DefianceBannerReservationPlayer"], null, 20, 20, MiddleDice, Still(206, 200)));
        Assert.Equal((61.0, 69.0), (plain, Radius(Further(["DefianceBannerReservationPlayer"]))));   // 30 % more area: 61 x 1.14
    }

    [Fact]
    public void Concussive_Trap_has_a_fourth_use_with_its_further_quality()
    {
        if (!Ready) return;
        var trap = Gem("ConcussiveTrapThrowPlayer");
        int Uses(Poe2Gems.Gem gem) => SkillCooldownPoe2.Of(gem.At(20)!.Combat, null, 0, SkillCooldownPoe2.SkillStats(gem, 20)).Uses;
        Assert.Equal((3, 4), (Uses(trap), Uses(trap.WithQuality(20, further: true))));
    }

    [Theory]
    [InlineData("MetaCastOnCritPlayer", "critical_strike_chance_+%", 10)]
    [InlineData("MagmaBarrierPlayer", "additional_maximum_block_%", 5)]
    [InlineData("TimeOfNeedPlayer", "life_regeneration_rate_+%", 20)]
    [InlineData("ArcticArmourPlayer", "physical_damage_reduction_rating_+%", 5)]
    [InlineData("HeraldOfThunderPlayer", "lightning_damage_+%", 20)]
    [InlineData("HeraldOfIcePlayer", "cold_damage_+%", 20)]
    [InlineData("HeraldOfAshPlayer", "fire_damage_+%", 20)]
    [InlineData("HeraldOfBloodPlayer", "physical_damage_+%", 20)]
    public void A_spirit_gems_further_quality_is_the_players(string effect, string stat, int value)
    {
        if (!Ready) return;
        var plain = Qualified([effect], null, 20, 20, MiddleDice, Still(206, 200));
        var s = Further([effect]);
        foreach (var one in new[] { plain, s })
        {
            one.Handle(PresetWorldPoe2.UseAt(Skill, 200, 200), 1);
            Run(one, 1, 9);
        }
        int each = effect == "ArcticArmourPlayer" ? s.ArcticArmourStages : 1;
        Assert.True(each > 0);
        Assert.Equal(value * each, Player(s, stat, 9) - Player(plain, stat, 9));
    }

    // The further quality is the triggered part's, the bolt's or a later stat set's.
    [Theory]
    [InlineData("PoisonTrapThrowPlayer", "SecondEffect", "PoisonTrapPlayer", 1, "active_skill_ignite_effect_+%_final", 40)]
    [InlineData("GalvanicRoundsAmmoPlayer", "BoltGem", "GalvanicRoundsPlayer", 1, "shock_effect_+%", 30)]
    public void A_further_quality_reaches_the_part_it_is_for(string gem, string way, string part, int set, string stat, int value)
    {
        if (!Ready) return;
        var s = Qualified([gem], null, 0, 20, MiddleDice, Still(214, 200));
        int Of(bool further)
        {
            var own = Gem(gem).WithQuality(20, further);
            object?[] ask = way == "BoltGem" ? [part, own] : [own, part];
            var made = (Poe2Gems.Gem)typeof(InstanceSessionPoe2).GetMethod(way, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                [.. ask.Select(a => a!.GetType())])!.Invoke(s, ask)!;
            return made.Effect.Stat(made.At(20)!.Combat, set, stat);
        }
        Assert.Equal((0, value), (Of(false), Of(true)));
    }

    // A part that is asked for as the table has it.
    [Fact]
    public void The_quality_of_Fortifying_Cry_widens_its_wave()
    {
        if (!Ready) return;
        double Radius(int quality)
        {
            var s = Qualified(["FortifyingCryPlayer"], null, quality, 20, MiddleDice, Still(214, 200));
            object use = WornStats.Call(s, "TriggeredUse", Skill, PresetWorldPoe2.Gems.Triggered("FortifyingCryShockwavePlayer"), 1.0)!;
            return (double)WornStats.Call(s, "SetRadius", use, 0)!;
        }
        Assert.Equal(1.2, Radius(20) / Radius(0), 6);
    }

    // The plant of Vine Arrow stands by the first set's duration, its quality is on the second.
    [Theory]
    [InlineData("TwisterPlayer", 1.2)]
    [InlineData("VineArrowPlayer", 1.4)]
    [InlineData("BoneOfferingPlayer", 1.3)]
    [InlineData("EmberFusilladePlayer", 0.6)]
    public void A_further_quality_of_duration_counts(string gem, double times)
    {
        if (!Ready) return;
        double Of(bool further) => SupportsPoe2.Modifiers(Gem(gem).WithQuality(20, further), [], null).DurationMultiplier;
        Assert.Equal((1.0, times), (Of(false), Math.Round(Of(true), 6)));
    }

    [Fact]
    public void Three_tornadoes_stand_with_the_further_quality()
    {
        if (!Ready) return;
        int Most(InstanceSessionPoe2 s)
        {
            int most = 0;
            for (int k = 0; k < 4; k++) { Use(s, 1 + 1.2 * k, 2.1 + 1.2 * k, target: 0); most = Math.Max(most, ((System.Collections.ICollection)WornStats.Get(s, "_tornados")!).Count); }
            return most;
        }
        Assert.Equal(1, Most(Qualified(["TornadoShotPlayer"], null, 20, 20, MiddleDice, Still(214, 200))));
        Assert.Equal(3, Most(Further(["TornadoShotPlayer"])));
    }

    // Neither an attack nor a spell: 0.5 s by its own cast time, whatever the weapon and her speed are.
    [Fact]
    public void Blood_Rage_takes_its_own_time()
    {
        if (!Ready) return;
        var s = Qualified(["BloodRagePlayer"], null, 0, 20, MiddleDice, Still(214, 200));
        Assert.Equal(0.5, s.PlayerAttackClock(Skill, new AttackPoe2(1, 1, 800, 11), null).Seconds, 3);
        s.GainRageNow(20, 0.9);
        Use(s, 1, 1.1, target: 0);
        Assert.Equal(0.5, s.LastPlayerAction!.Value.Seconds, 3);
    }

    [Theory]
    [InlineData("CometPlayer")]
    [InlineData("EscapeShotPlayer")]
    [InlineData("FrostflameNovaPlayer")]
    [InlineData("SkyfallPlayer")]
    public void A_further_quality_counts_against_frozen_enemies_only(string effect)
    {
        if (!Ready) return;
        InstanceSessionPoe2 plain = Qualified([effect], null, 20, 20, MiddleDice, Still(214, 200)), s = Further([effect]);
        int Own(InstanceSessionPoe2 of) => (int)WornStats.Call(of, "OwnVersusFrozen", Skill, 0, 1.0)!;
        Assert.Equal(0, Own(s));
        foreach (var one in new[] { plain, s }) Assert.True(one.Arrange("afflict", 0.95, "frozen", "5").Result.Ok);
        Assert.Equal((0, 40), (Own(plain), Own(s)));
    }

    // Stormcaller Arrow: 30 % longer shocks at 20 % quality; Shattering Concoction has 20 % longer freezes of its own.
    [Fact]
    public void A_skills_own_ailment_duration_counts()
    {
        if (!Ready) return;
        double ShockEnds(int quality)
        {
            var s = Qualified(["StormcallerArrowPlayer"], null, quality, 20, MiddleDice, Still(214, 200));
            Assert.True(s.Arrange("dice", 0.9, "sure", "middle").Result.Ok);
            Use(s, 1, 3.5, target: 0);
            object ailment = WornStats.Call(s, "SpellAilmentOf", 0)!;
            var until = ailment.GetType().GetProperty("ShockUntil")?.GetValue(ailment) ?? ailment.GetType().GetField("ShockUntil")!.GetValue(ailment);
            return (double)until!;
        }
        double plain = ShockEnds(0);
        double longer = ShockEnds(20) - plain;
        Assert.True(plain is > 9 and < 13 && longer is > 2.35 and < 2.45, $"{plain} + {longer}");      // 8 s from the last hit
        var bottle = Qualified(["StormcallerArrowPlayer", "ShatteringConcoctionPlayer"], null, 0, 20, MiddleDice, Still(214, 200));
        Assert.Equal(20, WornStats.Call(bottle, "OwnAilmentDuration", InstanceGemsPoe2.GemSkillId(1), AilmentPoe2.Freeze));
    }

    // Toxic Growth: the poisons of its bursts last 40 % longer at 20 % of its further quality.
    [Fact]
    public void A_skills_own_poison_duration_counts()
    {
        if (!Ready) return;
        double Lasts(bool further)
        {
            var s = further ? Further(["ToxicGrowthPlayer"], null, Still(214, 200)) : Qualified(["ToxicGrowthPlayer"], null, 20, 20, MiddleDice, Still(214, 200));
            object use = WornStats.Call(s, "TriggeredUse", Skill, Gem("ToxicGrowthPlayer").WithQuality(20, further), 1.0)!;
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "PoisonArea", use, 1, (214, 200), 20.0, null, 1.0, false, null)!).Count();
            object dot = ((System.Collections.IEnumerable)WornStats.Get(s, "_spellDots")!).Cast<object>().First();
            return (double)(dot.GetType().GetProperty("Until")?.GetValue(dot) ?? dot.GetType().GetField("Until")!.GetValue(dot))! - 1;
        }
        double plain = Lasts(false);
        Assert.Equal(1.4, Lasts(true) / plain, 3);
    }

    [Fact]
    public void Blood_Rages_quality_is_more_damage_for_a_while_after_a_frenzy_charge_was_consumed()
    {
        if (!Ready) return;
        var s = Qualified(["BloodRagePlayer"], null, 20, 20, MiddleDice, Still(206, 200));
        Run(s, 0.5, 1);
        int before = Player(s, "damage_+%", 1);
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 1);
        Run(s, 1, 1.2);
        Assert.Equal(before, Player(s, "damage_+%", 1.2));
        object?[] ask = [ChargeTypePoe2.Frenzy, 1, 1.2, 0, 0];
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ConsumeCharges", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(s, ask)!).Count();
        Run(s, 1.2, 1.4);
        Assert.Equal(before + 20, Player(s, "damage_+%", 1.4));
        Run(s, 1.4, 6);
        Assert.Equal(before, Player(s, "damage_+%", 6));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("SupportChargeProfusionPlayer", 2)]
    [InlineData("SupportChargeProfusionPlayerTwo", 2)]
    public void The_charge_of_a_supported_mark_can_be_one_more(string? support, int charges)
    {
        if (!Ready) return;
        var s = Supported(["SnipersMarkPlayer", "ElectrocutingArrowPlayer"], support, 20, MiddleDice, Still(225, 200));
        s.CombatRules = true;
        s.BonusPlayerStats["critical_strike_chance_+%"] = 1_000_000;
        s.ChargeRandom = new Low();
        Use(s, 1, 1.9, target: 0);
        Assert.Contains("SnipersMarkPlayer", s.MonsterDebuffs(0, 1.9));
        Use(s, 2, 2.9, target: 0, skill: Poe2StartingSkills.WeaponAttackId);
        // The second one's other chance is of a random type: the lowest roll gives an Endurance Charge.
        Assert.Equal(charges, s.Charges(ChargeTypePoe2.Frenzy, 2.9));
        Assert.Equal(support == "SupportChargeProfusionPlayerTwo" ? 1 : 0, s.Charges(ChargeTypePoe2.Endurance, 2.9));
    }

    [Fact]
    public void The_charge_of_a_supported_mark_arms_Lunar_Bombardment()
    {
        if (!Ready) return;
        int Armed(string? support)
        {
            var s = Supported(["SnipersMarkPlayer", "ElectrocutingArrowPlayer"], support, 20, MiddleDice, Still(225, 200));
            s.CombatRules = true;
            s.BonusPlayerStats["critical_strike_chance_+%"] = 1_000_000;
            Use(s, 1, 1.9, target: 0);
            Use(s, 2, 2.9, target: 0, skill: Poe2StartingSkills.WeaponAttackId);
            return s.ArmedUses.Attacks;
        }
        Assert.Equal((0, 1), (Armed(null), Armed(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Lunar Bombardment").Effect.Id)));
    }

    sealed class Low : SteadyRandom
    {
        public override int Next(int maxValue) => 0;
        public override double NextDouble() => 0;
    }

    // "Marked enemy deals {0}% less damage".
    [Fact]
    public void An_enemy_with_Snipers_Mark_deals_less_with_the_further_quality()
    {
        if (!Ready) return;
        double Deals(InstanceSessionPoe2 s)
        {
            Use(s, 1, 2.5, target: 0);
            Assert.Contains("SnipersMarkPlayer", s.MonsterDebuffs(0, 2.5));
            return s.MonsterDamageMore(0, 2.5);
        }
        Assert.Equal(1, Deals(Qualified(["SnipersMarkPlayer"], null, 20, 20, MiddleDice, Still(214, 200))), 9);
        Assert.Equal(0.9, Deals(Further(["SnipersMarkPlayer"])), 9);
    }

    // "Final Strike targets {0} additional nearby enemies": two at 20 %, and only the fourth use of the sequence.
    [Fact]
    public void Tempest_Flurrys_final_strike_meets_two_more_with_the_further_quality()
    {
        if (!Ready) return;
        int[] Struck(bool further)
        {
            Poe2Monster[] four = [Still(206, 200), Still(206, 235), Still(206, 165), Still(206, 250)];   // out of the strikes' own area, the last one out of the search too
            var s = further ? Further(["TempestFlurryPlayer"], null, four) : Qualified(["TempestFlurryPlayer"], null, 20, 20, MiddleDice, four);
            List<int> hurt = [];
            double at = 1;
            for (int k = 0; k < 4; k++)
            {
                Use(s, at, at + 0.75, target: 0);
                at += 0.75;
                hurt.Add(Enumerable.Range(1, 3).Count(i => s.MonsterLife(i) < Many));
            }
            return [.. hurt];
        }
        Assert.Equal([0, 0, 0, 0], Struck(false));
        Assert.Equal([0, 0, 0, 2], Struck(true));
    }

    [Fact]
    public void Earthquakes_damaging_ailments_are_40_percent_stronger_with_the_further_quality()
    {
        if (!Ready) return;
        double Of(bool further)
        {
            var own = Gem("EarthquakePlayer").WithQuality(20, further);
            var c = own.At(20)!.Combat;
            Func<string, int> stat = id => own.Effect.Stat(c, 1, id);
            return (double)typeof(InstanceSessionPoe2).GetMethod("OwnDamagingMore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [stat])!;
        }
        Assert.Equal((1.0, 1.4), (Of(false), Math.Round(Of(true), 9)));
    }

    // "Buff grants Allies {0}% increased Freeze buildup" (arctic_howl.csd).
    [Fact]
    public void Arctic_Howls_quality_is_freeze_buildup_of_her_allies()
    {
        if (!Ready) return;
        double Gathered(int quality)
        {
            var s = Qualified(["WolfArcticHowlPlayer", "SummonSkeletalWarriorsPlayer"], null, quality, 20, MiddleDice, Still(206, 200));
            s.StunBar = true;
            Run(s, 0.5, 1);
            var howl = Gem("WolfArcticHowlPlayer").WithQuality(quality);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "HowlEmpowers", howl, howl.At(20)!.Combat, 1.0)!).Count();
            var minion = ((System.Collections.IEnumerable)WornStats.Get(s, "_minions")!).Cast<object>().First();
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AllyChillsAndFreezes", minion, 0, 1000.0, 1000.0, 1.1)!).Count();
            object bar = ((System.Collections.IDictionary)WornStats.Get(s, "_freezeBars")!)[0]!;
            return Convert.ToDouble(bar.GetType().GetProperty("Value")?.GetValue(bar) ?? bar.GetType().GetField("Value")!.GetValue(bar));
        }
        double plain = Gathered(0);
        Assert.True(plain > 0);
        Assert.Equal(1.2, Gathered(20) / plain, 3);
    }
}
