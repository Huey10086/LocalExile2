using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skills whose weapon is a shield (gems.json "weapon", "attackTimeMs").</summary>
public class ShieldSkillsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind);

    static List<Poe2Items.ItemType> Bases(params int[] wieldables) => [.. PresetWorldPoe2.Items.Values
        .Where(t => t.Wieldable is int w && wieldables.Contains(w) && Poe2Items.IsGearBase(t) && Item.CanSerialize(t.Components)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row)];

    // The life one use takes from the monsters beside the player.
    static double Lost(string skill, params string[] worn)
    {
        const int life = 1_000_000;
        var gem = Gem(skill);
        List<Poe2Monster> monsters = [.. new[] { (206, 200), (206, 203) }.Select(c => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(c.Item1, c.Item2, life, MonsterObjectPoe2.BaseComponents)))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new SavedGem(gem.Hash, 1, 0)], monsters);
        foreach (string id in worn) s.Arrange("wear", 0.01, id);
        s.Arrange("mana", 0.01, "on");
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 6, 0), 0.5);
        s.Handle(Convert.FromHexString("01AC00"), 0.6);
        for (double t = 0.6; t < 4; t += 1 / 30.0) s.Tick(t);
        return Enumerable.Range(0, monsters.Count).Sum(i => (double)life - s.MonsterLife(i));
    }

    [Theory]
    [InlineData("Shield Charge")]
    [InlineData("Resonating Shield")]
    public void A_shield_skill_hits_with_the_shield_and_not_with_the_weapon(string skill)
    {
        if (!Ready) return;
        var maces = Bases(5);
        var shields = Bases(12);
        string light = maces[0].Id, heavy = maces[^1].Id, small = shields[0].Id, large = shields[^1].Id;
        Assert.Equal(0, Lost(skill, light));
        double hit = Lost(skill, light, small);
        Assert.True(hit > 0, "no damage");
        Assert.Equal(hit, Lost(skill, heavy, small));
        Assert.True(Lost(skill, light, large) > hit, "the shield's armour adds nothing");
    }

    [Theory]
    [InlineData("Shield Charge", 600)]
    [InlineData("Resonating Shield", 800)]
    [InlineData("Shield Wall", 1000)]
    public void The_record_carries_the_skills_own_attack_time(string skill, int ms)
    {
        if (!Ready) return;
        var gem = Gem(skill);
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.WeaponStats(50, 90, 1450, 20), Poe2StartingSkills.WeaponSetOneSource);
        var stats = InstanceGemsPoe2.OwnHand(gem, gem.At(1)!.Combat, hand)!.Stats!.ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal(ms, stats[Poe2StartingSkills.MainHandTotalBaseAttackDurationMs]);
        Assert.Equal(ms, stats[Poe2AttackTime.OffHandTotalBaseAttackDurationStat]);
    }
}
