using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Spear of Solaris: "When you have maximum Glory you may call forth the Azmeri goddess Solaris, jumping backwards and throwing your Spear in
/// the air. On landing the spear deals heavy damage in an area, then calls a divine skybeam that pulses periodically and creates expanding
/// Ignited Ground. Modifiers to number of Projectiles fired do not apply to this skill." Its sets are the impact, the pulses
/// (solaris_spear_number_of_pulses, one each solaris_spear_pulse_delay_ms) and the ground, which "Gains Radius over the Ground Spear's
/// lifetime, up to 100 % more at the end". The Glory is every such gem's (InstanceSessionPoe2.GemGlory.cs).
/// <para>Inferred: the spear's lifetime is that of its pulses, the first comes one delay after the impact, and the ground grows evenly. Ours: the
/// spear falls for as long as every other rain of an attack (<see cref="RainFallSeconds"/>).
/// The jump backwards is its clip's (431.16 units, player-clips.json). The client's ground object keeps its first size.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SpearOfSolaris = "SpearOfSolarisPlayer";

    private void ThrowSolaris(AttackUse use, (int X, int Y) centre, double contact)
    {
        const int Pulse = 1, Burning = 2;
        double land = contact + RainFallSeconds, each = use.Value(Pulse, "solaris_spear_pulse_delay_ms") / 1000.0;
        int pulses = use.Value(Pulse, "solaris_spear_number_of_pulses");
        string key = $"solaris:{use.SkillId}:{contact}";
        Schedule(land, t =>
        {
            double radius = SetRadius(use, Burning);
            return
            [
                .. AttackArea(use, 0, centre, SetRadius(use, 0), t),
                .. AddGround(new("IgnitedGround", 0, centre, radius, pulses * each, Hostile: false, Dot: [], Key: key) { Grows = GroundGrowth(use.Modifiers, 0, 0), Stand = (i, now) => StandInFire(use, Burning, i, now) }, t),
            ];
        });
        for (int k = 1; k <= pulses; k++)
        {
            double grown = 1 + (double)k / pulses * use.Value(Burning, "solaris_spear_ground_expands_to_+%_final_by_skill_end") / 100.0;
            Schedule(land + k * each, t =>
            {
                if (_grounds.FirstOrDefault(g => g.Spec.Key == key) is { } ground) ground.Spec = ground.Spec with { RadiusCells = SetRadius(use, Burning) * grown };
                return AttackArea(use, Pulse, centre, SetRadius(use, Pulse), t);
            });
        }
    }

    // An attack's ignited ground: as a spell's (IgnitedGroundOf), by the middle of its own set's fire damage.
    private IEnumerable<byte[]> StandInFire(AttackUse use, int set, int i, double now)
    {
        var (min, max) = use.Damage(set);
        double fire = AttackDamageTypes(use, set, (min + max) / 2.0, 0.5).Fire;
        return fire <= 0 ? [] : ApplyHitAilments(use.SkillId, s => AilmentStat(use, set, s), f => f == OnIgnitedGround || use.Has(set, f), use.Modifiers, i,
            [(Poe2DamageType.Fire, Math.Max(1, (int)Math.Round(fire)))], now, attack: true);
    }
}
