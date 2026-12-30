using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 passive tree's shape and the client's point rules (PORTING-POE2.md, wave 101), from
/// data/poe2/passive-tree.json (scripts/re/poe2/passive_tree.py): the class starts, each node's neighbours, the
/// PassiveSkills flags the client counts, the Ascendancy rows and the quest flags that grant ascendancy points.
/// <list type="bullet">
/// <item>Passive points (0x141eaf940): (level − 1) + the quest points (0x3a +0xa8) + the allocated nodes'
/// SkillPointsGranted, against (0x141eafb80) the allocated nodes − the weapon set nodes + the larger weapon set's count −
/// the ascendancy nodes − the multiple choice options outside an ascendancy. A weapon set node costs a passive point,
/// but the two sets share them: four nodes on set I and two on set II cost four.</item>
/// <item>Weapon set points (0x141eaf9d0): the quest weapon set points (0x3a +0xac) + the nodes' WeaponPointsGranted,
/// against the larger set's count.</item>
/// <item>Ascendancy points (0x141eac700, +0x2d8 = 0x3a +0xaa): against the ascendancy nodes − the free ones − the
/// multiple choice options among them.</item>
/// <item>Connections (0x141ebb3a0, one byte per node, a bit per weapon set): a main node must reach the class start
/// through main nodes, a weapon set node through main nodes and nodes of its set, an ascendancy node the character's
/// ascendancy start (a root when it is the character's, 0x141eafea0) through nodes of that ascendancy. On 1.0 (0x1422d49a0,
/// build 27491293) only the way from a main node into an ascendancy node is closed (0x1422d4b3e): an ascendancy node opens
/// the main nodes beside it (Path of the Warrior 57253, Path of the Sorceress 12795).</item>
/// <item>A weapon set's ascendancy nodes (the Weapon Masteries) cost no passive or weapon set point; the two sets share
/// their ascendancy points as the main sets share theirs (0x1422b78b0, 0x1422b7b60).</item>
/// <item>Locks (0x1422b3b60): <see cref="Locked"/>.</item>
/// </list>
/// </summary>
public sealed class Poe2PassiveTree
{
    public sealed record Node(ushort GraphId, IReadOnlyList<ushort> Adjacent, int? Ascendancy = null, bool AscendancyStart = false,
        int WeaponPoints = 0, int Points = 0, bool Free = false, bool Option = false, bool MultipleChoice = false)
    {
        /// <summary>The nodes that must all be allocated, or be a node's chosen option, for this one (UnlockedBy).</summary>
        public IReadOnlyList<ushort> UnlockedBy { get; init; } = [];

        /// <summary>The quest flag this one needs, null for none.</summary>
        public string? QuestFlag { get; init; }

        /// <summary>Whether this ascendancy node may be on a weapon set.</summary>
        public bool OnSet { get; init; }

        /// <summary>Whether it may only be on a weapon set, one such node per set (a Weapon Mastery).</summary>
        public bool SetOnly { get; init; }

        /// <summary>What an IsExpansion node's refund costs of the level's price (its own column), null for any other.</summary>
        public int? RefundFactor { get; init; }
    }

    /// <param name="ClassNo">The class byte's bits 5–7 (0x141eafea0: Characters row = bits 0–4, ClassNo = bits 5–7).</param>
    public sealed record Ascendancy(int Row, string Id, string Name, int? Character, int ClassNo, bool Disabled = false, int? Base = null);

    /// <summary>The allocation counts the client compares with its pools.</summary>
    public readonly record struct Spent(int Passive, int WeaponSet, int Ascendancy, int GrantedPassive, int GrantedWeaponSet);

    public const string DefaultPath = "data/poe2/passive-tree.json";

    readonly IReadOnlyDictionary<ushort, Node> _nodes;
    readonly IReadOnlyDictionary<ushort, IReadOnlyList<int>> _roots;
    readonly IReadOnlyList<Ascendancy> _ascendancies;
    readonly IReadOnlyDictionary<string, int> _pointFlags;

