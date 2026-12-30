using System.Diagnostics.CodeAnalysis;
using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The character's passive skill tree (PORTING-POE2.md, wave 28): its allocated nodes, kept per character by
/// the Gateway, sent with 0x3a on entering and after every change, allocated and refunded from the tree screen; their
/// stats go into the player's (<see cref="Poe2CharacterStats"/>). A refund costs gold (0x2db), kept for the session.
/// Wave 101 adds, behind <see cref="SetUpPassiveRules"/>'s switches: the weapon set nodes, the client's point rules and
/// the tree's connections (<see cref="Poe2PassiveTree"/>), the ascendancy (its choice, its points and nodes), and the
/// passives' increased damage in the player's hits.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Passive points a level gives, from level 2 on (the client's points from the level are (level âˆ’ 1) Ã— this).</summary>
    public const int PointsPerLevel = 1;

    // node â†’ the chosen attribute node (0 for none).
    internal readonly SortedDictionary<ushort, ushort> _passives = [];
    // Wave 101: node â†’ its weapon set byte (1 or 2) for the nodes on a weapon set; the others are the main tree's.
    internal readonly Dictionary<ushort, byte> _passiveSets = [];
    internal byte _ascendancyClass;
    internal Poe2Passives _passiveNodes = Poe2Passives.Empty;
    internal Poe2PassiveTree _passiveTree = Poe2PassiveTree.Empty;
    private bool _passiveRules, _ascendancyOn, _passiveDamage;
    internal Action<IReadOnlyCollection<int>>? _onPassives;
    private ushort _questPassivePoints;
    internal uint _gold;
    // The passive stat keys last sent, so a stat that goes away (a refund, a weapon swap) is sent as 0.
    private readonly HashSet<uint> _sentPassiveKeys = [];

    /// <summary>Lines about the passive messages the server only reads (the Atlas and Genesis trees' requests, an
    /// ascendancy choice refused), for the Gateway's log.</summary>
    public Action<string>? PassiveLog { get; set; }

    /// <summary>The allocations as the character record keeps them (<see cref="Poe2Passives.Encode"/>), with the wave 101
    /// records (<see cref="Poe2Passives.EncodeWeaponSet"/>, <see cref="Poe2Passives.EncodeAscendancy"/>).</summary>
    public IReadOnlyCollection<int> Passives { get { lock (_lock) return SavedPassives(); } }

    internal List<int> SavedPassives() =>
    [
        .. _passives.Select(p => Poe2Passives.Encode(p.Key, p.Value)),
        .. _passiveSets.Select(s => Poe2Passives.EncodeWeaponSet(s.Key, s.Value)),
        .. _ascendancyClass != 0 ? new[] { Poe2Passives.EncodeAscendancy(_ascendancyClass) } : [],
    ];

    /// <summary>Points the character may still allocate: (level âˆ’ 1) Ã— <see cref="PointsPerLevel"/>, the quest points
    /// (<see cref="QuestPassivePoints"/>) and the allocated nodes' SkillPointsGranted, less the points spent: the sum
    /// the client shows (0x141eaf940, PORTING-POE2.md waves 28 and 101).</summary>
    public int PassivePointsLeft { get { lock (_lock) return PointsLeft(Allocations()).Passive; } }

    /// <summary>The weapon set points left (wave 101 rules): the quest weapon set points and the nodes'
    /// WeaponPointsGranted, less the larger set's node count (0x141eaf9d0).</summary>
    public int WeaponSetPointsLeft { get { lock (_lock) return PointsLeft(Allocations()).WeaponSet; } }

    /// <summary>The ascendancy points left (wave 101): the trials' (<see cref="AscendancyPoints"/>) less the ascendancy
    /// nodes that cost one.</summary>
    public int AscendancyPointsLeft { get { lock (_lock) return AscendancyPointsTotal() - _passiveTree.Spend(Allocations()).Ascendancy; } }

    /// <summary>The ascendancy points the character's quest flags grant (AscendancyPoints1..4, 2 each).</summary>
    public int AscendancyPoints { get { lock (_lock) return AscendancyPointsTotal(); } }

    /// <summary>The character's ascendancy (its ClassNo, 0 for none).</summary>
    public byte AscendancyClass { get { lock (_lock) return _ascendancyClass; } }

    /// <summary>The weapon set byte of each allocated weapon set node.</summary>
    public IReadOnlyDictionary<ushort, byte> PassiveWeaponSets { get { lock (_lock) return new Dictionary<ushort, byte>(_passiveSets); } }

    /// <summary>The character's gold, as the client shows it.</summary>
    public uint Gold { get { lock (_lock) return _gold; } }

    /// <summary>The gold a refund of one node of the main tree costs at the current level (<see cref="RefundCostOf"/>).</summary>
    public int RefundCost { get { lock (_lock) return _passiveNodes.RefundCost(_level); } }

    /// <summary>The quest passive points sent in 0x3a (+0xa8): those of the character's quest flags
    /// (<see cref="Poe2Quests.PassivePoints"/>, QuestStaticRewards) plus the Gateway's extra points
    /// (Game_POE2_PASSIVE_POINTS).</summary>
    public int QuestPassivePoints { get { lock (_lock) return QuestPoints(); } }

    /// <summary>The weapon set passive points sent in 0x3a (+0xac, both sets), from the character's quest flags.</summary>
    public int WeaponSetPassivePoints { get { lock (_lock) return WeaponSetPoints(); } }

    /// <summary>
    /// Wave 101's switches, all off by default: <paramref name="rules"/> (Game_POE2_PASSIVE_RULES) keeps each node's
    /// weapon set (0x3c's byte 5, echoed in 0x3a), counts the points as the client does (weapon set nodes share their
    /// points, ascendancy nodes cost ascendancy points) and refuses an allocation or refund that leaves a node unconnected;
    /// <paramref name="ascendancy"/> (Game_POE2_ASCENDANCY) takes the ascendancy choice (0x40, 0x41, or /ascendancy), sends the
    /// ascendancy in 0x3a's class byte with its points and allocates its nodes, by the same rules: it turns them on too;
    /// <paramref name="damage"/>
    /// (Game_POE2_PASSIVE_DAMAGE) adds the passives' increased damage to the player's hits; <paramref name="dropGone"/> gives
    /// back the nodes of a loaded save that the tree no longer has (<see cref="DropGoneNodes"/>).
    /// </summary>
    public void SetUpPassiveRules(Poe2PassiveTree? tree, bool rules, bool ascendancy = false, bool damage = false, bool dropGone = false)
    {
        lock (_lock)
        {
            var before = CurrentSheet();
            (_passiveTree, _passiveRules, _ascendancyOn, _passiveDamage) = (tree ?? Poe2PassiveTree.Empty, rules || ascendancy, ascendancy, damage);
            bool dropped = dropGone && DropGoneNodes();
            if (dropped || _passives.Keys.Any(n => _passiveTree.EffectOf(n, _player.ClassRow, _ascendancyClass) != n)
                || _passiveNodes.SmallEffect(ActiveAllocations()) != 0 || _treeJewels.Items.Count > 0 || _coins.Items.Count > 0) EnterWithOverrides(before);
            EnterWithGrantedGems();
        }
    }

    // A save from another build may hold nodes this build's tree does not have (18849, Shaper of Winter, is gone in 1.0.1). The
    // client drops them with all that is then unconnected or locked ("Removing N invalid/unconnected passive skills"), so they go
    // here too: for no gold, their points free again. Jewels and coins stay in their cells, and the supports of a granted skill go
    // back as after a refund. Only a tree with such a node is looked at: a save that is merely odd stays as it is.
    private bool DropGoneNodes()
    {
        if (!_passiveRules || _passiveTree.Count == 0) return false;
        var gone = _passives.Keys.Where(n => _passiveTree.Find(n) is null).ToList();
        if (gone.Count == 0) return false;
        int weaponSet = Math.Min(0, PointsLeft(Allocations()).WeaponSet);
        var dropped = new List<ushort>();
        while (gone.Count > 0)
        {
            foreach (ushort node in gone) { _passives.Remove(node); _passiveSets.Remove(node); }
            dropped.AddRange(gone);
            var left = Allocations();
            gone = [.. Unconnected(left).Union(LockedNodes(left, _passives.Values)).Where(_passives.ContainsKey)];
            // Weapon set points that went with a node: nothing covers them, so the set
            // nodes are given back.
            if (gone.Count == 0 && PointsLeft(left).WeaponSet < weaponSet) gone = [.. _passiveSets.Keys.Where(_passives.ContainsKey)];
        }
        PassiveLog?.Invoke($"not in this build's tree or hanging on such a node, given back: {string.Join(", ", dropped)}");
        SavePassives();
        return true;
    }

    // The player was made before the tree was known: an Abyssal Lich's or a class's overrides go into the stats and the full pools it
    // enters with.
    private void EnterWithOverrides(Poe2CharacterStats.Sheet before)
    {
        ForgetCombatStats();
        var sheet = CurrentSheet();
        var replaced = before.Stats.Concat(sheet.Stats).Select(s => s.Key).ToHashSet();
        _player = _player with
        {
            Stats = [.. (_player.Stats ?? []).Where(s => !replaced.Contains(s.Key)), .. sheet.Stats],
            Life = (uint)Math.Max(1, sheet.MaximumLife), Mana = (uint)Math.Max(0, sheet.MaximumMana), EnergyShield = (uint)sheet.MaximumEnergyShield,
        };
        (_maximumLife, _maximumMana, _maximumEnergyShield) = (Math.Max(1, sheet.MaximumLife), Math.Max(0, sheet.MaximumMana), sheet.MaximumEnergyShield);
        (_playerLife, _playerMana, _playerEnergyShield) = (LifeKept(), _maximumMana, _maximumEnergyShield);
        _playerWard = _maximumWard = sheet.MaximumWard;
        _playerDivinity = _maximumDivinity = sheet.MaximumDivinity;
    }

    private int WeaponSetPoints() => Math.Min(ushort.MaxValue, _quests.PassivePoints(_questFlags).WeaponSetPoints);

    private int QuestPoints() => Math.Min(ushort.MaxValue, _questPassivePoints + _quests.PassivePoints(_questFlags).Points);

    internal int AscendancyPointsTotal() => Math.Min(ushort.MaxValue, _passiveTree.AscendancyPoints(_questFlags));

    private int AscendancyPointsOf(IEnumerable<string> flags) => _ascendancyOn ? _passiveTree.AscendancyPoints(flags) : 0;

    // A node's SkillPointsGranted (passives.json "points") is counted by the client too (+0x2d0).
    private int GrantedPoints(IEnumerable<ushort> nodes) => nodes.Sum(n => _passiveNodes.Find(n)?.Points ?? 0);

    // node â†’ weapon set byte (0: the main tree), as the client keeps its +0x1a8 list.
    internal Dictionary<ushort, byte> Allocations() => _passives.Keys.ToDictionary(n => n, n => _passiveSets.GetValueOrDefault(n));

    internal int PointsLeft() => PointsLeft(Allocations()).Passive;

    // The passive and weapon set points these allocations leave, below 0 when they spend too many.
    internal (int Passive, int WeaponSet) PointsLeft(IReadOnlyDictionary<ushort, byte> allocations)
    {
        var spent = _passiveTree.Spend(allocations);
        return ((_level - 1) * PointsPerLevel + QuestPoints() + GrantedPoints(allocations.Keys) - (_passiveRules ? spent.Passive : allocations.Count),
            WeaponSetPoints() + spent.GrantedWeaponSet - spent.WeaponSet);
    }

    private void InitPassives(IEnumerable<int>? passives, ushort questPoints, Poe2Passives? nodes, Action<IReadOnlyCollection<int>>? onPassives, uint gold)
    {
        var (saved, sets, ascendancy) = Poe2Passives.Split(passives);
        foreach (var (node, choice) in saved) _passives[node] = choice;
        foreach (var (node, set) in sets) _passiveSets[node] = set;
        _ascendancyClass = ascendancy;
        (_questPassivePoints, _passiveNodes, _onPassives, _gold) = (questPoints, nodes ?? Poe2Passives.Empty, onPassives, gold);
    }

    internal Poe2Classes.Row ClassRow => Poe2Classes.Rows[Math.Min(_player.ClassRow, Poe2Classes.Rows.Count - 1)];

    /// <summary>The class's sheet at the current level with the allocated passives' stats.</summary>
    public Poe2CharacterStats.Sheet Sheet { get { lock (_lock) return CurrentSheet(); } }

    internal Poe2CharacterStats.Sheet CurrentSheet()
    {
        var sheet = CurrentBaseSheet();
        if (_sekhemas?.Relics is null) return sheet;
        return sheet with { MaximumLife = SekhemasMaximumLife(sheet.MaximumLife),
            MaximumEnergyShield = SekhemasMaximumShield(sheet.MaximumEnergyShield) };
    }

    // Keep the tick cache independent of changing room modifiers.
    private Poe2CharacterStats.Sheet CurrentBaseSheet()
    {
        if (!_keepSheet) return WithEvasionSpeed(MakeSheet());
        var of = (_level, _weaponSet, _questFlags.Count, _passives.Count, _flasks.Items.Count, _shieldMovementPercent, _tailwind, _bannerInside, _conditionalSpeed, _archonStats, _movementSlow, _shieldAfterPowerCharge);
        if (_sheet is not { } kept || _sheetOf != of || !WornAsKept()) {
            (_sheet, _sheetOf, _sheetWorn) = (kept = MakeSheet(), of, [.. WornItems()]);
            _sheet = kept = WithEvasionSpeed(kept);
        }
        return kept;
    }

    // One tick asks for the sheet more than ten times (each attack's records, each hit), and it is the same one unless what
    // it is made of changes: kept within Tick, DueTick and a skill's use only, and made again after ForgetCombatStats or with other parts.
    private Poe2CharacterStats.Sheet? _sheet;
    private (int, int, int, int, int, int, int, PlacedBanner?, Dictionary<string, int>, IReadOnlyList<(string, int)>, int, bool) _sheetOf;
    private Item?[] _sheetWorn = [];
    private bool _keepSheet;

    /// <summary>How many times the sheet was made: what a use or a tick costs hangs on it.</summary>
    internal int SheetsMade { get; private set; }

    private IEnumerable<Item?> WornItems() => ActiveRows.Select(row => Equipment[row].Items.FirstOrDefault()?.Item);

    // Whether the very same items are worn as when the sheet was kept: a changed item is another record.
    private bool WornAsKept()
    {
        int n = 0;
        foreach (var item in WornItems())
            if (n >= _sheetWorn.Length || !ReferenceEquals(item, _sheetWorn[n++])) return false;
        return n == _sheetWorn.Length;
    }

    private IReadOnlyList<byte[]> KeepingSheet(Func<IReadOnlyList<byte[]>> tick)
    {
        (_keepSheet, _sheet) = (true, null);
        try { return tick(); }
        finally { (_keepSheet, _sheet) = (false, null); }
    }

    // The same for a stretch of work that changes nothing the sheet is made of, inside a tick or outside one.
    private T WithOneSheet<T>(Func<T> make)
    {
        if (_keepSheet) return make();
        (_keepSheet, _sheet) = (true, null);
        try { return make(); }
        finally { (_keepSheet, _sheet) = (false, null); }
    }

    private Poe2CharacterStats.Sheet MakeSheet()
    {
        SheetsMade++;
        return NewSheet();
    }

    private static readonly string[] Attributes = ["strength", "dexterity", "intelligence", "all_attributes"];

    private Poe2CharacterStats.Sheet NewSheet() =>
        Poe2CharacterStats.For(ClassRow, _level, [.. PassiveModifiers(), .. _quests.RewardStats(_questFlags), .. EquipmentModifiers(), .. GemLevelModifiers(), .. CharmSlotModifier(),
            .. _extraMovementPercent + _shieldMovementPercent is var extra and not 0 ? new[] { ("base_movement_velocity_+%", 0u, extra) } : [],
            // The armour and evasion of it are Poe2ConditionalStats'.
            .. MainHand?.Wieldable == 16 && SheetStatBag().GetValueOrDefault("armour_evasion_energy_shield_+%_while_wielding_quarterstaff") is var held and not 0
                ? new[] { ("maximum_energy_shield_+%", 0u, held) } : [],
            .. Poe2PassiveStats.Enabled ? UniqueSheetStats(SheetStatBag()) : [],
            .. _shieldAfterPowerCharge && SheetStatBag().GetValueOrDefault(ShieldAfterPowerCharge) is var consumed and not 0
                ? new[] { ("maximum_energy_shield_+%", 0u, consumed) } : [],
            .. Poe2PassiveStats.Enabled && WornIncreases(SheetStatBag()).EnergyShield is var piece and not 0
                ? new[] { (Poe2CharacterStats.WornShieldIncrease, 0u, (int)Math.Round(piece * 100)) } : [], .. SheetGrants(SheetStatBag()),
            // The tests' extra stats: of them only the attributes belong here, the others are read from the stats of combat.
            .. BonusPlayerStats.Where(b => b.Key.StartsWith("additional_", StringComparison.Ordinal) && Attributes.Contains(b.Key[11..])).Select(b => (b.Key, 0u, b.Value))]) with
        {
            MovementSlowPercent = _movementSlow,
            SlowKeepsBase = _movementSlow != 0 && SheetStatBag().GetValueOrDefault("movement_speed_cannot_be_reduced_below_base") != 0,
        };

    // The Gateway's development walk speed (Poe2MoveSpeedPercent), in the sheet it built the player from.
    private readonly int _extraMovementPercent;

    // The allocated nodes' stats: a weapon set node's only while its set is the one in use (set byte = weapon set + 1).
    // The sheet, the combat stats (CombatRules.cs) and the charge and flask stats (ChargeSources.cs) all read them here.
    // An Abyssal Lich's nodes grant their overrides' stats (Poe2PassiveTree.EffectOf).
    private IEnumerable<(string Id, uint Key, int Value)> PassiveModifiers() => WithSupportColours(NodeModifiers()).Concat(BuiltUpModifiers());

    /// <summary>What the nodes grant, and all that it was made from: the allocations, the worn items and the jewels.</summary>
    private sealed record KeptNodes((byte, bool, long, long, long, object?) Of, object?[] Tables, KeyValuePair<ushort, ushort>[] Passives, KeyValuePair<ushort, byte>[] Sets,
        Item?[] Worn, List<(string Id, uint Key, int Value)> Made, bool Colours);

    // A few: a skill kept to the other weapon set asks for both within one use, and the check of the requirements (UnmetRows) for the items'
    // stats with and without those that are not met.
    private readonly List<KeptNodes> _nodesKept = [];
    private const int MostNodesKept = 8;
    /// <summary>How often the nodes' stats were put together (tests).</summary>
    internal int NodesMade { get; private set; }

    // Each sum of the player's stats asks for these hundreds of stats, some twenty times for one use of a skill. They are made again when
    // anything they are made from is another; what was compared is kept with them, so no change has to tell of itself.
    private KeptNodes NodeModifiers()
    {
        // First: it can ask for the stats itself. The body armour counts for some nodes also when its requirements are not met.
        Item?[] worn = [.. WornItems(), Equipment[Poe2Equipment.BodyArmourRow].Items.FirstOrDefault()?.Item];
        var jewels = TreeJewelEffects();
        (byte, bool, long, long, long, object?) of = (_weaponSet, Poe2PassiveStats.Enabled, _player.ClassRow, _ascendancyClass, _treeJewels.Revision, jewels);
        object?[] tables = [_passiveNodes, _passiveTree, CraftingData, Poe2Uniques.Current, Poe2UniqueJewels.Current];
        foreach (var kept in _nodesKept)
            if (kept.Of.Equals(of) && kept.Tables.AsSpan().SequenceEqual(tables, ReferenceEqualityComparer.Instance)
                && kept.Worn.AsSpan().SequenceEqual(worn, ReferenceEqualityComparer.Instance) && Same(kept.Passives, _passives) && Same(kept.Sets, _passiveSets))
            {
                if (KeptCheck.Now) KeptCheck.Same("nodes", kept.Made, MakeNodeModifiers(jewels));
                return kept;
            }
        NodesMade++;
        var made = MakeNodeModifiers(jewels);
        KeptNodes put = new(of, tables, [.. _passives], [.. _passiveSets], worn, made, made.Any(m => SupportColours.Any(c => m.Id == c.MaximumPerX || m.Id == c.IfHighest)));
        if (_nodesKept.Count == MostNodesKept) _nodesKept.RemoveAt(MostNodesKept - 1);
        _nodesKept.Insert(0, put);
        return put;
    }

    private List<(string Id, uint Key, int Value)> MakeNodeModifiers(Poe2Passives.JewelEffects? jewels) =>
        [.. WithBodyArmourGrants(_passiveNodes.Modifiers(ActiveAllocations().Concat(InstilledPassives().Select(p => Counted(p.Node, p.Choice))), _passiveTree, jewels))];

    private static bool Same<T>(KeyValuePair<ushort, T>[] kept, IReadOnlyCollection<KeyValuePair<ushort, T>> now) where T : struct, IEquatable<T>
    {
        if (kept.Length != now.Count) return false;
        int i = 0;
        foreach (var (node, value) in now)
            if (kept[i].Key != node || !kept[i++].Value.Equals(value)) return false;
        return true;
    }

    private IEnumerable<(ushort Node, ushort Choice)> ActiveAllocations() =>
        _passives.Where(p => !_passiveSets.TryGetValue(p.Key, out byte s) || s == _weaponSet + 1)
            .Select(p => Counted(p.Key, p.Value));

    // As the class and the ascendancy have the node, one that an item allocates too: the client's lookup (0x1422d7900 on 1.0.1) goes by the
    // node alone. That an item's node comes through it is inferred.
    private (ushort Node, ushort Choice) Counted(ushort node, ushort choice) => _passiveTree.Counting(node, choice, _player.ClassRow, _ascendancyClass);

    // The nodes the client would drop from these allocations though connected (Poe2PassiveTree.Locked).
    private IReadOnlySet<ushort> LockedNodes(IReadOnlyDictionary<ushort, byte> allocations, IEnumerable<ushort> choices) =>
        _passiveTree.Locked(allocations, [.. choices.Where(c => c != 0)], _questFlags);

    internal byte[] PassivesMessage() =>
        InstancePassivesPoe2.CharacterPassives((byte)Math.Clamp(_level, 1, 255),
            _ascendancyOn ? InstancePassivesPoe2.ClassByte(_player.ClassRow, _ascendancyClass) : _player.ClassRow,
            // The client's tree check expects the allocated list sorted (PORTING-POE2 wave 28); an unsorted or
            // insertion-ordered list makes it drop the nodes and log in with an empty tree.
            [.. _passives.Keys.Concat(RelicInUse().Select(r => r.Node)).Order()],
            _passives.Select(p => (p.Key, p.Value)).Concat(RelicInUse()), questPoints: (ushort)QuestPoints(),
            weaponSetPoints: (ushort)WeaponSetPoints(), ascendancyPoints: _ascendancyOn ? (ushort)AscendancyPointsTotal() : (ushort)0,
            weaponSets: _passiveRules ? _passiveSets : null,
            questFlags: _quests.FlagRows(_passiveTree.QuestFlags.Where(_questFlags.Contains)));

    internal byte[] GoldMessage() => InstancePassivesPoe2.Gold(_gold);

    // The player's stats again after a change of the tree: the maximums move with it (life and mana are not refilled;
    // the energy shield gains or loses the change of its maximum). With the wave 101 rules on, a passive stat no longer
    // there goes out as 0. With `changes` only the stats that differ from the last sheet go out: a condition that comes and
    // goes in a fight moves one or two of them.
    private IEnumerable<byte[]> PassiveStatsMessages(bool changes = false)
    {
        ForgetCombatStats();   // wave 104; first, or a sheet kept in this tick would be sent as it was before the change
        if (!changes && WrapGloves() is { } wrapped) yield return wrapped;
        var sheet = CurrentSheet();
        (_maximumLife, _maximumMana) = (sheet.MaximumLife, sheet.MaximumMana);
        _playerLife = Math.Min(_playerLife, LifeStaying());
        int manaKept = ManaKept();
        bool lessMana = _playerMana > manaKept;
        if (lessMana) _playerMana = manaKept;
        int shield = _playerEnergyShield;
        _playerEnergyShield = MovedPool(_playerEnergyShield, _maximumEnergyShield, sheet.MaximumEnergyShield, Math.Max(sheet.MaximumEnergyShield, _shieldOverflows ? _playerEnergyShield : 0), ref _shieldOwed);
        _maximumEnergyShield = sheet.MaximumEnergyShield;
        var ward = MoveWard(sheet).Concat(MoveDivinity(sheet)).ToList();
        var stats = sheet.Stats.ToList();
        var now = stats.Select(s => s.Key).ToHashSet();
        // A dodge flag that stayed would leave the client without its roll, so it goes without the rules too.
        stats.AddRange(_sentPassiveKeys.Where(k => !now.Contains(k) && (_passiveRules || DodgeFlags.Contains(k))).Select(k => (k, 0)));
        if (!stats.Any(s => s.Key == Poe2CharacterStats.MovementVelocityPermyriad) && MovementPermyriad != 0)
            stats.Add((Poe2CharacterStats.MovementVelocityPermyriad, 0));
        var before = _player.Stats ?? [];
        KeepSheetStats(sheet, stats.Select(s => s.Key).Where(k => !now.Contains(k)));
        _sentPassiveKeys.Clear();
        _sentPassiveKeys.UnionWith(now);
        foreach (var m in changes ? SheetChanges(before, stats) : SheetUpdate(stats)) yield return m;
        if (lessMana) yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
        if (_playerEnergyShield != shield)
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        foreach (var m in ward) yield return m;
        foreach (var m in SprintStatsAgain()) yield return m;
        // The Spirit pool with the tree (Embrace the Night has none): the active skills are fitted to it on the next frame.
        if (_spiritBefore is { } spirit && (spirit != SpiritMaximumUnlocked() || BonusSpirit != 0))
        {
            foreach (var m in SpiritMessages()) yield return m;
            _nextPersistentCheck = 0;
        }
        _spiritBefore = null;
    }

    private int? _spiritBefore;   // the Spirit pool before a change of the tree, null while none is under way

    // The sheet's keys before a change, the first time (the entering stats went out with the player object).
    private void NoteSheetKeys()
    {
        _spiritBefore = SpiritMaximumUnlocked();
        if (_sentPassiveKeys.Count == 0) _sentPassiveKeys.UnionWith(CurrentSheet().Stats.Select(s => s.Key));
    }

    private IReadOnlyList<byte[]> PassivesChanged()
    {
        SavePassives();
        if (measure is not null) MeasureLoadout();
        // The gem skills' records follow the passives' skill stats (InstanceSessionPoe2.PassiveStats.cs).
        // The third set goes with its passive: what lies in it stays there, and set I is held.
        return [PassivesMessage(), .. PassiveStatsMessages(), .. SyncGrantedGems(), .. PassiveSkillRecordsChanged(), .. _weaponSet >= WeaponSetCount ? SwapWeaponSet(0) : []];
    }

    // Câ†’S 0x3c: the client checks the node's connection itself; the server checks the points, keeps the node (with the
    // attribute chosen) and sends the tree again (the client undoes the click when the tree comes back without it).
    private IReadOnlyList<byte[]> AllocatePassive(InstancePassivesPoe2.Allocate allocate)
    {
        // A node the server has but the client asks for again (it dropped it as unconnected, live 2026-11-04) costs no
        // point: the allocation is sent back as it is, with the choice the client makes now.
        bool known = _passives.ContainsKey(allocate.Node);
        NoteSheetKeys();
        if (_passiveRules) return AllocateWithRules(allocate);
        if (!known && PointsLeft(Allocations()).Passive <= 0) return [PassivesMessage()];
        _passives[allocate.Node] = allocate.Choice;
        return PassivesChanged();
    }

    // Wave 101: a node of the tree with a choice it offers, on its weapon set, within the client's three pools, connected
    // as the client's check wants it.
    private IReadOnlyList<byte[]> AllocateWithRules(InstancePassivesPoe2.Allocate allocate)
    {
        var node = _passiveTree.Find(allocate.Node);
        if (InvalidAllocation(allocate, node) is { } invalid) return Refused($"node {allocate.Node}: {invalid}");
        bool ascendancyNode = node?.Ascendancy is not null;
        // Of the ascendancy nodes only the Weapon Masteries are on a weapon set (Poe2PassiveTree.Node.OnSet).
        byte set = ascendancyNode && !node!.OnSet ? (byte)0 : allocate.WeaponSet;
        if (ascendancyNode && (!_ascendancyOn || _passiveTree.NodesRow(_player.ClassRow, _ascendancyClass) != node!.Ascendancy))
            return Refused($"node {allocate.Node}: ascendancy {node!.Ascendancy} is not the character's");
        var before = _passiveTree.Spend(Allocations());
        var after = Allocations();
        after[allocate.Node] = set;
        var spent = _passiveTree.Spend(after);
        int passives = (_level - 1) * PointsPerLevel + QuestPoints() + GrantedPoints(after.Keys);
        // A pool already over (an old save) may stay so; a new node may only not raise what it overdraws.
        if (spent.Passive > passives && spent.Passive > before.Passive) return Refused($"node {allocate.Node}: no passive point left");
        if (spent.WeaponSet > WeaponSetPoints() + spent.GrantedWeaponSet && spent.WeaponSet > before.WeaponSet)
            return Refused($"node {allocate.Node}: no weapon set point left");
        if (spent.Ascendancy > AscendancyPointsTotal() && spent.Ascendancy > before.Ascendancy)
            return Refused($"node {allocate.Node}: no ascendancy point left");
        if (node is not null && Unconnected(after).Contains(allocate.Node))
            return Refused($"node {allocate.Node}{(set != 0 ? $" (weapon set {set})" : "")}: not connected");
        var choices = _passives.Where(p => p.Key != allocate.Node).Select(p => p.Value).Append(allocate.Choice);
        var locked = LockedNodes(after, choices);
        if (locked.Contains(allocate.Node)) return Refused($"node {allocate.Node}{(set != 0 ? $" (weapon set {set})" : "")}: {LockedWhy(node!, set)}");
        // Another choice for a node allocated already may not lock the nodes the old one opened.
        if (locked.Except(LockedNodes(Allocations(), _passives.Values)).FirstOrDefault() is var cut and not 0)
            return Refused($"node {allocate.Node}: would leave node {cut} locked");
        _passives[allocate.Node] = allocate.Choice;
        if (set != 0) _passiveSets[allocate.Node] = set; else _passiveSets.Remove(allocate.Node);
        return PassivesChanged();
    }

    private string LockedWhy(Poe2PassiveTree.Node node, byte set) =>
        node.Option && node.Adjacent.Any(a => _passiveTree.Find(a)?.MultipleChoice == true) ? "allocate the parent and choose just one branch"
        : node.QuestFlag is { } flag && !_questFlags.Contains(flag) ? $"needs the quest flag {flag}"
        : node.SetOnly && set == 0 ? "only on a weapon set"
        : node.SetOnly && node.UnlockedBy.Count == 0 ? "the weapon set has a mastery already"
        : $"needs {string.Join(", ", node.UnlockedBy)}";

    // What is wrong with an allocation before its points and connections count, or null: a weapon set there is not, a node
    // that is not in the graph or has no passive skill, or a choice the node does not offer. A node with choices (an
    // attribute node, some ascendancy notables) needs one of them, the client drops it without (0x141eb1120); any other
    // node takes none, a multiple choice node included: its options are nodes of their own. Without the tree only the set
    // is checked, without the passive skills or their choices (an older passives.json) no choice.
    private string? InvalidAllocation(InstancePassivesPoe2.Allocate allocate, Poe2PassiveTree.Node? node)
    {
        if (allocate.WeaponSet > WeaponSetCount) return $"no weapon set {allocate.WeaponSet}";
        if (_passiveTree.Count == 0) return null;
        if (node is null) return "not in the tree";
        if (_passiveNodes.Count == 0) return null;
        if (_passiveNodes.Find(allocate.Node) is not { } skill) return "no passive skill";
        // The client takes these on the main tree only (0x1422b46ab, build 27491293). An ascendancy node goes there anyway.
        if (allocate.WeaponSet != 0 && node.Ascendancy is null && (skill.Keystone || skill.JewelSocket || node.MultipleChoice || node.Option))
            return "a keystone, jewel socket or multiple choice node is not for a weapon set";
        if (!_passiveNodes.HasChoices) return null;
        bool offered = skill.Choices is { } choices
            ? choices.Contains(allocate.Choice) || (skill.Attribute
                && _passives.Keys.Any(n => _passiveNodes.Find(n)?.AttributeChoices?.Contains(allocate.Choice) == true))
            : allocate.Choice == 0;
        return offered ? null : $"{allocate.Choice} is not one of its choices";
    }

    private IReadOnlyList<byte[]> Refused(string why)
    {
        PassiveLog?.Invoke($"passive refused: {why}");
        return [PassivesMessage()];
    }

    // Câ†’S 0x3e: a refund costs gold (RefundCostOf; the client checks the same before it asks, 0x1422caf70);
    // short of gold, the tree and the gold go back unchanged and the client undoes the refund.
    private IReadOnlyList<byte[]> RefundPassive(ushort node) =>
        _passives.ContainsKey(node) ? RefundPassives([node]) : [PassivesMessage()];

    // Câ†’S 0x3f: every node at once, each at its price.
    private IReadOnlyList<byte[]> RefundAllPassives() =>
        _passives.Count == 0 ? [PassivesMessage()] : RefundPassives([.. _passives.Keys]);

    // GameConstants AscendancyRespecCost.
    private const int AscendancyRespecCost = 5;

    // The client's price of one refund (0x1422cb420, build 27491293): the level's gold; nothing for a node that is IsFree or
    // IsMultipleChoice, and AscendancyRespecCost times as much for one of an ascendancy.
    private long RefundCostOf(ushort node) => _passiveNodes.RefundCost(_level) * (_passiveTree.Find(node) switch
    {
        { Free: true } or { MultipleChoice: true } => 0L,
        { Ascendancy: not null } => AscendancyRespecCost,
        _ => 1,
    });

    private IReadOnlyList<byte[]> RefundPassives(IReadOnlyList<ushort> nodes)
    {
        if (KeptBy(nodes, _ascendancyClass) is { } why) return [.. Refused($"refund of {string.Join(", ", nodes)}: {why}"), GoldMessage()];
        long cost = nodes.Sum(RefundCostOf);
        if (cost > _gold) return [PassivesMessage(), GoldMessage()];
        NoteSheetKeys();
        using var together = SaveTogether();
        _gold -= (uint)cost;
        foreach (ushort node in nodes) { _passives.Remove(node); _passiveSets.Remove(node); }
        var reply = PassivesChanged();
        ProgressChanged();
        return [.. reply, GoldMessage()];
    }

    // Why these nodes may not go, with the ascendancy the character has afterwards, or null. What was wrong before (an old
    // save) may stay so, not get worse.
    private string? KeptBy(IReadOnlyCollection<ushort> nodes, byte ascendancy)
    {
        // "All jewels need to be removed before you can refund all passives" (ClientStrings SocketedJewels); one socket alone
        // the same, inferred.
        if (nodes.Any(HoldsJewel)) return "a jewel is in the socket";
        if (HoldsCoin(nodes)) return "a Prospero's Coin is in a slot it would shut";
        var left = _passives.Where(p => !nodes.Contains(p.Key)).ToList();
        if (!RoomForGrantedSupports(left)) return "no room in the inventory for the supports of its skill";
        var all = Allocations();
        var rest = left.ToDictionary(p => p.Key, p => all[p.Key]);
        // A node takes the points it grants with it. The client refuses a login tree that spends too many; that it
        // refuses this too is inferred.
        var (before, after) = (PointsLeft(all), PointsLeft(rest));
        if (after.Passive < Math.Min(0, before.Passive)) return $"would leave {-after.Passive} passive points too many spent";
        if (!_passiveRules) return null;
        if (after.WeaponSet < Math.Min(0, before.WeaponSet)) return $"would leave {-after.WeaponSet} weapon set points too many spent";
        // Wave 101: others may not be cut off or locked (the client's own check would drop them).
        if (Unconnected(rest, ascendancy: ascendancy).Except(Unconnected(all)).FirstOrDefault() is var cut and not 0) return $"would leave node {cut} unconnected";
        if (LockedNodes(rest, left.Select(p => p.Value)).Except(LockedNodes(all, _passives.Values)).FirstOrDefault() is var locked and not 0)
            return $"would leave node {locked} locked";
        return null;
    }

    // Wave 101: the Atlas and Genesis trees' requests (logged), the ascendancy choice (0x40, 0x41) and /ascendancy; null for any
    // other message.
    private IReadOnlyList<byte[]>? HandlePassiveExtras(ReadOnlySpan<byte> message)
    {
        if (InstancePassivesPoe2.ReadOtherTree(message) is { } other)
        {
            LogOtherTree(other);
            return [];
        }
        if (InstancePassivesPoe2.ReadFirstAscendancyChoice(message) is byte first) return AscendancyPicked(first, change: false);
        if (InstancePassivesPoe2.ReadAscendancyChoice(message) is byte row) return AscendancyPicked(row, change: true);
        if (InstanceShopPoe2.ReadChat(message) is { } text && text.Trim() is var line
            && (line.Equals("/ascendancy", StringComparison.OrdinalIgnoreCase) || line.StartsWith("/ascendancy ", StringComparison.OrdinalIgnoreCase)))
            return AscendancyCommand(line["/ascendancy".Length..].Trim());
        return null;
    }

    // The server keeps no Atlas or Genesis tree: the request is confirmed on the client and lost here. Its node is one of
    // another graph, so it must not reach the character's nodes, points or gold, whatever number it carries.
    private void LogOtherTree(InstancePassivesPoe2.OtherTreeRequest request)
    {
        string what = request.Action switch
        {
            InstancePassivesPoe2.OtherTreeAction.Allocate => $"allocate node {request.Node}",
            InstancePassivesPoe2.OtherTreeAction.Refund => $"refund node {request.Node}",
            _ => "refund all",
        };
        PassiveLog?.Invoke($"{request.Tree} tree: {what} (not kept)"
            + (request.Resolved ? "" : $", option {request.Option} unresolved"));
    }

    // /ascendancy [name | 1-3]: a test aid for the choice the trials' altar would offer (its window is never opened).
    // It asks for no trial, no permission and no gold, sets no quest flag, and says so.
    private IReadOnlyList<byte[]> AscendancyCommand(string argument)
    {
        if (!_ascendancyOn) return [InstanceShopPoe2.ChatLine("Ascendancies are off on this server (start the Gateway with Game_POE2_ASCENDANCY=1).")];
        var own = _passiveTree.Ascendancies.Where(a => a.Character == _player.ClassRow && !a.Disabled && a.Base is null).ToList();
        if (argument.Length == 0)
            return [InstanceShopPoe2.ChatLine($"Ascendancy: {(_passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass)?.Name ?? "none")}; "
                + $"{AscendancyPointsTotal()} points. /ascendancy <{string.Join(" | ", own.Select(a => a.Name))}>")];
        if (TrialsEnabled)
            return [InstanceShopPoe2.ChatLine("Use the Altar of Ascendancy or the paid change window.")];
        var pick = own.FirstOrDefault(a => a.Name.Equals(argument, StringComparison.OrdinalIgnoreCase) || a.Id.Equals(argument, StringComparison.OrdinalIgnoreCase)
            || (int.TryParse(argument, out int n) && a.ClassNo == n));
        string? kept = pick is null ? null : AscendancyKeptBy(pick);
        return [.. ChooseAscendancy(pick, $"/ascendancy {argument}"), InstanceShopPoe2.ChatLine(kept is not null ? $"Ascendancy unchanged: {kept}." : pick is null
            ? $"Ascendancy: no '{argument}' for this class ({string.Join(", ", own.Select(a => a.Name))})."
            : $"Ascendancy: {_passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass)?.Name ?? "none"} (test command: trial and gold not checked).")];
    }

    // The choice of the ascendancy window, which has to be earned (after upstream 61b1fd036 and 09569e501): the first by a
    // trial; a change by the flags its NPC options need and by the gold the window shows, the refund of the ascendancy's nodes.
    // The window sends 0x41 for a change only; without an ascendancy it is taken as the first choice, but a 0x40 replaces one
    // only for a variant of it (a Lich's Abyssal Lich). That such a one asks for the same flags is ours: no unlock is in the data.
    private IReadOnlyList<byte[]> AscendancyPicked(byte row, bool change)
    {
        if (!TrialsEnabled) return AscendancyPickedCore(row, change);
        lock (_lock)
        {
            bool pending = TrialRoutesOn && _trialChoicePending && NeedsTrialClass;
            var response = SaveTrial(() => AscendancyPickedCore(row, change));
            if (!pending || NeedsTrialClass) return response;
            _trialChoicePending = false;
            return TrialChallengesOn
                ? [.. response, InstanceShopPoe2.ChatLine("Class confirmed. Touch the altar again to collect two points.")]
                : response;
        }
    }

    private IReadOnlyList<byte[]> AscendancyPickedCore(byte row, bool change)
    {
        string what = $"row {row}";
        var pick = _passiveTree.AscendancyAt(row);
        if (!CanBecome(pick)) return ChooseAscendancy(pick, what);
        bool earned = _passiveTree.EarnedAscendancy(_questFlags);
        if (NeedsFirstDevice && NeedsTrialClass)
        {
            if (change || !FirstDeviceReady || pick.Base is not null ||
                _ascendancyClass != 0 && ClassNoOf(pick) != _ascendancyClass) return [PassivesMessage()];
            if (_ascendancyClass != 0)
            {
                _trialChoicePending = false;
                return [PassivesMessage(), .. SetQuestFlags([HaveAscendancyFlag])];
            }
        }
        // One from /ascendancy, or from before the flag was set, is earned by a trial too.
        if (ClassNoOf(pick) == _ascendancyClass) return [PassivesMessage(), .. earned ? SetQuestFlags([HaveAscendancyFlag]) : []];
        bool first = _ascendancyClass == 0;
        bool variant = !first && pick.Base is { } of && of == _passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass)?.Row;
        long cost = first || pick.Base is not null ? 0 : AscendancyNodes().Sum(RefundCostOf);
        string? why = pick.Base is not null && !variant ? "no trial gives it"
            : first ? (earned ? null : "no trial done")
            : !change && !variant ? "the character has one"
            : !_questFlags.Contains(HaveAscendancyFlag) ? $"no change without {HaveAscendancyFlag}"
            : !_questFlags.Contains(Poe2PassiveTree.CanRespecFlag) ? $"no change without {Poe2PassiveTree.CanRespecFlag}"
            : null;
        why ??= AscendancyKeptBy(pick) ?? (cost > _gold ? $"the change costs {cost} gold" : null);
        if (why is not null)
        {
            PassiveLog?.Invoke($"ascendancy choice {what} refused: {why}");
            return [PassivesMessage(), GoldMessage()];
        }
        using var together = SaveTogether();   // the class and its flag; a change's class, lost nodes and price
        _gold -= (uint)cost;
        var sent = ChooseAscendancy(pick, what).ToList();
        if (first) sent.AddRange(SetQuestFlags([HaveAscendancyFlag]));   // ends "choose an ascendancy" (QuestStates 214 / 215)
        else ProgressChanged();
        return [.. sent, GoldMessage()];
    }

    private bool CanBecome([NotNullWhen(true)] Poe2PassiveTree.Ascendancy? pick) =>
        _ascendancyOn && pick is { Disabled: false } && pick.Character == _player.ClassRow &&
        !pick.Name.Contains("DNT-UNUSED", StringComparison.Ordinal);

    // The character becomes the ascendancy: one of its class's, enabled. Another one before it loses its nodes (PoE2
    // refunds them when the ascendancy changes, the CanRespecAscendancy / ChangedAscendancy flags); the tree goes again. While
    // something hangs on them (KeptBy) the change is refused, which is ours: what the game does then is not known.
    private IReadOnlyList<byte[]> ChooseAscendancy(Poe2PassiveTree.Ascendancy? pick, string what)
    {
        if (!_ascendancyOn) { PassiveLog?.Invoke($"ascendancy choice {what} ignored (Game_POE2_ASCENDANCY off)"); return []; }
        if (!CanBecome(pick))
        {
            PassiveLog?.Invoke($"ascendancy choice {what} refused: not one of the class's");
            return [PassivesMessage()];
        }
        if (AscendancyKeptBy(pick) is { } kept)
        {
            PassiveLog?.Invoke($"ascendancy choice {what} refused: {kept}");
            return [PassivesMessage()];
        }
        byte classNo = ClassNoOf(pick);
        if (classNo == _ascendancyClass) return [PassivesMessage()];
        NoteSheetKeys();
        foreach (ushort n in AscendancyNodes()) { _passives.Remove(n); _passiveSets.Remove(n); }
        _ascendancyClass = classNo;
        PassiveLog?.Invoke($"ascendancy by {what}: {pick.Name} (row {pick.Row}, class byte 0x{InstancePassivesPoe2.ClassByte(_player.ClassRow, classNo):x2})");
        return Untried.Contains(AscendancyShown) ? [.. PassivesChanged(), InstanceProgressionPoe2.PlayerClass(PlayerId, ShownClass())] : PassivesChanged();
    }

    // The class byte the player's object has: the character panel names and pictures the character by it (0x1407bfad0), and it packs the
    // ascendancy as the tree's does.
    private byte ShownClass() => _ascendancyOn && Untried.Contains(AscendancyShown) ? InstancePassivesPoe2.ClassByte(_player.ClassRow, _ascendancyClass) : _player.ClassRow;

    private static byte ClassNoOf(Poe2PassiveTree.Ascendancy pick) => (byte)Math.Clamp(pick.ClassNo, 0, 7);

    private List<ushort> AscendancyNodes() => [.. _passives.Keys.Where(n => _passiveTree.Find(n)?.Ascendancy is not null)];

    private string? AscendancyKeptBy(Poe2PassiveTree.Ascendancy pick) =>
        ClassNoOf(pick) == _ascendancyClass ? null : KeptBy(AscendancyNodes(), ClassNoOf(pick));

    /// <summary>QuestFlags row 4938 on build 27491293: the character has chosen an ascendancy.</summary>
    public const string HaveAscendancyFlag = "HaveAscendancy";

    // Wave 101 (Game_POE2_PASSIVE_DAMAGE): the passives' increased damage on a player hit, by the skill's types.
    private int PassiveDamage(SkillCastPoe2 cast, int damage, int monster = -1)
    {
        // With the client's offence calculators the passives' increases are in the cast's damage already.
        if (damage <= 0 || cast.TypedDamage is not null) return damage;
        // Without them a gem's spell gets the wand's, focus's or staff's "more Spell Damage" here, and with the combat rules the worn
        // items' increases too: its damage is the gem's, which no weapon mod has raised yet.
        bool gemSpell = cast.Gem is not null && cast.Is("Spell");
        if (gemSpell)
            damage = (int)Math.Round(damage * MoreSpellDamageStats.Aggregate(1.0, (all, s) => all * Math.Max(0, 1 + S(CombatStatsLocked(observationTime), s) / 100.0)),
                MidpointRounding.AwayFromZero);
        if (!_passiveDamage) return damage;
        var stats = gemSpell && CombatRules ? CombatStatsLocked(observationTime) : PassiveModifiers().GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Sum(s => s.Value));
        // With Game_POE2_PASSIVE_STATS: the hit's main type's increases and the low-life target's (Poe2PassiveStats).
        bool lowLife = monster >= 0 && monster < _monsters.Count
            && _monsterLife[monster] <= Math.Max(1, (int)_monsters[monster].Object.Life) * LowLifeFraction;
        int increase = Poe2PassiveStats.Enabled
            ? Poe2PassiveStats.DamageIncrease(stats, new(cast.Is("Attack"), cast.Is("Spell"), cast.Is("Melee"), cast.Is("Projectile"), cast.Is("Area"),
                ToPoe2(MainType(cast)), lowLife))
            : PassiveDamageIncrease(stats, cast.Is("Attack"), cast.Is("Spell"), cast.Is("Melee"), cast.Is("Projectile"), cast.Is("Area"));
        return Math.Max(0, (int)Math.Round(damage * (100 + increase) / 100.0, MidpointRounding.AwayFromZero));
    }

    // The same for an attack outside the skill engine, taken as it starts, with the weapon and the weapon set it is made
    // with: a gem's by its skill's types, a basic one's by its weapon (the wand's own bolt is a spell).
    private int AttackPassiveIncrease(uint skillId, AttackPoe2 attack) => GemOf(skillId) is { } g
        ? PassiveIncrease(type => g.Gem.Effect.Is(type) || g.Gem.Is(type))
        : PassiveIncrease(type => type switch
        {
            "Attack" => !attack.Projectile || attack.Ranged,
            "Spell" => attack.Projectile && !attack.Ranged,
            "Melee" => !attack.Projectile,
            "Projectile" => attack.Projectile,
            _ => false,
        });

    // The increase (percent) for a skill of these types; 0 with the switch off.
    private int PassiveIncrease(Func<string, bool> isType)
    {
        if (!_passiveDamage) return 0;
        var stats = PassiveModifiers().GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Sum(s => s.Value));
        return PassiveDamageIncrease(stats, isType("Attack"), isType("Spell"), isType("Melee"), isType("Projectile"), isType("Area"));
    }

    private static int Increased(int damage, int increase) => damage <= 0 || increase == 0 ? damage
        : Math.Max(0, (int)Math.Round(damage * (100 + increase) / 100.0, MidpointRounding.AwayFromZero));

    /// <summary>The increased damage (percent) the passive stats give a hit of a skill with these types: damage_+%,
    /// attack_damage_+% and physical_damage_+% (the server's attacks are physical) for an attack, spell_damage_+% for a
    /// spell, melee_damage_+%, projectile_damage_+% and area_damage_+% (with attack_area_damage_+% /
    /// spell_area_damage_+%) by type. Conditional ones (with a weapon kind, while shapeshifted ...) are not counted.</summary>
    public static int PassiveDamageIncrease(IReadOnlyDictionary<string, int> stats, bool attack, bool spell, bool melee, bool projectile, bool area)
    {
        int Stat(string id) => stats.GetValueOrDefault(id);
        int increase = Stat("damage_+%");
        if (attack) increase += Stat("attack_damage_+%") + Stat("physical_damage_+%");
        if (spell) increase += Stat("spell_damage_+%");
        if (melee) increase += Stat("melee_damage_+%");
        if (projectile) increase += Stat("projectile_damage_+%");
        if (area) increase += Stat("area_damage_+%") + (attack ? Stat("attack_area_damage_+%") : 0) + (spell ? Stat("spell_area_damage_+%") : 0);
        return increase;
    }

    static Poe2DamageType ToPoe2(DamageType t) => t switch
    {
        DamageType.Fire => Poe2DamageType.Fire, DamageType.Cold => Poe2DamageType.Cold, DamageType.Lightning => Poe2DamageType.Lightning,
        DamageType.Chaos => Poe2DamageType.Chaos, _ => Poe2DamageType.Physical,
    };

    // Wave 101: the weapon set nodes follow the weapon in use; their stats go again after a swap.
    private IEnumerable<byte[]> WeaponSetPassiveStats() => _passiveRules && _passiveSets.Count > 0 ? PassiveStatsMessages() : [];

    private void NoteWeaponSetPassives()
    {
        if (_passiveRules && _passiveSets.Count > 0) NoteSheetKeys();
    }
}
