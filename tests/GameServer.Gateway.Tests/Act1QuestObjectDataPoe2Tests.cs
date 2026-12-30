using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The Act 1 quest objects on the extracted game data (data/poe2, not in the repository: without it these tests
/// have nothing to run on and return).</summary>
public class Act1QuestObjectDataPoe2Tests
{
    static readonly IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Quest = Poe2QuestObjects.Load();
    static readonly IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Types = Poe2QuestObjects.Merge(Poe2ServerObjects.Load(), Quest, desertedPost: true);

    // With the later acts' file, as the Gateway has it (Program.Poe2LaterActs.cs): whom Act 5's and 6's points bring is there.
    static readonly IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> AllActs = Types.Values
        .Concat(Poe2ServerObjects.LoadLater().Where(t => !Types.ContainsKey(t.Id))).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Every_quest_object_the_catalogue_names_can_be_created()
    {
        if (Quest.Count == 0) return;
        Assert.Empty(Poe2QuestObjects.NotCreated(Poe2QuestObjects.ObjectTypes, AllActs));
        // And every row of the file, named by the catalogue or not.
        Assert.DoesNotContain(Quest.Values, t => Poe2ServerObjects.LeftOut(t) is not null);
        foreach (string id in Poe2QuestObjects.ObjectTypes)
        {
            var notes = new List<string>();
            var made = Assert.Single(Poe2ServerObjects.InArea([new(id, null, null, 10, 10, 0)], AllActs, notes));
            Assert.Empty(notes);
            Assert.NotEmpty(made.Blob());
        }
    }

    [Fact]
    public void Every_quest_chest_can_be_created()
    {
        var chests = Poe2Chests.Load();
        if (chests.Types.Count == 0) return;
        foreach (string id in Poe2QuestObjects.Chests.Keys)
        {
            Assert.True(chests.Types.TryGetValue(Poe2QuestObjects.ChestTemplate(id), out var type), id);
            Assert.True(Poe2Chests.Writable(type), id);
        }
    }

    [Fact]
    public void The_grim_tangle_point_and_una_wait_for_the_flag_of_the_object_files()
    {
        if (Quest.Count == 0) return;
        var point = Quest[Poe2QuestObjects.SummonAllyGrimTangle];
        Assert.Equal(Poe2QuestObjects.GrimTangleSummonFlag, Assert.Single(point.Rules, r => r.State == "initial_hide" && r.Value == 0).Flag);
        Assert.Equal(Poe2QuestObjects.GrimTangleSummonFlag, Quest[Poe2QuestObjects.UnaGrimTangle].BaseEvents?.SerialisationStartFlag);
        Assert.Contains(Quest[Poe2QuestObjects.UnaGrimTangle].Talks.Values, t => t.Requires?.Contains(Poe2QuestObjects.GrimTangleSummonFlag) == true
            && t.DelayedFlags.Contains(("GrimTangleRootsUnblocked", 8.0)));

        var flags = new HashSet<string> { Poe2QuestObjects.GrimTangleSummonFlag };
        Assert.True(Poe2QuestObjects.CanSummon(Poe2ServerObjects.Of(point, 0, 0).ForFlags(flags), flags));
        Assert.False(Poe2QuestObjects.CanSummon(Poe2ServerObjects.Of(point, 0, 0), new HashSet<string>()));
    }

    [Fact]
    public void Each_recoverable_quest_item_has_its_flags()
    {
        var quests = Poe2Quests.Load();
        if (quests.FlagCount == 0) return;
        foreach (string item in Poe2QuestObjects.Runes)
        {
            Assert.NotNull(quests.QuestItemOf(item)?.Used);
            Assert.True(quests.HadItem(item, new HashSet<string> { quests.QuestItemOf(item)!.Held }));
        }
        // "Done" is the item had, by the item's own flags; a box only seen is not.
        foreach (var chest in Poe2QuestObjects.Chests.Values)
        {
            if (chest.Drop is not { } drop) continue;   // the Blacksmith's Chest: Poe2GemRewards
            var item = quests.QuestItemOf(drop)!;
            Assert.Contains(item.Held, chest.DoneFlags);
            Assert.Empty(chest.DoneFlags.Intersect(chest.Flags));
        }
    }
}
