using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"{0}% of Damage taken Recouped as Life / Mana" on a worn ring, against the same character and ring without it.</summary>
public class GearRecoupPoe2Tests
{
    const string Life = "damage_taken_goes_to_life_over_4_seconds_%", Mana = "damage_taken_goes_to_mana_%", Speed = "recoup_speed_+%";
    static readonly Poe2ModTable Mods = WornStats.Mods(Life, Mana, Speed);

    // Life and mana the given seconds after a hit of 100, in ticks of a tenth.
    static (int Life, int Mana) After(double seconds, params (string, int)[] ring)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100), random: new Random(1),
            itemTypes: WornStats.Types, mods: Mods, items: [WornStats.RingWith(Mods, ring)], startingFlasks: false);
        session.Handle(WornStats.AreaGenerated, 0);
        session.Tick(0);
        WornStats.Set(session, "_playerLife", 1);
        WornStats.Set(session, "_playerMana", 1);
        WornStats.Call(session, "NoteRecoup", 100, 0.0);
        for (int i = 1; i <= Math.Round(seconds * 10); i++) session.Tick(i / 10.0);
        return (session.PlayerLife, session.PlayerMana);
    }

    // KeywordPopups Recoup (1.0): "a percentage of the damage you took over 8 seconds".
    [Theory]
    [InlineData(Life)]
    [InlineData(Mana)]
    public void The_share_comes_back_evenly_over_the_duration(string stat)
    {
        int Gained(double seconds, params (string, int)[] more)
        {
            var (without, with) = (After(seconds, (WornStats.Other, 20)), After(seconds, [(stat, 20), .. more]));
            Assert.Equal(0, stat == Life ? with.Mana - without.Mana : with.Life - without.Life);
            return stat == Life ? with.Life - without.Life : with.Mana - without.Mana;
        }
        double whole = Poe2PassiveStats.RecoupSeconds;
        Assert.Equal(Poe2Build.Is100 ? 8 : 4, whole);
        Assert.InRange(Gained(whole / 2), 9, 11);
        Assert.InRange(Gained(whole - 0.5), 17, 19);
        Assert.InRange(Gained(whole + 1), 19, 21);
        Assert.InRange(Gained(whole / 2 + 0.1, (Speed, 100)), 19, 21);
    }

    [Fact]
    public void The_instead_stats_change_the_duration()
    {
        Dictionary<string, int> Bag(string also) => new() { [Life] = 10, [Mana] = 10, [also] = 1 };
        Assert.Equal((0.1, 3), Poe2PassiveStats.Recoup(Bag("recoup_life_effects_apply_over_3_seconds_instead"), life: true));
        Assert.Equal((0.1, Poe2PassiveStats.RecoupSeconds), Poe2PassiveStats.Recoup(Bag("recoup_life_effects_apply_over_3_seconds_instead"), life: false));
        Assert.Equal((0.1, 4), Poe2PassiveStats.Recoup(Bag("recoup_effects_apply_over_4_seconds_instead"), life: false));
    }
}
