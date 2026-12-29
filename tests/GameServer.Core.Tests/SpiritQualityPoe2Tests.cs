using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the quality of the Spirit gems gives (GrantedEffectQualityStats): each gem at 0 and at 20 %, at its first and its last level;
/// and the Spirit each reserves.</summary>
public class SpiritQualityPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    static readonly int[] FirstAndLast = [1, 20], NoneAndTwenty = [0, 20];

    [Theory]
    [Trait("Confirms", "ArcticArmourPlayer")] [InlineData("ArcticArmourPlayer", 30, 30)]
    [Trait("Confirms", "WarBannerReservationPlayer")] [InlineData("WarBannerReservationPlayer", 30, 27)]
    [Trait("Confirms", "DefianceBannerReservationPlayer")] [InlineData("DefianceBannerReservationPlayer", 30, 27)]
    [Trait("Confirms", "DreadBannerReservationPlayer")] [InlineData("DreadBannerReservationPlayer", 30, 27)]
    [Trait("Confirms", "ShardScavengerPlayer")] [InlineData("ShardScavengerPlayer", 30, 27)]
    [Trait("Confirms", "GhostDancePlayer")] [InlineData("GhostDancePlayer", 30, 25)]
    [Trait("Confirms", "ArchmagePlayer")] [InlineData("ArchmagePlayer", 100, 91)]
    [Trait("Confirms", "MetaCastOnCritPlayer")] [InlineData("MetaCastOnCritPlayer", 100, 91)]
    [Trait("Confirms", "MetaCastOnDodgePlayer")] [InlineData("MetaCastOnDodgePlayer", 100, 91)]
    [Trait("Confirms", "MetaCastOnElementalAilmentPlayer")] [InlineData("MetaCastOnElementalAilmentPlayer", 100, 100)]
    [Trait("Confirms", "MetaElementalInvocationPlayer")] [InlineData("MetaElementalInvocationPlayer", 60, 60)]
    [Trait("Confirms", "MetaBarrierInvocationPlayer")] [InlineData("MetaBarrierInvocationPlayer", 30, 30)]
    [Trait("Confirms", "MetaReapersInvocationPlayer")] [InlineData("MetaReapersInvocationPlayer", 30, 30)]
    [Trait("Confirms", "JaggedEdgePlayer")] [InlineData("JaggedEdgePlayer", 30, 30)]
    [Trait("Confirms", "ScavengedPlatingPlayer")] [InlineData("ScavengedPlatingPlayer", 30, 30)]
    [Trait("Confirms", "ArcaneParryPlayer")] [InlineData("ArcaneParryPlayer", 30, 30)]
    [Trait("Confirms", "MagmaBarrierPlayer")] [InlineData("MagmaBarrierPlayer", 30, 30)]
    [Trait("Confirms", "BarkskinPlayer")] [InlineData("BarkskinPlayer", 30, 30)]
    [Trait("Confirms", "BlinkReservationPlayer")] [InlineData("BlinkReservationPlayer", 60, 60)]
    [Trait("Confirms", "CombatFrenzyPlayer")] [InlineData("CombatFrenzyPlayer", 30, 30)]
    [Trait("Confirms", "LingeringIllusionPlayer")] [InlineData("LingeringIllusionPlayer", 30, 30)]
    [Trait("Confirms", "OverwhelmingPresencePlayer")] [InlineData("OverwhelmingPresencePlayer", 30, 30)]
    [Trait("Confirms", "SiphonElementsPlayer")] [InlineData("SiphonElementsPlayer", 30, 30)]
    [Trait("Confirms", "TimeOfNeedPlayer")] [InlineData("TimeOfNeedPlayer", 30, 30)]
    [Trait("Confirms", "BerserkPlayer")] [InlineData("BerserkPlayer", 30, 30)]
    [Trait("Confirms", "ChargeRegulationPlayer")] [InlineData("ChargeRegulationPlayer", 30, 30)]
    [Trait("Confirms", "SacrificePlayer")] [InlineData("SacrificePlayer", 60, 60)]
    [Trait("Confirms", "TrinityPlayer")] [InlineData("TrinityPlayer", 100, 100)]
    [Trait("Confirms", "ElementalConfluxPlayer")] [InlineData("ElementalConfluxPlayer", 60, 60)]
    [Trait("Confirms", "EternalRagePlayer")] [InlineData("EternalRagePlayer", 100, 100)]
    [Trait("Confirms", "BriarpatchPlayer")] [InlineData("BriarpatchPlayer", 30, 30)]
    [Trait("Confirms", "RagingSpiritsPlayer")] [InlineData("RagingSpiritsPlayer", 30, 30)]
    [Trait("Confirms", "SeethingMetalReservationPlayer")] [InlineData("SeethingMetalReservationPlayer", 30, 30)]
    [Trait("Confirms", "TrailOfCaltropsPlayer")] [InlineData("TrailOfCaltropsPlayer", 30, 30)]
    public void A_gem_reserves_its_Spirit_and_less_with_efficiency_from_quality(string gem, int plain, int best)
    {
        if (!Ready) return;
        foreach (int level in FirstAndLast)
            foreach (var (quality, spirit) in new[] { (0, plain), (20, best) })
                Assert.Equal((level, quality, spirit), (level, quality, At(quality, () => Fight("ArmourBreakerPlayer", 1, gem, level)).SpiritReserved));
    }

    [Fact]
    [Trait("Confirms", "BlasphemyPlayer")]
    public void Blasphemy_reserves_less_for_a_curse_with_quality()
    {
        if (!Ready) return;
        int Spirit(int quality, int level) => At(quality, () => Fight("ArmourBreakerPlayer", 1, "BlasphemyPlayer", level, "EnfeeblePlayer")).SpiritReserved;
        foreach (int level in FirstAndLast) Assert.Equal((60, 55), (Spirit(0, level), Spirit(20, level)));
    }

    [Theory]
    [Trait("Confirms", "HeraldOfThunderPlayer")]
    [InlineData(1, 2)]
    [InlineData(20, 3)]
    public void Herald_of_Thunders_quality_gives_two_hits_more(int level, int bolts)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "HeraldOfThunderPlayer", level, monsters: [Still(205, 1), Still(214, 1_000_000)]));
            s.ShockMonster(0, 10);
            Use(s, Slot(0), 1);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.Equal(bolts + quality / 10, s.ThunderHits);
        }
    }

    // 16 and 20 units: 3.7 cells between them.
    [Theory]
    [Trait("Confirms", "WindDancerPlayer")]
    [InlineData("WindDancerPlayer")]
    [Trait("Confirms", "HeraldOfIcePlayer")]
    [InlineData("HeraldOfIcePlayer")]
    public void Quality_makes_the_area_four_units_wider(string gem)
    {
        if (!Ready) return;
        foreach (int level in FirstAndLast)
        {
            int Reach(int quality)
            {
                var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, gem, level, monsters: [.. Enumerable.Range(205, 40).Select(x => Still(x, 100_000_000))]));
                Each(gem == "WindDancerPlayer" ? WornStats.Call(s, "ReleaseGale", 0, 1.0) : WornStats.Call(s, "HeraldExplodes", gem, (200, 200), 0.0, 1.0));
                return Enumerable.Range(0, 40).Where(i => s.MonsterLife(i) < 100_000_000).Select(i => 5 + i).DefaultIfEmpty(0).Max();
            }
            var (plain, best) = (Reach(0), Reach(20));
            output.WriteLine($"{gem} {level}: {plain} {best}");
            Assert.InRange(plain - 16 * Unit, 0, 4);                             // the enemy's own body
            Assert.InRange(best - plain, 3, 4);
        }
    }

    [Theory]
    [Trait("Confirms", "AlchemistsBoonPlayer")]
    [InlineData(1, 21)]
    [InlineData(20, 40)]
    public void Alchemists_Boons_quality_fills_six_charges_more_a_minute(int level, int perMinute)
    {
        if (!Ready) return;
        var life = PresetWorldPoe2.Items["Metadata/Items/Flasks/FourFlaskLife1"];
        var s = At(20, () => PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem("AlchemistsBoonPlayer").Hash, level, 1), .. QualityOf("AlchemistsBoonPlayer", 1)], [Low(202)],
            items: [new SavedItem(InstanceFlasksPoe2.FlaskInventoryId, 0, 0, life.Hash, 1)]));
        Run(s, 1, 2);
        // One charge at a time by chance, a sixtieth of the number a second (Poe2FlaskRules.AnyFlaskOne: recorded on the official server,
        // 28 Dec, 1.0.1, the drawing rule ours): ten minutes, the flask emptied each minute.
        s.ChargeRandom = new Random(1);
        int gained = 0;
        for (int minute = 0; minute < 10; minute++)
        {
            var flask = Assert.Single(s.Flasks);
            flask.Item.GetType().GetProperty("Charges")!.SetValue(flask.Item, 0);
            Run(s, 2 + 60 * minute, 62 + 60 * minute);
            gained += Assert.Single(s.Flasks).Item.Charges;
        }
        Assert.InRange(gained, (perMinute + 6) * 10 - 29, (perMinute + 6) * 10 + 29);   // without the quality: 210
    }

    [Theory]
    [Trait("Confirms", "AttritionPlayer")]
    [InlineData(1, 34, false)]     // 35 s for 40
    [InlineData(1, 37, true)]
    [InlineData(20, 25, false)]    // 26 s for 31
    [InlineData(20, 28, true)]
    public void Attritions_quality_culls_five_seconds_sooner(int level, double at, bool culled)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "AttritionPlayer", level, monsters: Still(205, 1_000_000, MonsterRarity.Rare)));
            Run(s, 1, at);
            s.LeaveMonsterLife(0, 90_000);                                       // under a rare's 10 %
            Each(WornStats.Call(s, "SpiritAfterHit", 0, 90_001, at));
            Assert.Equal(culled && quality > 0, s.MonsterLife(0) == 0);
        }
    }

    [Theory]
    [Trait("Confirms", "IronWardPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Iron_Wards_quality_makes_its_nova_stun_harder(int level)
    {
        if (!Ready) return;
        double Stun(int quality)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "IronWardPlayer", level, monsters: Still(203, 1_000_000)));
            s.StunMessages = true;
            WornStats.Set(s, "_ironWard", 60.0);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), 1);
            for (double t = 1; t < 3 && s.MonsterLife(0) == 1_000_000; t += 1 / 30.0) s.Tick(t);
            Assert.True(s.MonsterStunShare(0) > 0);
            return s.MonsterStunShare(0);
        }
        Assert.Equal(350 / 300.0, Stun(20) / Stun(0), 2);                        // 200 % more, and 50 of the quality's
    }

    [Theory]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    [InlineData(1, 28)]
    [InlineData(20, 281)]
    public void Mana_Remnants_quality_gives_forty_mana_more(int level, int gain)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ManaRemnantsPlayer", level, null, null, Low(203)));
            Assert.True(s.PlayerMaximumMana > 10 + gain + 40, $"{s.PlayerMaximumMana}");
            WornStats.Set(s, "_playerMana", 10);
            WornStats.Call(s, "LeaveManaRemnant", 0, 1.0);
            Run(s, 1, 1.1);
            int least = 10 + gain + quality * 2;
            Assert.InRange(s.PlayerMana, least, least + s.PlayerMaximumMana / 100);   // and what regenerates
        }
    }

    [Theory]
    [Trait("Confirms", "WitheringPresencePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Withering_Presences_quality_withers_a_second_longer(int level)
    {
        if (!Ready) return;
        foreach (var (quality, seconds) in new[] { (0, 6), (20, 7) })
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "WitheringPresencePlayer", level));
            double came = 0;
            for (double t = 1; came == 0 && t < 4; t += 1 / 30.0) { s.Tick(t); if (s.MonsterWithered(0, t) > 0) came = t; }
            Assert.Equal(1, s.MonsterWithered(0, came + seconds - 0.05));        // nothing more comes without a tick
            Assert.Equal(0, s.MonsterWithered(0, came + seconds + 0.05));
        }
    }

    [Theory]
    [Trait("Confirms", "HeraldOfPlaguePlayer")]
    [InlineData(1, 0.30)]
    [InlineData(20, 0.49)]
    public void Herald_of_Plagues_quality_hinders_more_often(int level, double chance)
    {
        if (!Ready) return;
        const int Kills = 400;
        static Poe2Monster Standing(int x, int y) { var m = Still(x, 1_000_000); return m with { Object = m.Object with { GridY = y } }; }
        var s = At(20, () => Fight("ArmourBreakerPlayer", 1, "HeraldOfPlaguePlayer", level, monsters:
            [.. Enumerable.Range(0, Kills).Select(k => Standing(205 + 40 * (k % 20), 200 + 40 * (k / 20))), .. Enumerable.Range(0, Kills).Select(k => Standing(210 + 40 * (k % 20), 200 + 40 * (k / 20)))]));
        SceneSetup.SeesAll(s, 1);       // 400 kills at once lie wider than her sight
        for (int k = 0; k < Kills; k++) { s.PoisonMonster(k, 500, 4, 1); s.LeaveMonsterLife(k, 1); }
        Run(s, 1, 1.5);
        int hindered = Enumerable.Range(Kills, Kills).Count(k => s.MonsterHindered(k, 1.5) < 1);
        double spread = 4 * Math.Sqrt(chance * (1 - chance) / Kills);
        Assert.InRange(hindered / (double)Kills, chance - spread, chance + spread);
    }

    [Theory]
    [Trait("Confirms", "ScrapCollectorPlayer")]
    [InlineData(1, 3)]
    [InlineData(20, 4)]
    public void Scrap_Collectors_quality_holds_one_ordnance_more(int level, int most)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ScrapCollectorPlayer", level));
            for (int n = 0; n < 40; n++) WornStats.Call(s, "GainScrap", 2.0);
            Assert.Equal(most + quality / 20, s.Ordnance(2).Ordnance);
        }
    }

    [Theory]
    [Trait("Confirms", "EternalRagePlayer")]
    [InlineData(1, 30, 7.5)]        // 15 a minute, and 30 more
    [InlineData(20, 4, 20)]         // 300
    public void Eternal_Rages_quality_regenerates_thirty_more_a_minute(int level, double seconds, double plain)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "EternalRagePlayer", level, null, null, Low(400)));
            int before = s.CurrentRage;
            Run(s, 1, 1 + seconds);
            double gained = plain + quality * 1.5 * seconds / 60;
            Assert.InRange(s.CurrentRage - before, gained - 1.1, gained + 1.1);
        }
    }

    [Theory]
    [Trait("Confirms", "ArcticArmourPlayer")]
    [InlineData(1, 2)]
    [InlineData(20, 5)]
    public void Arctic_Armours_quality_holds_one_stage_more(int level, int most)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ArcticArmourPlayer", level));
            Run(s, 1, 14);
            Assert.Equal(most + quality / 20, s.ArcticArmourStages);
        }
    }

    [Theory]
    [Trait("Confirms", "ConvalescencePlayer")]
    [InlineData(1, 3.0)]
    [InlineData(20, 3.95)]
    public void Convalescences_quality_lasts_half_a_second_longer(int level, double seconds)
    {
        if (!Ready) return;
        string robe = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.Armour is { EnergyShield: > 100 } && Poe2Items.IsGearBase(t)).OrderBy(t => t.Row).First().Id;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ConvalescencePlayer", level));
            s.Arrange("wear", 1, robe);
            Run(s, 1, 3);
            WornStats.Set(s, "_playerEnergyShield", 0);
            WornStats.Call(s, "PutOffRecharge", 10, 0, 3.0);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), 3);
            double from = 0, until = 0;
            for (double t = 3; t < 12 && until == 0; t += 1 / 30.0)
            {
                s.Tick(t);
                bool on = s.BuffsOn(s.PlayerId).Contains("convalescence_energy_shield");
                if (on && from == 0) from = t;
                if (!on && from > 0) until = t;
            }
            Assert.InRange(until - from, seconds + quality / 40.0 - 0.08, seconds + quality / 40.0 + 0.08);
        }
    }

    // At level 1 the most the gem can store is less than either share.
    [Fact]
    [Trait("Confirms", "GrimFeastPlayer")]
    public void Grim_Feasts_quality_stores_five_percent_more()
    {
        if (!Ready) return;
        foreach (var (quality, share) in new[] { (0, 0.35), (20, 0.40) })
        {
            var s = At(quality, () => Warriors(20));
            int life = LifeOf(s);
            Dies(s, 2);
            Run(s, 2, 3);
            Assert.InRange(s.GrimFeastStored, life * share - 1, life * share + 1);
        }
    }

    [Theory]
    [Trait("Confirms", "HeraldOfAshPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Herald_of_Ashs_quality_ignites_for_five_percent_more_of_the_overkill(int level)
    {
        if (!Ready) return;
        double Burns(int quality)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "HeraldOfAshPlayer", level, monsters: [Still(205, 1000), Still(208, 2_000_000_000)]));
            Each(WornStats.Call(s, "AshIgnites", 0, 1_000_000, 1.0));
            return s.MonsterSpellDot(1);
        }
        double plain = Burns(0);
        Assert.True(plain > 0);
        // An ignite deals 20 % of the damage a second.
        Assert.InRange(Burns(20) - plain, 1_000_000 * 0.05 * 0.2 * 0.98, 1_000_000 * 0.05 * 0.2 * 1.02);
    }

    [Theory]
    [Trait("Confirms", "HeraldOfBloodPlayer")]
    [InlineData(1, 6)]
    [InlineData(20, 160)]
    public void Herald_of_Bloods_quality_adds_four_percent_of_the_blood_loss(int level, int own)
    {
        if (!Ready) return;
        int Hurt(int quality)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "HeraldOfBloodPlayer", level, monsters: [Still(205, 1_000_000), Still(214, 1_000_000)]));
            s.BleedMonster(0, 100_000, 4, 1);
            Run(s, 1, 6);
            Assert.Equal(400_000, s.MonsterBloodLoss(0), 3000.0);
            s.LeaveMonsterLife(0, 1);
            Use(s, Slot(0), 6);
            Assert.Equal(0, s.MonsterLife(0));
            return 1_000_000 - s.MonsterLife(1);
        }
        Assert.InRange(Hurt(20) - Hurt(0), 16_000 * 0.98 - 2 * own, 16_000 * 1.02 + 2 * own);
    }

    [Theory]
    [Trait("Confirms", "JaggedEdgePlayer")]
    [InlineData(1, 2)]
    [InlineData(20, 21)]
    public void Jagged_Edges_quality_holds_two_shards_more(int level, int most)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("RollingSlamPlayer", 1, "JaggedEdgePlayer", level));
            for (int n = 0; n < most + 5; n++) WornStats.Call(s, "AfterExtraction", 0, 0u, GameServer.Core.Protocol.Instance.DamagePoe2.Of(GameServer.Core.World.DamageType.Physical, 10), false, 2.0);
            Assert.Equal(most + quality / 10, s.Shards(2));
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Briarpatchs_quality_hinders_one_in_twenty(int level)
    {
        if (!Ready) return;
        int Hindered(int quality)
        {
            int hindered = 0;
            for (int k = 0; k < 10; k++)
            {
                var s = At(quality, () => Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", level, monsters: [.. Enumerable.Range(0, 100).Select(_ => Still(230, 100_000_000))]));
                s.GroundEffectsEnabled = true;
                WornStats.SkipRolls(s, k);
                DealtPhysical(s, 1_000_000, 1);
                WornStats.Call(s, "GrowBriar", (230, 200), 1.0);
                Run(s, 1, 3);
                Assert.All(Enumerable.Range(0, 100), i => Assert.True(s.MonsterLife(i) < 100_000_000));
                hindered += Enumerable.Range(0, 100).Count(i => s.MonsterHindered(i, 3) < 1);
            }
            return hindered;
        }
        Assert.Equal(0, Hindered(0));
        Assert.InRange(Hindered(20), 50 - 28, 50 + 28);                          // of 1000, four deviations
    }

    [Theory]
    [Trait("Confirms", "PlagueBearerPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Plague_Bearers_quality_stores_eight_percent_for_six(int level)
    {
        if (!Ready) return;
        int Stored(int quality)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "PlagueBearerPlayer", level));
            WornStats.Call(s, "StorePlague", 500.0);
            return s.PlagueStored;
        }
        Assert.Equal((30, 40), (Stored(0), Stored(20)));
    }

    [Theory]
    [Trait("Confirms", "ScavengedPlatingPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Scavenged_Platings_quality_lasts_two_seconds_longer(int level)
    {
        if (!Ready) return;
        foreach (var (quality, seconds) in new[] { (0, 8), (20, 10) })
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ScavengedPlatingPlayer", level));
            Each(WornStats.Call(s, "ScavengePlating", 0, 1.0));
            Run(s, 1, 1 + seconds - 0.1);
            Assert.Equal(1, s.ScavengedPlating);
            Run(s, 1 + seconds - 0.1, 1 + seconds + 0.1);
            Assert.Equal(0, s.ScavengedPlating);
        }
    }

    [Theory]
    [Trait("Confirms", "RagingSpiritsPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Raging_Spirits_quality_keeps_two_more(int level)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("SolarOrbPlayer", 1, "RagingSpiritsPlayer", level));
            for (int k = 1; k <= 9; k++) Each(WornStats.Call(s, "SummonRagingSpirits", (ushort)(5000 + k), 7, 2.0));
            Assert.Equal(10 + quality / 10, s.MinionIds.Count);
        }
    }

    [Theory]
    [Trait("Confirms", "ArcaneParryPlayer")]
    [InlineData(1, 600)]
    [InlineData(20, 900)]
    public void Arcane_Parrys_quality_leeches_two_percent_more(int level, int leech)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("RollingSlamPlayer", 1, "ArcaneParryPlayer", level, monsters: Still(206, 100_000_000)));
            WearOffHand(s, Parries);
            Run(s, 1, 2);
            HoldBlock(s, 10, 0, 2);
            Struck(s, 0, 6);
            Run(s, 6, 6.2);
            Assert.Equal(leech + quality * 10, s.CombatStats(6.2)["mana_leech_from_physical_main_hand_attack_damage_permyriad"]);
        }
    }

    [Theory]
    [Trait("Confirms", "MagmaBarrierPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Magma_Barriers_quality_blocks_more(int level)
    {
        if (!Ready) return;
        int Chance(int? quality)
        {
            var s = At(quality ?? 0, () => Fight("RollingSlamPlayer", 1, quality is null ? null : "MagmaBarrierPlayer", level));
            WearOffHand(s, RaisesShield);
            s.BonusPlayerStats["additional_block_%"] = 10;                       // so that five percent of it shows, below the most of 50
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            Run(s, 1, 1.5);
            return s.PlayerBlockChance(1.5);
        }
        int bare = Chance(null), plain = Chance(0), best = Chance(20);
        Assert.True(bare >= 20, $"{bare}");
        Assert.InRange(plain, bare * 1.25 - 1, bare * 1.25 + 0.5);
        Assert.InRange(best, bare * 1.30 - 1, bare * 1.30 + 0.5);
        Assert.True(best > plain);
    }

    // Its second quality gives a quarter of a percent of maximum block chance for each of the 20: 55 where 50 is the most.
    [Fact]
    [Trait("Confirms", "MagmaBarrierPlayer")]
    public void Magma_Barriers_second_quality_raises_the_most_she_can_block()
    {
        if (!Ready) return;
        int Most(bool second)
        {
            var s = Fight("RollingSlamPlayer", 1, "MagmaBarrierPlayer", 20);
            WearOffHand(s, RaisesShield);
            if (second) Assert.True(s.Arrange("altquality", 0.9, "MagmaBarrierPlayer").Result.Ok);
            Assert.True(s.Arrange("quality", 0.9, "1", "20").Result.Ok);
            s.BonusPlayerStats["additional_block_%"] = 90;
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            Run(s, 1, 1.5);
            return s.PlayerBlockChance(1.5);
        }
        Assert.Equal((50, 55), (Most(false), Most(true)));
    }

    // Mana Remnants' second quality: 2 % more of her own mana regeneration for each of the 20, while it is on.
    [Fact]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    public void Mana_Remnants_second_quality_brings_her_mana_back_faster()
    {
        if (!Ready) return;
        int Rate(bool second)
        {
            var s = Fight("RollingSlamPlayer", 1, "ManaRemnantsPlayer", 20);
            if (second) Assert.True(s.Arrange("altquality", 0.9, "ManaRemnantsPlayer").Result.Ok);
            Assert.True(s.Arrange("quality", 0.9, "1", "20").Result.Ok);
            Run(s, 1, 1.5);
            return ((Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", 1.5)!).GetValueOrDefault("mana_regeneration_rate_+%");
        }
        Assert.Equal(40, Rate(true) - Rate(false));
    }

    // The buff of a skill that is on carries that skill's own stats.
    [Theory]
    [Trait("Confirms", "GhostDancePlayer")] [InlineData("GhostDancePlayer", "ghost_dance_reserve")]
    [Trait("Confirms", "HeraldOfPlaguePlayer")] [InlineData("HeraldOfPlaguePlayer", "herald_of_agony_reservation")]
    public void The_reservations_own_buff_is_on(string effect, string buff)
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, effect, 20);
        Run(s, 1, 1.5);
        Assert.True((bool)WornStats.Call(s, "HasBuff", s.PlayerId, buff, 1.5)!, buff);
    }

    [Theory]
    [Trait("Confirms", "BarkskinPlayer")]
    [InlineData(1, 43)]
    [InlineData(20, 62)]
    public void Barkskins_quality_turns_fifteen_percent_more_into_armour(int level, int percent)
    {
        if (!Ready) return;
        string body = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.Armour is { Armour: > 300, Evasion: 0, EnergyShield: 0 } && Poe2Items.IsGearBase(t)).OrderBy(t => t.Row).First().Id;
        foreach (var (quality, share) in new[] { (0, percent), (20, percent + 15) })
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "BarkskinPlayer", level));
            s.Arrange("wear", 1, body);
            Run(s, 1, 2);
            Each(WornStats.Call(s, "GrowBark", 100, 2.0));
            Assert.Equal(share, s.PlayerStatBag()["barkskin_base_armour_+"]);
        }
    }

    // How soon it can be used again: its cooldown over 1.10.
    [Theory]
    [Trait("Confirms", "BlinkReservationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Blinks_quality_recovers_its_cooldown_faster(int level)
    {
        if (!Ready) return;
        double cooldown = PresetWorldPoe2.Gems.Triggered("BlinkPlayer")!.At(level)!.Combat!.CooldownMs / 1000.0;
        double Again(int quality)
        {
            var s = At(quality, () => Blinker(level));
            int there = Blink(s, 30, 0, 1).X;
            Assert.True(there > 220);
            for (double t = 2; t < 8; t += 1 / 30.0)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(0), -30, 0), t);
                s.Handle(Convert.FromHexString("01AC00"), t);
                s.Tick(t);
                if (Math.Abs(s.Walk.Cell(t).X - there) > 10) return t;
            }
            return double.NaN;
        }
        double plain = Again(0), best = Again(20), sooner = cooldown * (1 - 1 / 1.1);
        output.WriteLine($"{plain} {best}, cooldown {cooldown}");
        Assert.InRange(plain - best, sooner - 0.07, sooner + 0.07);
    }

    [Theory]
    [Trait("Confirms", "CombatFrenzyPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Combat_Frenzys_quality_gives_a_second_charge_one_time_in_ten(int level)
    {
        if (!Ready) return;
        double Mean(int quality)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "CombatFrenzyPlayer", level));
            int charges = 0;
            const int times = 1000;
            for (int n = 0; n < times; n++)
            {
                double at = 10 + 60 * n;                                          // its cooldown and the charges before are over
                s.Tick(at);
                Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, at));
                Each(WornStats.Call(s, "CombatFrenzyCharge", at));
                charges += s.Charges(ChargeTypePoe2.Frenzy, at);
            }
            return charges / (double)times;
        }
        Assert.Equal(1, Mean(0));
        Assert.InRange(Mean(20), 1.10 - 0.038, 1.10 + 0.038);
    }

    [Theory]
    [Trait("Confirms", "LingeringIllusionPlayer")]
    [InlineData(1, 0.0)]
    [InlineData(20, 0.76)]
    public void Lingering_Illusions_quality_drops_another_remnant_more_often(int level, double another)
    {
        if (!Ready) return;
        const int times = 200;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Illusionist(level));
            int left = 0;
            for (int n = 0; n < times; n++)
            {
                double at = 10 + 20 * n;
                s.Tick(at);
                Assert.Empty(s.Remnants);
                WornStats.Call(s, "LeaveIllusion", (250, 200), at);
                HitIllusion(s, s.Illusions[0].Id, 1_000_000, at);
                left += s.Remnants.Count;
            }
            double chance = another + quality / 100.0, spread = 4 * Math.Sqrt(chance * (1 - chance) / times) + 1e-9;
            Assert.InRange(left / (double)times - 1, chance - spread, chance + spread);
        }
    }

    [Theory]
    [Trait("Confirms", "MetaCastOnElementalAilmentPlayer")]
    [InlineData("MetaCastOnElementalAilmentPlayer", "EnergyOnShock", 1, 15)]
    [Trait("Confirms", "MetaReapersInvocationPlayer")]
    [InlineData("MetaReapersInvocationPlayer", "EnergyOnMeleeKill", 30, 20)]
    [Trait("Confirms", "MetaBarrierInvocationPlayer")]
    [InlineData("MetaBarrierInvocationPlayer", "", 0.1, 15)]
    public void Quality_makes_a_trigger_gem_generate_more_energy(string meta, string source, double each, int percent)
    {
        if (!Ready) return;
        foreach (var (level, generated) in new[] { (1, 1.0), (20, 1.57) })
            foreach (int quality in NoneAndTwenty)
            {
                var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, meta, level, socketed: "IceNovaPlayer"));
                if (source == "") WornStats.Call(s, "GainBarrierEnergy", (int)(40 / each), 0, 2.0);
                else Gain(s, source, 40 / each, 2);
                Assert.Equal(40 * (generated + percent * quality / 2000.0), s.EnergyOf(Slot(1)), 1);
            }
    }

    [Theory]
    [Trait("Confirms", "MetaElementalInvocationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Elemental_Invocations_quality_holds_a_hundred_energy_more(int level)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "MetaElementalInvocationPlayer", level, socketed: "IceNovaPlayer"));
            Gain(s, "EnergyOnFreeze", 5000, 2);
            Assert.Equal(500 + 5 * quality, s.EnergyOf(Slot(1)), 6);
        }
    }

    // Whole percent, so up to 0.75 less than 15 % more of it.
    [Theory]
    [Trait("Confirms", "OverwhelmingPresencePlayer")]
    [InlineData(1, 15)]
    [InlineData(20, 25)]
    public void Overwhelming_Presences_quality_makes_its_aura_stronger(int level, int percent)
    {
        if (!Ready) return;
        foreach (var (quality, effect) in new[] { (0, 1.0), (20, 1.15) })
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "OverwhelmingPresencePlayer", level));
            Assert.InRange(1 - (double)WornStats.Call(s, "OverwhelmingFactor", 0, "stun", 1.0)!, percent * effect / 100 - 0.0076, percent * effect / 100 + 0.0001);
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "SiphonElementsPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Siphon_Elements_quality_leaves_an_infusion_for_seven_in_a_hundred(int level)
    {
        if (!Ready) return;
        const int times = 12000;
        foreach (var type in new[] { InfusionPoe2.Cold, InfusionPoe2.Fire, InfusionPoe2.Lightning })
            foreach (var (quality, chance) in new[] { (0, 0.05), (20, 0.07) })
            {
                var s = At(quality, () => Fight("SparkPlayer", 1, "SiphonElementsPlayer", level, null, null, Still(300, 1_000_000)));
                int left = 0;
                for (int n = 0; n < times; n += 100)
                {
                    for (int k = 0; k < 100; k++) WornStats.Call(s, "SiphonElement", 0, type, 2.0 + n);
                    left += s.Remnants.Count;
                    s.Tick(2.0 + n + 60);                                        // and those are gone
                    Assert.Empty(s.Remnants);
                }
                double spread = 4 * Math.Sqrt(chance * (1 - chance) / times);
                Assert.InRange(left / (double)times, chance - spread, chance + spread);
            }
    }

    [Theory]
    [Trait("Confirms", "TimeOfNeedPlayer")]
    [InlineData(1, 17, 10.0)]
    [InlineData(20, 628, 8.1)]
    public void Time_of_Needs_quality_heals_forty_more(int level, int life, double every)
    {
        if (!Ready) return;
        int Life(string? gem)
        {
            var s = At(20, () => Fight("ArmourBreakerPlayer", 1, gem, level));
            s.BonusPlayerStats["base_maximum_life"] = 3000;
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            Run(s, 1, 5);
            WornStats.Set(s, "_playerLife", 100);
            Run(s, 5, every + 0.8);
            return s.PlayerLife;
        }
        Assert.Equal(life + 40, Life("TimeOfNeedPlayer") - Life(null));
    }

    [Theory]
    [Trait("Confirms", "BerserkPlayer")]
    [InlineData(1, 1.40)]
    [InlineData(20, 1.59)]
    public void Berserks_quality_makes_rage_ten_percent_stronger(int level, double effect)
    {
        if (!Ready) return;
        double Dealt(int quality, int rage)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "BerserkPlayer", level));
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 100_000;
            s.Arrange("life", 1, "on");
            if (rage > 0) _ = s.GainRage(rage, 1.1).Count();
            return Use(s, Slot(0), 1.2);
        }
        double plain = Dealt(0, 0);
        foreach (int quality in NoneAndTwenty)
        {
            double more = 1 + 0.3 * (effect + quality / 200.0);
            Assert.InRange(Dealt(quality, 30) / plain, more - 0.015, more + 0.01);
        }
    }

    [Theory]
    [Trait("Confirms", "ChargeRegulationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Charge_Regulations_quality_takes_its_charges_later(int level)
    {
        if (!Ready) return;
        foreach (var (quality, seconds) in new[] { (0, 10.0), (20, 12.4) })
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ChargeRegulationPlayer", level));
            s.GainCharges(ChargeTypePoe2.Frenzy, 2, 1);
            double taken = 0;
            for (double t = 1; t < 14 && taken == 0; t += 1 / 30.0) { s.Tick(t); if (s.Charges(ChargeTypePoe2.Frenzy, t) == 1) taken = t; }
            Assert.InRange(taken, seconds, seconds + 0.3);                       // from the gem's first tick, at 0.1 s
        }
    }

    [Theory]
    [Trait("Confirms", "SacrificePlayer")]
    [InlineData(1, 0.41)]
    [InlineData(20, 0.60)]
    public void Sacrifices_quality_revives_the_minions_sooner(int level, double speed)
    {
        if (!Ready) return;
        var s = At(20, () => Sacrifices(level));
        int had = s.MinionsOf(Slot(0)).Count;
        double seconds = 8 / (speed + 0.05);
        Dies(s, 3);
        Run(s, 3, 3 + seconds - 0.1);
        Assert.Equal(had - 1, s.MinionsOf(Slot(0)).Count);
        Run(s, 3 + seconds - 0.1, 3 + seconds + 0.2);
        Assert.Equal(had, s.MinionsOf(Slot(0)).Count);
    }

    // "15% increased Skill Speed while total Affinity at least 250".
    [Theory]
    [Trait("Confirms", "TrinityPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Trinitys_quality_speeds_up_from_two_hundred_and_fifty_affinity(int level)
    {
        if (!Ready) return;
        foreach (var (quality, percent) in new[] { (0, 0), (20, 15) })
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "TrinityPlayer", level));
            int Speed(double fire, double at)
            {
                WornStats.Set(s, "_affinity", new[] { fire, 85, 80 });
                s.Tick(at);
                return s.PlayerStatBag().GetValueOrDefault("skill_speed_+%");
            }
            Assert.Equal((0, percent, 0), (Speed(84, 1.1), Speed(85, 1.2), Speed(84, 1.3)));
        }
    }

    [Theory]
    [Trait("Confirms", "ElementalConfluxPlayer")]
    [InlineData(1, 1.40)]
    [InlineData(20, 1.59)]
    public void Elemental_Confluxs_quality_adds_ten_percent(int level, double more)
    {
        if (!Ready) return;
        foreach (int quality in NoneAndTwenty)
        {
            var s = At(quality, () => Fight("ArmourBreakerPlayer", 1, "ElementalConfluxPlayer", level));
            var now = Assert.NotNull(s.ElementalConflux);
            Assert.Equal(more + quality / 200.0, ((DamagePoe2)WornStats.Call(s, "SpiritHitMore", 0, 1.0)!)[now], 6);
        }
    }

    // The same spells with the same rolls, at level 20: 43 to 65 without it (at level 1 it is 2, which a fifth does not change).
    [Fact]
    [Trait("Confirms", "SpiritsOfSoleraiPlayer")]
    public void Spirits_of_Solerais_quality_burns_a_fifth_more()
    {
        if (!Ready) return;
        double Mean(int quality)
        {
            var s = At(quality, () => Fight("FlameWallPlayer", 1, "SpiritsOfSoleraiPlayer", 20, monsters: Still(400, 100_000_000)));
            s.Handle(PresetWorldPoe2.UseAt(Slot(0), -5, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.1);
            for (double t = 1.1; t < 3 && Spirits(s) == 0; t += 1 / 30.0) s.Tick(t);
            var spirit = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)
                .Cast<object>().First();
            const int Casts = 300;
            for (int k = 0; k < Casts; k++) Each(WornStats.Call(s, "Spiritfire", spirit, 0, (395, 200), 3.0));
            return (100_000_000 - s.MonsterLife(0)) / (double)Casts;
        }
        Assert.InRange(Mean(20) / Mean(0), 1.16, 1.24);
    }
}