    /// <summary>By Ascendancy row, the base ascendancy's nodes that count as another node (the Abyssal Lich's 13).</summary>
    public IReadOnlyDictionary<int, IReadOnlyDictionary<ushort, ushort>> Overrides { get; init; } =
        new Dictionary<int, IReadOnlyDictionary<ushort, ushort>>();

    /// <summary>By Characters row, the nodes of the main tree that count as another node for that class (Raw Power is the Witch's
    /// Raw Destruction): ClassPassiveSkillOverrides.</summary>
    public IReadOnlyDictionary<int, IReadOnlyDictionary<ushort, ushort>> ClassOverrides { get; init; } =
        new Dictionary<int, IReadOnlyDictionary<ushort, ushort>>();

    /// <summary>The jewel sockets, from the file beside the tree's.</summary>
    public Poe2JewelSockets Jewels { get; init; } = Poe2JewelSockets.Empty;

    public Poe2PassiveTree(IReadOnlyDictionary<ushort, Node> nodes, IReadOnlyDictionary<ushort, IReadOnlyList<int>> roots,
        IReadOnlyList<Ascendancy>? ascendancies = null, IReadOnlyDictionary<string, int>? ascendancyPointFlags = null) =>
        (_nodes, _roots, _ascendancies, _pointFlags, QuestFlags) = (nodes, roots, ascendancies ?? [], ascendancyPointFlags ?? new Dictionary<string, int>(),
            [.. nodes.Values.Select(n => n.QuestFlag).OfType<string>().Distinct().Order(StringComparer.Ordinal)]);

    public static readonly Poe2PassiveTree Empty = new(new Dictionary<ushort, Node>(), new Dictionary<ushort, IReadOnlyList<int>>());

    public int Count => _nodes.Count;

    public IReadOnlyList<Ascendancy> Ascendancies => _ascendancies;

    public Node? Find(ushort graphId) => _nodes.GetValueOrDefault(graphId);

    /// <summary>The quest flags its nodes need: the client keeps a set of those the character has, from 0x3a.</summary>
    public IReadOnlyList<string> QuestFlags { get; }

    /// <summary>The class start nodes of a Characters row.</summary>
    public IEnumerable<ushort> ClassRoots(int characterRow) => _roots.Where(r => r.Value.Contains(characterRow)).Select(r => r.Key);

    /// <summary>The character's ascendancy: the row of its class with that ClassNo, null for 0 or none.</summary>
    public Ascendancy? AscendancyOf(int characterRow, int classNo) =>
        classNo == 0 ? null : _ascendancies.FirstOrDefault(a => a.Character == characterRow && a.ClassNo == classNo);

    /// <summary>An Ascendancy row by its index (C→S 0x40 and 0x41 send it).</summary>
    public Ascendancy? AscendancyAt(int row) => _ascendancies.FirstOrDefault(a => a.Row == row);

    /// <summary>The row whose nodes the character's ascendancy has: its own, or a variant's base (the Abyssal Lich has the
    /// Lich's nodes and start: the client looks the base up by the class byte, 0x1429236e0, in its ownership checks
    /// 0x1422b3cbf and 0x1422b47ab). Null without an ascendancy.</summary>
    public int? NodesRow(int characterRow, int classNo) => AscendancyOf(characterRow, classNo) is { } own ? own.Base ?? own.Row : null;

    /// <summary>The node whose stats an allocated node grants: its override in a variant ascendancy
    /// (AscendancyPassiveSkillOverrides), else the class's own (ClassPassiveSkillOverrides), else itself. In that order in the
    /// client, and one step only (0x1422d7900 on 1.0.1). Everything else about the node goes by its own id: the wire, the way to
    /// it, whether it is small or notable, the jewels round it.</summary>
    public ushort EffectOf(ushort graphId, int characterRow, int classNo) =>
        AscendancyOf(characterRow, classNo) is { } own && Overrides.TryGetValue(own.Row, out var nodes) && nodes.TryGetValue(graphId, out ushort other)
            || ClassOverrides.TryGetValue(characterRow, out nodes) && nodes.TryGetValue(graphId, out other)
            ? other : graphId;

