using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"Gain {0} Life per Enemy Hit with Attacks", its mana twin and a weapon's "Grants {0} Life per Enemy Hit", against the
/// same character and item without the stat (the client's 0x14277a770).</summary>
public class GearOnHitPoe2Tests
{
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly Poe2ModTable Mods = WornStats.Mods("base_life_gain_per_target", "mana_gain_per_target", "local_life_gain_per_target");

    static InstanceSessionPoe2 InWorld(SavedItem worn)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 5000, MonsterObjectPoe2.BaseComponents), variety)],
            random: new Random(1), itemTypes: WornStats.Types, mods: Mods, items: [worn], startingFlasks: false);
        session.Handle(WornStats.AreaGenerated, 0);
        WornStats.Set(session, "_playerLife", 1);
        WornStats.Set(session, "_playerMana", 1);
        return session;
    }

    [Theory]
    [InlineData("base_life_gain_per_target", 5, 0)]
    [InlineData("mana_gain_per_target", 0, 5)]
    public void A_worn_rings_gain_comes_with_each_hit(string stat, int life, int mana)
    {
        (int Life, int Mana) After(string s)
        {
            var session = InWorld(WornStats.RingWith(Mods, (s, 5)));
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);
            session.Tick(1).ToList();
            Assert.True(session.MonsterLife(0) < 5000);
            return (session.PlayerLife, session.PlayerMana);
        }
        var (without, with) = (After(WornStats.Other), After(stat));
        Assert.Equal((life, mana), (with.Life - without.Life, with.Mana - without.Mana));
    }

    // A hit that deals no damage is still a hit; the weapon's own gain goes to its hits.
    [Fact]
    public void A_weapons_own_gain_comes_with_its_hits()
    {
        int After(string stat)
        {
            var session = InWorld(WornStats.SwordWith(Mods, (stat, 5)));
            WornStats.Call(session, "LeechFromHit", null, 0, 0, 1.0, 0.0);
            return session.PlayerLife;
        }
        Assert.Equal(5, After("local_life_gain_per_target") - After(WornStats.Other));
    }
}
