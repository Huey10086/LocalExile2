using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>One waystone's whole way on the real tables: a map's monster drops it, it is picked up, identified and crafted with
/// the client's 0x8f, run from the hub, and what is on it then counts in the map: for its level, its monsters and their
/// drops.</summary>
[Collection(SharedState.Name)]
public class WaystoneJourneyPoe2Tests : SharedState
{
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", Cur = "Metadata/Items/Currency/";
    static readonly Poe2Areas.Area Hub = new("G_Endgame_Town", 6510, 65, [], Town: true, Act: 10);
    static readonly Poe2Areas.Area Blooming = new("MapBloomingField", 0x1234, 65, [], Act: 10);
    static readonly byte[] PunchZombie = Hex("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly IReadOnlyList<GrantedSkillPoe2> Skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    readonly ITestOutputHelper _output;

    public WaystoneJourneyPoe2Tests(ITestOutputHelper output)
    {
        _output = output;
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([Hub, Blooming]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled, Poe2Endgame.OpenToAll) =
            (new("G_Endgame_Town", ["Grass"], [new("MapBloomingField", new Dictionary<string, int> { ["Grass"] = 25 })], new Dictionary<string, IReadOnlyList<string>>()), true, false);
    }

    public override void Dispose()
    {
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled, Poe2Endgame.OpenToAll) = (null, false, false);
        base.Dispose();
    }

    static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
    static byte[] Chat(string text) => new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(text).U8(0).ToArray();

