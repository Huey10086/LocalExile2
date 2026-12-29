using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the official server gave for single kills (28 Dec, 1.0.1), and what else grows or fills by its recording.</summary>
public class RecordedExperiencePoe2Tests
{
    // Her level, the monster's, the table's experience, the variety's percent, the rarity's factor, what came.
    [Theory]
    [InlineData(3, 2, 18, 100, 1, 15)]
    [InlineData(4, 2, 18, 100, 1, 9)]
    [InlineData(4, 2, 18, 65, 1, 5)]
    [InlineData(6, 5, 31, 90, 1, 24)]
    [InlineData(6, 5, 31, 100, 3.5, 96)]
    [InlineData(8, 7, 57, 125, 1, 64)]
    [InlineData(8, 7, 57, 100, 3.5, 180)]
    [InlineData(13, 12, 181, 65, 1, 109)]
    [InlineData(13, 12, 181, 120, 1, 202)]
    [InlineData(13, 12, 181, 150, 3.5, 883)]
    [InlineData(14, 13, 219, 120, 3.5, 857)]
    [InlineData(12, 12, 181, 150, 7.5, 2032)]
    [InlineData(13, 12, 181, 115, 7.5, 1454)]
    [InlineData(1, 1, 17, 100, 1, 17)]
    public void A_kill_gives_what_was_recorded(int player, int monster, int table, int percent, double rarity, int gain) =>
        Assert.Equal((uint)gain, Progression.RecordedExperience(table, percent, rarity, 0, player, monster));

    [Theory]
    [InlineData(75, 81)]
    [InlineData(120, 130)]
    [InlineData(150, 163)]
    public void A_box_of_19_percent_effectiveness_makes_its_guards_worth_9_percent_more(int plain, int gain) =>
        Assert.Equal((uint)gain, Progression.RecordedExperience(plain, 100, 1, 19, 5, 5));

    // One that a ritual altar called again; 577 is a magic one's whole gain at her level.
    [Theory]
    [InlineData(577, 0.4, 230)]
    [InlineData(5, 0.6, 3)]
    [InlineData(577, 0, 0)]
    public void One_called_again_gives_its_share_cut(uint whole, double share, uint gain) => Assert.Equal(gain, Progression.CutExperience(whole, share));

    [Theory]
    [InlineData(1, 5)]       // the data's own
    [InlineData(2, 7.5)]
    [InlineData(3, 10)]      // seen once
    public void A_rare_is_worth_more_with_more_affixes(int affixes, double factor)
    {
        var mod = new Poe2MonsterRarity.Mod("M", 1, "", true, 1, [], [], [], false);
        var rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], new Dictionary<string, int> { ["monster_slain_experience_+%"] = 400 }) { Affixes = [.. Enumerable.Repeat(mod, affixes)] };
        Assert.Equal(factor, Poe2MonsterRarity.ExperienceFactor(rolled));
        Assert.Equal(3.5, Poe2MonsterRarity.ExperienceFactor(rolled with { Rarity = MonsterRarity.Magic, Stats = new Dictionary<string, int> { ["monster_slain_experience_+%"] = 250 } }));
    }

}
