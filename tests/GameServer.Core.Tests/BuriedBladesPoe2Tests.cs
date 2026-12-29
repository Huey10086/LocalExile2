using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Earthrend and Buried Blade (InstanceSessionPoe2.BuriedBlades.cs) with the real game data, at the first and last level.</summary>
public class BuriedBladesPoe2Tests
{
    static InstanceSessionPoe2 Duelist(string effect, int level, Poe2Monster[] monsters, params string[] others) =>
        Fight(effect, level, monsters, CharacterClass.Duelist, null, others);

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Earthrends_fissure_runs_sixty_cells_and_hits_what_is_on_its_line(int level)
    {
        if (!Ready) return;
        // On the line near and far, beside it, and past its end.
        var s = Duelist("EarthrendPlayer", level, [Still(215, 200), Still(250, 203), Still(230, 215), Still(280, 200)]);
        Use(s, 1, 4, 20);
        Assert.True(Lost(s, 0) > 0);
        Assert.True(Lost(s, 1) > 0);
        Assert.Equal(0, Lost(s, 2));
        Assert.Equal(0, Lost(s, 3));
        Assert.Equal([(260, 200)], s.BuriedBlades);
    }

    // Its class's maximum distance is 120 cells (0x1415ddf90): the client tears the ground open from there and walks up to nobody nearer.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Earthrend_is_used_from_where_he_stands_and_not_walked_up_with(int level)
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", level, [Still(250, 200)]);
        s.PlayerClientReach = true;
        var there = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), there.X, there.Y), 1);
        s.Handle(Release, 1.02);
        for (double t = 1.03; t < 4; t += 0.02) s.Tick(t);
        Assert.InRange(s.PlayerCellAt(4).X, 198, 202);
        Assert.True(Lost(s, 0) > 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Earthrends_fissure_branches_to_one_side_and_the_branch_leaves_no_blade(int chance)
    {
        if (!Ready) return;
        var fan = new[] { 1, -1 }.SelectMany(side => new[] { 40, 50, 60, 70, 80 }.Select(a =>
            Still((int)Math.Round(230 + 25 * Math.Cos(a * Math.PI / 180)), 200 + side * (int)Math.Round(25 * Math.Sin(a * Math.PI / 180))))).ToArray();
        var s = Duelist("EarthrendPlayer", 20, fan);
        s.BonusPlayerStats["surpassing_chance_%_for_fissures_to_branch"] = chance;
        Use(s, 1, 4, 20);
        Assert.Equal(chance / 100, new[] { 0, 5 }.Count(first => Enumerable.Range(first, 5).Any(i => Lost(s, i) > 0)));
        Assert.Equal([(260, 200)], s.BuriedBlades);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_far_end_is_hit_half_a_second_after_the_near_one(int level)
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", level, [Still(204, 200), Still(256, 200)]);
        double[] at = [0, 0];
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1);
        for (double t = 1; t < 4; t += 1 / 120.0)
        {
            s.Tick(t);
            for (int i = 0; i < 2; i++) if (at[i] == 0 && Lost(s, i) > 0) at[i] = t;
        }
        Assert.InRange(at[1] - at[0], 0.3, 0.5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_blade_hurts_what_is_round_it_and_stands_eight_seconds(int level)
    {
        if (!Ready) return;
        // Out of the fissure's reach (5 cells and the body), in the blade's.
        var s = Duelist("EarthrendPlayer", level, [Still(260, 208)]);
        Use(s, 1, 3.5, 20);
        Assert.Single(s.BuriedBlades);
        Assert.True(Lost(s, 0) > 0);
        Run(s, 3.5, 9);
        Assert.Single(s.BuriedBlades);
        Run(s, 9, 10.5);
        Assert.Empty(s.BuriedBlades);
    }

    [Fact]
    public void A_blade_waits_while_the_client_is_paused()
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", 1, [Still(260, 208)]);
        Use(s, 1, 3.5, 20);
        double lost = Lost(s, 0);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 3.5);
        Run(s, 3.5, 23.5);
        Assert.Equal(lost, Lost(s, 0));
        HeldSkillsPoe2TestsLockout.Pause(s, false, 23.5);
        Run(s, 23.5, 29);
        Assert.Single(s.BuriedBlades);
        Run(s, 29, 30.5);
        Assert.Empty(s.BuriedBlades);
    }

    [Fact]
    public void Ten_blades_stand_at_most()
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", 20, []);
        s.BonusPlayerStats["attack_speed_+%"] = 300;
        int most = 0;
        for (int k = 0; k < 24; k++)
        {
            Use(s, 1 + 0.3 * k, 1 + 0.3 * (k + 1), 20, 5 * (k % 5));
            most = Math.Max(most, s.BuriedBlades.Count);
        }
        Assert.Equal(12, most);
    }

    // Charged Slash hits the blade: it is charged for 4 s and strikes the three nearest enemies every 0.8 s.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_charged_blade_fires_at_three_enemies_for_four_seconds(int level)
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", level, [Still(258, 220), Still(262, 220), Still(255, 222), Still(265, 224)], "ChargedSlashPlayer");
        Use(s, 1, 3, 20);
        Assert.Equal([0.0, 0, 0, 0], Enumerable.Range(0, 4).Select(i => Lost(s, i)));
        s.Arrange("tp", 3, "255", "200");
        Use(s, 3.1, 4.4, 5, slot: 1);
        Assert.Equal(1, s.ChargedBlades(4.4));
        Run(s, 4.4, 7.4);
        Assert.Equal(3, Enumerable.Range(0, 4).Count(i => Lost(s, i) > 0));
        Assert.Equal(0, Lost(s, 3));
        Run(s, 7.4, 8.6);
        Assert.Equal(0, s.ChargedBlades(8.6));
    }

    // The blade stands beside the way to the enemy, further than 2 cells from both: the swing passes over it.
    [Fact]
    public void A_swing_at_an_enemy_charges_the_blade_it_sweeps_over()
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", 20, [Still(260, 206)], "ChargedSlashPlayer");
        Use(s, 1, 3, 20);
        var blade = Assert.Single(s.BuriedBlades);
        s.Arrange("tp", 3, "250", "200");
        Assert.True(Math.Abs(blade.X - 250) > 3 && Math.Abs(blade.Y - 206) > 3, $"the blade at {blade}");
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 260, 206), 3.1);
        Run(s, 3.1, 4.4);
        var (x, y) = s.Walk.Cell(4.4);
        Assert.True(Math.Abs(blade.X - x) + Math.Abs(blade.Y - y) > 3, $"she stands at {x},{y}");
        Assert.Equal(1, s.ChargedBlades(4.4));
    }

    // A skill without a blow of its own.
    [Fact]
    public void A_cry_for_a_shield_is_not_used_without_one()
    {
        if (!Ready) return;
        int Uses(params string[]? wear) =>
            Fight("FortifyingCryPlayer", 20, [Still(210, 200)], CharacterClass.Duelist, wear).Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1).Count;
        Assert.Equal(0, Uses("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace13"));
        Assert.NotEqual(0, Uses(null));      // the world gives her a shield
    }

    [Fact]
    public void An_uncharged_blade_and_a_plain_hit_fire_nothing()
    {
        if (!Ready) return;
        var s = Duelist("EarthrendPlayer", 1, [Still(258, 220)]);
        Use(s, 1, 8, 20);
        Assert.Equal(0, s.ChargedBlades(8));
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    public void A_wall_ends_the_fissure() =>
        Assert.Equal((229, 200), BuriedBladesPoe2.FissureEnd((200, 200), (10, 0), 60, (x, _) => x < 230));

    // Where the fissures of one use end, by their blades (one each), after the client's rules (0x141c24820, 0x141c248b0).
    static List<(int X, int Y)> Ends(params (string Stat, int Value)[] stats)
    {
        var s = Duelist("EarthrendPlayer", 20, [Still(400, 200)]);
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.BonusPlayerStats["base_number_of_blade_pillars_allowed"] = 10;
        Use(s, 1, 3.5, 20);
        return [.. s.BuriedBlades];
    }

    [Theory]
    [InlineData("skill_additional_fissure_chance_%", 100, 2)]
    [InlineData("skill_additional_fissure_chance_%", 300, 2)]                    // 100 % at most
    [InlineData("surpassing_chance_%_to_create_an_additional_fissure", 100, 2)]
    [InlineData("surpassing_chance_%_to_create_an_additional_fissure", 300, 4)]
    public void A_chance_for_an_additional_fissure_opens_more_thirty_degrees_apart(string stat, int chance, int fissures)
    {
        if (!Ready) return;
        Assert.Single(Ends());
        var ends = Ends((stat, chance));
        Assert.Equal(fissures, ends.Count);
        var degrees = ends.Select(e => (int)Math.Round(Math.Atan2(e.Y - 200, e.X - 200) * 180 / Math.PI)).Order().ToList();
        int[] all = [0, 30, -30, 60];
        Assert.All(all.Take(fissures).Order().Zip(degrees), p => Assert.InRange(p.Second, p.First - 2, p.First + 2));
    }

    [Fact]
    public void The_clients_record_carries_the_chances_of_a_skill_that_makes_fissures()
    {
        if (!Ready) return;
        IReadOnlyList<(uint, int)> Sent(string gem) => InstanceGemsPoe2.Skill(PresetWorldPoe2.Gems.Gems.First(g => g.Effect?.Id == gem), 1, 0, null,
            playerStats: new Dictionary<string, int> { ["skill_additional_fissure_chance_%"] = 30, ["surpassing_chance_%_to_create_an_additional_fissure"] = 40 })?.SkillStats ?? [];
        var fissures = Sent("EarthrendPlayer");
        Assert.Contains((InstanceGemsPoe2.FissureChanceStat, 30), fissures);
        Assert.Contains((InstanceGemsPoe2.SurpassingFissuresStat, 40), fissures);
        Assert.DoesNotContain(Sent("FireballPlayer"), s => s.Item1 == InstanceGemsPoe2.FissureChanceStat || s.Item1 == InstanceGemsPoe2.SurpassingFissuresStat);
    }

    [Fact]
    public void A_part_of_the_chance_opens_it_that_often_and_both_chances_add()
    {
        if (!Ready) return;
        double Mean(int skill, int surpassing) => Enumerable.Range(1, 2000).Average(k => InstanceSessionPoe2.FissureCount(
            s => s == "skill_additional_fissure_chance_%" ? skill : 0, new SkillModifiers { Stats = { ["surpassing_chance_%_to_create_an_additional_fissure"] = surpassing } }, (uint)k, 7)) - 1;
        Assert.InRange(Mean(30, 0), 0.26, 0.34);
        Assert.InRange(Mean(30, 40), 0.66, 0.74);
        Assert.InRange(Mean(90, 60), 1.46, 1.54);
    }
}
