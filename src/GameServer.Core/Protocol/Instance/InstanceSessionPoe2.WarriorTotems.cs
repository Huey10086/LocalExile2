using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Warrior's totems (1.0, build 27491293). Shockwave Totem: "Jagged Ground erupts when hit by this Slam, damaging enemies standing
/// on it", with the further set of the totem's slam (ShockwaveTotemJaggedQuakePlayer). Inferred, for the text says no more: the ground
/// stays, and each patch the slam's area touches erupts of its own.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string TotemQuake = "ShockwaveTotemQuakePlayer", JaggedKey = "jagged:";

    private IEnumerable<byte[]> EruptJagged(Minion m, Poe2Monsters.Attack attack, (int X, int Y) at, double now)
    {
        if (!HitDebuffs || SkillKind(m.SkillId)?.Gem.Effect.Id != "ShockwaveTotemPlayer" || _gemTable.Triggered(TotemQuake) is not { } quake
            || GemOf(m.SkillId) is not { } gem || quake.At(gem.Level)?.Combat?.Sets is not { Count: > 1 } sets) yield break;
        // The attack has the slam's share of the weapon's damage in it already.
        double share = (10_000 + sets[1].Multiplier) / (double)(10_000 + sets[0].Multiplier);
        foreach (var ground in _grounds.Where(g => g.Spec.Key.StartsWith(JaggedKey, StringComparison.Ordinal)
            && Distance(at, ((int)g.Spec.Centre.X, (int)g.Spec.Centre.Y)) <= m.TotemRadius + g.Radius(now)).ToList())
            foreach (var msg in TotemHits(m, attack, i => Covers(ground, MonsterCell(i, now), now), share, now)) yield return msg;
    }
}
