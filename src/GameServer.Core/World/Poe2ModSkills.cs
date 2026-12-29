using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The skills that item modifiers grant (client table ModGrantedSkills; data/poe2/mod-skills.json, scripts/re/poe2/mod_skills.py).
/// Such an item carries the skill as a gem nested in its Mods component (<see cref="Item.InherentSkill"/>), from which the client
/// takes the skill's level and its support sockets. Its level is the highest whose required level the item level reaches, and its
/// sockets are GrantedSkillSocketNumbers' for that level (web:poe2wiki.net/wiki/Granted_skill: both follow the item level; no
/// Jeweller's Orb changes them). The table's level is the gem's own: web:poe2wiki.net/wiki/Gem_socket, as a search quoted it, gives 3 and 4
/// sockets at skill level 10 and 15, character level 36 and 64, which are <see cref="Poe2Gems.RegularRequiredLevel"/>'s for those levels.
/// </summary>
public sealed class Poe2ModSkills
{
    public const string DefaultPath = "data/poe2/mod-skills.json";

    /// <summary>A modifier (Mods Id and HASH16) and the gem of the skill it grants.</summary>
    public sealed record Grant(string Mod, ushort Hash, uint Gem, string Effect)
    {
        /// <summary>The gem's row in the gem table; null when that has none.</summary>
        public Poe2Gems.Gem? Row { get; init; }

        /// <summary>Whether the server has the skill's code. A grant without it is refused: the item carries no gem and the player gets
        /// no skill, as the client would show and start one that does nothing.</summary>
        public bool Plays => Row is { } gem && InstanceSessionPoe2.PlaysGranted(gem);
    }

    public static readonly Poe2ModSkills Empty = new([], []);

    private static Poe2ModSkills _current = Empty;

    /// <summary>The table the sessions use; the Gateway loads it at start.</summary>
    public static Poe2ModSkills Current
    {
        get => Volatile.Read(ref _current);
        set => Volatile.Write(ref _current, value ?? Empty);
    }

    /// <summary>Whether an item carries more than one granted skill (The Thaumic Draw, The Coming Calamity; env
    /// <c>Game_POE2_SEVERAL_ITEM_SKILLS</c>, on unless "0"). Off, an item carries only its first, but for <see cref="SeenTogether"/>.</summary>
    public static bool Several { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SEVERAL_ITEM_SKILLS") != "0";

    /// <summary>The skills that the real client has been seen with together on one item, in the modifiers' order, which it therefore carries
    /// without the switch: The Thaumic Draw's (lab 2026-12-26 and 27, twelve starts of the preset lightning-arrow-mana: Archmage on, Mana Tempest used
    /// and filmed, the quiver on her back, no crash).</summary>
    public static readonly IReadOnlyList<IReadOnlyList<string>> SeenTogether = [["ArchmagePlayer", "ManaTempestPlayer"]];

    private readonly Dictionary<ushort, Grant> _byHash;
    private readonly IReadOnlyList<(int Level, int Sockets)> _sockets;

    public Poe2ModSkills(IEnumerable<Grant> grants, IReadOnlyList<(int Level, int Sockets)> sockets) =>
        (_byHash, _sockets) = (grants.ToDictionary(g => g.Hash), sockets);

    public IReadOnlyCollection<Grant> All => _byHash.Values;

    public Grant? Of(ushort mod) => _byHash.GetValueOrDefault(mod);

    /// <summary>The support sockets of a granted skill at a level.</summary>
    public int SocketsAt(int level) => _sockets.LastOrDefault(s => s.Level <= level).Sockets;

    /// <summary>How many of a granted gem's sockets count at its level: all without the table.</summary>
    public int Open(Item gem, int level) => SocketsAt(level) is > 0 and var open ? Math.Min(open, gem.Sockets.Count) : gem.Sockets.Count;

    /// <summary>A granted gem with the sockets of its level. A support in a socket that the level no longer gives stays in it, so that it is
    /// not lost, but does nothing (<see cref="Open"/>); the socket goes with the support.</summary>
    public Item Socketed(Item gem, int level)
    {
        if (SocketsAt(level) is not (> 0 and var count)) return gem;
        for (int i = count; i < gem.Sockets.Count; i++) if (gem.Sockets[i].Gem is not null) count = i + 1;
        return count == gem.Sockets.Count ? gem
            : gem with { Sockets = [.. Enumerable.Range(0, count).Select(i => gem.Sockets.ElementAtOrDefault(i) ?? new ItemSocket(Poe2Items.SupportSocketColour))] };
    }

    /// <summary>The item with the gems of the skills that its modifiers grant, in the modifiers' order, and without any when none does. A gem
    /// it had already stays as it is, with its level and supports. The Reflection of Echo of Kalandra has its own level and way (<see cref="Poe2Uniques.WithReflection"/>).</summary>
    public Item Nest(Item item, IReadOnlyDictionary<string, Poe2Items.ItemType> types)
    {
        if (Poe2Uniques.IsReflectionWeapon(item) || _byHash.Count == 0) return item;
        var gems = item.Mods.Select(m => Of(m.Hash)).Where(g => g is { Plays: true }).Select(g => g!.Row!).DistinctBy(g => g.Hash).ToList();
        gems = [.. gems.Take(Several || SeenTogether.Any(s => s.SequenceEqual(gems.Select(g => g.Effect.Id))) ? InstanceSessionPoe2.MaximumItemSkills : 1)];
        // A socketed base grant is stored in the same list. Rebuilding a wand, staff or sceptre
        // after a craft must not erase its gem and supports just because no modifier grants them.
        if (gems.Count == 0 && item.InherentSkills is [var based]
            && Poe2GrantedSkillItems.Current is { } granted && (granted.IsBaseSkill(item, based) || granted.For(item)?.TypeHash == based.TypeHash)) return item;
        if (item.InherentSkills.Select(s => s.TypeHash).SequenceEqual(gems.Select(g => g.Hash))) return item;
        int level = InstanceSessionPoe2.GrantedGemLevel(item.ItemLevel);
        return item with { InherentSkills = [.. gems.Select(g => item.InherentSkills.FirstOrDefault(s => s.TypeHash == g.Hash) ?? Nested(g))] };

        Item Nested(Poe2Gems.Gem gem)
        {
            var type = types.GetValueOrDefault(gem.Id);
            return Socketed(new Item(gem.Hash, type?.Components ?? ["Base", "SkillGem", "Quality", "Sockets"], type?.VisualIdentity ?? 0)
                { GemExperience = gem.ItemExperience(level) }, level);
        }
    }

    /// <summary>The table in a file, its gems from <paramref name="gems"/>; an empty one without the file.</summary>
    public static Poe2ModSkills Load(Poe2Gems gems, string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return new(
            [.. doc.RootElement.GetProperty("mods").EnumerateArray().Select(m => new Grant(m.GetProperty("id").GetString()!,
                (ushort)m.GetProperty("hash").GetInt32(), m.GetProperty("gem").GetUInt32(), m.GetProperty("effect").GetString()!)
                { Row = gems.FindHash(m.GetProperty("gem").GetUInt32()) })],
            [.. doc.RootElement.GetProperty("sockets").EnumerateArray().Select(s => (s[0].GetInt32(), s[1].GetInt32()))]);
    }
}
