using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Squire's Earthrend: its fissure and the Buried Blade at its end by the player's rules (InstanceSessionPoe2.BuriedBlades.cs), with his
/// weapon and items. The blade stands among the player's, so that the player's Charged Slash charges it ("Buried Blades", maxroll's
/// Charged Slash build: web); its beams hit for him. That both share the one limit, the player's being asked, is inferred.
/// Not built: the row of blades from Ready Stance, which he has none of, and the branches and further fissures of supports.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const int FissureSteps = 10;     // of its half second (ours)

    private void SquireFissure(Minion m, SquireSkill k, Poe2Gems.Hit hit, int target, (int X, int Y) aim, (int X, int Y) at, SquireEmpowers? empowered, bool command,
        double contact, Action<double, Func<double, List<byte[]>>> later)
    {
        double length = SkillModifiers.Radius(k.Gem!.Effect.Stat(k.Combat, 1, "active_skill_base_area_of_effect_radius"), k.Modifiers?.RadiusMultiplier ?? 1);
        var end = BuriedBladesPoe2.FissureEnd(at, (aim.X - at.X, aim.Y - at.Y), length, _walkable);
        var struck = new HashSet<int>();
        for (int n = 1; n <= FissureSteps; n++)
        {
            double share = n / (double)FissureSteps;
            later(contact + BuriedBladesPoe2.FissureSeconds * share, t =>
            {
                var head = (at.X + (end.X - at.X) * share, at.Y + (end.Y - at.Y) * share);
                var sent = SquireStrikes(m, k, hit, target, aim, empowered, command, t,
                    which: i => BuriedBladesPoe2.Reaches(at, head, MonsterCell(i, t), MonsterBody(i).TargetingSize) && struck.Add(i));
                if (share == 1) sent.AddRange(RaiseSquireBlade(m, k, end, t));
                return sent;
            });
        }
    }

    private List<byte[]> RaiseSquireBlade(Minion m, SquireSkill k, (int X, int Y) cell, double now)
    {
        if (k.Follows is not { Gem: { } gem } blade) return [];
        var sent = new List<byte[]>();
        var use = new AttackUse(m.SkillId, gem, blade.Combat, blade.Weapon, blade.Modifiers ?? NoSupports, false);
        int limit = use.Value(0, BuriedBladesPoe2.Limit) + PassiveStatBag().GetValueOrDefault(BuriedBladesPoe2.Limit) + use.Modifiers.Stat(BuriedBladesPoe2.Limit);
        while (_blades.Count > 0 && _blades.Count >= Math.Max(1, limit)) sent.AddRange(EndBlade(_blades[0]));
        var made = new Blade(use, cell, now + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier)
        {
            Type = BuriedBladesPoe2.Object + "ABC"[_random.Next(3)], By = (m, blade),
        };
        if (SkillObjectPoe2.Enabled && Poe2Build.Is100)
        {
            (made.Object, var create) = SpawnObject(made.Type, new SkillObjectPoe2(made.Type, cell.X, cell.Y).Blob(), now);
            sent.Add(create);
        }
        _blades.Add(made);
        Schedule(now + BuriedBladesPoe2.SpawnSeconds, t => SquireTriggers(m, blade, cell, t));
        return sent;
    }

    // The beams of a charged blade of his: the further set's hit on the nearest enemies.
    private void SquireBeams(Blade b, Minion m, SquireSkill k, double now)
    {
        double radius = SetRadius(b.Use, 1);
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, b.Cell, radius, now))
            .OrderBy(i => Distance(MonsterCell(i, now), b.Cell)).Take(b.Use.Value(1, "blade_pillar_number_of_beams_to_create")).ToHashSet();
        if (near.Count == 0 || k.Combat?.Sets?.FirstOrDefault(s => s.Set == 1) is not { } beam) return;
        Schedule(now + BuriedBladesPoe2.BeamHitSeconds, t =>
        {
            if (m.Life <= 0 || !_minions.Contains(m)) return [];
            var before = _squireUses;
            _squireUses = k with { Set = 1 };
            try { return SquireStrikes(m, _squireUses, new(beam.Multiplier, 0), -1, b.Cell, null, false, t, which: near.Contains); }
            finally { _squireUses = before; }
        });
    }
}
