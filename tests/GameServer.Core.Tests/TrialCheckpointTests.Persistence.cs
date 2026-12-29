using System.Text.Json.Nodes;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed partial class TrialCheckpointTests
{
    private string? _durable;
    private int _writes;

    // Each call constructs an entirely new checkpoint holder with no access to the previous Gateway process.
    private InstanceSessionPoe2 Restart(Poe2Areas.Area area, uint? seed = 77) =>
        Load(area, seed, durable: new SekhemasCheckpointPoe2().Open(1, _durable, s => { _durable = s; _writes++; }));

    [Fact]
    public void A_server_restart_restores_routes_honour_relics_and_water_without_repeating_rewards()
    {
        _items = [.. _items, new(InstanceInventoriesPoe2.InventoryId(0), 1, 0, 18301, 1, 80,
            (byte)ItemRarity.Magic, Mods: [new(19951, [20])])];
        var s = Restart(First, 123);
        Assert.True(s.GrantSekhemasEffect(83));
        var now = TrialPathTests.FinishRoom(s, 0);
        var receipt = _durable;
        var writes = _writes;
        Assert.NotNull(receipt);
        s.Tick(now + .2);
        Assert.Equal(writes, _writes);
        var lobby = Restart(Temple);
        Say(lobby, "/trial resume", 1);
        Assert.Equal(First.Hash, lobby.LeavingTo);
        var resumed = Restart(First);
        Assert.True(resumed.TrialRoomResting);
        Assert.Equal(s.SekhemasWater, resumed.SekhemasWater);
        Assert.Equal(s.SekhemasHonour, resumed.SekhemasHonour);
        Assert.Equal(s.SekhemasMaximumHonour, resumed.SekhemasMaximumHonour);
        Assert.True(resumed.HasSekhemasEffect(83));
        Assert.Equal(s.TrialPathOptions, resumed.TrialPathOptions);
        Say(resumed, "/trial right", 1);
        var again = Restart(First, 456);
        Assert.False(again.TrialRoomResting);
        Assert.Equal(resumed.CurrentTrialRoomIndex, again.CurrentTrialRoomIndex);
        Assert.Equal(1, again.TrialRoomsCleared);
        Assert.Equal(0, again.AscendancyPoints);
        Say(Restart(Temple), "/trial abandon", 1);
        Assert.Equal("", _durable);
        Assert.Single(_items, x => x.TypeHash == 18300);
    }

    [Fact]
    public void Merchant_purchases_keep_their_price_stock_and_sold_state_across_restart()
    {
        var s = Restart(First, 123);
        double now = 0;
        for (int left = 7; left > 0; left--)
        {
            now = TrialPathTests.FinishRoom(s, now);
            if (s.CurrentTrialRoomIndex == 3) break;
            Say(s, "/trial left", now += .1);
        }
        Say(s, "/trial shop", now + .1);
        Assert.True(s.GrantSekhemasEffect(83));
        Assert.Contains(Say(s, "/trial buy 1", now + .3), line => line.Contains("Purchased"));
        var stock = Say(s, "/trial shop", now + .4);
        var resumed = Restart(First);
        Assert.Equal(stock, Say(resumed, "/trial shop", 1));
        Assert.Equal(s.SekhemasWater, resumed.SekhemasWater);
        Say(resumed, "/trial buy 1", 2);
        Assert.Equal(2, _items.Count);
    }

    [Fact]
    public void Portal_in_flight_remembers_victory_keys_and_consumption_and_never_awards_twice()
    {
        _flags = [.. Campaign, HigherStarted, Six];
        var start = Restart(Twins, null);
        var now = ToBoss(start, 2);
        Kill(start, 0, now + 1);
        Kill(start, 1, now + 2);
        var portal = Restart(Twins, null);
        Assert.False(portal.MonsterAlive(0));
        Assert.False(portal.MonsterAlive(1));
        Assert.Equal(4, portal.AscendancyPoints);
        Exit(portal, 1);
        Assert.Equal(Ashar.Hash, portal.LeavingTo);
        var next = Restart(Ashar, null);
        Assert.Equal(start.SekhemasKeys, next.SekhemasKeys);
        Assert.Equal(start.SekhemasWater, next.SekhemasWater);
        now = ToBoss(next);
        Kill(next, 0, now + 1);
        var finish = Restart(Ashar, null);
        Exit(finish, 1);
        Assert.Equal(6, finish.AscendancyPoints);
        Assert.DoesNotContain(Six, _flags);
        Assert.Equal("", _durable);
        var lobby = Restart(Temple);
        Say(lobby, "/trial resume", 1);
        Assert.Null(lobby.LeavingTo);
        Assert.Equal(6, lobby.AscendancyPoints);
    }

    [Fact]
    public void A_restart_preserves_the_first_reward_room_and_prevents_double_claims()
    {
        var s = Restart(First, null);
        var now = ToBoss(s);
        s.Tick(now + 11);
        s.Tick(now + 24);
        Kill(s, 0, now + 25);
        Assert.Contains(Spent, _flags);
        var reopened = Restart(First, null);
        Assert.Equal((316, 200), reopened.Walk.Cell(0));
        Say(reopened, "/sekhemas chest bronze 1", 1);
        Assert.Contains("local:sekhemas:Sanctum_1:7:cache:0", _flags);
        var again = Restart(First, null);
        Assert.Contains(Say(again, "/sekhemas chest bronze 1", 1), m => m.Contains("unavailable"));
        Assert.Equal(reopened.SekhemasKeys, again.SekhemasKeys);
        Assert.DoesNotContain("AscendancyPoints1", _flags);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_spent_rematch_survives_a_restart_with_the_same_prize_and_only_one_claim(int n)
    {
        Rematch(n, elite: n == 4);
        var owner = new SekhemasCheckpointPoe2();
        var lobby = Load(Temple, durable: owner.Open(1, null, s => _durable = s));
        Say(lobby, $"/trial relic {n}", .1);
        Say(lobby, $"/trial confirm {n}", .2);
        Assert.Null(_durable);
        Load(Zarokh, durable: owner.Open(2, _durable, s => _durable = s));
        Assert.NotNull(_durable);
        Assert.Empty(_items);
        Assert.Contains(Active, _flags);
        string? prize = JsonNode.Parse(_durable)!["Prize"]?.ToJsonString();
        var s = Restart(Zarokh);
        Assert.Equal(prize, JsonNode.Parse(_durable)!["Prize"]?.ToJsonString());
        Assert.Equal(n == 4, s.TrialBypassesAbsorption);
        var now = ToBoss(s);
        Kill(s, 0, now + 1);
        Assert.Equal(n == 5 ? 1 : 2, _items.Count);
        var again = Restart(Zarokh);
        Say(again, "/trial loot", 1);
        Assert.Equal(n == 5 ? 1 : 2, _items.Count);
        Exit(again, 2);
        Assert.Equal(Temple.Hash, again.LeavingTo);
        Assert.Equal("", _durable);
        Assert.Equal(8, again.AscendancyPoints);
    }

    [Fact]
    public void An_unacknowledged_lease_cannot_override_the_character_on_the_next_load()
    {
        var owner = new SekhemasCheckpointPoe2();
        var prior = owner.Open(1, null, _ => { })!;
        prior.Write(new object(), "unused");
        var current = owner.Open(2, "committed", _ => { })!;
        Assert.Equal("committed", current.Read());
        prior.Write(null, "");
        Assert.Equal("committed", current.Read());
        Assert.Null(owner.Open(3, null, _ => { })!.Read());
    }

    [Theory]
    [InlineData("bad-json")]
    [InlineData("wrong-owner")]
    [InlineData("bad-route")]
    [InlineData("future")]
    [InlineData("premature-win")]
    [InlineData("no-key")]
    public void Damaged_or_ineligible_checkpoints_cannot_restore_completion(string caseName)
    {
        TrialPathTests.FinishRoom(Restart(First), 0);
        var file = JsonNode.Parse(_durable!)!;
        if (caseName == "wrong-owner") file["Character"] = "somebody else";
        if (caseName == "future") file["Version"] = 99;
        if (caseName == "bad-route") file["Path"]!["Order"]![1] = 0;
        if (caseName == "premature-win") file["Won"] = true;
        if (caseName == "no-key") _items = [];
        _durable = caseName == "bad-json" ? "{truncated" : file.ToJsonString();
        var lobby = Restart(Temple);
        Say(lobby, "/trial resume", 1);
        Assert.Null(lobby.LeavingTo);
        Assert.Equal(0, lobby.AscendancyPoints);
        Assert.DoesNotContain(Spent, _flags);
    }
}
