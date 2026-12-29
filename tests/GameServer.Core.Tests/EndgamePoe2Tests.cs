using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;

namespace GameServer.Core.Tests;

/// <summary>PoE2 wave 105: the endgame's Atlas layout and progress (Poe2Atlas), waystone runs (Poe2Waystones), the
/// hub and map state (Poe2Endgame) and the session's /atlas commands and map objective, with the real ids and hashes of
/// G_Endgame_Town and two maps (build 26744644). Poe2Endgame and the served areas are global: the tests of this class
/// run one at a time and reset them after.</summary>
[Collection(SharedState.Name)]
public class EndgamePoe2Tests : SharedState
{
    static readonly Poe2Areas.Area Hub = new("G_Endgame_Town", 6510, 65, [], Town: true, Act: 10);
    static readonly Poe2Areas.Area Blooming = new("MapBloomingField", 0x1234, 65, [], Act: 10);
    static readonly Poe2Areas.Area Savanna = new("MapSavanna", 0x2345, 65, [], Act: 10);
    const string CrowBell = "Metadata/Monsters/CrowBell/CrowBellBossMap_";

    static readonly Poe2Atlas.Rules Rules = new("G_Endgame_Town", ["Grass", "Forest"],
        [
            new("MapBloomingField", new Dictionary<string, int> { ["Grass"] = 25, ["Forest"] = 25 }),
            new("MapSavanna", new Dictionary<string, int> { ["Grass"] = 25 }),
            new("MapUberBoss_IronCitadel", new Dictionary<string, int> { ["Grass"] = 0 }),
        ],
        new Dictionary<string, IReadOnlyList<string>> { ["MapBloomingField"] = [CrowBell] });

    public EndgamePoe2Tests()
    {
        Poe2TownPortals.Close("Exile");
        Poe2Endgame.Reset();
        Poe2TownPortals.Close("Exile");
        Poe2Areas.ServeEndgame([Hub, Blooming, Savanna]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled, Poe2Endgame.OpenToAll) = (Rules, true, false);
    }

    public override void Dispose()
    {
        Poe2TownPortals.Close("Exile");
        Poe2Endgame.Reset();
        Poe2TownPortals.Close("Exile");
        Poe2Areas.ServeEndgame([]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled, Poe2Endgame.OpenToAll) = (null, false, false);
        base.Dispose();
    }

    // The interaction with the first exit, which stands at (220, 200): being near one takes nothing.
    static byte[] ClickExit(InstanceSessionPoe2 session) =>
        Convert.FromHexString($"01A5002000C2660400FF08{session.ExitId(0):X8}000000DC000000C8");

    [Theory]
    [InlineData(true, false, null, false)]
    [InlineData(true, false, "Visited-G1_1", false)]
    [InlineData(true, false, "DoryaniGoToZigguratEndgameSeen", true)]
    [InlineData(true, false, "EndGameAvailable", false)]   // not in the hub's RequiredFlags
    [InlineData(true, false, "EndGameEnabled", false)]
    [InlineData(true, false, "Visited-G_Endgame_Town", true)]
    [InlineData(true, true, null, true)]
    [InlineData(false, false, "DoryaniGoToZigguratEndgameSeen", false)]
    [InlineData(false, true, null, false)]
    public void Using_the_exit_to_the_hub_checks_saved_progress_before_requesting_travel(bool enabled, bool openToAll,
        string? savedFlag, bool allowed)
    {
        Poe2Endgame.OpenToAll = openToAll;
        var exit = new AreaTransitionObjectPoe2(220, 200, Hub.Hash);
        string[] flags = savedFlag is null ? [] : [savedFlag];
        var session = Session(Blooming, flags: flags, on: enabled, exits: [exit]);
        Assert.Empty(session.Tick(0));
        session.Handle(ClickExit(session), 0);
        var sent = session.Tick(1.5);

        if (allowed)
        {
            Assert.Equal([InstanceProtocolPoe2.ChangeArea(Hub.Hash)], sent);
            Assert.Same(exit, session.LeavingBy);
            Assert.Equal(Hub.Hash, session.LeavingTo);
        }
        else
        {
            Assert.Empty(sent);
            Assert.Null(session.LeavingBy);
            Assert.Null(session.LeavingTo);
            Assert.Empty(session.Tick(2));
        }
        Assert.True(session.QuestFlags.SetEquals(flags));
    }

