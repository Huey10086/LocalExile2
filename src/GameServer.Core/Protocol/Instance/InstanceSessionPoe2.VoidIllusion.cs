using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Void Illusion (ActiveSkills void_illusion, build 27491293; granted by Grasp of the Void): "creates a short-lived Shade whenever you
/// dodge roll. Shades created this way have 1 Life, and Trigger an explosion if destroyed by an enemy Hit." The Shade is
/// <c>VoidIllusionSpawnPlayer</c>'s (2 s, no life of its own in the data), the explosion <c>ExplodeVoidIllusionPlayer</c>'s: an attack
/// with the weapon in 30 units (3 metres), with what the player has for the damage of Shades.
/// Inferred: the Shade stands where the roll began. Open: its art (base_skill_shade_duplicant_art_variation 3).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VoidIllusionEffect = "VoidIllusionPlayer", VoidShadeEffect = "VoidIllusionSpawnPlayer", VoidExplosion = "ExplodeVoidIllusionPlayer";

    private IEnumerable<byte[]> LeaveVoidIllusion((int X, int Y) cell, double now) =>
        PersistentOn(VoidIllusionEffect) && SocketedSkill(VoidIllusionEffect) is uint skill && SecondEffect(skill, VoidShadeEffect) is { } made
            ? CreateShade(skill, cell, now, made) : [];

    private IEnumerable<byte[]> VoidIllusionExplodes(ShadeEnd end, double now)
    {
        if (!end.Killed || _playerLife <= 0 || GemOf(end.SkillId)?.Gem.Effect.Id != VoidIllusionEffect) return [];
        // After what is under way: the blow that killed it is still being dealt out.
        Schedule(now, t => SecondEffect(end.SkillId, VoidExplosion) is { } blast && TriggeredUse(end.SkillId, blast, t, shade: true) is { } use
            ? [.. ShowTriggered(end.SkillId, blast, end.Cell), .. AttackArea(use, 0, end.Cell, SetRadius(use, 0), t)] : []);
        return [];
    }
}
