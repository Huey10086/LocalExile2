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

    static double FromTheEnemy((int X, int Y) bolt) => Math.Sqrt(Math.Pow(bolt.X - 220, 2) + Math.Pow(bolt.Y - 200, 2));

    static double Radius(string effect, int level) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect) is var g
        ? Enumerable.Range(0, g.Effect.Sets!.Count).Max(k => g.Effect.Stat(g.At(level)!.Combat, k, "active_skill_base_area_of_effect_radius")) : 0;

    // "Detonator Skills will cause these bolts to explode": the grenade of Mortar Cannon too, while the player does nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_mortar_cannons_explosive_grenade_sets_the_bolts_off(int level)
    {
        if (!Ready || !HasBolts) return;
        double reach = Radius("ExplosiveGrenadePlayer", level);
        int Left(string grenade)
        {
            var s = Lodged("MetaMortarCannonPlayer", level, grenade, Still(220, 200));
            Use(s, 3, 4, x: 8, y: 8, skill: Second);
            Assert.Single(s.MinionIds);
            To(s, 4, 11.5);
            if (grenade == "ExplosiveGrenadePlayer") Assert.DoesNotContain(s.LodgedBolts, b => FromTheEnemy(b.Cell) <= reach);
            return s.LodgedBolts.Count;
        }
        // Three bolts lie apart, 0, 20.1 and 28.9 cells from the enemy that it shoots at; the grenade reaches 20 cells at level 1 and 24 at level 20.
        Assert.InRange(Left("ExplosiveGrenadePlayer"), 0, level == 1 ? 2 : 1);
        Assert.Equal(3, Left("FlashGrenadePlayer"));     // which is no Detonator
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_mirages_explosive_shot_sets_the_bolts_off(int level)
    {
        if (!Ready || !HasBolts) return;
        double reach = level == 1 ? 24 : 30;     // MercenaryTextPoe2Tests has it from the data
        int Left(string shot)
        {
            var s = Lodged("MetaMirageArcherPlayer", level, shot, Still(220, 200));
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -3, 0), 3.5);
            To(s, 3.56, 8);
            if (shot == "ExplosiveShotAmmoPlayer") Assert.DoesNotContain(s.LodgedBolts, b => FromTheEnemy(b.Cell) <= reach);
            return s.LodgedBolts.Count;
        }
        Assert.InRange(Left("ExplosiveShotAmmoPlayer"), 0, 2);
        Assert.Equal(3, Left("RapidShotAmmoPlayer"));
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
