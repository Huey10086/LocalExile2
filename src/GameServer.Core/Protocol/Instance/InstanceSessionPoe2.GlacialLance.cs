namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Glacial Lance: "leaves icy fragments in its wake. The fragments Chill nearby enemies. Consumes a Frenzy Charge if possible to cause
/// the glacial fragments created by the first Projectile to explode outwards after a short duration". By the sets' stats: a fragment
/// chills within the skill's area radius for base_skill_effect_duration, or explodes after base_secondary_skill_effect_duration within
/// the second set's radius. Inferred, the client has no number for them: a fragment for each half radius of the flight (what is near
/// it is then in their reach), of which the client is shown every other one, that the lance's explosions hit an enemy once, and that the fragments chill as Chilled Ground does.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string GlacialLance = "GlacialLancePlayer";

    public const string LanceFragmentObject = "Metadata/Effects/Spells/spear_blazinglance/ice_mine";

    // The lance flew on from `flown` to `reach` (cells).
    private void LanceWake(SkillProjectile p, double flown, double reach, double now)
    {
        if (!HitDebuffs || p.Use is not { } use || use.Gem.Effect.Id != GlacialLance) return;
        double chills = AreaCells(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        if (chills <= 0) return;
        bool explodes = use.Frenzied && p.VolleyIndex == 0;
        double seconds = use.Value(0, explodes ? "base_secondary_skill_effect_duration" : "base_skill_effect_duration") / 1000.0 * (explodes ? 1 : use.Modifiers.DurationMultiplier);
        double step = chills / 2;
        for (int k = (int)Math.Floor(flown / step) + 1; k * step <= reach; k++)
        {
            double along = k * step;
            var cell = ((int)Math.Round(p.X + p.Ux * along), (int)Math.Round(p.Y + p.Uy * along));
            double at = p.Release + along / p.CellsPerSecond;
            uint id = k % 2 != 0 ? 0 : PlaceSkillObject(LanceFragmentObject, cell, now, owner: PlayerId);
            _stormMessages.AddRange(AddGround(new("ChilledGround", 0, cell, chills, seconds, Hostile: false, Dot: [], Key: $"lance:{use.SkillId}", Limit: int.MaxValue) { Seen = false }, now));
            Schedule(at + seconds, t =>
            {
                var sent = new List<byte[]>();
                if (id != 0) sent.Add(RemoveWorldObject(id));
                if (!explodes) return sent;
                var (min, max) = use.Damage(1);
                double radius = SetRadius(use, 1) + AreaSlack;
                for (int i = 0; i < _monsters.Count; i++)
                    if (_monsterLife[i] > 0 && Distance(MonsterCell(i, t), cell) <= radius + MonsterBody(i).TargetingSize && p.Shattered.Add(i))
                        sent.AddRange(HitMonster(i, min, max, 0, cell, melee: false, t, use, 1));
                return sent;
            });
        }
    }
}