    [Fact]
    public void An_ordinary_exit_still_works_with_a_locked_hub()
    {
        var exit = new AreaTransitionObjectPoe2(220, 200, Savanna.Hash);
        var session = Session(Blooming, on: false, exits: [exit]);
        Assert.Empty(session.Tick(0));
        session.Handle(ClickExit(session), 0);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(Savanna.Hash)], session.Tick(1.5));
        Assert.Same(exit, session.LeavingBy);
    }

    [Theory]
    [InlineData(true, true, false, null, false)]
    [InlineData(true, true, false, "Visited-G_Endgame_Town", true)]
    [InlineData(true, true, true, null, true)]
    [InlineData(true, false, false, "DoryaniGoToZigguratEndgameSeen", false)]
    [InlineData(false, false, false, "Visited-G_Endgame_Town", false)]
    public void A_saved_hub_waypoint_does_not_grant_access(bool served, bool enabled, bool openToAll,
        string? savedFlag, bool allowed)
    {
        if (!served)
        {
            Poe2Areas.ServeEndgame([]);
            (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        }
        Poe2Endgame.OpenToAll = openToAll;
        var town = Poe2Areas.ById("G1_town")!;
        var quests = new Poe2Quests([], [new(Hub.Id, Hub.Hash, Hub.Act, true), new(town.Id, town.Hash, town.Act, true)]);
        string[] flags = savedFlag is null ? [] : [savedFlag];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30),
            questFlags: flags, quests: quests, waypoints: [Hub.Id, town.Id], area: Poe2Areas.ById("G1_2"))
            { EndgameOn = enabled };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        static byte[] Pin(ushort hash) => Convert.FromHexString($"005B00{hash:X4}0000100200");

        var sent = session.Handle(Pin(Hub.Hash), 1);
        if (allowed)
        {
            Assert.Equal([InstanceProtocolPoe2.ChangeArea(Hub.Hash)], sent);
            Assert.Equal(Hub.Hash, session.LeavingTo);
            Assert.True(session.LeavingAtWaypoint);
        }
        else
        {
            Assert.Empty(sent);
            Assert.Null(session.LeavingTo);
            Assert.False(session.LeavingAtWaypoint);
            Assert.Equal([InstanceProtocolPoe2.ChangeArea(town.Hash)], session.Handle(Pin(town.Hash), 2));
            Assert.Equal(town.Hash, session.LeavingTo);
        }
        Assert.True(session.QuestFlags.SetEquals(flags));
        Assert.True(session.Waypoints.SetEquals([Hub.Id, town.Id]));
    }

    // A synthetic dialogue exercises the quest-save callback without assuming how the campaign reaches the NPC.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_saved_hub_waypoint_still_requires_progress_after_reopening_sqlite(bool finish)
    {
        const string name = "HubProbe", flag = "DoryaniGoToZigguratEndgameSeen";
        var quests = new Poe2Quests([flag], [new(Hub.Id, Hub.Hash, Hub.Act, true)]);
        var npc = new ServerObjectPoe2("Test/Guide", 210, 200, ["Positioned", "NPC"])
        {
            Talks = new Dictionary<int, NpcTalk> { [0] = new(0, "Quests", Sets: [flag]) }
        };
        InstanceSessionPoe2 Connect(AccountService accounts)
        {
            var saved = accounts.FindCharacter(name);
            Assert.NotNull(saved);
            Assert.Equal([Hub.Id], saved.Waypoints);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30),
                walkSpeed: 10, serverObjects: [npc], exits: [new(220, 200, Hub.Hash)], quests: quests,
                area: Poe2Areas.ById("G1_2"), questFlags: saved.QuestFlags, waypoints: saved.Waypoints,
                onQuestFlags: flags => Assert.True(accounts.SetQuestFlags(name, [.. flags]).Ok)) { EndgameOn = true };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return session;
        }

        var hubPin = Convert.FromHexString($"005B00{Hub.Hash:X4}0000100200");
        var folder = Directory.CreateTempSubdirectory("hub-access-");
        string path = Path.Combine(folder.FullName, "saves.db");
        try
        {
            using (var db = new SaveDatabase(path))
            {
                var store = new SqliteAccountStore(db);
                var account = new Account(Guid.NewGuid(), "Probe", "hash", "salt", DateTimeOffset.UtcNow);
                store.AddAccount(account);
                var accounts = new AccountService(store);
                Assert.True(accounts.CreateCharacter(account.Id, name, CharacterClass.Warrior).Ok);
                Assert.True(accounts.SetWaypoints(name, [Hub.Id]).Ok);
                var session = Connect(accounts);
                Assert.Empty(session.Handle(hubPin, 0));
                uint guide = session.ServerObjectId(0);
                session.Handle(Convert.FromHexString($"01A5002000C2660400FF08{guide:X8}000000D2000000C8"), 0);
                session.Handle(InstanceCombatPoe2Tests.Release, 0);
                session.Tick(1);
                Assert.Contains(InstanceNpcsPoe2.Talk(guide, 0), session.Handle(Convert.FromHexString("00A10000"), 1));
                Assert.False(Poe2Endgame.Unlocked(session.QuestFlags));
                if (finish) session.Handle(Convert.FromHexString("00A400"), 2);
                Assert.Equal(finish, Poe2Endgame.Unlocked(session.QuestFlags));
            }

            using var reopened = new SaveDatabase(path);
            var reloaded = new AccountService(new SqliteAccountStore(reopened));
            var pin = Connect(reloaded);
            var walk = Connect(reloaded);
            Assert.True(pin.QuestFlags.SetEquals(finish ? [flag] : []));
            Assert.Empty(walk.Tick(0));
            walk.Handle(ClickExit(walk), 0);
            byte[][] expected = finish ? [InstanceProtocolPoe2.ChangeArea(Hub.Hash)] : [];
            Assert.Equal(expected, walk.Tick(1.5));
            Assert.Equal(expected, pin.Handle(hubPin, 1));
            Assert.Equal(finish ? Hub.Hash : (ushort?)null, walk.LeavingTo);
            Assert.Equal(walk.LeavingTo, pin.LeavingTo);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void The_layout_is_a_hex_grid_around_the_hub_with_maps_of_its_biomes()
    {
        var a = Poe2Atlas.Generate(Rules, 7);
        var b = Poe2Atlas.Generate(Rules, 7);

        Assert.Equal(a.Nodes.Select(n => (n.Q, n.R, n.Area, n.Biome)), b.Nodes.Select(n => (n.Q, n.R, n.Area, n.Biome)));
        Assert.Equal(("G_Endgame_Town", 0, 0), (a.Nodes[0].Area, a.Nodes[0].Q, a.Nodes[0].R));
        Assert.Equal(6, a.Nodes[0].Links.Count);   // the hub's ring is whole
        Assert.InRange(a.Nodes.Count, 200, 3 * Poe2Atlas.DefaultRings * (Poe2Atlas.DefaultRings + 1) + 1);
        // Only weighted maps, never the hub again nor a map of weight 0; Savanna only on grass.
        Assert.All(a.Nodes.Skip(1), n => Assert.Contains(n.Area, new[] { "MapBloomingField", "MapSavanna" }));
        Assert.All(a.Nodes.Where(n => n.Area == "MapSavanna"), n => Assert.Equal("Grass", n.Biome));
        // Links are mutual and between grid neighbours.
        foreach (var n in a.Nodes)
            foreach (int l in n.Links)
            {
                Assert.Contains(n.Id, a.Nodes[l].Links);
                Assert.Equal(1, Poe2Atlas.Distance(n.Q, n.R, a.Nodes[l].Q, a.Nodes[l].R));
            }
        Assert.NotEqual(a.Nodes.Select(n => n.Area), Poe2Atlas.Generate(Rules, 8).Nodes.Select(n => n.Area));
    }

    [Fact]
    public void Completing_a_node_reveals_its_neighbours()
    {
        var layout = Poe2Atlas.Generate(Rules, 7);
        var state = new Poe2Atlas.State(layout);

        Assert.Equal(layout.Nodes[0].Links.Order(), state.Runnable.Select(n => n.Id).Order());
        int first = layout.Nodes[0].Links[0];
        int far = layout.Nodes.First(n => Poe2Atlas.Distance(n.Q, n.R, 0, 0) == 3).Id;
        Assert.False(state.CanRun(far));
        Assert.Null(state.Complete(far));

        var revealed = state.Complete(first)!;

        Assert.True(state.IsCompleted(first));
        Assert.False(state.CanRun(first));
        Assert.All(revealed, id => Assert.Contains(id, layout.Nodes[first].Links));
        Assert.NotEmpty(revealed);
        Assert.Null(state.Complete(first));   // done already
        // A saved state comes back the same.
        var again = new Poe2Atlas.State(layout, [.. state.Completed]);
        Assert.Equal(state.Runnable.Select(n => n.Id), again.Runnable.Select(n => n.Id));
    }

    [Fact]
    public void A_waystone_sets_the_area_level_and_its_mods_the_rewards()
    {
        var tiers = new Poe2Waystones.Tiers(new Dictionary<int, int> { [1] = 65, [15] = 79, [16] = 80 });
        var run = Poe2Waystones.Run(15,
        [
            ("map_pack_size_+%_final_from_map", 8), ("map_item_drop_rarity_+%_final_from_map", 14),
            ("map_number_of_magic_and_rare_packs_+%_final_and_rare_monster_modifiers_chance_+%_final_from_map", 25),
            ("map_number_of_rare_packs_+%", 25), ("map_item_drop_quantity_+%", 10), ("map_map_item_drop_chance_+%_final_from_map", 15),
            ("map_monsters_damage_+%", 20),
        ], tiers);

        Assert.Equal(new Poe2Waystones.MapRun(15, 79, ItemQuantity: 10, ItemRarity: 14, PackSize: 8, MagicPacks: 25, RarePacks: 56,
            WaystoneChance: 15), run);
        Assert.Equal(80, Poe2Waystones.Run(40, [], tiers).AreaLevel);   // clamped to tier 16
        Assert.Equal(66, Poe2Waystones.Run(2, []).AreaLevel);           // without MapTiers: 64 + tier
        Assert.Equal(1080, run.PackCells(1000));
        var rules = new Poe2MonsterRarity.AreaRules(5, 5, 600, 400, [], [], new HashSet<string>());
        var adjusted = run.Adjust(rules)!;
        Assert.Equal((750, 624, 6.25), (adjusted.MagicChance, adjusted.RareChance, adjusted.MagicPacks));
        Assert.Same(rules, Poe2Waystones.Run(1, []).Adjust(rules));
    }

    /// <summary>A waystone's elemental penetration and lower resistances are stats of every monster of its map.</summary>
    [Fact]
    public void A_waystones_modifiers_give_the_maps_monsters_their_stats()
    {
        var run = Poe2Waystones.Run(15, [("map_monsters_penetrate_elemental_resistances_%", 8), ("map_monsters_penetrate_elemental_resistances_%", 5),
            .. new[] { "fire", "cold", "lightning", "chaos" }.Select((e, i) => ($"map_monsters_reduce_enemy_{e}_resistance_%", i + 1)),
            ("map_monsters_additional_strength_ratio_%_for_armour", 40), ("map_monsters_additional_dexterity_ratio_%_for_evasion", 50)]);
        string[] stats = ["base_penetrate_elemental_resistances_%", .. new[] { "fire", "cold", "lightning", "chaos" }.Select(e => $"base_reduce_enemy_{e}_resistance_%"),
            "monster_additional_strength_ratio_%_for_armour", "monster_additional_dexterity_ratio_%_for_evasion"];
        static MonsterObjectPoe2 At(int x, MonsterRarity rarity) => new(x, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = rarity };
        const string zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        Poe2Monster[] monsters = [new(zombie, 2, 65, At(240, MonsterRarity.Normal)), new(zombie, 2, 65, At(250, MonsterRarity.Rare))];
        var map = Session(Savanna, run: run, monsters: monsters);
        for (int i = 0; i < monsters.Length; i++) Assert.Equal([13, 1, 2, 3, 4, 40, 50], stats.Select(s => map.MonsterModStat(i, s)));
        Assert.Equal(0, map.MonsterModStat(monsters.Length, stats[0]));
        Assert.All(stats, s => Assert.Equal(0, Session(Savanna, run: Poe2Waystones.Run(15, []), monsters: monsters).MonsterModStat(0, s)));
        Assert.All(stats, s => Assert.Equal(0, Session(Savanna, monsters: monsters).MonsterModStat(0, s)));
    }

    [Fact]
    public void A_final_map_stat_multiplies_and_a_conditional_one_does_not_count()
    {
        var run = Poe2Waystones.Run(1,
        [
            ("map_monster_potency_+%", 10), ("map_monster_potency_+%_final_from_map", 16), ("map_monster_potency_+%_final_from_map", 16),
            ("map_monster_potency_+%_if_possessed", 50),
            ("map_pack_size_+%", 10), ("map_pack_size_+%_final_from_map", 8),
            ("map_pack_size_+%_in_unidentified_areas", 40), ("map_pack_size_+%_per_atlas_notable_passive_allocated", 5),
            ("map_item_drop_rarity_+%", 50), ("map_item_drop_rarity_+%_final_from_map", 20),
            ("map_map_item_drop_chance_+%", 20), ("map_map_item_drop_chance_+%_final_from_map", 15),
            ("map_number_of_magic_and_rare_packs_+%_and_rare_monster_modifiers_chance_%", 30),
        ]);
        // 1.1 x 1.32 = 1.452, 1.1 x 1.08 = 1.188, 1.5 x 1.2 = 1.8, 1.2 x 1.15 = 1.38.
        Assert.Equal(new Poe2Waystones.MapRun(1, 65, ItemRarity: 80, PackSize: 19, MagicPacks: 30, RarePacks: 30, WaystoneChance: 38,
            MonsterPotency: 45), run);
    }

    [Fact]
    public void A_map_stays_open_however_often_its_player_leaves_and_its_instance_is_kept()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Runnable[0].Id;
        Assert.Equal(Poe2Atlas.SeedFor("Exile"), state.Seed);
        Assert.Contains("no node", Poe2Endgame.Activate("Exile", 9999, new(1, 65)).Why);

        var (map, why) = Poe2Endgame.Activate("Exile", node, new(3, 67));

        Assert.Null(why);
        Assert.Equal((node, 0ul), (map!.Node, map.Instance));
        Assert.Equal(map, Poe2Endgame.TakePortal("Exile"));
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 42);
        // KeywordPopups row 320: "Most areas allow unlimited leaving and re-entry".
        for (int i = 0; i < 10; i++)
        {
            var hub = Session(Hub);
            Assert.Equal([InstanceProtocolPoe2.ChangeArea(map.Hash)], hub.Handle(Chat("/atlas enter"), 1));
            Assert.Equal((42ul, map.Seed), (hub.EnteringMap!.Instance, hub.EnteringMap.Seed));
        }
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 43);   // the first expired: the portals lead to the one that replaced it
        Assert.Equal(43ul, Poe2Endgame.OpenOf("Exile")!.Instance);
        Assert.Contains("not revealed", Poe2Endgame.Activate("Exile", state.Layout.Nodes.First(n => !state.IsRevealed(n.Id)).Id, new(1, 65)).Why);
    }

    [Fact]
    public void An_older_run_of_the_same_area_neither_takes_over_the_open_one_nor_completes_it()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Runnable.First(n => n.Area == Blooming.Id).Id;
        var old = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        Poe2Endgame.Entered("Exile", old.Hash, old.Seed, 42);
        var saved = new List<SavedAtlasPoe2>();
        var session = Session(Blooming, map: old, onAtlas: saved.Add,
            monsters: [new(CrowBell, 1, 65, new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents))]);
        var open = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;   // a second waystone on the same node

        Poe2Endgame.Entered("Exile", old.Hash, old.Seed, 42);
        Punch(session);

        Assert.True(session.MonsterDead(0));
        Assert.Null(Poe2Endgame.RunIn("Exile", old.Hash, old.Seed));
        Assert.Equal(open, Poe2Endgame.OpenOf("Exile"));   // no instance yet, not completed
        Assert.False(state.IsCompleted(node));
        Assert.Empty(saved);
    }

    [Fact]
    public void A_maps_town_portal_leads_back_into_its_run_and_closes_when_another_map_opens()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id).Id;
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 42);
        void Cast()
        {
            var field = Session(Blooming, map: map, portalInstance: 42);
            field.Handle(Convert.FromHexString("00D000"), 1);
            field.Tick(3);
            Assert.Equal((Hub.Hash, 42ul), (Poe2TownPortals.Of("Exile")!.Town, Poe2TownPortals.Of("Exile")!.Instance));
            Assert.Same(map.Run, Poe2TownPortals.Of("Exile")!.FromMap!.Run);
        }
        Cast();
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 43);   // 42 expired, and /atlas enter made the level again

        var hub = Session(Hub, portalInstance: 1);
        hub.Tick(0);
        hub.Handle(Convert.FromHexString($"01A5002000C2660400FF08{hub.TownPortal!.Value.Id:X8}000000D2000000C8"), 1);
        hub.Tick(3);

        Assert.Equal(map.Hash, hub.LeavingTo);
        Assert.Equal((43ul, map.Seed), (hub.EnteringMap!.Instance, hub.EnteringMap.Seed));
        Assert.NotNull(hub.LeavingByPortal!.ArriveAt);

        Cast();
        var next = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)], portalInstance: 1);
        next.Handle(Chat($"/atlas run {node}"), 1);

        Assert.NotEqual(map.Seed, next.EnteringMap!.Seed);
        Assert.Null(Poe2TownPortals.Of("Exile"));
    }

    [Fact]
    public void A_seed_the_server_cannot_generate_is_passed_over_and_a_map_it_never_can_keeps_the_waystone()
    {
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First();
        var tried = new List<uint>();

        uint seed = Poe2Endgame.PickSeed("Exile", node.Id, (area, seed) => { Assert.Equal(node.Area, area); tried.Add(seed); return tried.Count == 3; });

        Assert.Equal(3, tried.Distinct().Count());
        Assert.Equal(tried[2], seed);
        Assert.Equal(seed, Poe2Endgame.Activate("Exile", node.Id, new(3, 67), seed: seed).Map!.Seed);
        Poe2Endgame.Reset();
        int asked = 0;
        Assert.Equal(0u, Poe2Endgame.PickSeed("Exile", node.Id, (_, _) => { asked++; return false; }));
        Assert.Equal(Poe2Endgame.SeedTries, asked);
        Assert.Contains("cannot make", Poe2Endgame.Activate("Exile", node.Id, new(3, 67), seed: 0).Why);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));
    }

    // Ticks until the line is in the chat or the player leaves for the map.
    static void Until(InstanceSessionPoe2 hub, string line)
    {
        byte[] told = InstanceShopPoe2.ChatLine(line);
        Assert.True(SpinWait.SpinUntil(() => hub.Tick(6).Any(m => m.AsSpan().SequenceEqual(told)) || hub.LeavingTo is not null, 10_000), line);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_hub_goes_on_while_a_map_is_made_and_only_a_made_one_takes_the_waystone(bool made)
    {
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First();
        using var ready = new ManualResetEventSlim();
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1), new SavedItem(1, 1, 0, Waystone.Hash, 1)],
            generates: (_, _) => ready.Wait(5000) && made);

        Assert.Equal([InstanceShopPoe2.ChatLine($"Node {node.Id}: its map is being made ...")], hub.Handle(Chat($"/atlas run {node.Id}"), 1));
        hub.Tick(2);
        Assert.Equal([InstanceShopPoe2.ChatLine("A map is being made already.")], hub.Handle(Chat($"/atlas run {node.Id}"), 3));
        Assert.False(ready.IsSet);
        Assert.Null(hub.LeavingTo);
        Assert.Equal(2, hub.MainInventory.Count);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));

        ready.Set();
        Until(hub, $"Cannot run node {node.Id}: this server cannot make {node.Area} so that it can be completed yet. You kept your waystone. Try again.");

        Assert.Equal(made ? 1 : 2, hub.MainInventory.Count);
        Assert.Equal(made, hub.LeavingTo == Poe2Areas.ById(node.Area)!.Hash);
        Assert.Equal(made ? node.Id : (int?)null, Poe2Endgame.OpenOf("Exile")?.Node);
        Assert.Equal(made ? node.Id : (int?)null, hub.EnteringMap?.Node);
    }

    [Fact]
    public void A_waystone_gone_while_its_map_is_made_opens_nothing()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id;
        using var ready = new ManualResetEventSlim();
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)], generates: (_, _) => ready.Wait(5000));
        hub.Handle(Chat($"/atlas run {node}"), 1);
        hub.Handle(Convert.FromHexString($"002A0000000001{hub.MainInventory.Single().Id:X8}000000"), 2);   // onto the cursor
        Assert.Empty(hub.MainInventory);

        ready.Set();
        Until(hub, $"Cannot run node {node}: its waystone is no longer in your inventory.");

        Assert.Null(hub.LeavingTo);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));
    }

    [Fact]
    public void A_fault_while_a_map_is_made_keeps_the_waystone_and_the_next_try_works()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id, asked = 0;
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)],
            generates: (_, _) => Interlocked.Increment(ref asked) > 1 ? true : throw new InvalidOperationException("made up"));
        hub.Handle(Chat($"/atlas run {node}"), 1);
        Until(hub, $"Cannot run node {node}: its map could not be made.");
        Assert.Null(hub.LeavingTo);
        Assert.Single(hub.MainInventory);

        hub.Handle(Chat($"/atlas run {node}"), 5);
        Until(hub, "(leaves)");
        Assert.Equal(node, hub.EnteringMap!.Node);
    }

    [Fact]
    public void A_map_is_at_its_waystones_level()
    {
        // MapTiers: tier 1 is area level 65, tier 15 is 79; WorldAreas has every map at 65.
        var tier15 = Poe2Waystones.Run(15, []);
        Assert.Equal((byte)79, Poe2Endgame.AtLevel(Blooming, tier15)!.Level);
        Assert.Equal(Blooming, Poe2Endgame.AtLevel(Blooming, null));
        Assert.Null(Poe2Endgame.AtLevel(null, tier15));
    }

    [Fact]
    public async Task Portal_reservations_overlapping_first_entry_and_completion_keep_one_instance()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        var map = Poe2Endgame.Activate("Exile", state.Runnable[0].Id, new(1, 65)).Map!;
        var first = Poe2Endgame.TakePortal("Exile")!;
        var allowEntry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = Enter();
        async Task<Poe2Endgame.OpenMap?> Enter()
        {
            await allowEntry.Task;
            return Poe2Endgame.Entered("Exile", first.Hash, first.Seed, 42);
        }
        Assert.Equal(0ul, Poe2Endgame.TakePortal("Exile")!.Instance);
        allowEntry.SetResult();
        Assert.Equal(42ul, (await entry)!.Instance);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var takes = Enumerable.Range(0, 10).Select(async _ =>
        {
            await start.Task;
            return Poe2Endgame.TakePortal("Exile");
        }).ToArray();
        var kills = Enumerable.Range(0, 2).Select(async _ =>
        {
            await start.Task;
            return Poe2Endgame.Complete("Exile", map.Run);
        }).ToArray();
        start.SetResult();
        var taken = (await Task.WhenAll(takes)).OfType<Poe2Endgame.OpenMap>().ToArray();
        Assert.Single((await Task.WhenAll(kills)).OfType<IReadOnlyList<int>>());
        Assert.Equal(10, taken.Length);   // entries are not counted
        Assert.All(taken, portal => Assert.Equal(42ul, portal.Instance));
        var final = Poe2Endgame.OpenOf("Exile")!;
        Assert.Equal((true, 42ul), (final.Completed, final.Instance));
        Assert.True(state.IsCompleted(map.Node));
    }

    [Fact]
    public void The_hub_opens_with_the_campaigns_flags()
    {
        Assert.False(Poe2Endgame.Unlocked(["Visited-G1_1"]));
        Assert.True(Poe2Endgame.Unlocked(["DoryaniGoToZigguratEndgameSeen"]));
        Assert.False(Poe2Endgame.Unlocked(["EndGameAvailable", "EndGameEnabled"]));   // not in the hub's RequiredFlags
        Assert.True(Poe2Endgame.Unlocked(["Visited-G_Endgame_Town"]));                 // has been there
        Assert.True(Poe2Endgame.IsHub(6510));
        Assert.Equal(Hub, Poe2Areas.ByHash(6510));

        var locked = Session(Blooming);
        Assert.Single(locked.Handle(Chat("/atlas hub"), 1));   // a chat line: not yet
        Assert.Null(locked.LeavingTo);

        var open = Session(Blooming, flags: ["DoryaniGoToZigguratEndgameSeen"]);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(6510)], open.Handle(Chat("/atlas hub"), 1));
        Assert.True(open.LeavingAtWaypoint);
        // The World panel's pin of the hub travels too.
        var pin = Session(Blooming, flags: ["DoryaniGoToZigguratEndgameSeen"]);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(6510)], pin.Handle(Convert.FromHexString("005B00196E00001002" + "00"), 1));
        // Off: /atlas is any chat line.
        Assert.Empty(Session(Blooming, flags: ["DoryaniGoToZigguratEndgameSeen"], on: false).Handle(Chat("/atlas hub"), 1));
    }

    static readonly Poe2Items.ItemType Waystone = new("Metadata/Items/MapKeys/MapKeyTier3", 803, "Waystone (Tier 3)", 0x5a5a5a5a, 1, 1, 1, 1,
        ["Base"], WaystoneTier: 3);

    [Fact]
    public void A_waystone_run_from_the_hub_takes_the_waystone_into_the_node()
    {
        var hub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)]);
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Runnable.First();

        var sent = hub.Handle(Chat($"/atlas run {node.Id}"), 1);

        Assert.Equal(InstanceProtocolPoe2.ChangeArea(Poe2Areas.ById(node.Area)!.Hash), sent[^1]);
        Assert.DoesNotContain(hub.MainInventory, e => e.Item.TypeHash == Waystone.Hash);
        Assert.Equal((node.Id, 67), (hub.EnteringMap!.Node, hub.EnteringMap.Run.AreaLevel));
        // Without a waystone or outside the hub: a chat line and no travel.
        var empty = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"]);
        Assert.Single(empty.Handle(Chat($"/atlas run {node.Id}"), 1));
        Assert.Null(empty.LeavingTo);
        var away = Session(Blooming, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)]);
        Assert.Single(away.Handle(Chat($"/atlas run {node.Id}"), 1));
        Assert.Null(away.LeavingTo);
        // Back in the hub, /atlas enter leads into the same map.
        var back = Session(Hub);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(Poe2Areas.ById(node.Area)!.Hash)], back.Handle(Chat("/atlas enter"), 1));
    }

    [Fact]
    public void A_hidden_and_a_completed_node_keep_the_waystone()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int done = state.Runnable[0].Id;
        Assert.NotNull(state.Complete(done));
        foreach (int node in new[] { state.Layout.Nodes.First(n => !state.IsRevealed(n.Id)).Id, done })
        {
            var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)]);
            Assert.Single(hub.Handle(Chat($"/atlas run {node}"), 1));
            Assert.Null(hub.LeavingTo);
            Assert.Null(Poe2Endgame.OpenOf("Exile"));
            Assert.Contains(hub.MainInventory, e => e.Item.TypeHash == Waystone.Hash);
        }
    }

    // The client's own Atlas panel and map device (Poe2ClientLayouts.g.cs, code ids): nothing maps their places to our nodes yet, so
    // none of them may spend a waystone. The bodies are zeros of the layouts' lengths.
    [Fact]
    public void The_atlas_panels_messages_are_dropped_and_keep_the_waystone()
    {
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)]);
        (ushort Id, int Body)[] messages = [(0x93, 17), (0x94, 22), (0xa0, 6), (0x107, 13), (0x18d, 2), (0x2f0, 9), (0x303, 2), (0x35b, 10), (0x365, 9)];
        foreach (var (id, body) in messages)
        {
            Assert.Empty(hub.Handle([(byte)(id >> 8), (byte)id, .. new byte[body]], 1));
            Assert.Equal(1, hub.CataloguedIgnored[id]);
        }
        Assert.Null(hub.LeavingTo);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));
        Assert.Contains(hub.MainInventory, e => e.Item.TypeHash == Waystone.Hash);
    }

    [Theory]
    [InlineData("missing", "the map could not be generated")]
    [InlineData("empty", "no map boss or rare monster was placed")]
    [InlineData("inactive", "no map boss or rare monster was placed")]
    [InlineData("cut off", "a required monster is cut off from the entrance")]
    [InlineData("bad entrance", "no walkable map entrance")]
    public void A_failed_map_keeps_the_waystone_and_a_retry_spends_it_once(string failure, string reason)
    {
        var (state, node) = WayToSavanna();   // no boss in the tables: the rares are the objective
        var rare = new Poe2Monster("Rare", 1, 65, new MonsterObjectPoe2(2, 0, 1, MonsterObjectPoe2.BaseComponents)
            { Rarity = MonsterRarity.Rare });
        var valid = new Poe2MapEncounter([1, 1, 1], 3, 1, (0, 0), [rare]);
        Poe2MapEncounter? roll = failure switch
        {
            "missing" => null,
            "empty" => valid with { Monsters = [] },
            "inactive" => valid with { Monsters = [rare with { Dormant = true }, rare with { Object = rare.Object with { Life = 0 } }] },
            "cut off" => valid with { Cells = [1, 0, 1], Monsters = [rare, rare with { Object = rare.Object with { GridX = 0 } }] },
            _ => valid with { Spawn = (3, 0) },
        };
        var seeds = new HashSet<uint>();
        var saves = new List<IReadOnlyList<SavedItem>>();
        var hub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], items: [new SavedItem(1, 0, 0, Waystone.Hash, 1, ItemLevel: 62)],
            prepare: map => { Assert.True(seeds.Add(map.Seed)); return roll; }, onItems: saves.Add);
        var original = Assert.Single(hub.MainInventory);
        saves.Clear();
        for (int i = 1; i <= 2; i++)
        {
            var message = Assert.Single(hub.Handle(Chat($"/atlas run {node}"), i));
            Assert.Equal(InstanceShopPoe2.ChatLine($"Cannot run node {node}: {reason}. You kept your waystone. Try again."), message);
            Assert.Same(original, Assert.Single(hub.MainInventory));
            Assert.Empty(saves);
            Assert.True(state.CanRun(node));
            Assert.Null(hub.LeavingTo);
            Assert.Null(hub.EnteringMap);
            Assert.Null(Poe2Endgame.OpenOf("Exile"));
        }
        roll = valid;
        hub.Handle(Chat($"/atlas run {node}"), 3);
        Assert.Equal(3, seeds.Count);
        Assert.Equal(Savanna.Hash, hub.LeavingTo);
        Assert.Empty(hub.MainInventory);
        Assert.DoesNotContain(Assert.Single(saves), i => i.TypeHash == Waystone.Hash);
        Assert.Same(valid, hub.EnteringMap!.Encounter);
        Assert.Same(hub.EnteringMap.Run, Poe2Endgame.OpenOf("Exile")!.Run);
        Assert.True(state.CanRun(node));
        var entered = Session(Savanna, monsters: valid.Monsters, run: hub.EnteringMap.Run);
        Assert.Equal(InstanceSessionPoe2.MapObjective.RareMonsters, entered.Objective);
    }

    [Fact]
    public void A_refused_replacement_keeps_the_previous_portals()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        var old = Poe2Endgame.Activate("Exile", state.Runnable[0].Id, new(1, 65)).Map!;
        Assert.NotNull(Poe2Endgame.TakePortal("Exile"));
        var before = Poe2Endgame.OpenOf("Exile");
        Assert.Null(Poe2Endgame.Activate("Exile", state.Runnable[1].Id, new(3, 67), _ => null).Map);
        Assert.Same(before, Poe2Endgame.OpenOf("Exile"));
        Assert.Equal(old.Seed, Poe2Endgame.TakePortal("Exile")!.Seed);
    }

    [Fact]
    public void Killing_the_map_boss_completes_the_node_and_saves_the_atlas()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Runnable.First(n => n.Area == "MapBloomingField");
        var (map, _) = Poe2Endgame.Activate("Exile", node.Id, new(1, 65));
        var saved = new List<SavedAtlasPoe2>();
        Poe2Monster[] monsters =
        [
            new(CrowBell, 1, 65, new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents)),
            new("NonBossRare", 2, 65, new MonsterObjectPoe2(250, 250, 100, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }),
            new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 65, new MonsterObjectPoe2(260, 260, 100, MonsterObjectPoe2.BaseComponents)),
        ];
        var session = Session(Blooming, monsters: monsters, map: map, onAtlas: saved.Add);

        Assert.Equal(InstanceSessionPoe2.MapObjective.MapBoss, session.Objective);
        session.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.PunchId.ToString("X8") + "0400FF00" + "00000001" + "00000000"), 0);
        session.Tick(0.4);

        Assert.Equal(100, session.MonsterLife(1));  // a named boss takes priority over every rare
        Assert.True(state.IsCompleted(node.Id));
        Assert.Contains(node.Id, Assert.Single(saved).Completed);
        Assert.True(Poe2Endgame.OpenOf("Exile")!.Completed);
    }

    // Count Geonor hides when he transforms and never dies; the citadel's boss list names both his forms.
    [Fact]
    public void A_boss_of_two_forms_completes_the_map_when_the_last_form_dies()
    {
        const string Count = Act1BossScripts.GeonorMap, Wolf = Act1BossScripts.PutridWolfMap;
        Poe2Endgame.Rules = Rules with { Bosses = new Dictionary<string, IReadOnlyList<string>> { ["MapBloomingField"] = [Count, Wolf] } };
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Runnable.First(n => n.Area == "MapBloomingField");
        var (map, _) = Poe2Endgame.Activate("Exile", node.Id, new(1, 65));
        var session = Session(Blooming, map: map, monsters:
        [
            new(Count, 1577, 65, new MonsterObjectPoe2(260, 260, 1000, MonsterObjectPoe2.BaseComponents)),
            new(Wolf, 1581, 65, new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents)),
        ]);

        Punch(session);

        Assert.True(state.IsCompleted(node.Id));
    }

    // Beaten on an earlier visit (Poe2Monster.Killed); his wolf is kept back and never comes.
    [Fact]
    public void The_last_form_of_a_beaten_boss_is_no_boss_left_on_the_next_visit()
    {
        const string Count = Act1BossScripts.GeonorMap, Wolf = Act1BossScripts.PutridWolfMap;
        Poe2Endgame.Rules = Rules with { Bosses = new Dictionary<string, IReadOnlyList<string>> { ["MapBloomingField"] = [Count, Wolf] } };
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == "MapBloomingField");
        var (map, _) = Poe2Endgame.Activate("Exile", node.Id, new(1, 65));
        InstanceSessionPoe2 Visit(bool beaten) => Session(Blooming, map: map, monsters:
        [
            new(Count, 1577, 65, new MonsterObjectPoe2(260, 260, 1000, MonsterObjectPoe2.BaseComponents)) { Killed = beaten },
            new(Wolf, 1581, 65, new MonsterObjectPoe2(260, 260, 1000, MonsterObjectPoe2.BaseComponents)) { Dormant = true },
        ]);

        Assert.Equal(InstanceSessionPoe2.MapObjective.MapBoss, Visit(false).Objective);
        Assert.Equal(InstanceSessionPoe2.MapObjective.None, Visit(true).Objective);
    }

    [Fact]
    public void Rare_monsters_do_not_complete_a_map_without_its_boss()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Runnable.First(n => n.Area == "MapBloomingField");
        var (map, _) = Poe2Endgame.Activate("Exile", node.Id, new(1, 65));
        Poe2Monster[] monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 65,
            new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare })];
        var session = Session(Blooming, monsters: monsters, map: map);

        // KeywordPopups row 392: "To complete a Map, defeat the Boss."
        Assert.Equal(InstanceSessionPoe2.MapObjective.None, session.Objective);
        session.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.PunchId.ToString("X8") + "0400FF00" + "00000001" + "00000000"), 0);
        session.Tick(0.4);
        Assert.False(state.IsCompleted(node.Id));
    }

    // The hit that kills the monster at (201, 200).
    static void Punch(InstanceSessionPoe2 session)
    {
        session.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.PunchId.ToString("X8") + "0400FF00" + "00000001" + "00000000"), 0);
        session.Tick(0.4);
    }

    [Theory]
    [InlineData(false, InstanceSessionPoe2.MapObjective.RareMonsters, 1)]   // no boss in the tables: the rares stand in
    [InlineData(true, InstanceSessionPoe2.MapObjective.AllMonsters, 2)]     // ClientStrings2 row 144: "Clear out all monsters in the Hideout"
    public void An_area_the_game_lists_no_boss_for_can_be_completed(bool hideout, InstanceSessionPoe2.MapObjective objective, int kills)
    {
        if (hideout) Poe2Endgame.Rules = Rules with { Objectives = new Dictionary<string, string> { ["MapSavanna"] = Poe2Atlas.HideoutObjective } };
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Layout.Nodes.First(n => n.Area == "MapSavanna");
        // The way to the node: every other map is done.
        foreach (var n in state.Layout.Nodes.Where(n => n.Id != node.Id).OrderBy(n => Poe2Atlas.Distance(n.Q, n.R, 0, 0))) state.Complete(n.Id);
        var (map, why) = Poe2Endgame.Activate("Exile", node.Id, new(1, 65));
        Assert.Null(why);
        Poe2Monster Zombie(ushort id, int x, MonsterRarity rarity) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", id, 65,
            new MonsterObjectPoe2(x, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });
        var session = Session(Savanna, monsters: [Zombie(1736, 201, MonsterRarity.Rare), Zombie(1737, 260, MonsterRarity.Normal)], map: map);

        Assert.Equal(objective, session.Objective);
        Punch(session);
        Assert.Equal(kills == 1, state.IsCompleted(node.Id));
    }

    [Fact]
    public void A_map_with_nothing_to_defeat_keeps_the_waystone()
    {
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First();
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)], enemies: area => area != node.Area);

        Assert.Single(hub.Handle(Chat($"/atlas run {node.Id}"), 1));

        Assert.Null(hub.LeavingTo);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));
        Assert.Contains(hub.MainInventory, e => e.Item.TypeHash == Waystone.Hash);
    }

    [Theory]
    [InlineData("MapBloomingField")]   // its boss is not placed
    [InlineData("MapSavanna")]         // no boss in the tables, and no rare monster rolled
    public void A_map_that_nothing_completes_gives_its_waystone_back_once(string area)
    {
        string[] flags = ["DoryaniGoToZigguratEndgameSeen"];
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Layout.Nodes.First(n => n.Area == area);
        foreach (var n in state.Layout.Nodes.Where(n => n.Id != node.Id).OrderBy(n => Poe2Atlas.Distance(n.Q, n.R, 0, 0))) state.Complete(n.Id);
        var hub = Session(Hub, flags, items: [new SavedItem(1, 3, 0, Waystone.Hash, 1, ItemLevel: 67)]);
        hub.Handle(Chat($"/atlas run {node.Id}"), 1);
        Assert.DoesNotContain(hub.SavedItems, i => i.TypeHash == Waystone.Hash);
        InstanceSessionPoe2 Enter() => Session(Poe2Areas.ById(area)!, flags, items: hub.SavedItems, map: hub.EnteringMap, monsters:
            [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 65, new MonsterObjectPoe2(260, 200, 1, MonsterObjectPoe2.BaseComponents))]);

        var map = Enter();

        var back = Assert.Single(map.SavedItems, i => i.TypeHash == Waystone.Hash);
        Assert.Equal((3, 0, 67), (back.X, back.Y, back.ItemLevel));
        Assert.Equal((Hub.Hash, true), (map.LeavingTo, map.LeavingAtWaypoint));
        Assert.Null(Poe2Endgame.OpenOf("Exile"));
        Assert.True(state.CanRun(node.Id));
        Assert.DoesNotContain(Enter().SavedItems, i => i.TypeHash == Waystone.Hash);   // a second time: nothing more
    }

    [Fact]
    public void A_map_with_its_boss_stays_open_and_keeps_the_waystone_spent()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id).Id;
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)]);
        hub.Handle(Chat($"/atlas run {node}"), 1);

        var map = Session(Blooming, ["DoryaniGoToZigguratEndgameSeen"], items: hub.SavedItems, map: hub.EnteringMap,
            monsters: [new(CrowBell, 1, 65, new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents))]);

        Assert.Null(map.LeavingTo);
        Assert.NotNull(Poe2Endgame.OpenOf("Exile"));
        Assert.DoesNotContain(map.SavedItems, i => i.TypeHash == Waystone.Hash);
    }

    [Fact]
    public void What_was_killed_on_an_earlier_visit_is_not_left_to_defeat()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        var node = state.Layout.Nodes.First(n => n.Area == "MapSavanna");      // no boss in the tables: the rares stand in
        foreach (var n in state.Layout.Nodes.Where(n => n.Id != node.Id).OrderBy(n => Poe2Atlas.Distance(n.Q, n.R, 0, 0))) state.Complete(n.Id);
        var (map, _) = Poe2Endgame.Activate("Exile", node.Id, new(1, 65));
        const string zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        static MonsterObjectPoe2 At(int x) => new(x, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare };
        var session = Session(Savanna, map: map, monsters:
            [new(zombie, 2, 65, At(240)) { Killed = true }, new(zombie, 2, 65, At(250))]);

        Assert.Equal(InstanceSessionPoe2.MapObjective.RareMonsters, session.Objective);
        session.KillMonster(1, 0);

        Assert.True(state.IsCompleted(node.Id));                                          // the other rare one is dead already
    }

    // The save as it comes back from Auth.
    static SavedAtlasPoe2 Written(SavedAtlasPoe2? atlas) =>
        JsonSerializer.Deserialize<SavedAtlasPoe2>(JsonSerializer.Serialize(Assert.IsType<SavedAtlasPoe2>(atlas), InstanceControl.Json), InstanceControl.Json)!;

    [Fact]
    public void An_open_map_outlives_a_restart_and_is_completed_after_it()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id).Id;
        SavedAtlasPoe2? saved = null;
        var writes = new List<string>();
        var hub = Session(Hub, items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)], onAtlasWithItems: a => { saved = a; writes.Add("atlas"); },
            onItems: items => writes.Add($"items {items.Count(i => i.TypeHash == Waystone.Hash)}"));
        writes.Clear();
        hub.Handle(Chat($"/atlas run {node}"), 1);
        Assert.Equal(["atlas", "items 0"], writes);   // the Atlas goes along with the item save behind it
        var map = hub.EnteringMap!;
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 42);

        Poe2Endgame.Reset();
        var state = Poe2Endgame.Load("Exile", Written(saved))!;

        var back = Session(Hub);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(map.Hash)], back.Handle(Chat("/atlas enter"), 1));
        var open = back.EnteringMap!;
        Assert.Equal((map.Node, map.Area, map.Run, map.Seed, 0ul, false), (open.Node, open.Area, open.Run, open.Seed, open.Instance, open.Completed));
        Assert.Equal(Waystone.Hash, open.Waystone!.TypeHash);
        Punch(Session(Blooming, map: Poe2Endgame.RunIn("Exile", map.Hash, map.Seed), onAtlas: a => saved = a,
            monsters: [new(CrowBell, 1, 65, new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents))]));
        Assert.True(state.IsCompleted(node));

        Poe2Endgame.Reset();
        Assert.True(Poe2Endgame.Load("Exile", Written(saved))!.IsCompleted(node));
        Assert.True(Poe2Endgame.OpenOf("Exile")!.Completed);
    }

    [Fact]
    public void A_run_after_a_restart_does_not_draw_the_seed_of_one_before_it()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id;
        var before = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var saved = Written(Poe2Endgame.Save("Exile"));

        Poe2Endgame.Reset();
        Poe2Endgame.Load("Exile", saved);

        Assert.NotEqual(before.Seed, Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!.Seed);
    }

    [Fact]
    public void A_waystone_given_back_closes_the_map_in_the_save_too()
    {
        int node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id).Id;
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65), waystone: new SavedItem(1, 0, 0, Waystone.Hash, 1)).Map!;
        var saved = Poe2Endgame.Save("Exile")!;
        Assert.NotNull(saved.Open);

        Session(Blooming, ["DoryaniGoToZigguratEndgameSeen"], items: [], map: map, onAtlasWithItems: a => saved = a);   // its boss is not placed

        Assert.Null(saved.Open);
    }

    [Fact]
    public void The_save_decides_about_the_open_map_and_a_completed_node_stays()
    {
        var state = Poe2Endgame.Load("Exile", new(0, []))!;                     // never saved before
        int node = state.Runnable[0].Id;
        var before = Written(Poe2Endgame.Save("Exile"));
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var opened = Written(Poe2Endgame.Save("Exile"));
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 42);

        Poe2Endgame.Load("Exile", opened);
        Assert.Equal(42ul, Poe2Endgame.OpenOf("Exile")!.Instance);              // a change of area keeps the instance
        Poe2Endgame.Complete("Exile", map.Run);
        Assert.True(Poe2Endgame.Load("Exile", opened)!.IsCompleted(node));      // the write of the completed node failed
        Assert.True(Poe2Endgame.OpenOf("Exile")!.Completed);
        Assert.Contains(node, Poe2Endgame.Save("Exile")!.Completed);            // so the next write has it
        Poe2Endgame.Load("Exile", before);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));                               // the write that opened the map failed
        Poe2Endgame.Load("Exile", opened with { Open = opened.Open! with { Area = "MapGone" } });
        Assert.Null(Poe2Endgame.OpenOf("Exile"));                               // no longer that node's map
        Assert.True(Poe2Endgame.Load("Exile", new(0, []))!.IsCompleted(node));  // never saved, and the key is the character's id: still its own
        Assert.False(Poe2Endgame.Load("Exile", new(state.Seed + 1, []))!.IsCompleted(node));   // the save has another Atlas
    }

    [Fact]
    public void A_save_from_before_the_open_map_was_kept_still_loads()
    {
        var saved = JsonSerializer.Deserialize<SavedAtlasPoe2>("""{"Seed":7,"Completed":[0]}""")!;

        Assert.Null(saved.Open);
        Assert.Equal(0, saved.Runs);
        Assert.Equal(7u, Poe2Endgame.Load("Exile", saved)!.Seed);
        Assert.Null(Poe2Endgame.OpenOf("Exile"));
    }

    [Fact]
    public void The_write_that_pays_the_waystone_holds_the_new_map_and_not_the_one_before()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Runnable[0].Id;
        var before = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        SavedAtlasPoe2? written = null;
        var hub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)],
            onAtlasWithItems: a => written = a, commitCost: _ => true);

        hub.Handle(Chat($"/atlas run {node}"), 1);

        Assert.NotEqual(before.Seed, written!.Open!.Seed);
        Assert.Equal(Poe2Endgame.OpenOf("Exile")!.Seed, written.Open.Seed);
    }

    // MapSavanna, which has no boss in the tables, with every other map done: the way to it is open.
    static (Poe2Atlas.State State, int Node) WayToSavanna()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Layout.Nodes.First(n => n.Area == "MapSavanna").Id;
        foreach (var n in state.Layout.Nodes.Where(n => n.Id != node).OrderBy(n => Poe2Atlas.Distance(n.Q, n.R, 0, 0))) state.Complete(n.Id);
        return (state, node);
    }

    static Poe2Monster Target(int x, MonsterRarity rarity = MonsterRarity.Rare) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 65,
        new MonsterObjectPoe2(x, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });

    // BOSS-09, after ExileX2 61b85996f: out by a town portal and in again by the map device.
    [Fact]
    public void A_rare_and_a_unique_to_defeat_outlast_a_portal_trip_and_complete_the_map_once()
    {
        var (state, node) = WayToSavanna();
        var hub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], items: [new SavedItem(1, 0, 0, Waystone.Hash, 1)]);
        hub.Handle(Chat($"/atlas run {node}"), 0);
        var map = hub.EnteringMap!;
        var instances = new InstanceRegistry();
        var instance = instances.EnterNew(map.Hash, "Exile", seed: map.Seed);
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, instance.Id);
        var saved = new List<SavedAtlasPoe2>();
        var memory = new Poe2InstanceMonsters();
        int rolls = 0;
        Poe2InstanceMonsters.Visit Enter() => memory.Enter($"{map.Hash:x4}|{instance.Id}", instance.Lifetime, () =>
        {
            rolls++;
            return [Target(230, MonsterRarity.Normal), Target(240, MonsterRarity.Normal), Target(250), Target(260, MonsterRarity.Unique)];
        });
        InstanceSessionPoe2 Play(Poe2InstanceMonsters.Visit visit) =>
            Session(Savanna, monsters: visit.Monsters, map: map, onAtlas: saved.Add, portalInstance: instance.Id);
        var visit = Enter();
        var first = Play(visit);
        Assert.Equal(InstanceSessionPoe2.MapObjective.RareMonsters, first.Objective);
        for (int i = 0; i < 3; i++) first.KillMonster(i, i);
        Assert.False(state.IsCompleted(node));

        first.Handle(Convert.FromHexString("00D000"), 3);
        first.Tick(5);
        var portal = first.TownPortal!.Value;
        first.Handle(Convert.FromHexString($"01A5002000C2660400FF08{portal.Id:X8}{portal.X:X8}{portal.Y:X8}"), 6);
        first.Tick(7);
        Assert.Equal(Hub.Hash, first.LeavingTo);
        Assert.Equal(new InstanceSessionPoe2.PortalTravel(0, null), first.LeavingByPortal);
        Assert.Equal(instance.Id, Poe2TownPortals.Of("Exile")!.Instance);
        memory.Leave(visit, first.MonsterBeaten);
        instances.Leave(instance.Id, "Exile");
        var back = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"]);
        back.Handle(Chat("/atlas enter"), 8);
        Assert.Same(instance, instances.EnterExisting(back.EnteringMap!.Instance, "Exile", expectedArea: back.LeavingTo));
        Assert.Same(map.Run, back.EnteringMap.Run);

        var again = Enter();
        var overlapping = Enter();                                                        // a second connection to the same visit
        Assert.Equal(1, rolls);
        Assert.Equal(MonsterRarity.Unique, Assert.Single(again.Monsters, m => !m.Killed).Object.Rarity);
        var (second, duplicate) = (Play(again), Play(overlapping));
        Assert.Equal(InstanceSessionPoe2.MapObjective.RareMonsters, second.Objective);
        Assert.Empty(saved);
        second.KillMonster(3, 0);
        Assert.True(state.IsCompleted(node));
        Assert.Contains(node, Assert.Single(saved).Completed);

        // The same kill again: in this session, and from the other one whose own copy still lived.
        var kill = typeof(InstanceSessionPoe2).GetMethod("MapObjectiveKill", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Empty((IEnumerable<byte[]>)kill.Invoke(second, [3])!);
        duplicate.KillMonster(3, 0);
        Assert.Single(saved);
        memory.Leave(again, second.MonsterBeaten);
        memory.Leave(overlapping, duplicate.MonsterBeaten);
        Assert.Equal(4, memory.Killed($"{map.Hash:x4}|{instance.Id}"));
    }

    static void Resurrect(InstanceSessionPoe2 session, double now)
    {
        foreach (string message in new[] { "01FF0001", "006C0000", "01FF0000" }) session.Handle(Convert.FromHexString(message), now);
    }

    // Whether the player stays or goes out and in again, the count is the same.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_rare_brought_back_by_Resurrect_at_Checkpoint_is_to_be_defeated_again(bool leave)
    {
        var (state, node) = WayToSavanna();
        var (map, _) = Poe2Endgame.Activate("Exile", node, new(1, 65));
        var memory = new Poe2InstanceMonsters();
        Poe2InstanceMonsters.Visit Enter() => memory.Enter("k", TimeSpan.FromMinutes(8), () => [Target(240), Target(250)]);
        var visit = Enter();
        var session = Session(Savanna, map: map, monsters: visit.Monsters);
        session.KillMonster(0, 0);
        Resurrect(session, 1);
        Assert.Equal(1, session.MonsterLife(0));
        if (leave)
        {
            memory.Leave(visit, session.MonsterBeaten);
            session = Session(Savanna, map: map, monsters: Enter().Monsters);
        }

        session.KillMonster(1, 2);
        Assert.False(state.IsCompleted(node));
        session.KillMonster(0, 3);
        Assert.True(state.IsCompleted(node));
    }

    [Fact]
    public void A_rare_of_an_earlier_visit_brought_back_before_the_first_kill_is_to_be_defeated_again()
    {
        var (state, node) = WayToSavanna();
        var (map, _) = Poe2Endgame.Activate("Exile", node, new(1, 65));
        var session = Session(Savanna, map: map, monsters: [Target(240) with { Killed = true }, Target(250)]);
        Resurrect(session, 0);

        session.KillMonster(1, 1);
        Assert.False(state.IsCompleted(node));
        session.KillMonster(0, 2);
        Assert.True(state.IsCompleted(node));
    }

    // One a summoner has raised by then is kept back again when the player resurrects, and could never be defeated.
    [Fact]
    public void A_hideout_does_not_ask_for_what_its_monsters_summoned()
    {
        Poe2Endgame.Rules = Rules with { Objectives = new Dictionary<string, string> { ["MapSavanna"] = Poe2Atlas.HideoutObjective } };
        var (state, node) = WayToSavanna();
        var (map, _) = Poe2Endgame.Activate("Exile", node, new(1, 65));
        var session = Session(Savanna, map: map, monsters: [Target(240, MonsterRarity.Normal), Target(250, MonsterRarity.Normal) with { Dormant = true }]);
        var dormant = (bool[])typeof(InstanceSessionPoe2).GetField("_dormant", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(session)!;
        dormant[1] = false;

        session.KillMonster(0, 0);

        Assert.True(state.IsCompleted(node));
    }

    [Fact]
    public void A_slow_preparation_cannot_replace_the_run_that_opened_while_it_was_generating()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Runnable[0].Id;
        Poe2Endgame.OpenMap? replacement = null;
        var result = Poe2Endgame.Activate("Exile", node, new(1, 65), _ =>
        {
            replacement = Poe2Endgame.Activate("Exile", node, new(2, 66)).Map;
            var rare = new Poe2Monster(CrowBell, 1, 65, new MonsterObjectPoe2(0, 0, 1, MonsterObjectPoe2.BaseComponents)
                { Rarity = MonsterRarity.Rare });
            return new([1], 1, 1, (0, 0), [rare]);
        }, commitCost: _ => throw new InvalidOperationException("Stale preparation attempted to charge a waystone."));
        Assert.Null(result.Map);
        Assert.Contains("changed during preparation", result.Why);
        Assert.NotNull(replacement);
        Assert.Same(replacement, Poe2Endgame.OpenOf("Exile"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_an_acknowledged_waystone_debit_can_publish_a_replacement(bool accepted)
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Runnable[0].Id;
        var previous = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        int writes = 0;
        bool asked = false;
        var unknown = new SavedItem(1, 3, 3, 0x12345678, 1);
        var hub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"],
            items: [new SavedItem(1, 0, 0, Waystone.Hash, 1, ItemLevel: 62),
                    new SavedItem(1, 1, 0, Waystone.Hash, 1, ItemLevel: 63), unknown],
            onItems: _ => Assert.False(asked, "The confirmed debit must not be queued a second time."),
            commitCost: saved =>
            {
                writes++;
                Assert.Same(previous, Poe2Endgame.OpenOf("Exile"));
                Assert.Equal(63, Assert.Single(saved, s => s.TypeHash == Waystone.Hash).ItemLevel);
                Assert.Contains(unknown, saved);
                return accepted;
            });
        var original = hub.MainInventory.ToArray();
        asked = true;
        var messages = hub.Handle(Chat($"/atlas run {node}"), 1);
        Assert.Equal(1, writes);
        Assert.True(state.CanRun(node));
        if (accepted)
        {
            Assert.NotSame(previous.Run, hub.EnteringMap!.Run);
            Assert.Same(hub.EnteringMap.Run, Poe2Endgame.OpenOf("Exile")!.Run);
            Assert.Equal(63, Assert.Single(hub.MainInventory).Item.ItemLevel);
        }
        else
        {
            Assert.Same(previous, Poe2Endgame.OpenOf("Exile"));
            Assert.Null(hub.EnteringMap);
            Assert.Null(hub.LeavingTo);
            Assert.Equal(original, hub.MainInventory);
            Assert.Equal(InstanceShopPoe2.ChatLine("Waystone save unconfirmed. Reconnect to check your inventory."),
                Assert.Single(messages));
        }
    }

    [Fact]
    public void A_late_boss_kill_cannot_complete_a_replacement_run_in_the_same_area()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int node = state.Runnable.First(n => n.Area == Blooming.Id).Id;
        var roll = new Poe2Waystones.MapRun(1, 65, ItemRarity: 50);
        var old = Poe2Endgame.Activate("Exile", node, roll).Map!;
        var saved = new List<SavedAtlasPoe2>();
        var session = Session(Blooming, monsters: [new(CrowBell, 1, 65,
            new MonsterObjectPoe2(201, 200, 1, MonsterObjectPoe2.BaseComponents))], run: old.Run, onAtlas: saved.Add);
        Assert.Equal(InstanceSessionPoe2.MapObjective.MapBoss, session.Objective);
        session.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.PunchId.ToString("X8") + "0400FF00" + "00000001" + "00000000"), 0);
        var replacement = Poe2Endgame.Activate("Exile", node, roll).Map!;
        Assert.Null(Poe2Endgame.Entered("Exile", old.Hash, old.Seed, 42));
        Assert.Null(Poe2Endgame.TakePortal("Exile", old.Run));
        session.Tick(0.4);

        Assert.Empty(saved);
        Assert.False(state.IsCompleted(node));
        Assert.Same(replacement, Poe2Endgame.OpenOf("Exile"));
        Assert.False(replacement.Completed);
    }

    [Theory]
    [InlineData("current")]
    [InlineData("replaced map")]
    [InlineData("replaced portal")]
    [InlineData("wrong instance")]
    [InlineData("wrong area")]
    [InlineData("missing run")]
    public void Clicking_the_hub_return_works_only_for_the_current_map_and_instance(string scenario)
    {
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id);
        var map = Poe2Endgame.Activate("Exile", node.Id, new(1, 65)).Map!;
        Assert.NotNull(Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 42));

        void Cast(ulong instance)
        {
            var field = Session(scenario == "wrong area" ? Savanna : Blooming,
                run: scenario == "missing run" ? null : map.Run, portalInstance: instance);
            field.Handle(Convert.FromHexString("00D000"), 0);
            field.Tick(2);
            Assert.Equal(Hub.Hash, field.TownPortal!.Value.LeadsTo);
        }
        Cast(scenario == "wrong instance" ? 41ul : 42ul);
        var town = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], portalInstance: 1);
        town.Tick(0);
        var p = town.TownPortal!.Value;
        var click = Convert.FromHexString($"01A5002000C2660400FF08{p.Id:X8}{p.X:X8}{p.Y:X8}");
        town.Handle(click, 1);

        // Other sessions can replace the map or portal during the approach.
        if (scenario == "replaced map")
        {
            var next = Poe2Endgame.Activate("Exile", node.Id, new(1, 65)).Map!;
            Assert.NotNull(Poe2Endgame.Entered("Exile", next.Hash, next.Seed, 43));
        }
        if (scenario == "replaced portal") Cast(42);
        var active = Poe2Endgame.OpenOf("Exile")!;
        var open = Poe2TownPortals.Of("Exile")!;
        town.Tick(3);
        if (scenario != "current")
        {
            Assert.Null(town.LeavingTo);
            Assert.Null(town.EnteringMap);
            Assert.Null(town.LeavingByPortal);
            Assert.Same(active, Poe2Endgame.OpenOf("Exile"));
            Assert.Same(open, Poe2TownPortals.Of("Exile"));
            return;
        }

        Assert.Equal(map.Hash, town.LeavingTo);
        Assert.Same(map.Run, town.EnteringMap!.Run);
        Assert.Equal(42ul, town.EnteringMap.Instance);
        Assert.Equal(new InstanceSessionPoe2.PortalTravel(42, (open.X, open.Y)), town.LeavingByPortal);
        Assert.Null(Poe2TownPortals.Of("Exile"));
        Assert.Same(active, Poe2Endgame.OpenOf("Exile"));   // the map stays open: entries are not counted
    }

    [Fact]
    public void Map_activation_and_kill_credit_match_the_live_named_boss_count()
    {
        const string twinBoss = "Metadata/Monsters/CrowBell/TwinBossMap_";
        Poe2Endgame.Rules = new("G_Endgame_Town", ["Grass", "Forest"],
            Rules.Maps,
            new Dictionary<string, IReadOnlyList<string>> { ["MapBloomingField"] = [CrowBell, twinBoss] });

        // 1) Two live named bosses + one live rare: only the two bosses count, and the second boss completes once.
        Poe2Endgame.Reset();
        var state1 = Poe2Endgame.StateOf("Exile")!;
        var node1 = state1.Runnable.First(n => n.Area == Blooming.Id);
        var map1 = Poe2Endgame.Activate("Exile", node1.Id, new(1, 65)).Map!;
        Poe2Monster[] twoBosses =
        [
            new(CrowBell, 1, 65, new MonsterObjectPoe2(210, 200, 10, MonsterObjectPoe2.BaseComponents)),
            new(twinBoss, 2, 65, new MonsterObjectPoe2(220, 200, 10, MonsterObjectPoe2.BaseComponents)),
            new("NonBossRare", 3, 65, new MonsterObjectPoe2(230, 200, 10, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }),
        ];
        var (kind1, targets1) = Poe2MapEncounter.ObjectiveFor(Blooming.Id, twoBosses);
        Assert.Equal(InstanceSessionPoe2.MapObjective.MapBoss, kind1);
        Assert.Equal(new HashSet<int> { 0, 1 }, targets1);
        var saved1 = new List<SavedAtlasPoe2>();
        var s1 = Session(Blooming, monsters: twoBosses, map: map1, onAtlas: saved1.Add);
        Assert.Equal(InstanceSessionPoe2.MapObjective.MapBoss, s1.Objective);
        s1.KillMonster(0, 1);
        Assert.Empty(saved1);
        Assert.False(state1.IsCompleted(node1.Id));
        s1.KillMonster(2, 2);   // rare does not complete a bossed map
        Assert.Empty(saved1);
        Assert.False(state1.IsCompleted(node1.Id));
        s1.KillMonster(1, 3);   // last live named boss completes once
        Assert.True(state1.IsCompleted(node1.Id));
        Assert.Contains(node1.Id, Assert.Single(saved1).Completed);

        // 2) One live named boss + one zero-life boss + one live rare: only the live boss counts.
        Poe2Endgame.Reset();
        var state2 = Poe2Endgame.StateOf("Exile")!;
        var node2 = state2.Runnable.First(n => n.Area == Blooming.Id);
        var map2 = Poe2Endgame.Activate("Exile", node2.Id, new(1, 65)).Map!;
        Poe2Monster[] oneLiveBoss =
        [
            new(CrowBell, 1, 65, new MonsterObjectPoe2(210, 200, 10, MonsterObjectPoe2.BaseComponents)),
            new(twinBoss, 2, 65, new MonsterObjectPoe2(220, 200, 0, MonsterObjectPoe2.BaseComponents)),
            new("NonBossRare", 3, 65, new MonsterObjectPoe2(230, 200, 10, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }),
        ];
        var (kind2, targets2) = Poe2MapEncounter.ObjectiveFor(Blooming.Id, oneLiveBoss);
        Assert.Equal(InstanceSessionPoe2.MapObjective.MapBoss, kind2);
        Assert.Equal(new HashSet<int> { 0 }, targets2);
        var saved2 = new List<SavedAtlasPoe2>();
        var s2 = Session(Blooming, monsters: oneLiveBoss, map: map2, onAtlas: saved2.Add);
        s2.KillMonster(2, 1);
        Assert.Empty(saved2);
        s2.KillMonster(0, 2);
        Assert.True(state2.IsCompleted(node2.Id));
        Assert.Single(saved2);

        // 3) Both named bosses inactive (zero life / killed): bossed area has no objective; bossless area uses the live rare.
        Poe2Monster[] noLiveBoss =
        [
            new(CrowBell, 1, 65, new MonsterObjectPoe2(210, 200, 0, MonsterObjectPoe2.BaseComponents)),
            new(twinBoss, 2, 65, new MonsterObjectPoe2(220, 200, 10, MonsterObjectPoe2.BaseComponents)) { Killed = true },
            new("NonBossRare", 3, 65, new MonsterObjectPoe2(230, 200, 10, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }),
        ];
        var (kindBossed, targetsBossed) = Poe2MapEncounter.ObjectiveFor(Blooming.Id, noLiveBoss);
        Assert.Equal(InstanceSessionPoe2.MapObjective.None, kindBossed);
        Assert.Empty(targetsBossed);

        var (kindBossless, targetsBossless) = Poe2MapEncounter.ObjectiveFor(Savanna.Id, noLiveBoss);
        Assert.Equal(InstanceSessionPoe2.MapObjective.RareMonsters, kindBossless);
        Assert.Equal(new HashSet<int> { 2 }, targetsBossless);
    }

    [Fact]
    public void Two_characters_with_equal_atlas_seeds_and_waystones_keep_independent_runs_and_portals()
    {
        var saved = new SavedAtlasPoe2(42, []);
        var stateA = Poe2Endgame.Load("ExileA", saved)!;
        var stateB = Poe2Endgame.Load("ExileB", saved)!;
        Assert.Equal(stateA.Seed, stateB.Seed);
        var node = stateA.Runnable.First(n => n.Area == Blooming.Id);
        var stone = new Poe2Waystones.MapRun(4, 68, ItemQuantity: 15, ItemRarity: 30, PackSize: 10);

        var actA = Poe2Endgame.Activate("ExileA", node.Id, stone).Map!;
        var actB = Poe2Endgame.Activate("ExileB", node.Id, stone).Map!;
        var openA = Poe2Endgame.Entered("ExileA", actA.Hash, actA.Seed, 101)!;
        var openB = Poe2Endgame.Entered("ExileB", actB.Hash, actB.Seed, 202)!;
        Assert.NotSame(openA, openB);
        Assert.Equal((101ul, 202ul), (openA.Instance, openB.Instance));

        var portalA = new Poe2TownPortals.Open(openA.Hash, 101, 200, 200, Hub.Hash);
        var portalB = new Poe2TownPortals.Open(openB.Hash, 202, 200, 200, Hub.Hash);
        Poe2TownPortals.Set("ExileA", portalA);
        Poe2TownPortals.Set("ExileB", portalB);
        Assert.NotSame(portalA, portalB);

        // Close ExileA's run and portal.
        Poe2Endgame.Close("ExileA");
        Poe2TownPortals.Close("ExileA");
        Assert.Null(Poe2Endgame.OpenOf("ExileA"));
        Assert.Null(Poe2TownPortals.Of("ExileA"));

        // ExileB's run, assigned instance, and return portal remain completely untouched.
        Assert.Same(openB, Poe2Endgame.OpenOf("ExileB"));
        Assert.False(Poe2Endgame.OpenOf("ExileB")!.Completed);
        Assert.Equal(202ul, Poe2Endgame.OpenOf("ExileB")!.Instance);
        Assert.Same(portalB, Poe2TownPortals.Of("ExileB"));
        Poe2TownPortals.Close("ExileB");
    }

    [Fact]
    public void Atlas_status_reports_the_open_maps_modifiers_twice_without_quoting_an_unused_waystone_or_consuming_a_portal()
    {
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id);
        var modified = new Poe2Waystones.MapRun(5, 69, ItemQuantity: 24, ItemRarity: 45, PackSize: 12,
            MagicPacks: 30, RarePacks: 20, WaystoneChance: 50, MonsterPotency: 15);
        var activated = Poe2Endgame.Activate("Exile", node.Id, modified).Map!;
        var open = Poe2Endgame.Entered("Exile", activated.Hash, activated.Seed, 42)!;

        // Cast a return portal from the modified map back to the hub.
        var field = Session(Blooming, run: open.Run, portalInstance: 42);
        field.Handle(Convert.FromHexString("00D000"), 0);
        field.Tick(2);
        var returnPortal = Poe2TownPortals.Of("Exile")!;

        // Return to the hub with a different-tier unused waystone in slot (0, 0).
        var unusedTier15 = Waystone with { Id = Waystone.Id + "15", Hash = Waystone.Hash + 15, WaystoneTier = 15 };
        var hub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], portalInstance: 1,
            items: [new SavedItem(1, 0, 0, unusedTier15.Hash, 1)],
            types: new Dictionary<string, Poe2Items.ItemType> { [Waystone.Id] = Waystone, [unusedTier15.Id] = unusedTier15 });
        hub.Tick(0);

        static string[] ReadChat(IReadOnlyList<byte[]> messages) => [.. messages.Select(m =>
        {
            var r = new LoginReader(m);
            r.U16(); r.U8(); r.WStr();
            return r.WStr();
        })];

        string expected = $"Open map: node {open.Node} {open.Area}, {open.Run.Describe()}";
        foreach (double t in new[] { 1.0, 2.0 })
        {
            var lines = ReadChat(hub.Handle(Chat("/atlas"), t));
            Assert.Contains(expected, lines);
            Assert.DoesNotContain(lines, l => l.Contains("tier 15", StringComparison.OrdinalIgnoreCase));
            Assert.Same(open, Poe2Endgame.OpenOf("Exile"));
            Assert.Same(returnPortal, Poe2TownPortals.Of("Exile"));
            Assert.Single(hub.MainInventory, e => e.Item.TypeHash == unusedTier15.Hash && e.X == 0 && e.Y == 0);
        }
    }

    [Fact]
    public void Replaying_a_stale_hub_return_after_a_replacement_run_leaves_the_new_run_intact_and_its_current_portal_works()
    {
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First(n => n.Area == Blooming.Id);
        var first = Poe2Endgame.Activate("Exile", node.Id, new(1, 65)).Map!;
        Assert.NotNull(Poe2Endgame.Entered("Exile", first.Hash, first.Seed, 42));

        // Open a return portal from the first map run and capture its hub click interaction.
        var field1 = Session(Blooming, run: first.Run, portalInstance: 42);
        field1.Handle(Convert.FromHexString("00D000"), 0);
        field1.Tick(2);
        var staleHub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], portalInstance: 1);
        staleHub.Tick(0);
        var oldPortal = staleHub.TownPortal!.Value;
        byte[] staleClick = Convert.FromHexString($"01A5002000C2660400FF08{oldPortal.Id:X8}{oldPortal.X:X8}{oldPortal.Y:X8}");

        // Open a replacement run on a new instance (43) and cast a fresh return portal from it.
        var activated = Poe2Endgame.Activate("Exile", node.Id, new(2, 66)).Map!;
        var replacement = Poe2Endgame.Entered("Exile", activated.Hash, activated.Seed, 43)!;
        var field2 = Session(Blooming, run: replacement.Run, portalInstance: 43);
        field2.Handle(Convert.FromHexString("00D000"), 0);
        field2.Tick(2);
        var currentPortal = Poe2TownPortals.Of("Exile")!;

        // Replaying the stale hub click does not transfer and leaves the replacement run and its portal intact.
        staleHub.Handle(staleClick, 1);
        staleHub.Tick(3);
        Assert.Null(staleHub.LeavingTo);
        Assert.Null(staleHub.EnteringMap);
        Assert.Null(staleHub.LeavingByPortal);
        Assert.Same(replacement, Poe2Endgame.OpenOf("Exile"));
        Assert.Same(currentPortal, Poe2TownPortals.Of("Exile"));

        // A current hub portal into the replacement run still works cleanly.
        var currentHub = Session(Hub, flags: ["DoryaniGoToZigguratEndgameSeen"], portalInstance: 1);
        currentHub.Tick(0);
        var livePortal = currentHub.TownPortal!.Value;
        byte[] liveClick = Convert.FromHexString($"01A5002000C2660400FF08{livePortal.Id:X8}{livePortal.X:X8}{livePortal.Y:X8}");
        currentHub.Handle(liveClick, 1);
        currentHub.Tick(3);
        Assert.Equal(replacement.Hash, currentHub.LeavingTo);
        Assert.Same(replacement.Run, currentHub.EnteringMap!.Run);
        Assert.Equal(43ul, currentHub.EnteringMap.Instance);
        Assert.Same(replacement, Poe2Endgame.OpenOf("Exile"));
    }

    static byte[] Chat(string text) => new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(text).U8(0).ToArray();

    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    static InstanceSessionPoe2 Session(Poe2Areas.Area area, IEnumerable<string>? flags = null, bool on = true,
        IEnumerable<SavedItem>? items = null, IReadOnlyList<Poe2Monster>? monsters = null, Poe2Endgame.OpenMap? map = null,
        Action<SavedAtlasPoe2>? onAtlas = null, Func<string, uint, bool>? generates = null, Func<string, bool>? enemies = null, ulong portalInstance = 0,
        Action<SavedAtlasPoe2>? onAtlasWithItems = null, Action<IReadOnlyList<SavedItem>>? onItems = null, Poe2Waystones.MapRun? run = null,
        Func<Poe2Endgame.OpenMap, Poe2MapEncounter?>? prepare = null, Func<IReadOnlyList<SavedItem>, bool>? commitCost = null,
        IReadOnlyList<AreaTransitionObjectPoe2>? exits = null, Poe2ModTable? mods = null, int seed = 1, IReadOnlyDictionary<string, Poe2Items.ItemType>? types = null)
    {
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6, Skills: [.. WarriorSkills]);
        var session = new InstanceSessionPoe2(player, walkSpeed: 10, questFlags: flags, quests: Poe2Quests.Empty, area: area,
            itemTypes: types ?? new Dictionary<string, Poe2Items.ItemType> { [Waystone.Id] = Waystone }, items: items, onItems: onItems, monsters: monsters,
            random: new Random(seed), exits: exits, mods: mods)
        {
            EndgameOn = on, EndgameCharacter = "Exile", MapRun = run ?? map?.Run, MapSeed = map?.Seed ?? 0, OnAtlas = onAtlas, OnAtlasWithItems = onAtlasWithItems,
            MapGenerates = generates, MapHasEnemies = enemies, PrepareMap = prepare, CommitWaystone = commitCost,
            TownPortalOn = portalInstance != 0, PortalCharacter = "Its name", PortalKey = "Exile", PortalInstance = portalInstance,   // kept by the key, as the Atlas
            TownPortalSpot = area.Town ? (206, 200, 0f) : null,
        };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    // The hub (0) and two nodes beside it that share one behind them (3), with a leaf (4) at the first.
    static readonly Poe2Atlas.Layout Diamond = new(7, [new(0, 0, 0, "G_Endgame_Town", "Grass", [1, 2]), new(1, 1, 0, "MapSavanna", "Grass", [0, 3, 4]),
        new(2, 0, 1, "MapSavanna", "Grass", [0, 3]), new(3, 1, 1, "MapSavanna", "Grass", [1, 2]), new(4, 2, 0, "MapSavanna", "Grass", [1])]);

    static (string Done, string Seen, string Runnable) Of(Poe2Atlas.State s) =>
        (string.Join(' ', s.Completed), string.Join(' ', s.Revealed.Select(n => n.Id)), string.Join(' ', s.Runnable.Select(n => n.Id)));

    [Fact]
    public void Two_overlapping_lists_of_completed_nodes_merge_to_their_union_in_either_order()
    {
        var layout = Poe2Atlas.Generate(Rules, 7);
        int a = layout.Nodes[0].Links[0], b = layout.Nodes[a].Links.First(n => n != 0), c = layout.Nodes[0].Links.First(n => n != a && n != b);
        int[] one = [0, a, b], two = [a, c];
        var union = new Poe2Atlas.State(layout, one.Union(two));
        foreach (var lists in new[] { new[] { one, two }, [two, one] })
        {
            var state = new Poe2Atlas.State(layout);
            for (int time = 0; time < 2; time++)
            {
                foreach (var list in lists) Assert.True(state.Reconcile(7, list));
                Assert.Equal(Of(union), Of(state));
                Assert.Equal(new[] { 0, a, b, c }.Order(), state.Completed);
                Assert.Empty(state.Runnable.Select(n => n.Id).Intersect(state.Completed));
                Assert.Equal(state.Runnable.Count, state.Runnable.Distinct().Count());
            }
        }
    }

    [Fact]
    public void A_list_of_another_seed_changes_nothing_and_one_of_the_same_adds_its_known_nodes()
    {
        var layout = Poe2Atlas.Generate(Rules, 7);
        int a = layout.Nodes[0].Links[0], b = layout.Nodes[0].Links[1];
        var state = new Poe2Atlas.State(layout, [a]);
        var before = Of(state);
        int[] mixed = [b, b, -1, layout.Nodes.Count, 100000, a];
        Assert.False(state.Reconcile(8, mixed));
        Assert.Equal(before, Of(state));
        Assert.True(state.Reconcile(7, mixed));
        Assert.Equal(new[] { 0, a, b }.Order(), state.Completed);
        Assert.True(state.Reconcile(7, []));
        Assert.True(state.IsCompleted(0));
    }

    [Fact]
    public void A_shared_neighbour_is_reported_by_the_first_completion_only()
    {
        foreach (var (first, second) in new[] { (1, 2), (2, 1) })
        {
            var state = new Poe2Atlas.State(Diamond);
            Assert.Equal(first == 1 ? [3, 4] : [3], state.Complete(first)!);
            Assert.Equal(second == 1 ? [4] : [], state.Complete(second)!);
            Assert.Equal(("0 1 2", "0 1 2 3 4", "3 4"), Of(state));
        }
    }

    [Fact]
    public void A_leaf_completes_with_nothing_to_reveal_and_is_refused_after_that()
    {
        var state = new Poe2Atlas.State(Diamond, [1]);
        Assert.Empty(state.Complete(4)!);
        Assert.Null(state.Complete(4));
        var saved = Written(Poe2Endgame.Save(state));
        Assert.Equal([0, 1, 4], saved.Completed);
        var again = new Poe2Atlas.State(Diamond, saved.Completed);
        Assert.Equal(("0 1 4", "0 1 2 3 4", "2 3"), Of(again));
        Assert.Null(again.Complete(4));
    }

    [Fact]
    public void Two_characters_of_one_seed_share_the_layout_and_nothing_else()
    {
        var links = Poe2Endgame.LayoutOf(7)!.Nodes[0].Links;
        var one = Poe2Endgame.StateOf("One", new(7, [0, links[0]]))!;
        var two = Poe2Endgame.StateOf("Two", new(7, [0, links[1]]))!;
        Assert.Same(one.Layout, two.Layout);
        var before = Of(two);
        Assert.NotNull(one.Complete(links[2]));
        Assert.Equal(before, Of(two));
        var (savedOne, savedTwo) = (Written(Poe2Endgame.Save("One")), Written(Poe2Endgame.Save("Two")));
        var ones = Of(one);
        Poe2Endgame.Reset();
        Assert.Equal((ones, before), (Of(Poe2Endgame.StateOf("One", savedOne)!), Of(Poe2Endgame.StateOf("Two", savedTwo)!)));
        Assert.Equal(new[] { 0, links[1] }.Order(), savedTwo.Completed);
    }

    [Fact]
    public void An_atlas_of_no_ring_is_the_hub_alone_and_of_one_ring_has_six_neighbours_in_a_closed_circle()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            var hub = Poe2Atlas.Generate(Rules, seed, rings: 0);
            Assert.Equal((0, 0, 0), (Assert.Single(hub.Nodes).Q, hub.Nodes[0].R, hub.Nodes[0].Links.Count));
            Assert.Empty(new Poe2Atlas.State(hub).Runnable);
            var ring = Poe2Atlas.Generate(Rules, seed, rings: 1);
            Assert.Equal(7, ring.Nodes.Select(n => (n.Q, n.R)).Distinct().Count());
            Assert.Equal((7, 6), (ring.Nodes.Count, new Poe2Atlas.State(ring).Runnable.Count));
            Assert.All(ring.Nodes, n => Assert.Equal(n.Links.Count, n.Links.Distinct().Count()));
            Assert.All(ring.Nodes.Skip(1), n => Assert.Equal((3, 1), (n.Links.Count, Poe2Atlas.Distance(n.Q, n.R, 0, 0))));   // the hub and one on each side
        }
    }

    [Fact]
    public void A_cached_layout_keeps_its_maps_until_the_reset()
    {
        var first = Poe2Endgame.LayoutOf(7)!;
        Assert.Contains(first.Nodes, n => n.Area == "MapSavanna");
        Poe2Endgame.Rules = Rules with { Maps = [Rules.Maps[0]] };
        Assert.Same(first, Poe2Endgame.LayoutOf(7));                                    // the cache goes by the seed alone
        Assert.DoesNotContain(Poe2Endgame.LayoutOf(8)!.Nodes, n => n.Area == "MapSavanna");
        Poe2Endgame.Reset();
        Assert.DoesNotContain(Poe2Endgame.LayoutOf(7)!.Nodes, n => n.Area == "MapSavanna");
        Poe2Endgame.Rules = Rules;
        Poe2Endgame.Reset();
        Assert.Equal(first.Nodes.Select(n => (n.Area, n.Biome)), Poe2Endgame.LayoutOf(7)!.Nodes.Select(n => (n.Area, n.Biome)));
    }

    [Fact]
    public void Biomes_at_the_same_distance_go_by_their_names_in_byte_order()
    {
        // Renamed biomes give the same layout as long as the names' byte order is the same ("B" before "a"), and at a tie another
        // when it is not. The server runs without languages (InvariantGlobalization), so no culture can sort them otherwise.
        static int[] Layout(uint seed, params string[] biomes) => [.. Poe2Atlas.Generate(Rules with { Biomes = biomes, Maps = [new("MapSavanna", biomes.ToDictionary(b => b, _ => 1))] }, seed, 5)
            .Nodes.Select(n => Array.IndexOf(biomes, n.Biome))];
        int tied = 0;
        for (uint seed = 1; seed <= 40; seed++)
        {
            var layout = Layout(seed, "x1", "x2");
            Assert.Equal(layout, Layout(seed, "B", "a"));
            Assert.Equal(layout, Layout(seed, "z", "ä"));
            if (!layout.SequenceEqual(Layout(seed, "a", "B"))) tied++;
        }
        Assert.True(tied > 0);
        Assert.Throws<System.Globalization.CultureNotFoundException>(() => new System.Globalization.CultureInfo("sv-SE"));
    }

    [Fact]
    public void A_few_seeds_have_outer_nodes_cut_off_from_the_hub_by_the_holes()
    {
        // Per number of rings: the first such seed of 1 to 1000 (0: none), how many there are, the nodes cut off in all and the most in one.
        // The holes are left out of the layout; these nodes are in it and no way leads to them.
        foreach (var (rings, expected) in new[] { (2, (0, 0, 0, 0)), (3, (103, 12, 14, 2)), (5, (2, 25, 36, 5)), (10, (21, 43, 54, 4)), (15, (25, 30, 34, 2)) })
        {
            int first = 0, seeds = 0, lost = 0, biggest = 0;
            for (uint seed = 1; seed <= 1000; seed++)
            {
                var layout = Poe2Atlas.Generate(Rules, seed, rings);
                var seen = new HashSet<int> { 0 };
                var next = new Queue<int>([0]);
                while (next.TryDequeue(out int id)) foreach (int l in layout.Nodes[id].Links) if (seen.Add(l)) next.Enqueue(l);
                int gone = layout.Nodes.Count - seen.Count;
                if (gone == 0) continue;
                if (first == 0) first = (int)seed;
                (seeds, lost, biggest) = (seeds + 1, lost + gone, Math.Max(biggest, gone));
            }
            Assert.Equal(expected, (first, seeds, lost, biggest));
        }
    }

    [Fact]
    public void A_modifier_with_too_few_values_or_none_known_shifts_no_other()
    {
        static Poe2ModTable.Mod Row(string id, ushort hash, params string[] stats) => new(id, hash, id, "Suffix", 1, hash, [id], [.. stats.Select(s => new Poe2ModTable.ModStat(s, 0, 100))], [("default", 1)]);
        var table = new Poe2ModTable([Row("Short", 1, "map_pack_size_+%", "map_item_drop_quantity_+%"), Row("Whole", 3, "map_item_drop_rarity_+%", "map_map_item_drop_chance_+%", "map_number_of_rare_packs_+%")]);
        ItemMod[] mods = [new(ModSection.Explicit, 1, [8]), new(ModSection.Explicit, 2, [90, 91]), new(ModSection.Explicit, 3, [20, 15, 25])];
        var expected = Poe2Waystones.Run(5, [("map_pack_size_+%", 8), ("map_item_drop_rarity_+%", 20), ("map_map_item_drop_chance_+%", 15), ("map_number_of_rare_packs_+%", 25)]);
        Assert.Equal((8, 0, 20, 15, 25), (expected.PackSize, expected.ItemQuantity, expected.ItemRarity, expected.WaystoneChance, expected.RarePacks));
        foreach (var order in new[] { mods, [mods[2], mods[1], mods[0]] }) Assert.Equal(expected, Poe2Waystones.Run(5, Poe2Waystones.StatsOf(order, table)));
    }

    [Fact]
    public void Adjusted_chances_stay_between_none_and_all_and_the_other_rules_stay()
    {
        var rules = new Poe2MonsterRarity.AreaRules(5, 5, 600, 400, [], [], new HashSet<string>());
        Poe2MonsterRarity.AreaRules Adjusted(int magic, int rare) =>
            Poe2Waystones.Run(1, [("map_number_of_magic_packs_+%", magic), ("map_number_of_rare_packs_+%", rare)]).Adjust(rules)!;
        var up = Adjusted(5000, -300);
        Assert.Equal((10000, 0, 255.0), (up.MagicChance, up.RareChance, up.MagicPacks));
        var down = Adjusted(-300, 5000);
        Assert.Equal((0, 10000, 0.0), (down.MagicChance, down.RareChance, down.MagicPacks));
        foreach (var a in new[] { up, down }) Assert.Equal(rules, a with { MagicChance = rules.MagicChance, RareChance = rules.RareChance, MagicPacks = rules.MagicPacks });
    }

    [Fact]
    public void The_pack_density_is_rounded_once_after_all_bonuses()
    {
        static int Cells(int cells, params int[] sizes) => Poe2Waystones.Run(1, sizes.Select(s => ("map_pack_size_+%", s))).PackCells(cells);
        Assert.Equal(1051 * 110 / 100, Cells(1051, 5, 5));
        Assert.NotEqual(1051 + 2 * (Cells(1051, 5) - 1051), Cells(1051, 5, 5));
        Assert.Equal((1051, 0, 0), (Cells(1051), Cells(1051, -100), Cells(1051, -70, -70)));
        Assert.Equal(1051, Cells(1051, 30, -30));
    }

    static Poe2ModTable WaystoneMods => new([new("Rich", 1, "Rich", "Suffix", 1, 1, ["r"], [new("map_item_drop_quantity_+%", 100, 100)], [("default", 1)]),
        new("Dense", 2, "Dense", "Prefix", 1, 2, ["d"], [new("map_pack_size_+%", 30, 30)], [("default", 1)])]);
    static readonly Poe2Items.ItemType Waystone9 = Waystone with { Id = "Metadata/Items/MapKeys/MapKeyTier9", Row = 809, Hash = 0x5b5b5b5b, WaystoneTier = 9, Components = ["Base", "Mods"] };
    static readonly Poe2Items.ItemType Waystone3 = Waystone with { Components = ["Base", "Mods"] };
    static readonly Poe2Items.ItemType Pebble = new("Metadata/Items/Test/Pebble", 900, "Pebble", 0x5c5c5c5c, 1, 1, 1, 2, ["Base"]);

    [Fact]
    public void The_waystone_taken_is_the_one_whose_map_opens_and_the_other_stays_as_it_was()
    {
        var types = new[] { Waystone3, Waystone9, Pebble }.ToDictionary(t => t.Id);
        SavedItem[] bag = [new(1, 7, 3, Pebble.Hash, 1), new(1, 2, 2, Waystone9.Hash, 1, Rarity: 1, Mods: [new(1, [100])]), new(1, 0, 4, Pebble.Hash, 1), new(1, 9, 1, Waystone.Hash, 1, Rarity: 1, Mods: [new(2, [30])])];
        var opened = new HashSet<int>();
        foreach (var order in new[] { bag, [bag[3], bag[2], bag[1], bag[0]], [bag[3], bag[0], bag[1], bag[2]], [bag[1], bag[2], bag[3], bag[0]] })
            foreach (bool swapped in new[] { false, true })
            {
                Poe2Endgame.Reset();
                IReadOnlyList<SavedItem> saved = [];
                SavedItem Placed(SavedItem i) => !swapped || i.TypeHash == Pebble.Hash ? i : i with { X = (byte)(11 - i.X), Y = (byte)(4 - i.Y) };
                var start = order.Select(Placed).ToList();
                var hub = Session(Hub, items: start, types: types, mods: WaystoneMods, onItems: i => saved = i);
                hub.Handle(Chat($"/atlas run {Poe2Endgame.StateOf("Exile")!.Runnable.First().Id}"), 1);
                var run = hub.EnteringMap!.Run;
                var spent = Assert.Single(start, s => !saved.Any(i => i.X == s.X && i.Y == s.Y));
                Assert.Equal(spent.TypeHash == Waystone9.Hash ? (9, 73, 100, 0) : (3, 67, 0, 30), (run.Tier, run.AreaLevel, run.ItemQuantity, run.PackSize));
                var again = Session(Hub, items: saved, types: types, mods: WaystoneMods);
                Assert.Equal(3, again.MainInventory.Count);
                var other = start.Single(s => s.TypeHash != Pebble.Hash && s != spent);
                var kept = again.MainInventory.Single(e => e.Item.TypeHash != Pebble.Hash);
                Assert.Equal((other.TypeHash, other.X, other.Y), (kept.Item.TypeHash, kept.X, kept.Y));
                Assert.Equal((other.Mods![0].Hash, other.Mods[0].Values[0]), (Assert.Single(kept.Item.Mods).Hash, kept.Item.Mods[0].Values[0]));
                opened.Add(run.Tier);
            }
        Assert.Equal(2, opened.Count);
    }

    [Fact]
    public void A_plain_waystone_after_a_rich_one_opens_a_map_with_nothing_of_the_first()
    {
        var types = new[] { Waystone3, Waystone9 }.ToDictionary(t => t.Id);
        Poe2Endgame.OpenMap Open(Poe2Items.ItemType type, params SavedMod[] mods)
        {
            var node = Poe2Endgame.StateOf("Exile")!.Runnable.First();
            var hub = Session(Hub, items: [new(1, 0, 0, type.Hash, 1, Rarity: (byte)(mods.Length > 0 ? 1 : 0), Mods: mods)], types: types, mods: WaystoneMods);
            hub.Handle(Chat($"/atlas run {node.Id}"), 1);
            return hub.EnteringMap!;
        }
        var rich = Open(Waystone9, new SavedMod(1, [100]), new SavedMod(2, [30]));
        Assert.Equal((9, 100, 30), (rich.Run.Tier, rich.Run.ItemQuantity, rich.Run.PackSize));
        Assert.NotNull(Poe2Endgame.Complete("Exile", rich.Run));
        var plain = Open(Waystone);
        Assert.NotEqual(rich.Node, plain.Node);
        Poe2Endgame.Reset();
        var fresh = Open(Waystone);
        Assert.Equal(new Poe2Waystones.MapRun(3, 67), plain.Run);
        Assert.Equal(fresh.Run, plain.Run);
        Assert.Equal(plain.Run, Session(Savanna, monsters: [Target(210)], map: plain).MapRun);
    }

    [Theory]
    [InlineData(new[] { 0, 1 })]
    [InlineData(new[] { 1, 0 })]
    public void A_rare_and_a_unique_complete_the_map_with_the_last_of_them_in_either_order(int[] order)
    {
        var (state, node) = WayToSavanna();
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var saved = new List<SavedAtlasPoe2>();
        var session = Session(Savanna, monsters: [Target(230, MonsterRarity.Unique), Target(240), Target(250, MonsterRarity.Normal)], map: map, onAtlas: saved.Add);
        Assert.Equal(InstanceSessionPoe2.MapObjective.RareMonsters, session.Objective);
        session.KillMonster(order[0], 1);
        Assert.False(state.IsCompleted(node));
        Assert.Empty(saved);
        session.KillMonster(order[1], 2);
        Assert.True(state.IsCompleted(node));
        Assert.Equal(1, session.MonsterLife(2));                          // the normal one lives
        session.KillMonster(2, 3);
        Assert.Contains(node, Assert.Single(saved).Completed);
    }

    [Fact]
    public void A_node_completed_while_its_map_is_made_takes_no_waystone_and_leaves_the_open_map()
    {
        var state = Poe2Endgame.StateOf("Exile")!;
        int open = state.Runnable[0].Id, node = state.Runnable[1].Id;
        var before = Poe2Endgame.Activate("Exile", open, new(1, 65)).Map!;
        int charged = 0;
        var result = Poe2Endgame.Activate("Exile", node, new(2, 66), _ =>
        {
            Assert.True(state.Reconcile(state.Seed, [node]));
            return new([1], 1, 1, (0, 0), [new Poe2Monster(CrowBell, 1, 65, new MonsterObjectPoe2(0, 0, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare })]);
        }, commitCost: _ => { charged++; return true; });
        Assert.Null(result.Map);
        Assert.NotNull(result.Why);
        Assert.Equal(0, charged);
        Assert.Same(before, Poe2Endgame.OpenOf("Exile"));
        Assert.Same(before, Poe2Endgame.TakePortal("Exile"));
        Assert.NotNull(Poe2Endgame.Complete("Exile", before.Run));
    }

    [Fact]
    public void The_rolled_rarity_decides_what_is_to_be_defeated_and_the_shown_one_only_without_it()
    {
        static Poe2Monster Of(int x, MonsterRarity shown, MonsterRarity? rolled) =>
            Target(x, shown) with { Rolled = rolled is { } r ? new(r, [], [], new Dictionary<string, int>()) : null };
        var (state, node) = WayToSavanna();
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var saved = new List<SavedAtlasPoe2>();
        Poe2Monster[] monsters = [Of(230, MonsterRarity.Normal, MonsterRarity.Rare), Of(240, MonsterRarity.Rare, MonsterRarity.Normal), Of(250, MonsterRarity.Rare, null), Of(260, MonsterRarity.Normal, null)];
        var encounter = new Poe2MapEncounter([.. Enumerable.Repeat((byte)1, 300 * 300)], 300, 300, (200, 200), monsters);
        Assert.Null(encounter.Failure("MapSavanna"));
        Assert.Equal("no map boss or rare monster was placed", (encounter with { Monsters = [monsters[1], monsters[3]] }).Failure("MapSavanna"));
        var session = Session(Savanna, monsters: monsters, map: map, onAtlas: saved.Add);
        session.KillMonster(1, 1);
        session.KillMonster(3, 1);
        session.KillMonster(0, 2);
        Assert.False(state.IsCompleted(node));
        session.KillMonster(2, 3);
        Assert.True(state.IsCompleted(node));
        Assert.Single(saved);
    }
}
