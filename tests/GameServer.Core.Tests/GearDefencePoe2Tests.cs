using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Worn stats on what the player takes: "{0}% additional Physical Damage Reduction" and the durations of ailments on
/// it, against the same ring without them.</summary>
public class GearDefencePoe2Tests
{
    const string Reduction = "base_additional_physical_damage_reduction_%", Armour = "base_physical_damage_reduction_rating";
    static readonly Poe2ModTable Mods = WornStats.Mods(Reduction, Armour, "self_poison_duration_+%", "self_bleed_duration_+%", "base_self_ignite_duration_-%",
        "base_self_shock_duration_-%", "base_self_freeze_duration_-%", "base_self_chill_duration_-%", "debuff_time_passed_+%");

    static InstanceSessionPoe2 With(params (string, int)[] ring)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100), random: new Random(1),
            itemTypes: WornStats.Types, mods: Mods, items: [WornStats.RingWith(Mods, ring)], startingFlasks: false) { CombatRules = true, HitStats = true };
        s.Handle(WornStats.AreaGenerated, 0);
        return s;
    }

    static object? Taken(params (string, int)[] ring) => WornStats.Call(With(ring), "MitigatePart", Poe2DamageType.Physical, 100, 1.0);

    [Fact]
    public void Additional_reduction_adds_to_the_armours_and_the_cap_holds()
    {
        Assert.Equal(100, Taken((WornStats.Other, 1)));
        Assert.Equal(94, Taken((Reduction, 6)));
        Assert.Equal(50, Taken((Armour, 1000)));                   // 1000 / (1000 + 10 x 100)
        Assert.Equal(44, Taken((Armour, 1000), (Reduction, 6)));
        Assert.Equal(10, Taken((Armour, 1000), (Reduction, 80)));  // at most 90
    }

    [Theory]
    [InlineData("poison", "self_poison_duration_+%", -40)]
    [InlineData("bleed", "self_bleed_duration_+%", -40)]
    [InlineData("ignite", "base_self_ignite_duration_-%", 40)]
    [InlineData("shock", "base_self_shock_duration_-%", 40)]
    [InlineData("freeze", "base_self_freeze_duration_-%", 40)]
    [InlineData("chill", "base_self_chill_duration_-%", 40)]
    public void An_ailment_ends_sooner_by_its_own_stat(string ailment, string stat, int value)
    {
        Assert.Equal(4.0, WornStats.Call(With((WornStats.Other, 1)), "OnSelf", ailment, 4.0, 1.0));
        Assert.Equal(2.4, (double)WornStats.Call(With((stat, value)), "OnSelf", ailment, 4.0, 1.0)!, 6);
        Assert.Equal(4.0, WornStats.Call(With((stat, value)), "OnSelf", "other", 4.0, 1.0));
        Assert.Equal(1.2, (double)WornStats.Call(With((stat, value), ("debuff_time_passed_+%", 100)), "OnSelf", ailment, 4.0, 1.0)!, 6);
    }

    [Fact]
    public void A_freeze_on_the_player_is_as_short_as_that()
    {
        var s = With(("base_self_freeze_duration_-%", 50));
        WornStats.Call(s, "FreezePlayer", 1.0);
        double half = Poe2AilmentConstants.FreezeSecondsPlayer / 2;
        Assert.True(s.PlayerFrozen(1 + half - 0.01));
        Assert.False(s.PlayerFrozen(1 + half + 0.01));
    }
}
