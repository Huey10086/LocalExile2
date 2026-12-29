using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Supports of what a skill puts down: Ice Crystals, objects with a number of uses, traps, and the ground of a landing.</summary>
public class ObjectSupportsPoe2Tests : SkillSurveyKitPoe2
{
    // The life of Frozen Locus' crystal, first and last gem level.
    [Theory]
    [InlineData("Glacier", 1, 2.0)]
    [InlineData("Glacier", 20, 2.0)]
    [InlineData("Icicle", 1, 0.5)]
    [InlineData("Icicle", 20, 0.5)]
    public void Ice_Crystals_have_more_or_less_life(string support, int level, double more)
    {
        if (!HitSupports) return;
        double Of(string? with)
        {
            var s = Armed("Frozen Locus", with, Many, gemLevel: level);
            Strike(s, 1, 3);
            return Assert.Single(s.StandingObjects).Left;
        }
        double plain = Of(null);
        Assert.Equal(GemNamed("Frozen Locus").At(level)!.Combat!.Sets![0].Stats!["frost_wall_maximum_life"], plain);
        Assert.Equal((int)(plain * more + 0.5), Of(support));
        SupportProof.Of(support, $"support_{support.ToLowerInvariant()}_ice_crystal_maximum_life_+%_final");
    }

    // The same for each of Frost Wall's crystals.
    [Theory]
    [InlineData("Glacier", 1, 2.0)]
    [InlineData("Glacier", 20, 2.0)]
    [InlineData("Icicle", 1, 0.5)]
    [InlineData("Icicle", 20, 0.5)]
    public void Frost_Walls_crystals_have_more_or_less_life(string support, int level, double more)
    {
        if (!HitSupports) return;
        double[] Of(string? with)
        {
            var s = Armed("Frost Wall", with, Many, gemLevel: level);
            Strike(s, 1, 3);
            return [.. s.FrostWallCrystals.Select(o => o.Left)];
        }
        double plain = GemNamed("Frost Wall").At(level)!.Combat!.Sets![0].Stats!["frost_wall_maximum_life"];
        double[] without = Of(null), with = Of(support);
        Assert.NotEmpty(without);
        Assert.Equal(without.Length, with.Length);
        Assert.All(without, left => Assert.Equal(plain, left));
        Assert.All(with, left => Assert.Equal((int)(plain * more + 0.5), left));
    }

    // "Ice Crystals have {0}% increased or reduced maximum Life" of the passives Ice Walls and Shattered Crystal.
    [Theory]
    [InlineData(200, 3.0)]
    [InlineData(-60, 0.4)]
    public void Ice_Crystals_life_follows_the_players_increase(int increase, double more)
    {
        if (!HitSupports) return;
        double Of(int value)
        {
            var s = Armed("Frozen Locus", null, Many, gemLevel: 20);
            s.BonusPlayerStats["ice_crystal_maximum_life_+%"] = value;
            Strike(s, 1, 3);
            return Assert.Single(s.StandingObjects).Left;
        }
        Assert.Equal((int)(Of(0) * more + 0.5), Of(increase));
    }

    [Theory]
    [InlineData("Durability I", 2)]
    [InlineData("Durability II", 3)]
    public void Durability_lets_objects_be_hit_more_often(string support, int more)
    {
        if (!HitSupports) return;
        int Tornado(string? with)
        {
            var s = Armed("Tornado Shot", with, Many);
            Strike(s, 1, 3);
            return Assert.Single(s.Tornados).HitsLeft;
        }
        int Rod(string? with)
        {
            var s = Armed("Lightning Rod", with, Many);
            Strike(s, 1, 2.5);
            return s.LightningRods.Max(r => r.ChainsLeft);
        }
        Assert.Equal(Tornado(null) + more, Tornado(support));
        Assert.Equal(Rod(null) + more, Rod(support));
        SupportProof.Of(support, "support_number_of_additional_uses_before_expiry");
    }

