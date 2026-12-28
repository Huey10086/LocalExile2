using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What hits do to the Tempest Bell and the Ice Crystal (InstanceSessionPoe2.MonkObjects.cs), and Wave of Frost's wedge.</summary>
public class SkillsMonkObjectsPoe2Tests
{
    const string Locus = "FrozenLocusPlayer", Bell = "TempestBellPlayer", Frost = "WaveOfFrostPlayer", Wind = "GaleStrikePlayer", Cascade = "GlacialCascadePlayer", Thunder = "FallingThunderPlayer";

    static object Standing(InstanceSessionPoe2 s) => ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();
    static void Set(object o, string field, double value) => o.GetType().GetField(field)!.SetValue(o, value);
    static object Ailments(object bell) => bell.GetType().GetProperty("Ailments")!.GetValue(bell)!;

    // A bell at (218, 200) and the time it stands from.
    static InstanceSessionPoe2 WithBell(string? other, int level, int seed, int quality, params Poe2Monster[] monsters)
    {
        var s = Monk(other is null ? [Bell] : [Bell, other], level, seed, quality, monsters);
        GiveCombo(s, SkillAt(0), 4, 1);
        Use(s, 1, 2.5, x: 6);
        Assert.True(Assert.Single(s.StandingObjects).Bell);
        return s;
    }

    static double Ring(InstanceSessionPoe2 s, int monster, double now)
    {
        int before = (int)s.MonsterLife(monster);
        Call(s, "StrikeStanding", Standing(s), 1, 1, now);
        return before - (int)s.MonsterLife(monster);
    }

