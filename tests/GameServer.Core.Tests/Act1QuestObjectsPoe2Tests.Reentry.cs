using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class Act1QuestObjectsPoe2Tests
{
    private static InstanceSessionPoe2 RedVale(IEnumerable<string> flags, bool saved = false) =>
        new(new PlayerObjectPoe2(200, 200, 100), itemTypes: CarriedTypes, quests: CarryQuests, questFlags: flags,
            items: saved ? [new SavedItem(1, 0, 0, CarriedTypes[Poe2QuestObjects.Runes[0]].Hash, 1)] : [],
            serverObjects: [.. Enumerable.Range(0, 3).Select(i => Poe2ServerObjects.Of(ObeliskType, 210 + i, 200))]);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Reentry_recovers_only_activated_runes_and_still_requires_pickup(int count)
    {
        var first = RedVale([]);
        first.Handle(AreaGenerated, 0);
        for (int i = 0; i < count; i++) Use(first, (uint)(0x1003 - i), 5 * i);
        Assert.Equal(count, first.GroundItems.Count);
        var next = RedVale(first.QuestFlags);
        var entry = next.Handle(AreaGenerated, 0);
        Assert.Equal(first.QuestFlags.Order(), next.QuestFlags.Order());
        Assert.Equal(count, next.GroundItems.Count);
        for (int i = 0; i < count; i++)
        {
            var drop = Assert.Single(next.GroundItems, e => e.Value.Item.TypeHash == Types[Poe2QuestObjects.Runes[i]].Hash);
            Assert.Contains(InstanceProtocolPoe2.CreateObject(drop.Key,
                InstanceEntities.ObjectTypeHash(WorldItemObjectPoe2.MetadataPath), drop.Value.Blob()), entry);
            Assert.DoesNotContain(ArtifactHeld[i], next.QuestFlags);
            Use(next, drop.Key, 5 * i);
            Assert.Contains(ArtifactHeld[i], next.QuestFlags);
        }
        Assert.Empty(next.GroundItems);
        Assert.Equal(count, next.MainInventory.Count);
        var picked = RedVale(next.QuestFlags);
        picked.Handle(AreaGenerated, 0);
        Assert.Empty(picked.GroundItems);
    }

    [Fact]
    public void Held_saved_or_forged_runes_are_not_reissued()
    {
        var partial = RedVale([.. Poe2QuestObjects.ObeliskFlags, ArtifactHeld[1]], saved: true);
        partial.Handle(AreaGenerated, 0);
        Assert.Equal(Types[Poe2QuestObjects.Runes[2]].Hash, Assert.Single(partial.GroundItems.Values).Item.TypeHash);
        partial.EnterWorld();
        Assert.Single(partial.GroundItems);
        var forged = RedVale([.. Poe2QuestObjects.ObeliskFlags, Forged]);
        forged.Handle(AreaGenerated, 0);
        Assert.Empty(forged.GroundItems);
    }

    [Fact]
    public void An_open_lute_box_recovers_an_unclaimed_lute_once_per_area_until_pickup()
    {
        InstanceSessionPoe2 Enter(IEnumerable<string> flags)
        {
            var resumed = Session(flags, [], [Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, flags.ToHashSet(), new Random(1))]);
            resumed.Handle(AreaGenerated, 0);
            return resumed;
        }
        var original = Enter([]);
        Use(original, original.ChestId(0));
        var next = Enter(original.QuestFlags);
        Assert.True(next.Chests[0].Opened);
        var drop = Assert.Single(next.GroundItems);
        Assert.Equal(Types[Lute].Hash, drop.Value.Item.TypeHash);
        Use(next, drop.Key);
        Assert.Contains("UnaLuteQuestHaveLute", next.QuestFlags);
        Assert.Empty(Enter(next.QuestFlags).GroundItems);
        Assert.Empty(Enter(["UnaLuteSeenLute", "UnaLuteQuestDeliveredLute"]).GroundItems);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("CraftingBenchToolsHeld", 0)]
    [InlineData(Poe2QuestObjects.BenchToolsUsed, 0)]
    public void Reentering_an_open_blacksmith_chest_never_repeats_ordinary_loot(string? flag, int count)
    {
        string tools = Poe2QuestObjects.BenchTools;
        string[] flags = flag is null ? [] : [flag];
        var box = Poe2QuestObjects.ChestOf(LuteboxType with { Id = Poe2QuestObjects.BlacksmithChest },
            210, 200, 0, flags.ToHashSet(), new Random(1));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [tools] = Type(tools, 0x5010) },
            quests: new Poe2Quests(["CraftingBenchToolsHeld", Poe2QuestObjects.BenchToolsUsed], [],
                questItems: new Dictionary<string, Poe2Quests.QuestItem> { [tools] = new("CraftingBenchToolsHeld", null) }),
            questFlags: flags, chests: [box], openedChests: [0]);
        session.Handle(AreaGenerated, 0);
        Assert.Equal(count, session.GroundItems.Count);
        Assert.All(session.GroundItems.Values, drop => Assert.Equal(0x5010u, drop.Item.TypeHash));
        Assert.Equal(flags, session.QuestFlags);
    }
    [Fact]
    public void Opening_an_offer_does_not_commit_its_taken_flag_even_if_listed_as_a_start_flag()
    {
        const string taken = "OminousAltarsQuestRewardTaken";
        var giver = FinnType with
        {
            Talk = [new(17, "QuestReward", Excludes: [taken], Start: ["CanopyQuestRewardSeen", taken], Offer: "TheOutcast")]
        };
        var session = Session([], [giver], window: true);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        session.Handle(Option(17), 3.5);
        Assert.Equal(2, session.RewardChoices.Count);
        Assert.Contains("CanopyQuestRewardSeen", session.QuestFlags);
        Assert.DoesNotContain(taken, session.QuestFlags);
        var cancelled = session.RewardChoices.First();
        session.Handle(Convert.FromHexString("00A400"), 4);
        Assert.Empty(session.RewardChoices);
        Use(session, 0x1001, 5);
        session.Handle(Option(17), 9);
        Assert.Equal(2, session.RewardChoices.Count);
        session.Handle(CtrlBuy(cancelled), 10);
        Assert.Empty(session.MainInventory);
        session.Handle(CtrlBuy(session.RewardChoices.First()), 11);
        Assert.Contains(taken, session.QuestFlags);
        Assert.Single(session.MainInventory);
    }

    [Fact]
    public void Final_letter_book_cannot_be_claimed_again_while_held()
    {
        const string book = "Metadata/Items/QuestItems/Gallows/Act2/FinalLetterSkillBook";
        const string seen = "FinalLetterRewardSeen", held = "FinalLetterSkillBookHeld", used = "FinalLetterSkillBookUsed";
        const string offer = "FindTheSuicideNote";
        var giver = FinnType with { Talk = [new(16, "QuestReward", Excludes: [used], Start: [seen], Offer: offer)] };
        var quests = new Poe2Quests([seen, held, used], [],
            questItems: new Dictionary<string, Poe2Quests.QuestItem> { [book] = new(held, used, "skill_book") },
            offers: [new(offer, null, [(book, 1, 1)], Direct: true)]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [book] = Type(book, 0x5011) },
            serverObjects: [Poe2ServerObjects.Of(giver, 210, 200)], quests: quests) { RewardWindow = true };
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        session.Handle(Option(16), 3.5);
        Assert.Single(session.MainInventory);
        Assert.Contains(held, session.QuestFlags);
        if (session.TalkingTo == 0) Use(session, 0x1001, 4);
        session.Handle(Option(16), 8);
        Assert.Single(session.MainInventory);
    }
}
