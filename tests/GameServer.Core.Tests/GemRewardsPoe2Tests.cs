using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The campaign's one-time uncut gems (<see cref="Poe2GemRewards"/>) and the log of the drops.</summary>
[Collection(SharedState.Name)]
public sealed class GemRewardsPoe2Tests : SharedState
{
    const string RustKing = "Metadata/Monsters/RustKing/TheRustKingBoss", RustKingGem = "RustKingUncutSkillGemAcquired";
    const string Campsite = "Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest", CampsiteGem = "ClearfellCampsiteGemAcquired";

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Punch = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static Poe2Items.ItemType Uncut(int tier) => new($"Metadata/Items/Gems/SkillGemUncut{tier}", 200 + tier, $"Uncut Skill Gem (Level {tier})",
        0x20000000 + (uint)tier, 1, 1, 90, 1, ["Base", "Stack"], 20);
    // No other item, and these drop from level 90 on: at the level 5 here only the reward gives one.
    static readonly Poe2Items.ItemType Armour = new("Metadata/Items/Armours/BodyArmours/FourBodyDex2", 300, "Vest", 0x20000100, 2, 3, 90, 1, ["Base", "Mods"], ItemClass: 23, ClassName: "Body Armour", Tags: ["default"]);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Uncut(1), Uncut(3), Armour }.ToDictionary(t => t.Id);
    static readonly Poe2Gems Gems = new([], [.. new[] { Uncut(1), Uncut(3) }.Select(t => new Poe2Gems.Uncut(t.Id, t.Row, t.Name, t.Hash, t.Row - 200, Poe2Gems.SkillKind))]);

    static InstanceSessionPoe2 Session(string area, string[] flags, List<string>? saved = null, List<string>? log = null, string? monster = null,
        ChestObjectPoe2? chest = null, Poe2Waystones.MapRun? run = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monster is null ? [] : [new Poe2Monster(monster, 1736, 5, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique })],
            chests: chest is null ? [] : [chest], random: new Random(1), itemTypes: Types, gemTable: Gems, questFlags: flags,
            area: new Poe2Areas.Area(area, 1, 5, []), onQuestFlags: all => { saved?.Clear(); saved?.AddRange(all); })
        { CombatRules = true, MapRun = run, DropLog = log is null ? null : log.Add };
        session.BonusPlayerStats[Poe2PassiveStats.ResoluteTechnique] = 1;
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static InstanceSessionPoe2 KillRustKing(string area, string[] flags, List<string>? saved = null, List<string>? log = null, Poe2Waystones.MapRun? run = null)
    {
        var session = Session(area, flags, saved, log, RustKing, run: run);
        // One blow kills it: the fight is not what is tested.
        session.OverrideBoss(RustKing, BossScriptPoe2.FromData(Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{RustKing}}","row":1,"name":"R","areas":[],"killFlag":null,"bar":true,"lifeMultiplier":100,"damageMultiplier":100,"skills":[],"dropDelayMs":0}]}""").Find(RustKing)!));
        session.Handle(Punch, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        for (double t = 1; t < 6 && session.LastDrop is null; t++) session.Tick(t);
        Assert.NotNull(session.LastDrop);
        return session;
    }

    static List<uint> GemsOf(InstanceSessionPoe2 session, int tier) =>
        [.. session.GroundItems.Where(g => g.Value.Item.TypeHash == Uncut(tier).Hash).Select(g => g.Key)];

    [Fact]
    public void A_bosss_gem_drops_until_the_character_has_picked_one_up()
    {
        var saved = new List<string>();
        var session = KillRustKing("G1_5", [], saved);
        uint gem = Assert.Single(GemsOf(session, 3));
        Assert.DoesNotContain(RustKingGem, saved);      // killed, not taken: another kill gives it again

        session.Handle(Click(gem), 10);
        session.Tick(20);
        Assert.Empty(GemsOf(session, 3));
        Assert.Contains(session.MainInventory, e => e.Item.TypeHash == Uncut(3).Hash);
        Assert.Contains(RustKingGem, saved);

        Assert.Empty(GemsOf(KillRustKing("G1_5", [RustKingGem]), 3));
    }

    // Left there, it sets its flag at a later entry too; before, it was picked up without and the boss gave another.
    [Fact]
    public void A_bosss_gem_left_on_the_ground_keeps_its_flag()
    {
        var left = KillRustKing("G1_5", []).TakeGroundItems();
        Assert.Equal(RustKingGem, Assert.Single(left, g => g.Item.TypeHash == Uncut(3).Hash).Once);
        var saved = new List<string>();
        var again = Session("G1_5", [], saved);
        again.LayGroundItems(left);
        again.Handle(Click(Assert.Single(GemsOf(again, 3))), 10);
        again.Tick(20);
        Assert.Contains(RustKingGem, saved);
    }

    /// <summary>Recorded on the official server, 28 Dec, 1.0.1, once: the gem and a magic body armour of the area's level in one drop, each with its own flag.</summary>
    [Fact]
    public void The_Rust_Kings_body_armour_falls_beside_his_gem_once()
    {
        List<uint> Armours(InstanceSessionPoe2 s) => [.. s.GroundItems.Where(g => g.Value.Item.TypeHash == Armour.Hash).Select(g => g.Key)];
        var saved = new List<string>();
        var session = KillRustKing("G1_5", [], saved);
        Assert.Single(GemsOf(session, 3));
        uint armour = Assert.Single(Armours(session));
        Assert.Equal(5, session.GroundItems[armour].Item.ItemLevel);     // the area's, not the boss's 7; without a table of modifiers here it stays normal
        Assert.Equal(ItemRarity.Magic, Poe2GemRewards.Items.Single(r => r.Item == Armour.Id && r.Source == RustKing).Rarity);
        session.Handle(Click(armour), 10);
        session.Tick(20);
        Assert.Contains("RustKingSocketedBodyArmourPickedUp", saved);
        Assert.DoesNotContain(RustKingGem, saved);

        var again = KillRustKing("G1_5", [.. saved]);
        Assert.Empty(Armours(again));
        Assert.Single(GemsOf(again, 3));
        try
        {
            Poe2GemRewards.Recorded = false;
            Assert.Empty(Armours(KillRustKing("G1_5", [])));
        }
        finally { Poe2GemRewards.Recorded = true; }
    }

    [Fact]
    public void The_gem_belongs_to_its_area_and_not_to_a_map()
    {
        Assert.Empty(GemsOf(KillRustKing("G1_6", []), 3));
        Assert.Empty(GemsOf(KillRustKing("G1_5", [], run: new(1, 65)), 3));
    }

    [Fact]
    public void A_chests_orb_drops_until_it_was_taken()
    {
        var reward = Poe2GemRewards.Items.Single(r => r.Area == "G2_8" && r.Twin is null);
        var orb = new Poe2Items.ItemType(reward.Item!, 300, "Artificer's Orb", 0x20000300, 1, 1, 90, 1, ["Base", "Stack"], 20);
        Assert.True(Types.TryAdd(orb.Id, orb));
        try
        {
            int Orbs(string[] flags)
            {
                var session = Session("G2_8", flags, chest: new ChestObjectPoe2(reward.Source, 205, 200,
                    ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"], 0, "m.ao") { Drops = 10 });
                session.Handle(Click(session.ChestId(0)), 0);
                for (double t = 1; t < 6; t++) session.Tick(t);
                Assert.True(session.Chests[0].Opened);
                return session.GroundItems.Count(g => g.Value.Item.TypeHash == orb.Hash);
            }
            Assert.Equal((1, 0), (Orbs([]), Orbs([reward.Flag])));
        }
        finally { Types.Remove(orb.Id); }
    }

    [Fact]
    public void A_chests_gem_drops_once_too()
    {
        var chest = new ChestObjectPoe2(Campsite, 205, 200, ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"], 0, "m.ao") { Drops = 10 };
        var saved = new List<string>();
        var session = Session("G1_2", [], saved, chest: chest);
        session.Handle(Click(session.ChestId(0)), 0);
        for (double t = 1; t < 6; t++) session.Tick(t);
        uint gem = Assert.Single(GemsOf(session, 1));
        session.Handle(Click(gem), 10);
        session.Tick(20);
        Assert.Contains(CampsiteGem, saved);

        var again = Session("G1_2", [CampsiteGem], chest: chest);
        again.Handle(Click(again.ChestId(0)), 0);
        for (double t = 1; t < 6; t++) again.Tick(t);
        Assert.True(again.Chests[0].Opened);
        Assert.Empty(GemsOf(again, 1));
    }

    [Fact]
    public void Each_dropped_item_is_a_line_in_the_log_and_a_kill_without_any_is_one_too()
    {
        var log = new List<string>();
        const string armour = "RustKingSocketedBodyArmourPickedUp";     // his other one-time piece: had already
        KillRustKing("G1_5", [armour], log: log);
        Assert.Contains($"area G1_5, source {RustKing} (Unique): Uncut Skill Gem (Level 3) x1 (Normal, item level 7) Metadata/Items/Gems/SkillGemUncut3", log);
        foreach (string[] flags in new string[][] { [armour], [armour, RustKingGem] })
        {
            log.Clear();
            int items = KillRustKing("G1_5", flags, log: log).GroundItems.Count;
            Assert.Equal(flags.Length == 1 ? 1 : 0, items);
            Assert.Equal(items == 0, Assert.Single(log).EndsWith(": nothing"));
        }
    }

    [Fact]
    public void Every_reward_has_a_flag_and_a_source_of_its_own()
    {
        Assert.Equal(Poe2GemRewards.All.Count, Poe2GemRewards.All.Select(r => r.Flag).Distinct().Count());
        Assert.Equal(Poe2GemRewards.All.Count, Poe2GemRewards.All.Select(r => r.Source).Distinct().Count());
        Assert.Null(Poe2GemRewards.Of(null, RustKing));
        Assert.Equal(3, Poe2GemRewards.Of("G1_5", RustKing)!.Tier);
    }

    // The levels are from players' lists. Here against the client's data: the highest gem the source's level reaches is the listed
    // one, with a unique monster's two levels more (a rare's one) or without.
    [Fact]
    public void Every_level_is_one_the_clients_drop_levels_give()
    {
        if (VendorsPoe2Tests.RealData() is not { } dir) return;
        var tables = new Poe2DropTables(Poe2Items.Load(Path.Combine(dir, "item-types.json")), Poe2Gems.Load(Path.Combine(dir, "gems.json")));
        var levels = new Dictionary<string, int>    // WorldAreas AreaLevel
        {
            ["G1_2"] = 2, ["G1_3"] = 3, ["G1_4"] = 4, ["G1_5"] = 5, ["G1_6"] = 6, ["G1_7"] = 7, ["G1_9"] = 8, ["G1_11"] = 10, ["G1_13_1"] = 12, ["G1_13_2"] = 13, ["G1_14"] = 14,
            ["G2_2"] = 19, ["G2_4_2"] = 22, ["G2_5_1"] = 21, ["G2_9_1"] = 29, ["G2_10_2"] = 18, ["G3_1"] = 33, ["G3_5"] = 36, ["G3_12"] = 42,
        };
        var bosses = Poe2Bosses.Load(Path.Combine(dir, "bosses.json"));
        var chests = Poe2Chests.Load(Path.Combine(dir, "chests.json"));
        foreach (var r in Poe2GemRewards.All)
        {
            Assert.Contains(r.Tier, new[] { 0, 1, 2 }.Select(more => Poe2Drops.UncutFor(tables, r.Kind, levels[r.Area] + more)?.Tier ?? 0));
            if (r.Source.Contains("WitchHutBanshee") || r.Source.Contains("RabidDog") || r.Source == Poe2ArenaTests.Treant) continue;   // rare monsters, no bosses
            if (Poe2QuestObjects.Uses.ContainsKey(r.Source)) continue;   // a clicked object: the Gateway's RewardPlaces has its place
            if (chests.Types.TryGetValue(r.Source, out var chest)) Assert.True(Poe2Chests.Writable(chest), r.Source);
            else Assert.Contains(bosses.Find(r.Source)!.Areas, a => a.Area == r.Area && a.Level == levels[r.Area]);
        }
    }
}
