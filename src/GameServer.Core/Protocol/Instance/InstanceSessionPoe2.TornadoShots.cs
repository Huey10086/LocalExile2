using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What Tornado Shot and Blazing Vortex (The Flame of Hope) differ in. Both use the client's action TornadoShotNew (0x141c96330,
/// 0x141c966b0; build 27491293): the shots, as many as the skill fires projectiles, come down on a sunflower's spiral in the
/// secondary radius (0x141d77ad0), the first at the aim, each up to 200 ms late. Blazing Vortex fires 8 and may have 8 vortices,
/// and its damage over time is fire; Tornado Shot fires one, has one and deals physical damage.
/// Inferred: a tornado counts against the limit of its own skill only.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Where the shots of a use come down and how late each is, in seconds.
    private IEnumerable<((int X, int Y) Cell, double Late)> TornadoShots(AttackUse use, (int X, int Y) centre, int shots)
    {
        int radius = (int)Math.Round(use.Value(0, "active_skill_base_secondary_area_of_effect_radius") * use.Modifiers.RadiusMultiplier, MidpointRounding.AwayFromZero);
        return CrossbowRainPoe2.Spiral(use.Sequence, PlayerId, centre, Math.Max(1, shots), radius).Select(s => (s.Cell, s.LateMs / 1000.0));
    }

    // The oldest tornados of the skill that have to go before one more comes.
    private List<GroundTornado> TornadosOver(AttackUse use)
    {
        var own = _tornados.Where(t => t.Use.Gem.Effect.Id == use.Gem.Effect.Id).ToList();
        return [.. own.Take(own.Count - StandingLimit(use, WithFurtherSets(use, "base_number_of_tornado_shots_allowed")) + 1)];
    }

    // The damage over time a minute and its type, as the set's data name it.
    private static (Poe2DamageType Type, double PerMinute) TornadoDot(AttackUse use, int set)
    {
        if (use.Combat?.Sets?.FirstOrDefault(s => s.Set == set)?.Dot is { } dots)
            foreach (var (name, perMinute) in dots)
                if (Enum.TryParse<Poe2DamageType>(name, true, out var type)) return (type, perMinute);
        return (Poe2DamageType.Physical, 0);
    }

    // The key names the type, whose resistance the damage meets (SpellDot.Type).
    private static string TornadoDotKey(Poe2DamageType type) => type == Poe2DamageType.Physical ? "tornado_shot" : $"tornado_shot:{type}";

    private static string TornadoObject(AttackUse use) =>
        SkillObjectPoe2.VortexObject && use.Gem.Effect.ActiveSkill == "blazing_vortex" ? SkillObjectPoe2.FireTornado : SkillObjectPoe2.Tornado;
}
