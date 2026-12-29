using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A ring and a sword whose mods carry the stats a test asks for, and the session's private members a test sets or
/// calls.</summary>
static class WornStats
{
    public static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 0x201, "Iron Ring", 0x201, 1, 1, 1, 100,
        ["Base", "LocalStats", "Mods"], ItemClass: 6, ClassName: "Ring", Tags: ["ring", "default"]);
    static readonly Poe2Items.ItemType Sword = new("Sword", 2019, "Broadsword", 1012345, 1, 3, 1, 4959,
        ["Base", "LocalStats", "Mods", "Wieldable", "Weapon", "Quality", "Sockets"], ItemClass: 15, Stance: 6,
        Weapon: new(64, 119, 800, 16, 700), Attack: new(280, 240), Wieldable: 8, ClassName: "One Hand Sword", Tags: ["onehand", "sword"]);
    public static readonly Dictionary<string, Poe2Items.ItemType> Types = new() { [Ring.Id] = Ring, [Sword.Id] = Sword };

    /// <summary>A stat that none of these tests looks at: the same item without the one asked for.</summary>
    public const string Other = "light_radius_+%";

    public static Poe2ModTable Mods(params string[] stats) => new([.. stats.Append(Other).Select((s, i) => new Poe2ModTable.Mod(s, (ushort)(901 + i), s,
        Poe2ModTable.Prefix, 1, 0, [s], [new Poe2ModTable.ModStat(s, 1, 1000)], [("default", 1)]))]);

    static SavedItem Item(Poe2ModTable mods, uint inventory, uint hash, (string Stat, int Value)[] with) => new(inventory, 0, 0, hash, 1,
        Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1, Mods: [.. with.Select(m => new SavedMod(mods.Mods.Single(x => x.Id == m.Stat).Hash, [m.Value]))]);

    public static SavedItem RingWith(Poe2ModTable mods, params (string Stat, int Value)[] with) => Item(mods, Poe2Equipment.Ring1Row + 1u, Ring.Hash, with);
    public static SavedItem SwordWith(Poe2ModTable mods, params (string Stat, int Value)[] with) => Item(mods, Poe2Equipment.Weapon1Row + 1u, Sword.Hash, with);

    // A field or, as the energy shield is, a property.
    public static void Set(InstanceSessionPoe2 session, string field, object value)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        if (typeof(InstanceSessionPoe2).GetField(field, Hidden) is { } found) found.SetValue(session, value);
        else typeof(InstanceSessionPoe2).GetProperty(field, Hidden)!.SetValue(session, value);
    }

    public static object? Get(InstanceSessionPoe2 session, string field)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        return typeof(InstanceSessionPoe2).GetField(field, Hidden) is { } found ? found.GetValue(session) : typeof(InstanceSessionPoe2).GetProperty(field, Hidden)!.GetValue(session);
    }

    /// <summary>Right-clicks the omens of these types in the main inventory: which are active is not saved, so an item out of a save is not.</summary>
    public static InstanceSessionPoe2 SwitchOn(InstanceSessionPoe2 session, double now, params uint[] omens)
    {
        foreach (uint omen in omens)
        {
            uint id = session.MainInventory.First(e => e.Item.TypeHash == omen && !e.Item.Active).Id;
            Assert.NotEmpty(session.Handle(Convert.FromHexString($"007000{1:X8}{id:X8}"), now));
        }
        return session;
    }

    public static void SetMonsterLife(InstanceSessionPoe2 session, int i, int life) =>
        ((int[])typeof(InstanceSessionPoe2).GetField("_monsterLife", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!)[i] = life;

    /// <summary>Every roll of the session, of damage and of each chance, comes from this one.</summary>
    public static InstanceSessionPoe2 Roll(InstanceSessionPoe2 session, Random dice)
    {
        Set(session, "_random", dice);
        session.AilmentRandom = session.ChargeRandom = session.CombatRandom = session.DebuffRandom = session.DoomRandom = session.MaimRandom
            = session.StormRandom = session.StunRandom = session.TriggerRandom = dice;
        return session;
    }

    /// <summary>Another place in the row of the session's rolls.</summary>
    public static void SkipRolls(InstanceSessionPoe2 session, int count)
    {
        var random = (Random)typeof(InstanceSessionPoe2).GetField("_random", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!;
        for (int n = 0; n < count; n++) random.Next();
    }

    // The session has thousands of methods: they are sorted by name once, and the table never changes.
    static readonly ILookup<string, MethodInfo> Named = typeof(InstanceSessionPoe2)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).ToLookup(m => m.Name);

    // The method of that name; of several, the one these arguments fit.
    internal static MethodInfo OneOf(string method, BindingFlags flags, object?[] args)
    {
        var named = Named[method].Where(m => flags.HasFlag(m.IsPublic ? BindingFlags.Public : BindingFlags.NonPublic)).ToList();
        if (named.Count == 0) named = [.. Named[method]];      // it has become public since the test was written
        return named.Count == 1 ? named[0] : named.SingleOrDefault(m => Takes(m.GetParameters(), args)) ?? throw new MissingMethodException(nameof(InstanceSessionPoe2), $"{method} of {args.Length} ({named.Count} of that name)");
    }

    static bool Takes(ParameterInfo[] parameters, object?[] args) => args.Length <= parameters.Length && parameters.Skip(args.Length).All(p => p.IsOptional)
        && args.Zip(parameters).All(x => x.First is null ? !x.Second.ParameterType.IsValueType || Nullable.GetUnderlyingType(x.Second.ParameterType) is not null
            : x.Second.ParameterType.IsInstanceOfType(x.First));

    // Arguments left out take their defaults.
    public static object? Call(InstanceSessionPoe2 session, string method, params object?[] args)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var called = OneOf(method, hidden, args);
        var r = called.Invoke(session, [.. args, .. called.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)]);
        return r is IEnumerable<byte[]> m ? m.ToList() : r;
    }
}
