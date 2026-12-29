using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// An opened strongbox (<see cref="Poe2Strongboxes"/>): its guards come pack by pack, and its items after the last of them.
/// <list type="bullet">
/// <item>The click sets the box's shared state <c>started</c> (Strongbox.ot: the lid opens a quarter, and it takes no further
/// click), the end the chest's opening (0x1e4) with <c>opened</c>.</item>
/// <item>The guards are made with the area and kept back (<see cref="Poe2Monster.StrongboxGuard"/>), so opening only wakes them.</item>
/// <item>The packs come one after another by the clock (<see cref="StrongboxTimer"/>): recorded on the official server, 28 Dec, 1.0.1, at three
/// boxes with twelve packs: the first 0.4 s after the box's effect, the next 0.8 to 1.3 s apart whatever was killed, the packs' middles
/// about 20 to 70 cells from the box (its 42 guards 12 to 78), the items 0.1 s apart from the last guard's death on.</item>
/// <item>Without it they wait for deaths, from a player of the official game. A first pack <see cref="FirstPackSeconds"/>
/// after the click (a public page names about two seconds: allthings.how/path-of-exile-2-strongboxes). Ours, the mildest reading:
/// the next once <see cref="NextPackAt"/> or fewer guards are left and one of the newest pack is dead (a pack of two would call the next at once), <see cref="GuardsFromPlayer"/> cells or more from the player, and only with the player alive and
/// within <see cref="StrongboxReach"/> cells of the box. The items come under the same condition, so that none are lost.</item>
/// <item>Its state is the area instance's: a box is opened once, guards killed stay dead, also after the player's death or on
/// another visit, and one left half way goes on where it was.</item>
/// <item>Currency on a closed one (C→S 0x92) changes its modifiers (<see cref="Poe2Strongboxes.Use"/>). A Cryptic Key opens it, and an
/// Omen of Secret Compartments counts at the click: either gives it one more opening, with the same guards and new items, once.
/// Ours: it closes <see cref="ClosesAgainAfter"/> seconds after the items, and what it is worth the second time.</item>
/// <item>A changed box is removed and created again under its id: how the client takes a change of modifiers on an object it has
/// was not found.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const double FirstPackSeconds = 2;
    public const int NextPackAt = 2, GuardsFromPlayer = 10, StrongboxReach = 80, GuardRing = 14, ClosesAgainAfter = 2;

    /// <summary>Env <c>Game_POE2_STRONGBOX_TIMER</c>, on unless "0": the packs, their places and the items as recorded (above).</summary>
    public static bool StrongboxTimer { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STRONGBOX_TIMER") != "0";
    public const double RecordedFirstPackSeconds = 0.4, PackGapSeconds = 0.8, PackGapMost = 1.3;
    public const int PackNearest = 20, PackFarthest = 70;

    /// <summary>What part of the kind's items a box gives up to <see cref="Poe2MonsterRarity.RecordedToLevel"/> (percent): three, two and one item with
    /// gold where the kinds say 5, 5 and 7 with 19, 0 and 38 % more (three boxes, levels 8 to 12, 28 Dec, 1.0.1). Above it nothing was
    /// recorded, and the kind's number holds.</summary>
    public const int RecordedItemShare = 34;

    /// <summary>The boxes opened on earlier visits.</summary>
    public IReadOnlyList<Poe2Strongboxes.State> StrongboxStates { get; init; } = [];

    /// <summary>Told each time a box's state changes.</summary>
    public Action<Poe2Strongboxes.State>? OnStrongbox { get; init; }

    private sealed class StrongboxRun
    {
        public required int Chest;
        public required Poe2Strongboxes.Placed Box;
        public required List<List<int>> Packs;   // the monsters of each pack
        public readonly HashSet<int> Killed = [];
        public readonly HashSet<int> Awake = [];
        public int Next;
        public double At;
        public bool Done;
    }

    private Dictionary<int, StrongboxRun>? _strongboxes;

    // The chests that have had their additional opening, and those it is still to come for.
    private readonly HashSet<int> _keyedBoxes = [], _openAgain = [];

    // The boxes' runs, with what earlier visits left: made once the monsters and chests are there.
    private Dictionary<int, StrongboxRun> StrongboxRuns()
    {
        if (_strongboxes is not null) return _strongboxes;
        _strongboxes = [];
        foreach (var state in StrongboxStates)
        {
            int chest = Array.FindIndex(_chests, c => c.Strongbox?.Number == state.Box);
            if (chest < 0) continue;
            if (state.Keyed) _keyedBoxes.Add(chest);
            if (state.Again) _openAgain.Add(chest);
            if (!state.Opened) continue;
            var run = RunOf(chest, state.Now ?? _chests[chest].Strongbox!, 0);
            run.Killed.UnionWith(state.Killed);
            run.Done = state.Done;
            _strongboxes[chest] = run;
        }
        return _strongboxes;
    }

    private StrongboxRun RunOf(int chest, Poe2Strongboxes.Placed box, double at)
    {
        var guards = Enumerable.Range(0, _monsters.Count).Where(k => _monsters[k].StrongboxGuard?.Box == box.Number)
            .GroupBy(k => _monsters[k].StrongboxGuard!.Value.Pack).Where(g => box.Calls(box.Drawn[g.Key])).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        return new() { Chest = chest, Box = box, Packs = guards, At = at };
    }

    /// <summary>The chest as it is created: as currency left it, and a box opened before is started, or opened when its items came
    /// out.</summary>
    internal static ChestObjectPoe2 WithStrongboxState(ChestObjectPoe2 chest, IReadOnlyList<Poe2Strongboxes.State> states) =>
        chest.Strongbox is not { } box || states.FirstOrDefault(s => s.Box == box.Number) is not { } state ? chest
        : (state.Now is { } now ? Poe2Strongboxes.Shown(chest, now) : chest) is var shown && !state.Opened ? shown : state.Done ? shown.Open() : shown.Start();

    private IEnumerable<byte[]> StartStrongbox(int i, double now)
    {
        if (_chests[i].Started || _chests[i].Opened || StrongboxRuns().ContainsKey(i)) yield break;
        // "The next Strongbox you click on will be reopenable": one that has had its additional opening leaves the omen (ours).
        if (!_keyedBoxes.Contains(i) && SpendOmen(Poe2Strongboxes.OmenOfSecretCompartments) is { } omen)
        {
            _keyedBoxes.Add(i);
            _openAgain.Add(i);
            ItemsChanged();
            yield return omen;
        }
        _strongboxes![i] = RunOf(i, _chests[i].Strongbox!, now + (StrongboxTimer ? RecordedFirstPackSeconds : FirstPackSeconds));
        _chests[i] = _chests[i].Start();
        SaveStrongbox(_strongboxes![i]);
        int machine = _chests[i].ComponentIndex("StateMachine");
        if (machine >= 0) yield return InstanceProgressionPoe2.ComponentUpdate(ChestId(i), (byte)machine, _chests[i].StateMachineData());
    }

    private void SaveStrongbox(StrongboxRun run) => OnStrongbox?.Invoke(new(run.Box.Number,
        [.. run.Killed.Order()], run.Done, true, _chests[run.Chest].Strongbox, _keyedBoxes.Contains(run.Chest), _openAgain.Contains(run.Chest)));

    private void SaveClosedStrongbox(int i) => OnStrongbox?.Invoke(new(_chests[i].Strongbox!.Number, [], false, false, _chests[i].Strongbox,
        _keyedBoxes.Contains(i), _openAgain.Contains(i)));

    // C→S 0x92: an item used on an object of the world. Only strongboxes take one here; a refusal spends nothing and leaves a line in
    // the log, as a use on an item.
    private IReadOnlyList<byte[]> UseItemOnObject(InstanceItemsPoe2.UseOnObject use, double now)
    {
        IReadOnlyList<byte[]> Refused(string why)
        {
            CurrencyLog?.Invoke($"use of item {use.ItemId} (inventory {use.InventoryId}) on object {use.ObjectId} refused: {why}");
            return [];
        }
        if (CraftingInventoryOf(use.InventoryId) is not { } from || from.Find(use.ItemId) is not { } used
            || _itemTypesByHash.GetValueOrDefault(used.Item.TypeHash) is not { } type) return Refused("the used item is not there");
        if (ChestIndex(use.ObjectId) is not int i || _chests[i].Strongbox is not { } box) return Refused("the target is not a strongbox");
        StrongboxRuns();
        if (_chests[i].Opened || _chests[i].Started) return Refused("the strongbox is open");
        if (type.Id == Poe2Strongboxes.CrypticKey)
        {
            if (_keyedBoxes.Contains(i)) return Refused("it may only be used once on a strongbox");
            if (from.Take(used.Id, 1) is not { } key) return [];
            _keyedBoxes.Add(i);
            _openAgain.Add(i);
            ItemsChanged();
            return [key, .. StartStrongbox(i, now)];
        }
        int minimum = CraftingData.Tiered.Count > 0 ? CraftingData.MinimumModLevel(type.Id) : Poe2Crafting.DefaultTiered.GetValueOrDefault(type.Id);
        if (Poe2Strongboxes.Use(StrongboxTable, box, type.Id, minimum, ChestLevel, _random, out string why) is not { } changed) return Refused($"{type.Name}: {why}");
        if (from.Take(used.Id, 1) is not { } spent) return [];
        _chests[i] = Poe2Strongboxes.Shown(_chests[i], changed);
        SaveClosedStrongbox(i);
        ItemsChanged();
        return [.. ChestCreatedAgain(i), spent];
    }

    /// <summary>The modifiers a strongbox may get from a currency; the Gateway's table.</summary>
    public Poe2Strongboxes.Table StrongboxTable { get; init; } = Poe2Strongboxes.Table.Empty;

    private byte[][] ChestCreatedAgain(int i) => [InstanceProtocolPoe2.RemoveObject(ChestId(i)),
        InstanceProtocolPoe2.CreateObject(ChestId(i), InstanceEntities.ObjectTypeHash(_chests[i].TypePath), _chests[i].Blob())];

    private int GuardNumber(int k) => _monsters[k].StrongboxGuard!.Value.Number;

    private IEnumerable<byte[]> StrongboxTick(double now)
    {
        if (StrongboxRuns().Count == 0) yield break;
        foreach (var run in _strongboxes!.Values.ToList())
        {
            if (run.Done) continue;
            int left = 0;
            bool changed = false;
            foreach (int k in run.Awake)
                if (MonsterDead(k)) changed |= run.Killed.Add(GuardNumber(k));
                else left++;
            if (changed) SaveStrongbox(run);
            bool allCame = run.Next >= run.Packs.Count;
            if (_playerLife <= 0 || now < run.At && !(StrongboxTimer && allCame) || !StrongboxTimer && (left > NextPackAt || run.Next > 0 && run.Next <= run.Packs.Count && run.Packs[run.Next - 1].All(k => !MonsterDead(k) && run.Awake.Contains(k)))) continue;
            var player = Walk.Cell(now);
            if (Distance(player, (run.Box.X, run.Box.Y)) > StrongboxReach) continue;
            while (run.Next < run.Packs.Count && run.Packs[run.Next].All(k => run.Killed.Contains(GuardNumber(k)))) run.Next++;
            if (run.Next < run.Packs.Count)
            {
                if (StrongboxTimer) run.At = now + PackGapSeconds + _random.NextDouble() * (PackGapMost - PackGapSeconds);
                foreach (var m in WakeGuards(run, run.Packs[run.Next++], player, now)) yield return m;
                continue;
            }
            if (left > 0) continue;
            run.Done = true;
            bool again = _openAgain.Remove(run.Chest);
            // Saved as closed before it shows so: nothing is lost when the player leaves in between.
            if (again) SaveClosedStrongbox(run.Chest); else SaveStrongbox(run);
            foreach (var m in FinishStrongbox(run, now)) yield return m;
            if (again) Schedule(now + ClosesAgainAfter, t => CloseStrongbox(run, t));
        }
    }

    // The box closed for its additional opening, its guards kept back again.
    private IEnumerable<byte[]> CloseStrongbox(StrongboxRun run, double now)
    {
        foreach (int k in run.Awake) yield return KeepBack(k, now);
        _strongboxes!.Remove(run.Chest);
        _chests[run.Chest] = _chests[run.Chest].Close();
        foreach (var m in ChestCreatedAgain(run.Chest)) yield return m;
    }

    // One pack at a place round the box, away from the player.
    private IEnumerable<byte[]> WakeGuards(StrongboxRun run, List<int> pack, (int X, int Y) player, double now)
    {
        (int X, int Y) box = (run.Box.X, run.Box.Y), centre = box;
        double from = _random.NextDouble() * Math.Tau, farthest = -1;
        // Only where the player has a straight way to: a guard behind a wall would keep the items back for good. Without such ground: the ring.
        if (StrongboxTimer)
            for (int n = 0; n < 40; n++)
            {
                double far = PackNearest + _random.NextDouble() * (PackFarthest - PackNearest), angle = _random.NextDouble() * Math.Tau;
                var at = (X: box.X + (int)Math.Round(Math.Cos(angle) * far), Y: box.Y + (int)Math.Round(Math.Sin(angle) * far));
                if (!WalkableCell(at.X, at.Y) || Distance(at, player) < GuardsFromPlayer || LineBlockedAt(player, at, _playerWalkable) is not null) continue;
                foreach (var m in WakeSpread(run, pack, at, now)) yield return m;
                yield break;
            }
        for (int n = 0; n < 12; n++)
        {
            double angle = from + n * Math.Tau / 12;
            var at = (X: box.X + (int)Math.Round(Math.Cos(angle) * GuardRing), Y: box.Y + (int)Math.Round(Math.Sin(angle) * GuardRing));
            if (!WalkableCell(at.X, at.Y)) continue;
            double far = Distance(at, player);
            if (far >= GuardsFromPlayer + 4) { centre = at; break; }
            if (far > farthest) (centre, farthest) = (at, far);
        }
        int member = 0;
        foreach (int k in pack)
        {
            if (run.Killed.Contains(GuardNumber(k))) continue;
            double angle = member * Math.Tau / Math.Max(1, pack.Count);
            var cell = (X: centre.X + (int)Math.Round(Math.Cos(angle) * 4), Y: centre.Y + (int)Math.Round(Math.Sin(angle) * 4));
            member++;
            cell = StandingCell(k, WalkableCell(cell.X, cell.Y) ? cell : centre, now);
            run.Awake.Add(k);
            foreach (var m in WakeDormant(k, cell, now)) yield return m;
        }
    }

    // The members round their pack's middle, as any pack's (Poe2MonsterPacks.SpreadRadius).
    private IEnumerable<byte[]> WakeSpread(StrongboxRun run, List<int> pack, (int X, int Y) centre, double now)
    {
        List<(int X, int Y)> stand = [];
        foreach (int k in pack)
        {
            if (run.Killed.Contains(GuardNumber(k))) continue;
            var cell = centre;
            for (int n = 0; n < 30; n++)
            {
                double far = _random.NextDouble() * Poe2MonsterPacks.SpreadRadius, angle = _random.NextDouble() * Math.Tau;
                var at = (X: centre.X + (int)Math.Round(Math.Cos(angle) * far), Y: centre.Y + (int)Math.Round(Math.Sin(angle) * far));
                if (!WalkableCell(at.X, at.Y) || LineBlockedAt(centre, at, _playerWalkable) is not null || stand.Any(o => Distance(o, at) < Poe2MonsterPacks.MembersApart)) continue;
                cell = at;
                break;
            }
            cell = StandingCell(k, cell, now);
            stand.Add(cell);
            run.Awake.Add(k);
            foreach (var m in WakeDormant(k, cell, now)) yield return m;
        }
    }

    /// <summary>What came out of strongboxes on this visit (the tests': guards' drops can lie among it).</summary>
    internal List<uint> StrongboxItems { get; } = [];

    private IEnumerable<byte[]> FinishStrongbox(StrongboxRun run, double now)
    {
        int i = run.Chest;
        var closed = _chests[i];
        _chests[i] = closed.Open();
        foreach (var m in ChestOpenedMessages(ChestId(i), closed, _chests[i], PlayerId)) yield return m;
        var drops = StrongboxDrops(run.Box);
        LogDrops(closed.TypePath, $"strongbox, {(MonsterRarity)run.Box.Rarity}", ChestLevel, drops);
        int turn = 0;
        foreach (var (drop, cell) in drops.Zip(DropCells((run.Box.X, run.Box.Y), drops)))
        {
            var ground = new WorldItemObjectPoe2(cell.X, cell.Y, drop);
            uint id = _nextItemId++;
            _groundItems[id] = ground;
            StrongboxItems.Add(id);
            foreach (var m in FallInTurn(id, ground, turn++, now)) yield return m;
        }
    }

    // The kind's number of items (inferred: Strongboxes column _2) with the box's own quantity, rarity and item level.
    private List<Item> StrongboxDrops(Poe2Strongboxes.Placed box)
    {
        var tables = new Poe2DropTables(_itemTypes, _gemTable, _modTable);
        var context = new Poe2DropContext(ChestLevel, (MonsterRarity)box.Rarity, Source: Poe2DropSource.Chest, ItemLevelBonus: box.ItemLevelBonus,
            ItemRarity: Poe2ItemFind.Together(1, box.ItemRarity, MapRun?.ItemRarity ?? 0));
        LastChestDrop = context;
        int count = Poe2Drops.Count(box.Kind.Items * (StrongboxTimer && ChestLevel <= Poe2MonsterRarity.RecordedToLevel ? RecordedItemShare : 100), box.ItemQuantity, _random);
        List<Item> drops = [.. Poe2Drops.RollOnly(tables, context, count, Poe2Strongboxes.OnlyOf(box.Kind), Poe2Strongboxes.GearOf(box.Kind), _random)];
        if (box.AdditionalRunes > 0) drops.AddRange(Poe2Drops.RollOnly(tables, context with { Rarity = MonsterRarity.Normal }, box.AdditionalRunes, Poe2Drops.Kind.Rune, null, _random));
        return box.DropsIdentified ? [.. drops.Select(d => d with { Identified = true })] : drops;
    }
}
