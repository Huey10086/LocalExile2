using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Blood Hunt (InstanceSessionPoe2.BloodHunt.cs) and Wind Serpent's Fury (InstanceSessionPoe2.WindSerpents.cs) at their first and last level.</summary>
public class SkillsEastBloodHuntPoe2Tests
{
    const string Hunt = "BloodHuntPlayer", Fury = "WindSerpentsFuryPlayer";
    const string PerBlood = "blood_hunt_X_blood_loss_consumed_for_skill_area_of_effect_+%_final", More = "blood_hunt_skill_area_of_effect_+%_final_per_X_blood_loss_consumed_up_to_500%";

    static void Bleed(InstanceSessionPoe2 s, int i, double blood) => ((Dictionary<int, double>)Field(s, "_bloodLoss")!)[i] = blood;

    static InstanceSessionPoe2 Fight(string skill, int level, int seed, params (int X, int Y)[] at) => InFight(skill, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Blood_Loss_bursts_from_the_enemy_struck_wider_for_more_of_it_and_takes_a_quarter_of_it(int level)
    {
        if (!Ready) return;
        int each = Data(Hunt, level, 1, PerBlood);
        double plain = InstanceSessionPoe2.AreaCells(Data(Hunt, level, 1, "active_skill_base_area_of_effect_radius"));
        double Wide(double more) => plain * Math.Sqrt(1 + more / 100);
        Assert.Equal(10, Data(Hunt, level, 1, More));
        // What stands beyond the plain burst, within the one of 200 % more, and beyond the largest.
        (int, int)[] at = [(210, 200), (210, 200 + (int)plain - 2), (210, 200 + (int)Wide(200) - 1), (210, 200 + (int)Wide(500) + 8)];
        int[] Reached(double blood)
        {
            var s = Fight(Hunt, level, 1, at);
            if (blood > 0) Bleed(s, 0, blood);
            Call(s, "SpellAddDot", 0, "bleeding", 0.001, 60.0, 0.9);
            var lost = Use(s, 1, 2.5, target: 0, monsters: 4);
            Assert.Equal(blood > 0 ? 0 : 1, ((System.Collections.IList)Field(s, "_spellDots")!).Cast<object>().Count(d => (string)d.GetType().GetField("Key")!.GetValue(d)! == "bleeding"));
            if (blood > 0) Assert.InRange(s.MonsterBloodLoss(0), 0, 1);
            return [.. lost.Where(l => l.Life > 0).Select(l => l.Monster).Distinct().Order()];
        }
        Assert.Equal([0], Reached(0));
        Assert.Equal([0, 1], Reached(each));
        Assert.Equal([0, 1, 2], Reached(each * 20));
        Assert.Equal([0, 1, 2], Reached(each * 5000));

        // Its damage, and a quarter of the Blood Loss as lost Life on top.
        double Near(double blood, int seed)
        {
            var s = Fight(Hunt, level, seed, at);
            Bleed(s, 0, blood);
            return Use(s, 1, 2.5, target: 0, monsters: 2).Where(l => l.Monster == 1).Sum(l => l.Life);
        }
        double hit = Mean(k => Near(1, k)), much = hit * 8;
        Assert.InRange(Mean(k => Near(much, k)) - hit, much * Data(Hunt, level, 1, "blood_hunt_explosion_%_blood_loss_to_deal_as_life_loss") / 100.0 * 0.93, much * Data(Hunt, level, 1, "blood_hunt_explosion_%_blood_loss_to_deal_as_life_loss") / 100.0 * 1.07);
    }

    // Strike True: the bleeding of a stab, after a Blood Hunt that consumed a bleeding, within the four seconds of "Recently". Blood Hunt
    // itself has cannot_cause_bleeding in the client's data.
    [Theory]
    [InlineData(true, 3, 1.25)]
    [InlineData(false, 3, 1)]
    [InlineData(true, 7, 1)]
    public void Bleeding_consumed_recently_raises_the_magnitude_of_the_next(bool consumed, double second, double more)
    {
        if (!Ready) return;
        double Bleeds(int value)
        {
            var s = InFight([Hunt, "MeleeSpearPlayer"], 1, 1, Still(210, 200));
            s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 10_000;
            s.BonusPlayerStats["bleeding_magnitude_+%_if_consumed_bleeding_recently"] = value;
            if (consumed) Bleed(s, 0, 1_000_000);
            Call(s, "SpellAddDot", 0, "bleeding", 0.001, 60.0, 0.9);
            Use(s, 1, second, target: 0, monsters: 1);
            ((System.Collections.IList)Field(s, "_spellDots")!).Clear();
            ((Dictionary<int, double>)Field(s, "_bloodLoss")!).Clear();
            Use(s, second, second + 1.5, target: 0, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1));
            return s.MonsterDots(0).Where(d => d.Key == "bleeding").Max(d => d.PerSecond);
        }
        Assert.Equal(more, Bleeds(25) / Bleeds(0), 0.005);
    }

