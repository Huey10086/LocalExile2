namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The monster an action names outlives the action's start on the client.
///
/// An action (0x1c8) whose target is dead when the client first plays it is begun and never comes to its contact: no arrow, no
/// hit, and the player stands there until the next one. A use at a monster that is dead already goes to the ground where it fell
/// (HandleLocked). But the monster can also die after the answer is made and before the client has begun it: in the same tick, by
/// the hits of the shot before (live 2026-12-27, 01:45:36: a tick of 153 ms made the answer first and the death after it, and both left at
/// once; the one arrow of 31 not released), or in a batch that the client reads in the same frame.
///
/// The one rule for all of these: a batch in which such a monster has died is cut behind the action's start, and what follows waits
/// until the client has had a frame (<see cref="StartSeenSeconds"/>). Nothing is dropped and nothing overtakes. That a dead target is
/// what ends the action is inferred from the films (every shot not released, seven in all, was one of these; a death 9 ms after the
/// start took nothing away); the time is ours, a frame at 30 a second.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How long after an action's start the death of the monster it names goes out at the earliest; 0 turns the rule off.</summary>
    public double StartSeenSeconds { get; set; } = 0.035;

    /// <summary>The time at which messages leave now, on the clock of <see cref="Tick"/>: a long tick sends well after the time it was
    /// called for. Null: that time.</summary>
    public Func<double>? SentAt { get; set; }

    // An action started at a living monster by the player or her mirage; Until: when the client has begun it, no value while it has not left.
    private sealed class NamedStart(uint target, byte[] message)
    {
        public uint Target { get; } = target;
        public byte[] Message { get; } = message;
        public double? Until;
    }

    private readonly List<NamedStart> _namedStarts = [];
    private readonly List<byte[]> _heldBack = [];
    private double _heldUntil;

    // Notes the start of an action at a monster that lives.
    private byte[] Naming(uint? target, byte[] started)
    {
        if (StartSeenSeconds > 0 && target is { } t && MonsterIndex(t) is not null) _namedStarts.Add(new(t, started));
        return started;
    }

    private bool HasDied(NamedStart start) => MonsterSlot(start.Target) is not null && MonsterIndex(start.Target) is null;

    // What leaves of a batch made for `now`, behind what still waits.
    private IReadOnlyList<byte[]> AfterStarts(IReadOnlyList<byte[]> batch, double now)
    {
        batch = BlowsAfterDeaths(WithHitStuns(batch), PlayerId);   // InstanceSessionPoe2.StunBar.cs
        if (_heldBack.Count == 0 && _namedStarts.Count == 0) return batch;
        now = Math.Max(now, SentAt?.Invoke() ?? now);
        IReadOnlyList<byte[]> all = _heldBack.Count == 0 ? batch : [.. _heldBack, .. batch];
        _heldBack.Clear();
        // Out of the area or the game: nothing waits for a monster there.
        if (!InWorld || LeavingTo is not null)
        {
            _namedStarts.Clear();
            return all;
        }
        _namedStarts.RemoveAll(s => s.Until <= now);
        var waiting = _namedStarts.Where(s => s.Until is not null && HasDied(s)).ToList();
        if (waiting.Count > 0)
        {
            _heldBack.AddRange(all);
            _heldUntil = waiting.Max(s => s.Until!.Value);
            return [];
        }
        for (int i = 0; i < all.Count && _namedStarts.Count > 0; i++)
        {
            if (_namedStarts.Find(s => ReferenceEquals(s.Message, all[i])) is not { } start) continue;
            start.Until = now + StartSeenSeconds;
            if (!HasDied(start) || i + 1 == all.Count) continue;
            _heldBack.AddRange(all.Skip(i + 1));
            _heldUntil = start.Until.Value;
            return [.. all.Take(i + 1)];
        }
        _namedStarts.RemoveAll(s => s.Until is null);   // made and not sent
        return all;
    }
}
