// The sessions in the world, one per character. Auth lets the last session that loaded a character save it and refuses the
// earlier ones, so an earlier one still open would show its player a game nothing is kept of: it ends when the character
// enters again. (The client has a text for either end of a second login, BackendErrors rows 6 AlreadyLoggedOn and 9
// OtherAccountLoggedOn; refusing the new one would lock a player out after a crashed client.)
internal sealed class Poe2LiveSessions
{
    internal sealed record Entry(string Character, ulong Load, Action End);

    readonly Dictionary<string, Entry> _sessions = new(StringComparer.OrdinalIgnoreCase);

    // `load` is Auth's number for the session's load (higher: later); `end` closes its connection.
    public Entry Enter(string character, ulong load, Action end)
    {
        var entered = new Entry(character, load, end);
        Entry? earlier;
        lock (_sessions)
        {
            earlier = _sessions.GetValueOrDefault(character);
            if (earlier is null || earlier.Load < load) _sessions[character] = entered;
            else earlier = entered;   // two entered at once and the later load came here first
        }
        earlier?.End();
        return entered;
    }

    public void Leave(Entry session)
    {
        lock (_sessions)
            if (ReferenceEquals(_sessions.GetValueOrDefault(session.Character), session)) _sessions.Remove(session.Character);
    }

    public bool IsOnline(string character)
    {
        if (string.IsNullOrWhiteSpace(character)) return false;
        lock (_sessions) return _sessions.ContainsKey(character);
    }
}