    /// <summary>An allocation with the option that says whose stats it grants: the one it was allocated as, else its override.</summary>
    public (ushort Node, ushort Choice) Counting(ushort graphId, ushort choice, int characterRow, int classNo) =>
        (graphId, choice == 0 && EffectOf(graphId, characterRow, classNo) is var other && other != graphId ? other : choice);

    /// <summary>
    /// The allocated nodes the client's check removes although they are connected (0x1422b3b60, build 27491293): one whose
    /// UnlockedBy nodes are not all allocated or a chosen option (0x1422b3f81), whose quest flag is not set (0x1422b40a7), a
    /// Weapon Mastery on the main tree (0x1422b3d39) and all but the first of several on one set (0x1422b3d42).
    /// </summary>
    /// <param name="allocations">node → weapon set byte, 0 for the main tree.</param>
    /// <param name="choices">The options the allocated nodes were allocated as.</param>
    public IReadOnlySet<ushort> Locked(IReadOnlyDictionary<ushort, byte> allocations, IReadOnlyCollection<ushort> choices, IReadOnlySet<string> flags)
    {
        var locked = new HashSet<ushort>();
        var masteries = new HashSet<byte>();
        foreach (var (graphId, set) in allocations.OrderBy(a => a.Key))
        {
            if (Find(graphId) is not { } n) continue;
            // A multiple-choice option is a separate free node, unlike a choice stored on the parent.
            // Path Seeker and Traditions of Combat each allow exactly one branch. Check both directions
            // so a second choice cannot displace the first based on graph id or change an old save.
            if (n.Option && n.Adjacent.Any(a => Find(a) is { MultipleChoice: true } parent &&
                    (!allocations.ContainsKey(a) || parent.Adjacent.Any(b => b != graphId && allocations.ContainsKey(b) && Find(b)?.Option == true)))
                || !n.UnlockedBy.All(u => allocations.ContainsKey(u) || choices.Contains(u))
                || n.QuestFlag is { } flag && !flags.Contains(flag)
                || n.SetOnly && (set == 0 || !masteries.Add(set)))
                locked.Add(graphId);
        }
        return locked;
    }

    /// <summary>The ascendancy points the quest flags grant (QuestStaticRewards _5: AscendancyPoints1..4, 2 each).</summary>
    public int AscendancyPoints(IEnumerable<string> flags) => flags.Distinct().Sum(f => _pointFlags.GetValueOrDefault(f));

    /// <summary>Set with the first ascendancy: the trials' altars then offer points instead (AscendancyDevice.ot), and
    /// Ascent to Power's quest log says so (QuestStates 214 and 215).</summary>
    public const string HaveAscendancyFlag = "HaveAscendancy";

    /// <summary>What Balbala's and the Trialmaster's "Change Ascendancy" needs beside <see cref="HaveAscendancyFlag"/>
    /// (NPCTalk 491 and 27).</summary>
    public const string CanRespecFlag = "CanRespecAscendancy";

    /// <summary>Rattlecage killed, the end of the first Trial of the Sekhemas: from here until
    /// <see cref="HaveAscendancyFlag"/> the quest log says to choose an ascendancy at the altar (QuestStates 215).</summary>
    public const string FirstTrialFlag = "G2_2SaltGolemBossKilled";

    /// <summary>Whether a character with these quest flags has earned its first ascendancy: the first trial done, or the
    /// points of any trial (the second is inferred).</summary>
    public bool EarnedAscendancy(IReadOnlyCollection<string> flags) => flags.Contains(FirstTrialFlag) || AscendancyPoints(flags) > 0;

    /// <summary>AscendancyRespecCost (GameConstants): the refund of an ascendancy node costs this many times another's. The 5 is
    /// upstream's reading of the table (61b1fd036), for a passive-tree.json from before the script wrote it.</summary>
    public int AscendancyRefundFactor { get; init; } = DefaultAscendancyRefundFactor;
    const int DefaultAscendancyRefundFactor = 5;

