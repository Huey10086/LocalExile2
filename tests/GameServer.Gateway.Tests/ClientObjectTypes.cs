using System.Buffers.Binary;
using System.Text;

namespace GameServer.Gateway.Tests;

/// <summary>
/// The object types as the 1.0 client (build 27491293) makes them, read from the game's own files and not from the
/// generated data: an independent second reading of what scripts/re/ot_components.py and its callers write.
/// <list type="bullet">
/// <item>The type loader <c>0x142b0e6c0</c> opens "&lt;type&gt;.ot" first; only a type without one is looked up in the
/// object register (<c>0x1421a5290</c>), whose entry is a base type and, for a monster variety, the types of its
/// InheritsFrom column after it. A type registered at a level ("X@20") is X.</item>
/// <item>The register files the rows of these tables in this order, a later one replacing an earlier one of the same Id:
/// Chests (base at +0xd1), NPCs (+0x10), Projectiles (+0x43), Characters (always
/// <c>Metadata/Characters/Character</c>), MonsterVarieties (+0x48, further parents: the string array at +0x2eb).</item>
/// <item>The components that creation data exists for: Positioned, then the sections of the files parents first, a name
/// keeping its first place. The <c>client</c>, <c>server</c> and <c>GEAL</c> blocks are not among them.</item>
/// <item>A StateMachine's shared states are the parts between the ';' of its definition strings, comments inside the string
/// included (MultiplexPortal has a comment after its last ';', which is a sixth state).</item>
/// </list>
/// </summary>
sealed class ClientObjectTypes(Func<string, byte[]?> read, string extension = ".ot")
{
    public sealed class ClientType
    {
        public List<string> Components { get; } = [];
        public List<string> SharedStates { get; } = [];
        public List<string> SharedTimers { get; } = [];
        /// <summary>Stats' <c>enable_weapon_sets</c> (key parser <c>0x14210a780</c>): the creation data has the weapon sets' lists.</summary>
        /// <summary>The names a plain define_state or define_timer took first: the client then keeps them unshared.</summary>
        public HashSet<(bool Timer, string Name)> Unshared { get; } = [];
        public bool WeaponSets { get; set; }
        /// <summary>BaseEvents' keys (parser <c>0x1420c5760</c>): the client makes such an object itself.</summary>
        public bool ClientOnly { get; set; }
        public bool NoSerialise { get; set; }
        /// <summary>BaseEvents' <c>league_category</c>: in a level of another league the client drops a room's object of this type.</summary>
        public string? League { get; set; }
        /// <summary>The types its Preload files beside it (<c>0x1420feec0</c>).</summary>
        public List<string> Preloads { get; } = [];
        /// <summary>The files it is made from, parents first.</summary>
        public List<string> Files { get; } = [];
    }

    readonly Dictionary<string, string[]> _register = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<Section>?> _parsed = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ClientType?> _types = new(StringComparer.OrdinalIgnoreCase);

    public const string PlayerBase = "Metadata/Characters/Character";

    /// <summary>Files the register's tables; the row lengths are the strides the client's constructor walks them with.</summary>
    public ClientObjectTypes FileRegister()
    {
        void File(string table, int stride, Func<ClientTable, int, string[]> parents)
        {
            var t = new ClientTable(read($"Data/Balance/{table}.datc64") ?? throw new FileNotFoundException(table), stride, table);
            for (int row = 0; row < t.Rows; row++) _register[t.Text(row, 0)] = parents(t, row);
        }
        File("Chests", 0x19a, (t, r) => [t.Text(r, 0xd1)]);
        File("NPCs", 0xd7, (t, r) => [t.Text(r, 0x10)]);
        File("Projectiles", 0x170, (t, r) => [t.Text(r, 0x43)]);
        File("Characters", 0x2a0, (_, _) => [PlayerBase]);
        File("MonsterVarieties", 0x416, (t, r) => [t.Text(r, 0x48), .. t.Texts(r, 0x2eb)]);
        return this;
    }

