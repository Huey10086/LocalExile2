using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What 20 % quality adds to gems whose quality is their own mechanic, at the gem's first and last level.</summary>
public class SkillsEastQualityPoe2Tests
{
    static InstanceSessionPoe2 With(int quality, InstanceSessionPoe2 s, int roll = 50)
    {
        var gems = (IDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)Field(s, "_gems")!;
        gems[0] = (gems[0].Gem.WithQuality(quality), gems[0].Level);
        return WornStats.Roll(s, new Percent(roll));
    }

    // Every chance is held against this whole percent.
    sealed class Percent(int roll) : SteadyRandom(1)
    {
        public override double NextDouble() => (roll + 0.5) / 100;
        public override int Next(int max) => Next(0, max);
        public override int Next(int min, int max) => min + (int)((roll + 0.5) / 100 * (max - min));
    }

    // It comes with the last roll below its chance and not with the next one; without quality not even with the lowest.
    static void ComesInItsShare(double chance, Func<int, int, bool> came)
    {
        int percent = (int)Math.Round(chance * 100);
        Assert.True(came(20, percent - 1), $"not with a roll of {percent - 1}");
        Assert.False(came(20, percent), $"with a roll of {percent}");
        Assert.False(came(0, 0), "without quality");
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Rapid_Assault_leaves_a_second_spearhead_in_a_fifth_of_its_uses(int level)
    {
        if (!Ready) return;
        ComesInItsShare(0.2, (quality, k) =>
        {
            var s = With(quality, InFight("RapidAssaultPlayer", level, 1, Still(206, 200)), k);
            Use(s, 1, 4, target: 0);
            int stuck = s.MonsterSpearheads(0, 4);
            Assert.InRange(stuck, 1, 2);
            return stuck == 2;
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Twister_sends_a_second_one_in_a_fifth_of_its_uses(int level)
    {
        if (!Ready) return;
        ComesInItsShare(0.2, (quality, k) =>
        {
            var s = With(quality, InFight("TwisterPlayer", level, 1, Still(260, 260)), k);
            int most = 0;
            Use(s, 1, 2.5, x: 20, each: _ => most = Math.Max(most, s.Twisters.Count));
            Assert.InRange(most, 1, 2);
            return most == 2;
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Spear_of_Solaris_keeps_two_fifths_of_its_Glory_in_a_quarter_of_its_uses(int level)
    {
        if (!Ready) return;
        ComesInItsShare(0.25, (quality, k) =>
        {
            // The one there stands far from where the spear falls, so that nothing gives Glory back.
            var s = With(quality, InFight("SpearOfSolarisPlayer", level, 1, Still(150, 150)), k);
            s.FillGlory(0.9);
            double all = s.GloryOf("SpearOfSolarisPlayer"), left = all;
            Use(s, 1, 1.5, x: 40, each: t => left = Math.Min(left, s.GloryOf("SpearOfSolarisPlayer")));
            Assert.True(left == 0 || Math.Abs(left - all * 0.4) < 0.01, $"{left} of {all}");
            return left > 0;
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wind_Serpents_Fury_knocks_back_farther(int level)
    {
        if (!Ready) return;
        double own = Data("WindSerpentsFuryPlayer", level, 0, "base_knockback_distance") / 100.0;
        int Moved(int quality)
        {
            var s = With(quality, InFight("WindSerpentsFuryPlayer", level, 1, Still(220, 200)));
            s.AllGlides = false;     // the way pushed is measured: carried up to the enemy, he would stand in its way
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            double struck = 0;
            int life = (int)s.MonsterLife(0), moved = 0;
            Use(s, 1, 3, x: 30, each: t =>
            {
                if (struck == 0 && (int)s.MonsterLife(0) != life) struck = t;
                // Before the serpent, which comes 0.2 s after the thrust.
                if (struck > 0 && t < struck + 0.19) moved = s.MonsterCell(0, t + 5).X - 220;
            });
            return moved;
        }
        Assert.InRange(Moved(20) - Moved(0), Poe2Knockback.Cells(0, cells: own * 1.3) - Poe2Knockback.Cells(0, cells: own) - 1, Poe2Knockback.Cells(0, cells: own * 1.3) - Poe2Knockback.Cells(0, cells: own) + 1);
        Assert.True(Moved(20) > Moved(0));
    }

    // Disengage's second shockwave comes a quarter of a second after the first (the client's 0x141e939f7).
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Disengage_sends_a_second_shockwave_a_quarter_of_a_second_later_in_a_fifth_of_its_uses(int level)
    {
        if (!Ready) return;
        ComesInItsShare(0.2, (quality, k) =>
        {
            var s = With(quality, InFight("DisengagePlayer", level, 1, Still(205, 200), Still(205, 216)), k);
            Parry(s, 0, 0.9, 5);
            var beside = Use(s, 1, 4, target: 0, monsters: 2).Where(l => l.Monster == 1).ToList();
            Assert.InRange(beside.Count, 1, 2);
            if (beside.Count == 2) Assert.InRange(beside[1].At - beside[0].At, 0.24, 0.28);
            return beside.Count == 2;
        });
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Fangs_of_Frost_leaves_Parried_on_its_enemy_in_a_seventh_of_its_uses(int level)
    {
        if (!Ready) return;
        ComesInItsShare(0.15, (quality, k) =>
        {
            var s = With(quality, InFight("FangsOfFrostPlayer", level, 1, Still(205, 200)), k);
            Parry(s, 0, 1, 5);
            Use(s, 1, 2.5, target: 0);
            return s.MonsterParried(0, 2.5);
        });
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Cull_the_Weak_gives_one_charge_more_in_a_fifth_of_its_culls(int level)
    {
        if (!Ready) return;
        ComesInItsShare(0.2, (quality, k) =>
        {
            var s = With(quality, InFight("CullTheWeakPlayer", level, 1, Still(204, 200)), k);
            SetLife(s, 0, Many / 100 * 4);
            int before = Charges(s, 0.95);
            Use(s, 1, 2.5, target: 0);
            Assert.True(s.MonsterLife(0) <= 0);
            int gained = Charges(s, 2.5) - before;
            Assert.InRange(gained, 1, 2);
            return gained == 2;
        });
        static int Charges(InstanceSessionPoe2 s, double now) => new[] { ChargeTypePoe2.Frenzy, ChargeTypePoe2.Power, ChargeTypePoe2.Endurance }.Sum(c => s.Charges(c, now));
    }

    // Each bolt strikes another enemy: two more are struck.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Spear_fires_two_bolts_more(int level)
    {
        if (!Ready) return;
        double far = InstanceSessionPoe2.AreaCells(Data("LightningSpearPlayer", level, 0, "active_skill_base_area_of_effect_radius")) - 3;
        int Struck(int quality) => Use(With(quality, InFight("LightningSpearPlayer", level, 1, [Still(225, 200), .. Enumerable.Range(0, 9).Select(k =>
            Still((int)Math.Round(225 + far * Math.Cos(k * Math.Tau / 9)), (int)Math.Round(200 + far * Math.Sin(k * Math.Tau / 9))))])), 1, 4, target: 0, monsters: 10)
            .Where(l => l.Monster > 0).Select(l => l.Monster).Distinct().Count();
        Assert.Equal((5, 7), (Struck(0), Struck(20)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Escape_Shot_builds_up_more_freeze(int level)
    {
        if (!Ready) return;
        // The same rolls: the cold is the same, what it builds up is not.
        double Built(int quality)
        {
            var s = With(quality, Weighed(InFight("EscapeShotPlayer", level, 1, Still(206, 200))));
            AilmentThreshold(s, int.MaxValue);
            s.StunBar = false;
            Use(s, 1, 1.7, target: 0);
            object a = Call(s, "SpellAilmentOf", 0)!;
            return (double)a.GetType().GetField("Buildup")!.GetValue(a)!;
        }
        double own = Data("EscapeShotPlayer", level, 0, "active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0;
        Assert.InRange(Built(20) / Built(0), (1 + own + 1.2) / (1 + own) * 0.99, (1 + own + 1.2) / (1 + own) * 1.01);
    }
}
