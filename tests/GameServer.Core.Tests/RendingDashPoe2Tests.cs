using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rending Dash (InstanceSessionPoe2.RendingDash.cs, build 27491293): its way, whom it hits and what a hit does.</summary>
[Trait("Confirms", Dash)]
public class RendingDashPoe2Tests
{
    const string Dash = "RendingDashPlayer";

    static InstanceSessionPoe2 Duelist(int level, params Poe2Monster[] monsters) => Fight(Dash, level, 0, monsters);

    static void Near(double expected, double actual, double part = 0.01) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // forward_placement 17; minimum_dash_distance 25; a target is found by itself near the aimed place, aim_assist 25; else
    // no_target_dash_distance 40; base_melee_dash_range 90 less the 17 is the furthest target.
    [Theory]
    [InlineData(1, 30, 0, true, 47)]
    [InlineData(20, 30, 0, true, 47)]
    [InlineData(1, 3, 0, true, 42)]
    [InlineData(1, 73, 0, true, 90)]
    [InlineData(20, 73, 0, true, 90)]
    [InlineData(1, 75, 0, true, 40)]
    [InlineData(1, 30, 24, false, 55.4)]
    [InlineData(1, 30, 60, false, 40)]
    [InlineData(20, 30, 60, false, 40)]
    public void It_passes_its_target_by_17_cells(int level, int x, int y, bool named, double cells)
    {
        if (!Ready) return;
        var s = Duelist(level, Still(200 + x, 200 + y));
        Hits(s, 1, 3, 1, aim: named ? null : (30, 0), target: named ? 0 : null);
        var end = s.PlayerCellAt(3);
        Assert.InRange(Math.Sqrt(Math.Pow(end.X - 200, 2) + Math.Pow(end.Y - 200, 2)), cells - 1.5, cells + 1.5);
    }

    // active_skill_base_area_of_effect_radius 12, eleven cells to each side and past the end.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_hits_each_enemy_on_its_way_once(int level)
    {
        if (!Ready) return;
        var s = Duelist(level, Still(230, 200), Still(215, 211), Still(215, 213), Still(256, 200), Still(260, 200));
        var hits = Hits(s, 1, 4, 5, target: 0);
        Assert.Equal([0, 1, 3], hits.Select(h => h.Monster).Order());
        double use = s.LastPlayerAction!.Value.Seconds;
        Assert.True(hits.First(h => h.Monster == 1).At < hits.First(h => h.Monster == 3).At);
        Assert.InRange(hits.Max(h => h.At) - hits.Min(h => h.At), 0.03, 0.2 * use);        // dash_start 304 to dash_end 449 of 833 ms
    }

    // active_skill_consume_wind_blade_with_magnitude_+%_final_on_hit. The blades would wait for two seconds.
    [Theory]
    [InlineData(1, 300)]
    [InlineData(20, 375)]
    public void It_sets_off_the_Wind_Blades_as_though_they_stored_more(int level, int more)
    {
        if (!Ready) return;
        double Loses(bool blades)
        {
            var s = Duelist(level, Still(230, 200));
            if (blades) WornStats.Call(s, "InflictWindBlades", 0, 10_000.0, Slot(), new SkillModifiers(), 0.9, 3);
            Assert.Equal(blades ? 3 : 0, s.MonsterWindBlades(0).Count);
            double lost = Hits(s, 1, 2.8, 1, target: 0).Sum(h => h.Life);
            Assert.Empty(s.MonsterWindBlades(0));       // and leaves none itself: cannot_apply_wind_blade
            return lost;
        }
        Near(3 * 2_000 * (1 + more / 100.0), Loses(true) - Loses(false));
    }

    // sword_dash_consume_%_of_blood_loss 100, sword_dash_%_consumed_blood_loss_to_deal_as_life_loss, and 10 % of its maximum life a second.
    [Theory]
    [InlineData(1, 0.35)]
    [InlineData(20, 0.50)]
    public void It_consumes_Blood_Loss_and_the_enemy_loses_life_for_it(int level, double share)
    {
        if (!Ready) return;
        const int Blood = 20_000_000;
        var s = Duelist(level, Still(230, 200));
        ((int[])WornStats.Get(s, "_monsterLife")!)[0] -= Blood;
        ((Dictionary<int, double>)WornStats.Get(s, "_bloodLoss")!)[0] = Blood;
        var hits = Hits(s, 1, 5, 1, target: 0);
        Assert.Equal(0, s.MonsterBloodLoss(0));
        Near(Blood * share, hits.Skip(1).Sum(h => h.Life));
        Near(Blood * share / (Life * 0.10), hits[^1].At - hits[0].At, 0.4);
        Assert.All(hits.Skip(1), h => Assert.True(h.Life <= Life * 0.10 * InstanceSessionPoe2.DotTickSeconds + 1));
    }

    // skill_grant_X_frenzy_charges_against_…: 1, 2 and 3. slice_delay_ms 550.
    [Theory]
    [InlineData(1, MonsterRarity.Normal, 1)]
    [InlineData(20, MonsterRarity.Normal, 1)]
    [InlineData(1, MonsterRarity.Magic, 1)]
    [InlineData(1, MonsterRarity.Rare, 2)]
    [InlineData(20, MonsterRarity.Rare, 2)]
    [InlineData(1, MonsterRarity.Unique, 3)]
    [InlineData(20, MonsterRarity.Unique, 3)]
    public void A_kill_grants_Frenzy_Charges_by_rarity_and_is_sliced(int level, MonsterRarity rarity, int charges)
    {
        if (!Ready) return;
        var s = Duelist(level, Still(230, 200, 100, rarity));
        double killed = Assert.Single(Hits(s, 1, 2, 1, target: 0)).At;
        Assert.Equal(charges, s.Charges(ChargeTypePoe2.Frenzy, 2));
        var again = Duelist(level, Still(230, 200, 100, rarity));
        var corpses = (HashSet<int>)WornStats.Get(again, "_usedCorpses")!;
        Hits(again, 1, killed + 0.5, 1, target: 0);
        Assert.Empty(corpses);
        Hits(again, killed + 0.5, killed + 0.65, 1);
        Assert.Equal(rarity == MonsterRarity.Unique ? 0 : 1, corpses.Count);        // a unique's corpse is none to use
    }

    // kill_enemy_on_hit_if_under_10%_life is Culling Strike, whatever its name says; its share of life goes by the rarity
    // (KeywordPopups CullingStrike: 35, 20, 10 and 5 %).
    [Theory]
    [InlineData(1, MonsterRarity.Normal, 0.35)]
    [InlineData(20, MonsterRarity.Normal, 0.35)]
    [InlineData(1, MonsterRarity.Magic, 0.20)]
    [InlineData(1, MonsterRarity.Rare, 0.10)]
    [InlineData(20, MonsterRarity.Rare, 0.10)]
    [InlineData(1, MonsterRarity.Unique, 0.05)]
    public void An_enemy_with_little_life_left_is_Culled(int level, MonsterRarity rarity, double threshold)
    {
        if (!Ready) return;
        int Left(double part)
        {
            var s = Duelist(level, Still(230, 200, Life, rarity));
            ((int[])WornStats.Get(s, "_monsterLife")!)[0] = (int)(Life * part);
            Hits(s, 1, 3, 1, target: 0);
            return s.MonsterLife(0);
        }
        Assert.Equal(0, Left(threshold - 0.01));
        Assert.InRange(Left(threshold + 0.01), 1, (int)(Life * (threshold + 0.01)) - 1);     // hit, and alive
    }
}