    /// <summary>The hashes the client knows before it has a level: the ids of the register's eight tables (constructor
    /// <c>0x1421a5290</c>; hashed as they are spelled, <c>0x142b0db10</c>). An object of any other type ends the client ("Unknown object
    /// type serialized by server", <c>0x14251fb63</c>) unless its own level or a Preload has filed the type since.</summary>
    public static HashSet<uint> TableHashes(Func<string, byte[]?> read)
    {
        var hashes = new HashSet<uint>();
        foreach (var (table, stride, column) in new[] { ("Chests", 0x19a, 0), ("NPCs", 0xd7, 0), ("Projectiles", 0x170, 0), ("Characters", 0x2a0, 0),
            ("MonsterVarieties", 0x416, 0), ("Pet", 0x83, 0), ("MiscObjects", 0x2c, 8), ("HideoutDoodads", 0xad, 0x31) })
        {
            var t = new ClientTable(read($"Data/Balance/{table}.datc64") ?? throw new FileNotFoundException(table), stride, table);
            for (int row = 0; row < t.Rows; row++)
                if (t.Text(row, column) is { Length: > 0 } id) hashes.Add(GameServer.Core.Protocol.Instance.InstanceEntities.ObjectTypeHash(id));
        }
        return hashes;
    }

    /// <summary>Whether a level's own object of this type files it (generator vtable <c>0x1417cff30</c>, <c>0x1417d0090</c>): not one the
    /// client keeps to itself, no monster (0x21 files those), and none of another league (<c>0x142448b43</c>).</summary>
    public bool FiledByALevel(string path, byte league) => Resolve(path) is { ClientOnly: false, NoSerialise: false } t
        && !t.Components.Contains("Monster")
        && (t.League is null || league == GameServer.Core.Protocol.Instance.AreaInstancePoe2.StandardLeague && t.League == "Standard");

    /// <summary>The items' register: a BaseItemTypes row on its InheritsFrom (+0x28), then each QuestItems row with a Script
    /// (+0x66) on AbstractUsableQuestItem (item_types.py: the client's pass over QuestItems).</summary>
    public ClientObjectTypes FileItems()
    {
        var t = new ClientTable(read("Data/Balance/BaseItemTypes.datc64")!, 0x16d, "BaseItemTypes");
        for (int row = 0; row < t.Rows; row++) _register[t.Text(row, 0)] = [t.Text(row, 0x28)];
        var quest = new ClientTable(read("Data/Balance/QuestItems.datc64")!, 0xc6, "QuestItems");
        for (int row = 0; row < quest.Rows; row++)
            if (quest.Text(row, 0x66).Length > 0 && quest.Long(row, 0) is >= 0 and var item && item < t.Rows)
                _register[t.Text((int)item, 0)] = ["Metadata/Items/QuestItems/AbstractUsableQuestItem"];
        return this;
    }

    public void Register(string id, params string[] parents) => _register[id] = parents;

    /// <summary>The type, or null when the client has neither a file nor a register entry for it or for one of its
    /// parents ("is non-virtual and does not have a physical file").</summary>
    public ClientType? Resolve(string path)
    {
        int at = path.IndexOf('@');
        if (at >= 0) path = path[..at];
        if (_types.TryGetValue(path, out var known)) return known;
        var type = new ClientType();
        if (extension == ".ot") type.Components.Add("Positioned");
        return _types[path] = Add(type, path, 0) ? type : null;
    }

    bool Add(ClientType type, string path, int depth)
    {
        if (depth > 40) throw new InvalidDataException($"{path} extends itself");
        if (path.Length == 0 || path == "nothing") return true;
        if (Parsed(path) is not { } sections)
            return _register.TryGetValue(path, out var parents) && parents.All(p => Add(type, p, depth + 1));
        foreach (var s in sections.Where(s => s.Name == "extends"))
            if (!Add(type, s.Value!, depth + 1)) return false;
        type.Files.Add(path);
        foreach (var s in sections.Where(s => s.Name is not ("extends" or "client" or "server" or "GEAL")))
        {
            if (!type.Components.Contains(s.Name)) type.Components.Add(s.Name);
            foreach (var (key, value) in s.Keys)
                switch (s.Name, key)
                {
                    case ("StateMachine", "define_shared_state" or "define_shared_checkpoint_state"): Define(type, type.SharedStates, value); break;
                    case ("StateMachine", "define_state" or "define_checkpoint_state"): Define(type, type.SharedStates, value, shared: false); break;
                    case ("StateMachine", "define_timer"): Define(type, type.SharedTimers, value, shared: false); break;
                    case ("StateMachine", "define_shared_timer"): Define(type, type.SharedTimers, value); break;
                    case ("Stats", "enable_weapon_sets"): type.WeaponSets = value == "true"; break;
                    case ("BaseEvents", "league_category"): type.League = value; break;
                    case ("Preload", "preload_object"): type.Preloads.Add(value); break;
                    case ("BaseEvents", "client_only"): type.ClientOnly = value == "true"; break;
                    case ("BaseEvents", "no_serialise"): type.NoSerialise = value == "true"; break;
                }
        }
        return true;
    }