    // Where Leap Slam lands: 22 units for 8 s, with the skill's own area and duration.
    [Theory]
    [InlineData(null, 0, 0)]
    [InlineData("Holy Descent", 0, 0)]
    [InlineData("Holy Descent", 44, 50)]
    public void Holy_Descent_consecrates_the_ground_at_the_landing(string? support, int area, int duration)
    {
        if (!HitSupports) return;
        var s = Equipped("Leap Slam", support, [], Still(205, 200, Many));
        s.GroundEffectsEnabled = true;
        s.BonusPlayerStats["base_skill_area_of_effect_+%"] = area;
        s.BonusPlayerStats["skill_effect_duration_+%"] = duration;
        s.Tick(0.5);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 5, 0), 1);
        s.Handle(Release, 1.02);
        double landed = 0;
        for (double t = 1.03; t < 4; t += Frame)
        {
            s.Tick(t);
            if (landed == 0 && s.GroundEffectsNow.Any(g => g.Type == "Consecration")) landed = t;
        }
        if (support is null) { Assert.Empty(s.GroundEffectsNow); return; }
        var ground = Assert.Single(s.GroundEffectsNow, g => g.Type == "Consecration");
        // To a whole unit, as the client rounds it: 22 and 26.4.
        Assert.Equal(InstanceSessionPoe2.AreaCells(area == 0 ? 22 : 26), ground.RadiusCells, 6);
        Assert.InRange(ground.Ends - landed, 8 * (1 + duration / 100.0) - 0.05, 8 * (1 + duration / 100.0) + 0.05);
        // 5 % of maximum life a second for the player in it, as far as its edge, and until it ends.
        int maximum = Maximum(s, "_maximumLife");
        double at = 4;
        int Gained(double cells, double from)
        {
            for (; at < from; at += Frame) s.Tick(at);
            PutPlayer(s, (int)ground.Centre.X + (int)cells, (int)ground.Centre.Y, at);
            for (double settled = at + 0.5; at < settled; at += Frame) s.Tick(at);
            s.SetPools(life: maximum / 4);
            int before = s.PlayerLife;
            for (double end = at + 1; at < end; at += Frame) s.Tick(at);
            return s.PlayerLife - before;
        }
        double edge = ground.RadiusCells;
        Assert.InRange(Gained(0, at), maximum * 0.05 - 3, maximum * 0.05 + 3);
        Assert.Equal(0, Gained(edge + 2, at));
        Assert.InRange(Gained(edge - 1, at), maximum * 0.05 - 3, maximum * 0.05 + 3);
        Assert.Contains(s.GroundEffectsNow, g => g.Type == "Consecration");
        Assert.Equal(0, Gained(0, ground.Ends));
        Assert.Empty(s.GroundEffectsNow);
        SupportProof.Of(support, "support_holy_descent_consecrated_ground_on_landing", "support_holy_descent_consecrated_ground_base_duration_ms", "support_holy_descent_consecrated_ground_on_landing_radius");
    }

    // "Curses have 50% reduced effect on them": of one put on there, and of one that is on the player when it steps on or off.
    [Fact]
    public void Consecrated_ground_halves_the_curses_on_the_player()
    {
        if (!HitSupports) return;
        var s = Equipped("Leap Slam", null, [], Still(260, 200, Many));
        s.GroundEffectsEnabled = true;
        double t = 0.5;
        int Weaker(double seconds = 0.5)
        {
            for (double end = t + seconds; t < end; t += Frame) s.Tick(t);
            return (int)SkillsEastWorldPoe2.Call(s, "PlayerDebuffStat", "damage_+%_final_from_enfeeble")!;
        }
        Weaker();
        s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 20, [("damage_+%_final_from_enfeeble", -21)], t).ToList();
        Assert.Equal(-21, Weaker());
        var cell = s.Walk.Cell(t);
        s.LayGround(new("Consecration", 0, (cell.X, cell.Y), 10, 3, Hostile: false), t);
        Assert.Equal(-10, Weaker());
        s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 20, [("damage_+%_final_from_enfeeble", -40)], t).ToList();
        Assert.Equal(-20, Weaker());
        // The ground ends, the curse stays with what is left of its time.
        Assert.Equal(-40, Weaker(3));
        Assert.Equal(-40, Weaker(14));
        Assert.Equal(0, Weaker(4));
    }

    // The ground around the player while it stands: Gifts from Above's flag gives 14 units, the radius stat what it says; two grounds are one.
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 14)]
    [InlineData(1, 25, 25)]
    [InlineData(0, 25, 25)]
    public void Consecrated_ground_lies_around_the_player_that_stands(int flag, int radius, int units)
    {
        if (!HitSupports || !Poe2PassiveStats.Enabled) return;
        var s = Equipped("Leap Slam", null, [], Still(260, 200, Many));
        s.GroundEffectsEnabled = true;
        if (flag != 0) s.BonusPlayerStats["gifts_from_above_consecrated_ground_while_stationary"] = flag;
        if (radius != 0) s.BonusPlayerStats["consecrated_ground_while_stationary_radius"] = radius;
        double t = 0.5;
        void Until(double end) { for (; t < end; t += Frame) s.Tick(t); }
        Until(1.5);
        var cell = s.Walk.Cell(t);
        bool On(double cells) => (bool)SkillsEastWorldPoe2.Call(s, "OnConsecratedGround", (cell.X + (int)cells, cell.Y), t)!;
        Assert.Equal(units > 0, On(0));
        Assert.Equal(units > 0, On(InstanceSessionPoe2.AreaCells(units) - 1));
        Assert.False(On(InstanceSessionPoe2.AreaCells(units) + 2));
        int maximum = Maximum(s, "_maximumLife");
        int Gained()
        {
            s.SetPools(life: maximum / 4);
            int before = s.PlayerLife;
            Until(t + 1);
            return s.PlayerLife - before;
        }
        double each = units > 0 ? maximum * 0.05 : 0;
        Assert.InRange(Gained(), each - 3, each + 3);
        s.LayGround(new("Consecration", 0, (cell.X, cell.Y), 10, 30, Hostile: false), t);
        Until(t + 0.5);
        Assert.InRange(Gained(), maximum * 0.05 - 3, maximum * 0.05 + 3);
    }

    // A Freezing Trap beside a monster, then Thunderous Leap on it (a Detonator) or a slam that is none.
    [Fact]
    public void Calculated_Traps_wait_for_a_detonator()
    {
        if (!HitSupports) return;
        (int Lying, int After) Of(string? support, string second)
        {
            var s = Equipped("Freezing Trap", support, [second], Still(215, 200, Many));
            s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1");
            s.Arrange("mana", 0.01, "off");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 13, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 4; t += Frame) s.Tick(t);
            int lying = s.Traps.Count;
            s.Arrange("wear", 4, HeldFor(GemNamed(second))!);
            s.Arrange("mana", 4, "on");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 13, 0), 4.5);
            s.Handle(Release, 4.52);
            for (double t = 4.53; t < 8; t += Frame) s.Tick(t);
            return (lying, s.Traps.Count);
        }
        Assert.Equal((0, 0), Of(null, "Thunderous Leap"));
        Assert.Equal((1, 0), Of("Calculated Traps", "Thunderous Leap"));
        Assert.Equal((1, 1), Of("Calculated Traps", "Leap Slam"));
        SupportProof.Of("Calculated Traps", "support_planned_trap_cannot_be_triggered_by_enemies", "hazard_can_be_detonated_by_detonator_skills");
    }

    // Fireball's burst round the monster it strikes: the first use and the one after six seconds are boosted, the one between is not.
    [Theory]
    [InlineData(20)]
    [InlineData(1)]
    public void Ancestral_Inferno_boosts_a_fire_spell_every_six_seconds(int level)
    {
        if (!HitSupports) return;
        List<double> Of(string? support)
        {
            var s = Armed("Fireball", support, Many, gemLevel: level);
            var dealt = new List<double>();
            foreach (double at in new[] { 1.0, 4.0, 7.1 })
            {
                double before = s.MonsterLife(0);
                Strike(s, at, at + 2.5);
                dealt.Add(before - s.MonsterLife(0));
            }
            return dealt;
        }
        var plain = Of(null);
        var with = Of("Ancestral Inferno");
        Assert.All(plain, d => Assert.True(d > 0));
        Assert.Equal(1.3, with[0] / plain[0], level == 1 ? 1 : 2);
        Assert.Equal(1, with[1] / plain[1], 3);
        Assert.Equal(1.3, with[2] / plain[2], level == 1 ? 1 : 2);
    }

    // The farthest cell Fireball's burst reaches beside the monster it strikes.
    [Fact]
    public void Ancestral_Inferno_widens_the_area_by_25_percent()
    {
        if (!HitSupports) return;
        bool Reaches(string? support, double cells)
        {
            var s = Armed("Fireball", support, Many, others: [(205, 200 + (int)cells)]);
            double before = s.MonsterLife(1);
            Strike(s, 1, 3.5);
            return s.MonsterLife(1) < before;
        }
        int Reach(string? support) => Enumerable.Range(4, 60).TakeWhile(c => Reaches(support, c)).DefaultIfEmpty(3).Last();
        int plain = Reach(null), wide = Reach("Ancestral Inferno");
        double radius = InstanceSessionPoe2.AreaCells(GemNamed("Fireball").At(20)!.Combat!.Stat("active_skill_base_area_of_effect_radius"));
        Assert.InRange(wide - plain, (int)(radius * (Math.Sqrt(1.25) - 1)), (int)(radius * (Math.Sqrt(1.25) - 1)) + 1);
        SupportProof.Of("Ancestral Inferno", "support_infernal_ancestors_spells_have_ancestral_boost_when_cast_interval_ms");
    }
}
