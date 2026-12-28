using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace GameServer.TestSupport;

/// <summary>
/// For the tests that change state the whole process shares (a server switch, the served areas, an environment variable):
/// derive the class from this and put it in <c>[Collection(SharedState.Name)]</c>. xUnit runs the collection alone, after
/// the tests that run in parallel, and the server's static fields are put back after each test as they were before it.
/// <see cref="SharedStateGuard"/> finds the classes that need it.
/// </summary>
public abstract class SharedState : IDisposable
{
    public const string Name = "Shared state";

    /// <summary>Fields that only keep what was loaded once, the same whoever comes first: no test sees the difference.</summary>
    internal static readonly HashSet<string> Caches =
        ["Poe2AnimationClips._shared", "Poe2HitTypes._shared", "Poe2PlayerClips._shared"];

    static readonly ConcurrentDictionary<Assembly, FieldInfo[]> Fields = new();
    static readonly ConcurrentDictionary<Assembly, IDictionary[]> Tables = new();

    readonly List<(FieldInfo Field, object? Value)> _before =
        [.. OwnAssemblies(typeof(SharedState).Assembly).SelectMany(a => Fields.GetOrAdd(a, Changeable)).Select(f => (f, f.GetValue(null)))];

    // The server's tables are not replaced but filled: what is in them.
    readonly List<(IDictionary Table, DictionaryEntry[] Entries)> _tables =
        [.. OwnAssemblies(typeof(SharedState).Assembly).SelectMany(a => Tables.GetOrAdd(a, FilledTables)).Select(t => (t, Entries(t)))];

    public virtual void Dispose()
    {
        foreach (var (table, entries) in _tables)
        {
            if (table.Count == entries.Length && entries.All(e => table.Contains(e.Key) && Equals(table[e.Key], e.Value))) continue;
            table.Clear();
            foreach (var e in entries) table[e.Key] = e.Value;
        }
        foreach (var (field, value) in _before)
            if (!Equals(field.GetValue(null), value)) field.SetValue(null, value);
        GC.SuppressFinalize(this);
    }

    static IEnumerable<FieldInfo> StaticFields(Assembly assembly) => assembly.GetTypes().Where(t => !t.ContainsGenericParameters)
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));

    static FieldInfo[] Changeable(Assembly assembly) => [.. StaticFields(assembly).Where(IsShared)];

    static IDictionary[] FilledTables(Assembly assembly) => [.. StaticFields(assembly)
        .Where(f => f.FieldType is { IsGenericType: true } t && t.GetGenericTypeDefinition() == typeof(ConcurrentDictionary<,>))
        .Select(f => (IDictionary)f.GetValue(null)!)];

    static DictionaryEntry[] Entries(IDictionary table)
    {
        var entries = new List<DictionaryEntry>();
        for (var e = table.GetEnumerator(); e.MoveNext();) entries.Add(e.Entry);
        return [.. entries];
    }

    /// <summary>A static field the running server can change: not a constant, a cache, a thread's own or the compiler's.</summary>
    internal static bool IsShared(FieldInfo f) =>
        f is { IsStatic: true, IsInitOnly: false, IsLiteral: false } && !IsGenerated(f.DeclaringType!)
        && !f.IsDefined(typeof(ThreadStaticAttribute)) && !Caches.Contains($"{f.DeclaringType!.Name}.{f.Name}");

    internal static bool IsGenerated(Type t) => t.Name.StartsWith('<') || t.IsDefined(typeof(CompilerGeneratedAttribute));

    /// <summary>The assemblies of this repository that <paramref name="tests"/> uses, directly or through another; not itself.</summary>
    internal static IReadOnlyCollection<Assembly> OwnAssemblies(Assembly tests)
    {
        var found = new HashSet<Assembly>();
        void Add(Assembly a)
        {
            foreach (var name in a.GetReferencedAssemblies())
                if (name.Name!.StartsWith("GameServer.", StringComparison.Ordinal)
                    && Assembly.Load(name) is var used && found.Add(used)) Add(used);
        }
        Add(tests);
        return found;
    }
}

[CollectionDefinition(SharedState.Name, DisableParallelization = true)]
public sealed class SharedStateCollection;
