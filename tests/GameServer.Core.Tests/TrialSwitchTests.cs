using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class TrialSwitchTests
{
    const string Key = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    const string Held = "SanctumIntroNewHaveQuestTexts", Used = "SanctumDeleteQuestKey";

    [Theory]
    [InlineData(Key, Held, Used, true)]
    [InlineData(Key, Held, Used, false)]
    [InlineData(Poe2ChaosTrial.Key, Poe2ChaosTrial.Held, Poe2ChaosTrial.Consumed, true)]
    [InlineData(Poe2ChaosTrial.Key, Poe2ChaosTrial.Held, Poe2ChaosTrial.Consumed, false)]
    public void Rejoining_with_a_key_counts_it_unless_trials_reserve_it_for_the_lobby(
        string key, string held, string used, bool cursor)
    {
        const uint hash = 123;
        var types = new Dictionary<string, Poe2Items.ItemType> { [key] = new(key, 1, "Key", hash, 1, 1, 1, 1, ["Base", "Quest"]) };
        var quests = new Poe2Quests([held, used], [], questItems: new Dictionary<string, Poe2Quests.QuestItem> { [key] = new(held, used) });
        uint bag = InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow);
        SavedItem item = new(cursor ? InstanceItemsPoe2.CursorInventoryId : bag, 0, 0, hash, 1);
        var writes = new List<IReadOnlyCollection<string>>();
        InstanceSessionPoe2 Enter(string[] flags, TrialModePoe2 mode = TrialModePoe2.Off) => new(
            new PlayerObjectPoe2(200, 200, Life: 80, Mana: 70),
            area: new Poe2Areas.Area(key == Key ? "G2_13" : Poe2ChaosTrial.Airlock, 123, 22, [], Act: key == Key ? 2 : 3),
            items: [item], itemTypes: types, quests: quests, questFlags: flags, onQuestFlags: writes.Add, trialMode: mode)
            { LaterActsTravel = true };

        var rejoined = Enter([]);
        Assert.Single(rejoined.MainInventory);
        Assert.Contains(held, rejoined.QuestFlags);
        Assert.Contains(held, Assert.Single(writes));
        Assert.DoesNotContain(held, Enter([used]).QuestFlags);
        Assert.DoesNotContain(held, Enter([], TrialModePoe2.Campaign).QuestFlags);
        var lobby = Enter([], TrialModePoe2.Encounter);
        lobby.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        Assert.DoesNotContain(held, lobby.QuestFlags);
        Assert.Single(writes);

        // The basic trial switch reserves both keys, even without the optional challenges or expeditions.
        var recover = new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/trial recover").U8(0).ToArray();
        lobby.Handle(recover, 1);
        lobby.Handle(recover, 2);
        Assert.Contains(held, lobby.QuestFlags);
        Assert.DoesNotContain(used, lobby.QuestFlags);
        Assert.Single(lobby.MainInventory);
        Assert.Equal(2, writes.Count);
        Assert.Contains(held, writes[^1]);
    }

    [Fact]
    public void The_quest_catalog_alone_does_not_serve_trial_devices()
    {
        string[] devices =
        [
            "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDevice",
            "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDeviceDummy",
            "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumMapDevice",
            "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumAscendancyDeviceFloor1",
            "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumEncounterTimerLever",
            "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumGenericLever",
            "Metadata/Terrain/Leagues/Sanctum/Objects/SanctumProxGoal",
            "Metadata/Monsters/MarakethSanctumTrial/Hazards/HourglassLethal",
            "Metadata/Monsters/MarakethSanctumTrial/Hazards/PortalRitual",
        ];
        var quest = devices.Append(Poe2QuestObjects.Obelisk).ToDictionary(id => id, id => new Poe2ServerObjects.ObjectType(id, ["Positioned"]));
        var other = new Dictionary<string, Poe2ServerObjects.ObjectType> { [devices[0]] = quest[devices[0]] };
        Assert.Equal([Poe2QuestObjects.Obelisk], Poe2QuestObjects.Merge(other, quest).Keys);
        // The client makes the gauntlets' goal itself: never sent.
        Assert.Equal(quest.Keys.Where(k => !k.EndsWith("/SanctumProxGoal")).Order(), Poe2QuestObjects.Merge(other, quest, trials: true).Keys.Order());
    }
}
