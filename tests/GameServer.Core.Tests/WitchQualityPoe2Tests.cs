using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What 20 % quality does on each of the Witch's skill gems, at their first level and at 20, in a fight with it and without.</summary>
public class WitchQualityPoe2Tests
{
    const int Big = 10_000_000;
    const double Cells = 1;     // to a unit of radius
    static readonly Lazy<Poe2HitTypes> Types = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static InstanceSessionPoe2 World(string effect, int level, int quality, IReadOnlyList<Poe2Monster> monsters, params string[] others)
    {
        List<SavedGem> gems = [new(Gem(effect).Hash, level, 0, Item: new SavedItem(0, 0, 0, Gem(effect).Hash, 1, GemExperience: Gem(effect).ItemExperience(level), Craft: new SavedCraft(Quality: (byte)quality))),
            .. others.Select((o, k) => new SavedGem(Gem(o).Hash, 1, k + 1))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters);
        (s.PlayerClips, s.CombatRules, s.StunBar, s.HitTypes, s.BonusSpirit) = (PresetWorldPoe2.Clips, true, true, Types.Value, 2000);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static Poe2Monster Dummy(int x, int y = 200, int life = Big) => Still(x, y, life, level: 1);
    static object? F(object of, string field) => of.GetType().GetField(field)!.GetValue(of);
    static object Minion(InstanceSessionPoe2 s, int k = 0) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[k]!;
    static double Factor(InstanceSessionPoe2 s, string method, params object[] with) => (double)SkillsEastWorldPoe2.Call(s, method, with)!;
    static void Kill(InstanceSessionPoe2 s, int i, double now) => _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), now).Count();

    [Theory]
    [InlineData("SummonSkeletalSnipersPlayer", 1)]
    [InlineData("SummonSkeletalSnipersPlayer", 20)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 1)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 20)]
    public void Minions_deal_20_percent_more_damage(string effect, int level)
    {
        if (!Ready) return;
        double More(int quality)
        {
            var s = World(effect, level, quality, []);
            Run(s, 0.1, 1);
            return Factor(s, "MinionDamageMoreOn", Minion(s), -1, 1.0);
        }
        Assert.Equal(1.2, More(20) / More(0), 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Warriors_have_20_percent_more_life(int level)
    {
        if (!Ready) return;
        double Life(int quality)
        {
            var s = World("SummonSkeletalWarriorsPlayer", level, quality, []);
            Run(s, 0.1, 1);
            return (int)Minion(s).GetType().GetProperty("MaximumLife")!.GetValue(Minion(s))!;
        }
        Assert.InRange(Life(20) / Life(0), 1.18, 1.22);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Brutes_build_up_40_percent_more_stun(int level)
    {
        if (!Ready) return;
        double Share(int quality)
        {
            var s = World("SummonSkeletalBrutesPlayer", level, quality, [Still(208, 200, 1_000_000_000, level: 60)]);
            Run(s, 0.1, 0.3);
            _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "MinionDamagesMonster", Minion(s), 0, 300, 0.3)!).Count();
            return s.MonsterStunShare(0);
        }
        double plain = Share(0);
        Assert.InRange(plain, 0.0001, 0.6);
        Assert.InRange(Share(20) / plain, 1.38, 1.42);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Storm_mages_have_a_fifth_of_their_life_as_energy_shield_too(int level)
    {
        if (!Ready) return;
        (int Life, int Shield) Of(int quality)
        {
            var s = World("SummonSkeletalStormMagesPlayer", level, quality, []);
            Run(s, 0.1, 1);
            return ((int)Minion(s).GetType().GetProperty("MaximumLife")!.GetValue(Minion(s))!, (int)SkillsEastWorldPoe2.Call(s, "AllyMaximumShield", Minion(s), 1.0)!);
        }
        var (plain, better) = (Of(0), Of(20));
        Assert.InRange(better.Shield - plain.Shield, plain.Life * 0.2 - 1, plain.Life * 0.2 + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Reavers_have_20_percent_more_from_rage(int level)
    {
        if (!Ready) return;
        (double Damage, double Speed) Of(int quality)
        {
            var s = World("SummonSkeletalReaversPlayer", level, quality, []);
            Run(s, 0.1, 1);
            var m = Minion(s);
            var (damage, speed) = (Factor(s, "MinionDamageMoreOn", m, -1, 2.0), Factor(s, "MinionSpeedMore", m, 2.0));
            var kit = ((Poe2Monster)F(m, "Monster")!).Kit!.Command!;
            _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "Enrage", Slot(), kit, 1.0)!).Count();
            m.GetType().GetField("Rage")!.SetValue(m, 10.0);
            m.GetType().GetField("RageAt")!.SetValue(m, 2.0);
            return (Factor(s, "MinionDamageMoreOn", m, -1, 2.0) / damage - 1, Factor(s, "MinionSpeedMore", m, 2.0) - speed);
        }
        var (plain, better) = (Of(0), Of(20));
        Assert.Equal((0.1, 0.3), (Math.Round(plain.Damage, 6), Math.Round(plain.Speed, 6)));
        Assert.Equal((0.12, 0.36), (Math.Round(better.Damage, 6), Math.Round(better.Speed, 6)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(20, true)]
    public void A_revived_skeleton_is_immune_for_three_seconds(int quality, bool immune)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalClericsPlayer", 1, quality, [], "SummonSkeletalWarriorsPlayer");
        Run(s, 0.1, 4);
        var fallen = ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>().First(m => (uint)F(m, "SkillId")! == Slot(1));
        fallen.GetType().GetField("Life")!.SetValue(fallen, 0);
        object? risen = null;
        double t = 4;
        for (; t < 9 && risen is null; t += 1 / 30.0)
        {
            s.Tick(t);
            risen = ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>().FirstOrDefault(m => (double)F(m, "RevivedAt")! > 0);
        }
        Assert.NotNull(risen);
        int life = (int)F(risen, "Life")!;
        Assert.InRange((double)F(risen, "ImmuneUntil")! - (double)F(risen, "RevivedAt")!, immune ? 2.999 : double.NegativeInfinity, immune ? 3.001 : 0);
        SkillsEastWorldPoe2.Call(s, "HurtMinion", risen, 1, t + 2.8, true);
        Assert.Equal(life - (immune ? 0 : 1), (int)F(risen, "Life")!);
        SkillsEastWorldPoe2.Call(s, "HurtMinion", risen, 1, t + 3.1, true);
        Assert.Equal(life - (immune ? 1 : 2), (int)F(risen, "Life")!);
    }

    // 5 % effect for each 10 % quality on top of the curse's own.
    [Theory]
    [InlineData("EnfeeblePlayer", 1)]
    [InlineData("EnfeeblePlayer", 20)]
    [InlineData("TemporalChainsPlayer", 1)]
    [InlineData("TemporalChainsPlayer", 20)]
    [InlineData("DespairPlayer", 1)]
    [InlineData("DespairPlayer", 20)]
    [InlineData("VulnerabilityPlayer", 1)]
    [InlineData("VulnerabilityPlayer", 20)]
    public void Curses_have_10_percent_more_effect(string effect, int level)
    {
        if (!Ready) return;
        double Strength(int quality)
        {
            var s = World(effect, level, quality, [Dummy(230) with { LevelStats = new(1, 1000, 0, 0, 0, 0, 50_000) }]);
            Use(s, 1, 4, 30, target: 0);
            Assert.Equal([effect], s.MonsterDebuffs(0, 4));
            return effect switch
            {
                "EnfeeblePlayer" => 1 - s.MonsterDamageMore(0, 4),
                "TemporalChainsPlayer" => 1 - s.MonsterActionSpeed(0, 4),
                "DespairPlayer" => s.MonsterTakenMore(0, Poe2SkillKinds.Element.Chaos, 4) - 1,
                _ => s.CursedArmour(0, 4),
            };
        }
        double plain = Strength(0);
        Assert.True(plain != 0);
        Assert.InRange(Strength(20) / plain, 1.06, 1.14);              // whole percents of a small number
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Contagion_afflicts_two_more(int level)
    {
        if (!Ready) return;
        int Afflicted(int quality)
        {
            var s = World("ContagionPlayer", level, quality, [.. Enumerable.Range(0, 5).Select(k => Dummy(230, 196 + 2 * k)), Dummy(230, 240)]);
            Use(s, 1, 2.4, 30, target: 0);
            Assert.True(s.MonsterSpellDot(0) > 0);
            Assert.Equal(0, s.MonsterSpellDot(5));
            return Enumerable.Range(0, 6).Count(i => s.MonsterSpellDot(i) > 0);
        }
        Assert.Equal((1, 3), (Afflicted(0), Afflicted(20)));
    }

    [Theory]
    [InlineData("EssenceDrainPlayer", 1)]
    [InlineData("EssenceDrainPlayer", 20)]
    public void Essence_drain_lasts_a_second_longer(string effect, int level)
    {
        if (!Ready) return;
        double Lasts(int quality)
        {
            var s = World(effect, level, quality, [Dummy(230)]);
            Use(s, 1, 1.1, 30);
            double began = 0;
            for (double t = 1.1; t < 10; t += 1 / 30.0)
            {
                Run(s, t, t + 0.001);
                if (s.MonsterSpellDot(0) > 0 && began == 0) began = t;
                if (s.MonsterSpellDot(0) == 0 && began > 0) return t - began;
            }
            return 0;
        }
        Assert.InRange(Lasts(20) - Lasts(0), 0.93, 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hexblast_deals_half_as_much_again_to_an_old_curse(int level)
    {
        if (!Ready) return;
        double late = Gem("EnfeeblePlayer").At(1)!.Combat!.Stat("base_skill_effect_duration") / 1000.0 * 0.75;
        double Blast(int quality, double at)
        {
            var s = World("HexblastPlayer", level, quality, [Dummy(240)], "EnfeeblePlayer");
            Use(s, 1, 3, 40, slot: 1);
            WornStats.Set(s, "_random", new Random(7));
            Use(s, at, at + 1.5, 40, target: 0);
            return Lost(s, 0, Big);
        }
        double own = Gem("HexblastPlayer").Effect.Sets![0].Stats["hexblast_damage_+%_final_while_curse_is_50%_expired"];
        Assert.InRange(Blast(20, 3 + late) / Blast(0, 3 + late), (150 + own) / (100 + own) - 0.03, (150 + own) / (100 + own) + 0.03);
    }

    [Theory]
    [InlineData("SoulOfferingPlayer", 1)]
    [InlineData("SoulOfferingPlayer", 20)]
    public void Soul_offering_lasts_a_second_longer(string effect, int level)
    {
        if (!Ready) return;
        double Until(int quality)
        {
            var s = World(effect, level, quality, [], "SummonSkeletalWarriorsPlayer");
            Run(s, 0.1, 1);
            Use(s, 1, 3, 5);
            var offering = ((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!)[0]!;
            return (double)offering.GetType().GetProperty("Until")!.GetValue(offering)!;
        }
        Assert.Equal(1, Until(20) - Until(0), 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Pain_offering_reaches_24_units_farther(int level)
    {
        if (!Ready) return;
        double Radius(int quality)
        {
            var s = World("PainOfferingPlayer", level, quality, [], "SummonSkeletalWarriorsPlayer");
            Run(s, 0.1, 1);
            Use(s, 1, 3, 5);
            var offering = ((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!)[0]!;
            return (double)offering.GetType().GetProperty("Radius")!.GetValue(offering)!;
        }
        Assert.Equal(24 * Cells, Radius(20) - Radius(0), 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Bone_offerings_reduction_lingers_two_seconds_longer(int level)
    {
        if (!Ready) return;
        double Lingers(int quality)
        {
            var s = World("BoneOfferingPlayer", level, quality, [], "SummonSkeletalWarriorsPlayer");
            Run(s, 0.1, 1);
            Use(s, 1, 3, 5);
            var offering = ((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!)[0]!;
            return (double)offering.GetType().GetProperty("Lingers")!.GetValue(offering)!;
        }
        Assert.Equal((3.0, 5.0), (Lingers(0), Lingers(20)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Detonate_dead_reaches_4_units_farther(int level)
    {
        if (!Ready) return;
        double own = Gem("DetonateDeadPlayer").At(level)!.Combat!.Stat("active_skill_base_area_of_effect_radius");
        double Edge(int quality)
        {
            var s = World("DetonateDeadPlayer", level, quality, [Dummy(230, life: 10), .. Enumerable.Range(0, 20).Select(k => Dummy(230, 200 + (int)(own * Cells) - 4 + k))]);
            Kill(s, 0, 0.5);
            Use(s, 1, 3, 30);
            return Enumerable.Range(1, 20).Count(i => Lost(s, i, Big) > 0);
        }
        Assert.InRange(Edge(20) - Edge(0), 3, 5);                      // 3.7 cells
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Soul_extractions_cone_is_a_fifth_wider(int level)
    {
        if (!Ready) return;
        int Struck(int quality)
        {
            var s = World("SoulExtractionPlayer", level, quality, [Dummy(222), .. Enumerable.Range(0, 40).Select(k => (k + 5) * Math.PI / 90)
                .Select(a => Dummy(200 + (int)Math.Round(25 * Math.Cos(a)), 200 + (int)Math.Round(25 * Math.Sin(a))))]);
            Use(s, 1, 3, 30, hold: 5);
            Assert.True(Lost(s, 0, Big) > 0);
            return Enumerable.Range(1, 40).Count(i => Lost(s, i, Big) > 0);
        }
        double half = Gem("SoulExtractionPlayer").Effect.Sets![0].Stats["active_skill_cone_angle"] / 2.0;
        Assert.InRange(Struck(20) - Struck(0), half * 0.2 / 2 - 2, half * 0.2 / 2 + 2);   // one for each two degrees
    }

    // The empowered zombie's own 50 % (and the rest) by 25 % more.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Empowerment_has_a_quarter_more_effect(int level)
    {
        if (!Ready) return;
        (double Hit, double Taken, double Walk) Of(int quality)
        {
            var s = World("RaiseZombiePlayer", level, quality, []);
            s.GainCharges(ChargeTypePoe2.Power, 1, 0.5);
            Use(s, 1, 2.5, 15);
            return s.MinionFactors(s.MinionsOf(Slot())[0]);
        }
        var (plain, better) = (Of(0), Of(20));
        Assert.Equal((plain.Hit - 1) * 1.25, better.Hit - 1, 3);
        Assert.Equal((plain.Taken - 1) * 1.25, better.Taken - 1, 2);
        Assert.Equal((plain.Walk - 1) * 1.25, better.Walk - 1, 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Constructs_stand_five_seconds_longer(int level)
    {
        if (!Ready) return;
        double Expires(int quality)
        {
            var s = World("UnearthPlayer", level, quality, [Dummy(215, life: 10)]);
            Kill(s, 0, 0.5);
            Use(s, 1, 3, 20);
            return (double)F(Minion(s), "Expires")!;
        }
        Assert.Equal(5, Expires(20) - Expires(0), 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Bonestorm_gathers_a_tenth_faster(int level)
    {
        if (!Ready) return;
        double Seconds(int quality)
        {
            var s = World("BonestormPlayer", level, quality, [Dummy(240)]);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1);
            for (double t = 1.03; t < 20; t += 1 / 60.0)
            {
                Run(s, t, t + 0.001);
                if (s.BoneSpikes >= 10) return t - 1;
            }
            return 0;
        }
        Assert.InRange(Seconds(0) / Seconds(20), 1.06, 1.14);
    }
}
