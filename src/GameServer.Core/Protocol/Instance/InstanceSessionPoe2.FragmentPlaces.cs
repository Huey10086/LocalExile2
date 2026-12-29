using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Fragments the player's client draws: it fires them itself for the triggered action of their skill, one for each clone, from the action's
/// start. Where each lands (build 27643583, 0x141ed3a60): a TinyMT over the action's sequence, the clone (2 + its number, as every volley's)
/// and the player's id; whole degrees within its own share of the circle, from the way she faces, then a whole distance between the skill's two;
/// with <c>skill_fragment_auto_aim_radius</c> that reaches an enemy it lands beside that one if it would lie out of its area (0x141ed4580); its
/// fuse is up to 177 ms longer, or up to <c>skill_fragment_random_extra_fuse_time_ms</c> (0x141ed3f11). So the server's lie where the
/// client's do. Inferred: the way she faces is the one the server keeps.
/// <para>Not so for Scattered Fragments' normal distribution, whose draw is not read: those keep the server's own dice.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is shown the fragments, at the places it draws (<c>Game_POE2_FRAGMENTS_SHOWN=0</c>: they strike unseen).</summary>
    public static bool FragmentsShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FRAGMENTS_SHOWN") != "0";

    /// <summary>Set, it is this session's own choice in place of <see cref="FragmentsShown"/> (tests).</summary>
    internal bool? ShowsFragments { get; set; }

    /// <summary>The client's longest random addition to a fragment's fuse, in ms (0x141ed3f28).</summary>
    public const int FragmentFuseMs = 0xb1;

    // BallisticIceChunk's speed (Projectiles), for the lab's line; here the flight takes no time.
    private const double FragmentUnitsPerSecond = 320;

    /// <summary>One fragment's place, from the cell they start at, and what its fuse has beyond the skill's, in seconds.</summary>
    /// <param name="facing">The way she faces, any length.</param>
    public static ((int X, int Y) By, double Late) FragmentPlace(ushort sequence, int number, int count, uint player, (double X, double Y) facing, int least, int most, int extraFuseMs = 0)
    {
        var mt = new Poe2TinyMt(sequence, (uint)(InstanceSkillsPoe2.FirstDetachedClone + number), player, 0, 0, 0, 0, 0);
        int share = 360 / Math.Max(1, count);
        // The client's angles: 0 points to -y, a quarter turn to +x.
        float turned = facing == (0, 0) ? 0 : (float)(Math.Atan2(facing.Y, facing.X) + Math.PI / 2);
        float angle = turned + mt.Range(share * number, share * (number + 1)) * (MathF.PI / 180);
        float far = most == 0 ? 20 : mt.Range(least, Math.Max(least, most));
        int x = (int)MathF.Floor(MathF.Sin(angle) * far + 0.5f), y = (int)MathF.Floor(-MathF.Cos(angle) * far + 0.5f);
        return ((x, y), mt.Range(0, extraFuseMs != 0 ? extraFuseMs : FragmentFuseMs) / 1000.0);
    }

    // The client's action for the fragments of one use, and where they land; null when it is not shown. Its messages go out with the frame's.
    private List<((int X, int Y) Cell, double Late)>? ShowFragments(uint skill, Poe2Gems.Gem gem, SkillModifiers m, Func<string, int> stat, (int X, int Y) from, int count, double area, double now)
    {
        if (!(ShowsFragments ?? FragmentsShown) || count <= 0 || m.Stat("skill_fragments_use_normal_distribution") != 0 || FurtherRecord(skill, gem) is not var (record, radius)) return null;
        if (_shockwaveShown != (record.Id, record.EffectsPerLevelRow, radius))
        {
            _shockwaveShown = (record.Id, record.EffectsPerLevelRow, radius);
            _stormMessages.Add(SkillsUpdate([record]));
        }
        ushort sequence = NextActionSequence(PlayerId);
        _stormMessages.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, sequence, from.X, from.Y, TriggeredPartFlags, start: from));
        int least = m.Stat("skill_fragment_min_firing_distance_override") is not 0 and var nearest ? nearest : stat("skill_fragment_min_firing_distance"),
            most = m.Stat("skill_fragment_max_firing_distance_override") is not 0 and var farthest ? farthest : stat("skill_fragment_max_firing_distance"),
            seeks = stat("skill_fragment_auto_aim_radius");
        (double X, double Y) facing = PlayerActionInProgress(now) ? _actionFacing : Walk.Walking ? Walk.Direction : _walkedSince ?? _actionFacing;
        var places = new List<((int X, int Y), double)>(count);
        for (int k = 0; k < count; k++)
        {
            var (by, late) = FragmentPlace(sequence, k, count, PlayerId, facing, least, most, stat("skill_fragment_random_extra_fuse_time_ms"));
            double length = Math.Max(1, Math.Sqrt(by.X * by.X + by.Y * by.Y));
            TraceShot(gem.Effect.Id, from.X, from.Y, by.X / length, by.Y / length, FragmentUnitsPerSecond * 23 / 250.0, 0);
            places.Add((Sought((from.X + by.X, from.Y + by.Y), seeks, area, stat("skill_fragment_auto_aim_roll_fudge"), now), late));
        }
        return places;
    }

    // An enemy within the seeking radius whose cell lies outside the fragment's own area: it lands so near that the area reaches it.
    private (int X, int Y) Sought((int X, int Y) cell, int seeks, double area, int fudge, double now)
    {
        if (seeks <= 0) return cell;
        int near = -1;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, cell, seeks, now) && (near < 0 || Distance(MonsterCell(i, now), cell) < Distance(MonsterCell(near, now), cell))) near = i;
        if (near < 0) return cell;
        var at = MonsterCell(near, now);
        double far = Distance(at, cell);
        if (far < area || far == 0) return cell;
        double by = (far - (area - fudge)) / far;
        return ((int)Math.Round(cell.X + (at.X - cell.X) * by), (int)Math.Round(cell.Y + (at.Y - cell.Y) * by));
    }
}
