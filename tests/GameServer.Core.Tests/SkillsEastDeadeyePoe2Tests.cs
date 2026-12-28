using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Voltaic Mark (InstanceSessionPoe2.LightningTriggers.cs, .Curses.cs) and Tornado Shot (.Storms.cs) at their first
/// and last gem level.</summary>
public class SkillsEastDeadeyePoe2Tests
{
    const string Mark = "VoltaicMarkPlayer", Tornado = "TornadoShotPlayer", Rod = "ElectrocutingArrowPlayer";
    const string MarkBuff = "voltaic_mark_damage_buff";

    const uint Bow = Poe2StartingSkills.WeaponAttackId;     // Bow Shot, which flies and meets what is on its way
    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    // ---- Voltaic Mark ----

    static Dictionary<int, InstanceSessionPoe2.Bar> Bars(InstanceSessionPoe2 s) => (Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_electrocuteBars")!;

    static InstanceSessionPoe2 Archer(int level, int seed)
    {
        var s = InFight([Rod, Mark], level, seed, Still(225, 200), Still(225, 215));
        s.StunBar = true;
        return s;
    }

    static void MarkIt(InstanceSessionPoe2 s, int i, double at)
    {
        Use(s, at, at + 0.9, target: i, skill: Second);
        Assert.Contains(Mark, s.MonsterDebuffs(i, at + 0.9));
    }

    // The next hit fills the electrocution bar.
    static void Electrocute(InstanceSessionPoe2 s, int i, double at)
    {
        Use(s, at, at + 0.7, target: i);
        Assert.False(s.MonsterElectrocuted(i, at + 0.7));
        Bars(s)[i].Value = (double)Call(s, "MonsterBarThreshold", i)! - 1;
        Bars(s)[i].LastHit = at + 0.7;
        Use(s, at + 0.7, at + 1.4, target: i);
        Assert.True(s.MonsterElectrocuted(i, at + 1.4));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Voltaic_Mark_makes_its_target_easier_to_electrocute_and_is_on_one_at_a_time(int level)
    {
        if (!Ready) return;
        double Gained(int seed, bool marked)
        {
            var s = Archer(level, seed);
            if (marked) MarkIt(s, 0, 1);
            Use(s, 2, 2.7, target: 0);
            return Bars(s)[0].Value;
        }
        double more = 1 + Data(Mark, level, 0, "thaumaturgist_mark_hit_damage_electrocute_multiplier_+%") / 100.0;
        Assert.InRange(Mean(k => Gained(k, true)) / Mean(k => Gained(k, false)), more * 0.97, more * 1.03);

        var two = Archer(level, 1);
        MarkIt(two, 0, 1);
        MarkIt(two, 1, 2);
        Assert.DoesNotContain(Mark, two.MonsterDebuffs(0, 2.9));

        var one = Archer(level, 1);
        MarkIt(one, 0, 1);
        double seconds = Data(Mark, level, 0, "base_skill_effect_duration") / 1000.0;
        // It lies from the contact of its cast on (player-clips.json: 123 ms into the clip of 500, its cast time).
        Assert.Contains(Mark, one.MonsterDebuffs(0, 1.123 - 0.05 + seconds));
        Assert.DoesNotContain(Mark, one.MonsterDebuffs(0, 1.123 + 0.05 + seconds));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void An_electrocuted_target_uses_the_mark_up_for_extra_lightning_damage(int level)
    {
        if (!Ready) return;
        double seconds = Data(Mark, level, 0, "base_secondary_skill_effect_duration") / 1000.0, extra = Data(Mark, level, 0, "thaumaturgist_mark_damage_buff_damage_%_to_gain_as_lightning") / 100.0;
        var s = Archer(level, 1);
        MarkIt(s, 0, 1);
        Electrocute(s, 0, 2);
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 3.4));
        Assert.Contains(MarkBuff, s.BuffsOn(s.PlayerId));
        Assert.True((bool)Call(s, "HasBuff", s.PlayerId, MarkBuff, 2.7 + seconds)!);
        Assert.False((bool)Call(s, "HasBuff", s.PlayerId, MarkBuff, 3.4 + seconds)!);
        MarkIt(s, 0, 4);                                             // the same target: the buff stays
        Assert.Contains(MarkBuff, s.BuffsOn(s.PlayerId));
        MarkIt(s, 1, 5);
        Assert.DoesNotContain(MarkBuff, s.BuffsOn(s.PlayerId));

        // What it deals to the monster that is neither marked nor electrocuted.
        double Hit(int seed, bool marked, bool another)
        {
            var f = Archer(level, seed);
            if (marked) MarkIt(f, 0, 1);
            Electrocute(f, 0, 2);
            if (another) MarkIt(f, 1, 4);
            return Use(f, 5, 5.7, target: 1, monsters: 2).First(l => l.Monster == 1).Life;
        }
        double plain = Mean(k => Hit(k, false, false));
        Assert.InRange(Mean(k => Hit(k, true, false)) / plain, (1 + extra) * 0.95, (1 + extra) * 1.05);
        Assert.InRange(Mean(k => Hit(k, true, true)) / plain, 0.95, 1.05);       // marking another took it
    }

    // ---- Tornado Shot ----

    static void Arrow(InstanceSessionPoe2 s, uint skill, double at) => Use(s, at, at + 0.7, x: 25, skill: skill);

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_tornado_deals_its_levels_damage_over_time_and_hinders_for_its_duration(int level)
    {
        if (!Ready) return;
        var s = InFight([Tornado, Rod], level, 1, Still(225, 200), Still(225, 230));
        Arrow(s, Skill, 1);
        Use(s, 1.7, 3);
        var tornado = Assert.Single(s.Tornados);
        Assert.Equal(Data(Tornado, level, 0, "tornado_shot_number_of_hits_allowed"), tornado.HitsLeft);
        double seconds = Data(Tornado, level, 1, "base_skill_effect_duration") / 1000.0;
        Assert.InRange(tornado.Until, 1 + seconds, 3 + seconds);
        Assert.InRange(s.MonsterHindered(0, 3), 0.69, 0.71);
        Assert.Equal((1.0, 0.0), (s.MonsterHindered(1, 3), s.MonsterSpellDot(1)));
        // A new one takes the old one's place.
        Use(s, 4, 6, x: 0, y: 30);
        Assert.NotEqual(tornado.Cell, Assert.Single(s.Tornados).Cell);
    }

    [Fact]
    public void A_tornados_damage_over_time_grows_with_its_level()
    {
        if (!Ready) return;
        double Dot(int level)
        {
            var s = InFight([Tornado, Rod], level, 1, Still(225, 200));
            Arrow(s, Skill, 1);
            Use(s, 1.7, 3, x: 0, y: 60, skill: Second);
            return s.MonsterSpellDot(0) / Gem(Tornado).At(level)!.Combat!.Sets!.First(x => x.Set == 1).Dot["physical"] * 60;
        }
        double first = Dot(1), last = Dot(20);
        Assert.True(first >= 1, $"{first}");
        Assert.InRange(last / first, 0.99, 1.01);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void An_arrow_into_the_tornado_comes_out_as_a_ring_of_copies_with_a_share_of_its_damage(int level)
    {
        if (!Ready) return;
        // A ring of monsters outside the tornado and off the arrow's way, too close together to fly through: only copies reach them.
        var ring = Enumerable.Range(0, 60).Select(k => (X: 225 + (int)Math.Round(25 * Math.Cos(k * Math.PI / 30)), Y: 200 + (int)Math.Round(25 * Math.Sin(k * Math.PI / 30))))
            .Where(c => Math.Abs(c.Y - 200) > 8).ToArray();
        int allowed = Data(Tornado, level, 0, "tornado_shot_number_of_hits_allowed");
        double share = 1 + Data(Tornado, level, 1, "tornado_shot_projectile_damage_+%_final") / 100.0;
        var copies = new List<double>();
        for (int seed = 1; seed <= 30; seed++)
        {
            var s = InFight([Tornado, Rod], level, seed, [.. ring.Select(c => Still(c.X, c.Y))]);
            Use(s, 1, 3, x: 25);
            var lost = Use(s, 3, 4.5, x: 25, monsters: ring.Length, skill: Bow);
            Assert.Equal(allowed - 1, Assert.Single(s.Tornados).HitsLeft);
            copies.AddRange(lost.Select(l => (double)l.Life));
        }
        Assert.NotEmpty(copies);
        double direct = Mean(k => Use(InFight([Tornado, Rod], level, k, Still(225, 200)), 1, 2, target: 0, monsters: 1, skill: Bow)[0].Life);
        Assert.InRange(copies.Average() / direct, share * 0.93, share * 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_tornado_ends_after_its_arrows(int level)
    {
        if (!Ready) return;
        var s = InFight([Tornado, Rod], level, 1, Still(225, 260));
        Use(s, 1, 3, x: 25);
        int allowed = Data(Tornado, level, 0, "tornado_shot_number_of_hits_allowed");
        Assert.Equal(allowed, s.Tornados[0].HitsLeft);
        double t = 3;
        for (int k = 0; k < allowed; k++, t += 1)
        {
            Assert.Equal(allowed - k, Assert.Single(s.Tornados).HitsLeft);
            Use(s, t, t + 1, x: 25, skill: Bow);
        }
        Assert.Empty(s.Tornados);
    }
}