    // 0x142106fd0 (each part between the ';', trimmed) and 0x142104ce0: a name the type has (compared exactly) is not
    // added again, only its value changes; given as shared after it was not, or the other way round, the first stands.
    // The creation reader counts the entries whose shared byte (+0x2c) is set.
    static void Define(ClientType type, List<string> names, string definition, bool shared = true)
    {
        bool timer = names == type.SharedTimers;        // the timers are a list of their own (0x142107490)
        foreach (string part in definition.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            string name = part.Split('=')[0].Trim();
            if (names.Contains(name) || type.Unshared.Contains((timer, name))) continue;
            if (shared) names.Add(name); else type.Unshared.Add((timer, name));
        }
    }

    sealed record Section(string Name, List<(string Key, string Value)> Keys, string? Value = null);

    List<Section>? Parsed(string path)
    {
        if (_parsed.TryGetValue(path, out var known)) return known;
        return _parsed[path] = read(path + extension) is { } bytes ? Parse(Decode(bytes)) : null;
    }

    static string Decode(byte[] b) =>
        b is [0xff, 0xfe, ..] ? Encoding.Unicode.GetString(b, 2, b.Length - 2)
        : b is [0xef, 0xbb, 0xbf, ..] ? Encoding.UTF8.GetString(b, 3, b.Length - 3) : Encoding.UTF8.GetString(b);

    static List<Section> Parse(string text)
    {
        var tokens = Tokens(text);
        var sections = new List<Section>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string name = tokens[i];
            if (name == "extends") { sections.Add(new(name, [], tokens[++i])); continue; }
            if (i + 1 >= tokens.Count || tokens[i + 1] != "{") continue;    // version 3, abstract
            var keys = new List<(string, string)>();
            int depth = 1;
            for (i += 2; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") depth++;
                else if (tokens[i] == "}" && --depth == 0) break;
                else if (depth == 1 && tokens[i] == "=" && i + 1 < tokens.Count && tokens[i + 1] != "{") keys.Add((tokens[i - 1], tokens[i + 1]));
            }
            sections.Add(new(name, keys));
        }
        return sections;
    }

    // Quoted text is one token as it stands (a // inside it is no comment); a lone brace in quotes must not look like one.
    static List<string> Tokens(string s)
    {
        var tokens = new List<string>();
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                int end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
                continue;
            }
            if (c is '"' or '\'')
            {
                int end = s.IndexOf(c, i + 1);
                if (end < 0) end = s.Length;
                string quoted = s[(i + 1)..end];
                tokens.Add(quoted is "{" or "}" or "=" ? $" {quoted}" : quoted);
                i = end + 1;
                continue;
            }
            if (c is '{' or '}' or '=') { tokens.Add(c.ToString()); i++; continue; }
            int from = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '=')) i++;
            tokens.Add(s[from..i]);
        }
        return tokens;
    }
}

/// <summary>A .datc64 table: u32 rows, the rows, eight 0xbb, then the strings and arrays the rows point into.</summary>
sealed class ClientTable
{
    readonly byte[] _data;
    readonly int _stride, _heap;
    public int Rows { get; }

    public ClientTable(byte[] data, int stride, string name)
    {
        (_data, _stride, Rows) = (data, stride, BinaryPrimitives.ReadInt32LittleEndian(data));
        _heap = 4 + Rows * stride;
        if (_heap + 8 > data.Length || data.AsSpan(_heap, 8).ContainsAnyExcept((byte)0xbb))
            throw new InvalidDataException($"{name}: the rows are not 0x{stride:x} long; the offsets are another build's");
    }

    int At(int row, int offset) => row >= 0 && row < Rows ? 4 + row * _stride + offset : throw new InvalidDataException($"no row {row} of {Rows}");
    public byte Byte(int row, int offset) => _data[At(row, offset)];
    public long Long(int row, int offset) => BinaryPrimitives.ReadInt64LittleEndian(_data.AsSpan(At(row, offset)));
    public string Text(int row, int offset) => TextAt(Long(row, offset));

    public string[] Texts(int row, int offset)
    {
        int at = _heap + (int)Long(row, offset + 8);
        return [.. Enumerable.Range(0, (int)Long(row, offset)).Select(i => TextAt(BinaryPrimitives.ReadInt64LittleEndian(_data.AsSpan(at + 8 * i))))];
    }

    string TextAt(long offset)
    {
        int from = _heap + (int)offset, to = from;
        while (_data[to] != 0 || _data[to + 1] != 0) to += 2;
        return Encoding.Unicode.GetString(_data, from, to - from);     // as it stands: BloodClanDagger has a space at its end
    }
}
