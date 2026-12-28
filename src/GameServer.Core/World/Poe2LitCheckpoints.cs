namespace GameServer.Core.World;

/// <summary>
/// The lit checkpoints of each character's area instances, in the Gateway's memory alone. A tester's own play of the official
/// game (reported 2026-12-25): area checkpoints stay lit for a while, as they think until the instance resets, and closing the
/// game and starting it again resets all of them; waypoints stay. So they last as long as the instance (a new one has another
/// number, <see cref="InstanceRegistry"/>), also through a death and a visit elsewhere, and a login forgets all the character has,
/// even where the instance still lives.
/// </summary>
public sealed class Poe2LitCheckpoints
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Logged> _characters = new(StringComparer.OrdinalIgnoreCase);

    // What a character lit since its login. A session from before a newer login keeps writing into the forgotten one.
    private sealed class Logged
    {
        public Dictionary<(ushort Area, ulong Instance), int[]> Lit { get; } = [];
    }

    /// <summary>The character enters an instance; <paramref name="login"/>: from the character screen, not from another area.</summary>
    public Visit Enter(string character, ushort area, ulong instance, bool login)
    {
        lock (_lock)
        {
            if (login || !_characters.TryGetValue(character, out var logged)) _characters[character] = logged = new();
            var key = (area, instance);
            return new(logged.Lit.GetValueOrDefault(key), list => { lock (_lock) logged.Lit[key] = [.. list]; });
        }
    }

    /// <summary>One visit: <paramref name="Before"/>, what the character lit there earlier (the session's list, the current one
    /// last; null: nothing), and <paramref name="Keep"/>, which takes the list at each change.</summary>
    public sealed record Visit(IReadOnlyList<int>? Before, Action<IReadOnlyList<int>> Keep);
}
