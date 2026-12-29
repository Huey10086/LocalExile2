namespace GameServer.Core.World;

/// <summary>
/// In-memory party membership model (PARTY-03): tracks each party's leader, members and open invites and decides whether
/// an invite, accept, leave or kick is allowed. Sends no network messages; every character belongs to at most one party.
/// </summary>
public sealed class Poe2PartyRegistry
{
    /// <summary>PoE2 maximum party size (6 players).</summary>
    public const int DefaultMaxSize = 6;

    /// <summary>Immutable snapshot of one party's state.</summary>
    public sealed record Party(uint Id, string Leader, IReadOnlyList<string> Members, IReadOnlyList<string> Invites);

    /// <summary>Why a party operation was refused.</summary>
    public enum PartyError
    {
        None,
        InvalidName,
        SelfInvite,
        NotLeader,
        AlreadyInParty,
        AlreadyInvited,
        PartyFull,
        InviteNotFound,
        NotInParty,
        TargetNotInParty,
        CannotKickSelf,
    }

    /// <summary>Outcome of an invite, accept, leave or kick operation.</summary>
    public sealed record Result(bool Ok, PartyError Error = PartyError.None, Party? Party = null);

    private sealed class State(uint id, string leader)
    {
        public uint Id { get; } = id;
        public string Leader { get; set; } = leader;
        public List<string> Members { get; } = [leader];
        public List<string> Invites { get; } = [];

        public Party Snapshot() => new(Id, Leader, [.. Members], [.. Invites]);
    }

    private readonly object _lock = new();
    private readonly int _maxSize;
    private readonly Dictionary<uint, State> _parties = [];
    private readonly Dictionary<string, uint> _membership = new(StringComparer.OrdinalIgnoreCase);
    private uint _nextId = 1;

    public Poe2PartyRegistry(int maxSize = DefaultMaxSize)
    {
        if (maxSize < 2) throw new ArgumentOutOfRangeException(nameof(maxSize), "Party size limit must be at least 2.");
        _maxSize = maxSize;
    }

    /// <summary>The maximum number of members allowed in one party.</summary>
    public int MaxSize => _maxSize;

    /// <summary>The party <paramref name="character"/> currently belongs to, or null.</summary>
    public Party? Of(string character)
    {
        if (string.IsNullOrWhiteSpace(character)) return null;
        lock (_lock)
            return _membership.TryGetValue(character.Trim(), out uint id) && _parties.TryGetValue(id, out var state)
                ? state.Snapshot() : null;
    }

    /// <summary>Invites <paramref name="invitee"/> into <paramref name="inviter"/>'s party (creating one if needed).</summary>
    public Result Invite(string inviter, string invitee)
    {
        string from = inviter?.Trim() ?? "", to = invitee?.Trim() ?? "";
        if (from.Length == 0 || to.Length == 0) return Fail(PartyError.InvalidName);
        if (Same(from, to)) return Fail(PartyError.SelfInvite);
        lock (_lock)
        {
            if (_membership.ContainsKey(to)) return Fail(PartyError.AlreadyInParty);
            if (_membership.TryGetValue(from, out uint id))
            {
                var party = _parties[id];
                if (!Same(party.Leader, from)) return Fail(PartyError.NotLeader);
                if (party.Members.Count >= _maxSize) return Fail(PartyError.PartyFull);
                if (party.Invites.Any(n => Same(n, to))) return Fail(PartyError.AlreadyInvited);
                party.Invites.Add(to);
                return new(true, PartyError.None, party.Snapshot());
            }
            var created = new State(_nextId++, from);
            created.Invites.Add(to);
            _parties[created.Id] = created;
            _membership[from] = created.Id;
            return new(true, PartyError.None, created.Snapshot());
        }
    }

    /// <summary>Accepts an open invite to <paramref name="partyId"/> for <paramref name="invitee"/>.</summary>
    public Result Accept(string invitee, uint partyId)
    {
        string who = invitee?.Trim() ?? "";
        if (who.Length == 0) return Fail(PartyError.InvalidName);
        lock (_lock)
        {
            if (_membership.ContainsKey(who)) return Fail(PartyError.AlreadyInParty);
            if (!_parties.TryGetValue(partyId, out var party)) return Fail(PartyError.InviteNotFound);
            int inviteIndex = party.Invites.FindIndex(n => Same(n, who));
            if (inviteIndex < 0) return Fail(PartyError.InviteNotFound);
            if (party.Members.Count >= _maxSize) return Fail(PartyError.PartyFull);
            party.Invites.RemoveAt(inviteIndex);
            party.Members.Add(who);
            _membership[who] = party.Id;
            return new(true, PartyError.None, party.Snapshot());
        }
    }

    /// <summary>Removes <paramref name="member"/> from their party, promoting the next member if the leader leaves and
    /// disbanding the party when the last member leaves.</summary>
    public Result Leave(string member)
    {
        string who = member?.Trim() ?? "";
        if (who.Length == 0) return Fail(PartyError.InvalidName);
        lock (_lock)
        {
            if (!_membership.TryGetValue(who, out uint id) || !_parties.TryGetValue(id, out var party))
                return Fail(PartyError.NotInParty);
            _membership.Remove(who);
            int index = party.Members.FindIndex(n => Same(n, who));
            if (index >= 0) party.Members.RemoveAt(index);
            if (party.Members.Count == 0)
            {
                _parties.Remove(id);
                return new(true, PartyError.None, null);
            }
            if (Same(party.Leader, who)) party.Leader = party.Members[0];
            return new(true, PartyError.None, party.Snapshot());
        }
    }

    /// <summary>Removes <paramref name="target"/> from <paramref name="actor"/>'s party; only the leader may kick.</summary>
    public Result Kick(string actor, string target)
    {
        string by = actor?.Trim() ?? "", who = target?.Trim() ?? "";
        if (by.Length == 0 || who.Length == 0) return Fail(PartyError.InvalidName);
        if (Same(by, who)) return Fail(PartyError.CannotKickSelf);
        lock (_lock)
        {
            if (!_membership.TryGetValue(by, out uint id) || !_parties.TryGetValue(id, out var party))
                return Fail(PartyError.NotInParty);
            if (!Same(party.Leader, by)) return Fail(PartyError.NotLeader);
            int index = party.Members.FindIndex(n => Same(n, who));
            if (index < 0) return Fail(PartyError.TargetNotInParty);
            party.Members.RemoveAt(index);
            _membership.Remove(who);
            return new(true, PartyError.None, party.Snapshot());
        }
    }

    private static Result Fail(PartyError error) => new(false, error, null);
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
