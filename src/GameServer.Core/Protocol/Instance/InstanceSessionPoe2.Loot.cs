using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Monster drops: items on the ground and their pickup into the main inventory (PORTING-POE2.md, wave 25).
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The interaction distance (cells) of a WorldItem target, 20 (0x14198e180: a target with the WorldItem
    /// component gets 0x14, 0x14198e1fb; WorldItem.ot's InteractionAction sets no interaction_distance_override, which would
    /// raise it, 0x14198e233-0x14198e255). 0.5.5's client picked items up from where it stood up to 17.9 cells away and
    /// stopped 19.4-19.9 cells short of farther ones (PORTING-POE2.md, "The player's from-cell"); 1.0 adds the player's own
    /// 4 (<see cref="Poe2ClientReach.InteractionMaximum"/>).</summary>
    public const int PickupReach = 20;

    /// <summary>The area's boss loot markers (<see cref="Poe2Bosses.LootPlaces"/>).</summary>
    public IReadOnlyList<Poe2Bosses.LootPlace> LootPlaces { get; init; } = [];

    /// <summary>How near the player gets to an item to take it.</summary>
    public static int ItemReach => Poe2ClientReach.InteractionMaximum(ItemObjectSize, PickupReach);

    /// <summary>WorldItem.ot's Positioned object_size.</summary>
    public const int ItemObjectSize = 1;

    /// <summary>The main inventory's Inventories row (12 × 5).</summary>
    public const byte MainInventoryRow = 0;

    /// <summary>The main hand's Inventories row (Weapon1, 2 × 4; row 1 is the body armour).</summary>
    public const byte Weapon1Row = 2;

    internal IReadOnlyDictionary<string, Poe2Items.ItemType> _itemTypes = new Dictionary<string, Poe2Items.ItemType>();
    internal Dictionary<uint, Poe2Items.ItemType> _itemTypesByHash = [];
    private readonly Dictionary<uint, WorldItemObjectPoe2> _groundItems = [];
    private uint _nextItemId;
    internal readonly Poe2Inventory _mainInventory = new(InstanceInventoriesPoe2.InventoryId(MainInventoryRow),
        InstanceInventoriesPoe2.PlayerDefaults[MainInventoryRow].Width, InstanceInventoriesPoe2.PlayerDefaults[MainInventoryRow].Height);

    // The pickup in progress: the player walks up to the item, then takes it.
    private sealed record PendingPickup(uint Item, GroundWay Way);

    private PendingPickup? _pickup;

    private readonly Poe2Inventory _weapon1 = new(InstanceInventoriesPoe2.InventoryId(Weapon1Row),
        InstanceInventoriesPoe2.PlayerDefaults[Weapon1Row].Width, InstanceInventoriesPoe2.PlayerDefaults[Weapon1Row].Height);

    /// <summary>The items lying in the area, by entity id.</summary>
    public IReadOnlyDictionary<uint, WorldItemObjectPoe2> GroundItems { get { lock (_lock) return new Dictionary<uint, WorldItemObjectPoe2>(_groundItems); } }

    /// <summary>The main inventory's items.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> MainInventory { get { lock (_lock) return [.. _mainInventory.Items]; } }

    /// <summary>The main hand's items.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> Weapon1 { get { lock (_lock) return [.. _weapon1.Items]; } }

    // The item types by hash, made once for each table (some 4,500 rows); a session has its own copy.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyDictionary<string, Poe2Items.ItemType>, Dictionary<uint, Poe2Items.ItemType>> TypesByHash = new();

    // The starting weapon goes to the main hand after the saved items (InitEquipment), unless the save has equipment of
    // its own.
    private void InitLoot(IReadOnlyDictionary<string, Poe2Items.ItemType>? itemTypes, Poe2Items.ItemType? weapon)
    {
        _itemTypes = itemTypes ?? _itemTypes;
        _itemTypesByHash = new(TypesByHash.GetValue(_itemTypes, all => all.Values.GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First())));
        // The starting weapon's type is known even without the item types (the Gateway always has it).
        if (weapon is not null) _itemTypesByHash.TryAdd(weapon.Hash, weapon);
        _nextItemId = ChestId(_chests.Length);
        _startingWeapon = weapon;
    }

    // A kill's drops round where the monster fell (DropCells), each a WorldItem object (S→C 0x2f7), rolled on the session's generator by
    // Poe2Drops (wave 67): the monster's level, its rarity's item quantity, rarity and higher-level gear (wave 49).
    // A boss's fall when its .ot says, late in its death clip (Lachlann's 5500 ms of 6666). Count Geonor's wolf form keeps
    // dropping at once: its 50 s (BaronCorruptWolfForm.ot; 4.5 s in maps) go with Sin's scene ("so Sin can fly away
    // first"), which is not served, and whether that scene drops the items sooner is not known.
    private IEnumerable<byte[]> DropLoot(int monster, double now, bool critical)
    {
        if (BossBeaten(monster) && _bosses[monster].Script.Flight is not null) return [];   // when he is gone: TakeFlight
        var context = LastDrop = DropContext(monster, now, critical);   // as the player is at the kill, also when the items come later
        if (context is null) return [];
        if (BossTable.Find(_monsters[monster].VarietyId) is not { DropDelayMs: > 0 } boss || boss.Id == Act1BossScripts.PutridWolf) return DropLootNow(monster, context, now);
        _dropsToCome[monster] = context;   // the session may end before (TakeGroundItems)
        Schedule(now + boss.DropDelayMs / 1000.0, t => _dropsToCome.Remove(monster) ? DropLootNow(monster, context, t) : []);
        return [];
    }

    /// <summary>What the last kill's drops were rolled for (the tests').</summary>
    public Poe2DropContext? LastDrop { get; private set; }

    // What the kill's drops are rolled for: the monster's, the player's (a minion's kill too: its master's; web, the community
    // wiki) and the waystone map's (wave 105) item quantity and rarity. Null: the monster drops nothing (monster_no_drops).
    private Poe2DropContext? DropContext(int monster, double now, bool critical)
    {
        var m = _monsters[monster];
        if (m.Rolled is { } mods && (mods[Poe2ItemFind.NoDrops] != 0 || mods[Poe2ItemFind.NoDropsOrExperience] != 0)) return null;
        var stats = CombatStatsLocked(now);
        // The Golden Charm's buff: base_item_found_rarity_+% while it is on, so the client's rules for that stat hold for it too.
        if (HasBuff(PlayerId, Poe2ItemFind.CharmBuff, now))
            stats = new(stats) { [Poe2ItemFind.BaseFound] = S(stats, Poe2ItemFind.BaseFound) + _charmResistance.GetValueOrDefault(Poe2ItemFind.CharmBuff) };
        var context = Poe2Drops.ForMonster(m.Level, m.Rolled?.Rarity ?? m.Object.Rarity, m.Rolled, Poe2ItemFind.PlayerQuantity(stats),
            Poe2ItemFind.PlayerRarity(stats, critical) + (_hitArrow == Arrows.Covetous && _hitArrowOn == (monster, now) && S(stats, Poe2ItemFind.CannotIncrease) == 0 && S(stats, Poe2ItemFind.BodyOnly) == 0 ? ArrowRarity : 0), m.VarietyId, MapRun?.ItemQuantity ?? 0, MapRun?.ItemRarity ?? 0, S(stats, Poe2ItemFind.GoldFromEnemies),
            MapRun?.MonsterPotency ?? 0, MapRun is null && BossKilledBefore(m.VarietyId));
        // On a map every waystone chance of it, and its boss's own waystone.
        context = context with { AreaId = _area?.Id, Effectiveness = MonsterEffectiveness(monster), ItemRarity = context.ItemRarity + SpiritRarity(monster) };
        if (MapRun is not { } map) return context;
        return context with
        {
            WaystoneChance = map.WaystoneChance,
            BossWaystone = MapBossRewards(monster) is { MapKeyChance: > 0 and var chance } ? (chance * (1 + map.WaystoneChance / 100.0), map.Tier) : default,
        };
    }

    // Whether the character has killed this boss before: its variety's own first-kill flag (MonsterVarieties Questflag) is set,
    // or without one a quest flag of its death. Its death sets them after the drops are worked out (BossAfterDamage). The
    // bosses without any are the maps' and a few of the campaign's: those keep their guarantee.
    private bool BossKilledBefore(string varietyId) =>
        BossTable.Find(varietyId)?.KillFlag is { } own ? _questFlags.Contains(own)
            : (ScriptFor(varietyId)?.KillFlags ?? []).Concat(Poe2LaterQuests.KillFlags(varietyId)).Any(_questFlags.Contains);

    private IEnumerable<byte[]> DropLootNow(int monster, Poe2DropContext context, double now)
    {
        var m = _monsters[monster];
        if (MapRun is null && Poe2NamedRares.KillFlags.TryGetValue(m.VarietyId, out var killed))
            foreach (var message in SetQuestFlags([killed])) yield return message;
        foreach (var message in PairDefeated(m.VarietyId)) yield return message;
        var drops = Poe2Drops.Roll(new Poe2DropTables(_itemTypes, _gemTable, _modTable, Uniques), context, _random).ToList();
        ModsKill(m, drops, now);
        // An Act 1 boss's quest item (wave 71), once: not while the character carries one or after using it.
        if (Poe2Drops.BossQuestItem(_itemTypes, m.VarietyId, HadQuestItem) is { } quest) drops.Add(quest);
        drops.AddRange(LaterBossQuestItems(m.VarietyId));   // wave 103: Act 2/3's
        drops.AddRange(CarriedQuestItems(monster));
        foreach (var message in AcolyteDefeated(m.VarietyId, drops)) yield return message;
        var rewards = GemRewards(m.VarietyId, context.ItemLevel);
        drops.AddRange(rewards.Select(r => r.Item));
        var essences = PrisonDrops(monster);
        drops.AddRange(essences.Select(e => e.Item));
        LogDrops(m.VarietyId, context.Rarity.ToString(), context.ItemLevel, drops);
        if (BossCoin(m.Rolled?.Rarity ?? m.Object.Rarity, m.Level) is { } coin) drops.Add(coin);
        if (drops.Count == 0) yield break;
        var at = MonsterCell(monster, now);
        bool boss = BossTable.Find(m.VarietyId) is not null;
        int turn = 0;
        if (boss) drops = InTurn(drops);
        if (boss)
            at = Poe2Bosses.LootCell(m.VarietyId, (m.Object.GridX, m.Object.GridY), at, LootPlaces, _walkable, ItemReach);
        var cells = DropCells(at, drops);
        foreach (var (drop, cell) in drops.Zip(cells))
        {
            var ground = new WorldItemObjectPoe2(cell.X, cell.Y, drop);
            uint id = _nextItemId++;
            _groundItems[id] = ground;
            if (rewards.FirstOrDefault(r => ReferenceEquals(r.Item, drop)).Flag is { } once) _gemRewards[id] = once;
            if (essences.FirstOrDefault(e => ReferenceEquals(e.Item, drop)).Flag is { } essence && !_questFlags.Contains(essence)) _gemRewards[id] = essence;
            foreach (var made in FallInTurn(id, ground, boss ? turn++ : 0, now)) yield return made;
            if (_itemTypesByHash.GetValueOrDefault(drop.TypeHash) is { } type)
                foreach (var message in QuestItemDropped(type.Id)) yield return message;
        }
    }

    // A click on a ground item (C→S 0x1a5 with the interaction 0x2000c266 and the item as the target): echoed at once, as
    // PoE1's server does, so that the client walks to it; the item is taken on arrival. The client walks only when the
    // item is farther than its interaction distance, and only up to it: so does the estimate.
    private IReadOnlyList<byte[]> BeginPickup(uint id, UseSkillPoe2 use, double now)
    {
        CancelAttack(now);
        EndObjectWalks(now);
        var ground = _groundItems[id];
        var from = Walk.Cell(now);
        _pickup = new(id, WayInto(from, (ground.GridX, ground.GridY),
            cell => InInteractionRange(cell, (ground.GridX, ground.GridY), ItemObjectSize, PickupReach), now));
        return [.. GroundItemSeen(id), StartPlayerAction(from.X, from.Y, ground.GridX, ground.GridY, use.SkillId, use.Flags, id)];
    }

    // A press during the walk to an item: the walk estimate goes where the approach has brought the player by now, so that
    // an action that replaces the pickup (CancelAttack) starts there. The pickup itself goes on: the press may be refused.
    private void AdvancePickup(double now)
    {
        if (_pickup is { } p) PlaceOn(p.Way, now);
    }

    // A move or another action drops the pickup, the walk estimate where the approach has brought the player by now.
    private void CancelPickup(double now)
    {
        if (_pickup is not { } p || now >= p.Way.Arrive) return;
        PlaceOn(p.Way, now);
        _pickup = null;
    }

    /// <summary>
    /// S→C 0x12b (1.0's wire 0x13d): the character has no room for an item. Only the route byte. 1.0's dispatcher
    /// (0x1424eb4d0, case 0x13d → 0x1424eced7) tells the listeners at instance +0x5f90, whose only one (0x1411e4f20) plays the
    /// character's audio event InvFull (CharacterAudioEvents row 14: "I've no more room.", "Cannae carry any more." ..., at
    /// most every 20 s). The client does not play it on its own: that is the event's only use in its code.
    /// </summary>
    public const ushort InventoryFullId = 0x12b;

    public static byte[] InventoryFull() => new LoginWriter().U16(InventoryFullId).U8(0).ToArray();

    // On arrival the item leaves the ground (S→C 0x2fa) for the main inventory (0xde); with no room it stays, and the
    // character says so. A gold
    // pile goes to the character's gold instead (0x2db; wave 29).
    private IEnumerable<byte[]> PickupTick(double now)
    {
        if (_pickup is not { } p) yield break;
        PlaceOn(p.Way, now);
        if (now < p.Way.Arrive) yield break;
        _pickup = null;
        if (!_groundItems.TryGetValue(p.Item, out var ground) || !Reached(p.Way, (ground.GridX, ground.GridY), ItemObjectSize, PickupReach)) yield break;
        var type = _itemTypesByHash.GetValueOrDefault(ground.Item.TypeHash);
        if (type?.Id == Poe2Items.GoldCoin)
        {
            AddGold(ground);
            foreach (var gone in GroundItemGone(p.Item)) yield return gone;
            yield return GoldMessage();
            ProgressChanged();
            yield break;
        }
        if (_mainInventory.Add(ground.Item, type?.Width ?? 1, type?.Height ?? 1, type?.MaxStack ?? 1) is not { } change)
        {
            yield return InventoryFull();
            if (FullBagFalls) foreach (var again in FallsAgain(p.Item, ground)) yield return again;
            yield break;
        }
        foreach (var gone in GroundItemGone(p.Item)) yield return gone;
        yield return change;
        foreach (var m in ItemTaken(p.Item, ground.Item)) yield return m;
    }

    // An item from the ground is in the inventory: saved with the flags that keep it from coming again.
    private IEnumerable<byte[]> ItemTaken(uint id, Item item)
    {
        using var together = SaveTogether();
        ItemsChanged();
        FirstWeaponTaken(id);
        ChestItemTaken(id);
        foreach (var m in GemRewardTaken(id)) yield return m;
        // A quest item picked up sets its held flag (QuestItems' TriggeredQuestFlag, wave 50), as a reward given does.
        foreach (var m in QuestItemHeld(item)) yield return m;
    }

    /// <summary>The unique items monster drops can give (wave 71; null: none). The unique tables set it.</summary>
    public Poe2UniquePool? Uniques { get; set; }

    // Whether the character has had a boss's quest item: it carries it (its held flag, or one in the main inventory or
    // on the ground here), or has used it (its used flag).
    private bool HadQuestItem(string typeId)
    {
        if (_quests.HadItem(typeId, _questFlags)) return true;
        if (!_itemTypes.TryGetValue(typeId, out var type)) return false;
        return _mainInventory.Items.Any(e => e.Item.TypeHash == type.Hash) || _groundItems.Values.Any(g => g.Item.TypeHash == type.Hash);
    }
}