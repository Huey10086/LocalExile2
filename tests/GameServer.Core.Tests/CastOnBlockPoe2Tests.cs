using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Cast on Block (InstanceSessionPoe2.TriggerGems.cs): 25 energy for each block, whoever's hit it was.</summary>
public class CastOnBlockPoe2Tests : SpiritKitPoe2
{
    const string Meta = "MetaCastOnBlockPlayer";

    static InstanceSessionPoe2 World(int level, string spell)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, Accounts.CharacterClass.Witch,
            [new(Gem(Meta).Hash, level, 0), new(Gem(spell).Hash, 1, 0, 0)], [Still(220, 1_000_000)]);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 2);
        return s;
    }

    static void Block(InstanceSessionPoe2 s, double now) => _ = ((IEnumerable<byte[]>)WornStats.Call(s, "Blocked", 0, 100, now)!).Count();

    [Theory]
    [Trait("Confirms", Meta)]
    [InlineData(1, 1.0)]
    [InlineData(20, 1.57)]
    public void A_block_gives_25_energy(int level, double generated)
    {
        if (!Ready) return;
        var s = World(level, "CometPlayer");
        Assert.Equal(0, s.EnergyOf(Slot(0)));
        Block(s, 2);
        Assert.Equal(25 * generated, s.EnergyOf(Slot(0)), 6);
        Block(s, 2.5);
        Assert.Equal(50 * generated, s.EnergyOf(Slot(0)), 6);
    }

    // At its maximum it triggers the spell at the enemy whose hit was blocked, and all energy is lost.
    [Fact]
    public void At_the_maximum_the_socketed_spell_hits_the_blocked_enemy()
    {
        if (!Ready) return;
        var s = World(1, "CometPlayer");
        int blocks = 0;
        for (double before = -1; s.EnergyOf(Slot(0)) > before; blocks++) { before = s.EnergyOf(Slot(0)); Assert.Equal(1_000_000, s.MonsterLife(0)); Block(s, 2 + blocks * 0.01); }
        Assert.Equal(0, s.EnergyOf(Slot(0)));
        Run(s, 2.2, 6);
        Assert.True(s.MonsterLife(0) < 1_000_000);
    }
}