    [Fact]
    public void Blood_Hunts_hit_and_burst_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Hunt, 0, (level, k) => Use(Fight(Hunt, level, k, (210, 200)), 1, 2.5, target: 0, monsters: 1)[0].Life);
        DealsItsShare(Hunt, 1, (level, k) =>
        {
            var s = Fight(Hunt, level, k, (210, 200), (210, 205));
            Bleed(s, 0, 1);
            return Use(s, 1, 2.5, target: 0, monsters: 2).First(l => l.Monster == 1).Life;
        });
    }

    static InstanceSessionPoe2 Furious(int level, int seed, int charges, params Poe2Monster[] monsters)
    {
        var s = InFight(Fury, level, seed, monsters);
        s.AllGlides = false;     // the way pushed is measured: carried up to the enemy, he would stand in its way
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.9);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_thrust_needs_a_Frenzy_Charge_and_a_serpent_follows_for_each(int level)
    {
        if (!Ready) return;
        double length = InstanceSessionPoe2.AreaCells(Data(Fury, level, 0, "active_skill_base_area_of_effect_radius")), wide = InstanceSessionPoe2.AreaCells(Data(Fury, level, 0, "active_skill_base_secondary_area_of_effect_radius"));
        // In its way near and far, beside it, beyond it.
        Poe2Monster[] all = [Still(230, 200), Still(200 + (int)length - 3, 200), Still(250, 200 + (int)(wide / 2) + 9), Still(200 + (int)length + 10, 200)];
        Assert.Empty(Use(Furious(level, 1, 0, all), 1, 5, x: 30, monsters: 4));
        foreach (int charges in new[] { 1, 3 })
        {
            var s = Furious(level, 1, charges, all);
            var lost = Use(s, 1, 6, x: 30, monsters: 4);
            Assert.Equal([0, 1], lost.Select(l => l.Monster).Distinct().Order());
            Assert.Equal(1 + charges, lost.Count(l => l.Monster == 0));
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 5));
        }
        double thrust = Mean(k => Use(Furious(level, k, 1, all), 1, 6, x: 30, monsters: 1)[0].Life), serpent = Mean(k => Use(Furious(level, k, 1, all), 1, 6, x: 30, monsters: 1)[1].Life);
        double share = Share(Fury, level, 1) / Share(Fury, level, 0);
        Assert.InRange(serpent / thrust, share * 0.93, share * 1.07);
    }

    [Fact]
    public void The_thrust_knocks_far_back_a_unique_enemy_three_times_as_far_and_a_serpent_less_far()
    {
        if (!Ready) return;
        int Moved(MonsterRarity rarity, double until)
        {
            var s = Furious(1, 1, 1, Still(220, 200, rarity: rarity));
            double struck = 0;
            var lives = (int)s.MonsterLife(0);
            Use(s, 1, 6, x: 30, each: t => { if (struck == 0 && (int)s.MonsterLife(0) != lives) struck = t; });
            Assert.True(struck > 0);
            var again = Furious(1, 1, 1, Still(220, 200, rarity: rarity));
            Use(again, 1, struck + until, x: 30);
            return again.MonsterCell(0, struck + until).X - 220;
        }
        double thrust = Poe2Knockback.Cells(0, cells: Data(Fury, 1, 0, "base_knockback_distance") / 100.0), serpent = Poe2Knockback.Cells(0, cells: Data(Fury, 1, 1, "base_knockback_distance") / 100.0);
        Assert.True(thrust > Poe2Knockback.Cells(0) && serpent > 0 && serpent < thrust);
        Assert.InRange(Moved(MonsterRarity.Normal, 0.15), thrust - 1.5, thrust + 1.5);
        Assert.InRange(Moved(MonsterRarity.Unique, 0.15), thrust * 3 - 2, thrust * 3 + 2);
        Assert.InRange(Moved(MonsterRarity.Normal, InstanceSessionPoe2.SerpentSeconds + 0.15), thrust + serpent - 2, thrust + serpent + 2);
    }

    // The lab's enemy (pushiness 50, sizes 3 and 5), 20 and 45 cells away: 15 and 5 cells times 22 / 39, where the server had 23 and 7 on top.
    [Theory]
    [InlineData(20)]
    [InlineData(45)]
    public void A_heavy_enemy_is_pushed_by_its_size(int away)
    {
        if (!Ready) return;
        var enemy = Still(200 + away, 200);
        var s = Furious(1, 1, 1, enemy with { Variety = new(enemy.VarietyId, enemy.Row, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: 3, SecondarySize: 5, Pushiness: 50) });
        Assert.Equal(2, Use(s, 1, 6, x: 30, monsters: 1).Count);
        Assert.Equal((200 + away + 8 + 3, 200), s.MonsterCell(0, 6));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Wind_Serpents_Fury_has_its_levels_shares()
    {
        if (!Ready) return;
        DealsItsShare(Fury, 0, (level, k) => Use(Furious(level, k, 1, Still(230, 200)), 1, 5, x: 30, monsters: 1)[0].Life);
        DealsItsShare(Fury, 1, (level, k) => Use(Furious(level, k, 1, Still(230, 200)), 1, 5, x: 30, monsters: 1)[1].Life);
    }
}
