using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Cast on Minion Death (InstanceSessionPoe2.TriggerGems.cs): "Gains 50 base Energy when a Minion is killed, modified by the Minion's Power",
/// which is its variety's LifeMultiplier: 88 of a Skeletal Warrior, 55 of a Skeletal Sniper.</summary>
public class GemsKnownMinionDeathPoe2Tests : SpiritKitPoe2
{
    const string Meta = "MetaCastOnMinionDeathPlayer", Warrior = "Skeletal Warrior";

    static InstanceSessionPoe2 World(string minion, int level, string spell, params Poe2Monster[] monsters)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == minion).Hash, 1, 0), new(Gem(Meta).Hash, level, 1),
            new(Gem(spell).Hash, 1, 1, 0)], monsters.Length > 0 ? monsters : [Still(500, 1_000_000)]);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 2);
        Assert.NotEmpty(s.MinionsOf(Slot(0)));
        return s;
    }

    static object First(InstanceSessionPoe2 s) => WornStats.Call(s, "FindMinion", s.MinionsOf(Slot(0))[0])!;
    static void Set(object minion, string field, object value) => minion.GetType().GetField(field)!.SetValue(minion, value);

    [Theory]
    [Trait("Confirms", Meta)]
    [InlineData(Warrior, 88, 1, 1.0)]
    [InlineData(Warrior, 88, 20, 1.57)]
    [InlineData("Skeletal Sniper", 55, 1, 1.0)]
    [InlineData("Skeletal Sniper", 55, 20, 1.57)]
    public void A_killed_minion_gives_half_its_life_multiplier_in_energy(string minion, int power, int level, double generated)
    {
        if (!Ready) return;
        var s = World(minion, level, "CometPlayer");                    // 2.4 s: 240 energy at most
        Assert.Equal(0, s.EnergyOf(Slot(1)));
        WornStats.Call(s, "HurtMinion", First(s), 1, 2.0);              // not killed
        Assert.Equal(0, s.EnergyOf(Slot(1)));
        WornStats.Call(s, "HurtMinion", First(s), 1_000_000, 2.0);
        Assert.Equal(power / 2.0 * generated, s.EnergyOf(Slot(1)), 6);
    }

    [Fact]
    [Trait("Confirms", Meta)]
    public void Only_a_persistent_minion_that_is_killed_gives_energy()
    {
        if (!Ready) return;
        var gone = World(Warrior, 1, "CometPlayer");
        WornStats.Call(gone, "Unsummon", ((IList)SkillsEastWorldPoe2.Field(gone, "_minions")!).IndexOf(First(gone)), 2.0);     // sent away
        Assert.Equal(0, gone.EnergyOf(Slot(1)));
        var brief = World(Warrior, 1, "CometPlayer");
        Set(First(brief), "Persistent", false);
        WornStats.Call(brief, "HurtMinion", First(brief), 1_000_000, 2.0);
        Assert.Equal(0, brief.EnergyOf(Slot(1)));
    }

    [Theory]
    [InlineData("death", 44)]
    [InlineData("dismiss", 0)]
    [InlineData("expire", 0)]
    [InlineData("totem", 0)]
    public void Last_Gasp_only_credits_a_delayed_minion_kill_once(string ending, double expected)
    {
        if (!Ready) return;
        var gems = PresetWorldPoe2.Gems;
        var s = PresetWorldPoe2.Bare(gems, CharacterClass.Witch, [
            new(gems.Gems.First(g => g.Name == Warrior).Hash, 1, 0),
            new(gems.Gems.First(g => g.Name == "Last Gasp").Hash, 1, 0, 0),
            new(Gem(Meta).Hash, 1, 1), new(Gem("CometPlayer").Hash, 1, 1, 0)
        ], [Still(500, 1_000_000)]);
        Run(s, 0.1, 2);
        var m = (InstanceSessionPoe2.Minion)First(s);
        WornStats.Call(s, "HurtMinion", m, 1_000_000, 2.0, true);
        Assert.Equal(6.0, m.DiesAt);
        Run(s, 2.01, 5.9);
        Assert.Equal(1, m.Life);
        Assert.Contains(m.Id, s.MinionsOf(Slot(0)));
        Assert.Equal(0, s.EnergyOf(Slot(1)));

        if (ending == "dismiss")
            WornStats.Call(s, "Unsummon", ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!).IndexOf(m), 5.91);
        if (ending == "expire") m.Expires = 5.95; // the next tick crosses both deadlines
        if (ending == "totem") m.TotemRadius = 5; // Last Tremor shares the delay field
        s.Tick(6.01);
        Assert.DoesNotContain(m.Id, s.MinionsOf(Slot(0)));
        Assert.Equal(expected, s.EnergyOf(Slot(1)), 6);
        Run(s, 6.05, 7);
        Assert.Equal(expected, s.EnergyOf(Slot(1)), 6);
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 9, 1)]
    [InlineData(1, 10, 0.5)]
    [InlineData(6, 58, 0.5)]
    [InlineData(12, 58, 1)]
    [InlineData(20, 99, 1)]
    [InlineData(25, 100, 1)]
    public void Only_low_summoning_levels_in_a_higher_area_reduce_energy(int gem, int area, double expected) =>
        Assert.Equal(expected, InstanceSessionPoe2.MinionDeathEnergyFactor(gem, area), 6);

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(20, 1.57)]
    public void High_meta_level_cannot_remove_a_low_level_summons_penalty(int metaLevel, double bonus)
    {
        if (!Ready) return;
        var s = World(Warrior, metaLevel, "CometPlayer");
        s._area = new Poe2Areas.Area("test", 1, 58, []);
        WornStats.Call(s, "HurtMinion", First(s), 1_000_000, 2.0);
        Assert.Equal(44.0 * bonus / 12, s.EnergyOf(Slot(1)), 6);
    }

    // Comet asks for 240: five warriors give 220, the sixth is enough. All the energy is lost, and the comet falls where the last one was, out of the player's reach.
    [Fact]
    [Trait("Confirms", Meta)]
    public void At_the_maximum_the_spell_falls_where_the_minion_was_killed()
    {
        if (!Ready) return;
        var s = World(Warrior, 1, "CometPlayer", Still(240, 1_000_000), Still(300, 1_000_000));
        foreach (uint id in s.MinionsOf(Slot(0))) Set(WornStats.Call(s, "FindMinion", id)!, "OnlyCommanded", true);     // they do not fight
        Run(s, 2, 4);
        var warrior = First(s);
        ((MonsterWalk)warrior.GetType().GetField("Walk")!.GetValue(warrior)!).Place((240, 200), 4);
        int near = s.MonsterLife(0), far = s.MonsterLife(1);
        for (int k = 0; k < 5; k++) WornStats.Call(s, "OnMinionKilled", warrior, 4.0);
        Assert.Equal(220, s.EnergyOf(Slot(1)), 6);
        Run(s, 4, 4.2);
        Assert.Equal((near, far), (s.MonsterLife(0), s.MonsterLife(1)));
        ((MonsterWalk)warrior.GetType().GetField("Walk")!.GetValue(warrior)!).Place((240, 200), 4.2);
        WornStats.Call(s, "OnMinionKilled", warrior, 4.2);
        Assert.Equal(0, s.EnergyOf(Slot(1)), 6);
        Run(s, 4.2, 8);
        Assert.True(s.MonsterLife(0) < near);
        Assert.Equal(far, s.MonsterLife(1));
    }
}
