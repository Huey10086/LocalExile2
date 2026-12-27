using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;
using Higher = GameServer.Core.World.Poe2HigherTrials;

namespace GameServer.Core.Tests;

[Collection(nameof(LaterActsPoe2Tests))]
public sealed class TrialEconomyRouteTests : IDisposable
{
    private const string Pass = "local:sekhemas:ticket:8", Started = "Sanctum-KillBossEntered";
    private static readonly Poe2Areas.Area Lobby = new("G2_13", 6101, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Final = new(Higher.Zarokh, 6104, 75, [], Act: 2);
    private readonly Poe2Areas.Area[] _previous = [.. Poe2Areas.LaterActs];
    public TrialEconomyRouteTests() => Poe2Areas.ServeLaterActs([Lobby, Final]);
    public void Dispose() => Poe2Areas.ServeLaterActs(_previous);

    private static Session Enter(uint seed)
    {
        var prior = new[] { "HaveAscendancy", "AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3",
            "AscendancyDevice1Used", "AscendancyDevice2Used", "AscendancyDevice3Used", Started };
        var quests = new Poe2Quests([.. prior, "Sanctum-KillBossCompleted", "AscendancyPoints4", "AscendancyDevice4Used"], []);
        var tree = new Poe2PassiveTree(new Dictionary<ushort, Poe2PassiveTree.Node>(),
            new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1)],
            Enumerable.Range(1, 4).ToDictionary(i => $"AscendancyPoints{i}", i => 2));
        var guardian = Higher.Guardians(Final.Id).Single();
        var monsters = new List<Poe2Monster> { new(guardian, 1, 75,
            new MonsterObjectPoe2(210, 100, 60, MonsterObjectPoe2.BaseComponents)) { Placement = Higher.Slot(guardian) } };
        var rooms = new List<Poe2TrialRoom>();
        foreach (string kind in new[] { "endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual" })
        {
            int y = 200 + 200 * rooms.Count;
            var r = new Poe2TrialRoom(kind, (200, y), (220, y), [(220, y), (240, y)], [(230, y), (250, y), (270, y)])
                { RouteSeed = seed };
            foreach (var (cell, j) in r.Guards.Select((cell, j) => (cell, j)))
                monsters.Add(new Poe2Monster("Guard", 1, 75, new MonsterObjectPoe2(cell.X, cell.Y, 60, MonsterObjectPoe2.BaseComponents))
                    { Dormant = true, Placement = Poe2TrialRoom.Slot(rooms.Count, j) });
            rooms.Add(r);
        }
        var type = new Poe2Items.ItemType(Poe2Crafting.ExaltedOrb, 120, "Exalted Orb", 120, 1, 1, 5, 1,
            ["Base", "Stack"], MaxStack: 20);
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 100, ClassRow: 1), area: Final,
            monsters: monsters, quests: quests, questFlags: [.. prior, Pass], random: new Random(44),
            passives: [Poe2Passives.EncodeAscendancy(1)], exits: [new(320, 200, Lobby.Hash)],
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [type.Id] = type })
        {
            LaterActsTravel = true, TrialRoutesOn = true, TrialChallengesOn = true, SekhemasRewardLanding = (316, 200),
            TrialExpeditionsOn = true, TrialRooms = rooms, TrialBossEntry = (200, 100)
        };
        s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    [Theory]
    [InlineData(0u, "left")]
    [InlineData(72u, "right")]
    public void Complete_seven_rooms_then_actual_Zarokh_kill_and_single_claim_before_portal(uint seed, string path)
    {
        var s = Enter(seed);
        double now = 0;
        void Chat(string text) => s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId)
            .U8(0).WStr(text).U8(0).ToArray(), now += 0.05);
        void Stand((int X, int Y) p)
        {
            s.Walk.SetCell(p.X, p.Y, now += .1);
            s.Tick(now);
        }

        Assert.Null(s.LeavingTo);
        Assert.Equal(6, s.AscendancyPoints);
        var seen = new HashSet<int>();
        for (int n = 0; n < 7; n++)
        {
            int slot = s.CurrentTrialRoomIndex;
            Assert.True(seen.Add(slot));
            var room = s.TrialRooms[slot];
            if (room.Kind == "endure")
            {
                Stand(room.Objectives[1]);
                s.Tick(now += 31);
            }
            else if (room.Kind is "ritual" or "lair")
            {
                if (room.Kind == "lair") Stand(room.Centre);
                int first = 1 + s.TrialRooms.Take(slot).Sum(a => a.Guards.Count);
                for (int j = 0; j < room.Guards.Count; j++)
                    _ = s.DamageMonsterQuietly(first + j, 1000, now += .1).ToList();
                s.Tick(now += .1);
            }
            else foreach (var p in room.Objectives) Stand(p);
            Assert.True(s.TrialRoomResting);
            if (slot == 0) Assert.Equal(200, s.SekhemasWater);
            if (slot == 3) Chat("/sekhemas shop");
            int water = s.SekhemasWater;
            Chat("/sekhemas forge all");
            Assert.Equal(water, s.SekhemasWater);
            Chat("/trial " + (s.TrialPathOptions.Count < 2 ? "left" : path));
            Assert.False(s.TrialRoomResting);
            Chat("/sekhemas buy 2");
            Assert.Equal(water, s.SekhemasWater);
        }
        Assert.Equal(-1, s.CurrentTrialRoomIndex);
        Chat("/sekhemas chest gold 1");
        Assert.Empty(s.SavedItems);
        _ = s.DamageMonsterQuietly(0, 1000, now += .1).ToList();
        Assert.Equal((316, 200), s.Walk.Cell(now));
        Assert.Equal(6, s.AscendancyPoints);
        int keys = s.SekhemasKeys[2];
        Assert.True(keys >= 1);
        Chat("/sekhemas chest gold 1");
        Chat("/sekhemas chest gold 1");
        Assert.Single(s.SavedItems, item => item.TypeHash == 120 && item.Stack == 1);
        Assert.Equal(keys - 1, s.SekhemasKeys[2]);
        Assert.Contains(Pass, s.QuestFlags);
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}000000D2000000C8"), now += .1);
        s.Handle(InstanceCombatPoe2Tests.Release, now += .05);
        s.Tick(now += .4);
        Assert.Equal(Lobby.Hash, s.LeavingTo);
        Assert.DoesNotContain(Pass, s.QuestFlags);
        Assert.Equal(8, s.AscendancyPoints);
        Assert.Equal(0, s.SekhemasWater);
    }
}
