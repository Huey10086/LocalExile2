using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the texts say about how the Mercenary's skills work together: what sets Stormblast's bolts off, and what Shard Scavenger
/// takes for a consumption.</summary>
public class MercenaryGuideFactsPoe2Tests
{
    static readonly uint Second = InstanceGemsPoe2.GemSkillId(1);

    static void To(InstanceSessionPoe2 s, double from, double until) => SkillsMercenaryPoe2Tests.To(s, from, until);

    // Three bolts of Stormblast in the ground around (220, 200), and a second gem with what is in its socket.
    static InstanceSessionPoe2 Lodged(string second, int level, string? inside, params Poe2Monster[] monsters)
    {
        var other = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == second);
        List<SavedGem> gems = [new(Gem("StormblastBoltsAmmoPlayer").Hash, level, 0), new(other.Hash, level, 1)];
        if (inside is not null) gems.Add(new(Gem(inside).Hash, level, 1, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Mercenary, gems, monsters, new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, Best(18));
        s.Arrange("mana", 0.01, "on");
        Use(s, 1, 2);
        Use(s, 2, 3, x: 20);
        Assert.Equal(3, s.LodgedBolts.Count);
        return s;
    }

    // "Detonator Skills will cause these bolts to explode": the grenade of Mortar Cannon too, while the player does nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_mortar_cannons_explosive_grenade_sets_the_bolts_off(int level)
    {
        if (!Ready || !HasBolts) return;
        int Left(string grenade)
        {
            var s = Lodged("MetaMortarCannonPlayer", level, grenade, Still(220, 200));
            Use(s, 3, 4, x: 8, y: 8, skill: Second);
            Assert.Single(s.MinionIds);
            To(s, 4, 11.5);
            return s.LodgedBolts.Count;
        }
        // Three bolts lie apart, and the grenade of level 1 does not reach the last of them.
        Assert.InRange(Left("ExplosiveGrenadePlayer"), 0, level == 1 ? 1 : 0);
        Assert.Equal(3, Left("FlashGrenadePlayer"));     // which is no Detonator
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_mirages_explosive_shot_sets_the_bolts_off(int level)
    {
        if (!Ready || !HasBolts) return;
        int Left(string shot)
        {
            var s = Lodged("MetaMirageArcherPlayer", level, shot, Still(220, 200));
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -3, 0), 3.5);
            To(s, 3.56, 8);
            return s.LodgedBolts.Count;
        }
        Assert.Equal((0, 3), (Left("ExplosiveShotAmmoPlayer"), Left("RapidShotAmmoPlayer")));
    }

    // The one spell that is a Detonator.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Detonate_Dead_sets_the_bolts_off(int level)
    {
        if (!Ready || !HasBolts) return;
        // The falling bolts kill the first.
        var s = Lodged("DetonateDeadPlayer", level, null, Still(220, 200, 1), Still(260, 260));
        Assert.Equal(0, (int)s.MonsterLife(0));
        Call(s, "PlaceMonster", 1, s.LodgedBolts[0].Cell, 3.0);
        int life = (int)s.MonsterLife(1);
        Use(s, 3, 5, x: 20, skill: Second);
        Assert.True((int)s.MonsterLife(1) < life);
        Assert.True(s.LodgedBolts.Count < 3, $"{s.LodgedBolts.Count}");
    }

    static double BoltsKeptUntil(InstanceSessionPoe2 s) => (double)Field(s, "_boltsKeptUntil")!;

    // "Consuming Freeze": a rare enemy's freeze can be consumed twice, and the first time counts, though the enemy stays frozen.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_consumption_of_a_freeze_feeds_Shard_Scavenger(int level)
    {
        if (!Ready || !HasBolts) return;
        var s = Qualified(["FragmentationRoundsAmmoPlayer", "ShardScavengerPlayer"], null, 0, level, 1, Still(206, 200, rarity: MonsterRarity.Rare));
        s.Tick(1);      // the frame that switches the Spirit gem on
        Freeze(s, 0, 99);
        Assert.Equal(0, BoltsKeptUntil(s));
        Call(s, "ConsumeFreeze", 0, 2.0);
        Assert.True(s.IsMonsterFrozen(0, 2.01));
        Assert.InRange(BoltsKeptUntil(s), 4.9, 5.1);
        // And the second, when Shard Scavenger is ready again, which ends the freeze.
        Call(s, "ConsumeFreeze", 0, 20.0);
        Assert.False(s.IsMonsterFrozen(0, 20.01));
        Assert.InRange(BoltsKeptUntil(s), 22.9, 23.1);
    }

    // "Consuming (...) Fully Broken Armour", here by Exploit Weakness.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_consumed_broken_armour_feeds_Shard_Scavenger(int level)
    {
        if (!Ready || !HasBolts) return;
        double Kept(bool broken)
        {
            var s = Qualified(["ArmourPiercingBoltsAmmoPlayer", "ShardScavengerPlayer"], "SupportExploitWeaknessPlayer", 0, level, 1, Still(206, 200));
            Use(s, 1, 2);
            if (broken) ((Dictionary<int, double>)Field(s, "_armourFullyBrokenUntil")!)[0] = 99;
            Assert.NotEmpty(Use(s, 2, 2.5, target: 0, monsters: 1));
            Assert.False(s.MonsterArmourFullyBroken(0, 2.5));
            return BoltsKeptUntil(s);
        }
        Assert.InRange(Kept(true), 5, 5.5);
        Assert.Equal(0, Kept(false));
    }
}
