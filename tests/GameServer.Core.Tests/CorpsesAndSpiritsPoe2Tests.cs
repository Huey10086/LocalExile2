using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Which bodies are corpses (KeywordPopups Corpse), and when a fire spell calls Raging Spirits.</summary>
public class CorpsesAndSpiritsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static InstanceSessionPoe2 World(string[] gems, params Poe2Monster[] monsters)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch,
            [.. gems.Select((name, slot) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind != Poe2Gems.SupportKind).Hash, 10, slot))], monsters.ToList());
        s.BonusSpirit = 100;
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static Poe2Monster Monster(int x, uint life, MonsterRarity rarity = MonsterRarity.Normal, int y = 200) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 20,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });

    static double Run(InstanceSessionPoe2 s, double from, double to)
    {
        double t = from;
        for (; t < to; t += 1 / 30.0) s.Tick(t);
        return t;
    }

    static void Use(InstanceSessionPoe2 s, byte slot, int x, double at)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), x, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.02);
    }

    [Fact]
    public void A_zombie_that_falls_leaves_no_corpse_to_raise()
    {
        if (!Ready) return;
        var s = World(["Raise Zombie"], Monster(208, 0));
        Use(s, 0, 8, 1);
        double t = Run(s, 1, 3);
        uint zombie = Assert.Single(s.MinionIds);
        while (s.MinionIds.Count > 0 && t < 200) t = Run(s, t, t + 1);      // its time runs out
        Assert.Empty(s.MinionIds);
        Assert.True(t < 200, $"{zombie}");
        Use(s, 0, 8, t);
        Run(s, t, t + 2);
        Assert.Empty(s.MinionIds);
    }

    [Fact]
    public void A_unique_monsters_corpse_is_not_raised()
    {
        if (!Ready) return;
        var s = World(["Raise Zombie"], Monster(208, 0, MonsterRarity.Unique));
        Use(s, 0, 8, 1);
        Run(s, 1, 3);
        Assert.Empty(s.MinionIds);
    }

    [Theory]
    [InlineData("Fireball", 230, 1)]        // a projectile that hits one monster
    [InlineData("Fireball", 0, 0)]          // one that hits nothing
    [InlineData("Solar Orb", 0, 1)]         // an area of 2.5 metres' radius: one per 1.5 metres
    public void A_fire_spell_calls_spirits_by_its_projectiles_hits_or_its_radius(string spell, int monsterAt, int spirits)
    {
        if (!Ready) return;
        var s = World(["Raging Spirits", spell], monsterAt > 0 ? [Monster(monsterAt, 1_000_000)] : []);
        double t = Run(s, 0.05, 2);
        int before = s.MinionIds.Count;
        Assert.Equal(0, before);
        Use(s, 1, 30, t);
        int most = 0;
        for (double end = t + 4; t < end; t += 1 / 30.0) { s.Tick(t); most = Math.Max(most, s.MinionIds.Count); }
        Assert.Equal(spirits, most);
    }
}
