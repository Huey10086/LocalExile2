using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a use of each Warrior gem costs, how long it takes and when it is back, against the gem's own level. The other fights
/// of these gems have more mana than they need.</summary>
public class WarriorCostsPoe2Tests
{
    public static TheoryData<string, int> Gems()
    {
        var all = new TheoryData<string, int>();
        foreach (string gem in (string[])["ArmourBreaker", "Boneshatter", "RollingSlam", "MoltenForgeFall", "Earthquake", "ShockwaveTotem", "InfernalCry", "Earthshatter",
            "LeapSlam", "ForgeHammer", "FortifyingCry", "SeismicCry", "VolcanicFissure", "HammerOfTheGods", "Sunder", "Stampede"])
            foreach (int level in (int[])[1, 20]) all.Add(gem + "Player", level);
        return all;
    }

    static InstanceSessionPoe2 World(string effect, int level, int mana)
    {
        var s = Fight(effect, level, 0, [Still(206, 200)]);
        Assert.True(s.Arrange("mana", 0.2, "off").Result.Ok);
        s.SetPools(mana: mana);
        s.FillGlory(0.2);
        return s;
    }

    [Theory]
    [MemberData(nameof(Gems))]
    public void A_use_costs_the_mana_of_its_level_and_does_not_start_with_less(string effect, int level)
    {
        if (!Ready) return;
        int cost = Gem(effect).At(level)!.Combat!.Mana;
        Assert.True(cost > 0);
        var s = World(effect, level, 500);
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        Assert.NotNull(s.LastPlayerAction);
        Assert.Equal(cost, before - s.PlayerMana);

        var poor = World(effect, level, cost - 1);
        Assert.Equal(cost - 1, poor.PlayerMana);
        poor.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 0.2);
        Assert.Null(poor.LastPlayerAction);
    }

    [Theory]
    [MemberData(nameof(Gems))]
    public void Its_cooldown_and_the_uses_it_holds_are_the_gems(string effect, int level)
    {
        if (!Ready) return;
        var combat = Gem(effect).At(level)!.Combat!;
        var s = World(effect, level, 500);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        double start = s.LastPlayerAction!.Value.Start;
        for (double t = 1.02; t < 4 && s.CooldownEnds(Slot()) is null && combat.CooldownMs > 0 && effect != "ForgeHammerPlayer"; t += 0.02) s.Tick(t);
        if (combat.CooldownMs == 0) { Assert.Null(s.CooldownEnds(Slot())); return; }
        Assert.Equal(1, combat.Uses);
        if (effect == "ForgeHammerPlayer") return;      // a second use recalls the hammer, for which its cooldown waits (WarriorHammerPoe2Tests)
        // It holds one use: the next one waits for the cooldown.
        for (double t = 4; t < start + combat.CooldownMs / 1000.0 - 0.2; t += 0.1)
        {
            s.Tick(t);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), t);
            Assert.Equal(start, s.LastPlayerAction!.Value.Start);
            s.Handle(Release, t);
        }
        // It runs from where the client's action spends the use (0x141c25860): these four's ActiveSkills rows name the clip's marker, which is
        // its contact (player-clips.json: a cry's at 310 of 750 ms, Molten Forge's at 543 of 1000); the others spend it as they start.
        double contact = effect switch
        {
            "InfernalCryPlayer" or "SeismicCryPlayer" or "FortifyingCryPlayer" => 310 / 750.0,
            "MoltenForgeFallPlayer" => 543 / 1000.0,
            _ => 0,
        };
        Assert.Equal(contact > 0, Gem(effect).Effect.CooldownAt == 2);
        Assert.Equal(combat.CooldownMs / 1000.0 + contact * s.LastPlayerAction!.Value.Seconds, s.CooldownEnds(Slot())!.Value - start, 2);
    }

    [Theory]
    [InlineData("ArmourBreakerPlayer")]
    [InlineData("BoneshatterPlayer")]
    [InlineData("RollingSlamPlayer")]
    [InlineData("MoltenForgeFallPlayer")]
    [InlineData("EarthquakePlayer")]
    [InlineData("EarthshatterPlayer")]
    [InlineData("ForgeHammerPlayer")]
    [InlineData("VolcanicFissurePlayer")]
    [InlineData("HammerOfTheGodsPlayer")]
    [InlineData("SunderPlayer")]
    public void Its_attack_takes_the_weapons_time_at_the_gems_speed_and_what_the_gem_adds(string effect)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            var combat = Gem(effect).At(level)!.Combat!;
            var s = World(effect, level, 500);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
            double weapon = s.PlayerSkills.First(k => k.Id == Slot()).RecordStats!.First(k => k.Key == Poe2AttackTime.MainHandTotalBaseAttackDurationStat).Value / 1000.0;
            Assert.True(weapon * 1000 > combat.AddedAttackMs);       // the record's base has the gem's added time in it
            Assert.Equal(weapon / (1 + combat.AttackSpeed / 100.0), s.LastPlayerAction!.Value.Seconds, 2);
        }
    }
}
