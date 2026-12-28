using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// After the Beast: a click on the Hooded One (<see cref="Poe2QuestObjects.HoodedMentorBeast"/>) runs his option's script. The
/// client plays StabSequence, the player is held meanwhile, and MovePlayerToTelepad then puts him on the beach, where
/// Doryani's WakeUp ends the scene.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The level's telepads, number to cell.</summary>
    public IReadOnlyDictionary<int, (int X, int Y)> Telepads { get; init; } = new Dictionary<int, (int X, int Y)>();

    private double _toTelepadAt = double.PositiveInfinity;
    private int _toTelepad;

    private IEnumerable<byte[]> StartBeastEnd(int npc, double now)
    {
        if (!string.Equals(_objects[npc].TypePath, Poe2QuestObjects.HoodedMentorBeast, StringComparison.OrdinalIgnoreCase)
            || !double.IsPositiveInfinity(_toTelepadAt)
            || _objects[npc].Talks.Values.Select(t => Poe2QuestTriggers.MoveToTelepad(t.Script)).FirstOrDefault(m => m is not null) is not { } move
            || !Telepads.ContainsKey(move.Telepad)) yield break;
        (_toTelepad, _toTelepadAt) = (move.Telepad, now + move.Seconds);
        CutPlayerAction(now);
        _sceneUntil = _toTelepadAt;
        HoldWalk(now);
        if (Poe2ClientFunctions.Of(Poe2QuestObjects.HoodedMentorBeast, "StabSequence") is { } stab)
            foreach (var m in CallClientFunction(ServerObjectId(npc), stab)) yield return m;
    }

    private IEnumerable<byte[]> BeastEndTick(double now)
    {
        if (now < _toTelepadAt || _pausedAt is not null) yield break;
        _toTelepadAt = double.PositiveInfinity;
        foreach (var m in TakeInAreaTransition(Telepads[_toTelepad], now)) yield return m;
        foreach (var m in SetQuestFlags([Poe2QuestObjects.MovedToBeach])) yield return m;
        int doryani = Array.FindIndex(_objects, o => string.Equals(o.TypePath, Poe2QuestObjects.DoryaniAtBeach, StringComparison.OrdinalIgnoreCase));
        if (doryani < 0 || Poe2ClientFunctions.Of(Poe2QuestObjects.DoryaniAtBeach, "WakeUp") is not { } wake) yield break;
        foreach (var m in CallClientFunction(ServerObjectId(doryani), wake)) yield return m;
        DelayFlags([(Poe2QuestObjects.FinalCinematicSeen, Poe2QuestObjects.WakeUpSeconds)], now);
    }
}
