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
/// The one rule for all of these: a batch in which such a monster has died is cut behind the action's start, and what follows goes into the
/// client's next frame (InstanceSessionPoe2.ClientFrames.cs), a millisecond later as a rule: the client begins the action in the frame that
/// carries it (<see cref="InstanceSkillsPoe2.StartAtOnce"/>). Nothing is dropped and nothing overtakes. That a dead target is what ends the
/// action is inferred from the films (every shot not released, seven in all, was one of these; a death 9 ms after the start took nothing away).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the death of the monster an action names goes into a later frame than the action's start.</summary>
    public bool DeathsBehindStarts { get; set; } = true;

    /// <summary>The time at which messages leave now, on the clock of <see cref="Tick"/>: a long tick sends well after the time it was
    /// called for. Null: that time.</summary>
    public Func<double>? SentAt { get; set; }

    // An action started at a living monster by the player or her mirage; SentIn: when the client's frame begins that carries it, no value while it has not left.
    private sealed class NamedStart(uint target, byte[] message)
    {
        public uint Target { get; } = target;
        public byte[] Message { get; } = message;
        public double? SentIn;
    }

    private readonly List<NamedStart> _namedStarts = [];
    private readonly List<byte[]> _heldBack = [];

    // Notes the start of an action at a monster that lives.
    private byte[] Naming(uint? target, byte[] started)
    {
        if (DeathsBehindStarts && target is { } t && MonsterIndex(t) is not null) _namedStarts.Add(new(t, started));
        return started;
    }

    private bool HasDied(NamedStart start) => MonsterSlot(start.Target) is not null && MonsterIndex(start.Target) is null;

    // What leaves of a call's batch, behind what still waits.
    private IReadOnlyList<byte[]> AfterStarts(IReadOnlyList<byte[]> batch)
    {
        var sent = WithTypesTold(HitPlacesPoe2.WithTheirHits(BehindStarts(TellingCosts(WithManaRun(GloryBehindStarts(BlowsAfterDeaths(WithHitStuns(WithOwedLetGo(batch, observationTime)), PlayerId)), observationTime))), PlayerId));   // InstanceSessionPoe2.StunBar.cs, InstanceSessionPoe2.Flasks.cs
        CostsLeft();
        return InSight(sent);     // last: what waited is told or not by what the client has now (InstanceSessionPoe2.Sight.cs)
    }

    private IReadOnlyList<byte[]> BehindStarts(IReadOnlyList<byte[]> batch)
    {
        if (_heldBack.Count == 0 && _namedStarts.Count == 0) return batch;
        double begins = FrameBegins();
        IReadOnlyList<byte[]> all = _heldBack.Count == 0 ? batch : [.. _heldBack, .. batch];
        _heldBack.Clear();
        // Out of the area or the game: nothing waits for a monster there.
        if (!InWorld || LeavingTo is not null)
        {
            _namedStarts.Clear();
            return all;
        }
        _namedStarts.RemoveAll(s => s.SentIn < begins);
        if (_namedStarts.Any(s => s.SentIn is not null && HasDied(s)))     // without the frame clock two calls can share a frame
        {
            _heldBack.AddRange(all);
            return [];
        }
        for (int i = 0; i < all.Count && _namedStarts.Count > 0; i++)
        {
            if (_namedStarts.Find(s => ReferenceEquals(s.Message, all[i])) is not { } start) continue;
            start.SentIn = begins;
            if (!HasDied(start) || i + 1 == all.Count) continue;
            _heldBack.AddRange(all.Skip(i + 1));
            return [.. all.Take(i + 1)];
        }
        _namedStarts.RemoveAll(s => s.SentIn is null);   // made and not sent
        return all;
    }
}
