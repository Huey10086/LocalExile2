using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Wind Blast, Vaulting Impact, Rapid Assault and Staggering Palm (InstanceSessionPoe2.StabsAndPalms.cs) at their
/// first and last gem level.</summary>
public class SkillsEastStabsAndPalmsPoe2Tests
{
    const string Blast = "GaleStrikePlayer", Vault = "VaultingImpactPlayer", Stabs = "RapidAssaultPlayer", Palm = "StaggeringPalmPlayer", Ice = "IceStrikePlayer";

    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    static double Primary(string effect, int level) => Share(effect, level, 0);

    // ---- Wind Blast ----

    static double Pushed(int level, int x)
    {
        var s = InFight(Blast, level, 1, Still(x, 200));
        Assert.Single(Use(s, 1, 3, monsters: 1));
        Assert.True(s.MonsterDazed(0, 3));
        return s.MonsterCell(0, 3).X - x;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wind_Blast_dazes_and_knocks_back_by_how_close_the_enemy_is(int level)
    {
        if (!Ready) return;
        double near = Data(Blast, level, 0, "generic_knockback_+%_final_at_min_distance"), far = Data(Blast, level, 0, "generic_knockback_+%_final_at_max_distance"),
            limit = Data(Blast, level, 0, "generic_knockback_distance_limit");
        foreach (int cells in new[] { 6, 25, 40 })
        {
            double expected = Poe2Knockback.Cells((int)Math.Round(near + (far - near) * cells * cells / (limit * limit)));
            Assert.InRange(Pushed(level, 200 + cells), expected - 1, expected + 1);
        }
        Assert.True(Pushed(level, 206) > Pushed(level, 240) + 5);
    }

    [Fact]
    public void Wind_Blast_deals_its_levels_share()
    {
        if (!Ready) return;
        double At(int level) => Mean(k => Use(InFight(Blast, level, k, Still(210, 200)), 1, 3, monsters: 1)[0].Life);
        double ratio = Primary(Blast, 20) / Primary(Blast, 1);
        Assert.InRange(At(20) / At(1), ratio * 0.93, ratio * 1.07);
    }

    // ---- Vaulting Impact ----

    static (InstanceSessionPoe2 S, double First) Vaulted(int level, int seed, bool dazed)
    {
        var s = InFight([Vault, Ice], level, seed, Still(215, 200));
        if (dazed) Call(s, "DazeMonster", 0, 1.0, 0u);
        var lost = Use(s, 1, 3.5, x: 15, monsters: 1);
        return (s, Assert.Single(lost).Life);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Vaulting_Impact_breaks_the_stance_of_a_dazed_enemy(int level)
    {
        if (!Ready) return;
        Assert.Equal(0, Vaulted(level, 1, dazed: false).S.MonsterBrokenStance(0, 3.5));
        var (s, first) = Vaulted(level, 1, dazed: true);
        double stored = s.MonsterBrokenStance(0, 3.5);
        double share = Data(Vault, level, 1, "exploit_debuff_attack_damage_to_convert_to_magnitude_%") / 100.0;
        Assert.InRange(stored, first * share - 1, first * share + 1);
        // The next hits of any attack add it, whatever scales them.
        double Next(bool dazed) => Mean(k => Use(Vaulted(level, k, dazed).S, 4, 5.5, target: 0, monsters: 1, skill: Second)[0].Life);
        double Kept() => Mean(k => Vaulted(level, k, true).S.MonsterBrokenStance(0, 3.5));
        double added = Next(true) - Next(false), kept = Kept();
        Assert.InRange(added, kept * 0.85, kept * 1.15);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Broken_Stance_ends_after_its_hits_or_with_the_daze_and_keeps_the_enemy_from_being_dazed(int level)
    {
        if (!Ready) return;
        var (s, _) = Vaulted(level, 1, dazed: true);
        int limit = Data(Vault, level, 1, "broken_stance_hit_limit");
        double t = 4;
        for (int hit = 1; hit <= limit; hit++)
        {
            Assert.True(s.MonsterBrokenStance(0, 3.5) > 0, $"gone before hit {hit}");
            Struck(s, UseOf(s, Second, t), t);
        }
        Assert.Equal(0, s.MonsterBrokenStance(0, 3.5));
        var timed = Vaulted(level, 1, dazed: true).S;
        double until = ((Dictionary<int, (double, double Until, int, uint)>)Field(timed, "_brokenStance")!)[0].Until;
        Assert.InRange(until, 1 + InstanceSessionPoe2.DazeSeconds, 3.5 + InstanceSessionPoe2.DazeSeconds);   // renewed at the slam
        Assert.True(timed.MonsterDazed(0, until - 0.1));
        Call(timed, "DazeMonster", 0, until - 1, 0u);
        Assert.False(timed.MonsterDazed(0, until + 0.1));
        Assert.Equal(0, timed.MonsterBrokenStance(0, until + 0.01));
    }

    // The broken stance, an Impale and Riven Armour each add their stored damage to one hit, once, and none raises another.
    [Fact]
    public void A_broken_stance_an_Impale_and_Riven_Armour_add_to_the_same_hit()
    {
        if (!Ready) return;
        (double Lost, double Stance, double Impaled, double Riven) Hit(bool stance, bool impaled, bool riven = false)
        {
            var (s, _) = Vaulted(20, 1, dazed: true);
            if (!stance) ((System.Collections.IDictionary)Field(s, "_brokenStance")!).Clear();
            if (impaled) _ = s.ImpaleMonster(0, 1000, 1, Second, 4).Count();
            if (riven) ((System.Collections.IDictionary)Field(s, "_riven")!)[0] = (700.0, 99.0);
            double broken = s.MonsterBrokenStance(0, 4), stored = s.MonsterImpales(0, 4).Sum();
            int before = s.MonsterLife(0);
            Struck(s, UseOf(s, Second, 4), 4);
            return (before - s.MonsterLife(0), broken, stored, s.MonsterRiven(0, 4));
        }
        var plain = Hit(false, false);
        var both = Hit(true, true);
        Assert.True(both.Stance > 0 && both.Impaled > 0);
        Assert.InRange(Hit(true, false).Lost - plain.Lost, both.Stance - 1, both.Stance + 1);
        Assert.InRange(Hit(false, true).Lost - plain.Lost, both.Impaled - 1, both.Impaled + 1);
        Assert.InRange(both.Lost - plain.Lost, both.Stance + both.Impaled - 1, both.Stance + both.Impaled + 1);
        Assert.InRange(Hit(false, false, true).Lost - plain.Lost, 699, 701);
        var all = Hit(true, true, true);
        Assert.Equal(700, all.Riven);
        Assert.InRange(all.Lost - plain.Lost, both.Stance + both.Impaled + 699, both.Stance + both.Impaled + 701);
    }

    // One plain hit of an attack on monster 0.
    static void Struck(InstanceSessionPoe2 s, object use, double now)
    {
        var hit = typeof(InstanceSessionPoe2).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Single(m => m.Name == "HitMonster" && m.GetParameters().Any(p => p.Name == "use"));
        _ = ((IEnumerable<byte[]>)hit.Invoke(s, [0, 100, 100, 0, (200, 200), true, now, use, 0, null])!).Count();
    }

    static object UseOf(InstanceSessionPoe2 s, uint skill, double now) => Call(s, "TriggeredUse", skill, Gem(Ice), now)!;

    // ---- Rapid Assault ----

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Rapid_Assault_stabs_six_times_and_the_last_one_is_its_own(int level)
    {
        if (!Ready) return;
        var s = InFight(Stabs, level, 1, Still(206, 200));
        var lost = Use(s, 1, 6, target: 0, monsters: 1);
        Assert.Equal(1, s.MonsterSpearheads(0, 6));
        double hit = lost[5].At, seconds = Data(Stabs, level, 1, "base_skill_effect_duration") / 1000.0;
        Assert.True(HasBleed(s, hit + 0.5));
        Assert.Equal((1, 0), (s.MonsterSpearheads(0, hit + seconds - 0.1), s.MonsterSpearheads(0, hit + seconds + 0.1)));
        Assert.True(s.MonsterMaimed(0, hit + seconds - 0.1) < 1);
        Assert.Equal(1, s.MonsterMaimed(0, hit + seconds + 0.1));
        Assert.True(s.MonsterCell(0, 6).X > 206);       // global_knockback of the last stab
        double Of(int k) => Mean(seed => Use(InFight(Stabs, level, seed, Still(206, 200)), 1, 4, target: 0, monsters: 1)[k].Life);
        double ratio = Share(Stabs, level, 1) / Share(Stabs, level, 0);
        Assert.InRange(Of(5) / Of(0), ratio * 0.9, ratio * 1.1);
        Assert.InRange(Of(4) / Of(0), 0.9, 1.1);
    }

    static bool HasBleed(InstanceSessionPoe2 s, double now) => (bool)Call(s, "HasBuff", s.MonsterId(0), "bleeding", now)!;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void At_most_five_spearheads_stick_in_an_enemy(int level)
    {
        if (!Ready) return;
        var s = InFight(Stabs, level, 1, Still(206, 200));
        for (int k = 0; k < 7; k++) Use(s, 1 + k * 3, 4 + k * 3, target: 0);
        Assert.Equal(Data(Stabs, level, 1, "rapid_assault_attached_spear_limit"), s.MonsterSpearheads(0, 22));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_detonator_skill_explodes_the_spearheads(int level)
    {
        if (!Ready) return;
        const string Leap = "ThunderousLeapPlayer";
        double Late(int seed, bool stabbed)
        {
            var s = InFight([Stabs, Leap], level, seed, Still(206, 200));
            if (stabbed) Use(s, 1, 4, target: 0);
            Assert.Equal(stabbed ? 1 : 0, s.MonsterSpearheads(0, 4));
            Pass(s, 4, 40);
            var lost = Use(s, 40, 44, target: 0, monsters: 1, skill: Second);
            Assert.Equal(0, s.MonsterSpearheads(0, 44));
            return lost.Where(l => l.At <= lost[0].At + 0.011).Sum(l => l.Life);
        }
        // The stabs' spearhead has run out at 40 s: nothing to explode.
        Assert.InRange(Mean(k => Late(k, true)) / Mean(k => Late(k, false)), 0.9, 1.1);
        double Fresh(int seed, string second, bool stabbed)
        {
            var s = InFight([Stabs, second], level, seed, Still(206, 200));
            if (stabbed) Use(s, 1, 4, target: 0);
            Pass(s, 4, 20);
            var lost = Use(s, 20, 24, target: 0, monsters: 1, skill: Second);
            Assert.Equal(stabbed && second != Leap ? 1 : 0, s.MonsterSpearheads(0, 24));
            return lost.Where(l => l.Life > 0).GroupBy(l => Math.Round(l.At, 1)).Max(g => g.Sum(l => l.Life));
        }
        double with = Mean(k => Fresh(k, Leap, true)), without = Mean(k => Fresh(k, Leap, false)), ratio = Share(Stabs, level, 2) / Share(Leap, level, 0);
        Assert.InRange((with - without) / without, ratio * 0.85, ratio * 1.15);
        Fresh(1, "WhirlingSlashPlayer", true);      // no Detonator: the spearhead stays
    }

    // Time goes by, so that the stab's bleeding is over before what is measured.
    static void Pass(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.05) s.Tick(t); }

    // ---- Staggering Palm ----

    static void Prime(InstanceSessionPoe2 s, int i, double now)
    {
        var poise = (StunPoe2.Poise)Call(s, "PoiseOf", i)!;
        (poise.LastHit, poise.NoDecayUntil, poise.Buildup) = (now, now + 30, (double)Call(s, "MonsterStunThreshold", i)! * 0.9);
        Assert.True(s.MonsterPrimedForStun(i));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Staggering_Palm_heavily_stuns_a_primed_enemy_alone_and_goes_on_to_the_next(int level)
    {
        if (!Ready) return;
        double each = Data(Palm, level, 0, "base_skill_effect_duration") / 1000.0;
        var plain = InFight(Palm, level, 1, Still(206, 200), Still(212, 222));
        Assert.Equal([0], Use(plain, 1, 4, target: 0, monsters: 2).Select(l => l.Monster));
        Assert.False(plain.MonsterHeavyStunned(0, 2.5));
        Assert.Equal(0, plain.StaggeringForceUntil);

        var one = InFight(Palm, level, 1, Still(206, 200), Still(212, 222));
        Prime(one, 0, 1);
        var hit = Assert.Single(Use(one, 1, 4, target: 0, monsters: 2));
        Assert.True(one.MonsterHeavyStunned(0, hit.At + 0.1));
        Assert.InRange(one.StaggeringForceUntil - hit.At, each - 0.02, each + 0.02);

        // The other one in the same swing as the first: both are stunned by it, and nobody is left to dash to.
        var beside = InFight(Palm, level, 1, Still(206, 200), Still(207, 201));
        Prime(beside, 0, 1);
        Prime(beside, 1, 1);
        Assert.Equal([0, 1], Use(beside, 1, 4, target: 0, monsters: 2).Select(l => l.Monster));

        var two = InFight(Palm, level, 1, Still(206, 200), Still(212, 222), Still(220, 190));
        Prime(two, 0, 1);
        Prime(two, 1, 1);
        var both = Use(two, 1, 4, target: 0, monsters: 3);
        Assert.Equal([0, 1], both.Select(l => l.Monster));
        Assert.True(two.MonsterHeavyStunned(1, both[1].At + 0.1));
        Assert.InRange(two.StaggeringForceUntil - both[0].At, 2 * each - 0.02, 2 * each + 0.02);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Staggering_Force_has_its_longest_time(int level)
    {
        if (!Ready) return;
        var many = Enumerable.Range(0, 7).Select(k => Still(206 + k, 200 + 2 * k)).ToArray();
        var s = InFight(Palm, level, 1, many);
        for (int k = 0; k < 7; k++) Prime(s, k, 1);
        double most = Data(Palm, level, 0, "staggering_palm_buff_max_duration_ms") / 1000.0;
        double last = 0;
        Use(s, 1, 14, target: 0, monsters: 7, each: t => last = Math.Max(last, s.StaggeringForceUntil - t));
        Assert.InRange(last, most - 0.02, most + 0.001);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void With_Staggering_Force_other_quarterstaff_attacks_fire_a_projectile(int level)
    {
        if (!Ready) return;
        (double Strike, double Shot, int Shots) Fight(int seed, bool force)
        {
            var s = InFight([Palm, Ice], level, seed, Still(206, 200), Still(235, 200));
            if (force) Prime(s, 0, 1);
            Use(s, 1, 4, target: 0);
            Assert.Equal(force, s.StaggeringForceUntil > 4);
            var lost = Use(s, 4, 5.4, target: 0, monsters: 2, skill: Second);
            var behind = lost.Where(l => l.Monster == 1).ToList();
            return (lost.First(l => l.Monster == 0).Life, behind.Sum(l => l.Life), behind.Count);
        }
        Assert.Equal(0, Fight(1, false).Shots);
        Assert.Equal(1, Fight(1, true).Shots);
        double share = 1 + PresetWorldPoe2.Gems.Triggered("StaggeringPalmProjectilePlayer")!.At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;
        double ratio = share / Share(Ice, level, 0);
        Assert.InRange(Mean(k => Fight(k, true).Shot) / Mean(k => Fight(k, false).Strike), ratio * 0.88, ratio * 1.12);
    }
}
