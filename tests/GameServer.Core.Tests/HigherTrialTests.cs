using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Higher = GameServer.Core.World.Poe2HigherTrials;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

[Collection(nameof(LaterActsPoe2Tests))]
public sealed class HigherTrialTests : IDisposable
{
    private const string Start = "Sanctum-KillBossEntered", Twin = "Sanctum-KillBossCompleted";
    private static readonly Poe2Areas.Area Home = new("G2_13", 6101, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Second = new(Higher.Twins, 6102, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Third = new(Higher.Ashar, 6103, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Final = new(Higher.Zarokh, 6104, 22, [], Act: 2);
    private static readonly string[] FirstTwo = ["HaveAscendancy", "AscendancyPoints1", "AscendancyPoints2",
        "AscendancyDevice1Used", "AscendancyDevice2Used"];
    private static readonly Poe2Quests Quests = new([.. FirstTwo, Start, Twin, "AscendancyPoints3", "AscendancyPoints4",
        "AscendancyDevice3Used", "AscendancyDevice4Used"], []);
    private static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1)],
        Enumerable.Range(1, 4).ToDictionary(i => $"AscendancyPoints{i}", i => 2));
    private readonly Poe2Areas.Area[] _prior = [.. Poe2Areas.LaterActs];
    private string[] _flags = [.. FirstTwo];
    private byte _class = 1;

    public HigherTrialTests() => Poe2Areas.ServeLaterActs([Home, Second, Third, Final]);
    public void Dispose() => Poe2Areas.ServeLaterActs(_prior);

    private Session Enter(Poe2Areas.Area area, string? defect = null)
    {
        var monsters = Higher.Guardians(area.Id).Select((v, i) =>
            new Poe2Monster(v, 1, 22, new MonsterObjectPoe2(240 + i, 200, 60, MonsterObjectPoe2.BaseComponents))
            { Placement = defect == "foreign" ? "elsewhere" : Higher.Slot(v) }).ToList();
        if (defect == "missing") monsters.RemoveAt(0);
        if (defect == "duplicate") monsters.Add(monsters[0]);
        var device = new ServerObjectPoe2("Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDevice",
            200, 200, ["Positioned", "InteractionAction"]);
        var s = new Session(new PlayerObjectPoe2(201, 200, Life: 1000, Mana: 30, ClassRow: 1), area: area,
            quests: Quests, questFlags: _flags, onQuestFlags: f => _flags = [.. f],
            passives: _class == 0 ? [] : [Poe2Passives.EncodeAscendancy(_class)], monsters: monsters,
            exits: [new(320, 200, area == Second ? Third.Hash : Home.Hash)],
            serverObjects: area == Home ? [device] : [])
            { TrialRoutesOn = true, TrialChallengesOn = defect != "off", LaterActsTravel = true,
                SekhemasRewardLanding = defect == "landing" ? null : (316, 200) };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    private static void Click(Session s, uint target, double at = 1)
    {
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{target:X8}000000D2000000C8"), at);
        s.Handle(InstanceCombatPoe2Tests.Release, at + 0.05);
        s.Tick(at + 0.4);
    }

    private void Shrine(ushort? next)
    {
        var home = Enter(Home);
        Click(home, home.ServerObjectId(0));
        Assert.Equal(next, home.LeavingTo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Both_sentinels_then_Ashar_and_Zarokh_require_separate_portals_and_cap_at_eight(int first)
    {
        Shrine(Second.Hash);
        var twins = Enter(Second);
        _ = twins.DamageMonsterQuietly(first, 300, 1).ToList();
        Assert.DoesNotContain(Twin, _flags);
        Assert.Null(twins.LeavingTo);
        _ = twins.DamageMonsterQuietly(1 - first, 300, 2).ToList();
        Assert.Equal(4, twins.AscendancyPoints);
        Click(twins, twins.ExitId(0), 3);
        Assert.Equal(Third.Hash, twins.LeavingTo);
        Assert.Contains(Twin, _flags);
        Finish(Third, 4);
        Shrine(Final.Hash);
        Finish(Final, 6);
        Shrine(null);
        Assert.Equal(8, Enter(Home).AscendancyPoints);
        Assert.DoesNotContain(Start, _flags);
        Assert.DoesNotContain(Twin, _flags);
        Assert.Equal(4, _flags.Count(f => f.StartsWith("AscendancyPoints")));
        void Finish(Poe2Areas.Area area, int current)
        {
            var session = Enter(area);
            _ = session.DamageMonsterQuietly(0, 300, 1).ToList();
            Assert.Equal(current, session.AscendancyPoints);
            Click(session, session.ExitId(0), 2);
            Assert.Equal(Home.Hash, session.LeavingTo);
            Assert.Equal(current + 2, session.AscendancyPoints);
            Click(session, session.ExitId(0), 3);
            Assert.Equal(current + 2, session.AscendancyPoints);
        }
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [InlineData("landing")]
    [InlineData("no admission")]
    [InlineData("wrong stage")]
    public void A_stale_or_incomplete_encounter_returns_without_credit(string defect)
    {
        if (defect != "no admission") _flags = [.. _flags, Start];
        var s = Enter(defect == "wrong stage" ? Third : Second, defect);
        Assert.Equal(Home.Hash, s.LeavingTo);
        Assert.Equal(4, s.AscendancyPoints);
        Assert.DoesNotContain(Start, _flags);
        Assert.DoesNotContain(Twin, _flags);
    }

    [Fact]
    public void Disabling_challenges_or_missing_a_prior_receipt_or_class_prevents_admission()
    {
        var off = Enter(Home, "off");
        Click(off, off.ServerObjectId(0));
        Assert.Null(off.LeavingTo);
        foreach (var flag in FirstTwo)
        {
            _flags = [.. FirstTwo.Except([flag])];
            Shrine(null);
        }
        _flags = [.. FirstTwo];
        _class = 0;
        Shrine(null);
        Assert.DoesNotContain(Start, _flags);
    }

    [Fact]
    public void A_failed_first_floor_can_return_without_reaching_the_locked_reward_portal()
    {
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 200, Mana: 70, ClassRow: 1),
            area: new Poe2Areas.Area("Sanctum_1", 6100, 22, [], Act: 2), quests: Quests, questFlags: [])
            { TrialRoutesOn = true, TrialChallengesOn = true, LaterActsTravel = true };
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        Assert.Null(s.LeavingTo);
        s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/trial leave").U8(0).ToArray(), 1);
        Assert.Equal(Home.Hash, s.LeavingTo);
        Assert.Equal(0, s.AscendancyPoints);
    }

    [Fact]
    public void Abandon_discards_half_a_room_and_a_late_kill_cannot_revive_it()
    {
        Shrine(Second.Hash);
        var s = Enter(Second);
        _ = s.DamageMonsterQuietly(0, 300, 1).ToList();
        s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/trial leave").U8(0).ToArray(), 2);
        Assert.Equal(Home.Hash, s.LeavingTo);
        _ = s.DamageMonsterQuietly(1, 300, 3).ToList();
        Assert.DoesNotContain(Start, _flags);
        Assert.DoesNotContain(Twin, _flags);
        Assert.Equal(4, s.AscendancyPoints);
        Shrine(Second.Hash);
    }
}
