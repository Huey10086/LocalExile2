using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Amounts of the Spirit gems that the tests of their effects would not miss: reservation, radius, duration, stun, critical hits.</summary>
public class SpiritAmountsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    [Theory]
    [Trait("Confirms", "ArcticArmourPlayer")]
    [Trait("Confirms", "GhostDancePlayer")]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    [Trait("Confirms", "PlagueBearerPlayer")]
    [Trait("Confirms", "IronWardPlayer")]
    [Trait("Confirms", "SpiritsOfSoleraiPlayer")]
    [Trait("Confirms", "ScrapCollectorPlayer")]
    [Trait("Confirms", "AlchemistsBoonPlayer")]
    [Trait("Confirms", "ConvalescencePlayer")]
    [Trait("Confirms", "AttritionPlayer")]
    [Trait("Confirms", "WitheringPresencePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void These_Spirit_gems_reserve_thirty_Spirit(int level)
    {
        if (!Ready) return;
        foreach (string gem in new[] { "ArcticArmourPlayer", "GhostDancePlayer", "ManaRemnantsPlayer", "PlagueBearerPlayer", "IronWardPlayer", "SpiritsOfSoleraiPlayer",
            "ScrapCollectorPlayer", "AlchemistsBoonPlayer", "ConvalescencePlayer", "AttritionPlayer", "WitheringPresencePlayer" })
            Assert.Equal((gem, 30), (gem, Fight("ArmourBreakerPlayer", 1, gem, level).SpiritReserved));
    }

    // One enemy on every cell from 6 to 45 away: the farthest one hit stands past the radius by its own body and no more.
    [Theory]
    [Trait("Confirms", "HeraldOfAshPlayer")]
    [InlineData("HeraldOfAshPlayer", 12)]
    [Trait("Confirms", "HeraldOfIcePlayer")]
    [InlineData("HeraldOfIcePlayer", 16)]
    [Trait("Confirms", "HeraldOfThunderPlayer")]
    [InlineData("HeraldOfThunderPlayer", 10)]
    [Trait("Confirms", "HeraldOfBloodPlayer")]
    [InlineData("HeraldOfBloodPlayer", 15)]
    public void A_Heralds_explosion_reaches_its_radius(string herald, int units)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = Fight("ArmourBreakerPlayer", 1, herald, level, monsters: [Still(200, 100_000_000), .. Enumerable.Range(206, 40).Select(x => Still(x, 100_000_000))]);
            if (herald == "HeraldOfAshPlayer") _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AshIgnites", 0, 100_000_000, 1.0)!).Count();
            else _ = ((IEnumerable<byte[]>)WornStats.Call(s, "HeraldExplodes", herald, (200, 200), 1000.0, 1.0)!).Count();
            int reach = Enumerable.Range(1, 40).Where(i => s.MonsterLife(i) < 100_000_000 || s.MonsterSpellDot(i) > 0).Select(i => 5 + i).DefaultIfEmpty(0).Max();
            output.WriteLine($"{herald} {reach}");
            Assert.InRange(reach - units * Unit, 0, 4);
        }
    }

    // "Herald Skills have {0}% increased Area of Effect": four times the area is twice the radius.
    [Theory]
    [InlineData("HeraldOfAshPlayer", 12)]
    [InlineData("HeraldOfIcePlayer", 16)]
    [InlineData("HeraldOfThunderPlayer", 10)]
    [InlineData("HeraldOfBloodPlayer", 15)]
    public void Increased_area_with_Herald_skills_widens_a_Heralds_explosion(string herald, int units)
    {
        if (!Ready) return;
        int Reach(int increase)
        {
            var s = Fight("ArmourBreakerPlayer", 1, herald, 1, monsters: [Still(200, 100_000_000), .. Enumerable.Range(206, 60).Select(x => Still(x, 100_000_000))]);
            s.BonusPlayerStats["area_of_effect_+%_with_herald_skills"] = increase;
            if (herald == "HeraldOfAshPlayer") _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AshIgnites", 0, 100_000_000, 1.0)!).Count();
            else _ = ((IEnumerable<byte[]>)WornStats.Call(s, "HeraldExplodes", herald, (200, 200), 1000.0, 1.0)!).Count();
            return Enumerable.Range(1, 60).Where(i => s.MonsterLife(i) < 100_000_000 || s.MonsterSpellDot(i) > 0).Select(i => 5 + i).DefaultIfEmpty(0).Max();
        }
        Assert.InRange(Reach(300) - Reach(0) - units * Unit, -1.01, 1.01);
        Assert.InRange(Reach(125) - Reach(0) - units * Unit / 2, -1.01, 1.01);
    }

    [Theory]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    [InlineData("ManaRemnantsPlayer", 1)]
    [InlineData("ManaRemnantsPlayer", 20)]
    [Trait("Confirms", "ScrapCollectorPlayer")]
    [InlineData("ScrapCollectorPlayer", 1)]
    [InlineData("ScrapCollectorPlayer", 20)]
    [Trait("Confirms", "GrimFeastPlayer")]
    [InlineData("GrimFeastPlayer", 20)]
    public void A_remnant_lies_for_eight_seconds(string gem, int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 s;
        double from = 2;
        if (gem == "GrimFeastPlayer")
        {
            s = Warriors(level);
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -20, 0), from);     // away from the minion, which dies behind
            Run(s, from, from += 0.4);
            Dies(s, from);
            Assert.Single(s.Remnants);
        }
        else
        {
            s = Fight("ArmourBreakerPlayer", 1, gem, level, monsters: Still(300, 1_000_000));
            for (int n = 0; n < 20 && s.Remnants.Count == 0; n++)
                WornStats.Call(s, gem == "ManaRemnantsPlayer" ? "LeaveManaRemnant" : "LeaveScraps", gem == "ManaRemnantsPlayer" ? 0 : (300, 200), 2.0);
        }
        Run(s, from + 0.03, from + 7.9);
        if (gem != "GrimFeastPlayer" || s.GrimFeastStored == 0) Assert.NotEmpty(s.Remnants);
        else Assert.Fail("the player collected it");
        Run(s, from + 7.9, from + 8.1);
        Assert.Empty(s.Remnants);
        Assert.Equal(0, s.GrimFeastStored);
    }

    // Both novas hit for the same damage: Iron Ward's builds up three times the stun of a plain hit, Plague Bearer's a fifth.
    [Theory]
    [Trait("Confirms", "IronWardPlayer")]
    [Trait("Confirms", "PlagueBearerPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_stored_novas_stun_by_their_multiplier_and_reach_their_radius(int level)
    {
        if (!Ready) return;
        (double Stun, int Reach, int Poisoned, int Hit) Release(string gem, string field, double stored)
        {
            var s = Fight("ArmourBreakerPlayer", 1, gem, level, monsters: [.. Enumerable.Range(201, 120).Select(x => Still(x, 1_000_000))]);
            s.StunMessages = true;
            WornStats.Set(s, field, stored);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), 1);
            for (double t = 1; t < 3 && s.MonsterLife(0) == 1_000_000; t += 1 / 30.0) s.Tick(t);
            var hit = Enumerable.Range(0, 120).Where(i => s.MonsterLife(i) < 1_000_000).ToList();
            Assert.NotEmpty(hit);
            return (s.MonsterStunShare(0), hit.Max() + 1, hit.Count(i => s.BuffsOn(s.MonsterId(i)).Contains("poison")), hit.Count);
        }
        // 60 of 65 or of 22886: the charge in whole percent makes the area larger, by 2 % and by 6 % each.
        int most = level == 1 ? 65 : 22886;
        int charge = 6000 / most;
        var ward = Release("IronWardPlayer", "_ironWard", 60);
        var plague = Release("PlagueBearerPlayer", "_plague", 60);
        output.WriteLine($"{ward} {plague}");
        Assert.True(plague.Stun > 0);
        Assert.InRange(ward.Stun / plague.Stun, 3 / 0.2 * 0.98, 3 / 0.2 * 1.02);
        // The client cuts the factor to whole percent and the radius to a whole unit (0x142738930).
        int Reaches(int units, int each) => (int)(units * (int)(100 * Math.Sqrt(1 + charge * each / 100.0)) / 100 * Unit + 1e-9);
        Assert.Equal(Reaches(60, 2), ward.Reach);
        Assert.Equal(Reaches(18, 6), plague.Reach);
        Assert.Equal(plague.Hit, plague.Poisoned);                           // each of them
        Assert.Equal(0, ward.Poisoned);
    }

    // Nor does the client's nova start with nothing stored (1.0.1: 0x141dd2585, 0x141c95665).
    [Theory]
    [InlineData("IronWardPlayer", "_ironWard")]
    [InlineData("PlagueBearerPlayer", "_plague")]
    public void A_nova_needs_something_stored(string gem, string field)
    {
        if (!Ready) return;
        bool Starts(double stored)
        {
            var s = Fight("ArmourBreakerPlayer", 1, gem, 1, monsters: [Still(230, 1_000_000)]);
            WornStats.Set(s, field, stored);
            return s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), 1).Any(m => Convert.ToHexString(m).StartsWith("01C8"));
        }
        Assert.False(Starts(0));
        Assert.True(Starts(60));
    }

    // The spirit a fire spell cast at once has manifested.
    static object Manifested(InstanceSessionPoe2 s)
    {
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), -5, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.1);
        for (double t = 1.1; t < 3 && Spirits(s) == 0; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(1, Spirits(s));
        return ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)
            .Cast<object>().First();
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "SpiritsOfSoleraiPlayer")]
    [InlineData(1, 2, 2)]
    [InlineData(20, 43, 65)]
    public void Spiritfire_burns_its_radius_and_is_critical_seven_times_in_a_hundred(int level, int least, int most)
    {
        if (!Ready) return;
        var s = Fight("FlameWallPlayer", 1, "SpiritsOfSoleraiPlayer", level, monsters: Still(400, 100_000_000));
        object spirit = Manifested(s);
        s.CombatRules = true;                                                // critical hits
        const int Casts = 4000;
        int critical = 0;
        double plain = 0;
        for (int k = 0; k < Casts; k++)
        {
            int before = s.MonsterLife(0);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "Spiritfire", spirit, 0, (395, 200), 3.0)!).Count();
            int dealt = before - s.MonsterLife(0);
            if (dealt > most) critical++; else { Assert.InRange(dealt, least, most); plain += dealt; }
        }
        output.WriteLine($"{critical} critical of {Casts}, {plain / (Casts - critical):0.0}");
        double spread = 4 * Math.Sqrt(0.07 * 0.93 / Casts);
        Assert.InRange(critical / (double)Casts, 0.07 - spread, 0.07 + spread);
        Assert.InRange(plain / (Casts - critical), (least + most) / 2.0 - 0.6, (least + most) / 2.0 + 0.6);

        s = Fight("FlameWallPlayer", 1, "SpiritsOfSoleraiPlayer", level, monsters: [Still(400, 100_000_000), .. Enumerable.Range(406, 40).Select(x => Still(x, 100_000_000))]);
        spirit = Manifested(s);
        Each(WornStats.Call(s, "Spiritfire", spirit, 0, (395, 200), 3.0));
        int reach = Enumerable.Range(1, 40).Where(i => s.MonsterLife(i) < 100_000_000).Select(i => 5 + i).DefaultIfEmpty(0).Max();
        Assert.InRange(reach - 18 * Unit, 0, 4);
    }

    [Theory]
    [Trait("Confirms", "WarBannerReservationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void War_Banner_stands_for_ten_seconds(int level)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 20, "WarBannerReservationPlayer", level, monsters: Still(205, 100_000_000, MonsterRarity.Unique));
        double at = 1;
        for (int k = 0; k < 10; k++, at += 0.5) { WornStats.Call(s, "GainGlory", 0, at); Run(s, at, at + 0.5); }
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
        double from = 0, to = 0;
        for (double t = at; t < at + 15 && to == 0; t += 1 / 30.0)
        {
            s.Tick(t);
            if (s.WarBanner is not null && from == 0) from = t;
            if (s.WarBanner is null && from > 0) to = t;
        }
        Assert.InRange(to - from, 9.9, 10.1);
    }
}
