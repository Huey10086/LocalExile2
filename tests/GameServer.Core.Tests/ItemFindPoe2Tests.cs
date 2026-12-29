using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Item rarity and item quantity (<see cref="Poe2ItemFind"/>): what the player, the monster and the area add, and what
/// many seeded drops then are.</summary>
[Collection(SharedState.Name)]
public sealed class ItemFindPoe2Tests : RulesBeforeTheRecording
{
    static Dictionary<string, int> Stats(params (string Id, int Value)[] stats) => stats.ToDictionary(s => s.Id, s => s.Value);

    // The values the client's calculator 0x142769e50 gave for the same stats under the emulator.
    [Fact]
    public void The_players_rarity_is_the_clients_sum()
    {
        Assert.Equal(40, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, 40))));
        Assert.Equal(-150, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, -150))));
        Assert.Equal(20, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, 40), (Poe2ItemFind.GlovesOnly, 20))));
        Assert.Equal(-10, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, 40), (Poe2ItemFind.GlovesOnly, -10))));
        Assert.Equal(30, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, 40), (Poe2ItemFind.BodyOnly, 30))));
        Assert.Equal(0, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.GlovesOnly, 20), (Poe2ItemFind.BodyOnly, 30))));
        Assert.Equal(0, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, 40), (Poe2ItemFind.CannotIncrease, 1))));
        Assert.Equal(0, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.BaseFound, -40), (Poe2ItemFind.CannotIncrease, 1))));
        Assert.Equal(0, Poe2ItemFind.FoundRarity(Stats((Poe2ItemFind.GlovesOnly, 20), (Poe2ItemFind.CannotIncrease, 1))));
    }

    [Theory]
    [InlineData(20)]    // the unique's lowest and highest roll
    [InlineData(30)]
    public void A_critical_kill_adds_its_rarity_and_no_other_kill_does(int onCrit)
    {
        var stats = Stats((Poe2ItemFind.BaseFound, 40), (Poe2ItemFind.KilledByCritical, onCrit));
        Assert.Equal(40, Poe2ItemFind.PlayerRarity(stats));
        Assert.Equal(40 + onCrit, Poe2ItemFind.PlayerRarity(stats, criticalKill: true));
        // The client's killed-monster sum (0x14277bad0): the gloves leave it, the other two take it away.
        Assert.Equal(20 + onCrit, Poe2ItemFind.PlayerRarity(Stats((Poe2ItemFind.GlovesOnly, 20), (Poe2ItemFind.KilledByCritical, onCrit)), true));
        Assert.Equal(30, Poe2ItemFind.PlayerRarity(Stats((Poe2ItemFind.BodyOnly, 30), (Poe2ItemFind.KilledByCritical, onCrit)), true));
        Assert.Equal(0, Poe2ItemFind.PlayerRarity(Stats((Poe2ItemFind.CannotIncrease, 1), (Poe2ItemFind.KilledByCritical, onCrit)), true));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 1.5874)]
    [InlineData(200, 1.9129)]
    [InlineData(400, 2.3513)]
    [InlineData(-60, 0.4)]
    [InlineData(-100, 0)]
    [InlineData(-150, 0)]
    public void Only_the_players_rarity_has_diminishing_returns(int percent, double factor)
    {
        Assert.Equal(factor, Poe2ItemFind.PlayerRarityFactor(percent), 4);
        Assert.Equal((int)Math.Round((factor * 2.67 * 1.6 - 1) * 100), Poe2Drops.ForMonster(70, MonsterRarity.Rare, playerRarity: percent, areaRarity: 60).ItemRarity);
    }

    [Fact]
    public void The_groups_multiply_and_quantity_does_the_same()
    {
        Assert.Equal(0, Poe2ItemFind.Together(1, 0, 0));
        Assert.Equal(1500, Poe2ItemFind.Together(1, 1500, 0));
        Assert.Equal(3100, Poe2ItemFind.Together(1, 1500, 100));
        Assert.Equal(-100, Poe2ItemFind.Together(1, 100, -120));
        Assert.Equal(1.3427, Poe2ItemFind.PlayerQuantityFactor(50), 4);
        Assert.Equal((int)Math.Round((1.34267 * 5 * 1.2 - 1) * 100), Poe2Drops.ForMonster(70, MonsterRarity.Magic, playerQuantity: 50, areaQuantity: 20).ItemQuantity);
        // A map's final modifiers, which several mods have, are one sum that multiplies the plain one.
        var run = Poe2Waystones.Run(1, [("map_item_drop_rarity_+%", 40), ("map_item_drop_rarity_+%", 10), ("map_item_drop_rarity_+%_final_from_map", 14), ("map_item_drop_rarity_+%_final_from_map", 14),
            ("map_item_drop_quantity_+%", 20), ("map_item_drop_quantity_+%_final_from_map", 50)]);
        Assert.Equal((92, 80), (run.ItemRarity, run.ItemQuantity));
    }

    // ---- Many seeded drops -------------------------------------------------------------------------------------------

    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 100, "Iron Ring", 0x10000001, 1, 1, 1, 1, ["Base", "Mods"],
        Tags: ["ring", "default"], ClassName: "Ring");
    static readonly Poe2Items.ItemType Flask = new("Metadata/Items/Flasks/FourFlaskLife1", 101, "Lesser Life Flask", 0x10000002, 1, 2, 1, 1, ["Base", "Mods"],
        Tags: ["default"], ClassName: "LifeFlask");
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 102, "Scroll of Wisdom", 0x10000003, 1, 1, 1, 1, ["Base", "Stack"], 40);
    static readonly Poe2Items.ItemType Exalted = new("Metadata/Items/Currency/CurrencyAddModToRare", 103, "Exalted Orb", 0x10000004, 1, 1, 5, 1, ["Base", "Stack"], 20);
    static readonly Poe2Items.ItemType Gold = new(Poe2Items.GoldCoin, 104, "Gold", 0x10000005, 1, 1, 1, 1, ["Base", "Stack"], 10000);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Ring, Flask, Wisdom, Exalted, Gold }.ToDictionary(t => t.Id);

    static Poe2ModTable.Mod Mod(string id, ushort hash, string kind) =>
        new(id, hash, id, kind, 1, 0, [id], [new Poe2ModTable.ModStat("base_maximum_life", 1, 10)], [("default", 1)]);

    static readonly Poe2DropTables Tables = new(Types, null, new Poe2ModTable([
        Mod("A", 1, Poe2ModTable.Prefix), Mod("B", 2, Poe2ModTable.Prefix), Mod("C", 3, Poe2ModTable.Prefix),
        Mod("D", 4, Poe2ModTable.Suffix), Mod("E", 5, Poe2ModTable.Suffix), Mod("F", 6, Poe2ModTable.Suffix)], []),
        new Poe2UniquePool([new("Ring", Ring.Id)], (_, level, _) => Poe2Items.Create(Ring) with { Rarity = ItemRarity.Unique, ItemLevel = (byte)level }));

    static List<Item> Drops(Poe2DropContext context, int kills, int seed)
    {
        return Drops(context, kills, new Random(seed), Tables);
    }

    static List<Item> Drops(Poe2DropContext context, int kills, Random random, Poe2DropTables tables) =>
        [.. Enumerable.Range(0, kills).SelectMany(_ => Poe2Drops.Roll(tables, context, random))];

    // Within five standard deviations of the share.
    static void Near(double share, int count, int of)
    {
        double sigma = Math.Sqrt(Math.Max(share * (1 - share), 1e-9) / of);
        Assert.InRange(count / (double)of, share - 5 * sigma - 1e-9, share + 5 * sigma + 1e-9);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 0, 0, 1)]
    [InlineData(MonsterRarity.Normal, 100, 0, 1.59)]
    [InlineData(MonsterRarity.Normal, 100, 50, 2.38)]
    [InlineData(MonsterRarity.Normal, -60, 0, 0.4)]
    [InlineData(MonsterRarity.Magic, 0, 0, 1.25)]
    [InlineData(MonsterRarity.Magic, 100, 0, 1.98)]
    [InlineData(MonsterRarity.Rare, 0, 0, 2.67)]
    [InlineData(MonsterRarity.Rare, 100, 0, 4.24)]
    [InlineData(MonsterRarity.Rare, -60, 0, 1.07)]
    [InlineData(MonsterRarity.Unique, 0, 0, 16)]
    [InlineData(MonsterRarity.Unique, 100, 0, 25.4)]
    [InlineData(MonsterRarity.Unique, -90, 0, 1.6)]
    [InlineData(MonsterRarity.Unique, -100, 0, 0)]
    public void The_drops_are_distributed_by_the_rarity_of_all_together(MonsterRarity monster, int player, int area, double factor)
    {
        // The guaranteed rare is apart: a monster's context without it.
        var context = Poe2Drops.ForMonster(80, monster, playerRarity: player, areaRarity: area);
        Assert.Equal(factor, 1 + context.ItemRarity / 100.0, 6);
        var rolled = Drops(context with { Rarity = MonsterRarity.Normal, Source = Poe2DropSource.Monster, ItemQuantity = 1900 }, 60_000, seed: 7);
        var gear = rolled.Where(i => i.TypeHash == Ring.Hash).ToList();
        Assert.InRange(gear.Count, 30_000, 60_000 * 9 / 8);

        double unique = 0.0012 * factor, rare = Math.Min(1, 0.0666 * factor), magic = Math.Min(1 - rare, 0.321 * factor);
        int Of(ItemRarity r) => gear.Count(i => i.Rarity == r);
        Near(unique, Of(ItemRarity.Unique), gear.Count);
        Near((1 - unique) * rare, Of(ItemRarity.Rare), gear.Count);
        Near((1 - unique) * magic, Of(ItemRarity.Magic), gear.Count);
        Near((1 - unique) * (1 - rare - magic), Of(ItemRarity.Normal), gear.Count);

        // The rare currency's weight has the same factor (a Scroll of Wisdom 25 000 to an Exalted Orb 1 500).
        int wisdom = rolled.Count(i => i.TypeHash == Wisdom.Hash), exalted = rolled.Count(i => i.TypeHash == Exalted.Hash);
        Near(1500 * factor / (1500 * factor + 25000), exalted, exalted + wisdom);

        // Flasks: a source with much rarity drops as many as one without, in proportion to the currency's and gear's fixed weights.
        double flaskWeight = 10 / Math.Max(1, factor);
        Near(flaskWeight / (850 + 80 + flaskWeight), rolled.Count(i => i.TypeHash == Flask.Hash), gear.Count + wisdom + exalted + rolled.Count(i => i.TypeHash == Flask.Hash));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(MonsterRarity.Normal)]
    [InlineData(MonsterRarity.Rare)]
    [InlineData(MonsterRarity.Unique)]
    public void Rarity_leaves_the_number_of_items_and_the_gold(MonsterRarity monster)
    {
        // The same kills give both.
        (double Items, double Gold) Mean(int player, int quantity)
        {
            var dropped = Drops(Poe2Drops.ForMonster(80, monster, playerRarity: player, playerQuantity: quantity) with { Rarity = MonsterRarity.Normal, Source = Poe2DropSource.Monster }, 40_000, seed: 3);
            return (dropped.Count(i => i.TypeHash != Gold.Hash) / 40_000.0, dropped.Where(i => i.TypeHash == Gold.Hash).Sum(i => (double)i.StackSize) / 40_000);
        }
        var (items, gold) = Mean(0, 0);
        var rare = Mean(200, 0);
        Assert.InRange(rare.Items / items, 0.94, 1.06);
        Assert.InRange(rare.Gold / gold, 0.94, 1.06);
        Assert.InRange(Mean(0, 50).Items / items, 1.343 * 0.94, 1.343 * 1.06);
    }

    // A waystone's rarity is rolled as gear's, its modifiers from its own domain, and they open a better map.
    [Theory]
    [InlineData(0, 0.0666, 0.321)]
    [InlineData(100, 0.1332, 0.642)]
    public void A_dropped_waystone_has_modifiers(int rarity, double rare, double magic)
    {
        var waystone = new Poe2Items.ItemType("Metadata/Items/Maps/MapKeyTier1", 801, "Waystone (Tier 1)", 0x10000011, 1, 1, 58, 1, ["Base", "Mods"], Tags: ["map", "default"], ClassName: "Map");
        Poe2ModTable.Mod Map(string id, ushort hash, string kind) =>
            new(id, hash, id, kind, 1, 0, [id], [new Poe2ModTable.ModStat("map_item_drop_rarity_+%_final_from_map", 14, 14)], [("map", 1)], Domain: Poe2ModTable.WaystoneDomain);
        var mods = new Poe2ModTable([Mod("A", 1, Poe2ModTable.Prefix), Map("MA", 11, Poe2ModTable.Prefix), Map("MB", 12, Poe2ModTable.Prefix), Map("MC", 13, Poe2ModTable.Prefix),
            Map("MD", 14, Poe2ModTable.Suffix), Map("ME", 15, Poe2ModTable.Suffix), Map("MF", 16, Poe2ModTable.Suffix)], []);
        var types = new Dictionary<string, Poe2Items.ItemType> { [waystone.Id] = waystone };
        var random = new Random(8);
        var dropped = Drops(new Poe2DropContext(80, ItemRarity: rarity, ItemQuantity: 1900), 20_000, random, new(types, null, mods));
        Assert.InRange(dropped.Count, 19_000, 21_000);
        Near(rare, dropped.Count(i => i.Rarity == ItemRarity.Rare), dropped.Count);
        Near(magic, dropped.Count(i => i.Rarity == ItemRarity.Magic), dropped.Count);
        Assert.All(dropped, i =>
        {
            Assert.InRange(i.Mods.Count, i.Rarity switch { ItemRarity.Rare => 4, ItemRarity.Magic => 1, _ => 0 }, i.Rarity switch { ItemRarity.Rare => 6, ItemRarity.Magic => 2, _ => 0 });
            Assert.All(i.Mods, m => Assert.InRange((int)m.Hash, 11, 16));
            Assert.Equal(i.Rarity == ItemRarity.Normal, i.Identified);
            Assert.Equal(14 * i.Mods.Count, Poe2Waystones.Run(1, Poe2Waystones.StatsOf(i.Mods, mods)).ItemRarity);
        });
    }

    [Theory]
    [InlineData(5)]     // the belt mod's lowest and a unique's highest
    [InlineData(15)]
    public void Gold_from_enemies_makes_the_piles_larger(int percent)
    {
        double Mean(int found) => Drops(Poe2Drops.ForMonster(100, MonsterRarity.Rare, goldFound: found), 4000, seed: 5).Where(i => i.TypeHash == Gold.Hash).Average(i => (double)i.StackSize);
        Assert.Equal(1 + percent / 100.0, Mean(percent) / Mean(0), 2);
        // A rare monster's own +167 %, and no other source's.
        var normal = Drops(Poe2Drops.ForMonster(100, MonsterRarity.Normal, playerRarity: 200) with { ItemQuantity = 1980 }, 4000, seed: 5).Where(i => i.TypeHash == Gold.Hash).Average(i => (double)i.StackSize);
        Assert.InRange(Mean(0) / normal, 2.67 * 0.95, 2.67 * 1.05);
    }

    [Fact]
    public void A_unique_monster_keeps_its_rare_at_minus_100_percent_and_drops_normal_gear_then()
    {
        var random = new Random(2);
        var context = Poe2Drops.ForMonster(80, MonsterRarity.Unique, playerRarity: -100);
        int normal = 0;
        for (int i = 0; i < 500; i++)
        {
            var drops = Poe2Drops.Roll(Tables, context, random);
            Assert.Single(drops, d => d.Rarity == ItemRarity.Rare);
            normal += drops.Count(d => d.TypeHash == Ring.Hash && d.Rarity == ItemRarity.Normal);
        }
        Assert.InRange(normal, 1700, 2600);
    }

    // ---- The bosses' own drop mods -----------------------------------------------------------------------------------

    const string Boss = "Metadata/Monsters/Test/Boss", Early = "Metadata/Monsters/Test/EarlyBoss", Mute = "Metadata/Monsters/Test/Mute",
        Sure = "Metadata/Monsters/Test/Sure", Nothing = "Metadata/Monsters/Test/Nothing", Rathbreaker = "Metadata/Monsters/HyenaMonster/RathbreakerBoss";

    static Poe2MonsterRarity.Table Monsters => new(
        new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>>
        {
            [MonsterRarity.Unique] = [(Poe2ItemFind.MonsterQuantity, 2400), (Poe2ItemFind.MonsterRarityStat, 1500), (Poe2ItemFind.MonsterItemLevels, 2)],
        }, [], [], [], new Dictionary<string, IReadOnlyList<string>>(), null, new Dictionary<string, IReadOnlyDictionary<string, int>>
        {
            [Boss] = Stats((Poe2ItemFind.MonsterRarityStat, 1600), (Poe2ItemFind.MonsterQuantity, -690)),
            [Early] = Stats((Poe2ItemFind.MonsterRarityStat, -750), (Poe2ItemFind.HalfMagicGuarantee, 1)),
            [Sure] = Stats((Poe2ItemFind.RareGuarantee, 1)),
            [Nothing] = Stats((Poe2ItemFind.NoDropsOrExperience, 1)),
            [Mute] = Stats((Poe2ItemFind.NoDrops, 1)),
        });

    static Poe2MonsterRarity.Rolled Rolled(string variety, MonsterRarity rarity = MonsterRarity.Unique) =>
        Poe2MonsterRarity.Roll(Monsters, variety, 10, rarity, new Random(1));

    [Fact]
    public void A_bosss_own_drop_mods_join_its_raritys()
    {
        var plain = Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled("Metadata/Monsters/Test/Other"));
        Assert.Equal((2400, 1500, false), (plain.ItemQuantity, plain.ItemRarity, plain.HalfMagic));
        Assert.Equal(12, plain.ItemLevel);      // two levels above the monster's
        var boss = Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled(Boss));
        Assert.Equal((1710, 3100, false), (boss.ItemQuantity, boss.ItemRarity, boss.HalfMagic));
        Assert.Equal(1500, boss.GoldRarity);    // its gold as every unique monster's
        var early = Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled(Early));
        Assert.Equal((2400, 750, true), (early.ItemQuantity, early.ItemRarity, early.HalfMagic));
    }

    [Fact]
    public void An_early_boss_has_no_guaranteed_rare_but_half_its_gear_magic()
    {
        var random = new Random(4);
        var context = Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled(Early), playerRarity: -100);
        int gear = 0;
        for (int i = 0; i < 500; i++)
        {
            var drops = Poe2Drops.Roll(Tables, context, random).Where(d => d.TypeHash == Ring.Hash).ToList();
            Assert.DoesNotContain(drops, d => d.Rarity == ItemRarity.Rare);
            Assert.Equal((drops.Count + 1) / 2, drops.Count(d => d.Rarity == ItemRarity.Magic));    // the rest normal
            gear += drops.Count;
        }
        Assert.InRange(gear, 1700, 2400);
    }

    [Fact]
    public void A_campaign_boss_guarantees_its_rare_at_the_first_kill_only()
    {
        var random = new Random(6);
        // At -100 % rarity the only rare is the guaranteed one.
        int Rares(Poe2DropContext c) => Enumerable.Range(0, 200).Sum(_ => Poe2Drops.Roll(Tables, c, random).Count(d => d.Rarity == ItemRarity.Rare));
        Assert.Equal(200, Rares(Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled(Boss), playerRarity: -100)));
        Assert.Equal(0, Rares(Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled(Boss), playerRarity: -100, killedBefore: true)));
        // "unique_monster_guarantee_one_rare" gives it every time.
        Assert.Equal(200, Rares(Poe2Drops.ForMonster(10, MonsterRarity.Unique, Rolled(Sure), playerRarity: -100, killedBefore: true)));
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("OwnFlag", false, true)]
    [InlineData("OwnFlag", true, false)]            // in maps always
    [InlineData("RathbreakerDefeated", false, false)] // the variety's own flag decides when it has one
    public void The_session_knows_a_first_kill_by_the_bosss_flag(string? flag, bool map, bool killedBefore)
    {
        var table = Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{Rathbreaker}}","row":1,"name":"R","areas":[],"killFlag":"OwnFlag","bar":true,"lifeMultiplier":100,"damageMultiplier":100,"skills":[],"dropDelayMs":0}]}""");
        Assert.Equal(killedBefore, KillOf(Rathbreaker, MonsterRarity.Unique, table, flag is null ? [] : [flag], map ? new(1, 65) : null,
            s => s.OverrideBoss(Rathbreaker, BossScriptPoe2.FromData(table.Find(Rathbreaker)!))).LastDrop!.KilledBefore);
        // Without a flag of its own, the quest's.
        Assert.Equal(flag == "RathbreakerDefeated" && !map, KillOf(Rathbreaker, MonsterRarity.Unique, null, flag is null ? [] : [flag], map ? new(1, 65) : null).LastDrop!.KilledBefore);
    }

    [Fact]
    public void A_maps_monster_potency_is_the_effectiveness_its_drops_are_rolled_with()
    {
        // The client's virtual_monster_dropped_item_quantity_+%: × (200 + effectiveness) / 200, after the increased quantity.
        Assert.Equal((400, 16), Quantity(Poe2Drops.ForMonster(70, MonsterRarity.Magic, potency: 16)));
        Assert.Equal((500, 20), Quantity(Poe2Drops.ForMonster(70, MonsterRarity.Magic, potency: 20, areaQuantity: 20)));
        static (int, int) Quantity(Poe2DropContext c) => (c.ItemQuantity, c.Effectiveness);
        var run = Poe2Waystones.Run(1, [("map_monster_potency_+%", 10), ("map_monster_potency_+%_final_from_map", 16), ("map_monster_potency_+%_final_from_map", 16),
            ("map_monster_potency_+%_if_possessed", 50)]);
        Assert.Equal(45, run.MonsterPotency);   // 1.1 × 1.32
        Assert.Equal((0, 45), Quantity(Kill(58, run, null).LastDrop!));
    }

    [Fact]
    public void An_unidentified_items_tier_is_the_last_byte_of_its_mods()
    {
        var item = Poe2Items.Create(Ring) with { Rarity = ItemRarity.Rare, Identified = false };
        Assert.Equal((0, 5), (item.Payload()[^1], (item with { UnidentifiedTier = 5 }).Payload()[^1]));
        Assert.Equal((item with { Identified = true }).Payload(), (item with { Identified = true, UnidentifiedTier = 5 }).Payload());
    }

    // ---- A kill and a chest in the session ---------------------------------------------------------------------------

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    static InstanceSessionPoe2 Kill(int life, Poe2Waystones.MapRun? run, Poe2MonsterRarity.Rolled? rolled, params (string Id, int Value)[] stats)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents),
            variety, new Poe2Monsters.LevelStats(2, 1, 0, 18, 0, 0, 0)) { Rolled = rolled };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(1), itemTypes: Types, levelStarts: [0, 30, 100]) { CombatRules = true, MapRun = run };
        foreach (var (id, value) in stats) session.BonusPlayerStats[id] = value;
        session.Handle(AreaGenerated, 0);
        if (life < 58) session.SetPools(life: life);
        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        Assert.False(session.MonsterAlive(0));
        return session;
    }

    // A blow at a monster of one life: a boss's script never comes to act.
    static InstanceSessionPoe2 KillOf(string variety, MonsterRarity rarity, Poe2Bosses? table, string[] flags, Poe2Waystones.MapRun? run,
        Action<InstanceSessionPoe2>? prepare = null, IReadOnlyDictionary<string, Poe2Items.ItemType>? types = null, SavedItem[]? items = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [new Poe2Monster(variety, 1736, 2, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })],
            random: new Random(1), itemTypes: types ?? Types, questFlags: flags, items: items) { CombatRules = true, MapRun = run, BossTable = table ?? Poe2Bosses.Empty };
        session.BonusPlayerStats[Poe2PassiveStats.ResoluteTechnique] = 1;
        prepare?.Invoke(session);
        session.Handle(AreaGenerated, 0);
        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        for (double t = 1; t < 6 && session.LastDrop is null; t++) session.Tick(t);
        Assert.NotNull(session.LastDrop);
        return session;
    }

    [Theory]
    [InlineData(MonsterRarity.Rare, 80, 0, true)]
    [InlineData(MonsterRarity.Unique, 80, 0, true)]
    [InlineData(MonsterRarity.Magic, 80, 0, false)]     // not its trigger
    [InlineData(MonsterRarity.Rare, 81, 0, false)]      // a charge short: it holds 80
    [InlineData(MonsterRarity.Rare, 80, 1, false)]      // "You cannot increase the Rarity of Items found"
    public void A_golden_charm_counts_for_the_kill_that_sets_it_off(MonsterRarity rarity, int perUse, int cannot, bool counts)
    {
        var charm = new Poe2Items.ItemType("Metadata/Items/Flasks/FourCharm12", 2690, "Golden Charm", 0x10000009, 1, 1, 1, 1, ["Base", "Charges", "Mods"], ClassName: "UtilityFlask",
            Flask: new(3, 0, 0, 10, 80, perUse, [new(Poe2ItemFind.CharmBuff, [15])]),
            Implicits: [new("CharmImplicitUseOnRareUniqueKill1", 16118, [new("local_flask_use_on_killing_rare_or_unique_enemy", 1, 1)])]);
        var session = KillOf("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", rarity, null, [], null, s =>
        {
            s.CharmTriggers = true;
            s.BonusPlayerStats[Poe2ItemFind.BaseFound] = 40;
            if (cannot != 0) s.BonusPlayerStats[Poe2ItemFind.CannotIncrease] = 1;
        }, new Dictionary<string, Poe2Items.ItemType>(Types) { [charm.Id] = charm }, [new SavedItem(12, 2, 0, charm.Hash, 1)]);
        int player = cannot != 0 ? 0 : counts ? 55 : 40;
        Assert.Equal(Poe2Drops.ForMonster(2, rarity, playerRarity: player).ItemRarity, session.LastDrop!.ItemRarity);
    }

    static int Factor(int player) => Poe2ItemFind.Together(Poe2ItemFind.PlayerRarityFactor(player), 0, 0);

    [Fact]
    public void A_kill_takes_the_players_rarity_as_it_is_then()
    {
        (string, int) found = (Poe2ItemFind.BaseFound, 40), low = (Poe2ItemFind.LowLifeFound, 50), gloves = (Poe2ItemFind.GlovesOnly, 20),
            crit = (Poe2ItemFind.KilledByCritical, 30), always = ("critical_strike_chance_+%", 100_000), never = (Poe2PassiveStats.ResoluteTechnique, 1);
        Assert.Equal(0, Kill(58, null, null).LastDrop!.ItemRarity);
        Assert.Equal(Factor(40), Kill(58, null, null, found).LastDrop!.ItemRarity);
        Assert.Equal(Factor(40), Kill(58, null, null, found, low).LastDrop!.ItemRarity);
        Assert.Equal(Factor(90), Kill(10, null, null, found, low).LastDrop!.ItemRarity);
        Assert.Equal(Factor(20), Kill(10, null, null, found, low, gloves).LastDrop!.ItemRarity);
        Assert.Equal(0, Kill(10, null, null, found, low, (Poe2ItemFind.CannotIncrease, 1)).LastDrop!.ItemRarity);
        Assert.Equal(Factor(70), Kill(58, null, null, found, crit, always).LastDrop!.ItemRarity);
        Assert.Equal(Factor(40), Kill(58, null, null, found, crit, never).LastDrop!.ItemRarity);
        Assert.Equal(12, Kill(58, null, null, (Poe2ItemFind.GoldFromEnemies, 12)).LastDrop!.GoldFound);
        // "from slain enemies" beside "found": one sum; the gloves leave the former.
        (string, int) killed = (Poe2ItemFind.BaseKilled, 25);
        Assert.Equal(Factor(65), Kill(58, null, null, found, killed).LastDrop!.ItemRarity);
        Assert.Equal(Factor(45), Kill(58, null, null, found, killed, gloves).LastDrop!.ItemRarity);
    }

    [Fact]
    public void A_kill_takes_the_players_quantity()
    {
        int Quantity(params (string, int)[] stats) => Kill(58, null, null, stats).LastDrop!.ItemQuantity;
        Assert.Equal(0, Quantity());
        Assert.Equal(24, Quantity((Poe2ItemFind.BaseFoundQuantity, 30)));   // (1 + 4.5 x 0.3)^(1/4)
        Assert.Equal(17, Quantity((Poe2ItemFind.BaseKilledQuantity, 20)));
        Assert.Equal(34, Quantity((Poe2ItemFind.BaseFoundQuantity, 30), (Poe2ItemFind.BaseKilledQuantity, 20)));
    }

    [Fact]
    public void A_monster_without_drops_or_experience_gives_neither()
    {
        var (plain, mute, nothing) = (Kill(58, null, null), Kill(58, null, Rolled(Mute)), Kill(58, null, Rolled(Nothing)));
        Assert.Equal((18u, 18u, 0u), (plain.Experience, mute.Experience, nothing.Experience));
        Assert.Equal((false, true, true), (plain.LastDrop is null, mute.LastDrop is null, nothing.LastDrop is null));
    }

    [Fact]
    public void A_kill_in_a_map_takes_the_maps_rarity_and_a_monster_without_drops_none()
    {
        var run = new Poe2Waystones.MapRun(1, 65, ItemQuantity: 20, ItemRarity: 50);
        var drop = Kill(58, run, null, (Poe2ItemFind.BaseFound, 100)).LastDrop!;
        Assert.Equal((20, 138), (drop.ItemQuantity, drop.ItemRarity));    // 1.587 × 1.5
        Assert.Null(Kill(58, run, Rolled(Mute)).LastDrop);
        Assert.Empty(Kill(58, run, Rolled(Mute)).GroundItems);
    }

    [Fact]
    public void A_chest_takes_its_own_and_the_maps_rarity_but_not_the_players()
    {
        var chest = Poe2Chests.Of(new("Metadata/Chests/TestChest", ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"],
            Model: "m.ao", ItemRarity: 700), 215, 200);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills), random: new Random(3),
            chests: [chest], itemTypes: Types) { MapRun = new Poe2Waystones.MapRun(1, 65, ItemRarity: 50) };
        session.BonusPlayerStats[Poe2ItemFind.BaseFound] = 100;
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + session.ChestId(0).ToString("X8") + "000000D7" + "000000C8"), 0);
        session.Tick(3);
        Assert.Equal(1100, session.LastChestDrop?.ItemRarity);    // 8 × 1.5
    }

    [Theory]
    [InlineData(40, 0, 40)]
    [InlineData(40, 20, 20)]
    public void The_sheet_shows_the_rarity(int found, int gloves, int shown)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills), random: new Random(1), itemTypes: Types) { CombatRules = true };
        session.BonusPlayerStats[Poe2ItemFind.BaseFound] = found;
        if (gloves != 0) session.BonusPlayerStats[Poe2ItemFind.GlovesOnly] = gloves;
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var sent = session.Tick(1);
        Assert.Equal(shown, SheetDefencesPoe2Tests.Sent(sent, InstanceSessionPoe2.ItemRarityShownKey));
        Assert.Equal(shown, SheetDefencesPoe2Tests.Sent(sent, InstanceSessionPoe2.ItemFoundRarityKey));
    }
}
