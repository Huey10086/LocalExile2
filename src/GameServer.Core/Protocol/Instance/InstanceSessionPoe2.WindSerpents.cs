using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Wind Serpent's Fury: "Consume all Frenzy Charges to perform a gigantic spear thrust that Knocks Back enemies. For each Frenzy Charge
/// consumed, a Wind Serpent follows in the spear's wake. Each Serpent also damages and Knocks Back enemies." The gem's own texts name the
/// radii: "Thrust length", "Thrust width", "Serpent length", "Serpent width"; it needs active_skill_requires_X_frenzy_charges.
/// The knockback is base_knockback_distance / 100 cells before the enemy's pushiness (Poe2Knockback): 15 by the thrust and 5 by a serpent, whose set adds its own -1000 to
/// the thrust's 1500; three times as far for a unique enemy.
/// A base_knockback_distance of its own knocks back without the flag: the client counts such a hit as one that does (0x141c91b9d, 0x141ee1e6d).
/// <para>Ours: a serpent follows every <see cref="SerpentSeconds"/>.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string WindSerpents = "WindSerpentsFuryPlayer";
    private const int Serpent = 1;

    /// <summary>The time between two serpents (seconds, ours: a push lasts 0.11 s).</summary>
    public const double SerpentSeconds = 0.2;

    private void ThrustWithSerpents(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        for (int k = 0; k <= use.SpiralCharges; k++)
        {
            int set = k == 0 ? 0 : Serpent;
            double length = AreaCells(use.Value(set, "active_skill_base_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier,
                half = AreaCells(use.Value(set, "active_skill_base_secondary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier / 2;
            Schedule(contact + k * SerpentSeconds, t => ThrustAlong(use, set, from, FullLength(from, aim, length), half + AreaSlack, t), cancellable: k == 0);
        }
    }

    // The point a length away in the aim's direction, however near the aim is.
    private static (int X, int Y) FullLength((int X, int Y) from, (int X, int Y) aim, double length)
    {
        double aimed = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        return aimed == 0 ? from : ((int)Math.Round(from.X + aim.X * length / aimed), (int)Math.Round(from.Y + aim.Y * length / aimed));
    }

    private IEnumerable<byte[]> ThrustAlong(AttackUse use, int set, (int X, int Y) from, (int X, int Y) to, double half, double now)
    {
        var (min, max) = use.Damage(set);
        for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && FromLine(MonsterCell(i, now), from, to) <= half + MonsterBody(i).TargetingSize)
                foreach (var msg in HitMonster(i, min, max, 0, from, melee: true, now, use, set)) yield return msg;
        PoisonPustules(use, set, cell => FromLine(cell, from, to) <= half, now);
        foreach (var msg in HitStanding(use, set, min, max, from, (cell, size) => FromLine(cell, from, to) <= half + size, projectile: false, now)) yield return msg;
    }
}
