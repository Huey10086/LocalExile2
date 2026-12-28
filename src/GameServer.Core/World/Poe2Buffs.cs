using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// PoE2's buff definitions (K0's skill engine), from data/poe2/buffs.json (scripts/re/poe2/buffs.py): what S→C 0x1eb
/// (<see cref="Protocol.Instance.InstanceBuffsPoe2.AddBuff"/>) needs for a row: how many u32 values it must carry and
/// whether it carries the extra u16, and how much of the trailing list the client's implementation object for the row
/// reads. Without the file every lookup is null and the engine sends no buff message. A table that is not proven to be measured on
/// <see cref="Client"/> is unsafe (<see cref="Unsafe"/>): each row whose buff gets an object on the client then needs an unknown list
/// and stays on the server, for a list that is missing ends the client. Rows without an implementation still go out.
/// </summary>
public sealed class Poe2Buffs
{
    /// <param name="Values">How many u32 values 0x1eb carries for this row (its GrantedStats when its +0x7c bool is set).</param>
    /// <param name="Extra">The row's +0xfe bool: 0x1eb carries one more u16.</param>
    /// <param name="Implementation">BuffDefinitions.Implementation: the client object the buff gets (empty: none).</param>
    /// <param name="List">How many u32s of 0x1eb's trailing list the row's Implementation reads (0: none, the list may
    /// be empty); null when buffs.json predates the field or no list makes the row safe (<see cref="Sendable"/> is false). From
    /// scripts/re/poe2/buff_impls.py: an Implementation the client registers (1.0: 0x1420bd900) whose objects index the
    /// list (ContagionDebuff 8, EntangleVine 6 ...).</param>
    /// <param name="Category">BuffDefinitions.BuffCategory: 1, 7, 13 and 16 are the buffs whose time buff_time_passed_+%_only_buff_category
    /// changes (the client's mask 0x12082 at 0x14230baa9). 0 when buffs.json predates the field.</param>
    public sealed record Buff(string Id, int Row, bool Invisible, int? Visual, int Values, bool Extra, IReadOnlyList<string> Stats,
        string Implementation = "", int? List = 0, int Category = 0)
    {
        /// <summary>Whether 0x1eb can carry this row with a trailing list of <paramref name="data"/> u32s: the client's
        /// implementation object reads no more than that. A row whose need is unknown is never sent.</summary>
        public bool Sendable(int data = 0) => List is int need && data >= need;
    }

    public const string DefaultPath = "data/poe2/buffs.json";

    /// <summary>The client whose code the lists are measured on (Steam build 27491293, for 1.0.1 27643583): the PE header's time and image
    /// size, as buffs.py writes them. To change with buff-lists.json after a client update.</summary>
    public static string Client => Protocol.Poe2Build.Is101 ? "6b2c9cca-5406000" : "6b246b56-53e7000";

    /// <summary>Why the table's lists are not trusted, or null when they are.</summary>
    public string? Unsafe { get; private init; }

    readonly Dictionary<string, Buff> _byId;
    readonly Dictionary<int, Buff> _byRow;

    public Poe2Buffs(IEnumerable<Buff> buffs)
    {
        _byId = [];
        _byRow = [];
        foreach (var b in buffs)
        {
            _byId.TryAdd(b.Id, b);
            _byRow.TryAdd(b.Row, b);
        }
    }

    public static readonly Poe2Buffs Empty = new([]);

    public int Count => _byRow.Count;

    public Buff? Find(string id) => _byId.GetValueOrDefault(id);
    public Buff? FindRow(int row) => _byRow.GetValueOrDefault(row);

    /// <summary>The first row (by row number) of an implementation that has a stat, or null: the Soulrend debuffs are
    /// three rows of "SoulrendDebuff", one per damage type (soulrend_cold: base_cold_damage_taken_per_minute).</summary>
    public Buff? FindByStat(string implementation, string stat) =>
        _byRow.Values.Where(b => b.Implementation == implementation && b.Stats.Contains(stat)).OrderBy(b => b.Row).FirstOrDefault();

    /// <summary>How many rows have a client object whose need of the trailing list is not known: they are never sent.</summary>
    public int Unmeasured => _byRow.Values.Count(b => b.List is null);

    /// <summary>The table of <paramref name="path"/>, or <see cref="Empty"/> without the file. A file in which no row needs a
    /// list was made while buff-lists.json was empty, so its zeros say nothing: the rows with an Implementation are
    /// unknown. One made for this client says so ("client", "checked"); why another is not trusted is in <see cref="Unsafe"/>.</summary>
    public static Poe2Buffs Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return new([]) { Unsafe = $"{path} is missing" };
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        // Before 2026-12-26 the file was the rows alone, and an unmeasured list was a 0 like one that is not read.
        bool stamped = root.ValueKind == JsonValueKind.Object;
        var rows = stamped ? root.GetProperty("rows") : root;
        string? client = stamped && root.TryGetProperty("client", out var c) ? c.GetString() : null;
        int known = stamped && root.TryGetProperty("checked", out var k) && k.ValueKind == JsonValueKind.Number ? k.GetInt32() : 0;
        string? why = client is null ? "it does not say which client its lists were measured on"
            : client != Client ? $"its lists were measured on client {client}, this server is for {Client}"
            : known != rows.GetArrayLength() ? $"only {known} of its {rows.GetArrayLength()} rows were checked" : null;
        // One without the stamp in which some row has a need was measured, though it does not say where: its zeros count.
        bool measured = client is null && rows.EnumerateArray().Any(e => e.TryGetProperty("list", out var l) && l.ValueKind == JsonValueKind.Number && l.GetInt32() > 0);
        return new(rows.EnumerateArray().Select(e => new Buff(
            e.GetProperty("id").GetString() ?? "", e.GetProperty("row").GetInt32(),
            e.TryGetProperty("invisible", out var i) && i.ValueKind == JsonValueKind.True,
            e.TryGetProperty("visual", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null,
            e.TryGetProperty("values", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 0,
            e.TryGetProperty("extra", out var x) && x.ValueKind == JsonValueKind.True,
            e.TryGetProperty("stats", out var s) && s.ValueKind == JsonValueKind.Array ? [.. s.EnumerateArray().Select(t => t.GetString() ?? "")] : [],
            e.TryGetProperty("implementation", out var impl) && impl.ValueKind == JsonValueKind.String ? impl.GetString() ?? "" : "",
            e.TryGetProperty("list", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
            e.TryGetProperty("category", out var g) && g.ValueKind == JsonValueKind.Number ? g.GetInt32() : 0))
            .Select(b => why is null || measured && b.List is not null || b is { Implementation: "", List: 0 } || b.List > 0 ? b : b with { List = null })) { Unsafe = why is null ? null : $"{path}: {why}" };
    }
}
