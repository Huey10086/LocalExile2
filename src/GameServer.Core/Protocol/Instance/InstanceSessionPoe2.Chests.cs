using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The area's chests and breakable containers (PORTING-POE2.md, wave 68; <see cref="ChestObjectPoe2"/>,
/// <see cref="Poe2Chests"/>). They are created after the other server objects (<see cref="ChestId"/>; dropped items come
/// after them).
/// <list type="bullet">
/// <item><b>A click</b> (C→S 0x1a5 with the interaction skill, or any skill that is no attack, and the chest as target)
/// is echoed (0x1c8) as an NPC's or an item's, the player walks into the interaction's
/// range (InstanceSessionPoe2.WalkUps.cs), and on arrival the chest opens.</item>
/// <item><b>An attack</b> on a breakable (an attack skill with the urn, boulder or figurine as target) is echoed the same
/// way and breaks it at the swing's contact; an attack at the ground (a slam) breaks every breakable within its area
/// when its hit lands. A click on a breakable opens it too. Chests that are no breakable ignore attacks, as the
/// client's own targeting (Chest.ot's Targetable) keeps them for the interaction.</item>
/// <item><b>The opening</b>: S→C 0x1e4 (<see cref="ChestObjectPoe2.OpenedMessage"/>) with the player as the opener: the
/// client sets the chest opened and plays its open clip (a figurine's shatter, a chest's lid) on the object it has. A
/// StateMachine (its <c>open</c> state at 1) and a Transitionable (2) follow as component updates (0x2f9), so the chest
/// matches the one an area entry creates opened. Then the drops land on the chest's cell (<see cref="RollChestDrops"/>).
/// The object is not created again: a creation with the opened bit shows the clip's end, with no animation (live
/// 2026-12-01, the figurines).</item>
/// <item>The opened chests (their order in the area's list) come from and go to the caller (<c>openedChests</c>,
/// <c>onChests</c>), the Gateway keeping them per area instance: they stay open for the instance, but for a quest chest whose
/// item was left behind.</item>
/// </list>
/// A strongbox's click wakes its guards instead (InstanceSessionPoe2.Strongboxes.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>A breakable's (urn, egg, boulder, basket, figurine) chance (percent) of one item, and of a gold pile:
    /// PoE2's mostly give nothing (ours; live 2026-11-29 the earlier Chests.dat-count rule gave far too much loot).</summary>
    public const int BreakableDropPercent = 10, BreakableGoldPercent = 5;

    /// <summary>A chest's gold chance (percent, one pile; ours).</summary>
    public const int ChestGoldPercent = 50;

    private ChestObjectPoe2[] _chests = [];
    private readonly HashSet<int> _openedChests = [];
    // Quest chests opened on an earlier entry and closed again for the item left behind: they stay in the caller's list,
    // so that their ordinary loot is not rolled again.
    private readonly HashSet<int> _reclosedChests = [];
    private Action<IReadOnlyList<int>>? _onChests;

    // The open or break in progress: the player walks up to the chest, which opens at At.
    private sealed record PendingChest(int Chest, GroundWay Way, bool Swing, double At);

    private PendingChest? _chestAction;

    /// <summary>The area's chests as the client has them.</summary>
    public IReadOnlyList<ChestObjectPoe2> Chests { get { lock (_lock) return [.. _chests]; } }

    /// <summary>The opened chests (positions in <see cref="Chests"/>), in order.</summary>
    public IReadOnlyList<int> OpenedChests { get { lock (_lock) return [.. _openedChests.Order()]; } }

    /// <summary>The entity id of the area's i-th chest (after the server objects; the chest keeps it when opened).</summary>
    public uint ChestId(int i) => ServerObjectId(_objects.Length) + (uint)i;

    private void InitChests(IReadOnlyList<ChestObjectPoe2>? chests, IEnumerable<int>? opened, Action<IReadOnlyList<int>>? onChests)
    {
        _onChests = onChests;
        _chests = [.. (chests ?? []).Where(c => ChestObjectPoe2.CanSerialize(c.Components))];
        foreach (int k in opened ?? [])
        {
            if (k < 0 || k >= _chests.Length || _chests[k].Strongbox is not null) continue;
            // A quest chest whose item the character has not had (one left on the ground is not kept, GivenAgain): closed
            // again, for the item alone.
            if (_chests[k].TakenFlag is { } taken ? !_questFlags.Contains(taken)
                : _chests[k].QuestDrop is { } quest && _quests.QuestItemOf(quest) is not null && !_quests.HadItem(quest, _questFlags))
            {
                _chests[k] = _chests[k] with { NoLoot = true };
                _reclosedChests.Add(k);
            }
            else if (_openedChests.Add(k)) _chests[k] = _chests[k].Open();
        }
    }

    // The chests' creations, after the server objects'.
    private IEnumerable<byte[]> ChestMessages() =>
        _chests.Select((c, i) => (c, i)).Where(p => p.c.Buried is null).Select(p => InstanceProtocolPoe2.CreateObject(ChestId(p.i), InstanceEntities.ObjectTypeHash(p.c.TypePath), (_chests[p.i] = CampCleared(p.c) ? p.c.Unlock() : WithStrongboxState(p.c, StrongboxStates)).Blob()));

    // Whether a camp's locked chest (Poe2SupplyCamps) has none of the camp's monsters left.
    private bool CampCleared(ChestObjectPoe2 chest) =>
        chest.Locked && !Enumerable.Range(0, _monsters.Count).Any(k => _monsters[k].Camp == chest.Camp && !MonsterBeaten(k));

    private IEnumerable<byte[]> UnlockCampChests()
    {
        for (int i = 0; i < _chests.Length; i++)
        {
            if (!CampCleared(_chests[i])) continue;
            _chests[i] = _chests[i].Unlock();
            yield return InstanceProgressionPoe2.ComponentUpdate(ChestId(i), (byte)_chests[i].ComponentIndex("StateMachine"), _chests[i].StateMachineData());
        }
    }

    private int? ChestIndex(uint objectId)
    {
        long i = (long)objectId - ChestId(0);
        return i >= 0 && i < _chests.Length ? (int)i : null;
    }

    // C→S 0x1a5 on a closed chest: an attack on a breakable breaks it at the swing's contact, anything else walks up
    // and opens it. Null when the target is no chest (the other handlers take it); empty for an opened chest.
    private IReadOnlyList<byte[]>? UseOnChest(UseSkillPoe2 use, double now)
    {
        if (use.TargetId is not uint id || ChestIndex(id) is not int i) return null;
        if (_chests[i].Opened || _chests[i].Started || _chests[i].Locked || StillBuried(_chests[i])) return [];
        if (_chests[i].TypePath == Poe2QuestObjects.RafeStash && !_questFlags.Contains(Poe2QuestObjects.NearRafeStash)) return [];
        if (TrialExpeditionsOn && IsChaosChest(i) && !CanApproachChaosChest(i, now)) return [];
        if (_chests[i].Breakable && GemUnusable(use.SkillId, now)) return [];
        CancelAttack(now);
        EndObjectWalks(now);
        _held = null;
        var chest = _chests[i];
        var from = Walk.Cell(now);
        (int X, int Y) target = (chest.GridX, chest.GridY);
        var attack = _player.Skills?.FirstOrDefault(s => s.Id == use.SkillId) is { } skill ? AttackPoe2.Of(skill) : null;
        bool swings = attack is not null && chest.Breakable;
        var way = WayInto(from, target, !swings ? cell => InInteractionRange(cell, target, chest.ObjectSize)
            : attack!.Projectile ? cell => Distance(cell, target) <= attack.Range + chest.ObjectSize
            : MeleeRangeOn(use.SkillId, attack, target, chest.ObjectSize), now);
        double arrive = way.Arrive, at = arrive;
        if (attack is not null && swings && way.Reaches)
        {
            // The swing, once the previous one has ended; a projectile then flies.
            double swing = Math.Max(arrive, _attackFreeAt), seconds = attack.AttackMs / 1000.0;
            at = swing + seconds * (attack.Projectile ? SpellReleasePoint : ContactPoint)
                 + (attack.Projectile ? Math.Min(Distance(way.Stop, target), attack.Range) / ProjectileCellsPerSecond : 0);
            _attackFreeAt = swing + seconds;
        }
        _chestAction = new(i, way, swings, at);
        return [StartPlayerAction(from.X, from.Y, chest.GridX, chest.GridY, use.SkillId, use.Flags, ChestId(i))];
    }

    // A move drops the open in progress before it lands, the walk estimate where the approach has brought the player.
    private void CancelChestAction(double now)
    {
        if (_chestAction is not { } p || now >= p.At) return;
        PlaceOn(p.Way, now);
        _chestAction = null;
    }

    private int? _guardedShell;
    private int[] _shellGuards = [];

    // Keep the room's spawn when the player can approach it. Offshore markers and markers across a
    // wall use distinct nearby standing cells. Do not gate the chest on an impossible spawn.
    private (int X, int Y)? ShellGuardCell(int k, double now, List<(int X, int Y)> taken)
    {
        var player = Walk.Cell(now);
        bool Clear((int X, int Y) at) => Distance(player, at) is >= GuardsFromPlayer and <= PackFarthest
            && WalkableCell(at.X, at.Y) && LineBlockedAt(player, at, _playerWalkable) is null
            && taken.All(t => Distance(t, at) >= Poe2MonsterPacks.MembersApart);
        var o = _monsters[k].Object;
        var source = (o.GridX, o.GridY);
        if (Clear(source) && StandingCell(k, source, now) is var spot && Clear(spot)) return spot;
        foreach (int radius in new[] { PackNearest, GuardRing, GuardsFromPlayer })
            for (int j = 0; j < 16; j++)
            {
                double angle = (j + taken.Count * 5) * Math.Tau / 16;
                var at = (player.X + (int)Math.Round(radius * Math.Cos(angle)), player.Y + (int)Math.Round(radius * Math.Sin(angle)));
                if (Clear(at) && StandingCell(k, at, now) is var cell && Clear(cell)) return cell;
            }
        return null;
    }

    private IEnumerable<byte[]> ChestTick(double now)
    {
        if (_guardedShell is int shell && _shellGuards.All(MonsterDead) && _playerLife > 0)
        {
            _guardedShell = null;
            foreach (var m in OpenChest(shell)) yield return m;
        }
        foreach (var m in UnlockCampChests()) yield return m;
        if (_chestAction is not { } p) yield break;
        PlaceOn(p.Way, now);
        if (now < p.At) yield break;
        _chestAction = null;
        var chest = _chests[p.Chest];
        if (p.Swing ? !p.Way.Reaches : !Reached(p.Way, (chest.GridX, chest.GridY), chest.ObjectSize)) yield break;
        if (chest.QuestDrop == Poe2QuestObjects.SirenPearl)
        {
            if (_guardedShell.HasValue || chest.Opened) yield break;
            var guards = new List<int>();
            var occupied = new List<(int X, int Y)>();
            for (int k = 0; k < _monsters.Count; k++)
            {
                if (!_monsters[k].SirenAmbusher || MonsterDead(k)) continue;
                if (_dormant[k])
                {
                    if (ShellGuardCell(k, now, occupied) is not { } at) continue;
                    occupied.Add(at);
                    foreach (var m in WakeDormant(k, at, now, emerge: false)) yield return m;
                }
                guards.Add(k);
            }
            if (guards.Count > 0)
            {
                _shellGuards = [.. guards];
                _guardedShell = p.Chest;
                yield break;
            }
        }
        foreach (var m in chest.Strongbox is null ? OpenChest(p.Chest) : StartStrongbox(p.Chest, now)) yield return m;
    }

    // The breakables within an area hit (a slam's, InstanceSessionPoe2.Slams.cs) break.
    private IEnumerable<byte[]> BreakChestsIn((int X, int Y) centre, double radius)
    {
        for (int i = 0; i < _chests.Length; i++)
        {
            var c = _chests[i];
            if (!c.Breakable || c.Opened || Distance((c.GridX, c.GridY), centre) > radius + c.ObjectSize) continue;
            foreach (var m in OpenChest(i)) yield return m;
        }
    }

    // Opens the i-th chest once: 0x1e4 with the player as the opener (the client plays the open clip), its StateMachine
    // and Transitionable as the opened chest's (0x2f9), the list to the caller, then its drops at its cell (0x2f7
    // WorldItems).
    private IEnumerable<byte[]> OpenChest(int i)
    {
        if (TrialExpeditionsOn && IsChaosChest(i))
        {
            foreach (var packet in OpenChaosChest(i)) yield return packet;
            yield break;
        }
        if (_chests[i].Opened || !_openedChests.Add(i)) yield break;
        var closed = _chests[i];
        var chest = _chests[i] = closed.Open();
        _onChests?.Invoke([.. _openedChests.Union(_reclosedChests).Order()]);
        foreach (var m in ChestOpenedMessages(ChestId(i), closed, chest, PlayerId)) yield return m;
        List<Item> drops = chest.NoLoot ? [] : [.. RollChestDrops(chest)];
        ModsDrops(drops, observationTime);
        // A quest chest's item (wave 102: the Lute Box's Lute), once, and the flags opening it sets.
        if (chest.QuestDrop is { } quest && (chest.TakenFlag is not null || !HadQuestItem(quest)) && _itemTypes.TryGetValue(quest, out var questType))
            drops.Add(_gemTable.FindHash(questType.Hash) is { } gem ? GemItem(gem, 1, questType.Components) : Poe2Items.Create(questType, 1));
        var rewards = GemRewards(chest.TypePath, ChestLevel);
        drops.AddRange(rewards.Select(r => r.Item));
        LogDrops(chest.TypePath, chest.Breakable ? "breakable" : $"chest, {(MonsterRarity)chest.Rarity}", ChestLevel, drops);
        // On the chest's cell and round it; for a chest set into a wall, where the player stands.
        var (dropX, dropY) = _walkable?.Invoke(chest.GridX, chest.GridY) == false && drops.Count > 0
            ? Walk.Cell(observationTime) : (chest.GridX, chest.GridY);
        drops = InTurn(drops);
        int turn = 0;
        foreach (var (drop, cell) in drops.Zip(DropCells((dropX, dropY), drops)))
        {
            var ground = new WorldItemObjectPoe2(cell.X, cell.Y, drop);
            uint id = _nextItemId++;
            _groundItems[id] = ground;
            if (chest.TakenFlag is { } taken) _chestItems[id] = taken;
            if (rewards.FirstOrDefault(r => ReferenceEquals(r.Item, drop)).Flag is { } once) _gemRewards[id] = once;
            foreach (var m in FallInTurn(id, ground, turn++, observationTime)) yield return m;
        }
        if (chest.QuestFlags.Count > 0) foreach (var m in SetQuestFlags(chest.QuestFlags)) yield return m;
    }

    // The items of chests with a TakenFlag on the ground, by object id.
    private readonly Dictionary<uint, string> _chestItems = [];

    // Saved with the item (ItemTaken), as FirstWeaponTaken.
    private void ChestItemTaken(uint item)
    {
        if (_chestItems.Remove(item, out var taken) && _questFlags.Add(taken)) QuestFlagsChanged();
    }

    /// <summary>The messages that open a chest the client has (<paramref name="closed"/> → <paramref name="opened"/>):
    /// 0x1e4 first, which plays the open clip only while the client's Chest is still closed, then the component updates
    /// (0x2f9) of the StateMachine and the Transitionable when the opening changes them.</summary>
    public static IEnumerable<byte[]> ChestOpenedMessages(uint chestId, ChestObjectPoe2 closed, ChestObjectPoe2 opened, uint openerId)
    {
        yield return ChestObjectPoe2.OpenedMessage(chestId, openerId);
        int machine = opened.ComponentIndex("StateMachine");
        if (machine >= 0 && !opened.States.SequenceEqual(closed.States))
            yield return InstanceProgressionPoe2.ComponentUpdate(chestId, (byte)machine, opened.StateMachineData());
        int transition = opened.ComponentIndex("Transitionable");
        if (transition >= 0 && opened.TransitionState != closed.TransitionState)
            yield return InstanceProgressionPoe2.ComponentUpdate(chestId, (byte)transition, [opened.TransitionState]);
    }

    /// <summary>The level a chest's drops roll at: the area's.</summary>
    private int ChestLevel => _area?.Level ?? (_monsters.Count > 0 ? _monsters[0].Level : 1);

    // A chest's items through the loot tables (Poe2Drops, waves 67/68), at the area level with the chest's rarity (a
    // magic chest guarantees a magic item, a rare one a rare item; 0.2.0g). The count is ours, PoE2-like: Chests.dat's
    // `_6` (urn 1, basket 4, chest 10, strongbox 10-20) read as an item count gave far too much loot (live 2026-11-29), so
    // it is not used for the count. A breakable: one item at BreakableDropPercent, gold at BreakableGoldPercent. A
    // normal chest 1-2 items, a magic one 2-3 (one magic), a rare one 2-4 (one rare); gold at ChestGoldPercent.
    public static int ChestItemCount(ChestObjectPoe2 chest, Random random) =>
        chest.Breakable ? (random.Next(100) < BreakableDropPercent ? 1 : 0)
        : chest.Rarity switch { 1 => random.Next(2, 4), 2 => random.Next(2, 5), _ => random.Next(1, 3) };

    /// <summary>What the last chest's drops were rolled for (the tests').</summary>
    public Poe2DropContext? LastChestDrop { get; private set; }

    private IEnumerable<Item> RollChestDrops(ChestObjectPoe2 chest)
    {
        var rarity = chest.Breakable ? MonsterRarity.Normal
            : chest.Rarity switch { 1 => MonsterRarity.Magic, 2 => MonsterRarity.Rare, _ => MonsterRarity.Normal };
        // The chest's own and the area's rarity, not the player's (web: the community wiki, "Rarity").
        var context = new Poe2DropContext(ChestLevel, rarity, Source: Poe2DropSource.Chest,
            ItemRarity: Poe2ItemFind.Together(1, chest.ItemRarity, MapRun?.ItemRarity ?? 0));
        LastChestDrop = context;
        int count = ChestItemCount(chest, _random);
        return Poe2Drops.RollItems(new Poe2DropTables(_itemTypes, _gemTable, _modTable, Uniques), context, count,
            chest.Breakable ? BreakableGoldPercent : ChestGoldPercent, _random);
    }
}
