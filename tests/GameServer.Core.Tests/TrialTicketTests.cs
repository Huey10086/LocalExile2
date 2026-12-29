using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Higher = GameServer.Core.World.Poe2HigherTrials;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public sealed class TrialTicketTests : SharedState
{
    private const string Six = "local:sekhemas:ticket:6", Eight = "local:sekhemas:ticket:8";
    private static readonly Poe2Areas.Area Home = new("G2_13", 6101, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Twins = new(Higher.Twins, 6102, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Ashar = new(Higher.Ashar, 6103, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Zarokh = new(Higher.Zarokh, 6104, 22, [], Act: 2);
    private static readonly string[] FirstTwo = ["HaveAscendancy", "AscendancyPoints1", "AscendancyPoints2",
        "AscendancyDevice1Used", "AscendancyDevice2Used"];
    private static readonly string[] Known = [.. FirstTwo, "Sanctum-KillBossEntered", "Sanctum-KillBossCompleted",
        "AscendancyPoints3", "AscendancyPoints4", "AscendancyDevice3Used", "AscendancyDevice4Used"];
    private static readonly Poe2Quests Quests = new(Known, []);
    private static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1)],
        Enumerable.Range(1, 4).ToDictionary(i => $"AscendancyPoints{i}", i => 2));
    private string[] _flags = [.. FirstTwo];
    private readonly Scope _scope = new();

    private sealed class Scope : ITrialSaveScopePoe2
    {
        public int Writes;
        public bool Saving;
        public T SaveTrial<T>(Func<T> mutation)
        {
            Saving = true;
            try { return mutation(); }
            finally { Saving = false; }
        }
    }

    public TrialTicketTests() => Poe2Areas.ServeLaterActs([Home, Twins, Ashar, Zarokh]);

    private Session Field(byte level, MonsterRarity rarity = MonsterRarity.Rare, string id = "G5_1",
        bool drops = true, bool town = false, Poe2Quests? table = null, Poe2Waystones.MapRun? run = null)
    {
        var monsters = Enumerable.Range(0, 2).Select(i => new Poe2Monster("Metadata/Monsters/Test", 1, 85,
            new MonsterObjectPoe2(210 + i, 200, 60, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })).ToList();
        var s = new Session(new PlayerObjectPoe2(201, 200, Life: 1000, Mana: 30, ClassRow: 1),
            area: new Poe2Areas.Area(id, 6140, level, [], Town: town, Act: 5),
            quests: table ?? Quests, questFlags: _flags, onQuestFlags: flags =>
            {
                if (_scope.Saving) _scope.Writes++;
                _flags = [.. flags];
            }, passives: [Poe2Passives.EncodeAscendancy(1)], monsters: monsters, trialMode: TrialModePoe2.Campaign)
            { TrialTicketDrops = drops, TrialSaves = _scope, LaterActsTravel = true, MapRun = run };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    private static void Kill(Session s, int monster = 0) => _ = s.DamageMonsterQuietly(monster, 300, 1 + monster).ToList();

    private ushort? Shrine()
    {
        var device = new ServerObjectPoe2("Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDevice",
            200, 200, ["Positioned", "InteractionAction"]);
        var s = new Session(new PlayerObjectPoe2(201, 200, Life: 1000, Mana: 30, ClassRow: 1),
            area: Home, quests: Quests, questFlags: _flags, onQuestFlags: flags => _flags = [.. flags],
            passives: [Poe2Passives.EncodeAscendancy(1)], serverObjects: [device], trialMode: TrialModePoe2.Encounter)
            { TrialChallengesOn = true, TrialExpeditionsOn = true, LaterActsTravel = true };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ServerObjectId(0):X8}000000D2000000C8"), 1);
        s.Handle(InstanceCombatPoe2Tests.Release, 1.05);
        s.Tick(1.4);
        return s.LeavingTo;
    }

    [Theory]
    [InlineData(60, MonsterRarity.Rare)]
    [InlineData(75, MonsterRarity.Unique)]
    public void A_single_local_pass_survives_reloading_and_allows_only_the_next_trial(byte level, MonsterRarity rarity)
    {
        Assert.Null(Shrine());
        var world = Field(level, rarity);
        _ = world.DamageMonsterQuietly(0, 10, 0.1).ToList();
        Assert.DoesNotContain(Six, _flags);
        Kill(world);
        Kill(world, 1);
        Kill(Field(level));
        Assert.Contains(Six, _flags);
        Assert.DoesNotContain(Eight, _flags);
        Assert.Equal(1, _scope.Writes);
        Assert.Equal(Quests.FlagRows(FirstTwo), Quests.FlagRows(_flags));
        Assert.Empty(world.MainInventory);
        Assert.Equal(Twins.Hash, Shrine());
        Assert.Contains(Six, _flags);
    }

    [Fact]
    public void The_fourth_pair_requires_an_area_level_of_at_least_75_and_the_correct_pass()
    {
        _flags = [.. FirstTwo, "AscendancyDevice3Used", "AscendancyPoints3", Six];
        Assert.Null(Shrine());
        Kill(Field(74));
        Assert.DoesNotContain(Eight, _flags);
        Kill(Field(75, MonsterRarity.Unique));
        Assert.Contains(Eight, _flags);
        Assert.Equal(Zarokh.Hash, Shrine());
        Assert.Contains(Eight, _flags);
    }

    [Theory]
    [InlineData(65, 75, true)]
    [InlineData(80, 74, false)]
    public void Waystone_level_overrides_base_area_in_both_directions(byte areaLevel, int runLevel, bool earned)
    {
        _flags = [.. FirstTwo, "AscendancyDevice3Used", "AscendancyPoints3"];
        Kill(Field(areaLevel, run: new Poe2Waystones.MapRun(10, runLevel)));
        Assert.Equal(earned, _flags.Contains(Eight));
        Assert.Equal(earned ? 1 : 0, _scope.Writes);
    }

    [Fact]
    public void A_pass_is_kept_across_rooms_and_the_twins_portal_then_spent_in_the_award_snapshot()
    {
        Kill(Field(60));
        Assert.Equal(Twins.Hash, Shrine());
        Finish(Twins, Ashar, Six, earn: 0);
        Assert.Contains(Six, _flags);
        Finish(Ashar, Home, Six, earn: 3);
        Assert.DoesNotContain(Six, _flags);
        Kill(Field(75));
        Assert.Equal(Zarokh.Hash, Shrine());
        Finish(Zarokh, Home, Eight, earn: 4);
        Assert.DoesNotContain(Eight, _flags);
        Assert.Equal(8, Field(85).AscendancyPoints);
    }

    private readonly SekhemasCarryPoe2 _carry = new();

    [Fact]
    public void Lost_twins_run_keeps_ticket_and_cannot_restart_at_Ashar_with_fresh_honour()
    {
        Kill(Field(60));
        Assert.Equal(Twins.Hash, Shrine());
        Finish(Twins, Ashar, Six, earn: 0);
        Finish(Ashar, Home, Six, earn: 0, interrupted: true);
        Assert.Contains(Six, _flags);
        Assert.DoesNotContain("AscendancyPoints3", _flags);
        Assert.Equal(Twins.Hash, Shrine());
    }

    private void Finish(Poe2Areas.Area area, Poe2Areas.Area next, string ticket, int earn, bool interrupted = false)
    {
        string[] kinds = ["endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual"];
        var rooms = kinds.Select((kind, n) => new Poe2TrialRoom(kind, (500, 500 + n * 100), (510, 500 + n * 100),
            [(510, 500 + n * 100), (520, 500 + n * 100)], [(530, 500 + n * 100)])).ToArray();
        var monsters = Higher.Guardians(area.Id).Select((v, i) =>
            new Poe2Monster(v, 1, 22, new MonsterObjectPoe2(240 + i, 200, 60, MonsterObjectPoe2.BaseComponents))
            { Placement = Higher.Slot(v) }).ToList();
        int bosses = monsters.Count;
        for (int i = 0; i < rooms.Length; i++)
            foreach (var (p, j) in rooms[i].Guards.Select((p, j) => (p, j)))
                monsters.Add(new Poe2Monster("Metadata/Monsters/Test", 1, 22,
                    new MonsterObjectPoe2(p.X, p.Y, 60, MonsterObjectPoe2.BaseComponents))
                    { Placement = Poe2TrialRoom.Slot(i, j), Dormant = true });
        var writes = new List<string[]>();
        var s = new Session(new PlayerObjectPoe2(500, 500, Life: 1000, Mana: 30, ClassRow: 1),
            area: area, quests: Quests, questFlags: _flags, onQuestFlags: flags =>
            {
                _flags = [.. flags];
                if (_scope.Saving) writes.Add(_flags);
            }, passives: [Poe2Passives.EncodeAscendancy(1)], monsters: monsters,
            exits: [new(320, 200, next.Hash)], trialMode: TrialModePoe2.Encounter)
            { TrialChallengesOn = true, TrialExpeditionsOn = true, LaterActsTravel = true,
                SekhemasCarry = interrupted ? null : _carry, TrialSaves = _scope, TrialRooms = rooms, TrialBossEntry = (205, 200), SekhemasRewardLanding = (316, 200) };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        if (interrupted)
        {
            Assert.Equal(Home.Hash, s.LeavingTo);
            Assert.Equal(0, s.SekhemasHonour);
            return;
        }
        Assert.Null(s.LeavingTo);
        double now = 0;
        int guard = bosses;
        foreach (var room in rooms)
        {
            Assert.Contains(ticket, s.QuestFlags);
            Assert.Equal(room.Entry, s.Walk.Cell(now));
            if (room.Kind == "endure")
            {
                Stand(room.Objectives[1]);
                s.Tick(now += 31);
            }
            else if (room.Kind is "ritual" or "lair")
            {
                if (room.Kind == "lair") Stand(room.Centre);
                for (int j = 0; j < room.Guards.Count; j++)
                    _ = s.DamageMonsterQuietly(guard + j, 300, now += .1).ToList();
                s.Tick(now += .1);
            }
            else foreach (var p in room.Objectives) Stand(p);
            guard += room.Guards.Count;
        }

        void Stand((int X, int Y) p)
        {
            s.Walk.SetCell(p.X, p.Y, now += .1);
            s.Tick(now);
        }
        Assert.Equal((205, 200), s.Walk.Cell(now));
        for (int i = 0; i < bosses; i++) _ = s.DamageMonsterQuietly(i, 300, now += .1).ToList();
        Assert.Contains(ticket, s.QuestFlags);
        Assert.Equal((316, 200), s.Walk.Cell(now));
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}000000D2000000C8"), now += .5);
        s.Handle(InstanceCombatPoe2Tests.Release, now + .05);
        s.Tick(now + .4);
        Assert.Equal(next.Hash, s.LeavingTo);
        if (earn != 0)
        {
            var award = Assert.Single(writes, state => state.Contains($"AscendancyPoints{earn}"));
            Assert.DoesNotContain(ticket, award);
            Assert.Contains($"AscendancyDevice{earn}Used", award);
        }
    }

    [Theory]
    [InlineData(59, MonsterRarity.Rare, "G5_1")]
    [InlineData(85, MonsterRarity.Magic, "G5_1")]
    [InlineData(85, MonsterRarity.Normal, "G5_1")]
    [InlineData(85, MonsterRarity.Unique, "Sanctum_4")]
    [InlineData(85, MonsterRarity.Unique, "G3_10")]
    [InlineData(85, MonsterRarity.Rare, "G2_13")]
    public void An_ineligible_kill_earns_nothing(byte level, MonsterRarity rarity, string area)
    {
        Kill(Field(level, rarity, area));
        Assert.DoesNotContain(Six, _flags);
        Assert.DoesNotContain(Eight, _flags);
        Assert.Equal(0, _scope.Writes);
    }

    [Fact]
    public void Disabled_town_colliding_and_inconsistent_character_state_do_not_issue_passes()
    {
        Kill(Field(85, drops: false));
        Kill(Field(85, town: true));
        Kill(Field(85, table: new Poe2Quests([.. Known, Six], [])));
        Assert.Equal(0, _scope.Writes);
        _flags = [.. FirstTwo.SkipLast(1)];
        Kill(Field(85));
        _flags = [.. FirstTwo, "AscendancyPoints3", "AscendancyDevice3Used", "AscendancyPoints4", "AscendancyDevice4Used"];
        Kill(Field(85));
        Assert.Equal(0, _scope.Writes);
    }
}