    [Theory]
    [InlineData(1, "IgnitedUntil")]
    [InlineData(20, "FrozenUntil")]
    [InlineData(20, "ShockedUntil")]
    public void An_ailment_on_the_bell_gives_its_shockwave_damage_of_the_type(int level, string ailment)
    {
        if (!Ready) return;
        double Wave(int seed, bool ailing)
        {
            var s = WithBell(null, level, seed, 0, Still(212, 200));
            if (ailing) Set(Ailments(Standing(s)), ailment, 99);
            return Ring(s, 0, 2.6);
        }
        double gain = 1 + Data(Bell, level, 2, "tempest_bell_physical_damage_%_as_elemental_per_ailment") / 100.0;
        Assert.InRange(Mean(k => Wave(k, true)) / Mean(k => Wave(k, false)), gain * 0.93, gain * 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_cold_hit_freezes_the_bell(int level)
    {
        if (!Ready) return;
        var s = WithBell(Frost, level, 1, 0, Still(212, 200));
        s.StunBar = true;
        Assert.False(s.BellAilmentsAt((218, 200), 2.5).Frozen);
        bool frozen = false;
        // The bell of level 20 has a threshold of 6357: one wave does not fill it.
        for (double at = 2.5; at < 8 && !frozen; at += 1.5)
            Use(s, at, at + 1.45, x: 10, skill: SkillAt(1), each: t => frozen |= s.BellAilmentsAt((218, 200), t).Frozen);
        Assert.True(frozen);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_hit_that_knocks_back_makes_the_shockwave_larger(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(Data(Bell, level, 2, "active_skill_base_area_of_effect_radius")), bell = WithBell(Wind, level, 1, 0).StandingObjects[0].Cell.X;
        // 18 cells ahead of the cell he stands on as it falls (0x141c91660): the slam's clip has carried him on by then. Read at the first tick after it.
        var first = Monk([Bell], level, 1, 0);
        GiveCombo(first, SkillAt(0), 4, 1);
        int? stands = null;
        Use(first, 1, 2.5, x: 6, each: t => stands ??= first.StandingObjects.Count > 0 ? first.PlayerCellAt(t).X : null);
        Assert.InRange(bell - stands!.Value, 17, 18);
        Assert.True(stands > 202, $"the clip has carried him {stands - 200} cells");
        var s = WithBell(Wind, level, 1, 0, Still(bell + radius - 2, 200), Still(bell + radius + 6, 200));
        Assert.Equal(bell, s.StandingObjects[0].Cell.X);
        Assert.True(Ring(s, 0, 2.6) > 0);
        Assert.Equal(0, Ring(s, 1, 2.9));                 // a hit without knockback does not reach it
        var lost = Use(s, 3.3, 5, x: 18, skill: SkillAt(1), monsters: 2);
        Assert.Contains(lost, l => l.Monster == 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void With_quality_the_bell_deals_more_for_each_hit_it_has_taken(int level)
    {
        if (!Ready) return;
        double Last(int seed, int quality)
        {
            var s = WithBell(null, level, seed, quality, Still(212, 200));
            Set(Standing(s), "Left", 1);
            return Ring(s, 0, 2.6);
        }
        Assert.InRange(Mean(k => Last(k, 20)) / Mean(k => Last(k, 0)), 1.3 * 0.93, 1.3 * 1.07);    // 3 % for each of ten
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Cascades_last_spike_shatters_a_crystal_at_once(int level)
    {
        if (!Ready) return;
        double far = InstanceSessionPoe2.AreaCells(Data(Cascade, level, 0, "cascade_attack_base_total_distance"));
        var s = Monk([Locus, Cascade], level, 1, 0, Still(200 + (int)far, 215));
        Use(s, 1, 3, x: 10);
        var o = Standing(s);
        Set(o, "Left", 1e9);
        o.GetType().GetField("<Cell>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(o, (PlayerAt(s, 3).X + (int)far, PlayerAt(s, 3).Y));
        var lost = Use(s, 3, 5.5, x: 30, skill: SkillAt(1), monsters: 1);
        Assert.Empty(s.StandingObjects);
        Assert.NotEmpty(lost);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void An_enemys_swing_damages_the_crystal(int level)
    {
        if (!Ready) return;
        var s = Monk([Locus], level, 1, 0, Attacker(204, 200));
        s.AllGlides = false;     // its clip takes him back, and the enemy would follow him away from the crystal
        s.Arrange("life", 0.02, "on");
        Use(s, 1, 2.2, x: 5);
        if (s.StandingObjects.Count == 0) return;         // broken at once
        double before = s.StandingObjects[0].Left;
        double least = before;
        for (double t = 2.2; t < 10; t += 0.02) { s.Tick(t); least = Math.Min(least, s.StandingObjects.Count == 0 ? 0 : s.StandingObjects[0].Left); }
        Assert.True(least < before);
    }

    [Theory]
    [InlineData(1, 1.5, 1.2)]
    [InlineData(20, 2.75, 1.1)]
    [InlineData(20, 4.5, 1)]
    public void Wind_Blasts_quality_hits_what_is_near_harder(int level, double metres, double more)
    {
        if (!Ready) return;
        int cells = (int)Math.Round(InstanceSessionPoe2.AreaCells(10) * metres);
        double Hit(int seed, int quality) => Use(Monk([Wind], level, seed, quality, Still(200 + cells, 200)), 1, 3, monsters: 1)[0].Life;
        Assert.InRange(Mean(k => Hit(k, 20)) / Mean(k => Hit(k, 0)), more * 0.96, more * 1.04);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wind_Blast_strikes_a_narrow_cone_in_front_of_the_player(int level)
    {
        if (!Ready) return;
        int length = (int)InstanceSessionPoe2.AreaCells(Data(Wind, level, 0, "active_skill_base_area_of_effect_radius"));
        // In front near and at its end; beyond it, beside it and behind the player.
        var s = Monk([Wind], level, 1, 0, Still(206, 200), Still(200 + length - 2, 205), Still(200 + length + 8, 200), Still(225, 216), Still(185, 200));
        Assert.Equal([0, 1], Use(s, 1, 3, x: 10, monsters: 5).Select(l => l.Monster).Distinct().Order());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Falling_Thunder_strikes_a_cone_in_front_of_the_player(int level)
    {
        if (!Ready) return;
        int length = (int)InstanceSessionPoe2.AreaCells(Data(Thunder, level, 0, "active_skill_base_area_of_effect_radius"));
        // It goes out from where the clip has carried him by the blow: the cell he stands on as the first monster is struck.
        var first = Monk([Thunder], level, 1, 0, Still(212, 200));
        int whole = first.MonsterLife(0), at = 0;
        Use(first, 1, 3, x: 10, each: t => at = at == 0 && first.MonsterLife(0) < whole ? first.PlayerCellAt(t).X : at);
        Assert.InRange(at, 200, 225);
        // In front near and at its end; beyond it, beside and behind the player.
        var s = Monk([Thunder], level, 1, 0, Still(212, 200), Still(at + length - 2, 204), Still(at + length + 8, 200), Still(204, 225), Still(182, 200));
        Assert.Equal([0, 1], Use(s, 1, 3, x: 10, monsters: 5).Select(l => l.Monster).Distinct().Order());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wave_of_Frost_goes_out_in_front_of_the_player_alone(int level)
    {
        if (!Ready) return;
        var s = Monk([Frost], level, 1, 0, Still(212, 200), Still(235, 203), Still(212, 222), Still(170, 200), Still(200, 225));
        var lost = Use(s, 1, 4, x: 10, monsters: 5);
        Assert.Equal([0, 1], lost.Select(l => l.Monster).Distinct().Order());
        Assert.True(lost.First(l => l.Monster == 0).At < lost.First(l => l.Monster == 1).At);
    }
}
