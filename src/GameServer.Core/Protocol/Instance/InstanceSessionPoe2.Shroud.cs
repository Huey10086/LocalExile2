using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shroud (build 27491293, action ShadowSmokeBomb, vtable 0x1438d55c0): "Cloak yourself in shadow, dash in the target direction and enter
/// Stealth, creating a Shade at your previous location. Targets near the Shade take minor damage and are Blinded, and Unique monsters are
/// Blinded in a much larger radius."
/// <para>The clip (shroud.atl, 750 ms): dash_start and contact at 250 ms, use_cooldown at 281 ms, dash_end at 725 ms. The dash (0x1420384c0) goes
/// to the aimed cell, at most shadow_smoke_bomb_travel_distance (0x142039230) from where the player is at dash_start, and lasts until
/// dash_end. Its end is found as a blink's (<see cref="BlinkPlace"/>, the same steps with the same 1.1), round it within the
/// TravelTargetSearchRadius of shadow_smoke_bomb.geal.</para>
/// Inferred: Stealth begins with the dash, after the hit and the Blind (a hit would end it, and it puts the unique monsters on High Alert, who
/// cannot be Blinded then); the kill of its own hit does not reset the cooldown, which only starts at use_cooldown.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShroudEffect = "ShroudPlayer";

    /// <summary>shroud.atl's use_cooldown and dash_end, as shares of the clip.</summary>
    public const double ShroudCoolsAt = 0.2810509 / 0.75, ShroudDashEnds = 0.7247896 / 0.75;

    /// <summary>shadow_smoke_bomb.geal TravelTargetSearchRadius (cells).</summary>
    public const int ShroudSearchRadius = 12;

    // When its use is spent: until then a kill finds it still available (ResetOnKill, InstanceSessionPoe2.AssassinSkills.cs).
    private double _shroudCoolsFrom;

    private void CastShroud(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, (int X, int Y) target, double swing, double seconds, double contact)
    {
        _shroudCoolsFrom = Math.Max(contact, swing + seconds * ShroudCoolsAt);
        double ends = Math.Max(contact, swing + seconds * ShroudDashEnds);
        Schedule(contact, t => DashIntoShroud(use, hits, target, ends, t), cancellable: true);
    }

    private IEnumerable<byte[]> DashIntoShroud(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, (int X, int Y) target, double ends, double now)
    {
        if (_playerLife <= 0) return [];
        var from = Walk.Cell(now);
        List<byte[]> sent = [.. CreateShade(use.SkillId, from, now)];
        double near = AreaCells(hits[0].Radius) + AreaSlack;
        int set = use.SetOfHit(0);
        var (min, max) = use.Damage(set, hits[0].Multiplier);
        for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && InArea(i, from, near, now)) sent.AddRange(HitMonster(i, min, max, hits[0].Stun, from, melee: true, now, use, set));
        sent.AddRange(HitStanding(use, set, min, max, from, (cell, size) => Distance(cell, from) <= near + size, projectile: false, now));
        double far = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) + AreaSlack;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, from, _monsters[i].Object.Rarity == MonsterRarity.Unique ? Math.Max(near, far) : near, now))
                sent.AddRange(BlindMonster(i, now, use.SkillId));
        sent.AddRange(EnterStealth(now, skillId: use.SkillId));

        var goal = ShroudGoal(from, target, use.Value(0, "shadow_smoke_bomb_travel_distance"));
        var end = BlinkPlace(from, goal, ShroudSearchRadius);
        // The client searches a way there and dashes along it at an even pace, straight only where nothing stands in it (0x142038876-0x142038cf0):
        // while he holds a key his client says where on it he is, else the straight line stands for it. Bodies stand elsewhere there, so its free place
        // may be any within the search's radius of the goal (12 cells from it on 2026-12-27, where the server's was the goal itself): so much longer is the
        // way it may take, and so much farther from the goal it may end.
        if (end != from) (_backflip, _ownWay) = (new(from, end, now, ends, Dash: true), (from, goal, ends + DashSettles, (DashDetour + 1) * ShroudSearchRadius));
        return sent;
    }

    /// <summary>The aimed cell, or the one so many cells towards it when it is farther (0x1420386ee).</summary>
    public static (int X, int Y) ShroudGoal((int X, int Y) from, (int X, int Y) target, int most)
    {
        double length = Distance(from, target);
        return length <= most ? target : (from.X + (int)Math.Round((target.X - from.X) / length * most), from.Y + (int)Math.Round((target.Y - from.Y) / length * most));
    }
}
