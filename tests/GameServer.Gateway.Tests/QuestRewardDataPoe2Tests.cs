using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The permanent quest rewards in the installed quests.json (without it these tests return).</summary>
public class QuestRewardDataPoe2Tests
{
    static readonly Poe2Quests Quests = Poe2Quests.Load();

    // 1.0's QuestStaticRewards rows hold stand-in stats; quests.py takes the reward from the item's text instead.
    [Fact]
    public void No_reward_is_a_stand_in_stat()
    {
        if (Quests.FlagCount == 0) return;
        Assert.Empty(Quests.PassiveRewards.Where(r => (r.Value.Stats ?? []).Any(s => s.Id is "number_of_broken_faces" or "dummy_stat_display_nothing"))
            .Select(r => r.Key));
        Assert.DoesNotContain(Quests.PassiveRewards.Values, r => r is { Points: 0, WeaponSetPoints: 0 } && (r.Stats is null || r.Stats.Count == 0));
    }

    [Theory]
    [InlineData("SpiritDraught1Used", "base_spirit", 30)]
    [InlineData("ManorGargoyleUsed", "base_maximum_life", 20)]
    public void A_quest_item_grants_what_its_text_says(string flag, string stat, int value)
    {
        if (Quests.FlagCount == 0) return;
        var given = Assert.Single(Quests.RewardStats([flag]));
        Assert.Equal((stat, value), (given.Id, given.Value));
    }

    // Rewards are read from the flags at every entry, so a character that used the item before gets them at its next login.
    [Fact]
    public void A_character_that_has_the_flags_has_the_rewards_from_its_next_login()
    {
        if (Quests.FlagCount == 0) return;
        InstanceSessionPoe2 Login(params string[] flags) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6),
            quests: Quests, questFlags: flags);
        var (before, after) = (Login(), Login("SpiritDraught1Used", "ManorGargoyleUsed"));
        uint spirit = Assert.Single(Quests.RewardStats(["SpiritDraught1Used"])).Key;

        Assert.Equal(before.Sheet.MaximumLife + 20, after.Sheet.MaximumLife);
        Assert.Contains((spirit, 30), after.Sheet.Stats);
        Assert.DoesNotContain(before.Sheet.Stats, s => s.Key == spirit);
    }

    // What Auth answers at the login: the reward's item is looked for in the backpack, the stash and the guild stash.
    [Fact]
    public void A_character_enters_without_the_held_flag_of_a_reward_that_is_nowhere()
    {
        var quests = new Poe2Quests(["Held"], [], offers: [new("Letter", null, [("Book", 1, 1)], Direct: true)],
            questItems: new Dictionary<string, Poe2Quests.QuestItem> { ["Book"] = new("Held", "Used") });
        var types = new Dictionary<string, Poe2Items.ItemType> { ["Book"] = new("Book", 1, "Book", 0x77, 1, 1, 1, 1, ["Base", "Quest"]) };
        List<SavedItem> none = [], book = [new(1, 0, 0, 0x77, 1)];
        IReadOnlyList<string> Flags(List<SavedItem>? items, List<SavedItem>? stash, List<SavedItem>? guild) => Program.Poe2TicketFlags(
            new ControlResponse { QuestFlags = ["Held", "Met-Una"], Items = items, Stash = stash, GuildStash = guild }, quests, types);

        Assert.Equal(["Met-Una"], Flags(none, none, null));
        foreach (var flags in (IReadOnlyList<string>[])[Flags(book, none, none), Flags(none, book, none), Flags(none, none, book), Flags(null, none, none), Flags(none, null, none)])
            Assert.Equal(["Held", "Met-Una"], flags);
    }
}
