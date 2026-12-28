using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"Gain Deflection Rating equal to {0}% of Evasion Rating" and what the rating does
/// (InstanceSessionPoe2.Deflection.cs: the client's 0x1427f74d0, 0x142b94f10, 0x1427f8520).</summary>
public class GearDeflectionPoe2Tests
{
    const string OfEvasion = "base_deflection_rating_%_of_evasion_rating";
    static readonly Poe2ModTable Mods = WornStats.Mods(OfEvasion, "base_evasion_rating", "additional_deflection_rating", "deflection_rating_+%", "base_damage_%_deflected");

    static InstanceSessionPoe2 InWorld(params (string Stat, int Value)[] ring)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var level = new Poe2Monsters.LevelStats(1, 20, 600.7, 10, Accuracy: 100, 0, 0);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 5000, MonsterObjectPoe2.BaseComponents), variety, level)],
            random: new Random(1), itemTypes: WornStats.Types, mods: Mods, items: [WornStats.RingWith(Mods, ring)], startingFlasks: false)
        { CombatRules = true, MonsterLevels = [level] };
        session.Handle(WornStats.AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void The_rating_is_a_share_of_the_evasion_and_the_increases_come_after()
    {
        Assert.Equal(0, InWorld((WornStats.Other, 1)).PlayerDeflection(1));
        var s = InWorld((OfEvasion, 20), ("base_evasion_rating", 993));
        Assert.Equal(1000, s.PlayerEvasion(1), 6);                                          // 7 without gear
        Assert.Equal(200, s.PlayerDeflection(1));
        Assert.Equal(375, InWorld((OfEvasion, 20), ("base_evasion_rating", 993), ("additional_deflection_rating", 50), ("deflection_rating_+%", 50)).PlayerDeflection(1));
    }

    [Theory]
    [InlineData(100, 0, 0)]
    [InlineData(100, 200, 0.290323)]       // 1.5 x (1 - 100 / 124)
    [InlineData(500, 1000, 0.290323)]
    [InlineData(100, 100000, 0.95)]
    public void The_chance_follows_the_attackers_accuracy(int accuracy, int rating, double chance) =>
        Assert.Equal(chance, InstanceSessionPoe2.DeflectChance(accuracy, rating), 5);

    [Theory]
    [InlineData(0, 600)]
    [InlineData(5, 550)]
    public void A_deflected_hit_loses_forty_percent_of_its_damage(int more, int left)
    {
        var s = InWorld((OfEvasion, 20), ("base_evasion_rating", 993), ("base_damage_%_deflected", more == 0 ? 1 : more + 1));
        left -= 10;                                                                          // the ring's 1 %
        const int Hits = 4000;
        var taken = Enumerable.Range(0, Hits).Select(_ => (int)WornStats.Call(s, "DeflectHit", 0, 1000, 1.0)!).ToList();
        Assert.Equal([left, 1000], taken.Distinct().Order());
        Assert.InRange(taken.Count(t => t == left) / (double)Hits, 0.26, 0.32);              // 29 %
        var none = InWorld((WornStats.Other, 1));
        Assert.All(Enumerable.Range(0, 100), _ => Assert.Equal(1000, WornStats.Call(none, "DeflectHit", 0, 1000, 1.0)));
    }

    [Fact]
    public void A_hit_on_the_player_can_be_deflected()
    {
        // Evaded and undeflected hits aside, some take 40 % less than any without the rating.
        int Least(params (string, int)[] ring)
        {
            int least = int.MaxValue;
            var s = InWorld(ring);
            for (int i = 0; i < 200; i++)
            {
                WornStats.Set(s, "_playerLife", 5000);
                WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(100, 100, 2000, 7, 21391, 26777), i * 0.01, 0, true);
                if (s.PlayerLife < 5000) least = Math.Min(least, 5000 - s.PlayerLife);
            }
            return least;
        }
        int plain = Least(("base_evasion_rating", 993));
        Assert.Equal((int)Math.Round(plain * 0.6, MidpointRounding.AwayFromZero), Least(("base_evasion_rating", 993), (OfEvasion, 20)));
    }

    [Fact]
    public void The_sheet_shows_the_rating_and_the_chance()
    {
        var s = InWorld((OfEvasion, 20), ("base_evasion_rating", 993));
        var sheet = ((List<(uint Key, int Value)>)WornStats.Call(s, "SheetDefencesLocked", 1.0)!).ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal((200, 29, 40), (sheet[InstanceSessionPoe2.DeflectionKey], sheet[InstanceSessionPoe2.DeflectEstimateKey], sheet[InstanceSessionPoe2.DamageDeflectedKey]));
    }
}
