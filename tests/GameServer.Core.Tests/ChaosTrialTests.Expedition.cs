using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Trial = GameServer.Core.World.Poe2ChaosTrial;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;
using Rooms = GameServer.Core.Protocol.Instance.Poe2ChaosRooms;

namespace GameServer.Core.Tests;

public partial class ChaosTrialTests
{
    private const uint OrbHash = 7101, Filler = 7102;
    private static readonly Rooms Route = new((200, 200), (224, 200), (300, 200), (476, 200), (390, 200),
        new ChestObjectPoe2(Rooms.ChestType, 500, 200, ["Positioned", "Chest", "InteractionAction"])
            { NoLoot = true, Drops = 0 });

    private sealed class SaveScope : ITrialSaveScopePoe2
    {
        public int Writes;
        public bool Saving;
        public T SaveTrial<T>(Func<T> mutation)
        {
            if (Saving) return mutation();
            Saving = true;
            try { Writes++; return mutation(); }
            finally { Saving = false; }
        }
    }

    private static Session Expedition(string[]? flags = null, SavedItem[]? saved = null,
        bool completeRoster = true, bool box = true, SaveScope? scope = null)
    {
        var types = new Dictionary<string, Poe2Items.ItemType>(Types)
        {
            [Poe2Crafting.VaalOrb] = new(Poe2Crafting.VaalOrb, 2, "Vaal Orb", OrbHash, 1, 1, 35, 1, ["Base", "Usable", "Stack"], 20),
            ["filler"] = new("filler", 3, "Filler", Filler, 1, 1, 1, 1, ["Base"])
        };
        var monsters = Waves().Select(m => m with { Object = m.Object with { GridX = Route.Last.X } }).ToList();
        for (int wave = 0; wave < 3; wave++)
            for (int i = 0; i < Rooms.GuardCount(wave); i++)
                monsters.Add(Monster(Rooms.GuardType) with { Placement = Rooms.GuardSlot(wave, i), Dormant = true,
                    Object = Monster(Rooms.GuardType).Object with { GridX = Route.Centre(wave).X } });
        if (!completeRoster) monsters.RemoveAt(monsters.Count - 1);
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 80, Mana: 70, ClassRow: 1),
            area: new Poe2Areas.Area(Trial.Arena, 110, 38, [], Act: 3), monsters: monsters,
            quests: Quests, itemTypes: types, passives: [Poe2Passives.EncodeAscendancy(1)],
            questFlags: flags ?? [Have, First, Trial.Held],
            items: saved ?? [new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, KeyHash, 1)],
            chests: box ? [Route.Chest] : [],
            onItems: _ => { if (scope is not null) Assert.True(scope.Saving); },
            onQuestFlags: q =>
            {
                if (scope is not null && q.Contains(Trial.Cleared)) Assert.True(scope.Saving);
            }, trialMode: TrialModePoe2.Encounter)
            { LaterActsTravel = true, TrialChallengesOn = true, TrialExpeditionsOn = true,
                ChaosRooms = Route, TrialSaves = scope };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Generated, 0);
        return s;
    }

    private static void ClickBox(Session s, double now)
    {
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ChestId(0):X8}000001F4000000C8"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now + 0.01);
        s.Tick(now + 0.55);
    }

    private static void BeginSurvival(Session s)
    {
        Choose(s, "1", 1);
        for (int i = 3; i < 6; i++) Kill(s, i, 2);
        Choose(s, "2", 3);
        Assert.True(s.IsDormant(7)); // one guard remains
        Kill(s, 6, 4);
        Choose(s, "2", 5);
        Assert.Contains("UltimatumEncounterSurvive", s.QuestFlags);
        Assert.False(s.IsDormant(7));
    }

    private static void ReachCores(Session s)
    {
        BeginSurvival(s);
        s.Tick(35);
        Assert.False(s.IsDormant(10));
        s.Tick(65);
        Assert.False(s.IsDormant(13));
        Choose(s, "3", 94.9);
        Assert.True(s.IsDormant(16));
        s.Tick(95);
        Assert.DoesNotContain("UltimatumEncounterSurvive", s.QuestFlags);
        Assert.All(Enumerable.Range(7, 9), i => Assert.True(s.IsDormant(i)));
        Choose(s, "3", 96);
        Assert.Contains("UltimatumEncounterCollect", s.QuestFlags);
        Assert.False(s.IsDormant(16));
    }

    [Fact]
    public void Chaos_expedition_all_81_persistent_modifier_paths_reach_exactly_one_boss()
    {
        int paths = 0;
        for (int a = 1; a <= 3; a++)
        for (int b = 1; b <= 4; b++)
        for (int c = 1; c <= 5; c++)
        for (int d = 1; d <= 6; d++)
        {
            if (new[] { a, b, c, d }.Distinct().Count() != 4) continue;
            var s = Expedition();
            Choose(s, a.ToString(), 1);
            for (int guard = 3; guard < 7; guard++) Kill(s, guard, 2);
            Choose(s, b.ToString(), 3);
            s.Tick(33);
            s.Tick(63);
            s.Tick(93);
            Choose(s, c.ToString(), 94);
            for (int n = 0; n < 3; n++)
            {
                s.Walk.Place(496, 200, 95 + 2 * n);
                s.Tick(95 + 2 * n);
                s.Walk.Place(452, 200, 96 + 2 * n);
                s.Tick(96 + 2 * n);
            }
            Assert.All(Enumerable.Range(0, 3), i => Assert.True(s.IsDormant(i)));
            Choose(s, d.ToString(), 101);
            int boss = Assert.Single(Enumerable.Range(0, 3), i => !s.IsDormant(i));
            var life = s.PlayerLife;
            s.Tick(106);
            if (d == 6) Assert.True(s.PlayerLife < life);
            Kill(s, boss, 107);
            Assert.Contains(Rooms.Claimable, s.QuestFlags);
            Assert.Empty(s.MainInventory);
            paths++;
        }
        Assert.Equal(81, paths);
    }

    [Fact]
    public void Chaos_expedition_four_rooms_one_boss_then_one_atomic_reward_even_after_reentry()
    {
        var save = new SaveScope();
        var s = Expedition(scope: save);
        ClickBox(s, 0.1);
        Assert.False(s.Chests[0].Opened);
        Assert.Equal((200, 200), s.Walk.Cell(0.9));
        ReachCores(s);
        for (int n = 0; n < 3; n++)
        {
            s.Walk.Place(496, 200, 97 + n * 5);
            ClickBox(s, 97 + n * 5);
            Assert.False(s.Chests[0].Opened);
            Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
            Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Chaos));
            s.Tick(99 + n * 5);
            s.Walk.Place(452, 200, 100 + n * 5);
            s.Tick(100 + n * 5);
        }
        Assert.True(s.PlayerLife < 80);
        Assert.DoesNotContain("UltimatumEncounterCollect", s.QuestFlags);
        Choose(s, "4", 111);
        int boss = Assert.Single(Enumerable.Range(0, 3), i => !s.IsDormant(i));
        Kill(s, boss, 112);
        Assert.Empty(s.MainInventory);
        Assert.Empty(s.GroundItems);
        Assert.Contains(Trial.Cleared, s.QuestFlags);
        Assert.Contains(Rooms.Claimable, s.QuestFlags);
        Assert.Equal(2, s.AscendancyPoints);
        Assert.Equal(TrialAltarStatusPoe2.Awarded, s.UseTrialAltar(AscendancyTrialPoe2.Chaos).Status);
        var retry = Expedition([.. s.QuestFlags], [.. s.SavedItems], scope: save);
        Assert.Equal(Route.RewardLanding, retry.Walk.Cell(0));
        var before = save.Writes;
        ClickBox(retry, 1);
        ClickBox(retry, 2);
        Assert.Equal(before + 1, save.Writes);
        Assert.True(retry.Chests[0].Opened);
        Assert.Empty(retry.OpenedChests);
        Assert.Contains(Rooms.Taken, retry.QuestFlags);
        Assert.Contains(Rooms.OrbTaken, retry.QuestFlags);
        Assert.DoesNotContain(Rooms.Claimable, retry.QuestFlags);
        Assert.Equal(OrbHash, Assert.Single(retry.MainInventory).Item.TypeHash);
        var once = Expedition([.. retry.QuestFlags], [.. retry.SavedItems]);
        once.Walk.Place(496, 200, 1);
        ClickBox(once, 1.1);
        Assert.Equal(1, Assert.Single(once.MainInventory).Item.StackSize);
        Assert.Equal(4, once.AscendancyPoints);
    }

    [Fact]
    public void The_verified_chest_claim_awards_the_second_pair_once_without_an_exit_or_direct_altar_call()
    {
        var scope = new SaveScope();
        var s = Expedition(scope: scope);
        Choose(s, "reward", .2);
        Assert.Equal(Route.Entrance, s.Walk.Cell(.2));
        ReachCores(s);
        for (int n = 0; n < 3; n++)
        {
            s.Walk.Place(496, 200, 97 + 2 * n);
            s.Tick(97 + 2 * n);
            s.Walk.Place(452, 200, 98 + 2 * n);
            s.Tick(98 + 2 * n);
        }
        Choose(s, "4", 104);
        Kill(s, Assert.Single(Enumerable.Range(0, 3), i => !s.IsDormant(i)), 105);
        Assert.Equal(2, s.AscendancyPoints);
        Assert.Contains(Trial.Consumed, s.QuestFlags);
        Choose(s, "return", 106);
        Assert.Equal(Route.Entrance, s.Walk.Cell(106));
        ClickBox(s, 107);
        Assert.Equal(2, s.AscendancyPoints);
        Choose(s, "reward", 108);
        Assert.Equal(Route.RewardLanding, s.Walk.Cell(108));
        var before = scope.Writes;
        ClickBox(s, 109);
        ClickBox(s, 110);
        Assert.Equal(before + 1, scope.Writes);
        Assert.Contains(Second, s.QuestFlags);
        Assert.Contains("AscendancyDevice2Used", s.QuestFlags);
        Assert.Contains(Rooms.Taken, s.QuestFlags);
        Assert.Equal(OrbHash, Assert.Single(s.MainInventory).Item.TypeHash);
        Assert.Equal(4, s.AscendancyPoints);
        var again = Expedition([.. s.QuestFlags], [.. s.SavedItems]);
        Choose(again, "reward", 1);
        Assert.Equal(Route.Entrance, again.Walk.Cell(1));
        Assert.Equal(4, again.AscendancyPoints);
        Assert.Equal(TrialAltarStatusPoe2.AlreadyClaimed, again.UseTrialAltar(AscendancyTrialPoe2.Chaos).Status);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_pending_orb_cannot_substitute_for_a_missing_first_class_or_first_pair(bool have, bool first)
    {
        var flags = new List<string> { Trial.Cleared, Trial.Consumed, Rooms.Claimable };
        if (have) flags.Add(Have);
        if (first) flags.Add(First);
        var s = Expedition([.. flags], []);
        ClickBox(s, 1);
        Assert.Equal(OrbHash, Assert.Single(s.MainInventory).Item.TypeHash);
        Assert.DoesNotContain(Second, s.QuestFlags);
        Assert.DoesNotContain("AscendancyDevice2Used", s.QuestFlags);
    }

    [Fact]
    public void Chaos_expedition_full_inventory_preserves_the_claim_after_the_exit_and_on_reconnect()
    {
        var full = Enumerable.Range(0, 60).Select(i => new SavedItem(InstanceInventoriesPoe2.InventoryId(0),
            (byte)(i % 12), (byte)(i / 12), Filler, 1)).ToArray();
        string[] flags = [Have, First, Second, Trial.Cleared, Trial.Consumed, Rooms.Claimable];
        var s = Expedition(flags, full);
        Assert.Equal(60, s.MainInventory.Count);
        ClickBox(s, 1);
        Assert.Contains(Rooms.Claimable, s.QuestFlags);
        Assert.False(s.Chests[0].Opened);
        Assert.DoesNotContain(Rooms.Taken, s.QuestFlags);
        Assert.True(Enter(Trial.Airlock, key: false, flags: flags, challenges: true, expeditions: true).CanEnterChaosTrial());
        var back = Expedition([.. s.QuestFlags], full[..59]);
        ClickBox(back, 1);
        Assert.Contains(Rooms.Taken, back.QuestFlags);
        Assert.Single(back.MainInventory, x => x.Item.TypeHash == OrbHash);
        Choose(back, "return", 2);
        Assert.Equal(Route.Entrance, back.Walk.Cell(2));
        Assert.False(Enter(Trial.Airlock, key: false, flags: [.. back.QuestFlags], challenges: true, expeditions: true).CanEnterChaosTrial());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Chaos_expedition_failure_retires_the_active_wave_and_restarts_from_zero(int room)
    {
        var s = Expedition();
        if (room == 0) Choose(s, "1", 1);
        if (room == 1) BeginSurvival(s);
        if (room == 2) ReachCores(s);
        if (room == 0) _ = s.BossHitPlayer(3, _ => true, (1000, 1000), 2).ToList();
        else if (room == 1) Choose(s, "abandon", 6);
        else
        {
            s.Walk.Place(496, 200, 97);
            s.Tick(97);
            s.Tick(125);
            Assert.Equal(0, s.PlayerLife);
        }
        CheckFailure(s);
        Assert.DoesNotContain(Rooms.Claimable, s.QuestFlags);
        Assert.All(Enumerable.Range(0, 18), i => Assert.Equal(0, s.MonsterLife(i)));
        var retry = Expedition([.. s.QuestFlags], [.. s.SavedItems]);
        Choose(retry, "1", 1);
        Assert.True(retry.MonsterLife(3) > 0);
        Assert.True(retry.IsDormant(7));
    }

    [Fact]
    public void Chaos_expedition_missing_data_and_old_clears_never_grant_a_box()
    {
        CheckFailure(Expedition(completeRoster: false));
        CheckFailure(Expedition(box: false));
        var old = Expedition([Have, First, Trial.Cleared, Trial.Consumed], []);
        old.Walk.Place(496, 200, 1);
        ClickBox(old, 1);
        Assert.Empty(old.MainInventory);
        Assert.Empty(old.GroundItems);
    }
}