    /// <summary>How many times the level's price a node's refund costs, in the client's order (0x1422cb420, build 27491293): an
    /// IsExpansion node its own factor, a free node or one that only offers options nothing, an ascendancy's
    /// <see cref="AscendancyRefundFactor"/>.</summary>
    public int RefundFactor(ushort graphId) => Find(graphId) switch
    {
        { RefundFactor: { } own } => own,
        { Free: true } or { MultipleChoice: true } => 0,
        { Ascendancy: not null } => AscendancyRefundFactor,
        _ => 1,
    };

    /// <summary>The client's counts for these allocations (node → weapon set byte, 0 for the main tree).</summary>
    public Spent Spend(IReadOnlyDictionary<ushort, byte> allocations)
    {
        // 0x141eaf090 counts, per allocated node: +0x2dc an ascendancy node, +0x2e8 one that is also IsFree, +0x2e4 one
        // that is also a multiple choice option, +0x2e0 an option outside an ascendancy.
        int total = allocations.Count, onSets = 0, ascendancy = 0, ascendancyFree = 0, ascendancyOptions = 0, options = 0;
        int granted = 0, grantedWeapon = 0;
        int freeOfSets = 0;
        var perSet = new int[4];
        var ascendancyPerSet = new int[4];
        foreach (var (graphId, set) in allocations)
        {
            var n = Find(graphId);
            // The sets count their main nodes and their ascendancy nodes apart.
            if (set != 0 && n?.Ascendancy is null) { onSets++; perSet[Math.Min(set, (byte)3)]++; }
            if (n is null) continue;
            granted += n.Points;
            grantedWeapon += n.WeaponPoints;
            if (n.Ascendancy is not null)
            {
                ascendancy++;
                if (n.Free) ascendancyFree++;
                if (n.Option) ascendancyOptions++;
                if (set != 0 && !n.Free) { freeOfSets++; ascendancyPerSet[Math.Min(set, (byte)3)]++; }
            }
            else if (n.Option) options++;
        }
        int largestSet = perSet.Max();
        int passive = total - onSets + largestSet - ascendancy - options;
        return new(passive, largestSet, ascendancy - ascendancyFree - ascendancyOptions - freeOfSets + ascendancyPerSet.Max(), granted, grantedWeapon);
    }

    /// <summary>
    /// The allocated nodes that reach no root as the client's check would have it (<see cref="Poe2PassiveTree"/>): main
    /// nodes through main nodes from the class start, weapon set nodes through main nodes and their set's, ascendancy nodes
    /// through their ascendancy's nodes from its start, when that ascendancy is the character's (any other is unconnected), and
    /// main nodes beside an ascendancy node through it.
    /// Nodes the tree does not know are left out (never reported).
    /// </summary>
    /// <param name="free">Nodes that need no connection (the client's stat passive_can_be_allocated_without_connection). That they
    /// do not lead on to others is inferred.</param>
    /// <param name="otherStarts">Characters whose starting points the tree may grow from too (Split Personality).</param>
    public IReadOnlySet<ushort> Unconnected(IReadOnlyDictionary<ushort, byte> allocations, int characterRow, int classNo,
        IReadOnlySet<ushort>? free = null, IEnumerable<int>? otherStarts = null)
    {
        var known = allocations.Where(a => _nodes.ContainsKey(a.Key)).ToDictionary(a => a.Key, a => a.Value);
        int? own = NodesRow(characterRow, classNo);
        var starts = own is null ? [] : _nodes.Values.Where(n => n.AscendancyStart && n.Ascendancy == own).Select(n => n.GraphId).ToList();
        var reached = Reach([.. ClassRoots(characterRow), .. (otherStarts ?? []).SelectMany(ClassRoots), .. starts], known, own);
        reached.UnionWith(starts);
        return known.Keys.Where(g => !reached.Contains(g) && free?.Contains(g) != true).ToHashSet();
    }

