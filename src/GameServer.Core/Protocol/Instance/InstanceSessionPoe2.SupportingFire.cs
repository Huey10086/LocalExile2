using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Supporting Fire (SupportingFirePlayer, the Tactician's "Unleash Hell!"): one Artillery Squad (MonsterVarieties row 2612), which cannot be
/// damaged, never walks (its .ot's Pathfinding immobile) and has no AI (NoAi.ais). Its Command is Death From Above
/// (DeathFromAboveDaemonMinion): "Fires a flare at a target location, attaching to an enemy if it lands on one, then launches a series of
/// arrow volleys centred around the flare."
/// <para>The volleys are the client's action DeathFromAbove (1.0.1): from the contact on, the first after 0.5 s (0x141c5f250), the next each
/// <c>death_from_above_volley_delay_ms</c> later (0x141c5f1f6), each where the flare's enemy is by then. A volley (0x141674dc0, 0x141c5f340)
/// hits from 0.3 s after it was let go, in a rectangle round the flare: as long as the first radius says ("Volley length is {0} metres"),
/// along the line from the squad to the aim, as wide as the second. The arrows pass over it from the near end to the far one in 0.5 s
/// (0x141c6be00), an enemy is hit when they reach it, and only with a clear line to the flare. The client reads no
/// <c>explosion_delay_ms</c> there.</para>
/// <para>Ours: "take up positions behind you" is the player's own cell at the Command, on the same line to the aim.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>From the contact to the first volley, from a volley to its first hits, and how long it takes to pass (seconds).</summary>
    public const double FirstVolleySeconds = 0.5, VolleyFallSeconds = 0.3, VolleyPassSeconds = 0.5;

    private static bool IsSquad(Minion m) => m.Monster.VarietyId == Poe2SkillKinds.ArtillerySquad;

    private IEnumerable<byte[]> DeathFromAbove(Minion by, MinionCommand skill, (int X, int Y) aim, uint? target, double now)
    {
        var from = MinionCell(by, now);
        double away = Distance(from, aim), dx = away > 0 ? (aim.X - from.X) / away : 1, dy = away > 0 ? (aim.Y - from.Y) / away : 0;
        int flared = target is uint id ? Enumerable.Range(0, _monsters.Count).FirstOrDefault(i => MonsterId(i) == id, -1) : -1;
        double reach = MinionReach(by), length = AreaCells(skill.Stat("active_skill_base_area_of_effect_radius"), reach),
            width = AreaCells(skill.Stat("active_skill_base_secondary_area_of_effect_radius"), reach), apart = skill.Stat("death_from_above_volley_delay_ms") / 1000.0;
        for (int k = 0; k < skill.Stat("death_from_above_number_of_volleys"); k++)
            Schedule(now + FirstVolleySeconds + k * apart + VolleyFallSeconds, t => Volley(t));
        return [];

        List<byte[]> Volley(double at)
        {
            var centre = flared >= 0 ? MonsterCell(flared, at) : aim;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterAlive(i)) continue;
                var c = MonsterCell(i, at);
                double size = MonsterBody(i).TargetingSize, along = (c.X - centre.X) * dx + (c.Y - centre.Y) * dy, across = (c.X - centre.X) * dy - (c.Y - centre.Y) * dx;
                if (Math.Abs(along) > length / 2 + size || Math.Abs(across) > width / 2 + size || !ShotLineClear(centre, c)) continue;
                int struck = i;
                Schedule(at + Math.Clamp(along / length + 0.5, 0, 1) * VolleyPassSeconds,
                    t => by.Life > 0 && _minions.Contains(by) ? MoveHits(by, skill.Skill.Id, [struck], skill.Damage, t, command: true) : []);
            }
            return [];
        }
    }
}
