namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the player is Hindered now: by a monster's aura (BOSS-08; Agents/docs/poe2-hinder-aura.md) or by a hit. The buff
    /// and the slow are the player's debuffs' (InstanceSessionPoe2.PlayerDebuffs.cs, HinderAuraTick; _movementSlow is in the sheet).</summary>
    public bool Hindered { get { lock (_lock) return _hinderAura || observationTime < _hinderedByHitUntil; } }
}
