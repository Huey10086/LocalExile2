using System.Reflection;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Accounts;

/// <summary>
/// The fields of the save and of the line between Gateway and Auth that this build knows. Only Auth writes accounts and characters: beside
/// a Gateway of another build it kept nothing it did not know, and nobody was told. The Gateway asks for Auth's list when it starts
/// ("save_fields") and both say in their logs what the other one does not know. Nothing is refused.
/// </summary>
public static class SaveFields
{
    /// <summary>The build, with its commit where the build knew it.</summary>
    public static string Build { get; } = typeof(SaveFields).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>"SavedCraft.QualityType" and so on, sorted.</summary>
    public static IReadOnlyList<string> Known { get; } = [.. Of(typeof(Account), typeof(Character), typeof(ControlRequest), typeof(ControlResponse)).Order(StringComparer.Ordinal)];

    /// <summary>The records that these are made of, themselves among them.</summary>
    internal static IReadOnlyCollection<Type> Parts(params Type[] roots)
    {
        var found = new HashSet<Type>();
        var left = new Stack<Type>(roots);
        while (left.TryPop(out var type))
        {
            foreach (var inner in type.GetGenericArguments()) left.Push(inner);
            if (!roots.Contains(type) && !type.IsSubclassOf(typeof(SavedPart)) || !found.Add(type)) continue;
            foreach (var p in Properties(type)) left.Push(p.PropertyType);
        }
        return found;
    }

    static IEnumerable<string> Of(params Type[] roots) => Parts(roots).SelectMany(t => Properties(t).Select(p => $"{t.Name}.{p.Name}"));

    static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.Name != nameof(SavedPart.Unknown) && p.CanWrite);

    /// <summary>What a person should read about the other side, or null when it knows the same fields and is the same build.</summary>
    /// <param name="mine">"this Gateway" or "this Auth", and <paramref name="other"/> the other one.</param>
    /// <param name="fields">The other side's list; null: a build from before it gave one.</param>
    public static string? Difference(string mine, string other, string? build, IReadOnlyCollection<string>? fields)
    {
        const string Same = "Build and start Auth and Gateway from the same commit.";
        if (fields is null)
            return $"WARNING: {other} is an OLDER BUILD than {mine} ({Build}). What it does not know is LOST from the characters it saves. {Same}";
        List<string> there = [.. Known.Except(fields)], here = [.. fields.Except(Known).Order(StringComparer.Ordinal)];
        if (there.Count == 0 && here.Count == 0)
            return build == Build ? null : $"{other} is another build ({build ?? "unknown"}) than {mine} ({Build}); both know the same fields of the save";
        return $"WARNING: {other} ({build ?? "unknown"}) and {mine} ({Build}) are DIFFERENT BUILDS and do not know the same fields of the save."
            + (there.Count > 0 ? $" {other} does not know {Some(there)}." : "") + (here.Count > 0 ? $" {mine} does not know {Some(here)}." : "") + $" {Same}";
    }

    /// <summary>Where a record or a list of them holds fields that this build does not know: "SavedCraft.Name of the field".</summary>
    public static IEnumerable<string> UnknownIn(object? part) => part switch
    {
        null or string => [],
        SavedPart p => (p.Unknown?.Keys ?? Enumerable.Empty<string>()).Select(name => $"{p.GetType().Name}.{name}")
            .Concat(Properties(p.GetType()).SelectMany(x => UnknownIn(x.GetValue(p)))),
        System.Collections.IDictionary all => all.Values.Cast<object?>().SelectMany(UnknownIn),
        System.Collections.IEnumerable all => all.Cast<object?>().SelectMany(UnknownIn),
        _ => [],
    };

    static string Some(List<string> names) => names.Count <= 12 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(12))} and {names.Count - 12} more";
}
