using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed partial class TrialCheckpointTests
{
    private const string Pass = "local:sekhemas:rematch:pass", Elite = "local:sekhemas:rematch:80", Active = "local:sekhemas:rematch:active";
    private readonly Poe2Uniques _originalUniques = Poe2Uniques.Current;
    private readonly Dictionary<string, Poe2Items.ItemType> _types = new(Types);
    private static readonly uint[] Words = [799197622, 679098207, 1965843454, 2077642937, 806415999];
    private static readonly uint[] Rings = [4144159853, 1139555517, 1622751406];

    private void Rematch(int index, bool elite = false)
    {
        const string root = "Metadata/Items/Relics/SanctumRelic";
        var rows = new List<Poe2Uniques.Unique>();
        void Row(string id, uint word, int width, int height, params ushort[] mods)
        {
            bool relic = id.StartsWith(root, StringComparison.Ordinal);
            _types[id] = new(id, 100 + rows.Count, id, 19100u + (uint)rows.Count, (byte)width, (byte)height, 1, 1,
                ["Base", "LocalStats", "Mods"], ClassName: relic ? "Relic" : "Helmet");
            static int Value(ushort hash) => hash switch { 34213 => 80, 59638 => 100, 59544 => -75, _ => 1 };
            rows.Add(new(id, word, id, 1, null, 64, null, null, null, false,
                [.. mods.Select(h => new Poe2Uniques.UniqueMod("line", h, [new("value", Value(h), Value(h))]))]));
        }
        Row(root + "3x1", Words[0], 3, 1, 62089, 64998, 25940);
        Row(root + "2x1", Words[1], 2, 1, 63781, 23975, 25940);
        Row(root + "1x4", Words[2], 1, 4, 61362, 59638, 59544, 25940);
        Row(root + "4x1", Words[3], 4, 1, 63261, 60383, 34213, 25940, 25442);
        Row(root + "1x3", Words[4], 1, 3, 58982, 43096, 25940);
        Row("Sandstorm", 4287684290, 2, 2, 4435);
        Row("Temporalis", 3373720792, 2, 3, 33514);
        foreach (uint ring in Rings) Row($"Ring{ring}", ring, 1, 1, 6833);
        const string diamond = "Metadata/Items/Jewels/JewelRadiusDiamond";
        _types[diamond] = new(diamond, 633, "Time-Lost Diamond", 295950615, 1, 1, 20, 47738,
            ["Base", "LocalStats", "Mods"], ClassName: "Jewel");
        rows.Add(new("Against the Darkness", 1113144135, diamond, 1, null, 64, null, null, null, false,
            [new("JewelRadiusImplicitMedium", 25584, [new("radius", 1150, 1150)], true),
                new("UniqueJewelRadiusSpirit", 61834, [new("spirit", 6, 8)]),
                new("UniqueJewelRadiusIncreasedMana", 20019, [new("mana", 8, 8)])]));
        Poe2Uniques.Current = new(rows);
        // Optional verification against the private 1.0.1 export. No tables are committed.
        if (Environment.GetEnvironmentVariable("LE2_TRIAL_UNIQUES") is { Length: > 0 } path)
        {
            Poe2Uniques.Current = Poe2Uniques.Load(path);
            var items = Poe2Items.Load(Path.Combine(Environment.GetEnvironmentVariable("LE2_STAGE")!, "data", "poe2", "item-types.json"));
            foreach (uint word in rows.Select(u => u.Word!.Value))
            {
                var id = Poe2Uniques.Current.ByWord(word)!.Base;
                _types[id] = items[id];
            }
        }
        _flags = [.. Campaign, "AscendancyDevice3Used", "AscendancyPoints3", "AscendancyDevice4Used", "AscendancyPoints4", Pass];
        if (elite) _flags = [.. _flags, Elite];
        _items = [];
        if (index == 0) return;
        var chosen = Poe2Uniques.Current.ByWord(Words[index - 1])!;
        var source = Poe2Uniques.Current.Create(chosen, _types, new Random(1), 80)!;
        _items = [new(InstanceInventoriesPoe2.InventoryId(0), 0, 0, source.TypeHash, 1, 80, (byte)ItemRarity.Unique,
            Mods: [.. source.Mods.Select(m => new SavedMod(m.Hash, m.Values))], Name: source.NameWords)];
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    public void An_explicit_rematch_spends_one_relic_only_on_valid_entry_and_is_resumable_with_one_reward(int n)
    {
        Rematch(n, elite: n == 4);
        var lobby = Load(Temple);
        Say(lobby, $"/trial confirm {n}", .1);
        Assert.Null(lobby.LeavingTo);
        var preview = Say(lobby, $"/trial relic {n}", .2);
        Assert.Contains(preview, m => m.Contains($"/trial confirm {n}"));
        Say(lobby, $"/trial confirm {n}", .3);
        Assert.Equal(Zarokh.Hash, lobby.LeavingTo);
        Assert.Contains(Pass, _flags);
        Assert.Single(_items);
        var start = Load(Zarokh);
        Assert.Empty(_items);
        Assert.DoesNotContain(Pass, _flags);
        Assert.Contains(Active, _flags);
        if (n == 1)
        {
            Assert.True(start.GrantSekhemasEffect(59));
            Assert.Equal(2, Say(start, "/trial route", .2).Count(msg => msg.Contains("unknown room")));
        }
        if (n == 2)
        {
            Trap(start, .2);
            int before = start.SekhemasHonour;
            Assert.True(start.GrantSekhemasEffect(35));
            TrialPathTests.FinishRoom(start, 2);
            Assert.Equal(before, start.SekhemasHonour);
        }
        if (n == 4)
        {
            Assert.True(start.TrialBypassesAbsorption);
            Assert.True(start.GrantSekhemasEffect(78));
            Assert.Equal(1, start.SekhemasHonour);
        }
        var s = Resume(Zarokh);
        Assert.Equal(n == 4, s.TrialBypassesAbsorption);
        Assert.Equal(start.SekhemasHonour, s.SekhemasHonour);
        double now = ToBoss(s);
        Kill(s, 0, now + .2);
        Assert.Equal(n == 5, _flags.Contains(Pass));
        if (n == 1) Assert.Contains(_items, it => it.Name is [var word] && Rings.Contains(word));
        if (n == 2) Assert.Contains(_items, it => it.Name is [4287684290u]);
        if (n == 4) Assert.Contains(_items, it => it.Name is [3373720792u]);
        int rewards = _items.Count;
        Assert.Equal(n == 5 ? 1 : 2, rewards);
        Assert.All(_items, item => Assert.Equal(n == 4 ? 80 : 75, (int)item.ItemLevel));
        Say(s, "/trial loot", now + .3);
        Assert.Equal(rewards, _items.Count);
        var cleared = Resume(Zarokh);
        Assert.Equal(rewards, _items.Count);
        Exit(cleared, 1);
        Assert.Equal(Temple.Hash, cleared.LeavingTo);
        Assert.Equal(4, _flags.Count(f => f.StartsWith("AscendancyPoints", StringComparison.Ordinal)));
        Assert.DoesNotContain(Active, _flags);
        Assert.DoesNotContain(Elite, _flags);
        Assert.Null(cleared.TrialCheckpoint!.Read());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Missing_reward_data_or_insufficient_trial_level_does_not_consume_the_item_or_pass(int n)
    {
        Rematch(n);
        if (n == 3) _types.Remove("Metadata/Items/Jewels/JewelRadiusDiamond");
        var lobby = Load(Temple);
        Say(lobby, $"/trial relic {n}", .1);
        Say(lobby, $"/trial confirm {n}", .2);
        Assert.Null(lobby.LeavingTo);
        Assert.Single(_items);
        Assert.Contains(Pass, _flags);
        Assert.DoesNotContain(Active, _flags);
    }

    [Fact]
    public void The_alliance_doubles_Zarokh_damage_quarters_incoming_hits_and_awards_one_real_two_mod_diamond()
    {
        Rematch(3);
        var lobby = Load(Temple, null);
        Say(lobby, "/trial relic 3", .1);
        Say(lobby, "/trial confirm 3", .2);
        Assert.Equal(Zarokh.Hash, lobby.LeavingTo);
        var start = Load(Zarokh, null);
        Assert.Empty(_items);
        Assert.DoesNotContain(Pass, _flags);
        var trial = Resume(Zarokh, null);
        var now = ToBoss(trial);
        int before = trial.MonsterLife(0);
        _ = trial.DamageMonsterQuietly(0, 40, now + .1).ToList();
        Assert.Equal(before - 10, trial.MonsterLife(0));
        before = trial.PlayerLife;
        _ = trial.BossHitPlayer(0, _ => true, (10, 10), now + .2).ToList();
        Assert.Equal(before - 20, trial.PlayerLife);
        Kill(trial, 0, now + .3);
        var saved = Assert.Single(_items, it => it.Name is [1113144135u]);
        Assert.Equal(295950615u, saved.TypeHash);
        Assert.Contains(saved.Implicits!, m => m.Hash == 25584 && m.Values is [1150]);
        Assert.Equal(2, saved.Mods!.Select(m => m.Hash).Distinct().Count());
        var restored = Resume(Zarokh, null);
        Say(restored, "/trial loot", .1);
        Assert.Single(_items, it => it.Name is [1113144135u]);
        Exit(restored, 1);
        Assert.Equal(Temple.Hash, restored.LeavingTo);
        Assert.Equal(4, _flags.Count(f => f.StartsWith("AscendancyPoints", StringComparison.Ordinal)));
    }

    [Fact]
    public void No_hidden_map_relic_on_fixed_routes_and_no_level_eighty_relic_without_a_real_trial_map()
    {
        Rematch(1, elite: true);
        var fixedLobby = Load(Temple, null);
        Say(fixedLobby, "/试炼 圣物 1", .1);
        Say(fixedLobby, "/试炼 确认 1", .2);
        Assert.Null(fixedLobby.LeavingTo);
        Assert.Single(_items);
        Assert.Contains(Pass, _flags);
        Rematch(4, elite: true);
        var lobby = Load(Temple);
        Say(lobby, "/试炼 圣物 4", .1);
        Say(lobby, "/试炼 确认 4", .2);
        Assert.Equal(Zarokh.Hash, lobby.LeavingTo);
        _flags = [.. _flags.Where(f => f != Elite)];
        var declined = Load(Zarokh);
        Assert.Equal(Temple.Hash, declined.LeavingTo);
        Assert.Single(_items);
        Assert.Contains(Pass, _flags);
        Assert.DoesNotContain(Active, _flags);
    }

    [Fact]
    public void Full_bag_blocks_exit_until_pending_rewards_are_claimed_even_on_a_new_connection()
    {
        Rematch(2);
        var lobby = Load(Temple);
        Say(lobby, "/trial relic 2", .1);
        Say(lobby, "/trial confirm 2", .2);
        var start = Load(Zarokh);
        Assert.Empty(_items);
        _items = [.. Enumerable.Range(0, 60).Select(i =>
            new SavedItem(InstanceInventoriesPoe2.InventoryId(0), (byte)(i % 12), (byte)(i / 12), 18302, 20))];
        var resumed = Resume(Zarokh);
        double now = ToBoss(resumed);
        Kill(resumed, 0, now + .2);
        Assert.Contains(Say(resumed, "/试炼 领奖", now + .3), msg => msg.Contains("Make room"));
        Say(resumed, "/trial leave", now + .4);
        Assert.Null(resumed.LeavingTo);
        Exit(resumed, now + 1);
        Assert.Null(resumed.LeavingTo);
        _items = [];
        var cleared = Resume(Zarokh);
        Assert.Equal(2, _items.Count);
        Assert.Single(_items, it => it.Name is [4287684290u]);
        Say(cleared, "/trial loot", .1);
        Assert.Equal(2, _items.Count);
        Exit(cleared, 1);
        Assert.Equal(Temple.Hash, cleared.LeavingTo);
        Assert.DoesNotContain(Active, _flags);
    }

    [Fact]
    public void A_temporary_route_setting_mismatch_does_not_discard_a_paid_checkpoint()
    {
        Rematch(1);
        var lobby = Load(Temple);
        Say(lobby, "/trial relic 1", .1);
        Say(lobby, "/trial confirm 1", .2);
        var start = Load(Zarokh, 111);
        TrialPathTests.FinishRoom(start, 0);
        var denied = Resume(Zarokh, null);
        Assert.Equal(Temple.Hash, denied.LeavingTo);
        Assert.Empty(_items);
        Assert.Contains(Active, _flags);
        var restored = Resume(Zarokh, 122);
        Assert.True(restored.TrialRoomResting);
        Assert.Equal(1, restored.TrialRoomsCleared);
        Assert.Equal(start.TrialPathOptions.ToArray(), restored.TrialPathOptions);
    }

    [Fact]
    public void Only_a_real_high_level_kill_upgrades_the_existing_rematch_pass_without_creating_a_second_one()
    {
        Rematch(0);
        _flags = [.. _flags.Where(f => f != Pass)];
        void KillInArea(int level)
        {
            var target = new Poe2Monster("Rare", 1, 80,
                new MonsterObjectPoe2(230, 200, 60, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare });
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 100, ClassRow: 1),
                area: new Poe2Areas.Area("G5_1", 6140, 65, [], Act: 5), monsters: [target],
                quests: Quests, questFlags: _flags, onQuestFlags: flags => _flags = [.. flags],
                passives: [Poe2Passives.EncodeAscendancy(1)], trialMode: TrialModePoe2.Campaign)
            {
                TrialTicketDrops = true, TrialCheckpoint = _store.Open(++_generation),
                MapRun = new Poe2Waystones.MapRun(10, level)
            };
            session.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
            session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            _ = session.DamageMonsterQuietly(0, 200, 1).ToList();
        }
        KillInArea(74);
        Assert.DoesNotContain(Pass, _flags);
        KillInArea(75);
        Assert.Contains(Pass, _flags);
        Assert.DoesNotContain(Elite, _flags);
        KillInArea(80);
        KillInArea(82);
        Assert.Single(_flags, f => f == Elite);
        Assert.Single(_flags, f => f == Pass);
        Assert.False(InstanceSessionPoe2.IsEliteTrial(_flags));
        var lobby = Load(Temple);
        Say(lobby, "/trial repeat", .1);
        Assert.Equal(Zarokh.Hash, lobby.LeavingTo);
        Assert.True(InstanceSessionPoe2.IsEliteTrial(_flags));
        var trial = Load(Zarokh);
        Assert.DoesNotContain(Pass, _flags);
        Assert.True(InstanceSessionPoe2.IsEliteTrial(_flags));
        Say(trial, "/trial leave", .4);
        Assert.DoesNotContain(Elite, _flags);
        Assert.DoesNotContain(Active, _flags);
    }

    [Fact]
    public void Cancellation_and_transferring_without_the_selected_item_leave_the_ticket_unspent()
    {
        Rematch(2);
        var lobby = Load(Temple);
        Say(lobby, "/trial relic 2", .1);
        Say(lobby, "/trial cancel", .2);
        Say(lobby, "/trial confirm 2", .3);
        Assert.Null(lobby.LeavingTo);
        Say(lobby, "/trial relic 2", .4);
        Say(lobby, "/trial confirm 2", .5);
        _items = [_items.Single() with { X = 3 }];
        var failed = Load(Zarokh);
        Assert.Equal(Temple.Hash, failed.LeavingTo);
        Assert.Single(_items);
        Assert.Contains(Pass, _flags);
        Assert.DoesNotContain(Active, _flags);
    }
}
