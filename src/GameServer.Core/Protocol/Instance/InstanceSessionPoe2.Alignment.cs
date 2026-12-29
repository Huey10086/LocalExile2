using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Alignment I and II (build 27491293): "Supported Skills indicate one of four directions. Indicated direction changes when an Attack
/// with Supported Skill matches indicated direction". The client makes the object that indicates them itself, when it gets the record of
/// a supported skill (0x1422a2da6, constructor 0x1423e2210), and rolls each direction (0x1423e28c0): of the four, without the one it
/// has, seeded with the player's id and the sequence of the attack that matched, called_shot_aiming_delay_ms after that attack. The first
/// comes as long after the record, its seed the skill's id. An attack matches within called_shot_angle_allowance_degs (0x1423e2440),
/// none while a new direction is on its way (0x1423e25b8). So the server needs no message, only the same rolls.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal static readonly (int X, int Y)[] AlignmentWays = [(0, 1), (1, 0), (0, -1), (-1, 0)];     // 0x143bd9680, 0x143bd9f30

    private sealed class Aligned(uint seed, double turns)
    {
        public (int X, int Y) Way = (1, 1);     // the constructor's: none of the four
        public uint Seed = seed;
        public double? Turns = turns;           // when the next direction comes
    }

    private Aligned? _aligned;
    private object? _alignedSkills;

    /// <summary>The direction Alignment indicates; null without it, or while the next one is on its way.</summary>
    public (int X, int Y)? AlignmentWay(double now) { lock (_lock) return Alignment(now) is { Turns: null } a ? a.Way : null; }

    private Aligned? Alignment(double now)
    {
        if (_aligned is not { } a) return null;
        if (a.Turns is not { } at || now < at) return a;
        var ways = AlignmentWays.Where(w => w != a.Way).ToArray();
        a.Way = ways[new Poe2TinyMt(PlayerId, a.Seed, 0, 0, 0).Below((uint)ways.Length)];
        a.Turns = null;
        return a;
    }

    private IEnumerable<byte[]> AlignmentTick(double now)
    {
        if (ReferenceEquals(_alignedSkills, _player.Skills)) return [];
        _alignedSkills = _player.Skills;
        var first = _player.Skills?.FirstOrDefault(s => GemModifiers(s.Id).Stat("support_called_shots_enable_directional_buff") != 0);
        if (first is null) _aligned = null;
        else _aligned ??= new(first.Id, now + GemModifiers(first.Id).Stat("called_shot_aiming_delay_ms") / 1000.0);
        return [];
    }

    // An attack that begins: with the indicated direction it deals more, and the next direction is on its way.
    private AttackUse CalledShot(AttackUse use, (int X, int Y) aim, double now)
    {
        var m = use.Modifiers;
        if (m.Stat("support_called_shots_enable_directional_buff") == 0 || aim == (0, 0) || Alignment(now) is not { Turns: null } a) return use;
        double cosine = (aim.X * a.Way.X + aim.Y * a.Way.Y) / Math.Sqrt(aim.X * (double)aim.X + aim.Y * (double)aim.Y);
        if (Math.Acos(Math.Clamp(cosine, -1, 1)) * 180 / Math.PI > m.Stat("called_shot_angle_allowance_degs")) return use;
        (a.Seed, a.Turns) = (use.Sequence, now + m.Stat("called_shot_aiming_delay_ms") / 1000.0);
        double more = 1 + m.Stat("support_called_shots_projectile_damage_+%_final_when_matching_direction") / 100.0;
        return Weaker(use, more) with { More = use.More * more };
    }
}