    static InstanceSessionPoe2 World(Poe2Areas.Area area, int seed, IEnumerable<SavedItem>? items = null, IReadOnlyList<Poe2Monster>? monsters = null, Poe2Waystones.MapRun? run = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5800, Skills: Skills), monsters: monsters, random: new Random(seed),
            itemTypes: ItemWorldPoe2.Types, mods: ItemWorldPoe2.Mods, items: items, quests: Poe2Quests.Empty, questFlags: ["DoryaniGoToZigguratEndgameSeen"], area: area)
            { CombatRules = true, EndgameOn = true, EndgameCharacter = "Exile", MapRun = run };
        session.BonusPlayerStats[Poe2PassiveStats.ResoluteTechnique] = 1;
        session.Handle(Hex("009A003533F5D53A64F181"), 0);
        return session;
    }

    // A rare monster of the map's level dies to one blow.
    static InstanceSessionPoe2 Kill(int seed, Poe2Waystones.MapRun? run)
    {
        var area = Poe2Endgame.AtLevel(Blooming, run)!;
        var session = World(area, seed, monsters: [new Poe2Monster(Zombie, 1736, area.Level, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare })], run: run);
        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        for (double t = 1; t < 6 && session.LastDrop is null; t++) session.Tick(t);
        Assert.NotNull(session.LastDrop);
        return session;
    }

    static bool IsWaystone(Item item) => ItemWorldPoe2.Types.Values.First(t => t.Hash == item.TypeHash).WaystoneTier is not null;

    [Fact]
    public void A_waystone_drops_is_crafted_and_is_run()
    {
        if (!ItemWorldPoe2.Ready) return;

        // Dropped by a map's monster and picked up from the ground.
        InstanceSessionPoe2? first = null;
        uint ground = 0;
        for (int seed = 1; first is null && seed < 5000; seed++)
        {
            var session = Kill(seed, Poe2Waystones.Run(1, []));
            if (session.GroundItems.FirstOrDefault(g => IsWaystone(g.Value.Item)) is not { Value: not null } found) continue;
            (first, ground) = (session, found.Key);
            _output.WriteLine($"seed {seed}: {found.Value.Item.Rarity}");
        }
        Assert.NotNull(first);
        first.Handle(Hex("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + ground.ToString("X8") + "000000D2" + "000000C8"), 10);
        first.Handle(InstanceCombatPoe2Tests.Release, 10);
        first.Tick(13);
        var dropped = Assert.Single(first.MainInventory, e => IsWaystone(e.Item)).Item;
        Assert.DoesNotContain(ground, first.GroundItems.Keys);
        Assert.Equal(dropped.Rarity == ItemRarity.Normal, dropped.Identified);
        int tier = ItemWorldPoe2.Types.Values.First(t => t.Hash == dropped.TypeHash).WaystoneTier!.Value;

        // Crafted in the hub until it is rare, has six modifiers and one of the monsters' penetration.
        var hub = World(Hub, 7, first.SavedItems.Where(i => i.TypeHash == dropped.TypeHash));
        Item Waystone() => hub.MainInventory.First(e => e.Item.TypeHash == dropped.TypeHash).Item;
        double now = 1;
        void Use(string currency)
        {
            uint type = ItemWorldPoe2.Types[Cur + currency].Hash;
            hub = World(Hub, 7 + (int)now, [.. hub.SavedItems, new SavedItem(1, 11, 4, type, 1)]);
            var target = hub.MainInventory.First(e => e.Item.TypeHash == dropped.TypeHash);
            var orb = hub.MainInventory.First(e => e.Item.TypeHash == type);
            var sent = hub.Handle(Hex($"008F 00 {1:X8} {orb.Id:X8} {1:X8} {target.Id:X8}"), now += 1);
            Assert.NotEmpty(sent);
            Assert.DoesNotContain(hub.MainInventory, e => e.Item.TypeHash == type);
            var item = Waystone();
            _output.WriteLine($"{currency}: {item.Rarity} {string.Join(", ", item.Mods.Select(m => ItemWorldPoe2.Mods.ByHash(m.Hash)!.Id))}");
        }
        IEnumerable<(string Stat, int Value)> Stats() => Waystone().Mods.SelectMany(m => ItemWorldPoe2.Mods.ByHash(m.Hash)!.Stats.Zip(m.Values, (s, v) => (s.Id, v)));
        bool Penetrates() => Stats().Any(s => s.Stat == "map_monsters_penetrate_elemental_resistances_%");
        if (!Waystone().Identified) Use("CurrencyIdentification");
        if (Waystone().Rarity == ItemRarity.Normal) Use("CurrencyUpgradeToRare");
        if (Waystone().Rarity == ItemRarity.Magic) Use("CurrencyUpgradeMagicToRare");
        while (Waystone().Mods.Count < 6) Use("CurrencyAddModToRare");
        for (int i = 0; i < 400 && !Penetrates(); i++) Use("CurrencyRerollRare");
        Assert.True(Penetrates());
        Assert.Equal((ItemRarity.Rare, 6), (Waystone().Rarity, Waystone().Mods.Count));

        // What it promises, added up here from its modifiers' own stats.
        int Sum(string stat) => Stats().Where(s => s.Stat == stat).Sum(s => s.Value);
        int Percent(string stat) => (int)Math.Round((100.0 + Sum(stat)) * (100 + Sum(stat + "_final_from_map")) / 100 - 100, MidpointRounding.AwayFromZero);
        var (quantity, rarity, penetration) = (Percent("map_item_drop_quantity_+%"), Percent("map_item_drop_rarity_+%"), Sum("map_monsters_penetrate_elemental_resistances_%"));
        _output.WriteLine($"tier {tier}: quantity {quantity}, rarity {rarity}, penetration {penetration}");
        Assert.True(quantity > 0 || rarity > 0);

        // Run: it is gone, and its map is at its level.
        var node = Poe2Endgame.StateOf("Exile")!.Runnable.First();
        hub.Handle(Chat($"/atlas run {node.Id}"), now + 1);
        Assert.DoesNotContain(hub.MainInventory, e => e.Item.TypeHash == dropped.TypeHash);
        Assert.Equal(Blooming.Hash, hub.LeavingTo);
        var run = hub.EnteringMap!.Run;
        Assert.Equal((tier, 64 + tier), (run.Tier, run.AreaLevel));

        // In the map: the same kill as in one without modifiers, but for what the waystone says.
        var (with, without) = (Kill(3, run), Kill(3, Poe2Waystones.Run(tier, [])));
        Assert.Equal(64 + tier, with.LastDrop!.AreaLevel);
        Assert.Equal((penetration, 0), (with.MonsterModStat(0, "base_penetrate_elemental_resistances_%"), without.MonsterModStat(0, "base_penetrate_elemental_resistances_%")));
        Assert.Equal(Poe2Drops.ForMonster(64 + tier, MonsterRarity.Rare, varietyId: Zombie, areaQuantity: quantity, areaRarity: rarity, potency: run.MonsterPotency) with { WaystoneChance = run.WaystoneChance, AreaId = Blooming.Id }, with.LastDrop);
        Assert.Equal(Poe2Drops.ForMonster(64 + tier, MonsterRarity.Rare, varietyId: Zombie) with { AreaId = Blooming.Id }, without.LastDrop);
        Assert.NotEqual(without.LastDrop, with.LastDrop);
    }
}