    // The allocated nodes reachable from the roots. A main tree node leads to any node, a set's only to its set's.
    HashSet<ushort> Reach(IReadOnlyList<ushort> roots, IReadOnlyDictionary<ushort, byte> allocated, int? ownAscendancy)
    {
        var seen = new HashSet<ushort>();
        var queue = new Queue<ushort>(roots);
        while (queue.Count > 0)
        {
            ushort at = queue.Dequeue();
            if (Find(at) is not { } n) continue;
            byte from = allocated.GetValueOrDefault(at);
            foreach (ushort next in n.Adjacent)
            {
                if (!allocated.TryGetValue(next, out byte set) || (from != 0 && set != from)) continue;
                if (Find(next)!.Ascendancy is { } ascendancy && (ascendancy != ownAscendancy || n.Ascendancy is null)) continue;
                if (seen.Add(next)) queue.Enqueue(next);
            }
        }
        return seen;
    }

    /// <summary>The tree of <paramref name="path"/>; <see cref="Empty"/> without the file.</summary>
    public static Poe2PassiveTree Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var nodes = new Dictionary<ushort, Node>();
        foreach (var p in root.GetProperty("nodes").EnumerateObject())
        {
            ushort id = ushort.Parse(p.Name);
            var e = p.Value;
            nodes[id] = new Node(id, [.. e.GetProperty("adj").EnumerateArray().Select(a => (ushort)a.GetUInt32())],
                e.TryGetProperty("asc", out var asc) ? asc.GetInt32() : null, Flag(e, "ascStart"),
                e.TryGetProperty("weaponPoints", out var w) ? w.GetInt32() : 0, e.TryGetProperty("points", out var pts) ? pts.GetInt32() : 0,
                Flag(e, "free"), Flag(e, "option"), Flag(e, "multipleChoice"))
            {
                UnlockedBy = e.TryGetProperty("unlockedBy", out var by) ? [.. by.EnumerateArray().Select(u => (ushort)u.GetUInt32())] : [],
                QuestFlag = e.TryGetProperty("flag", out var questFlag) ? questFlag.GetString() : null,
                OnSet = Flag(e, "onSet"), SetOnly = Flag(e, "setOnly"),
                RefundFactor = e.TryGetProperty("refundFactor", out var factor) ? factor.GetInt32() : null,
            };
        }
        var roots = root.GetProperty("roots").EnumerateObject()
            .ToDictionary(p => ushort.Parse(p.Name), p => (IReadOnlyList<int>)[.. p.Value.EnumerateArray().Select(r => r.GetInt32())]);
        var ascendancies = root.TryGetProperty("ascendancies", out var list)
            ? list.EnumerateArray().Select(a => new Ascendancy(a.GetProperty("row").GetInt32(), a.GetProperty("id").GetString() ?? "",
                a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                a.TryGetProperty("character", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : null,
                a.GetProperty("classNo").GetInt32(), Flag(a, "disabled"),
                a.TryGetProperty("base", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt32() : null)).ToList()
            : [];
        var flags = root.TryGetProperty("ascendancyPointFlags", out var f)
            ? f.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()) : [];
        IReadOnlyDictionary<int, IReadOnlyDictionary<ushort, ushort>> Other(string name) => root.TryGetProperty(name, out var o)
            ? o.EnumerateObject().ToDictionary(p => int.Parse(p.Name), p => (IReadOnlyDictionary<ushort, ushort>)p.Value.EnumerateObject()
                .ToDictionary(n => ushort.Parse(n.Name), n => (ushort)n.Value.GetUInt32())) : [];
        return new(nodes, roots, ascendancies, flags)
        {
            Overrides = Other("overrides"), ClassOverrides = Other("classOverrides"), Jewels = Poe2JewelSockets.Load(Path.Combine(Path.GetDirectoryName(path) ?? "", Poe2JewelSockets.FileName)),
            AscendancyRefundFactor = root.TryGetProperty("ascendancyRespecCost", out var cost) ? cost.GetInt32() : DefaultAscendancyRefundFactor,
        };
    }

    static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
